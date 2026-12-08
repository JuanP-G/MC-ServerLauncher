using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using McServerLauncher.Localization;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace McServerLauncher.Services;

/// <summary>
/// Reads the signed list of releases of Horizon, a Minecraft server written in Rust
/// (<see href="https://gitlab.com/horizon-rust/horizon"/>).
/// </summary>
/// <remarks>
/// <para>
/// Horizon publishes Nightly builds only and removes old ones from its host, so the app cannot carry
/// one build's hash inside it. What it carries is the key: the project signs, with Ed25519, a list
/// naming every offered build and the size and SHA-256 of each file. The host only serves bytes.
/// </para>
/// <para>
/// A list is refused when no signature on it is the pinned key's, and when it is older than one this
/// computer has already accepted: a signature stays valid for ever, so without that second rule an
/// old list, with an old and possibly flawed build, could be served as today's. If Horizon changes
/// its key, installing stops until the app is updated.
/// </para>
/// </remarks>
public partial class HorizonReleases
{
    private const string ListUrl = "https://dl.playhorizon.dev/dist/releases.json";

    /// <summary>The project's release key, from its <c>packaging/server/releases-list-keys.txt</c>.</summary>
    internal const string ReleaseKey = "m++JJAsVOqwwVfOArWR4yvwctB7mxJbeapvFs2ZcUfw=";

    /// <summary>What every signature of the list covers, before the payload's own bytes.</summary>
    internal const string SignedPrefix = "horizon dist v2 releases\n";

    private const long MaxListBytes = 4L << 20;

    /// <summary>No archive is anywhere near this; it bounds what the list can ask the disk for.</summary>
    internal const long MaxArchiveBytes = 600L << 20;

    private static readonly HttpClient Http = AppHttp.Create(TimeSpan.FromMinutes(2));

    private readonly byte[] _key;
    private readonly string _recordPath;

    public HorizonReleases() : this(Convert.FromBase64String(ReleaseKey), AppPaths.In("horizon", "list.json"))
    {
    }

    internal HorizonReleases(byte[] key, string recordPath)
    {
        _key = key;
        _recordPath = recordPath;
    }

    /// <summary>One Nightly, narrowed to the archive this computer runs.</summary>
    /// <param name="Tag">"nightly-2026-12-06-11cd443".</param>
    /// <param name="FileName">The archive, "horizon-windows-x64.zip".</param>
    /// <param name="Url">Where to download it.</param>
    /// <param name="Sha256">Its hash, from the signed list.</param>
    /// <param name="Size">Its size in bytes, from the signed list.</param>
    public record HorizonRelease(string Tag, string FileName, string Url, string Sha256, long Size);

    /// <summary>The last list accepted here, to refuse anything older.</summary>
    internal sealed record Accepted(long Epoch, long Seq, string Digest);

    /// <summary>The newest Nightly with a build for this computer.</summary>
    /// <exception cref="UserFacingException">
    /// The list cannot be trusted, is older than one already seen, or has nothing for this system.
    /// </exception>
    public async Task<HorizonRelease> GetLatestAsync(CancellationToken ct = default)
    {
        var assets = AssetNamesFor(CurrentOs(), RuntimeInformation.OSArchitecture);
        if (assets.Length == 0) throw new UserFacingException(Localizer.Get("Msg_HorizonNoBuild"));

        var envelope = await AppHttp.GetStringCappedAsync(Http, ListUrl, MaxListBytes, ct);
        return Accept(envelope, assets);
    }

    /// <summary>Checks a list, remembers it, and picks the newest build with one of <paramref name="assets"/>.</summary>
    internal HorizonRelease Accept(string envelope, params string[] assets)
    {
        var payload = VerifiedPayload(envelope, _key);
        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (root.GetProperty("format").GetInt32() != 2 || root.GetProperty("role").GetString() != "releases")
                throw Untrusted();

            var seen = new Accepted(root.GetProperty("epoch").GetInt64(), root.GetProperty("seq").GetInt64(),
                Convert.ToHexString(SHA256.HashData(payload)));
            RequireNotOlder(seen);

            var release = Pick(root, assets) ?? throw new UserFacingException(Localizer.Get("Msg_HorizonNoBuild"));

            Directory.CreateDirectory(Path.GetDirectoryName(_recordPath)!);
            AtomicJsonFile.Write(_recordPath, seen);
            return release;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException
                                       or InvalidOperationException and not UserFacingException)
        {
            throw new UserFacingException(Localizer.Get("Msg_HorizonBadList"), ex);
        }
    }

    /// <summary>The payload of an envelope, only if one of its signatures is <paramref name="key"/>'s.</summary>
    internal static byte[] VerifiedPayload(string envelope, byte[] key)
    {
        try
        {
            using var doc = JsonDocument.Parse(envelope);
            var payload = Convert.FromBase64String(doc.RootElement.GetProperty("payload").GetString()!);
            byte[] message = [.. Encoding.ASCII.GetBytes(SignedPrefix), .. payload];
            var publicKey = new Ed25519PublicKeyParameters(key);

            foreach (var line in doc.RootElement.GetProperty("signatures").EnumerateArray())
            {
                var signature = Convert.FromBase64String(line.GetString()!);
                var verifier = new Ed25519Signer();
                verifier.Init(false, publicKey);
                verifier.BlockUpdate(message, 0, message.Length);
                if (verifier.VerifySignature(signature)) return payload;
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException
                                       or InvalidOperationException or ArgumentException)
        {
            throw new UserFacingException(Localizer.Get("Msg_HorizonBadList"), ex);
        }

        throw Untrusted();
    }

    private void RequireNotOlder(Accepted seen)
    {
        var (last, outcome) = AtomicJsonFile.Load<Accepted>(_recordPath);

        // A record that is there but cannot be read is not the same as none: going on would drop
        // the one thing that stops an old list.
        if (outcome == AtomicJsonFile.LoadOutcome.Unreadable) throw Untrusted();
        if (last is null) return;

        var newer = seen.Epoch > last.Epoch || (seen.Epoch == last.Epoch && seen.Seq > last.Seq);
        var same = seen == last;
        if (!newer && !same) throw new UserFacingException(Localizer.Get("Msg_HorizonOldList"));
    }

    /// <summary>
    /// The newest dated Nightly that has one of the files, the first of <paramref name="assets"/> it
    /// has; of one day's Nightlies, the later listed.
    /// </summary>
    private static HorizonRelease? Pick(JsonElement root, string[] assets)
    {
        var bases = root.GetProperty("bases").EnumerateArray()
            .Select(b => b.GetString()!)
            .Where(b => AppHttp.IsAllowedUrl(Expand(b, "t", "f"), TrustedHosts.Horizon))
            .ToList();
        if (bases.Count == 0) throw Untrusted();

        HorizonRelease? best = null;
        var bestDate = DateOnly.MinValue;
        foreach (var entry in root.GetProperty("tags").EnumerateArray())
        {
            var tag = entry.GetProperty("tag").GetString()!;
            var match = NightlyTag().Match(tag);
            if (!match.Success ||
                !DateOnly.TryParseExact(match.Groups["date"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date) ||
                date < bestDate)
                continue;

            var files = entry.GetProperty("files").EnumerateArray().ToList();
            foreach (var asset in assets)
            {
                var file = files.FirstOrDefault(f => f.GetProperty("name").GetString() == asset);
                if (file.ValueKind == JsonValueKind.Undefined) continue;

                var sha256 = file.GetProperty("sha256").GetString()!;
                var size = file.GetProperty("size").GetInt64();
                if (!Sha256Hex().IsMatch(sha256) || size <= 0 || size > MaxArchiveBytes) throw Untrusted();

                best = new HorizonRelease(tag, asset, Expand(bases[0], tag, asset), sha256, size);
                bestDate = date;
                break;
            }
        }
        return best;
    }

    private static string Expand(string template, string tag, string file) =>
        template.Replace("{tag}", tag).Replace("{file}", file);

    private static UserFacingException Untrusted() => new(Localizer.Get("Msg_HorizonBadList"));

    /// <summary>The operating systems Horizon publishes a build for.</summary>
    public enum Os
    {
        Windows,
        Linux,
        MacOs
    }

    private static Os? CurrentOs() =>
        OperatingSystem.IsWindows() ? Os.Windows
        : OperatingSystem.IsLinux() ? Os.Linux
        : OperatingSystem.IsMacOS() ? Os.MacOs
        : null;

    /// <summary>The archives a system can run, best first; none when the app has nothing to offer it.</summary>
    /// <remarks>
    /// The same choice as the project's own install scripts. Windows on ARM runs the x64 build under
    /// emulation when a release has no ARM one. The macOS names are the scripts'; the list of
    /// 2026-12-07 offered no macOS archive.
    /// </remarks>
    internal static string[] AssetNamesFor(Os? os, Architecture architecture) => (os, architecture) switch
    {
        (Os.Windows, Architecture.X64) => ["horizon-windows-x64.zip"],
        (Os.Windows, Architecture.Arm64) => ["horizon-windows-arm64.zip", "horizon-windows-x64.zip"],
        (Os.Linux, Architecture.X64) => ["horizon-server-linux-x86_64.tar.gz", "horizon-linux-x86_64.tar.gz"],
        (Os.MacOs, Architecture.Arm64) => ["horizon-macos-arm64.zip"],
        (Os.MacOs, Architecture.X64) => ["horizon-macos-x64.zip"],
        _ => []
    };

    // The tag becomes a folder name and part of an address: nothing but this shape.
    [GeneratedRegex(@"^nightly-(?<date>\d{4}-\d{2}-\d{2})-[0-9a-f]{6,40}\z")]
    private static partial Regex NightlyTag();

    [GeneratedRegex(@"^[0-9a-f]{64}\z")]
    private static partial Regex Sha256Hex();
}
