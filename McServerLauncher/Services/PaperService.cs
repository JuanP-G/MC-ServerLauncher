using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>
/// Downloads the Paper server jar from PaperMC's "fill" API (v3). Paper is a runnable jar, so it
/// launches like vanilla (-jar). Plugins go in the server's plugins/ folder.
/// </summary>
public class PaperService
{
    private const string ApiBase = "https://fill.papermc.io/v3/projects/paper";
    private static readonly HttpClient SharedHttp = AppHttp.Create(TimeSpan.FromMinutes(10));

    private readonly HttpClient _http;

    /// <param name="http">For tests; the app uses the shared client.</param>
    public PaperService(HttpClient? http = null) => _http = http ?? SharedHttp;

    /// <summary>One Paper build, resolved to something downloadable.</summary>
    /// <param name="Build">Paper's own build number for the Minecraft version.</param>
    /// <param name="FileName">The jar's name, kept so the server folder ends up with the real one.</param>
    /// <param name="Url">Direct download.</param>
    /// <param name="Sha256">Paper's published checksum; null only on a build that carries none.</param>
    public record PaperBuild(int Build, string FileName, string Url, string? Sha256);

    /// <summary>
    /// Latest build for a Minecraft version. Prefers the newest STABLE build; if none exist yet
    /// (very new versions only have ALPHA/BETA), falls back to the newest build. Null if unavailable.
    /// </summary>
    public async Task<PaperBuild?> GetLatestBuildAsync(string mcVersion, CancellationToken ct = default)
    {
        string json;
        try
        {
            json = await AppHttp.GetStringCappedAsync(_http, $"{ApiBase}/versions/{Uri.EscapeDataString(mcVersion)}/builds", AppHttp.MaxApiBytes, ct);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;   // Paper has no such version: "no build", not "HTTP 404"
        }
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
            return null;

        // The array is newest-first. Prefer the first STABLE build, else the newest overall.
        JsonElement chosen = root[0];
        foreach (var b in root.EnumerateArray())
        {
            if (b.TryGetProperty("channel", out var ch) && ch.GetString() == "STABLE")
            {
                chosen = b;
                break;
            }
        }

        if (!chosen.TryGetProperty("downloads", out var downloads) ||
            !downloads.TryGetProperty("server:default", out var server))
            return null;

        var build = chosen.TryGetProperty("id", out var idEl) && idEl.TryGetInt32(out var id) ? id : 0;
        var name = server.TryGetProperty("name", out var n) ? n.GetString() : null;
        var url = server.TryGetProperty("url", out var u) ? u.GetString() : null;
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url))
            return null;

        string? sha256 = null;
        if (server.TryGetProperty("checksums", out var checksums)
            && checksums.TryGetProperty("sha256", out var s))
            sha256 = s.GetString();

        return new PaperBuild(build, name, url, sha256);
    }

    public async Task DownloadPaperServerAsync(PaperBuild build, string destPath, IProgress<string>? log,
        CancellationToken ct = default)
    {
        // The link comes out of Paper's API response, and Paper always publishes the SHA-256.
        await VerifiedJarDownload.ToFileAsync(_http, build.Url, destPath, build.Sha256,
            HashAlgorithmName.SHA256, log, TrustedHosts.Paper, requireChecksum: true, ct);
    }
}
