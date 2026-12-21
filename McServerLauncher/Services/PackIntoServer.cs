using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// Adds a modpack to a server that already exists, keeping what the server has.
/// </summary>
/// <remarks>
/// <para>
/// Two steps, like <see cref="MrpackInstaller"/>: <see cref="PrepareAsync"/> downloads the pack beside
/// the server and works out what it would change, so the person can be told before anything is
/// touched; <see cref="Apply"/> then writes it.
/// </para>
/// <para>
/// The server's own mods stay. What the pack would overwrite (a mod it carries under the same name
/// or the same id, a configuration file) is moved to a backup folder first rather than deleted, and
/// the pack's world is never written over the server's.
/// </para>
/// </remarks>
public sealed class PackIntoServer
{
    /// <summary>Where what a pack replaced is kept, inside the server folder.</summary>
    public const string BackupFolder = ".before-modpack";

    private readonly MrpackInstaller _installer;

    public PackIntoServer(MrpackInstaller? installer = null) => _installer = installer ?? new MrpackInstaller();

    /// <summary>What adding the pack would do.</summary>
    public sealed class Prepared : IDisposable
    {
        internal Prepared(MrpackInstaller.Staged staged, string folder, IReadOnlyList<string> paths,
            IReadOnlyList<string> replacedMods, IReadOnlyList<string> replacedFiles, bool skipsWorld, int kept)
        {
            Staged = staged;
            Folder = folder;
            Paths = paths;
            ReplacedMods = replacedMods;
            ReplacedFiles = replacedFiles;
            SkipsWorld = skipsWorld;
            KeptMods = kept;
        }

        internal MrpackInstaller.Staged Staged { get; }
        internal string Folder { get; }

        /// <summary>What will be written, relative to the server folder.</summary>
        public IReadOnlyList<string> Paths { get; }

        /// <summary>Mods of the server's own that the pack carries too, by file name.</summary>
        public IReadOnlyList<string> ReplacedMods { get; }

        /// <summary>Other files, configuration mostly, that the pack overwrites.</summary>
        public IReadOnlyList<string> ReplacedFiles { get; }

        /// <summary>Whether the pack brings a world that is left out because the server has its own.</summary>
        public bool SkipsWorld { get; }

        /// <summary>How many of the server's mods the pack does not touch.</summary>
        public int KeptMods { get; }

        /// <summary>Whether the pack changes something of the server's, which the person should agree to.</summary>
        public bool HasConflicts => ReplacedMods.Count > 0 || ReplacedFiles.Count > 0 || SkipsWorld;

        /// <summary>Files the pack needs and cannot bring.</summary>
        public IReadOnlyList<MissingFile> Missing => Staged.Missing;

        public void Dispose() => Staged.Dispose();
    }

    /// <summary>Downloads the pack and finds what it would replace.</summary>
    /// <exception cref="UserFacingException">A file could not be fetched or checked.</exception>
    public async Task<Prepared> PrepareAsync(string folder, ServerType type, string packPath, MrpackIndex index,
        IProgress<string>? log, CancellationToken ct = default)
    {
        var staged = await _installer.StageAsync(packPath, index, folder, log, ct);
        try
        {
            var skipsWorld = staged.CarriesWorld;
            var paths = staged.Paths.Where(p => !IsWorld(p, staged.Paths)).ToList();

            var (mods, kept) = await Task.Run(() => FindReplacedMods(folder, type, paths, staged), ct);
            var files = paths
                .Where(p => !p.StartsWith("mods/", StringComparison.OrdinalIgnoreCase) &&
                            File.Exists(Path.Combine(folder, p)))
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new Prepared(staged, folder, paths, mods, files, skipsWorld, kept);
        }
        catch
        {
            staged.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Writes the pack into the server. The server has to be stopped.
    /// </summary>
    /// <exception cref="UserFacingException">A file is in use, most likely because the server runs.</exception>
    public void Apply(Prepared prepared)
    {
        var backup = Path.Combine(prepared.Folder, BackupFolder, DateTime.Now.ToString("yyyyMMdd-HHmmss",
            CultureInfo.InvariantCulture));
        try
        {
            foreach (var path in prepared.Paths)
                MoveAside(prepared.Folder, backup, path);
            foreach (var mod in prepared.ReplacedMods)
                MoveAside(prepared.Folder, backup, "mods/" + mod);

            prepared.Staged.Commit(prepared.Paths);
        }
        catch (IOException ex)
        {
            throw new UserFacingException(Localizer.Get("Msg_PackInUse"), ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new UserFacingException(Localizer.Get("Msg_PackInUse"), ex);
        }

        // What an earlier pack still lacked stays asked for.
        var pending = PendingFiles.Load(prepared.Folder)
            .Concat(prepared.Missing)
            .DistinctBy(f => (f.Folder.ToLowerInvariant(), f.FileName.ToLowerInvariant()))
            .ToList();
        PendingFiles.Save(prepared.Folder, pending);
    }

    private static void MoveAside(string folder, string backup, string path)
    {
        var source = Path.Combine(folder, path);
        if (!File.Exists(source)) return;

        var target = Path.Combine(backup, path);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Move(source, target, overwrite: true);
    }

    /// <summary>
    /// Whether the path is part of a world the pack carries: a <c>world/</c> folder, or any folder with
    /// a <c>level.dat</c> in it.
    /// </summary>
    internal static bool IsWorld(string path, IReadOnlyList<string> all)
    {
        if (path.StartsWith("world/", StringComparison.OrdinalIgnoreCase)) return true;

        return all.Where(p => p.EndsWith("/level.dat", StringComparison.OrdinalIgnoreCase))
            .Any(level => path.StartsWith(level[..^"level.dat".Length], StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The server's own mods the pack would put a second copy of: same file name, or same mod id under
    /// another name (an older version). Two of one mod stop a server from starting.
    /// </summary>
    private static (List<string> Replaced, int Kept) FindReplacedMods(string folder, ServerType type,
        List<string> paths, MrpackInstaller.Staged staged)
    {
        var own = Path.Combine(folder, "mods");
        if (!Directory.Exists(own)) return ([], 0);

        var ours = Directory.EnumerateFiles(own, "*.jar").ToList();
        var coming = paths.Where(p => p.StartsWith("mods/", StringComparison.OrdinalIgnoreCase) &&
                                      p.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)).ToList();
        var names = coming.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // The pack's files are in the staging folder, beside the server's; its location is what Commit uses.
        var ids = coming
            .Select(p => ContentManifest.Read(staged.Resolve(p), type).Id)
            .Where(id => !string.IsNullOrEmpty(id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var replaced = new List<string>();
        foreach (var jar in ours)
        {
            var name = Path.GetFileName(jar);
            if (names.Contains(name) ||
                (ContentManifest.Read(jar, type).Id is { Length: > 0 } id && ids.Contains(id)))
                replaced.Add(name);
        }

        return (replaced.Order(StringComparer.OrdinalIgnoreCase).ToList(), ours.Count - replaced.Count);
    }
}
