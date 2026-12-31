using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using McServerLauncher.Localization;
using static McServerLauncher.Services.PlayitAgentIpc;

namespace McServerLauncher.Services;

/// <summary>State of the embedded Playit agent process.</summary>
public enum AgentRunState { Stopped, Downloading, Starting, Running, Failed, Unsupported }

/// <summary>
/// Runs Playit's official agent (<c>playitd</c>) as a child process so the user's tunnels actually
/// forward traffic — without them installing anything. The binary is downloaded once (pinned to the
/// same version the app registers, <see cref="AgentVersion"/>) and launched with
/// <c>--secret-path</c> (see <see cref="SecretPath"/>) pointing at the per-user agent key from the
/// setup-code flow. One agent serves all of the user's tunnels; it
/// runs while the app is open and connected, and is stopped on shutdown. App-wide singleton.
/// </summary>
/// <remarks>
/// <para>
/// The agent runs with <c>--ipc stdio</c> (2.1.1 and later): it talks to the app over its own stdin
/// and stdout (<see cref="PlayitAgentChannel"/>) and opens no socket or named pipe another program
/// could connect to. Its state is what it says, not a guess: it used to count as running once its
/// process had stayed up three seconds, and an agent whose key Playit no longer accepts stays up,
/// waiting forever for a new one, so it was shown as active while no tunnel worked.
/// </para>
/// <para>
/// Closing its stdin stops it. That is how <see cref="Stop"/> ends it, and it is also what the system
/// does when the app dies without a chance to clean up, so an agent is never left behind running a
/// key the app no longer shows.
/// </para>
/// </remarks>
public sealed class PlayitAgentRunner : IDisposable
{
    public static PlayitAgentRunner Shared { get; } = new();

    // Single source of truth for the pinned Playit agent version. It MUST stay in lockstep across
    // THREE places, all keyed off these numbers: (1) the version the app registers via create_agent
    // (PlayitPartnerService reuses these), (2) the GitHub release we download (AgentVersion tag), and
    // (3) the pinned per-asset hashes in AssetSha256 below. Bump them together — a version change
    // without matching hashes refuses to run, and one that doesn't match the registered variant fails
    // create_agent (AgentVariantVersionNotFound).
    public const int VersionMajor = 2;
    public const int VersionMinor = 1;
    public const int VersionPatch = 1;

    // GitHub release tag for the pinned version (derived, so the numbers above are the only source).
    private static readonly string AgentVersion = $"v{VersionMajor}.{VersionMinor}.{VersionPatch}";

    // Pinned SHA-256 of each v2.1.1 release asset we may download. The agent binary runs with the
    // user's key and is the highest-privilege code the app fetches, so — like every other download
    // (Mojang/Adoptium/Paper/Modrinth and our own installer) — it is checksum-verified before running.
    // Because AgentVersion is pinned, these are known constants; bump them whenever AgentVersion changes.
    internal static readonly IReadOnlyDictionary<string, string> AssetSha256 =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["playitd-windows-x86_64-signed.exe"] = "7b39d362b045b929e93c52a389172bfc0f323c4e0578255854391a9478d0b636",
            ["playitd-windows-x86-signed.exe"] = "958bd822893f122de645c238a2e0fffa9917ab276f2df18e443b6ea4d28b206c",
            ["playit-linux-amd64"] = "b7ec3d5894257881b47b0955f67c5e23961338c934e5fdbbabfe44ad9330eb09",
            ["playit-linux-aarch64"] = "99e3ad83e8c84976be530cd16f08edf952319cb4f3a3e84d2a2117e689c6373f",
        };

    /// <summary>How long a new agent has to say hello before it is given up on.</summary>
    /// <remarks>
    /// It answers in well under a second; the rest is for an antivirus scanning a new binary.
    /// </remarks>
    internal static readonly TimeSpan HelloDeadline = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How long a stopped agent has to exit on its own before it is killed. It takes milliseconds.
    /// </summary>
    private static readonly TimeSpan ExitGrace = TimeSpan.FromSeconds(2);

    // Without a byte-order mark: a BOM before the first request is a line the agent cannot parse, and
    // in stdio mode that stops it.
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private static readonly HttpClient Http = AppHttp.Create(TimeSpan.FromMinutes(5));

    private readonly string _agentDir;
    private readonly object _lock = new();
    private readonly SemaphoreSlim _startGate = new(1,
        1); // serialize StartAsync so two calls can't both launch
    private Process? _process;
    private PlayitAgentChannel? _channel;
    private string? _runningSecret;
    private string? _lastSecret; // last secret we were asked to run (for HasSecret / RetryAsync)
    private bool _reachedRunning;
    private bool _keyFileGone;
    // Bumped on each start/stop, so a replaced or intentionally killed process is ignored.
    private int _generation;

    /// <summary>The app's agent, kept in the app's data folder.</summary>
    public PlayitAgentRunner() : this(DefaultAgentDir) { }

    /// <summary>
    /// An agent kept in <paramref name="agentDir"/>: a test runs one there, away from the app's.
    /// </summary>
    internal PlayitAgentRunner(string agentDir) => _agentDir = agentDir;

    public AgentRunState State { get; private set; } = AgentRunState.Stopped;

    /// <summary>
    /// Where the binary comes from, for a test that must not download one. Null: the real download.
    /// </summary>
    internal Func<Task<string>>? BinaryProvider { get; set; }

    /// <summary>
    /// Why the agent is not running as it should, in the app's language: the reason it failed, or what
    /// it is waiting for while it keeps trying. Null when there is nothing to say.
    /// </summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// What the running agent last said about the account: its tunnels, Playit's notices, its id. It
    /// refreshes this itself every few seconds, so reading it costs no request to Playit. Null until
    /// it runs, and again once it stops.
    /// </summary>
    public AgentReport? Report { get; private set; }

    /// <summary>
    /// The latest traffic counters. Connections include pings and server-list queries, so they are not
    /// a count of players.
    /// </summary>
    public AgentTraffic? Traffic { get; private set; }

    /// <summary>
    /// True once the app has an agent key to run (i.e. the user connected their Playit account).
    /// </summary>
    public bool HasSecret => !string.IsNullOrWhiteSpace(_lastSecret);

    /// <summary>(Re)starts the agent with the last known secret. No-op if we never had one.</summary>
    public Task RetryAsync() => _lastSecret is { } s ? StartAsync(s) : Task.CompletedTask;

    /// <summary>Raised when <see cref="State"/> changes, or the reason given with it.</summary>
    public event Action<AgentRunState>? StateChanged;

    /// <summary>
    /// Raised when <see cref="Report"/> says something new; the agent repeats itself every 3 s.
    /// </summary>
    public event Action? ReportChanged;

    /// <summary>Raised when the number of open connections changes; not for every byte.</summary>
    public event Action? TrafficChanged;

    private void SetState(AgentRunState s, bool reasonChanged = false)
    {
        if (State == s && !reasonChanged) return;
        State = s;
        StateChanged?.Invoke(s);
    }

    private static string DefaultAgentDir => AppPaths.In("playit-agent");

    /// <summary>
    /// The release asset for this OS/arch, or null if Playit ships no binary for it (e.g. macOS).
    /// </summary>
    private static string? AssetName =>
        AssetFor(OperatingSystem.IsWindows(), OperatingSystem.IsLinux(), RuntimeInformation.OSArchitecture);

    /// <summary>
    /// The asset for a platform, taken as arguments so every platform can be checked from any.
    /// </summary>
    /// <remarks>
    /// Windows on ARM gets the x64 build. Playit publishes no ARM build for Windows, and the app
    /// itself already runs there as x64 under emulation — which is what the README promises — so the
    /// agent can too. It used to be "unsupported", which left those machines with no tunnels at all.
    /// <para>
    /// On Windows the daemon is the <c>playitd-</c> asset. Up to 1.x, <c>playit-windows-*.exe</c>
    /// was the daemon; since 2.0 that name is the CLI, which only talks to a daemon and has no
    /// <c>--secret-path</c>. On Linux <c>playit-linux-*</c> is still the daemon (the CLI is
    /// <c>playit-cli-linux-*</c>).
    /// </para>
    /// </remarks>
    internal static string? AssetFor(bool windows, bool linux, Architecture arch) => arch switch
    {
        Architecture.X64 or Architecture.Arm64 when windows => "playitd-windows-x86_64-signed.exe",
        Architecture.X86 when windows => "playitd-windows-x86-signed.exe",
        Architecture.X64 when linux => "playit-linux-amd64",
        Architecture.Arm64 when linux => "playit-linux-aarch64",
        _ => null // macOS (no official binary) and other combos: not auto-runnable
    };

    /// <summary>True if the embedded agent can run on this platform.</summary>
    public bool PlatformSupported => AssetName is not null;

    private static string BinaryName => OperatingSystem.IsWindows() ? "playitd.exe" : "playitd";

    /// <summary>Where the app's own agent lives, so it is never mistaken for one the user started.</summary>
    internal static string ManagedBinaryPath => Path.Combine(DefaultAgentDir, BinaryName);

    /// <summary>Local path of the downloaded agent binary.</summary>
    private string BinaryPath => Path.Combine(_agentDir, BinaryName);

    /// <summary>
    /// Where the agent's secret is handed over, instead of on its command line.
    /// </summary>
    /// <remarks>
    /// The app takes care to encrypt this secret at rest (DPAPI on Windows, AES-GCM elsewhere) and
    /// then used to pass it as <c>--secret &lt;key&gt;</c>, which publishes it to the whole machine:
    /// on Linux <c>/proc/&lt;pid&gt;/cmdline</c> is world-readable by default, on Windows any process
    /// of the same user can read it through WMI, and process-creation events are exactly what
    /// logging and EDR agents record and ship elsewhere.
    /// <para>
    /// playitd accepts <c>--secret-path</c> (mutually exclusive with <c>--secret</c>) and reads the
    /// file as either a bare hex key or TOML with a <c>secret_key</c> field — the same mechanism its
    /// own <c>playit.toml</c> uses. The file is written 0600 on Unix and removed as soon as the agent
    /// says it has read it (it reads it once, at start), so the plaintext lasts about a second.
    /// </para>
    /// </remarks>
    private string SecretPath => Path.Combine(_agentDir, "agent-secret");

    /// <summary>
    /// Ensures the agent binary is present (downloading it once) and runs it with the given secret.
    /// No-op if already running with the same secret. Safe to call repeatedly.
    /// </summary>
    public async Task StartAsync(string secretKey)
    {
        if (string.IsNullOrWhiteSpace(secretKey)) return;
        _lastSecret = secretKey;
        if (AssetName is null) { SetState(AgentRunState.Unsupported); return; }

        // Serialize starts: without this, two near-simultaneous calls (e.g. app-startup + connect)
        // could both pass the "already running" check during the download window and launch two
        // agents, which then collide on the pipe.
        await _startGate.WaitAsync();
        try
        {
            if (AlreadyRunningWith(secretKey)) return;

            try
            {
                await LaunchAsync(secretKey);
            }
            catch (Exception ex)
            {
                LastError = ErrorMessages.Describe(ex);
                ConsoleLogService.Shared.Log("Playit", $"Could not start the Playit agent: {ex.Message}");
                SetState(AgentRunState.Failed, reasonChanged: true);
            }
        }
        finally
        {
            _startGate.Release();
        }
    }

    /// <summary>
    /// True when an agent is already up with this secret. One running with another secret is ended
    /// here (a reconnect with a different account), so the start that follows replaces it.
    /// </summary>
    /// <remarks>
    /// One that is up but failed — over the account's agent limit, which it keeps retrying slowly on
    /// its own — is ended too: a start asked for while it is in that state is the user asking to try now.
    /// </remarks>
    internal bool AlreadyRunningWith(string secretKey)
    {
        Process? process;
        PlayitAgentChannel? channel;
        lock (_lock)
        {
            if (_process is not { HasExited: false }) return false;
            if (_runningSecret == secretKey && State != AgentRunState.Failed) return true;

            _generation++;                                  // its exit is expected now
            (process, channel) = Detach();
        }
        End(process, channel);
        return false;
    }

    /// <summary>
    /// Downloads the binary if needed, starts the agent, and arranges to notice how it ends.
    /// </summary>
    private async Task LaunchAsync(string secretKey)
    {
        int myGen;
        LastError = null;
        lock (_lock) { _reachedRunning = false; _keyFileGone = false; myGen = ++_generation; }
        var exe = await (BinaryProvider?.Invoke() ?? EnsureBinaryAsync());

        // Disconnected while it was downloading: Stop bumped the generation, and the key it cleared is
        // not ours any more. Launching now would run an agent for an account the user just left.
        lock (_lock)
        {
            if (myGen != _generation) return;
        }

        // A playitd from a previous session (ungraceful exit, app killed, closed to tray then
        // terminated…) may still be running. Since stdio mode an agent stops when the app that ran it
        // goes away, but one started by an older version of the app does not. It runs from our own
        // path, so it's safe to reclaim — this never touches a system-wide Playit the user installed.
        KillStrayAgents();

        // --secret-path, never --secret: see SecretPath for why the key must not appear in the
        // process command line.
        WriteSecretFile(secretKey);

        var proc = new Process { StartInfo = BuildStartInfo(exe, SecretPath) };
        proc.Exited += (_, _) => OnAgentExited(proc.ExitCode, myGen);

        PlayitAgentChannel? channel = null;
        StartProcess(proc, secretKey, DeleteSecretFile, started =>
        {
            channel = new PlayitAgentChannel(started.StandardInput);
            channel.Received += message => OnAgentMessage(message, myGen);
            channel.WrongVersion += version =>
            {
                ConsoleLogService.Shared.Log("Playit",
                    $"The agent speaks IPC version {version}; this app speaks {PlayitAgentIpc.Version}.");
                GiveUp(myGen, Localizer.Get("Pk_Agent_NoAnswer"));
            };
            lock (_lock) { if (myGen == _generation) _channel = channel; }
        }, line => channel?.Receive(line));

        GiveUpUnlessItAnswers(myGen);
    }

    /// <summary>Takes <paramref name="proc"/> as the agent and starts it; forgets it if that fails.</summary>
    /// <param name="proc">The agent process, not started yet.</param>
    /// <param name="secretKey">The key it runs with.</param>
    /// <param name="deleteSecret">How to delete the key file, so a test does not delete the real one.</param>
    /// <param name="started">
    /// Runs once the process exists and before its output is read, so no line it writes is missed.
    /// </param>
    /// <param name="onOutput">Gets each line of its standard output. Its errors go to the log.</param>
    /// <remarks>
    /// <para>
    /// A process that never started cannot be asked whether it has exited: keeping it made every
    /// later start throw until the app was restarted, with the secret left on disk.
    /// </para>
    /// <para>
    /// Its exit is listened for last. Whoever hears it disposes the process, and one that died at once
    /// was disposed while its output was still being set up here: that threw, and the card showed an
    /// unexpected error instead of the exit code. An exit from before is still raised.
    /// </para>
    /// </remarks>
    internal void StartProcess(
        Process proc, string secretKey, Action deleteSecret, Action<Process>? started = null,
        Action<string>? onOutput = null)
    {
        lock (_lock)
        {
            // one that exited and whose handler has not run yet
            if (_process is { } before && before != proc) LetGo(before);
            _process = proc;
            _runningSecret = secretKey;
        }
        SetState(AgentRunState.Starting);
        try
        {
            proc.Start();
            started?.Invoke(proc);
            ProgramOutput.Read(proc.StandardOutput, "Playit agent output", line => onOutput?.Invoke(line));
            ProgramOutput.Read(proc.StandardError, "Playit agent log", OnAgentLog);
            proc.EnableRaisingEvents = true;
        }
        catch
        {
            try { proc.Kill(entireProcessTree: true); }
            catch { /* it never started */ }
            lock (_lock)
            {
                if (_process == proc)
                {
                    _process = null;
                    _runningSecret = null;
                    _channel = null;
                }
            }
            proc.Dispose();
            deleteSecret();
            throw;
        }
    }

    /// <summary>How the agent is launched: spoken to over its stdin and stdout, logging on stderr.</summary>
    internal static ProcessStartInfo BuildStartInfo(string exe, string secretPath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
        };
        psi.ArgumentList.Add("--ipc");
        psi.ArgumentList.Add("stdio");
        psi.ArgumentList.Add("--secret-path");
        psi.ArgumentList.Add(secretPath);
        return psi;
    }

    /// <summary>What the agent says, put into the state the app shows.</summary>
    private void OnAgentMessage(Message message, int myGen)
    {
        switch (message)
        {
            case LifecycleEvent { Lifecycle: var lifecycle }:
                OnLifecycle(lifecycle, hasSecret: false, myGen);
                break;
            case StatusEvent { Status: var status }:
                if (KeyWasRead(status.Phase, status.HasSecret)) ForgetKeyFile(myGen);
                break;
            case TrafficEvent { Traffic: var traffic }:
                OnTraffic(traffic, myGen);
                break;
            case Response response when SnapshotOf(response) is { } snapshot:
                OnLifecycle(snapshot.Lifecycle, snapshot.Status?.HasSecret ?? false, myGen);
                if (snapshot.Traffic is { } counters) OnTraffic(counters, myGen);
                break;
        }
    }

    private void OnLifecycle(AgentLifecycle lifecycle, bool hasSecret, int myGen)
    {
        if (KeyWasRead(lifecycle.Phase, hasSecret)) ForgetKeyFile(myGen);

        var verdict = Judge(lifecycle);
        if (verdict.GiveUp)
        {
            GiveUp(myGen, verdict.Reason);
            return;
        }

        bool reportChanged;
        bool reasonChanged;
        lock (_lock)
        {
            if (myGen != _generation) return;
            var report = lifecycle.Phase == AgentPhase.Running ? lifecycle.Report : Report;
            reportChanged = !SameReport(report, Report);
            Report = report;
            reasonChanged = verdict.State is not null && LastError != verdict.Reason;
            if (verdict.State is not null) LastError = verdict.Reason;
            if (verdict.State == AgentRunState.Running) _reachedRunning = true;
        }
        if (verdict.State is { } state) SetState(state, reasonChanged);
        if (reportChanged) ReportChanged?.Invoke();
    }

    private void OnTraffic(AgentTraffic traffic, int myGen)
    {
        bool changed;
        lock (_lock)
        {
            if (myGen != _generation) return;
            changed = Traffic is not { } before
                || before.ActiveTcp != traffic.ActiveTcp || before.ActiveUdp != traffic.ActiveUdp;
            Traffic = traffic;
        }
        if (changed) TrafficChanged?.Invoke();
    }

    /// <summary>Whether two reports say the same thing, so a repeat is not news.</summary>
    internal static bool SameReport(AgentReport? a, AgentReport? b) =>
        ReferenceEquals(a, b)
        || (a is not null && b is not null
            && a.Version == b.Version && a.AgentId == b.AgentId && a.AccountStatus == b.AccountStatus
            && a.LoginLink == b.LoginLink
            && a.Tunnels.SequenceEqual(b.Tunnels) && a.Pending.SequenceEqual(b.Pending)
            && a.Notices.SequenceEqual(b.Notices));

    /// <summary>Removes the key file once the agent has it: it reads it once, when it starts.</summary>
    private void ForgetKeyFile(int myGen)
    {
        lock (_lock)
        {
            if (myGen != _generation || _keyFileGone) return;
            _keyFileGone = true;
        }
        DeleteSecretFile();
    }

    /// <summary>
    /// Ends an agent that cannot recover by itself, and says why. The key is kept, so Retry and Change
    /// code still work.
    /// </summary>
    private void GiveUp(int myGen, string? reason)
    {
        Process? process;
        PlayitAgentChannel? channel;
        lock (_lock)
        {
            if (myGen != _generation) return;
            _generation++;                                  // its exit is expected now
            (process, channel) = Detach();
            LastError = reason;
        }
        ConsoleLogService.Shared.Log("Playit", $"Stopping the Playit agent: {reason}");
        End(process, channel);
        SetState(AgentRunState.Failed, reasonChanged: true);
    }

    /// <summary>Gives up on an agent that has not said hello by <see cref="HelloDeadline"/>.</summary>
    private void GiveUpUnlessItAnswers(int myGen) =>
        _ = Task.Delay(HelloDeadline).ContinueWith(_ => GiveUpIfSilent(myGen), TaskScheduler.Default);

    /// <summary>
    /// The wait for the hello is over: an agent that has not said it is stopped, and one that is
    /// already gone is told as what it is, an exit.
    /// </summary>
    /// <param name="myGen">The generation the agent was started in.</param>
    /// <remarks>
    /// The system says a process has exited on a pool thread, which on a busy machine runs hundreds of
    /// milliseconds late. An agent that had crashed by then was reported as "it did not answer", and
    /// its exit code was lost. So the process itself is asked, and outside the lock: asking can run
    /// <see cref="OnAgentExited"/> right here.
    /// </remarks>
    internal void GiveUpIfSilent(int myGen)
    {
        Process? process;
        lock (_lock)
        {
            if (myGen != _generation || _channel is { Greeted: true }) return;
            process = _process;
        }

        int? exitCode;
        try { exitCode = process is { HasExited: true } ? process.ExitCode : null; }
        catch (InvalidOperationException) { return; }   // disposed meanwhile: its end was dealt with

        if (exitCode is not null) OnAgentExited(exitCode, myGen);
        else GiveUp(myGen, Localizer.Get("Pk_Agent_NoAnswer"));
    }

    /// <summary>What to do when the agent process ends: forget it, and say why if it never came up.</summary>
    /// <param name="exitCode">What it exited with.</param>
    /// <param name="myGen">The generation the process was started in.</param>
    private void OnAgentExited(int? exitCode, int myGen)
    {
        bool startupFailure;
        lock (_lock)
        {
            // A newer start (or Stop) bumped the generation: this process was replaced or
            // killed on purpose — ignore its exit entirely.
            if (myGen != _generation) return;
            // Nothing that process set going may speak for it now: neither a line it wrote just
            // before it went, nor the wait for its hello, which would call a crash "no answer".
            _generation++;
            if (_process is { } gone) LetGo(gone);
            _process = null;
            _runningSecret = null;
            _channel = null;
            Report = null;
            Traffic = null;
            // The agent that needed it is gone. Only Stop used to remove the file, so an
            // agent that died on its own left the plaintext key behind until next time.
            DeleteSecretFile();
            // Exiting before it ever came up = a startup failure (bad/expired secret, port,
            // conflicting agent…).
            startupFailure = !_reachedRunning;
        }
        ReportChanged?.Invoke();
        if (!startupFailure) { SetState(AgentRunState.Stopped); return; }

        LastError = FailureReason(exitCode);
        SetState(AgentRunState.Failed, reasonChanged: true);
    }

    /// <summary>Why an agent that never came up is shown as failed, in the app's language.</summary>
    /// <remarks>
    /// The card used to show the agent's own last log lines: English, written for its developers,
    /// inside a translated sentence. Every line it prints is already in the launcher's log.
    /// </remarks>
    internal static string FailureReason(int? exitCode) => exitCode is { } code
        ? Localizer.Format("Pk_Agent_ExitedFmt", code)
        : Localizer.Get("Pk_Agent_Exited");

    /// <summary>
    /// Lets go of the start gate. The shared runner lives as long as the app, so nothing calls this.
    /// </summary>
    public void Dispose()
    {
        _process?.Dispose();
        _startGate.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Stops the agent process (called on app shutdown or disconnect).</summary>
    public void Stop()
    {
        Process? process;
        PlayitAgentChannel? channel;
        lock (_lock)
        {
            _generation++; // invalidate the running process's Exited handler (this stop is intentional)
            (process, channel) = Detach();
            _lastSecret = null; // disconnected: no key to retry with
            LastError = null;
        }
        End(process, channel);
        ReportChanged?.Invoke();
        SetState(AgentRunState.Stopped);
    }

    /// <summary>Lets go of the running agent, under the lock; <see cref="End"/> then stops it.</summary>
    private (Process?, PlayitAgentChannel?) Detach()
    {
        var taken = (_process, _channel);
        _process = null;
        _channel = null;
        _runningSecret = null;
        Report = null;
        Traffic = null;
        return taken;
    }

    /// <summary>
    /// Stops an agent the way it is meant to be stopped — its stdin closed — and kills it only if it
    /// has not gone after <see cref="ExitGrace"/>. Outside the lock: it can wait.
    /// </summary>
    private void End(Process? process, PlayitAgentChannel? channel)
    {
        channel?.Close();
        try
        {
            if (process is { HasExited: false } && !process.WaitForExit(ExitGrace))
                process.Kill(entireProcessTree: true);
        }
        catch { /* already gone */ }
        if (process is not null) LetGo(process);
        DeleteSecretFile();
    }

    /// <summary>Frees a process the runner has no more use for, and its handles with it.</summary>
    /// <remarks>
    /// Disposed only once it has exited. The last lines it printed are not lost with it: whoever reads
    /// them (<see cref="ProgramOutput"/>) goes on to the end by itself, and the launcher's log keeps them.
    /// </remarks>
    private static void LetGo(Process gone) =>
        _ = gone.WaitForExitAsync().ContinueWith(_ => gone.Dispose(), TaskScheduler.Default);

    /// <summary>
    /// Asks the running agent something its protocol offers, such as <c>get_status</c> or
    /// <c>get_account_login_url</c>, and returns the <c>data</c> of its answer.
    /// </summary>
    /// <exception cref="InvalidOperationException">No agent is running.</exception>
    /// <exception cref="PlayitAgentException">The agent refused it.</exception>
    public Task<JsonElement> AskAsync(string type)
    {
        PlayitAgentChannel? channel;
        lock (_lock) channel = _channel;
        return channel?.RequestAsync(type)
            ?? Task.FromException<JsonElement>(
                new InvalidOperationException("The Playit agent is not running."));
    }

    /// <summary>
    /// Writes the secret where only this user can read it, for playitd's <c>--secret-path</c>.
    /// </summary>
    private void WriteSecretFile(string secretKey)
    {
        Directory.CreateDirectory(_agentDir);
        WriteSecret(SecretPath, secretKey);
    }

    /// <summary>Writes <paramref name="secret"/> to a new file only its owner can read.</summary>
    /// <remarks>
    /// <para>
    /// Born 0600 on Unix, rather than written and then narrowed. Writing first created the file
    /// under the process umask — world-readable on many distributions — and only then changed its
    /// mode, so for that moment any user on the machine could read the key.
    /// </para>
    /// <para>
    /// A file already there is deleted rather than truncated: an old one could carry the wide mode
    /// it was created with, and creating anew is what applies the narrow one.
    /// </para>
    /// </remarks>
    internal static void WriteSecret(string path, string secret)
    {
        if (File.Exists(path)) File.Delete(path);

        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        using var stream = new FileStream(path, options);
        using var writer = new StreamWriter(stream);
        writer.Write(secret.Trim());
    }

    /// <summary>
    /// Removes the secret file, so the plaintext outlives the agent's start by as little as possible.
    /// </summary>
    private void DeleteSecretFile()
    {
        try { if (File.Exists(SecretPath)) File.Delete(SecretPath); }
        catch { /* best-effort: it is inside the user's own app-data folder */ }
    }

    /// <summary>
    /// Kills any leftover agent process running from <em>our</em> binary path (an orphan from a prior
    /// session). Matching on the full image path means we never touch a system-wide Playit the user
    /// installed separately (different path, and usually not even killable).
    /// </summary>
    private void KillStrayAgents()
    {
        try
        {
            var ourPath = BinaryPath;
            foreach (var p in Process.GetProcessesByName("playitd"))
            {
                try
                {
                    if (string.Equals(p.MainModule?.FileName, ourPath, StringComparison.OrdinalIgnoreCase))
                    {
                        p.Kill(entireProcessTree: true);
                        p.WaitForExit(3000); // let the OS release what it held before we start another
                    }
                }
                catch { /* not ours (access denied) or already gone */ }
                finally { p.Dispose(); }
            }
        }
        catch { /* best-effort cleanup */ }
    }

    /// <summary>
    /// The agent's log: it writes it on stderr, and the same lines over IPC, which are not used.
    /// </summary>
    private static void OnAgentLog(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        ConsoleLogService.Shared.Log("Playit", line);
    }

    /// <summary>
    /// Downloads the agent binary to the agent folder if not already there, and returns its path.
    /// The binary runs as a child process with the user's agent key, so it's the highest-privilege code
    /// the app fetches: it is <b>verified against a pinned SHA-256</b> (of the exact
    /// <see cref="AgentVersion"/>
    /// asset) before it is ever executed — on mismatch it is deleted and this throws, so a tampered or
    /// corrupted binary is never trusted. A cached copy is re-checked too (a poisoned cache is re-fetched).
    /// </summary>
    private async Task<string> EnsureBinaryAsync()
    {
        var path = BinaryPath;
        var expectedHash = AssetName is { } asset && AssetSha256.TryGetValue(asset, out var h) ? h : null;
        if (string.IsNullOrEmpty(expectedHash))
            // No pinned hash => refuse to run an unverifiable native binary (should never happen: every
            // supported AssetName has a pinned hash).
            throw new InvalidOperationException(
                "No pinned checksum for the Playit agent binary on this platform.");

        // Reuse a cached binary only if it still matches the pinned hash.
        if (File.Exists(path) && new FileInfo(path).Length > 0)
        {
            var cachedHash = await DownloadVerifier.ComputeHashAsync(path, HashAlgorithmName.SHA256);
            if (string.Equals(cachedHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                return path;
            FileCleanup.TryDelete(path); // stale or tampered — re-download and re-verify
        }

        SetState(AgentRunState.Downloading);
        Directory.CreateDirectory(_agentDir);
        var releases = "https://github.com/playit-cloud/playit-agent/releases/download";
        var url = $"{releases}/{AgentVersion}/{AssetName}";

        using (var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();

            // Verified on the ".part" copy BEFORE it replaces anything or is ever executed: a
            // mismatch deletes it and throws. It used to be written and moved by hand here, which
            // left the half-file behind whenever the download itself failed.
            await AtomicDownload.ToFileAsync(resp.Content, path,
                verifyAsync: (part, token) =>
                    DownloadVerifier.VerifyAsync(part, expectedHash, HashAlgorithmName.SHA256, token),
                maxBytes: 150L << 20);   // the agent is about 10 MB
        }

        FileModes.TryMakeExecutable(path);
        return path;
    }
}
