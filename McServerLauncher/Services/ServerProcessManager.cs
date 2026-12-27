using System.Diagnostics;
using System.Text.RegularExpressions;
using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// Manages the lifecycle of a Minecraft server's java process:
/// startup, clean shutdown (sending "stop" over stdin), command sending and
/// re-emitting the console output in real time.
/// </summary>
public sealed partial class ServerProcessManager : IDisposable
{
    private Process? _process;
    private readonly object _lock = new();

    /// <summary>What the server is told, in order; null when no process is running.</summary>
    private ServerCommandPipe? _commands;

    private DateTime _startedAtUtc;

    /// <summary>How the console of the process running is written.</summary>
    private volatile ConsoleFormat _format;

    private enum ConsoleFormat
    {
        /// <summary>The way a Java server logs.</summary>
        Java,

        /// <summary>The same, except that ordinary notices come out on standard error.</summary>
        Horizon,

        /// <summary>A layout of its own that <c>pumpkin.toml</c> can change: see <see cref="PumpkinConsole"/>.</summary>
        Pumpkin,

        /// <summary>A layout of its own, always the same: see <see cref="BedrockConsole"/>.</summary>
        Bedrock
    }

    private static ConsoleFormat FormatOf(ServerType type) => type switch
    {
        ServerType.Horizon => ConsoleFormat.Horizon,
        ServerType.Pumpkin => ConsoleFormat.Pumpkin,
        ServerType.Bedrock => ConsoleFormat.Bedrock,
        _ => ConsoleFormat.Java,
    };

    /// <summary>
    /// Whether the joins and leaves in this run's console can be trusted to be all of them.
    /// </summary>
    /// <remarks>
    /// Always true for a Java server, and never for a Bedrock one, whose console has not been seen
    /// with a real player on it. For Pumpkin it is true only once the server has announced
    /// itself in its default log format: with thread names or module paths switched on in
    /// <c>pumpkin.toml</c>, a join is no longer recognisable, the player list stays empty, and an
    /// idle timer that believed it would stop a server with people on it. Whoever stops an empty
    /// server asks this first. See <see cref="PumpkinConsole"/>.
    /// </remarks>
    public bool PlayerTrackingReliable => _format switch
    {
        ConsoleFormat.Pumpkin => _nativeFormatRecognised,
        ConsoleFormat.Bedrock => false,
        _ => true,
    };

    private volatile bool _nativeFormatRecognised;

    /// <summary>
    /// Raised for each output line, saying where it came from.
    /// </summary>
    /// <remarks>
    /// The source used to be thrown away: standard output and standard error were wired to the same
    /// handler and re-emitted through one <c>Action&lt;string&gt;</c> that said nothing about which
    /// was which. Standard error is the cheapest severity signal a server ever gives — no parsing,
    /// nothing a plugin or a locale can reword — and it was being discarded one line before it could
    /// be used. <see cref="ConsoleSource.Launcher"/> is here because this class also puts its own
    /// messages through this event, and those are the app talking rather than the server.
    /// </remarks>
    public event Action<string, ConsoleSource>? OutputReceived;

    /// <summary>Raised when the server state changes.</summary>
    public event Action<ServerState>? StateChanged;

    /// <summary>
    /// Raised when the process ends WITHOUT us having asked it to (i.e. it crashed, was killed
    /// externally, or the JVM exited on its own) — not raised for a clean Stop/StopAsync, including
    /// the forced-kill-after-timeout path (that's still a stop WE requested). The exit code is
    /// passed when available.
    /// </summary>
    public event Action<int?>? UnexpectedExit;

    /// <summary>When the current (or most recently started) process was launched.</summary>
    public DateTime StartedAtUtc => _startedAtUtc;

    private ServerState _state = ServerState.Stopped;
    public ServerState State
    {
        get => _state;
        private set
        {
            if (_state == value) return;
            _state = value;
            StateChanged?.Invoke(value);
        }
    }

    public bool IsRunning => State is ServerState.Running or ServerState.Starting or ServerState.Stopping;

    /// <summary>The running process (for CPU/RAM stats). Null if there is no active server.</summary>
    public Process? CurrentProcess
    {
        get { lock (_lock) { return _process; } }
    }

    /// <summary>Starts the server. Equivalent to run.bat but without a console window.</summary>
    /// <param name="config">The server to start.</param>
    /// <param name="memoryFlags">The memory flags decided for this start (see <see cref="MemoryProfile.Plan"/>).
    /// Null for Manual mode's <c>-Xms</c>/<c>-Xmx</c>.</param>
    public void Start(ServerConfig config, IReadOnlyList<string>? memoryFlags = null)
    {
        lock (_lock)
        {
            // Stopping (including the kill-after-timeout path in StopAsync) waits for the process
            // to actually die before returning, so this should be rare; still, fail loudly instead
            // of silently no-op-ing if something calls Start() while a stop is still in flight.
            if (IsRunning)
                throw new UserFacingException(Localizer.Get("Msg_ServerStillStopping"));

            var native = ServerTypeCatalog.IsNative(config.Type);
            // Horizon's program is shared between servers and kept outside their folders.
            var horizon = config.Type == ServerType.Horizon;
            var horizonProgram = horizon
                ? HorizonSetup.ProgramFor(config)
                    ?? throw new UserFacingException(Localizer.Get("Msg_HorizonBuildMissing"))
                : null;
            var isForgeArgs = !native && !string.IsNullOrWhiteSpace(config.ForgeArgs);
            if (isForgeArgs)
            {
                if (JavaServerArguments.ResolveForgeArgsFile(config) is null)
                    throw new UserFacingException(Localizer.Format("Msg_ForgeArgsMissingFmt",
                        Path.Combine(config.FolderPath, "libraries")));
            }
            else if (!horizon && !File.Exists(config.JarFullPath))
            {
                throw new UserFacingException(Localizer.Format("Msg_ServerJarMissingFmt",
                    config.JarFullPath));
            }

            // A native server is its own program: no Java to ask for its version, and no arguments —
            // everything it needs is in the configuration file beside it.
            var args = horizon
                ? new List<string> { "--dir", config.FolderPath, "run" }
                : native
                ? new List<string>()
                : JavaServerArguments.BuildJavaArgumentList(config, new JavaService().GetMajorVersion(config.JavaPath), memoryFlags);
            var program = horizonProgram ?? (native ? config.JarFullPath : config.JavaPath);

            var psi = new ProcessStartInfo
            {
                FileName = program,
                WorkingDirectory = config.FolderPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8,
                // Minecraft reads its console as UTF-8. Without a BOM, which would stick to the first command.
                StandardInputEncoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
            };

            // The Linux build of the Bedrock server ships its libraries beside it, where the system
            // does not look unless told.
            if (config.Type == ServerType.Bedrock && OperatingSystem.IsLinux())
                psi.Environment["LD_LIBRARY_PATH"] = config.FolderPath;

            // One argument each, never one string to be cut up again: see JavaCommandLine.
            foreach (var arg in args) psi.ArgumentList.Add(arg);

            _process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            _process.OutputDataReceived += OnStandardOutput;
            _process.ErrorDataReceived += OnStandardError;
            _process.Exited += OnProcessExited;

            _format = FormatOf(config.Type);
            _nativeFormatRecognised = false;

            State = ServerState.Starting;
            _startedAtUtc = DateTime.UtcNow;
            OutputReceived?.Invoke(Localizer.Format("Msg_LauncherStarting", program,
                JavaCommandLine.Display(args)), ConsoleSource.Launcher);

            try
            {
                _process.Start();
                _process.BeginOutputReadLine();
                _process.BeginErrorReadLine();
                _commands = new ServerCommandPipe(_process);
                // The server stays "Starting" until it reports it finished loading;
                // OnStandardOutput promotes it to Running when it sees the "Done (...)!" line.
            }
            catch
            {
                State = ServerState.Stopped;
                _process?.Dispose();
                _process = null;
                throw;
            }
        }
    }

    private void OnStandardOutput(object sender, DataReceivedEventArgs e)
    {
        if (e.Data is null) return;
        // Paper colours its output with ANSI sequences, which hide a player's name from every detector.
        var line = AnsiEscapes.Strip(e.Data);
        if (_format == ConsoleFormat.Pumpkin)
        {
            OnPumpkinOutput(line);
            return;
        }

        var ready = false;
        if (_format == ConsoleFormat.Bedrock)
        {
            line = BedrockConsole.Normalize(line);
            ready = BedrockConsole.IsReady(line);
        }
        if (ready || IsReadyLine(line))
            PromoteToRunning();
        OutputReceived?.Invoke(line, ConsoleSource.Stdout);
    }

    /// <summary>Whether a Java server says here that it finished loading.</summary>
    /// <remarks>
    /// Vanilla, Fabric, Forge and Paper log <c>[…]: Done (3.2s)! For help, type "help"</c>, and
    /// versions before 1.7 <c>… [INFO] Done (…)!</c>; a log4j layout that names the logger,
    /// <c>[…/INFO] (Minecraft) Done (…)!</c>, is accepted too. Anchored to the start of the message, like
    /// every other detector: "Done (" anywhere in a line let any mod or plugin that printed it mark
    /// the server as running while it was still loading.
    /// </remarks>
    internal static bool IsReadyLine(string line) =>
        ReadyMessage().IsMatch(ConsoleLineClassifier.MessageBody(line) ?? OldPrefix().Replace(line, ""));

    [GeneratedRegex(@"^Done \([\d.,]+n?s\)!")]
    private static partial Regex ReadyMessage();

    // The two shapes with no "]: ": before 1.7, and a layout with the logger in brackets.
    [GeneratedRegex(@"^(?:\d{4}-\d\d-\d\d \d\d:\d\d:\d\d \[INFO\] |\[[\d:]+\] \[[^\]]*/INFO\] \([^)<>]*\) )")]
    private static partial Regex OldPrefix();

    /// <summary>Starting becomes Running; anything else stays as it is.</summary>
    /// <remarks>
    /// Checked and set under the lock <see cref="StopAsync"/> takes: a Stop that landed between the
    /// two used to be overwritten with Running, and the shutdown then looked like a crash.
    /// </remarks>
    private void PromoteToRunning()
    {
        lock (_lock)
        {
            if (State == ServerState.Starting)
                State = ServerState.Running;
        }
    }

    /// <summary>
    /// A line from Pumpkin: put into the shape the rest of the app reads, and watched for the
    /// sentence that says it finished starting. See <see cref="PumpkinConsole"/>.
    /// </summary>
    private void OnPumpkinOutput(string raw)
    {
        var line = PumpkinConsole.Normalize(raw);

        if (State == ServerState.Starting)
        {
            if (PumpkinConsole.IsReady(line))
            {
                // Set before the state, so whoever reacts to Running already finds the answer.
                _nativeFormatRecognised = true;
                PromoteToRunning();
            }
            else if (PumpkinConsole.LooksReady(line.Text))
            {
                // Running, in a log format the app cannot follow players in. Said once, where the
                // owner will see it, because what follows from it is invisible: this run is never
                // stopped for being empty.
                PromoteToRunning();
                OutputReceived?.Invoke(line.Text, ConsoleSource.Stdout);
                OutputReceived?.Invoke(Localizer.Get("Msg_PumpkinLogFormat"), ConsoleSource.Launcher);
                return;
            }
        }

        OutputReceived?.Invoke(line.Text, ConsoleSource.Stdout);
    }

    /// <summary>
    /// Standard error, kept separate from standard output.
    /// </summary>
    /// <remarks>
    /// Deliberately does not promote the state to Running: "Done (" belongs on standard output, and
    /// a server that printed it on the error stream would not be a server that finished starting.
    /// </remarks>
    private void OnStandardError(object sender, DataReceivedEventArgs e)
    {
        if (e.Data is null) return;
        var line = AnsiEscapes.Strip(e.Data);
        var notice = _format == ConsoleFormat.Horizon && HorizonConsole.IsNotice(line);
        OutputReceived?.Invoke(line, notice ? ConsoleSource.Stdout : ConsoleSource.Stderr);
    }

    private void OnProcessExited(object? sender, EventArgs e)
    {
        // Capture BEFORE resetting to Stopped: State == Stopping means WE asked it to stop (either
        // the graceful "stop" command worked, or we killed it ourselves after a timeout); anything
        // else (Running, or Starting if it dies mid-boot) means it exited on its own — a crash.
        var wasRequested = State == ServerState.Stopping;
        int? exitCode = null;
        try { exitCode = (sender as Process)?.ExitCode; }
        catch { /* not always available; best-effort */ }

        OutputReceived?.Invoke(Localizer.Get("Msg_ServerStopped"), ConsoleSource.Launcher);
        lock (_lock)
        {
            CloseCommandPipe();
            _process?.Dispose();
            _process = null;
        }
        State = ServerState.Stopped;

        if (!wasRequested)
            UnexpectedExit?.Invoke(exitCode);
    }

    /// <summary>Sends an arbitrary command over stdin (like typing it into the console).</summary>
    /// <remarks>
    /// Returns at once: the line is queued and written in order by <see cref="ServerCommandPipe"/>.
    /// </remarks>
    public void SendCommand(string command)
    {
        lock (_lock)
        {
            if (_process is null || _process.HasExited)
                return;
            _commands?.Send(command);
        }
    }

    /// <summary>Closes the pipe: the process is gone or going. Under <see cref="_lock"/>.</summary>
    private void CloseCommandPipe()
    {
        _commands?.Close();
        _commands = null;
    }

    /// <summary>Lets go of the process handle. Does not stop the server: <see cref="StopAsync"/> first.</summary>
    /// <remarks>Only for a manager that is being thrown away; a stopped one is started again as it is.</remarks>
    public void Dispose()
    {
        lock (_lock)
        {
            CloseCommandPipe();
            _process?.Dispose();
            _process = null;
        }
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Stops the server cleanly: sends "stop" and waits for it to exit.
    /// If it doesn't exit within the given time, it kills the process tree.
    /// </summary>
    public async Task StopAsync(TimeSpan timeout)
    {
        Process? proc;
        ServerCommandPipe? commands;
        lock (_lock)
        {
            proc = _process;
            commands = _commands;
            if (proc is null || proc.HasExited)
                return;
            State = ServerState.Stopping;
        }

        try
        {
            OutputReceived?.Invoke(Localizer.Get("Msg_StoppingSaving"), ConsoleSource.Launcher);

            // Behind whatever was queued ahead of it, and awaited: a pipe that cannot be written to
            // goes straight to the kill below instead of waiting out the whole timeout. The deadline
            // covers the writing too: a server that has stopped reading its input leaves the pipe
            // full and the write waiting, and Stop never came back.
            using var cts = new CancellationTokenSource(timeout);
            if (commands is null)
                throw new InvalidOperationException("The server's input is closed.");
            await commands.WriteAsync("stop").WaitAsync(cts.Token);
            await proc.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            OutputReceived?.Invoke(Localizer.Get("Msg_NotRespondingKill"), ConsoleSource.Launcher);
            await KillAndWaitAsync(proc);
        }
        catch
        {
            await KillAndWaitAsync(proc);
        }

        // At this point the OS process is confirmed gone (either the graceful stop finished above,
        // or KillAndWaitAsync waited for the forced kill to land). Process.Exited - which is what
        // actually flips State away from Stopping via OnProcessExited - fires around the same time
        // but isn't guaranteed to have already run. A short bounded poll removes that race for
        // callers (Restart, in particular) that check IsRunning/call Start() right after this
        // method returns; in the vast majority of cases the event has already fired and this loop
        // exits on its first check.
        var settleDeadline = DateTime.UtcNow.AddSeconds(2);
        while (State == ServerState.Stopping && DateTime.UtcNow < settleDeadline)
            await Task.Delay(10);
    }

    /// <summary>
    /// Kills the process tree and waits (briefly) for the OS to actually finish tearing it down,
    /// instead of returning right after issuing the kill.
    /// </summary>
    private async Task KillAndWaitAsync(Process proc)
    {
        try
        {
            if (!proc.HasExited)
                proc.Kill(entireProcessTree: true);
        }
        catch
        {
            // The process may have already exited.
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await proc.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Extremely unlikely (the OS refused to tear down the tree in 5s), but don't hang
            // StopAsync forever over it; OnProcessExited will still fire whenever it does finish.
            OutputReceived?.Invoke(Localizer.Get("Msg_KillTimedOut"), ConsoleSource.Launcher);
        }
        catch
        {
            // Process handle already gone, etc. - nothing more to wait on.
        }
    }
}
