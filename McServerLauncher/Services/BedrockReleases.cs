using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>One published build of the Bedrock server.</summary>
/// <param name="Version">Its version, <c>1.26.71.1</c>.</param>
/// <param name="Url">Where Mojang serves it from.</param>
/// <param name="Preview">Whether it is the test channel's, which only Preview clients can join.</param>
public sealed record BedrockRelease(string Version, string Url, bool Preview);

/// <summary>
/// Finds which Bedrock server Mojang publishes right now, from the list its download page reads.
/// </summary>
/// <remarks>
/// The list names one stable and one preview build for Windows and for Linux and nothing older, so
/// there is no version to choose — only a channel. That is also what players need: phones and
/// consoles update themselves, and a client only joins a server of its own version.
/// </remarks>
public partial class BedrockReleases
{
    private const string LinksUrl =
        "https://net-secondary.web.minecraft-services.net/api/v1.0/download/links";

    private static readonly HttpClient Http = AppHttp.Create(TimeSpan.FromSeconds(30));

    /// <summary>The current build of a channel for this system.</summary>
    /// <exception cref="UserFacingException">Mojang publishes none for this system.</exception>
    public virtual async Task<BedrockRelease> GetLatestAsync(bool preview, CancellationToken ct = default)
    {
        var wanted = DownloadTypeFor(preview, CurrentSystem(), RuntimeInformation.OSArchitecture)
            ?? throw new UserFacingException(Localizer.Get("Msg_BedrockNoBuild"));

        AppHttp.RequireAllowedUrl(LinksUrl, TrustedHosts.BedrockLinks);
        var json = await AppHttp.GetStringCappedAsync(Http, LinksUrl, AppHttp.MaxApiBytes, ct);
        var release = Parse(json, wanted, preview)
            ?? throw new UserFacingException(Localizer.Get("Msg_BedrockNoRelease"));

        AppHttp.RequireAllowedUrl(release.Url, TrustedHosts.BedrockDownloads);
        return release;
    }

    /// <summary>Whether Mojang publishes a build this machine can run.</summary>
    public static bool HasBuildHere =>
        DownloadTypeFor(preview: false, CurrentSystem(), RuntimeInformation.OSArchitecture) is not null;

    /// <summary>Whether <paramref name="offered"/> is a later version than <paramref name="installed"/>.</summary>
    /// <remarks>Compared as numbers: 1.26.9 comes before 1.26.10. One that is not known is older than any.</remarks>
    internal static bool IsNewer(string offered, string? installed) =>
        System.Version.TryParse(offered, out var newer)
        && (!System.Version.TryParse(installed, out var current) || newer > current);

    private static OSPlatform? CurrentSystem() =>
        OperatingSystem.IsWindows() ? OSPlatform.Windows
        : OperatingSystem.IsLinux() ? OSPlatform.Linux
        : null;

    /// <summary>What the list calls the build for a system, or null when there is none.</summary>
    /// <remarks>Mojang builds it for 64-bit Intel and AMD processors only, and never for macOS.</remarks>
    internal static string? DownloadTypeFor(bool preview, OSPlatform? system, Architecture architecture)
    {
        if (system is null || architecture != Architecture.X64) return null;
        return "serverBedrock" + (preview ? "Preview" : string.Empty)
               + (system == OSPlatform.Windows ? "Windows" : "Linux");
    }

    /// <summary>The build named <paramref name="downloadType"/> in the list, or null when it is not there.</summary>
    internal static BedrockRelease? Parse(string json, string downloadType, bool preview)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("result", out var result)
            || result.ValueKind != JsonValueKind.Object
            || !result.TryGetProperty("links", out var links)
            || links.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var link in links.EnumerateArray())
        {
            if (Text(link, "downloadType") != downloadType || Text(link, "downloadUrl") is not { } url) continue;
            var version = FileVersion().Match(url);
            return version.Success ? new BedrockRelease(version.Groups[1].Value, url, preview) : null;
        }
        return null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    [GeneratedRegex(@"/bedrock-server-(\d+(?:\.\d+)+)\.zip$")]
    private static partial Regex FileVersion();
}
