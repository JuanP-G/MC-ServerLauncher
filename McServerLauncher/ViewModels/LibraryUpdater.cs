using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>
/// Brings the library mods of a server (Fabric API and the like) to their newest compatible version,
/// without anybody pressing a button. Run by a start, while the server is stopped.
/// </summary>
/// <remarks>
/// <para>
/// Libraries only, by <see cref="CleanupAdvisor.IsLibrary"/>'s hand-written list: a library is what
/// nearly every mod on a Fabric server leans on, and the one a player is most often told to update.
/// An ordinary mod's new version can need other mods updated with it, and doing that where nobody is
/// looking is how a server ends up unable to start.
/// </para>
/// <para>
/// It has its own <see cref="PendingUpdateStore"/> and its own rows, apart from the Mods tab's: a
/// check replaces the whole set of pending updates it is given, so sharing the tab's would make the
/// start wipe the updates the user has been shown for every other mod.
/// </para>
/// </remarks>
internal sealed class LibraryUpdater
{
    /// <summary>What a run did.</summary>
    /// <param name="CouldAsk">False when the store did not answer; nothing was touched.</param>
    /// <param name="Updated">The file names of the libraries that were replaced, as they were.</param>
    /// <param name="Failed">The file names of the ones that could not be.</param>
    public sealed record Result(bool CouldAsk, IReadOnlyList<string> Updated, IReadOnlyList<string> Failed)
    {
        /// <summary>Nothing to report: every library is current, or there is none.</summary>
        public bool IsQuiet => CouldAsk && Updated.Count == 0 && Failed.Count == 0;
    }

    private readonly ServerConfig _config;
    private readonly InstalledContentIndex _index;
    private readonly ModUpdater _updater;

    /// <param name="config">The server whose libraries are updated.</param>
    /// <param name="store">Where the newer versions and their files come from.</param>
    /// <param name="index">What the store says each installed jar is.</param>
    /// <param name="carryDisabledDate">Passed to <see cref="ModUpdater"/>; a disabled library is never
    /// updated here, so it is not called.</param>
    public LibraryUpdater(ServerConfig config, ModrinthService store, InstalledContentIndex index,
        Action<string, string> carryDisabledDate)
    {
        _config = config;
        _index = index;
        _updater = new ModUpdater(config, store, index, new PendingUpdateStore(config), carryDisabledDate);
    }

    /// <summary>Whether a start should update the libraries first.</summary>
    /// <remarks>
    /// Only when asked for, and only on a start somebody asked for: an auto-restart after a crash or the
    /// app opening has nobody in front of it to notice that a library changed under the server.
    /// </remarks>
    /// <param name="config">The server about to start.</param>
    /// <param name="isAutoRestart">True when nobody is sitting in front of the app.</param>
    public static bool ShouldRunOnStart(ServerConfig config, bool isAutoRestart) =>
        config.AutoUpdateLibraries && !isAutoRestart && Applies(config);

    /// <summary>Whether this server has anything a library update could apply to.</summary>
    public static bool Applies(ServerConfig config) =>
        ServerTypeCatalog.HasContent(config.Type) && !ServerTypeCatalog.IsNative(config.Type) &&
        !string.IsNullOrEmpty(config.GameVersion);

    /// <summary>
    /// The enabled jars among <paramref name="files"/> that are libraries.
    /// </summary>
    /// <remarks>
    /// Enabled only: a library somebody switched off is switched off on purpose, and updating it would
    /// leave a jar on disk that the user has not looked at in a while.
    /// </remarks>
    /// <param name="files">The files of the content folder.</param>
    /// <param name="read">What a jar says about itself.</param>
    internal static IReadOnlyList<string> LibraryJars(IEnumerable<string> files,
        Func<string, ContentManifest.Manifest> read)
    {
        var found = new List<string>();
        foreach (var file in files)
        {
            if (file.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)) continue;

            try
            {
                if (CleanupAdvisor.IsLibrary(read(file), storeCategories: null)) found.Add(file);
            }
            catch { /* a jar that cannot be read is left alone */ }
        }
        return found;
    }

    /// <summary>
    /// Checks the libraries and replaces the ones with a newer compatible version.
    /// </summary>
    /// <param name="ct">Cancels the checks and the downloads.</param>
    public async Task<Result> RunAsync(CancellationToken ct)
    {
        var folder = ContentManifest.FolderOf(_config);
        var libraries = Directory.Exists(folder)
            ? LibraryJars(InstalledContentIndex.ContentFiles(folder),
                jar => _index.Manifests.Read(jar, _config.Type))
            : [];
        if (libraries.Count == 0) return new Result(CouldAsk: true, [], []);

        var rows = libraries
            .Select(f => new ModItem(f, ContentReplacement.DisplayName(f), isEnabled: true))
            .ToList();

        var check = await _updater.CheckAsync(rows, ct);
        if (!check.CouldAsk) return new Result(CouldAsk: false, [], []);

        var queue = rows.Where(r => r.Update is not null).ToList();
        if (queue.Count == 0) return new Result(CouldAsk: true, [], []);

        var result = await _updater.UpdateAllAsync(queue, new Progress<string>(_ => { }), ct);

        // A row is cleared of its update only once it was applied, so what is left was not.
        var updated = queue.Where(r => r.Update is null).Select(r => r.FileName).ToList();
        return new Result(CouldAsk: true, updated, result.Failed);
    }

    /// <summary>The console line a run leaves, or null when there is nothing worth saying.</summary>
    public static string? Describe(Result result)
    {
        if (!result.CouldAsk) return Localizer.Get("Msg_LibrariesCheckFailed");
        if (result.IsQuiet) return null;

        return result.Failed.Count == 0
            ? Localizer.Format("Msg_LibrariesUpdatedFmt", result.Updated.Count,
                string.Join(", ", result.Updated))
            : Localizer.Format("Msg_LibrariesPartialFmt", result.Updated.Count, result.Failed.Count,
                string.Join(", ", result.Failed));
    }
}
