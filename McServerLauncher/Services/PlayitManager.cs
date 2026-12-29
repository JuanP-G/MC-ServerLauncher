using System.Diagnostics;
using System.Runtime.Versioning;
using System.ServiceProcess;
using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// Watches the Playit the user installed on the machine, which keeps the tunnels up by itself: says
/// whether it is running and, when possible, starts or stops it. The agent the app downloads and runs
/// is a different thing, <see cref="PlayitAgentRunner"/>.
/// - On Windows the agent is a Windows service ("playitd"), managed via <see cref="ServiceController"/>.
/// - On Linux it is typically a systemd unit, managed via <c>systemctl</c> (start/stop may need privileges).
/// - One somebody opened by hand is recognised too (<see cref="RunningByHand"/>).
/// </summary>
public sealed class PlayitManager : IDisposable
{
    /// <summary>
    /// Shared instance: the agent is machine-wide state, so every ServerViewModel polls this one
    /// instead of creating its own (avoids N status queries per tick with N servers).
    /// </summary>
    public static PlayitManager Shared { get; } = new();

    private const string WindowsServiceName = "playitd";
    private DateTime _lastRefresh = DateTime.MinValue;

    // Likely systemd unit names for the Playit agent on Linux.
    private static readonly string[] LinuxUnitNames = { "playit", "playit-agent", "playitd" };
    private string? _linuxUnit;

    /// <summary>
    /// Whether the one-off Linux probe (which unit exists, is the binary on PATH) has already run.
    /// </summary>
    /// <remarks>
    /// A separate flag is needed because the answer may legitimately be "none", and
    /// <c>_linuxUnit ??= …</c> cannot remember that: on a machine without Playit — every Linux user
    /// who doesn't use it — the probe re-ran on every tick, spawning three <c>systemctl status</c>
    /// plus a <c>which</c>, each blocking up to five seconds, on the UI thread.
    /// </remarks>
    private bool _linuxProbed;

    /// <summary>Result of the one-off <c>which playit</c>, kept so it isn't asked again each tick.</summary>
    private bool _linuxBinaryOnPath;

    /// <summary>
    /// Serialises probes: several view models share this instance and a probe spawns processes.
    /// </summary>
    private readonly SemaphoreSlim _probeGate = new(1, 1);

    public event Action<PlayitState>? StateChanged;

    private PlayitState _state = PlayitState.Stopped;
    public PlayitState State
    {
        get => _state;
        private set
        {
            if (_state == value) return;
            _state = value;
            StateChanged?.Invoke(value);
        }
    }

    /// <summary>True if the Playit agent is installed on the system.</summary>
    public bool IsInstalled { get; private set; }

    /// <summary>
    /// True if it is installed as a service, which can be switched on and off and asked for its tunnels.
    /// </summary>
    public bool HasService { get; private set; }

    public bool IsRunning => State == PlayitState.Running;

    /// <summary>
    /// True when the agent that is up was started by the user — <c>playitd.exe</c> or an older
    /// <c>playit-windows-…exe</c> opened by hand — and not by a system service.
    /// </summary>
    /// <remarks>
    /// It is the user's, not ours: the card says it is active but offers no start or stop for it.
    /// </remarks>
    public bool RunningByHand { get; private set; }

    /// <summary>
    /// Queries the current agent status and updates <see cref="State"/>. Calls are throttled
    /// (several view models poll the shared instance); pass <paramref name="force"/> to bypass
    /// the throttle, e.g. right after starting/stopping the service.
    /// </summary>
    public void RefreshState(bool force = false) => _ = RefreshStateAsync(force);

    /// <summary>Lets go of the probe gate. The shared manager lives as long as the app, so nothing calls this.</summary>
    public void Dispose()
    {
        _probeGate.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Same as <see cref="RefreshState"/>, awaitable — for callers that need the state updated
    /// before they continue (starting or stopping the service).
    /// </summary>
    public async Task RefreshStateAsync(bool force = false)
    {
        if (!force && DateTime.UtcNow - _lastRefresh < TimeSpan.FromSeconds(2))
            return;

        // A timer-driven refresh is droppable: if a probe is already running its result is about to
        // arrive anyway, and piling up probes is the cost this method exists to avoid. A forced one
        // is NOT droppable — it follows a start/stop and its whole job is to observe the new state,
        // so it waits its turn and always probes.
        if (force)
            await _probeGate.WaitAsync();
        else if (!await _probeGate.WaitAsync(0))
            return;

        try
        {
            _lastRefresh = DateTime.UtcNow;

            // A forced refresh follows an install/start/stop, so anything the one-off probe
            // concluded may no longer hold — ask again.
            if (force) _linuxProbed = false;

            // Off the dispatcher: querying the agent runs external commands that block for up to
            // five seconds each, and this is called from a 3 s UI timer.
            await Task.Run(Probe);
        }
        finally
        {
            _probeGate.Release();
        }
    }

    private void Probe()
    {
        if (OperatingSystem.IsWindows())
            RefreshWindows();
        else if (OperatingSystem.IsLinux())
            RefreshLinux();
        else
        {
            IsInstalled = false;
            HasService = false;
            RunningByHand = false;
            State = PlayitState.Stopped;
        }
    }

    [SupportedOSPlatform("windows")]
    private void RefreshWindows()
    {
        var installed = false;
        var state = PlayitState.Stopped;
        try
        {
            using var sc = new ServiceController(WindowsServiceName);
            var status = sc.Status; // throws if the service does not exist
            installed = true;
            state = status switch
            {
                ServiceControllerStatus.Running => PlayitState.Running,
                ServiceControllerStatus.StartPending => PlayitState.Starting,
                _ => PlayitState.Stopped
            };
        }
        catch { /* no service: the user may still have started Playit by hand */ }

        // The service only tells about the service. Someone who opens playitd.exe themselves has an
        // agent forwarding traffic and no service at all, and used to be told it was not there.
        var byHand = state == PlayitState.Stopped && HandStartedAgentRunning();
        RunningByHand = byHand;
        HasService = installed;
        IsInstalled = installed || byHand;
        State = byHand ? PlayitState.Running : state;
    }

    /// <summary>True if a Playit agent that is not the app's own is running as a process.</summary>
    private static bool HandStartedAgentRunning()
    {
        var own = PlayitAgentRunner.ManagedBinaryPath;
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                // The name first: reading the path of every process on the machine, every few seconds,
                // is work for nothing.
                if (!LooksLikePlayit(p.ProcessName)) continue;
                string? path = null;
                try { path = p.MainModule?.FileName; }
                catch { /* another user's or protected process: the name is all there is */ }
                if (IsHandStartedAgent(p.ProcessName, path, own)) return true;
            }
        }
        return false;
    }

    private static bool LooksLikePlayit(string processName)
    {
        var name = Path.GetFileNameWithoutExtension(processName);
        if (!name.StartsWith("playit", StringComparison.OrdinalIgnoreCase)) return false;

        // Helpers of the installed service, which are not agents: the service host, the tray icon,
        // the installer and Playit's window, which only talks to the service.
        return !(name.Contains("service", StringComparison.OrdinalIgnoreCase)
                 || name.Contains("gui", StringComparison.OrdinalIgnoreCase)
                 || name.Contains("tray", StringComparison.OrdinalIgnoreCase)
                 || name.Contains("setup", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Whether a process is a Playit agent somebody started, as opposed to the app's own agent or a
    /// helper of the installed service.
    /// </summary>
    /// <param name="processName">Image name, with or without <c>.exe</c>.</param>
    /// <param name="path">Full path of the image, when it could be read.</param>
    /// <param name="ownAgentPath">Where the app keeps its own agent, which is called <c>playitd.exe</c> too.</param>
    internal static bool IsHandStartedAgent(string processName, string? path, string? ownAgentPath)
    {
        if (!LooksLikePlayit(processName)) return false;
        return path is null || !string.Equals(path, ownAgentPath, StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshLinux()
    {
        // The expensive questions — which unit exists, is the binary on PATH — are asked once.
        // Neither answer changes while the app runs, short of the user installing Playit, which a
        // forced refresh re-probes for.
        if (!_linuxProbed)
        {
            _linuxProbed = true;
            _linuxUnit = LinuxUnitNames.FirstOrDefault(UnitExists);
            _linuxBinaryOnPath = _linuxUnit is null && Run("which", "playit").ExitCode == 0;
        }

        HasService = _linuxUnit is not null;
        if (_linuxUnit is not null)
        {
            IsInstalled = true;
            var active = Run("systemctl", $"is-active {_linuxUnit}").Output.Trim();
            var state = active switch
            {
                "active" => PlayitState.Running,
                "activating" => PlayitState.Starting,
                _ => PlayitState.Stopped
            };
            RunningByHand = state == PlayitState.Stopped && HandStartedAgentRunning();
            State = RunningByHand ? PlayitState.Running : state;
            return;
        }

        // No systemd unit: the only thing worth re-checking each tick is whether the process is
        // alive, and that reads the process table without starting anything.
        var running = HandStartedAgentRunning();
        IsInstalled = running || _linuxBinaryOnPath;
        RunningByHand = running;
        State = running ? PlayitState.Running : PlayitState.Stopped;
    }

    private static bool UnitExists(string unit)
    {
        // 'systemctl status' exits 0 (running), 3 (stopped) when the unit is known; 4 when unknown.
        var code = Run("systemctl", $"status {unit}").ExitCode;
        return code is 0 or 1 or 2 or 3;
    }

    /// <summary>
    /// Starts the Playit agent (Windows service / Linux systemd unit). May require privileges.
    /// </summary>
    public async Task StartServiceAsync()
    {
        if (OperatingSystem.IsWindows())
            await Task.Run(StartWindows);
        else if (OperatingSystem.IsLinux() && _linuxUnit is not null)
            await Task.Run(() => Systemctl("start", _linuxUnit));
        await RefreshStateAsync(force: true);
        PlayitTunnelCache.Invalidate();   // what it said, or did not, was before this
    }

    /// <summary>
    /// Stops the Playit agent (Windows service / Linux systemd unit). May require privileges.
    /// </summary>
    public async Task StopServiceAsync()
    {
        if (OperatingSystem.IsWindows())
            await Task.Run(StopWindows);
        else if (OperatingSystem.IsLinux() && _linuxUnit is not null)
            await Task.Run(() => Systemctl("stop", _linuxUnit));
        await RefreshStateAsync(force: true);
        PlayitTunnelCache.Invalidate();
    }

    [SupportedOSPlatform("windows")]
    private static void StartWindows()
    {
        using var sc = new ServiceController(WindowsServiceName);
        if (sc.Status != ServiceControllerStatus.Running)
        {
            sc.Start();
            sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
        }
    }

    [SupportedOSPlatform("windows")]
    private static void StopWindows()
    {
        using var sc = new ServiceController(WindowsServiceName);
        if (sc.CanStop && sc.Status != ServiceControllerStatus.Stopped)
        {
            sc.Stop();
            sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
        }
    }

    private static void Systemctl(string action, string unit)
    {
        // A minute, not five seconds: starting or stopping a unit can wait on a polkit prompt.
        var r = Run("systemctl", $"{action} {unit}", seconds: 60);
        if (r.ExitCode == 0) return;

        // What systemctl says ("Interactive authentication required.") is for the log: it is in
        // English, or in the system's language, whatever the app's is.
        ConsoleLogService.Shared.Log("Playit", $"systemctl {action} {unit}: " +
                                               (string.IsNullOrWhiteSpace(r.Error) ? r.Output : r.Error));
        throw new UserFacingException(Localizer.Format("Msg_SystemctlFailedFmt", r.ExitCode));
    }

    /// <summary>Runs a command and returns its exit code and captured output. Never throws.</summary>
    /// <remarks>
    /// Through <see cref="ProcessRunner"/>, whose deadline holds: this used to read the output to
    /// its end before waiting, so the five seconds never applied and a hung systemctl held the probe
    /// for as long as it liked.
    /// </remarks>
    private static (int ExitCode, string Output, string Error) Run(string file, string args, int seconds = 5)
    {
        var r = ProcessRunner.Run(file, args.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            TimeSpan.FromSeconds(seconds));
        return (r.ExitCode, r.Output, r.Error);
    }
}
