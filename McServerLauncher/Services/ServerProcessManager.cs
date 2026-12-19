using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Channels;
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
    private ChannelWriter<StdinLine>? _commands;

    /// <summary>One line for the server's console, and who is waiting to know it was written.</summary>
    private sealed record StdinLine(string Text, TaskCompletionSource? Written = null);
    private DateTime _startedAtUtc;

    /// <summary>Whether the process running is a native server (Pumpkin) rather than a JVM.</summary>
    private volatile bool _native;

    /// <summary>Whether the process running is Horizon, which logs ordinary notices on standard error.</summary>
    private volatile bool _horizon;

    /// <summary>
    /// Whether the joins and leaves in this run's console can be trusted to be all of them.
    /// </summary>
    /// <remarks>
    /// Always true for a Java server. For Pumpkin it is true only once the server has announced
    /// itself in its default log format: with thread names or module paths switched on in
    /// <c>pumpkin.toml</c>, a join is no longer recognisable, the player list stays empty, and an
    /// idle timer that believed it would stop a server with people on it. Whoever stops an empty
    /// server asks this first. See <see cref="PumpkinConsole"/>.
    /// </remarks>
    public bool PlayerTrackingReliable => !_native || _nativeFormatRecognised;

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
                if (ResolveForgeArgsFile(config) is null)
                    throw new UserFacingException(Localizer.Format("Msg_ForgeArgsMissingFmt",
                        Path.Combine(config.FolderPath, "libraries")));
            }
            else if (!horizon && !File.Exists(config.JarFullPath))
            {
                throw new UserFacingException(Localizer.Format("Msg_ServerJarMissingFmt",
                    config.JarFullPath));
            }

            // A native server is its own program: no Java to ask for its version, and no arguments —
            // everything it needs is in the pumpkin.toml beside it.
            var args = horizon
                ? new List<string> { "--dir", config.FolderPath, "run" }
                : native
                ? new List<string>()
                : BuildJavaArgumentList(config, new JavaService().GetMajorVersion(config.JavaPath), memoryFlags);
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

            // One argument each, never one string to be cut up again: see JavaCommandLine.
            foreach (var arg in args) psi.ArgumentList.Add(arg);

            _process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            _process.OutputDataReceived += OnStandardOutput;
            _process.ErrorDataReceived += OnStandardError;
            _process.Exited += OnProcessExited;

            // "Native" here means Pumpkin's console. Horizon logs the way a Java server does.
            _native = native && !horizon;
            _horizon = horizon;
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
                StartCommandPump(_process);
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

    /// <param name="config">The server to start.</param>
    /// <param name="javaMajor">The Java it starts on. 0 when it could not be read.</param>
    /// <param name="memoryFlags">The memory flags; null for Manual mode's <c>-Xms</c>/<c>-Xmx</c>.
    /// They go first, so the user's extra arguments, which come after, still win.</param>
    internal static List<string> BuildJavaArgumentList(ServerConfig config, int javaMajor,
        IReadOnlyList<string>? memoryFlags = null)
    {
        var args = new List<string>();
        args.AddRange(memoryFlags ?? MemoryProfile.ManualFlags(config));
        args.AddRange(ImpliedJvmFlags(javaMajor, config.ExtraJvmArgs));
        args.AddRange(ConsoleEncodingFlags(config.ExtraJvmArgs));
        args.AddRange(NoWindowFlags(config.ExtraJvmArgs));
        args.AddRange(JavaCommandLine.Split(config.ExtraJvmArgs));

        // Modern Forge (1.17+) and every NeoForge build have no runnable server jar: they launch via
        // an args file the installer generates (win_args.txt on Windows, unix_args.txt elsewhere).
        if (!string.IsNullOrWhiteSpace(config.ForgeArgs) && ResolveForgeArgsFile(config) is { } argsFile)
            args.Add("@" + argsFile);
        else
        {
            args.Add("-jar");
            args.Add(config.JarFile);
        }

        args.Add("nogui");
        return args;
    }

    /// <summary>
    /// Keeps the server from opening windows of its own. Some mods show one when something is wrong
    /// and wait for an answer: nothing in the app would say why the server never finishes starting.
    /// Without windows the mod fails instead, and the console says so.
    /// </summary>
    internal static IReadOnlyList<string> NoWindowFlags(string? extraArgs) =>
        extraArgs?.Contains("-Djava.awt.headless", StringComparison.Ordinal) == true
            ? []
            : ["-Djava.awt.headless=true"];

    /// <summary>
    /// Makes Java write its console in UTF-8, which is what the app reads. On Windows it otherwise uses
    /// the system code page, and anything outside it (Russian, Chinese...) arrives broken.
    /// </summary>
    /// <remarks>
    /// <c>stdout.encoding</c> is the name from Java 19 and <c>sun.stdout.encoding</c> the one before it.
    /// A <c>-D</c> property a JVM does not know is simply ignored, so no version gate is needed.
    /// A property the user already set in the extra arguments is left alone.
    /// </remarks>
    internal static IReadOnlyList<string> ConsoleEncodingFlags(string? extraArgs) =>
        new[] { "stdout.encoding", "stderr.encoding", "sun.stdout.encoding", "sun.stderr.encoding" }
            .Where(name => extraArgs?.Contains($"-D{name}=", StringComparison.Ordinal) != true)
            .Select(name => $"-D{name}=UTF-8")
            .ToList();

    /// <summary>The same arguments as one line, as the console shows them.</summary>
    internal static string BuildJavaArguments(ServerConfig config, int javaMajor,
        IReadOnlyList<string>? memoryFlags = null) =>
        JavaCommandLine.Display(BuildJavaArgumentList(config, javaMajor, memoryFlags));

    /// <summary>
    /// JVM flags the app adds by itself, because the warning they answer is its to fix.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>--enable-native-access=ALL-UNNAMED</c>, from Java 22. Mods that load native code through
    /// JNA — Distant Horizons, OSHI inside half a dozen others — make the JVM print a block of
    /// "restricted method" warnings on every start, and that block says outright that a future
    /// release will <em>block</em> the call instead of warning about it. The server would then stop
    /// working on a Java update with no change of its own. This is the flag the warning itself asks
    /// for; the app is the one building the command line, so the app adds it.
    /// </para>
    /// <para>
    /// Only from 22, where the warning exists and the flag is final: an option a JVM does not
    /// recognise stops it from starting at all, which is a much worse outcome than any warning.
    /// And never over the user's own: if the extra arguments already set it, theirs stands.
    /// </para>
    /// <para>
    /// Deliberately <em>not</em> here: <c>--sun-misc-unsafe-memory-access=allow</c>, which would
    /// quieten the "terminally deprecated method" lines. Its accepted values are scheduled to change
    /// release by release, and a value a later JVM refuses would stop the server starting over what
    /// is, today, a cosmetic warning about a library's code.
    /// </para>
    /// </remarks>
    internal static IReadOnlyList<string> ImpliedJvmFlags(int javaMajor, string? extraArgs)
    {
        var flags = new List<string>();

        if (javaMajor >= 22 &&
            extraArgs?.Contains("--enable-native-access", StringComparison.OrdinalIgnoreCase) != true)
            flags.Add("--enable-native-access=ALL-UNNAMED");

        return flags;
    }

    /// <summary>
    /// Locates the launch args file relative to the server folder (so it can be passed as
    /// <c>@&lt;relative-path&gt;</c> with the working directory set to the folder). Tries the exact
    /// version dir first, then any other under the same loader. Returns null if not found.
    /// </summary>
    /// <remarks>
    /// Forge and NeoForge keep this file in the same shape under different maven coordinates, so
    /// the root comes from <see cref="LoaderPaths"/> rather than being spelled out here — this used
    /// to hardcode Forge's, which is precisely how a second loader ends up installable but not
    /// startable.
    /// </remarks>
    private static string? ResolveForgeArgsFile(ServerConfig config)
    {
        var argName = LoaderPaths.ArgsFileName;
        var root = LoaderPaths.LibrariesRoot(config.FolderPath, config.Type);
        if (root is null || !Directory.Exists(root))
            return null;

        var exact = Path.Combine(root, config.ForgeArgs, argName);
        if (File.Exists(exact))
            return Path.GetRelativePath(config.FolderPath, exact);

        foreach (var dir in Directory.GetDirectories(root))
        {
            var candidate = Path.Combine(dir, argName);
            if (File.Exists(candidate))
                return Path.GetRelativePath(config.FolderPath, candidate);
        }
        return null;
    }

    private void OnStandardOutput(object sender, DataReceivedEventArgs e)
    {
        if (e.Data is null) return;
        // Paper colours its output with ANSI sequences, which hide a player's name from every detector.
        var line = AnsiEscapes.Strip(e.Data);
        if (_native)
        {
            OnNativeOutput(line);
            return;
        }
        if (IsReadyLine(line))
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
    private void OnNativeOutput(string raw)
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
        var notice = _horizon && HorizonConsole.IsNotice(line);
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
            EndCommandPump();
            _process?.Dispose();
            _process = null;
        }
        State = ServerState.Stopped;

        if (!wasRequested)
            UnexpectedExit?.Invoke(exitCode);
    }

    /// <summary>Sends an arbitrary command over stdin (like typing it into the console).</summary>
    /// <remarks>
    /// Returns at once: the line is queued and written in order by <see cref="PumpCommandsAsync"/>.
    /// This used to write to the pipe itself, on whatever thread asked — the window's, for a command
    /// typed into the console — and a JVM that was frozen and not reading would have frozen the window
    /// with it, since the pipe's buffer is finite.
    /// </remarks>
    public void SendCommand(string command)
    {
        lock (_lock)
        {
            if (_process is null || _process.HasExited)
                return;
            _commands?.TryWrite(new StdinLine(OneLine(command)));
        }
    }

    /// <summary>A command with its line breaks turned into spaces: one command, never two.</summary>
    /// <remarks>
    /// The server reads its input a line at a time, so a break inside a command would run what follows
    /// it as a command of its own: a name or a pasted text with <c>\n</c> in it was a way to type
    /// <c>op</c> into the console. Every caller goes through here.
    /// </remarks>
    internal static string OneLine(string command) =>
        command.Replace('\r', ' ').Replace('\n', ' ');

    /// <summary>Starts writing what <see cref="SendCommand"/> queues, for the process just started.</summary>
    private void StartCommandPump(Process process)
    {
        var queue = Channel.CreateUnbounded<StdinLine>(new UnboundedChannelOptions { SingleReader = true });
        _commands = queue.Writer;
        _ = PumpCommandsAsync(process, queue.Reader);
    }

    /// <summary>Closes the queue: the process is gone or going. Under <see cref="_lock"/>.</summary>
    private void EndCommandPump()
    {
        _commands?.TryComplete();
        _commands = null;
    }

    /// <summary>
    /// The one writer to the server's input: lines go out in the order they were queued, each
    /// flushed, and whoever waits for one is told how it went.
    /// </summary>
    private static async Task PumpCommandsAsync(Process process, ChannelReader<StdinLine> lines)
    {
        try
        {
            await foreach (var line in lines.ReadAllAsync())
            {
                try
                {
                    await process.StandardInput.WriteLineAsync(line.Text);
                    await process.StandardInput.FlushAsync();
                    line.Written?.TrySetResult();
                }
                catch (Exception ex)
                {
                    line.Written?.TrySetException(ex);
                    throw;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The server went away under us, so there is nobody left to tell. Whoever was waiting for
            // a line has been told; the ones queued behind it are dropped with the process.
        }
    }

    /// <summary>Lets go of the process handle. Does not stop the server: <see cref="StopAsync"/> first.</summary>
    /// <remarks>Only for a manager that is being thrown away; a stopped one is started again as it is.</remarks>
    public void Dispose()
    {
        lock (_lock)
        {
            EndCommandPump();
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
        ChannelWriter<StdinLine>? commands;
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
            var written = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (commands is null || !commands.TryWrite(new StdinLine("stop", written)))
                throw new InvalidOperationException("The server's input is closed.");
            await written.Task.WaitAsync(cts.Token);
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
