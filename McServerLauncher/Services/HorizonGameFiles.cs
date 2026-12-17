using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>
/// The pieces of Minecraft that Horizon's preparer reads besides the server jar (the client jar, its
/// libraries and the asset index), for a computer whose official launcher does not have them.
/// </summary>
/// <remarks>
/// <para>
/// The launcher's copy is used when it is complete, and is only ever read. Otherwise the files are
/// downloaded from Mojang into the app's own folder, each checked against the SHA-1 that the version
/// JSON gives, which itself was checked against the one the Horizon build asks for.
/// </para>
/// <para>
/// Of the assets only the index is needed: a server is prepared without a single sound, texture or
/// translation.
/// </para>
/// </remarks>
internal static class HorizonGameFiles
{
    /// <summary>One of Mojang's files, and where it goes inside the app's cache.</summary>
    internal sealed record GameFile(string Url, string Sha1, long Size, string Path);

    /// <summary>What a version JSON says the preparer will read.</summary>
    internal sealed record Wanted(GameFile Client, GameFile AssetIndex, IReadOnlyList<GameFile> Libraries)
    {
        public IEnumerable<GameFile> All => [Client, AssetIndex, .. Libraries];
    }

    private const string LibrariesFolder = "libraries";

    /// <summary>Reads the files wanted on <paramref name="os"/> from Mojang's version JSON.</summary>
    /// <param name="versionJson">The JSON's text.</param>
    /// <param name="os">Mojang's name for the system: <c>windows</c>, <c>linux</c> or <c>osx</c>.</param>
    /// <param name="arch">Mojang's name for the processor, which its rules only give for some.</param>
    internal static Wanted Read(string versionJson, string os, string arch)
    {
        try
        {
            using var doc = JsonDocument.Parse(versionJson);
            var root = doc.RootElement;

            var index = root.GetProperty("assetIndex");
            var libraries = new List<GameFile>();
            foreach (var library in root.GetProperty("libraries").EnumerateArray())
            {
                if (!Applies(library, os, arch)
                    || !library.GetProperty("downloads").TryGetProperty("artifact", out var artifact))
                    continue;
                libraries.Add(FileOf(artifact, LibrariesFolder + "/" + artifact.GetProperty("path").GetString()));
            }

            return new Wanted(
                FileOf(root.GetProperty("downloads").GetProperty("client"), "client.jar"),
                FileOf(index, "assets/indexes/" + index.GetProperty("id").GetString() + ".json"),
                libraries);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException
                                       or FormatException)
        {
            throw new UserFacingException(Localizer.Get("Msg_HorizonBadGameList"));
        }
    }

    private static GameFile FileOf(JsonElement download, string path)
    {
        // The path becomes a file name on this computer: nothing that could leave the cache.
        if (path.Split('/').Any(part => part.Length == 0 || part is "." or ".." || part.IndexOfAny(['\\', ':']) >= 0))
            throw new UserFacingException(Localizer.Get("Msg_HorizonBadGameList"));

        return new GameFile(
            download.GetProperty("url").GetString() ?? string.Empty,
            download.GetProperty("sha1").GetString() ?? string.Empty,
            download.GetProperty("size").GetInt64(),
            path);
    }

    /// <summary>Mojang's rules: with none the library is for everyone, otherwise the last that matches decides.</summary>
    private static bool Applies(JsonElement library, string os, string arch)
    {
        if (!library.TryGetProperty("rules", out var rules)) return true;

        var allowed = false;
        foreach (var rule in rules.EnumerateArray())
        {
            if (rule.TryGetProperty("os", out var system)
                && (system.TryGetProperty("name", out var name) && name.GetString() != os
                    || system.TryGetProperty("arch", out var processor) && processor.GetString() != arch))
                continue;
            allowed = rule.GetProperty("action").GetString() == "allow";
        }
        return allowed;
    }

    /// <summary>Where the official launcher keeps the game, or what Horizon's own variable says.</summary>
    internal static string LauncherFolder()
    {
        var chosen = Environment.GetEnvironmentVariable("HORIZON_MINECRAFT_DIR");
        if (!string.IsNullOrWhiteSpace(chosen)) return chosen;

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
        return OperatingSystem.IsMacOS()
            ? Path.Combine(home, "Library", "Application Support", "minecraft")
            : Path.Combine(home, ".minecraft");
    }

    internal static (string Os, string Arch) ThisSystem() =>
        (OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "osx" : "linux",
         RuntimeInformation.OSArchitecture switch
         {
             Architecture.X86 => "x86",
             Architecture.Arm64 => "arm64",
             _ => "x86_64",
         });

    /// <summary>Whether the official launcher already has all of it, for this exact version.</summary>
    /// <remarks>
    /// The client jar is compared by its hash. The index is only looked for, since Mojang republishes
    /// it and the preparer accepts several; the libraries too, which the preparer checks itself.
    /// </remarks>
    internal static async Task<bool> LauncherHasAsync(Wanted wanted, string launcher, string version,
        CancellationToken ct = default)
    {
        var client = Path.Combine(launcher, "versions", version, version + ".jar");
        return wanted.Libraries.Append(wanted.AssetIndex).All(f => File.Exists(Path.Combine(launcher, f.Path)))
               && await IsAsync(client, wanted.Client.Sha1, ct);
    }

    /// <summary>Downloads into <paramref name="cache"/> what is not there yet, saying how far it is.</summary>
    internal static async Task DownloadAsync(Wanted wanted, string cache, Func<GameFile, string, Task> fetch,
        IProgress<double>? progress, CancellationToken ct = default)
    {
        var total = Math.Max(1, wanted.All.Sum(f => f.Size));
        var done = 0L;
        foreach (var file in wanted.All)
        {
            ct.ThrowIfCancellationRequested();
            var path = Path.Combine(cache, file.Path);
            if (!await IsAsync(path, file.Sha1, ct))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await fetch(file, path);
            }
            done += file.Size;
            progress?.Report((double)done / total);
        }
    }

    /// <summary>One file from Mojang, refused unless it is the one its hash names.</summary>
    internal static Task FetchAsync(HttpClient http, GameFile file, string path, CancellationToken ct) =>
        VerifiedJarDownload.ToFileAsync(http, file.Url, path, file.Sha1, HashAlgorithmName.SHA1, log: null,
            TrustedHosts.MojangGame, requireChecksum: true, ct);

    /// <summary>What to tell the preparer so that it reads the cache and not the launcher.</summary>
    internal static string[] PreparerArguments(string cache) =>
    [
        "--minecraft-dir", cache,
        "--client-jar", Path.Combine(cache, "client.jar"),
        "--libraries-dir", Path.Combine(cache, LibrariesFolder),
        "--assets-dir", Path.Combine(cache, "assets"),
    ];

    private static async Task<bool> IsAsync(string path, string sha1, CancellationToken ct) =>
        File.Exists(path)
        && string.Equals(await DownloadVerifier.ComputeHashAsync(path, HashAlgorithmName.SHA1, ct), sha1,
            StringComparison.OrdinalIgnoreCase);
}
