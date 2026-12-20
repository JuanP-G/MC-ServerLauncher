using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Models.Modrinth;

namespace McServerLauncher.Services;

/// <summary>The server a pack has to fit: only a pack for its loader and game version can be added.</summary>
/// <param name="Type">The server's type.</param>
/// <param name="GameVersion">The Minecraft version it runs.</param>
public sealed record PackTarget(ServerType Type, string GameVersion)
{
    /// <summary>The name Modrinth files the loader under.</summary>
    public string Loader => Type.ToString().ToLowerInvariant();

    /// <summary>Whether <paramref name="pack"/> was made for this server.</summary>
    public bool Fits(MrpackIndex pack) =>
        pack.Type == Type && string.Equals(pack.GameVersion, GameVersion, StringComparison.OrdinalIgnoreCase);
}

/// <summary>One modpack in a search.</summary>
public sealed record ModpackHit(string ProjectId, string Title, string Description, string? IconUrl,
    long Downloads, IReadOnlyList<string> Loaders);

/// <summary>One version of a modpack that can be installed.</summary>
/// <param name="VersionId">Modrinth's id for the version.</param>
/// <param name="Number">The number its author gave it.</param>
/// <param name="Summary">Which game and loader Modrinth files it under. Only a label: what is
/// installed is what <see cref="Mrpack.Read"/> finds in the file.</param>
/// <param name="VersionType">"release", "beta" or "alpha".</param>
/// <param name="FileName">The <c>.mrpack</c> file's name.</param>
/// <param name="Url">Where it is downloaded from.</param>
/// <param name="Sha512">The hash Modrinth publishes for it.</param>
/// <param name="Size">Its size in bytes.</param>
public sealed record ModpackVersion(string VersionId, string Number, string Summary, string VersionType,
    string FileName, string Url, string? Sha512, long Size);

/// <summary>
/// Finds modpacks on Modrinth and brings a chosen version's <c>.mrpack</c> home. UI-free, so what a
/// screen shows is what a test can read.
/// </summary>
public sealed class ModpackCatalog
{
    private static readonly string[] Supported = ["fabric", "forge", "neoforge"];

    private readonly ModrinthService _modrinth;
    private readonly MrpackInstaller _installer;

    public ModpackCatalog(ModrinthService? modrinth = null, MrpackInstaller? installer = null)
    {
        _modrinth = modrinth ?? new ModrinthService();
        _installer = installer ?? new MrpackInstaller(modrinth: _modrinth);
    }

    /// <summary>
    /// The first page of what matches. An empty query is the popular ones.
    /// </summary>
    /// <param name="query">What the person typed.</param>
    /// <param name="server">When given, only packs for this loader and game version are looked for.</param>
    /// <param name="ct">Cancels the search.</param>
    public async Task<IReadOnlyList<ModpackHit>> SearchAsync(string query, PackTarget? server = null,
        CancellationToken ct = default)
    {
        var page = await _modrinth.SearchModpacksAsync(query.Trim(), loader: server?.Loader,
            gameVersion: server?.GameVersion, ct: ct);
        return page?.Hits
                   .Select(h => new ModpackHit(h.ProjectId, h.Title, h.Description, h.IconUrl, h.Downloads,
                       h.Categories.Where(c => Supported.Contains(c)).ToList()))
                   .ToList()
               ?? throw new UserFacingException(Localizer.Get("Msg_PackSearchFailed"));
    }

    /// <summary>
    /// The versions that carry a <c>.mrpack</c> for a loader the app can install, newest first, with
    /// finished releases ahead of betas and alphas.
    /// </summary>
    public async Task<IReadOnlyList<ModpackVersion>> VersionsAsync(string projectId,
        PackTarget? server = null, CancellationToken ct = default)
    {
        var versions = await _modrinth.GetModpackVersionsAsync(projectId, ct)
                       ?? throw new UserFacingException(Localizer.Get("Msg_PackSearchFailed"));

        return versions
            .Where(v => v.Loaders.Any(Supported.Contains))
            .Where(v => server is null ||
                        (v.Loaders.Contains(server.Loader) && v.GameVersions.Contains(server.GameVersion)))
            .Select(v => (Version: v, File: v.Files.FirstOrDefault(f =>
                f.Filename.EndsWith(".mrpack", StringComparison.OrdinalIgnoreCase))))
            .Where(x => x.File is not null)
            .OrderBy(x => x.Version.VersionType == "release" ? 0 : 1)
            .ThenByDescending(x => x.Version.DatePublished)
            .Select(x => new ModpackVersion(x.Version.Id, x.Version.VersionNumber,
                Describe(x.Version), x.Version.VersionType ?? "release",
                x.File!.Filename, x.File.Url, x.File.Hashes?.Sha512, x.File.Size))
            .ToList();
    }

    /// <summary>
    /// Downloads the pack file into <paramref name="folder"/>, checked against Modrinth's hash.
    /// </summary>
    /// <returns>The path of the file.</returns>
    public async Task<string> DownloadAsync(ModpackVersion version, string folder,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(folder);
        var path = AtomicDownload.PathIn(folder, version.FileName, ".mrpack");
        await _modrinth.DownloadModAsync(version.Url, path, version.Sha512, null, null, ct);
        return path;
    }

    /// <summary>A pack file that has been read, and what it says before a server is made from it.</summary>
    public sealed record LoadedPack(string Path, MrpackIndex Index, MrpackInstaller.PackPreview Preview);

    /// <summary>
    /// Reads a <c>.mrpack</c> from disk. What the file declares, not what Modrinth filed it under,
    /// decides the type and the versions.
    /// </summary>
    /// <exception cref="UserFacingException">The file is not a pack this app can install.</exception>
    public async Task<LoadedPack> OpenAsync(string path, CancellationToken ct = default)
    {
        var index = await Task.Run(() => Mrpack.Read(path), ct);
        return new LoadedPack(path, index, await _installer.PreviewAsync(path, index, ct));
    }

    /// <summary>Downloads a version into <paramref name="folder"/> and reads it.</summary>
    public async Task<LoadedPack> LoadAsync(ModpackVersion version, string folder,
        CancellationToken ct = default) =>
        await OpenAsync(await DownloadAsync(version, folder, ct), ct);

    private static string Describe(VersionResult v)
    {
        var game = v.GameVersions.Count > 0 ? v.GameVersions[^1] : "?";
        var loader = v.Loaders.FirstOrDefault(Supported.Contains) ?? "?";
        return $"Minecraft {game} · {char.ToUpperInvariant(loader[0])}{loader[1..]}";
    }
}
