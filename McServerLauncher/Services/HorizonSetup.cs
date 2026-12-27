using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// Everything between "the user picked Horizon" and a folder that can be started: the build, the
/// game files it is prepared from, and the server's first <c>server.toml</c>.
/// </summary>
/// <remarks>
/// <para>
/// Horizon ships none of Minecraft. Its preparer builds what the server needs out of the game's own
/// files (the official launcher's, read and never changed, or downloaded from Mojang where it has
/// none: <see cref="HorizonGameFiles"/>) and the official server jar. Which version and which exact
/// files is written in the build's <c>research-lock.json</c>.
/// </para>
/// <para>
/// A build and its game files are shared by every Horizon server on the machine; a server's folder
/// holds only its world and settings.
/// </para>
/// </remarks>
public partial class HorizonSetup
{
    /// <summary>The process a running server spawns to play the game, which holds most of its memory.</summary>
    public const string EngineProcessName = "horizon-client";

    /// <summary>The Minecraft every Horizon build serves.</summary>
    public const string SupportedGameVersion = "26.3";

    private static readonly HttpClient Http = AppHttp.Create(TimeSpan.FromMinutes(10));

    /// <summary>One preparation at a time: two would write the same files.</summary>
    private static readonly SemaphoreSlim Preparing = new(1, 1);

    /// <summary>What a build says it is prepared from.</summary>
    internal sealed record GameLock(string Version, string ManifestSha1, string ServerSha1, int JavaMajor);

    /// <summary>A build ready to run servers with.</summary>
    public sealed record Ready(string Tag, string ServerProgram, string Resources, string GameVersion);

    /// <summary>The server program of the build a server was created with, or null when it is gone.</summary>
    public static string? ProgramFor(ServerConfig config) =>
        string.IsNullOrWhiteSpace(config.ModLoaderVersion)
            ? null
            : new HorizonInstall().FindServer(config.ModLoaderVersion);

    /// <summary>Where the game files prepared for a build are kept.</summary>
    internal static string ResourcesFor(string tag) =>
        AtomicDownload.PathIn(AppPaths.In("horizon", "resources"), tag);

    /// <summary>Downloads the newest build and prepares its game files, skipping what is already there.</summary>
    public async Task<Ready> EnsureReadyAsync(IProgress<string>? log, CancellationToken ct = default)
    {
        log?.Report(Localizer.Get("Msg_HorizonResolving"));
        var release = await new HorizonReleases().GetLatestAsync(ct);
        log?.Report(Localizer.Format("Msg_HorizonFoundFmt", release.Tag));

        var program = await new HorizonInstall().InstallAsync(release, Steps(log, "Msg_HorizonDownloadingFmt"), ct);

        await Preparing.WaitAsync(ct);
        try
        {
            return await PrepareAsync(release.Tag, program, log, ct);
        }
        finally
        {
            Preparing.Release();
        }
    }

    private static async Task<Ready> PrepareAsync(string tag, string program, IProgress<string>? log,
        CancellationToken ct)
    {
        var build = Path.GetDirectoryName(program)!;
        var preparer = Path.Combine(build,
            OperatingSystem.IsWindows() ? "horizon-prepare.exe" : "horizon-prepare");
        var game = ReadLock(await File.ReadAllTextAsync(Path.Combine(build, "research-lock.json"), ct));
        var resources = ResourcesFor(tag);
        var ready = new Ready(tag, program, resources, game.Version);

        if (Directory.Exists(resources))
        {
            var gaps = new List<string>();
            var check = await RunAsync(preparer, ["--check", "--output", resources], null, gaps.Add, ct);
            if (IsPrepared(check, gaps)) return ready;
        }

        var cache = AtomicDownload.PathIn(AppPaths.In("horizon", "game"), game.Version);
        Directory.CreateDirectory(cache);
        var versionJson = Path.Combine(cache, game.ManifestSha1 + ".json");
        var serverJar = Path.Combine(cache, "server.jar");
        await FetchFromMojangAsync(
            $"https://piston-meta.mojang.com/v1/packages/{game.ManifestSha1}/{game.Version}.json",
            versionJson, game.ManifestSha1, log, ct);
        await FetchFromMojangAsync(
            $"https://piston-data.mojang.com/v1/objects/{game.ServerSha1}/server.jar",
            serverJar, game.ServerSha1, log, ct);

        var ownFiles = await GameFilesAsync(await File.ReadAllTextAsync(versionJson, ct), game.Version, cache, log, ct);

        log?.Report(Localizer.Format("Msg_CheckingJava", game.Version, game.JavaMajor));
        var java = await new JavaService().EnsureJavaAsync(game.JavaMajor, log, ct);

        log?.Report(Localizer.Format("Msg_HorizonPreparingFmt", game.Version));
        Directory.CreateDirectory(resources);
        var steps = Steps(log, "Msg_HorizonPrepareProgressFmt");
        var failure = string.Empty;
        var code = await RunAsync(preparer,
            ["--prepare", "--server-jar", serverJar, "--version-json", versionJson,
             "--output", resources, "--progress", "json", .. ownFiles],
            JavaHomeOf(java),
            line =>
            {
                var (message, error, fraction) = ParseProgress(line);
                if (fraction is { } f) steps.Report(f);
                if (error is not null) failure = error;
                else if (message is not null) failure = message;
            }, ct);

        if (code != 0)
            throw new UserFacingException(Localizer.Format("Msg_HorizonPrepareFailedFmt", failure));
        return ready;
    }

    /// <summary>
    /// Nothing to add when the official launcher has the game. When it does not, its files are downloaded
    /// from Mojang into the app's cache and the preparer is pointed there.
    /// </summary>
    private static async Task<string[]> GameFilesAsync(string versionJson, string version, string cache,
        IProgress<string>? log, CancellationToken ct)
    {
        var (os, arch) = HorizonGameFiles.ThisSystem();
        var wanted = HorizonGameFiles.Read(versionJson, os, arch);
        if (await HorizonGameFiles.LauncherHasAsync(wanted, HorizonGameFiles.LauncherFolder(), version, ct))
            return [];

        log?.Report(Localizer.Format("Msg_HorizonGameMissingFmt", version,
            wanted.All.Sum(f => f.Size) / (1024 * 1024)));
        await HorizonGameFiles.DownloadAsync(wanted, cache,
            (file, path) => HorizonGameFiles.FetchAsync(Http, file, path, ct),
            Steps(log, "Msg_HorizonGameProgressFmt"), ct);
        return HorizonGameFiles.PreparerArguments(cache);
    }

    /// <summary>
    /// What <c>--check</c> may find missing without a server missing it: only a player's client draws,
    /// plays or translates anything.
    /// </summary>
    private static readonly string[] ClientOnlyGaps = ["sounds", "packs", "panorama", "fonts", "languages"];

    /// <summary>
    /// Whether what <c>--check</c> answered is good enough to run a server. It exits 1 for any gap,
    /// and what is prepared from <see cref="HorizonGameFiles">downloaded files</see> always has the
    /// client-only ones.
    /// </summary>
    internal static bool IsPrepared(int exitCode, IReadOnlyList<string> gaps) =>
        exitCode == 0
        || (exitCode == 1 && gaps.Count > 0
            && gaps.All(g => ClientOnlyGaps.Any(
                part => g.EndsWith("horizon-prepare " + part, StringComparison.Ordinal))));

    /// <summary>
    /// Sets up a new server's folder with Horizon's own <c>init</c>. Only called once the user has
    /// ticked the EULA box: <c>init --eula</c> is what accepts it.
    /// </summary>
    /// <returns>False when the folder already had a <c>server.toml</c> and was left alone.</returns>
    public async Task<bool> InitServerAsync(Ready build, string folder, int port, string motd, string? seed,
        CancellationToken ct = default)
    {
        if (File.Exists(HorizonConfig.PathIn(folder))) return false;

        List<string> init = ["--dir", folder, "init", "--eula", "--world", ServerPropertiesService.DefaultLevelName,
            "--port", port.ToString(), "--no-whitelist", "--yes"];
        if (!string.IsNullOrWhiteSpace(seed)) init.AddRange(["--seed", seed.Trim()]);
        await RequireAsync(build.ServerProgram, init, ct);

        await RequireAsync(build.ServerProgram, ["--dir", folder, "config", "set", .. FirstSettings(motd, build.Resources)], ct);
        return true;
    }

    /// <summary>
    /// What the app changes in Horizon's defaults: no web panel and no timed backups, which the app
    /// would neither show nor manage, and where the shared game files are.
    /// </summary>
    internal static string[] FirstSettings(string motd, string resources) =>
    [
        "server.motd=" + motd.ReplaceLineEndings(" "),
        "panel.bind=",
        "backups.every=0",
        "engine.resources=" + resources.Replace('\\', '/'),
    ];

    /// <summary>Reads the part of <c>research-lock.json</c> that says what to prepare from.</summary>
    internal static GameLock ReadLock(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var minecraft = doc.RootElement.GetProperty("minecraft");
        string Text(string name) => minecraft.GetProperty(name).GetString() ?? string.Empty;

        var game = new GameLock(Text("version"), Text("manifest_sha1"), Text("server_sha1"),
            minecraft.GetProperty("java_major").GetInt32());

        // These become parts of addresses and file names.
        if (!VersionShape().IsMatch(game.Version) || !Sha1Shape().IsMatch(game.ManifestSha1)
            || !Sha1Shape().IsMatch(game.ServerSha1))
            throw new UserFacingException(Localizer.Get("Msg_HorizonBadArchive"));
        return game;
    }

    /// <summary>One line of <c>--progress json</c>; all null for anything else.</summary>
    internal static (string? Message, string? Error, double? Fraction) ParseProgress(string line)
    {
        if (!line.StartsWith('{')) return default;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            return (
                root.TryGetProperty("message", out var m) ? m.GetString() : null,
                root.TryGetProperty("error", out var e) ? e.GetString() : null,
                root.TryGetProperty("fraction", out var f) && f.TryGetDouble(out var value) ? value : null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return default;
        }
    }

    /// <summary>Says how far a long step is, once per quarter and not once per kilobyte.</summary>
    private static IProgress<double> Steps(IProgress<string>? log, string key) => new Quarters(log, key);

    private sealed class Quarters(IProgress<string>? log, string key) : IProgress<double>
    {
        private int _last;

        public void Report(double value)
        {
            var quarter = (int)(Math.Clamp(value, 0, 1) * 4);
            if (quarter <= _last) return;
            _last = quarter;
            log?.Report(Localizer.Format(key, quarter * 25));
        }
    }

    private static async Task FetchFromMojangAsync(string url, string path, string sha1,
        IProgress<string>? log, CancellationToken ct)
    {
        if (File.Exists(path)
            && string.Equals(await DownloadVerifier.ComputeHashAsync(path, HashAlgorithmName.SHA1, ct), sha1,
                StringComparison.OrdinalIgnoreCase))
            return;

        await VerifiedJarDownload.ToFileAsync(Http, url, path, sha1, HashAlgorithmName.SHA1, log,
            TrustedHosts.Mojang, requireChecksum: true, ct);
    }

    /// <summary>The Java installation a <c>java</c> program belongs to, or null for a bare name.</summary>
    internal static string? JavaHomeOf(string java) =>
        Path.IsPathRooted(java) ? Path.GetDirectoryName(Path.GetDirectoryName(java)) : null;

    private static async Task RequireAsync(string program, IReadOnlyList<string> args, CancellationToken ct)
    {
        var last = string.Empty;
        var code = await RunAsync(program, args, null, line => last = line, ct);
        if (code != 0)
            throw new UserFacingException(Localizer.Format("Msg_HorizonPrepareFailedFmt", last));
    }

    /// <summary>
    /// How long the output of a program that has ended may take to end too. Generous: all it wrote is
    /// already there, and a line of <c>--check</c> lost would prepare everything again.
    /// </summary>
    private static readonly TimeSpan LateOutput = TimeSpan.FromSeconds(15);

    /// <summary>Runs one of Horizon's programs to its end, handing over each line it prints.</summary>
    /// <remarks>
    /// The program itself has no deadline, since preparing the game files takes minutes. Its output does,
    /// once it has ended: a child it left behind can keep the output open for as long as it lives.
    /// </remarks>
    internal static Task<int> RunAsync(string program, IReadOnlyList<string> args, string? javaHome,
        Action<string>? onLine, CancellationToken ct) =>
        RunAsync(program, args, javaHome, onLine, LateOutput, ct);

    /// <summary>
    /// <see cref="RunAsync(string, IReadOnlyList{string}, string?, Action{string}?, CancellationToken)"/>
    /// with the wait for late output given.
    /// </summary>
    internal static async Task<int> RunAsync(string program, IReadOnlyList<string> args, string? javaHome,
        Action<string>? onLine, TimeSpan lateOutput, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = program,
            WorkingDirectory = Path.GetDirectoryName(program)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        if (javaHome is not null) psi.Environment["JAVA_HOME"] = javaHome;

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        process.Exited += (_, _) => ended.TrySetResult();
        var gate = new object();
        var closed = false;
        void Line(object _, DataReceivedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            lock (gate)
            {
                // The caller has its answer by then and is reading what the lines left.
                if (!closed) onLine?.Invoke(AnsiEscapes.Strip(e.Data));
            }
        }
        process.OutputDataReceived += Line;
        process.ErrorDataReceived += Line;

        process.Start();
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await ended.Task.WaitAsync(ct);
            using var late = CancellationTokenSource.CreateLinkedTokenSource(ct);
            late.CancelAfter(lateOutput);
            try
            {
                await process.WaitForExitAsync(late.Token);   // it has ended: only its output is waited for
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                Stop(process);   // Windows still finds the child; elsewhere it has no parent left to be found by
            }
        }
        catch (OperationCanceledException)
        {
            Stop(process);
            throw;
        }
        finally
        {
            lock (gate) closed = true;
        }
        return process.ExitCode;
    }

    private static void Stop(Process process)
    {
        try { process.Kill(entireProcessTree: true); }
        catch (Exception ex) { Safe.Note("Horizon", "a program could not be stopped", ex); }
    }

    [GeneratedRegex(@"^\d[0-9A-Za-z.\-]{0,30}$")]
    private static partial Regex VersionShape();

    [GeneratedRegex("^[0-9a-f]{40}$")]
    private static partial Regex Sha1Shape();
}
