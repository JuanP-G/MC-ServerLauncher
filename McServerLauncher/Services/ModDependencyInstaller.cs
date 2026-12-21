using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Models.Modrinth;

namespace McServerLauncher.Services;

/// <summary>
/// Finds the library mods a server's content needs and puts them on disk.
/// </summary>
/// <remarks>
/// <para>
/// Three callers want it and each shows progress somewhere different: the install banner while a mod
/// is being installed, the line under the installed list for "install the missing ones", and the
/// server's console when a start finds something missing. So this class says what it is doing to an
/// <see cref="IProgress{T}"/> it is handed and never decides where that goes.
/// </para>
/// <para>
/// It holds no UI and no token of its own: every call that can wait takes the caller's.
/// </para>
/// </remarks>
public sealed class ModDependencyInstaller
{
    private readonly ServerConfig _config;
    private readonly ModrinthService _store;
    private readonly ModDependencyService _dependencies;
    private readonly InstalledContentIndex _index;

    /// <param name="config">The server whose content folder is being completed.</param>
    /// <param name="store">Where the libraries are downloaded from.</param>
    /// <param name="dependencies">Decides what is missing; shares the store's HTTP client and cache.</param>
    /// <param name="index">What the store says each installed jar is.</param>
    public ModDependencyInstaller(ServerConfig config, ModrinthService store,
        ModDependencyService dependencies, InstalledContentIndex index)
    {
        _config = config;
        _store = store;
        _dependencies = dependencies;
        _index = index;
    }

    private string ContentFolder =>
        Path.Combine(_config.FolderPath, ServerTypeCatalog.ContentFolder(_config.Type));

    /// <summary>
    /// Looks for library mods that the installed ones need and that nobody installed.
    /// </summary>
    /// <remarks>
    /// Runs off the hashes the update check already computed, so it costs one extra request. It
    /// exists for the servers that were built before the installer started pulling dependencies in:
    /// those fail at start-up with the loader listing what is missing, and there is nothing in the
    /// app that would otherwise say so.
    /// </remarks>
    /// <param name="sha1Hashes">The hashes of the installed jars.</param>
    /// <param name="installedFiles">The installed jars, for the ids they declare themselves.</param>
    /// <param name="ct">Cancels the lookups.</param>
    /// <returns>What is missing, or null when the store knows none of the installed jars.</returns>
    public async Task<ModDependencyService.Plan?> FindMissingAsync(IEnumerable<string> sha1Hashes,
        IEnumerable<string> installedFiles, CancellationToken ct)
    {
        // What each installed jar *is* — the update endpoint answers what could replace it, and the
        // dependencies that matter are the ones declared by the file actually on disk.
        var hashes = sha1Hashes.ToList();
        await _index.LearnAsync(hashes, ct);
        var roots = hashes.Select(_index.Known).OfType<VersionResult>().ToList();
        if (roots.Count == 0) return null;

        var installedIds = roots.Select(r => r.ProjectId).ToList();

        var plan = await _dependencies.ResolveMissingAsync(
            roots, _config.Type, _config.GameVersion, installedIds, ct);

        // And what the jars ask for themselves, which is how a mod whose Modrinth page lists no
        // dependencies at all still turns out to need fabric-api.
        var known = installedIds.Concat(plan.Install.Select(i => i.ProjectId)).ToList();

        var providedHere = InstalledContentIndex.ModIdsProvidedIn(ContentFolder, _config.Type);

        var fromJars = await _dependencies.ResolveByModIdAsync(
            installedFiles.SelectMany(file => ModDependencyService.DeclaredModIds(file, _config.Type))
                .Where(id => !providedHere.Contains(id)),
            _config.Type, _config.GameVersion, known, ct);

        return new ModDependencyService.Plan(
            plan.Install.Concat(fromJars.Install).ToList(), plan.Unresolved);
    }

    /// <summary>
    /// Fetches the mods or plugins named by <paramref name="ids"/>, for the check before a start.
    /// </summary>
    /// <remarks>
    /// The ids come from the jars, and a mod id is not a store id: <c>cristallib</c> is published on
    /// Modrinth as <c>cristel-lib</c>, and there is no rule that maps one to the other. So anything
    /// the store does not recognise is skipped rather than reported as an error — the caller checks
    /// again afterwards and says what is still missing, which is the honest answer.
    /// </remarks>
    /// <returns>True when something was downloaded, so the caller knows to re-read the folder.</returns>
    public async Task<bool> InstallByIdAsync(IEnumerable<string> ids, IProgress<string>? log,
        CancellationToken ct)
    {
        var wanted = ids.ToList();
        if (wanted.Count == 0) return false;

        log?.Report(Localizer.Get("Msg_ResolvingDependencies"));

        var plan = await _dependencies.ResolveByModIdAsync(
            wanted, _config.Type, _config.GameVersion,
            await _index.InstalledProjectIdsAsync(ContentManifest.FolderOf(_config), null, ct), ct);

        if (plan.Install.Count == 0)
        {
            log?.Report(Localizer.Get("Msg_DepsNoneResolved"));
            return false;
        }

        var folder = ContentFolder;
        Directory.CreateDirectory(folder);

        var installed = await DownloadAllAsync(plan.Install, folder, log, ct);
        if (installed.Count == 0) return false;

        log?.Report(Localizer.Format("Msg_DepsInstalledFmt", installed.Count));
        return true;
    }

    /// <summary>Downloads libraries the scan already found missing, saying which one is under way.</summary>
    /// <returns>How many went in, and one line for each file that was not what it was asked for.</returns>
    public async Task<(int Installed, IReadOnlyList<string> Rejected)> InstallListedAsync(
        IReadOnlyList<ModDependencyService.Needed> missing, IProgress<string> progress, CancellationToken ct)
    {
        var folder = ContentFolder;
        Directory.CreateDirectory(folder);

        var rejected = new List<string>();
        var installed = await DownloadAllAsync(missing, folder, progress, ct, rejected);
        return (installed.Count, rejected);
    }

    /// <summary>
    /// Installs the required dependencies of <paramref name="version"/> that are not there yet.
    /// </summary>
    /// <returns>
    /// How many were installed, and any that could not be resolved at all. Zero and empty is the
    /// normal answer for a plugin or for a library mod that depends on nothing.
    /// </returns>
    /// <remarks>
    /// <paramref name="forPlayerPack"/> is true when <paramref name="folder"/> is the players' pack.
    /// A library the server already has (Fabric API, nearly always) satisfies the mod and is not
    /// downloaded again; one that is only in the pack does not satisfy a server mod, which is why
    /// this goes one way.
    /// </remarks>
    public async Task<(int Installed, IReadOnlyList<string> Unresolved)> InstallForAsync(
        VersionResult version, string jarPath, string folder, bool forPlayerPack,
        IProgress<string> progress, CancellationToken ct = default)
    {
        var declared = ModDependencyService.DeclaredModIds(jarPath, _config.Type);
        var hasModrinthDeps = version.Dependencies.Any(d =>
            string.Equals(d.DependencyType, "required", StringComparison.OrdinalIgnoreCase));

        // A plugin, or a mod that genuinely needs nothing: no request, and no hash of the folder.
        if (!hasModrinthDeps && declared.Count == 0) return (0, Array.Empty<string>());

        progress.Report(Localizer.Get("Msg_ResolvingDependencies"));

        var installedIds = await _index.InstalledProjectIdsAsync(ContentManifest.FolderOf(_config),
            forPlayerPack ? folder : null, ct);
        var plan = await _dependencies.ResolveMissingAsync(
            new[] { version }, _config.Type, _config.GameVersion, installedIds, ct);

        var installed = (await DownloadAllAsync(plan.Install, folder, progress, ct)).Count;

        installed += await InstallDeclaredAsync(
            declared, installedIds.Concat(plan.Install.Select(i => i.ProjectId)),
            folder, forPlayerPack, progress, ct);

        return (installed, plan.Unresolved);
    }

    /// <summary>
    /// Now what the jars themselves ask for, which Modrinth does not always know: Explorify lists
    /// no dependencies there and its own metadata requires fabric-api.
    /// </summary>
    /// <remarks>
    /// Rounds rather than one pass, because a library pulled in this way can declare its own.
    /// </remarks>
    private async Task<int> InstallDeclaredAsync(IReadOnlyCollection<string> declared,
        IEnumerable<string> alreadyKnownProjects, string folder, bool forPlayerPack,
        IProgress<string> progress, CancellationToken ct)
    {
        var installed = 0;
        var known = new List<string>(alreadyKnownProjects);
        var pending = new List<string>(declared);

        for (var round = 0; round < 3 && pending.Count > 0; round++)
        {
            // Read again each round: what was just downloaded may carry what the next one needs.
            var providedHere = InstalledContentIndex.ModIdsProvidedIn(folder, _config.Type);
            if (forPlayerPack)
                providedHere.UnionWith(
                    InstalledContentIndex.ModIdsProvidedIn(ContentManifest.FolderOf(_config), _config.Type));
            pending = pending.Where(id => !providedHere.Contains(id)).ToList();
            if (pending.Count == 0) break;

            var extra = await _dependencies.ResolveByModIdAsync(
                pending, _config.Type, _config.GameVersion, known, ct);
            if (extra.Install.Count == 0) break;

            pending = new List<string>();
            foreach (var needed in await DownloadAllAsync(extra.Install, folder, progress, ct))
            {
                var written = AtomicDownload.PathIn(folder, needed.File.Filename, ".jar");
                known.Add(needed.ProjectId);
                installed++;
                pending.AddRange(ModDependencyService.DeclaredModIds(written, _config.Type));
            }
        }

        return installed;
    }

    /// <summary>Downloads a plan in order, leaving out what hangs from a rejected file.</summary>
    /// <returns>What went onto disk.</returns>
    private async Task<List<ModDependencyService.Needed>> DownloadAllAsync(
        IEnumerable<ModDependencyService.Needed> plan, string folder, IProgress<string>? log,
        CancellationToken ct, List<string>? rejected = null)
    {
        var installed = new List<ModDependencyService.Needed>();
        var refused = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var needed in plan)
        {
            ct.ThrowIfCancellationRequested();
            if (needed.Via is { } via && refused.Contains(via)) continue;

            log?.Report(Localizer.Format("Msg_DownloadingMod", needed.Label));
            if (await DownloadAsync(needed, folder, ct))
            {
                installed.Add(needed);
                continue;
            }

            refused.Add(needed.RequestedId!);
            var line = Localizer.Format("Msg_DepNotWhatAskedFmt", needed.Label, needed.RequestedId!);
            rejected?.Add(line);
            log?.Report(line);
        }

        return installed;
    }

    /// <summary>One dependency onto disk, verified, with the same path safety as any other install.</summary>
    /// <remarks>
    /// One found by the name a jar asked for is first written aside and opened: the store matched
    /// the name of a page, which says nothing about what the file is. This catches a page that only
    /// shares the name, not a file that claims the id on purpose.
    /// </remarks>
    /// <returns>False when the file does not provide the id it was asked for; nothing is left.</returns>
    private async Task<bool> DownloadAsync(ModDependencyService.Needed needed, string folder,
        CancellationToken ct)
    {
        var path = AtomicDownload.PathIn(folder, needed.File.Filename, ".jar");
        // Aside in a folder of its own, which no loader reads, and under its real name, which is the
        // one a failed download is reported with.
        var aside = Path.Combine(folder, ".unchecked");
        var target = path;
        if (needed.RequestedId is not null)
        {
            Directory.CreateDirectory(aside);
            target = Path.Combine(aside, Path.GetFileName(path));
        }

        try
        {
            await _store.DownloadModAsync(needed.File.Url, target,
                needed.File.Hashes?.Sha512, needed.File.Hashes?.Sha1, ct: ct);
            if (needed.RequestedId is not { } id) return true;

            var provides = ContentManifest.Read(target, _config.Type).Provides;
            if (!provides.Contains(id, StringComparer.OrdinalIgnoreCase))
                return false;

            File.Move(target, path, overwrite: true);
            return true;
        }
        finally
        {
            if (needed.RequestedId is not null)
            {
                FileCleanup.TryDelete(target);
                if (Directory.Exists(aside) && !Directory.EnumerateFileSystemEntries(aside).Any())
                    Directory.Delete(aside);
            }
        }
    }
}

/// <summary>
/// Reports on the thread that called it, at once. <see cref="Progress{T}"/> posts to the thread's
/// synchronization context instead, so a late message can land after the line that was written to
/// say the work finished.
/// </summary>
/// <typeparam name="T">What is reported.</typeparam>
public sealed class InlineProgress<T> : IProgress<T>
{
    private readonly Action<T> _handler;

    /// <param name="handler">Called for every report, on the reporting thread.</param>
    public InlineProgress(Action<T> handler) => _handler = handler;

    /// <inheritdoc />
    public void Report(T value) => _handler(value);
}
