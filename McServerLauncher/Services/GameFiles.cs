using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>The pictures and names of one Minecraft version, on this computer.</summary>
/// <param name="Pack">A zip with the textures, the models, the advancements and the English names.</param>
/// <param name="Language">The names in another language, or null when there are none.</param>
internal sealed record GameFilePaths(string Pack, string? Language);

/// <summary>
/// Gets what Minecraft's blocks, items and mobs look like and are called, which only the game itself
/// has: a server knows them by their id.
/// </summary>
/// <remarks>
/// <para>
/// They are not the app's to ship, so they come from Mojang, once per version, and stay in the app's
/// own folder. The game's jar is tens of megabytes and nearly all of it is code; what is kept is a zip
/// of a couple. When the official launcher has that version the jar is read from there and nothing is
/// downloaded.
/// </para>
/// <para>
/// The other languages are not in the jar but in the game's assets, each a file named by its own hash.
/// </para>
/// </remarks>
internal static class GameFiles
{
    private const string AssetsHost = "https://resources.download.minecraft.net/";

    /// <summary>Two and a half times today's jar. It only stops one that never ends.</summary>
    private const long MaxJarBytes = 120L << 20;

    private static readonly HttpClient Http = AppHttp.Create(TimeSpan.FromMinutes(15));

    /// <summary>One download at a time for each version and language, however many profiles ask for it.</summary>
    private static readonly ConcurrentDictionary<string, Lazy<Task<GameFilePaths>>> Running = new();

    /// <summary>The files of a version, downloaded if they are not here yet.</summary>
    /// <param name="version">A game version, such as "1.21.1".</param>
    /// <param name="language">The game's code for a language, such as "es_es".</param>
    public static async Task<GameFilePaths> GetAsync(string version, string language)
    {
        var key = version + "|" + language;
        var task = Running.GetOrAdd(key, _ => new Lazy<Task<GameFilePaths>>(() => FetchAsync(Http, UrlOfAsync,
            AppPaths.In("cache", "game"), version, language)));
        try { return await task.Value; }
        catch
        {
            Running.TryRemove(key, out _);   // no connection now is not no connection for good
            throw;
        }
    }

    private static async Task<string?> UrlOfAsync(string version)
    {
        var (_, versions) = await new MinecraftVersionService().GetVersionsAsync();
        return versions.FirstOrDefault(v => v.Id == version)?.Url;
    }

    /// <summary>The same, with where it all comes from and goes to said by whoever calls.</summary>
    /// <param name="http">What downloads.</param>
    /// <param name="urlOf">Finds where Mojang describes a version. Not asked when nothing is missing.</param>
    /// <param name="folder">Where the files are kept.</param>
    /// <param name="version">A game version.</param>
    /// <param name="language">The game's code for a language.</param>
    internal static async Task<GameFilePaths> FetchAsync(HttpClient http, Func<string, Task<string?>> urlOf,
        string folder, string version, string language)
    {
        var pack = AtomicDownload.PathIn(folder, version + ".zip", ".zip");
        var names = language == "en_us" ? null : AtomicDownload.PathIn(folder, $"{version}.{language}.json", ".json");
        if (File.Exists(pack) && (names is null || File.Exists(names))) return new GameFilePaths(pack, names);

        Directory.CreateDirectory(folder);
        var url = await urlOf(version);
        AppHttp.RequireAllowedUrl(url, TrustedHosts.Mojang);
        var (os, arch) = HorizonGameFiles.ThisSystem();
        var wanted = HorizonGameFiles.Read(
            await AppHttp.GetStringCappedAsync(http, url!, AppHttp.MaxApiBytes, default), os, arch);

        if (!File.Exists(pack)) await MakePackAsync(http, version, wanted.Client, pack);
        if (names is not null && !File.Exists(names) && !await FetchLanguageAsync(http, wanted.AssetIndex, language, names))
            names = null;
        return new GameFilePaths(pack, names);
    }

    private static async Task MakePackAsync(HttpClient http, string version, HorizonGameFiles.GameFile client, string pack)
    {
        var installed = Path.Combine(HorizonGameFiles.LauncherFolder(), "versions", version, version + ".jar");
        if (File.Exists(installed) && string.Equals(client.Sha1,
                await DownloadVerifier.ComputeHashAsync(installed, HashAlgorithmName.SHA1), StringComparison.OrdinalIgnoreCase))
        {
            Trim(installed, pack);
            return;
        }

        var jar = pack + ".jar";
        try
        {
            await DownloadAsync(http, client.Url, jar, client.Sha1, MaxJarBytes, TrustedHosts.Mojang);
            Trim(jar, pack);
        }
        finally
        {
            try { File.Delete(jar); } catch (IOException) { /* the next one writes over it */ }
        }
    }

    /// <summary>Copies the parts of the game's jar that are looked at to a zip of its own.</summary>
    internal static void Trim(string jar, string pack)
    {
        var part = pack + ".part";
        using (var source = ZipFile.OpenRead(jar))
        using (var target = ZipFile.Open(part, File.Exists(part) ? ZipArchiveMode.Update : ZipArchiveMode.Create))
        {
            foreach (var old in target.Mode == ZipArchiveMode.Update ? target.Entries.ToList() : []) old.Delete();
            foreach (var entry in source.Entries.Where(e => IsKept(e.FullName) && e.Length < 4 << 20))
            {
                using var from = entry.Open();
                using var to = target.CreateEntry(entry.FullName).Open();
                from.CopyTo(to);
            }
        }
        File.Move(part, pack, overwrite: true);
    }

    private static bool IsKept(string name) =>
        (name.StartsWith("assets/minecraft/", StringComparison.Ordinal)
         && (name.EndsWith(".png", StringComparison.Ordinal)
             && new[] { "textures/item/", "textures/block/", "textures/entity/" }.Any(f => name.IndexOf(f, StringComparison.Ordinal) == 17)
             || name.EndsWith(".json", StringComparison.Ordinal)
             && new[] { "models/", "items/", "blockstates/", "lang/" }.Any(f => name.IndexOf(f, StringComparison.Ordinal) == 17)))
        || name.StartsWith("data/minecraft/advancement", StringComparison.Ordinal)
           && !name.Contains("/recipes/", StringComparison.Ordinal);

    private static async Task<bool> FetchLanguageAsync(HttpClient http, HorizonGameFiles.GameFile index, string language,
        string path)
    {
        AppHttp.RequireAllowedUrl(index.Url, TrustedHosts.Mojang);
        using var doc = JsonDocument.Parse(await AppHttp.GetStringCappedAsync(http, index.Url, AppHttp.MaxApiBytes, default));
        if (HashOf(doc.RootElement, language) is not { } hash) return false;

        await DownloadAsync(http, $"{AssetsHost}{hash[..2]}/{hash}", path, hash, 8L << 20, TrustedHosts.MojangAssets);
        return true;
    }

    /// <summary>The hash of a language's file, which is also its address; null when it is not one.</summary>
    internal static string? HashOf(JsonElement index, string language) =>
        index.TryGetProperty("objects", out var objects)
        && objects.TryGetProperty($"minecraft/lang/{language}.json", out var file)
        && file.TryGetProperty("hash", out var h) && h.GetString() is { Length: 40 } hash
        && hash.All(char.IsAsciiHexDigit) ? hash : null;

    private static async Task DownloadAsync(HttpClient http, string url, string path, string sha1, long maxBytes,
        string[] hosts)
    {
        AppHttp.RequireAllowedUrl(url, hosts);
        if (string.IsNullOrEmpty(sha1))
            throw new UserFacingException(Localizer.Format("Msg_JarNoChecksumFmt", AtomicDownload.DisplayName(path)));
        using var answer = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        answer.EnsureSuccessStatusCode();
        AppHttp.RequireAllowedFinalUrl(answer, hosts);
        await AtomicDownload.ToFileAsync(answer.Content, path,
            verifyAsync: (part, ct) => DownloadVerifier.VerifyAsync(part, sha1, HashAlgorithmName.SHA1, ct),
            maxBytes: maxBytes);
    }
}
