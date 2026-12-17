using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>
/// Puts a pack's files into a server folder.
/// </summary>
/// <remarks>
/// <para>
/// In two steps. <see cref="StageAsync"/> downloads and unpacks everything into a folder of its own,
/// so a download that fails halfway leaves the server exactly as it was, and what is about to be
/// written can be looked at first. <see cref="Staged.Commit()"/> then moves it into place.
/// </para>
/// <para>
/// The overrides are applied as the format says: <c>overrides/</c> over the downloads, then
/// <c>server-overrides/</c> over both. <c>client-overrides/</c> is for players and is not read.
/// </para>
/// </remarks>
public sealed class MrpackInstaller
{
    private static readonly HttpClient SharedHttp = AppHttp.Create(TimeSpan.FromMinutes(10));

    private const string StagingFolder = ".modpack-staging";
    private const long MaxOverrideBytes = 2L << 30;
    private const int MaxOverrideFiles = 20000;

    private readonly HttpClient _http;
    private readonly ModrinthService _modrinth;

    public MrpackInstaller(HttpClient? http = null, ModrinthService? modrinth = null)
    {
        _http = http ?? SharedHttp;
        _modrinth = modrinth ?? new ModrinthService();
    }

    /// <summary>A pack's files, ready to be moved into the server folder.</summary>
    public sealed class Staged : IDisposable
    {
        private readonly string _staging;
        private readonly string _folder;

        internal Staged(string staging, string folder, IReadOnlyList<string> paths,
            IReadOnlyDictionary<string, string> properties, IReadOnlyList<MissingFile> missing)
        {
            Missing = missing;
            _staging = staging;
            _folder = folder;
            Paths = paths;
            Properties = properties;
        }

        /// <summary>What <see cref="Commit()"/> would write, relative to the server folder.</summary>
        public IReadOnlyList<string> Paths { get; }

        /// <summary>
        /// The game settings from the pack's <c>server.properties</c>. The file itself is never
        /// moved in: the caller merges these, so the port, the name and who may join stay the
        /// user's.
        /// </summary>
        public IReadOnlyDictionary<string, string> Properties { get; }

        /// <summary>
        /// Files the pack itself says it needs and cannot ship: they have to be downloaded by hand,
        /// and until then the pack refuses to start.
        /// </summary>
        public IReadOnlyList<MissingFile> Missing { get; }

        /// <summary>
        /// Whether the pack brings a world. On a new server it is meant to be there; on one that
        /// already has a world, committing it would write over the user's.
        /// </summary>
        public bool CarriesWorld => Paths.Any(p =>
            p.EndsWith("/level.dat", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("world/", StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Moves every file into the server folder, replacing what has the same name. The server has
        /// to be stopped: a file it holds open stops this halfway.
        /// </summary>
        public void Commit() => Commit(Paths);

        /// <summary>Where a staged file waits until it is committed.</summary>
        internal string Resolve(string path) => Path.Combine(_staging, path);

        /// <summary>Moves only these files, which have to be some of <see cref="Paths"/>.</summary>
        internal void Commit(IEnumerable<string> only)
        {
            foreach (var path in only)
            {
                var destination = Path.Combine(_folder, path);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Move(Path.Combine(_staging, path), destination, overwrite: true);
            }
        }

        /// <summary>Removes the staging folder, committed or not.</summary>
        public void Dispose() => DeleteStaging(_staging);
    }

    /// <summary>
    /// Downloads and unpacks the pack at <paramref name="packPath"/> beside the server's files.
    /// </summary>
    /// <param name="packPath">The <c>.mrpack</c> file.</param>
    /// <param name="index">What <see cref="Mrpack.Read"/> said about it.</param>
    /// <param name="folder">The server folder.</param>
    /// <param name="log">Told what is happening, line by line.</param>
    /// <param name="ct">Cancels the downloads.</param>
    /// <exception cref="UserFacingException">A file could not be fetched, checked or stored.</exception>
    public async Task<Staged> StageAsync(string packPath, MrpackIndex index, string folder,
        IProgress<string>? log, CancellationToken ct = default)
    {
        var staging = Path.Combine(folder, StagingFolder);
        DeleteStaging(staging);
        Directory.CreateDirectory(staging);

        try
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < index.Files.Count; i++)
            {
                var file = index.Files[i];
                if (IsProtected(file.Path)) continue;

                log?.Report(Localizer.Format("Msg_PackDownloadingFmt", i + 1, index.Files.Count,
                    Path.GetFileName(file.Path)));
                await DownloadAsync(file, Path.Combine(staging, file.Path), ct);
                paths.Add(file.Path);
            }

            // Off the caller's thread: a pack's overrides can be thousands of files.
            var properties = await Task.Run(() =>
            {
                using (var zip = ZipFile.OpenRead(packPath))
                    Extract(zip, staging, paths, ct);

                return TakeProperties(staging, paths);
            }, ct);
            await DropClientOnlyAsync(staging, paths, log, ct);
            DropMissingModsChecker(staging, paths);
            var missing = FindMissing(staging, folder);
            if (missing.Count > 0)
            {
                log?.Report(Localizer.Format("Msg_PackIncompleteFmt", missing.Count));
                foreach (var mod in missing)
                    log?.Report($"- {mod.Folder}/{mod.FileName}" + (mod.Url is null ? "" : $": {mod.Url}"));
            }
            return new Staged(staging, folder, paths.ToList(), properties, missing);
        }
        catch
        {
            DeleteStaging(staging);
            throw;
        }
    }

    /// <summary>
    /// Leaves out the "Missing Mods Checker" mod. It is the pack's way of making a player fetch what it
    /// cannot ship: it opens a window and halts a server that lacks the files. The app asks for those
    /// files itself, and a server never needs the window.
    /// </summary>
    private static void DropMissingModsChecker(string staging, HashSet<string> paths)
    {
        foreach (var path in paths.ToList())
        {
            if (!path.StartsWith("mods/", StringComparison.OrdinalIgnoreCase)) continue;
            var name = Path.GetFileName(path).Replace("-", string.Empty).Replace("_", string.Empty);
            if (!name.Contains("missingmodschecker", StringComparison.OrdinalIgnoreCase)) continue;

            paths.Remove(path);
            File.Delete(Path.Combine(staging, path));
        }
    }

    /// <summary>Tries each of the file's addresses until one gives the bytes the pack promised.</summary>
    private async Task DownloadAsync(MrpackFile file, string destination, CancellationToken ct)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                AppHttp.RequireAllowedUrl(file.Downloads[i], TrustedHosts.ModpackFiles);
                using var response = await _http.GetAsync(file.Downloads[i],
                    HttpCompletionOption.ResponseHeadersRead, ct);
                response.EnsureSuccessStatusCode();
                AppHttp.RequireAllowedFinalUrl(response, TrustedHosts.ModpackFiles);

                await AtomicDownload.ToFileAsync(response.Content, destination,
                    verifyAsync: async (part, token) =>
                    {
                        try
                        {
                            await DownloadVerifier.VerifyAsync(part, file.Sha512, HashAlgorithmName.SHA512, token);
                        }
                        catch (UserFacingException ex)
                        {
                            // Trying again would not help: it is what the pack itself says that is wrong.
                            throw new UserFacingException(
                                Localizer.Format("Msg_PackWrongFileFmt", Path.GetFileName(file.Path)), ex);
                        }
                    },
                    ct: ct);
                return;
            }
            catch (Exception ex) when (i + 1 < file.Downloads.Count && !ct.IsCancellationRequested)
            {
                CrashLog.Write("modpack", ex);
            }
        }
    }

    private static void Extract(ZipArchive zip, string staging, HashSet<string> paths, CancellationToken ct)
    {
        long total = 0;
        var count = 0;

        foreach (var prefix in new[] { "overrides/", "server-overrides/" })
        {
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                // A name ending in a separator is a folder; files make their own.
                if (!name.StartsWith(prefix, StringComparison.Ordinal) || name.EndsWith('/')) continue;

                ct.ThrowIfCancellationRequested();
                var path = Mrpack.SafeRelativePath(name[prefix.Length..]);
                if (IsProtected(path)) continue;
                if (++count > MaxOverrideFiles)
                    throw new UserFacingException(Localizer.Get("Msg_PackTooBig"));

                var destination = Path.Combine(staging, path);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                using var source = entry.Open();
                using var target = File.Create(destination);
                total += Mrpack.Copy(source, target, MaxOverrideBytes - total);
                paths.Add(path);
            }
        }
    }

    /// <summary>What a pack may set in <c>server.properties</c>: how the game plays, nothing else.</summary>
    /// <remarks>
    /// A list of what is allowed, so that <c>online-mode</c>, RCON, the port or the whitelist can
    /// never arrive inside a pack.
    /// </remarks>
    private static readonly HashSet<string> PackSettings = new(StringComparer.Ordinal)
    {
        "allow-flight", "allow-nether", "difficulty", "enable-command-block", "gamemode",
        "generate-structures", "generator-settings", "hardcore", "level-type", "max-tick-time",
        "max-world-size", "pvp", "simulation-distance", "spawn-animals", "spawn-monsters",
        "spawn-npcs", "spawn-protection", "view-distance",
    };

    private const string PropertiesName = "server.properties";

    private static IReadOnlyDictionary<string, string> TakeProperties(string staging, HashSet<string> paths)
    {
        var name = paths.FirstOrDefault(p => p.Equals(PropertiesName, StringComparison.OrdinalIgnoreCase));
        if (name is null) return new Dictionary<string, string>();

        paths.Remove(name);
        return new ServerPropertiesService().Read(Path.Combine(staging, name))
            .Where(p => PackSettings.Contains(p.Key))
            .ToDictionary(p => p.Key, p => p.Value);
    }

    /// <summary>Files at the root that say who is an operator, who may join and who is banned.</summary>
    private static readonly HashSet<string> OwnerFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "eula.txt", "user_jvm_args.txt", "ops.json", "whitelist.json", "banned-players.json",
        "banned-ips.json", "usercache.json",
    };

    /// <summary>
    /// Whether a pack may not write this path: what the user has to agree to themselves, and what
    /// the app launches.
    /// </summary>
    internal static bool IsProtected(string path)
    {
        var first = path.Split('/')[0];
        if (first.Equals("libraries", StringComparison.OrdinalIgnoreCase) ||
            first.Equals(StagingFolder, StringComparison.OrdinalIgnoreCase))
            return true;

        if (path.Contains('/')) return false;

        return OwnerFiles.Contains(path) ||
               Path.GetExtension(path).ToLowerInvariant() is ".jar" or ".bat" or ".cmd" or ".sh" or ".exe";
    }

    /// <summary>
    /// Leaves out the mods that only run on a player's game: one is enough to stop a server.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The pack cannot be trusted for this. Real packs list such mods as needed on the server, or
    /// carry them in <c>overrides/</c> where nothing marks a side, and tried against popular ones
    /// that left dozens in each. So two others are asked: the jar itself, which Fabric mods answer
    /// well, and Modrinth, which also knows the Forge and NeoForge ones.
    /// </para>
    /// <para>
    /// Neither is followed when a mod that stays needs the jar. Better MC has a mod that requires
    /// Mod Menu, which is client-only: without the jar Fabric refuses to start, and with it the
    /// loader just leaves it unused.
    /// </para>
    /// </remarks>
    private async Task DropClientOnlyAsync(string staging, HashSet<string> paths, IProgress<string>? log,
        CancellationToken ct)
    {
        var jars = paths
            .Where(p => p.StartsWith("mods/", StringComparison.OrdinalIgnoreCase) &&
                        p.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (jars.Count == 0) return;

        var manifests = await Task.Run(() => jars.ToDictionary(p => p,
            p => ContentManifest.Read(Path.Combine(staging, p))), ct);
        var declared = jars.Where(p => manifests[p].Side == ContentManifest.ContentSide.Client).ToHashSet();
        var listed = await ListedClientOnlyAsync(staging, jars, log, ct);
        var clientOnly = declared.Union(listed).ToHashSet();

        // Put back what something that stays needs, until nothing else comes back.
        bool returned;
        do
        {
            var staying = jars.Where(p => !clientOnly.Contains(p)).ToList();
            var there = staying.SelectMany(p => manifests[p].Provides)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = staying.SelectMany(p => manifests[p].Requires)
                .Where(id => !there.Contains(id))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            returned = clientOnly.RemoveWhere(p => manifests[p].Provides.Any(missing.Contains)) > 0;
        } while (returned);

        foreach (var path in clientOnly.Order(StringComparer.OrdinalIgnoreCase))
        {
            paths.Remove(path);
            File.Delete(Path.Combine(staging, path));
            log?.Report(Localizer.Format("Msg_PackSkippedClientFmt", Path.GetFileName(path)));
        }
    }

    private static IReadOnlyList<MissingFile> FindMissing(string staging, string folder)
    {
        var path = Path.Combine(staging, MissingList.ConfigPath);
        if (!File.Exists(path) || new FileInfo(path).Length > MissingList.MaxBytes) return [];

        return MissingList.Parse(File.ReadAllText(path), (where, name) =>
            File.Exists(Path.Combine(staging, where, name)) || File.Exists(Path.Combine(folder, where, name)));
    }

    /// <summary>What can be known about a pack from its file alone, before a server exists.</summary>
    /// <param name="Missing">Files it asks for and cannot carry.</param>
    /// <param name="CarriesWorld">Whether it brings a world of its own.</param>
    /// <param name="UnknownMods">
    /// How many of the mods packed inside it Modrinth does not know, which cannot be traced to an
    /// author's page. Also what a failed request reads as.
    /// </param>
    public sealed record PackPreview(IReadOnlyList<MissingFile> Missing, bool CarriesWorld, int UnknownMods);

    /// <summary>Reads the pack's zip, downloading nothing from the pack's own file list.</summary>
    public async Task<PackPreview> PreviewAsync(string packPath, MrpackIndex index, CancellationToken ct = default)
    {
        var listed = index.Files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (missing, world, hashes) = await Task.Run(() =>
        {
            using var zip = ZipFile.OpenRead(packPath);
            var names = zip.Entries.Select(e => e.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);

            // server-overrides lays over overrides, so it is read second and wins.
            var text = default(string);
            foreach (var prefix in new[] { "overrides/", "server-overrides/" })
                if (zip.GetEntry(prefix + MissingList.ConfigPath) is { Length: > 0 and <= MissingList.MaxBytes } e)
                {
                    using var reader = new StreamReader(e.Open());
                    text = reader.ReadToEnd();
                }

            var absent = text is null
                ? []
                : MissingList.Parse(text, (where, name) =>
                    listed.Contains($"{where}/{name}") ||
                    names.Contains($"overrides/{where}/{name}") || names.Contains($"server-overrides/{where}/{name}"));

            var hasWorld = zip.Entries.Any(e =>
                (e.FullName.StartsWith("overrides/", StringComparison.OrdinalIgnoreCase) ||
                 e.FullName.StartsWith("server-overrides/", StringComparison.OrdinalIgnoreCase)) &&
                (e.FullName.EndsWith("/level.dat", StringComparison.OrdinalIgnoreCase) ||
                 e.FullName.Contains("/world/", StringComparison.OrdinalIgnoreCase)));

            var jarHashes = new List<string>();
            long total = 0;
            foreach (var e in zip.Entries.Where(e =>
                         e.FullName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) &&
                         (e.FullName.StartsWith("overrides/mods/", StringComparison.OrdinalIgnoreCase) ||
                          e.FullName.StartsWith("server-overrides/mods/", StringComparison.OrdinalIgnoreCase))))
            {
                total += e.Length;
                if (total > MaxOverrideBytes) break;
                using var s = e.Open();
                jarHashes.Add(Convert.ToHexString(SHA1.HashData(s)).ToLowerInvariant());
            }

            return (absent, hasWorld, jarHashes);
        }, ct);

        var unknown = 0;
        if (hashes.Count > 0)
        {
            // A failed request answers like "none known", so the count can only err toward warning.
            var known = await _modrinth.GetVersionsByHashAsync(hashes, ct);
            unknown = hashes.Count(h => !known.ContainsKey(h));
        }

        return new PackPreview(missing, world, unknown);
    }

    /// <summary>The jars Modrinth knows and files as client-only.</summary>
    /// <remarks>
    /// The version's <c>environment</c> says it for that very file; the project's
    /// <c>server_side</c> is only read when the version says nothing.
    /// </remarks>
    private async Task<HashSet<string>> ListedClientOnlyAsync(string staging, List<string> jars,
        IProgress<string>? log, CancellationToken ct)
    {
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in jars)
            hashes[await DownloadVerifier.ComputeHashAsync(Path.Combine(staging, path), HashAlgorithmName.SHA1,
                ct)] = path;

        var versions = await _modrinth.GetVersionsByHashAsync(hashes.Keys, ct);
        var projects = versions.Count == 0
            ? null
            : await _modrinth.GetProjectsAsync(versions.Values.Select(v => v.ProjectId).Distinct(), ct);
        if (projects is null)
        {
            // Said, because silence would read as "there were none".
            log?.Report(Localizer.Get("Msg_PackSidesUnchecked"));
            return new HashSet<string>();
        }

        var serverSide = projects.ToDictionary(p => p.Id, p => p.ServerSide);
        return versions
            .Where(v => hashes.ContainsKey(v.Key) && v.Value.Environment switch
            {
                "client_only" or "singleplayer_only" => true,
                null or "" or "unknown" =>
                    serverSide.GetValueOrDefault(v.Value.ProjectId) == "unsupported",
                _ => false
            })
            .Select(v => hashes[v.Key])
            .ToHashSet();
    }

    private static void DeleteStaging(string staging)
    {
        try
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
        catch (IOException ex)
        {
            CrashLog.Write("modpack", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            CrashLog.Write("modpack", ex);
        }
    }
}
