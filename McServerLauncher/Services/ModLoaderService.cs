using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>
/// Installs a mod loader — Fabric, Forge or NeoForge — into a server folder.
/// </summary>
/// <remarks>
/// <para>
/// The three are not installed the same way and cannot be made to be. Fabric publishes a server jar
/// that is downloaded and run as-is; Forge and NeoForge publish an <em>installer</em> that has to be
/// executed with <c>java -jar</c> and leaves behind an args file rather than a runnable jar, which
/// is what <see cref="ForgeInstallResult"/> reports back and <see cref="LoaderPaths"/> knows how to
/// find again.
/// </para>
/// <para>
/// What each download is trusted on differs too, and each case is argued where it is enforced:
/// Fabric's meta endpoint publishes no checksum at all, so its jar is validated structurally
/// instead; Forge's maven publishes a <c>.sha1</c> and NeoForge's a <c>.sha256</c>, both from the
/// same server as the artifact, so the check catches corruption rather than a compromised source —
/// and a missing hash means no install, because what follows is <c>java -jar</c>.
/// </para>
/// </remarks>
public class ModLoaderService
{
    private static readonly HttpClient SharedHttp = AppHttp.Create(TimeSpan.FromMinutes(10));

    private readonly HttpClient _http;

    /// <param name="http">The client to fetch with; the app's own unless a test passes one.</param>
    public ModLoaderService(HttpClient? http = null) => _http = http ?? SharedHttp;

    /// <summary>
    /// A Fabric server jar or a Forge installer is a few MB; this only stops a download that never ends.
    /// </summary>
    private const long MaxLoaderBytes = 300L << 20;


    public virtual async Task<string> GetLatestFabricLoaderVersionAsync(CancellationToken ct = default)
    {
        var json = await AppHttp.GetStringCappedAsync(
            _http, "https://meta.fabricmc.net/v2/versions/loader", AppHttp.MaxApiBytes, ct);
        using var doc = JsonDocument.Parse(json);

        foreach (var element in doc.RootElement.EnumerateArray())
        {
            if (element.TryGetProperty("version", out var versionProp) &&
                element.TryGetProperty("stable", out var stableProp) &&
                stableProp.GetBoolean())
            {
                return RemoteVersion.Require(versionProp.GetString());
            }
        }

        throw new UserFacingException(Localizer.Get("Msg_FabricNoLoader"));
    }

    /// <summary>
    /// Downloads the Fabric server launcher jar. KNOWN LIMITATION: unlike Mojang/Paper/Adoptium/
    /// Modrinth, Fabric's meta endpoint publishes no checksum for this artifact, so a true
    /// integrity check isn't possible without changing the source; TLS is the only transport
    /// protection. As a structural safety net the downloaded jar is opened and required to carry
    /// the install.properties every Fabric server launcher embeds, with exactly the game/loader
    /// versions that were requested — a corrupted or swapped file is deleted and rejected instead
    /// of being executed later.
    /// </summary>
    public virtual async Task DownloadFabricServerAsync(string gameVersion, string loaderVersion,
        string destPath, IProgress<string>? log, CancellationToken ct = default)
    {
        RemoteVersion.Require(gameVersion);
        RemoteVersion.Require(loaderVersion);
        var url =
            $"https://meta.fabricmc.net/v2/versions/loader/{gameVersion}/{loaderVersion}/1.0.0/server/jar";

        log?.Report(Localizer.Get("Msg_DownloadingJar"));

        using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        var totalMb = (resp.Content.Headers.ContentLength ?? 0) / (1024.0 * 1024.0);
        if (totalMb > 0)
        {
            log?.Report(Localizer.Format("Msg_DownloadingJarSize", totalMb.ToString("0.#")));
        }

        // Atomic: the structural check below rejects by deleting, so writing in place would let a
        // dropped connection leave a working server with no jar at all.
        await AtomicDownload.ToFileAsync(resp.Content, destPath,
            verifyAsync: (part, _) =>
            {
                log?.Report(Localizer.Get("Msg_VerifyingJarStructure"));
                ValidateFabricServerJar(part, gameVersion, loaderVersion);
                return Task.CompletedTask;
            },
            ct: ct,
            maxBytes: MaxLoaderBytes);

        log?.Report(Localizer.Get("Msg_DownloadComplete"));
    }

    /// <summary>
    /// Structural validation of a downloaded Fabric server jar (see
    /// <see cref="DownloadFabricServerAsync"/>): it must be a readable jar whose
    /// install.properties matches the requested game and loader versions. On failure the file is
    /// deleted (so a bad download can't linger and get executed) and an exception is thrown.
    /// </summary>
    public static void ValidateFabricServerJar(string jarPath, string expectedGameVersion,
        string expectedLoaderVersion)
    {
        // ReadFabricInstall swallows unreadable/corrupt jars into (null, null), which fails below.
        var (game, loader) = ServerDetectionService.ReadFabricInstall(jarPath);

        if (!string.Equals(game, expectedGameVersion, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(loader, expectedLoaderVersion, StringComparison.OrdinalIgnoreCase))
        {
            FileCleanup.TryDelete(jarPath);
            throw new UserFacingException(Localizer.Format(
                "Msg_FabricJarInvalidFmt", expectedGameVersion, expectedLoaderVersion));
        }
    }

    // --- Forge ---

    /// <summary>
    /// Outcome of a Forge server install: a runnable jar (old Forge) or an args id (modern Forge).
    /// </summary>
    public record ForgeInstallResult(string? JarFile, string? ArgsId);

    /// <summary>
    /// Recommended (or latest) Forge version for a Minecraft version, from Forge's promotions feed.
    /// Returns null if there is no Forge build for that version.
    /// </summary>
    public virtual async Task<string?> GetRecommendedForgeVersionAsync(string mcVersion,
        CancellationToken ct = default)
    {
        var json = await AppHttp.GetStringCappedAsync(
            _http, "https://files.minecraftforge.net/net/minecraftforge/forge/promotions_slim.json",
            AppHttp.MaxApiBytes, ct);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("promos", out var promos))
            return null;

        if (promos.TryGetProperty($"{mcVersion}-recommended", out var rec))
            return RemoteVersion.Require(rec.GetString());
        if (promos.TryGetProperty($"{mcVersion}-latest", out var latest))
            return RemoteVersion.Require(latest.GetString());
        return null;
    }

    /// <summary>
    /// Downloads the Forge installer and runs it with <c>--installServer</c> in <paramref name="folder"/>.
    /// Detects the launch method: modern Forge (1.17+) yields an args file (returns its id), older Forge
    /// yields a runnable <c>forge-*.jar</c> (returns its file name).
    /// </summary>
    public virtual async Task<ForgeInstallResult> InstallForgeServerAsync(string folder, string mcVersion,
        string forgeVersion, string javaPath, IProgress<string>? log, CancellationToken ct = default)
    {
        var fullId = $"{RemoteVersion.Require(mcVersion)}-{RemoteVersion.Require(forgeVersion)}";

        log?.Report(Localizer.Format("Msg_ForgeDownloadingInstaller", forgeVersion));
        await DownloadAndRunInstallerAsync(new Installer(
            Url: "https://maven.minecraftforge.net/net/minecraftforge/forge/" +
                 $"{fullId}/forge-{fullId}-installer.jar",
            // Forge offers nothing stronger than SHA-1.
            Algorithm: HashAlgorithmName.SHA1,
            NoChecksumKey: "Msg_ForgeNoChecksum",
            RunningKey: "Msg_ForgeRunningInstaller"), folder, javaPath, log, ct);

        // Modern Forge: an args file under libraries/.
        if (HasArgsFile(folder, Models.ServerType.Forge, fullId))
            return new ForgeInstallResult(null, fullId);

        // Old Forge (≤1.16.5): a runnable forge jar in the root.
        var jar = Directory.EnumerateFiles(folder, "forge-*.jar")
            .Select(Path.GetFileName)
            .FirstOrDefault(n => n is not null && !n.Contains("installer",
                StringComparison.OrdinalIgnoreCase));
        return new ForgeInstallResult(jar, null);
    }

    // --- NeoForge ---

    private const string NeoForgeMaven = "https://maven.neoforged.net/releases/net/neoforged/neoforge";

    /// <summary>
    /// The NeoForge build to install for a Minecraft version, or null when there is none.
    /// </summary>
    /// <remarks>
    /// NeoForge publishes no equivalent of Forge's promotions feed — just one flat list of every
    /// build, with the Minecraft version encoded inside the build number. The choosing is done by
    /// <see cref="NeoForgeVersions"/>, which is pure and tested; this only fetches the list.
    /// </remarks>
    public virtual async Task<NeoForgeVersions.Choice?> GetNeoForgeVersionAsync(
        string mcVersion, CancellationToken ct = default)
    {
        var json = await AppHttp.GetStringCappedAsync(
            _http, "https://maven.neoforged.net/api/maven/versions/releases/net/neoforged/neoforge",
            AppHttp.MaxApiBytes, ct);

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("versions", out var versions)) return null;

        var all = versions.EnumerateArray()
            .Select(e => e.GetString())
            .Where(v => !string.IsNullOrEmpty(v))
            .Select(v => v!)
            .ToList();

        var choice = NeoForgeVersions.Pick(all, mcVersion);
        if (choice is not null) RemoteVersion.Require(choice.Version);
        return choice;
    }

    /// <summary>
    /// Downloads the NeoForge installer and runs it with <c>--installServer</c>.
    /// </summary>
    /// <remarks>
    /// The same shape as the Forge path, with one difference worth having: NeoForge's maven
    /// publishes a <c>.sha256</c> beside each artifact, so this verifies with SHA-256 rather than
    /// the SHA-1 that is all Forge offers. The trust assumption is otherwise identical — the hash
    /// comes from the same server as the jar, so it protects against a corrupted download, not
    /// against a compromised maven — and, as there, a missing hash means no install at all,
    /// because what follows is <c>java -jar</c>.
    /// </remarks>
    public virtual async Task<ForgeInstallResult> InstallNeoForgeServerAsync(string folder,
        string neoForgeVersion, string javaPath, IProgress<string>? log, CancellationToken ct = default)
    {
        RemoteVersion.Require(neoForgeVersion);

        log?.Report(Localizer.Format("Msg_NeoForgeDownloadingInstaller", neoForgeVersion));
        await DownloadAndRunInstallerAsync(new Installer(
            Url: $"{NeoForgeMaven}/{neoForgeVersion}/neoforge-{neoForgeVersion}-installer.jar",
            Algorithm: HashAlgorithmName.SHA256,
            NoChecksumKey: "Msg_NeoForgeNoChecksum",
            RunningKey: "Msg_NeoForgeRunningInstaller"), folder, javaPath, log, ct);

        // Looked for rather than assumed: if NeoForge ever changes its layout, the caller gets a
        // clear "no args file" instead of a server that installs and then will not start.
        return HasArgsFile(folder, Models.ServerType.NeoForge, neoForgeVersion)
            ? new ForgeInstallResult(null, neoForgeVersion)
            : new ForgeInstallResult(null, null);
    }

    // --- The installer both of them publish ---

    /// <summary>What sets one loader's installer apart from another's.</summary>
    /// <param name="Url">Where it is; its checksum file is the same address plus <c>.sha1</c> or <c>.sha256</c>.</param>
    /// <param name="Algorithm">The strongest checksum its maven publishes.</param>
    /// <param name="NoChecksumKey">What to say when there is none, which stops the install.</param>
    /// <param name="RunningKey">What to say when it is about to run.</param>
    private sealed record Installer(string Url, HashAlgorithmName Algorithm, string NoChecksumKey,
        string RunningKey);

    /// <summary>Downloads an installer, refuses it unless it checks out, runs it and takes it away.</summary>
    private async Task DownloadAndRunInstallerAsync(Installer installer, string folder, string javaPath,
        IProgress<string>? log, CancellationToken ct)
    {
        var installerPath = Path.Combine(folder, installer.Url[(installer.Url.LastIndexOf('/') + 1)..]);
        var checksumUrl = installer.Url + "." + installer.Algorithm.Name!.ToLowerInvariant();

        using (var resp = await _http.GetAsync(installer.Url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();

            // Both checks below run against the temporary copy, so nothing that fails them is ever
            // left behind under a name java could be pointed at.
            await AtomicDownload.ToFileAsync(resp.Content, installerPath,
                verifyAsync: async (part, token) =>
                {
                    // TRUST ASSUMPTION (documented, see architecture.md): neither maven publishes
                    // independent signatures, so the plain-text checksum next to each artifact comes
                    // from the SAME server as the jar — it protects against corruption/truncation,
                    // not against a compromised server. But since this jar is about to be EXECUTED
                    // (java -jar ... --installServer), the check is REQUIRED rather than
                    // best-effort: no readable checksum, no install. Maven repos always publish it,
                    // so a missing one means a broken download path, not a normal condition.
                    var expected = await TryGetRemoteHashAsync(checksumUrl, token);
                    if (string.IsNullOrEmpty(expected))
                        throw new UserFacingException(Localizer.Get(installer.NoChecksumKey));

                    log?.Report(Localizer.Get("Msg_VerifyingChecksum"));
                    await DownloadVerifier.VerifyAsync(part, expected, installer.Algorithm, token);

                    // Structural sanity net before handing the jar to java (same idea as the Fabric
                    // jar validation): it must at least BE an installer.
                    log?.Report(Localizer.Get("Msg_VerifyingJarStructure"));
                    ValidateForgeInstallerJar(part);
                },
                ct: ct,
                maxBytes: MaxLoaderBytes);
        }

        log?.Report(Localizer.Get(installer.RunningKey));
        await RunInstallerAndCleanAsync(installerPath, folder, javaPath, log, ct);
    }

    /// <summary>Whether the install left the args file that modern Forge and NeoForge are launched with.</summary>
    private static bool HasArgsFile(string folder, Models.ServerType type, string version) =>
        File.Exists(Path.Combine(LoaderPaths.LibrariesRoot(folder, type)!, version, LoaderPaths.ArgsFileName));

    /// <summary>Runs the installer and takes it and its logs away, whether it worked or not.</summary>
    internal static async Task RunInstallerAndCleanAsync(string installerPath, string folder, string javaPath,
        IProgress<string>? log, CancellationToken ct)
    {
        try
        {
            await RunForgeInstallerAsync(installerPath, folder, javaPath, log, ct);
        }
        finally
        {
            FileCleanup.TryDelete(installerPath);
            FileCleanup.TryDelete(installerPath + ".log");
            FileCleanup.TryDelete(Path.Combine(folder, "installer.log"));
        }
    }

    private static async Task RunForgeInstallerAsync(string installerPath, string folder, string javaPath,
        IProgress<string>? log, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = javaPath,
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        foreach (var flag in ServerProcessManager.ConsoleEncodingFlags(null)) psi.ArgumentList.Add(flag);
        psi.ArgumentList.Add("-jar");
        psi.ArgumentList.Add(installerPath);
        psi.ArgumentList.Add("--installServer");

        using var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) log?.Report(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) log?.Report(e.Data); };
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        // Hard cap so a stuck installer can never hang the creation flow forever.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        try
        {
            await p.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch { /* already gone */ }
            if (ct.IsCancellationRequested) throw;
            throw new UserFacingException(Localizer.Get("Msg_ForgeInstallerTimeout"));
        }

        if (p.ExitCode != 0)
            throw new UserFacingException(Localizer.Format("Msg_ForgeInstallerFailed",
                p.ExitCode));
    }

    /// <summary>
    /// Structural validation of a downloaded Forge installer before it is executed: it must be a
    /// readable jar that actually looks like a Forge installer — carrying the install_profile.json
    /// every Forge installer embeds, or (fallback for exotic/legacy layouts) a manifest whose
    /// Main-Class names the installer. On failure the file is deleted and an exception is thrown,
    /// so a swapped or truncated download never reaches <c>java -jar</c>.
    /// </summary>
    public static void ValidateForgeInstallerJar(string jarPath)
    {
        var looksLikeInstaller = false;
        try
        {
            using var zip = ZipFile.OpenRead(jarPath);
            looksLikeInstaller = zip.GetEntry("install_profile.json") is not null
                || HasInstallerMainClass(zip);
        }
        catch
        {
            // Not a readable jar at all: stays false and is rejected below.
        }

        if (!looksLikeInstaller)
        {
            FileCleanup.TryDelete(jarPath);
            throw new UserFacingException(Localizer.Get("Msg_ForgeInstallerInvalid"));
        }
    }

    private static bool HasInstallerMainClass(ZipArchive zip)
    {
        var manifest = zip.GetEntry("META-INF/MANIFEST.MF");
        if (manifest is null) return false;
        using var sr = new StreamReader(ZipEntryReader.Open(manifest));
        var text = sr.ReadToEnd();
        return text.Contains("Main-Class", StringComparison.OrdinalIgnoreCase) &&
               text.Contains("installer", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The hash in a checksum file: the whole text, or its first word in the "hash  file" form that
    /// <c>sha1sum</c> writes.
    /// </summary>
    internal static string? HashIn(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) is [var first, ..] ? first : null;

    /// <summary>
    /// Fetches a plain-text checksum file (e.g. Maven's "*.sha1"). Returns null if it's missing or
    /// the request fails — the Forge install path treats that as a refusal (the installer is about
    /// to be executed, so its checksum is mandatory).
    /// </summary>
    private async Task<string?> TryGetRemoteHashAsync(string url, CancellationToken ct)
    {
        try
        {
            var text = await AppHttp.GetStringCappedAsync(_http, url, AppHttp.MaxSmallTextBytes, ct);
            return HashIn(text);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }
}
