using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>One file a pack asks to be downloaded.</summary>
/// <param name="Path">Where it goes, relative to the server folder, with <c>/</c> as separator.</param>
/// <param name="Downloads">The addresses it may be fetched from, in the order to try them.</param>
/// <param name="Sha512">The checksum the pack publishes for it.</param>
public sealed record MrpackFile(string Path, IReadOnlyList<string> Downloads, string Sha512);

/// <summary>What a <c>.mrpack</c> says a server needs.</summary>
/// <param name="Name">The pack's name, as its author wrote it.</param>
/// <param name="VersionId">The pack's own version.</param>
/// <param name="Type">The kind of server it runs on.</param>
/// <param name="GameVersion">The Minecraft version it is for.</param>
/// <param name="LoaderVersion">The exact loader version it pins; empty for a vanilla pack.</param>
/// <param name="Files">The files a server downloads. Those the pack marks as client-only are left out.</param>
public sealed record MrpackIndex(
    string Name, string VersionId, ServerType Type, string GameVersion, string LoaderVersion,
    IReadOnlyList<MrpackFile> Files);

/// <summary>
/// Reads Modrinth's modpack format: a zip with a <c>modrinth.index.json</c> and override folders.
/// </summary>
/// <remarks>
/// <para>
/// A pack is a file somebody else made, possibly picked from disk, and everything in it ends up as a
/// path to write or an address to fetch. So all of it is checked here, before anything is touched:
/// a pack with one bad entry is refused whole rather than installed in part.
/// </para>
/// <para>
/// Quilt packs are refused because the app makes no Quilt servers, and so is a dependency this does
/// not know: ignoring it would install a server that is missing whatever it named.
/// </para>
/// </remarks>
public static class Mrpack
{
    internal const string IndexName = "modrinth.index.json";

    private const long MaxIndexBytes = 8L << 20;
    private const int MaxFiles = 5000;

    /// <summary>The loaders a pack can name, and the server each one means.</summary>
    private static readonly Dictionary<string, ServerType> Loaders = new(StringComparer.Ordinal)
    {
        ["fabric-loader"] = ServerType.Fabric,
        ["forge"] = ServerType.Forge,
        ["neoforge"] = ServerType.NeoForge,
    };

    /// <summary>Reads and checks the index of the pack at <paramref name="packPath"/>.</summary>
    /// <exception cref="UserFacingException">The file is not a pack this app can install.</exception>
    public static MrpackIndex Read(string packPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(packPath);
            var entry = zip.GetEntry(IndexName) ?? throw Unreadable();

            using var buffer = new MemoryStream();
            using (var stream = entry.Open())
                Copy(stream, buffer, MaxIndexBytes);

            using var doc = JsonDocument.Parse(buffer.ToArray());
            return Parse(doc.RootElement);
        }
        // Whatever a file somebody else made can do to a parser: a number too big, a value of the wrong
        // kind, a missing key, a broken zip. None of it is for the person to read as an internal error.
        catch (Exception ex) when (ex is not UserFacingException &&
                                   ex is InvalidDataException or JsonException or InvalidOperationException
                                       or KeyNotFoundException or FormatException or OverflowException
                                       or ArgumentException or NotSupportedException)
        {
            throw new UserFacingException(Localizer.Get("Msg_PackUnreadable"), ex);
        }
    }

    private static MrpackIndex Parse(JsonElement root)
    {
        if (root.GetProperty("formatVersion").GetInt32() != 1 || Text(root, "game") != "minecraft")
            throw Unreadable();

        var type = ServerType.Vanilla;
        var loaderVersion = string.Empty;
        var gameVersion = string.Empty;
        foreach (var dependency in root.GetProperty("dependencies").EnumerateObject())
        {
            var version = dependency.Value.GetString();
            // Both go into download addresses and folder names later on.
            if (!IsVersion(version)) throw Unreadable();

            if (dependency.Name == "minecraft")
                gameVersion = version!;
            else if (Loaders.TryGetValue(dependency.Name, out var loader) && type == ServerType.Vanilla)
                (type, loaderVersion) = (loader, version!);
            else
                throw new UserFacingException(
                    Localizer.Format("Msg_PackUnsupportedFmt", dependency.Name));
        }

        if (gameVersion.Length == 0) throw Unreadable();

        // A NeoForge build carries its Minecraft version in its number. One for another version
        // installs perfectly and then will not start; the builds for 1.20.1 are numbered like
        // Forge's and the app's installer cannot fetch them. Said now, not after the downloads.
        if (type == ServerType.NeoForge && NeoForgeVersions.MinecraftVersionOf(loaderVersion) != gameVersion)
            throw new UserFacingException(
                Localizer.Format("Msg_PackUnsupportedFmt", $"NeoForge {loaderVersion} ({gameVersion})"));

        var list = root.GetProperty("files");
        if (list.GetArrayLength() > MaxFiles) throw new UserFacingException(Localizer.Get("Msg_PackTooBig"));

        var files = new List<MrpackFile>();
        foreach (var file in list.EnumerateArray())
        {
            // "unsupported" on the server is how a pack says a file is for players only.
            if (file.TryGetProperty("env", out var env) && env.ValueKind == JsonValueKind.Object &&
                env.TryGetProperty("server", out var server) && server.GetString() == "unsupported")
                continue;

            var path = SafeRelativePath(Text(file, "path"));
            var sha512 = Text(file.GetProperty("hashes"), "sha512");
            var downloads = file.GetProperty("downloads").EnumerateArray()
                .Select(u => u.GetString())
                .Where(u => AppHttp.IsAllowedUrl(u, TrustedHosts.ModpackFiles))
                .Select(u => u!)
                .ToList();

            if (string.IsNullOrWhiteSpace(sha512) || downloads.Count == 0)
                throw new UserFacingException(Localizer.Format("Msg_PackBadDownloadFmt", path));

            files.Add(new MrpackFile(path, downloads, sha512));
        }

        return new MrpackIndex(Text(root, "name"), Text(root, "versionId"), type, gameVersion,
            loaderVersion, files);
    }

    /// <summary>
    /// <paramref name="path"/> with <c>/</c> separators, if every part of it is a plain file name.
    /// </summary>
    /// <remarks>
    /// Each segment passes <see cref="AtomicDownload.IsSafeFileName"/>, which refuses <c>..</c>, a
    /// drive letter, device names and names Windows would store differently. A leading separator
    /// leaves an empty first segment, refused the same way.
    /// </remarks>
    /// <exception cref="UserFacingException">The path could leave the folder or not be stored as written.</exception>
    internal static string SafeRelativePath(string path)
    {
        var segments = path.Split('/', '\\');
        if (!segments.All(AtomicDownload.IsSafeFileName))
            throw new UserFacingException(Localizer.Format("Msg_PackUnsafePathFmt", path));

        return string.Join('/', segments);
    }

    /// <summary>Copies up to <paramref name="limit"/> bytes and fails past it, whatever the zip claims.</summary>
    internal static long Copy(Stream source, Stream destination, long limit)
    {
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            total += read;
            if (total > limit) throw new UserFacingException(Localizer.Get("Msg_PackTooBig"));
            destination.Write(buffer, 0, read);
        }

        return total;
    }

    private static bool IsVersion(string? version) =>
        !string.IsNullOrEmpty(version) && version.Length <= 64 && !version.Contains("..") &&
        version.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '+' or '_');

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.GetString() ?? string.Empty : string.Empty;

    private static UserFacingException Unreadable() => new(Localizer.Get("Msg_PackUnreadable"));
}
