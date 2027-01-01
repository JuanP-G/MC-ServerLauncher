using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>
/// The connection test on a server's network page: where a slow game is coming from.
/// </summary>
/// <remarks>
/// <para>
/// It measures the stretches a player's packets cross one at a time — the server alone, this
/// machine's internet, the Playit tunnel for Java, and Geyser for Bedrock — and each lights up as it
/// finishes, with a sentence that says what it means. Whoever knows nothing about networks reads the
/// sentences; whoever does opens the details, with every round trip's minimum, average, maximum,
/// jitter and loss, the line's speed and peak, the samples, and a report to copy.
/// </para>
/// <para>
/// With the server off only the internet can be measured; the test says so, and offers to start the
/// server and run again. It never starts it by itself.
/// </para>
/// </remarks>
public sealed partial class ConnectionTestViewModel : ObservableObject, IDisposable
{
    private const int Samples = 8;
    private static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(3);

    // Whether the details were left open: for as long as the app runs, on every server.
    private static bool DetailsLeftOpen;

    private readonly ServerViewModel _server;
    private readonly ServerPropertiesService _properties = new();
    private CancellationTokenSource? _cts;
    private readonly StringBuilder _report = new();

    public ConnectionTestViewModel(ServerViewModel server)
    {
        _server = server;
        LocalStep = new ConnectionStepViewModel(Localizer.Get("Net_StepLocal"));
        InternetStep = new ConnectionStepViewModel(Localizer.Get("Net_StepInternet"));
        TunnelStep = new ConnectionStepViewModel(Localizer.Get("Net_StepTunnel"));
        BedrockStep = new ConnectionStepViewModel(Localizer.Get("Net_StepBedrock"));
        Steps.Add(LocalStep);
        Steps.Add(InternetStep);
        Steps.Add(TunnelStep);
        if (server.Crossplay.IsCrossplayOn) Steps.Add(BedrockStep);
        Reset();
    }

    public ObservableCollection<ConnectionStepViewModel> Steps { get; } = new();
    public ConnectionStepViewModel LocalStep { get; }
    public ConnectionStepViewModel InternetStep { get; }
    public ConnectionStepViewModel TunnelStep { get; }
    public ConnectionStepViewModel BedrockStep { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RunButtonText))]
    [NotifyCanExecuteChangedFor(nameof(RunCommand), nameof(StartServerAndRunCommand),
        nameof(CopyReportCommand))]
    private bool _isTesting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RunButtonText))]
    private bool _hasRun;

    public string RunButtonText => Localizer.Get(IsTesting ? "Net_Testing" : HasRun ? "Net_Repeat"
        : "Net_Run");

    /// <summary>One sentence for the whole test, once it has run.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVerdict))]
    private string _verdict = string.Empty;

    [ObservableProperty]
    private StepState _verdictState;

    public bool HasVerdict => Verdict.Length > 0;

    /// <summary>The last run could not test everything, because the server was off.</summary>
    [ObservableProperty]
    private bool _serverWasOff;

    public bool DetailsOpen
    {
        get => DetailsLeftOpen;
        set
        {
            if (DetailsLeftOpen == value) return;
            DetailsLeftOpen = value;
            OnPropertyChanged();
        }
    }

    // ---- The details ----

    public ObservableCollection<ProbeRow> Rows { get; } = new();

    [ObservableProperty]
    private string _downloadText = "—";

    [ObservableProperty]
    private string _uploadText = "—";

    [ObservableProperty]
    private string _peakText = "—";

    /// <summary>
    /// The tunnel's round trips, or the server's when there is no tunnel, for the little graph.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSamples))]
    private IReadOnlyList<double> _samplesSeries = Array.Empty<double>();

    public bool HasSamples => SamplesSeries.Count > 1;

    [ObservableProperty]
    private string _samplesTitle = string.Empty;

    [ObservableProperty]
    private string _addressesText = string.Empty;

    [ObservableProperty]
    private string _copyText = Localizer.Get("Net_CopyReport");

    private void Reset()
    {
        TunnelStep.Name = Localizer.Get(_server.Tunnel.UsesOwnAddress ? "Net_StepOwn" : "Net_StepTunnel");
        foreach (var step in Steps)
            step.Reset(Localizer.Get("Net_Waiting"));
        Verdict = string.Empty;
        ServerWasOff = false;
    }

    private bool CanRun => !IsTesting;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task Run() => RunAsync();

    /// <summary>Starts the server, waits until it answers, and runs the whole test.</summary>
    /// <remarks>
    /// A start spends its first seconds — minutes, with a big world to back up — getting ready, and
    /// all that time the server still reads as stopped. The wait used to give up after five seconds
    /// of "stopped" and test a server that was about to come up, and say it was off. A start already
    /// under way (the button, or waking on demand) is waited for in the same way, not started twice.
    /// </remarks>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task StartServerAndRun()
    {
        var startsOrIsStarting = _server.IsPreparing || _server.StartCommand.CanExecute(null);
        if (_server.State != ServerState.Running && startsOrIsStarting)
        {
            var ct = Renew();
            IsTesting = true;
            LocalStep.Set(StepState.Running, Localizer.Get("Net_Starting"),
                Localizer.Get("Net_StartingDetail"));
            if (!_server.IsPreparing) _server.StartCommand.Execute(null);
            try
            {
                await WaitUntilRunningAsync(ct);
            }
            catch (OperationCanceledException)
            {
                Reset();
                return;
            }
            finally
            {
                IsTesting = false;
            }
        }
        await RunAsync();
    }

    /// <summary>
    /// Up to three minutes: a modded server can take that long to open its port. Stopped and no
    /// longer getting ready, past the first seconds, means it did not start, and there is no point
    /// waiting.
    /// </summary>
    private async Task WaitUntilRunningAsync(CancellationToken ct)
    {
        var started = DateTime.UtcNow;
        while (DateTime.UtcNow - started < TimeSpan.FromMinutes(3) && _server.State != ServerState.Running)
        {
            var gaveUp = _server.State == ServerState.Stopped && !_server.IsPreparing;
            if (gaveUp && DateTime.UtcNow - started > TimeSpan.FromSeconds(5)) break;
            await Task.Delay(500, ct);
        }
    }

    /// <summary>What the stretches of one run hand on to the next and to the report.</summary>
    internal sealed class RunState
    {
        public bool ServerRunning;
        public int Port;
        public SlpReply? Status;
        public LatencyStats Local = LatencyStats.None;
        public LatencyStats Tunnel = LatencyStats.None;
        public Throughput Down = Throughput.None;
        public Throughput Up = Throughput.None;
        public readonly List<string> Addresses = new();

        /// <summary>
        /// The owner's own address and where it leads, apart because it is only for the screen: the report
        /// is copied to be pasted to whoever helps, and this one is usually the IP of their home.
        /// </summary>
        public string? OwnAddress;
    }

    /// <summary>Runs every stretch in turn.</summary>
    internal async Task RunAsync()
    {
        if (IsTesting) return;
        var ct = Renew();

        var run = BeginRun();
        try
        {
            await TestLocalServerAsync(run, ct);
            await TestInternetAsync(run, ct);
            await TestJavaTunnelAsync(run, ct);
            await TestBedrockAsync(run, ct);

            ShowSamples(run);
            Conclude();
            WriteReport(run.Addresses, run.Down, run.Up);
        }
        catch (OperationCanceledException)
        {
            Reset();
        }
        finally
        {
            IsTesting = false;
            HasRun = true;
        }
    }

    /// <summary>Clears the last run from the screen and notes what this one starts from.</summary>
    private RunState BeginRun()
    {
        // Crossplay may have been switched on or off since the last run.
        if (_server.Crossplay.IsCrossplayOn && !Steps.Contains(BedrockStep)) Steps.Add(BedrockStep);
        if (!_server.Crossplay.IsCrossplayOn) Steps.Remove(BedrockStep);

        IsTesting = true;
        Reset();
        Rows.Clear();
        DownloadText = UploadText = PeakText = "—";
        SamplesSeries = Array.Empty<double>();
        _report.Clear();
        CopyText = Localizer.Get("Net_CopyReport");

        var run = new RunState
        {
            ServerRunning = _server.State == ServerState.Running,
            Port = _properties.GetServerPort(_server.Config.PropertiesPath) ?? 25565
        };
        ServerWasOff = !run.ServerRunning;
        run.Addresses.Add($"{Localizer.Get("Net_RowLocal")}: 127.0.0.1:{run.Port}");
        _report.AppendLine($"MC Server Launcher — {_server.Name} — {DateTime.Now:g}");
        return run;
    }

    /// <summary>The server alone: pings it on this machine, which also tells its protocol number.</summary>
    private async Task TestLocalServerAsync(RunState run, CancellationToken ct)
    {
        if (!run.ServerRunning)
        {
            LocalStep.Set(StepState.Skipped, Localizer.Get("Net_LocalOff"),
                Localizer.Get("Net_LocalOffDetail"));
            return;
        }

        LocalStep.Set(StepState.Running, Localizer.Get("Net_StepLocal"), Localizer.Get("Net_Measuring"));
        run.Local = await ConnectionProbe.SampleAsync(async c =>
        {
            var reply = await ConnectionProbe.PingJavaAsync("127.0.0.1", run.Port, Wait, ct: c);
            run.Status ??= reply;
            return reply?.LatencyMs;
        }, Samples, Gap, Live(LocalStep), ct);
        Judge(LocalStep, run.Local, good: 30, fair: 100, "Net_Local");
        Rows.Add(ProbeRow.From(Localizer.Get("Net_RowLocal"), run.Local));
    }

    /// <summary>This machine's internet: latency, then download and upload if anything answered.</summary>
    private async Task TestInternetAsync(RunState run, CancellationToken ct)
    {
        InternetStep.Set(StepState.Running, Localizer.Get("Net_StepInternet"), Localizer.Get("Net_Measuring"));
        var internet = await ConnectionProbe.SampleAsync(
            c => LineProbe.TcpRoundTripAsync(LineProbe.LatencyHost, 443, Wait, c),
            Samples, TimeSpan.FromMilliseconds(100), Live(InternetStep), ct);
        Rows.Add(ProbeRow.From(Localizer.Get("Net_RowInternet"), internet));

        if (internet.AnyReply)
        {
            InternetStep.Detail = Localizer.Get("Net_MeasuringDown");
            run.Down = await LineProbe.DownloadAsync(25_000_000, TimeSpan.FromSeconds(6), ct);
            DownloadText = Mbps(run.Down);
            InternetStep.Badge = "↓ " + DownloadText;
            InternetStep.Detail = Localizer.Get("Net_MeasuringUp");
            run.Up = await LineProbe.UploadAsync(10_000_000, TimeSpan.FromSeconds(6), ct);
            UploadText = Mbps(run.Up);
            PeakText = Bytes(run.Up.PeakBytesPerSecond) + "/s";
        }
        JudgeInternet(internet, run.Up);
    }

    /// <summary>The Java tunnel: pings the public address the way a player's game would.</summary>
    private async Task TestJavaTunnelAsync(RunState run, CancellationToken ct)
    {
        if (_server.Tunnel.UsesOwnAddress)
        {
            await TestOwnAddressAsync(run, _server.Tunnel.PublicAddress!, ct);
            return;
        }

        var address = _server.Config.PlayitEnabled ? _server.Tunnel.TunnelAddress : null;
        if (string.IsNullOrWhiteSpace(address))
        {
            TunnelStep.Set(StepState.Skipped, Localizer.Get("Net_NoTunnel"), Localizer.Get("Net_NoTunnelDetail"));
            return;
        }
        if (!run.ServerRunning)
        {
            TunnelStep.Set(StepState.Skipped, Localizer.Get("Net_StepTunnel"), Localizer.Get("Net_NeedsServer"));
            return;
        }

        TunnelStep.Set(StepState.Running, Localizer.Get("Net_StepTunnel"), Localizer.Get("Net_Measuring"));
        var (host, publicPort) = await JavaAddress.ResolveJavaAsync(address, ct);
        run.Addresses.Add($"{Localizer.Get("Net_RowTunnel")}: {address} → {host}:{publicPort}");

        // The server's own protocol number: Playit's edge refuses the -1 status tools send.
        var protocol = run.Status?.Protocol is > 0 and var known ? known : ConnectionProbe.FallbackProtocol;
        run.Tunnel = await ConnectionProbe.SampleAsync(async c =>
            (await ConnectionProbe.PingJavaAsync(host, publicPort, Wait, protocol, c))?.LatencyMs,
            Samples, Gap, Live(TunnelStep), ct);
        Judge(TunnelStep, run.Tunnel, good: 80, fair: 180, "Net_Tunnel");
        Rows.Add(ProbeRow.From(Localizer.Get("Net_RowTunnel"), run.Tunnel));
    }

    /// <summary>The owner's own address: whether a ping to it comes back to this server.</summary>
    /// <remarks>
    /// Silence proves nothing: many routers do not let a computer reach its own public address from
    /// inside, with the port perfectly open. Nor is the time of a reply graded, because it never left the
    /// house. Only somebody outside can tell for certain, and the texts say so.
    /// </remarks>
    internal async Task TestOwnAddressAsync(RunState run, string address, CancellationToken ct)
    {
        if (!run.ServerRunning)
        {
            TunnelStep.Set(StepState.Skipped, Localizer.Get("Net_StepOwn"), Localizer.Get("Net_NeedsServer"));
            return;
        }

        TunnelStep.Set(StepState.Running, Localizer.Get("Net_StepOwn"), Localizer.Get("Net_Measuring"));
        var (host, port) = await JavaAddress.ResolveJavaAsync(address, ct);
        run.OwnAddress = $"{Localizer.Get("Net_RowOwn")}: {address} → {host}:{port}";

        var protocol = run.Status?.Protocol is > 0 and var known ? known : ConnectionProbe.FallbackProtocol;
        Task<LatencyStats> Sample(int count) => ConnectionProbe.SampleAsync(async c =>
            (await ConnectionProbe.PingJavaAsync(host, port, Wait, protocol, c))?.LatencyMs,
            count, Gap, Live(TunnelStep), ct);

        // Two tries first: a router that says nothing from inside is common, and waiting out all of them
        // kept the page busy for 25 seconds.
        var stats = await Sample(2);
        if (stats.AnyReply) stats = await Sample(Samples);
        JudgeOwnAddress(stats);
        Rows.Add(ProbeRow.From(Localizer.Get("Net_RowOwn"), stats));
    }

    internal void JudgeOwnAddress(LatencyStats stats)
    {
        if (stats.AnyReply)
            TunnelStep.Set(StepState.Good, Localizer.Get("Net_OwnGood"), Localizer.Get("Net_OwnGoodDetail"),
                Ms(stats.Average));
        else
            TunnelStep.Set(StepState.Fair, Localizer.Get("Net_OwnNoReply"), Localizer.Get("Net_OwnNoReplyDetail"),
                Localizer.Get("Net_NoAnswer"));
    }

    /// <summary>
    /// Bedrock, on a crossplay server: whether Geyser takes NetherNet connections on this machine.
    /// </summary>
    /// <remarks>
    /// Not through the tunnel: players behind a NetherNet one arrive by Playit's signaling, which
    /// nothing here can dial. A ping through the old RakNet tunnel used to show green for a server
    /// no current client could join.
    /// </remarks>
    private async Task TestBedrockAsync(RunState run, CancellationToken ct)
    {
        if (!Steps.Contains(BedrockStep)) return;

        if (!run.ServerRunning)
        {
            BedrockStep.Set(StepState.Skipped, Localizer.Get("Net_StepBedrock"), Localizer.Get("Net_NeedsServer"));
            return;
        }

        var signaling = ReadSignalingMode();
        if (signaling == "nxs")
        {
            // Nothing listens here: the players go through somebody else's service.
            BedrockStep.Set(StepState.Skipped, Localizer.Get("Net_BedrockExternal"),
                Localizer.Get("Net_BedrockExternalDetail"));
            return;
        }

        var port = CrossplayService.BoundBedrockPort(_server.Config) ?? CrossplayService.DefaultBedrockPort;
        BedrockStep.Set(StepState.Running, Localizer.Get("Net_StepBedrock"), Localizer.Get("Net_Measuring"));
        run.Addresses.Add($"{Localizer.Get("Net_RowBedrock")}: 127.0.0.1:{port}");

        var local = await ConnectionProbe.SampleAsync(
            c => LineProbe.TcpRoundTripAsync("127.0.0.1", port, Wait, c),
            Samples, Gap, Live(BedrockStep), ct);
        var (state, key) = JudgeBedrock(local.AnyReply,
            hasTunnel: !string.IsNullOrWhiteSpace(_server.Crossplay.BedrockHost), signaling);
        BedrockStep.Set(state, Localizer.Get(key), Localizer.Get(key + "Detail"),
            local.AnyReply ? $"TCP {port}" : Localizer.Get("Net_NoAnswer"));
        Rows.Add(ProbeRow.From(Localizer.Get("Net_RowBedrock"), local));
    }

    /// <summary>What the Bedrock step says, as a state and the key of its sentence.</summary>
    /// <remarks>With <c>hybrid</c> signaling the tunnel may well be a NetherNet one, so no warning.</remarks>
    internal static (StepState State, string Key) JudgeBedrock(bool listening, bool hasTunnel, string signaling)
    {
        if (!listening) return (StepState.Bad, "Net_BedrockOff");
        return hasTunnel && signaling != "hybrid"
            ? (StepState.Fair, "Net_BedrockLanOnly")
            : (StepState.Good, "Net_BedrockOk");
    }

    private string ReadSignalingMode()
    {
        var path = GeyserConfigService.ConfigPath(_server.Config.FolderPath, _server.Config.Type);
        try
        {
            return path is not null && File.Exists(path)
                ? GeyserConfigService.SignalingMode(AtomicTextFile.Read(path))
                : "builtin";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "builtin";
        }
    }

    /// <summary>The chart of round trips, and the one line saying what the server is.</summary>
    internal void ShowSamples(RunState run)
    {
        var series = run.Tunnel.AnyReply ? run.Tunnel : run.Local;
        SamplesSeries = series.Samples.ToList();
        SamplesTitle = Localizer.Format(run.Tunnel.AnyReply ? "Net_SamplesTunnelFmt"
            : "Net_SamplesLocalFmt",
            series.Received);

        if (run.Status is not null)
            // Not its protocol number: some servers report back whatever the ping asked with.
            run.Addresses.Add(Localizer.Format("Net_ServerInfoFmt", run.Status.Version,
                run.Status.Online, run.Status.Max));
        var shown = run.OwnAddress is { } own ? run.Addresses.Append(own) : run.Addresses;
        AddressesText = string.Join("   ·   ", shown);
    }

    /// <summary>Stops a test in progress: the page is going away.</summary>
    internal void Cancel() => _cts?.Cancel();

    /// <summary>Stops a test in progress and lets go of its token, for a server that is being removed.</summary>
    public void Dispose()
    {
        Cancel();
        _cts?.Dispose();
        _cts = null;
        GC.SuppressFinalize(this);
    }

    /// <summary>Cancels what was running and hands out the token for what runs next.</summary>
    private CancellationToken Renew()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        return _cts.Token;
    }

    // ---------------------------------------------------------------- judging

    /// <summary>Shows each round trip in the badge as it arrives, so the step visibly works.</summary>
    /// <remarks>
    /// Only while the step is still running: Progress posts, so the last sample can arrive after the
    /// step has been judged, and it used to overwrite the average with "1 ms…".
    /// </remarks>
    private static IProgress<double> Live(ConnectionStepViewModel step) =>
        new Progress<double>(ms =>
        {
            if (step.State == StepState.Running) step.Badge = Ms(ms) + "…";
        });

    /// <summary>Good, fair or bad by the average round trip; loss makes it worse.</summary>
    internal static StepState Grade(LatencyStats stats, double good, double fair)
    {
        if (!stats.AnyReply) return StepState.Bad;
        var state = stats.Average < good ? StepState.Good : stats.Average < fair ? StepState.Fair
            : StepState.Bad;
        if (stats.Loss > 0.25) return StepState.Bad;
        if (stats.Loss > 0 && state == StepState.Good) return StepState.Fair;
        return state;
    }

    private static void Judge(ConnectionStepViewModel step, LatencyStats stats, double good, double fair,
        string prefix)
    {
        var state = Grade(stats, good, fair);
        var key = !stats.AnyReply ? "NoReply" : state.ToString();
        step.Set(state, Localizer.Get($"{prefix}{key}"), Localizer.Get($"{prefix}{key}Detail"),
            stats.AnyReply ? Ms(stats.Average) : Localizer.Get("Net_NoAnswer"));
    }

    internal void JudgeInternet(LatencyStats latency, Throughput up)
    {
        if (!latency.AnyReply)
        {
            InternetStep.Set(StepState.Bad, Localizer.Get("Net_InternetNone"),
                Localizer.Get("Net_InternetNoneDetail"),
                Localizer.Get("Net_NoAnswer"));
            return;
        }

        var byLatency = Grade(latency, good: 50, fair: 120);
        var byUpload = up.Mbps <= 0 ? StepState.Fair : up.Mbps < 3 ? StepState.Bad : up.Mbps < 10
            ? StepState.Fair : StepState.Good;
        var state = (StepState)Math.Max((int)byLatency, (int)byUpload);
        // About one megabit a player, which is generous: past a hundred the number stops meaning much.
        var players = Math.Clamp((int)Math.Floor(up.Mbps), 1, 100);

        var (title, detail) = state switch
        {
            StepState.Good => ("Net_InternetGood",
                Localizer.Format("Net_InternetGoodDetailFmt", players)),
            // Nothing went up: the line was not measured, which is not the same as lag.
            StepState.Fair when up.Mbps <= 0 && byLatency == StepState.Good =>
                ("Net_InternetNoSpeed", Localizer.Get("Net_InternetNoSpeedDetail")),
            StepState.Fair when byUpload >= byLatency && up.Mbps > 0 =>
                ("Net_InternetFair", Localizer.Format("Net_InternetSlowUpFmt", players)),
            StepState.Fair => ("Net_InternetFair", Localizer.Get("Net_InternetLaggyDetail")),
            _ => ("Net_InternetBad", Localizer.Get("Net_InternetBadDetail")),
        };
        InternetStep.Set(state, Localizer.Get(title), detail,
            up.Mbps > 0 ? "↑ " + Mbps(up) + " · " + Ms(latency.Average) : Ms(latency.Average));
    }

    internal void Conclude()
    {
        var measured = Steps.Where(s => s.State is StepState.Good or StepState.Fair or StepState.Bad)
            .ToList();
        var worst = measured.OrderByDescending(s => (int)s.State).FirstOrDefault();
        if (worst is null || worst.State == StepState.Good)
        {
            VerdictState = StepState.Good;
            // An address of their own answered from inside, which is not yet a friend getting in.
            Verdict = Localizer.Get(ServerWasOff || _server.Tunnel.UsesOwnAddress
                ? "Net_VerdictPartial" : "Net_VerdictGood");
            return;
        }
        VerdictState = worst.State;
        Verdict = Localizer.Format("Net_VerdictFmt", worst.Title, worst.Detail);
    }

    // ---------------------------------------------------------------- report

    /// <remarks>
    /// In the app's language, as the page is: it is pasted to whoever helps, and it used to mix the
    /// page's sentences with enum names ("[Fair]") and English headers.
    /// </remarks>
    internal void WriteReport(List<string> addresses, Throughput down, Throughput up)
    {
        foreach (var step in Steps)
            _report.AppendLine($"[{StateName(step.State)}] {step.Title} — {step.Badge} — {step.Detail}");
        _report.AppendLine();
        _report.AppendLine($"{Localizer.Get("Net_ColStretch")}: {Localizer.Get("Net_ColMin")} / " +
                           $"{Localizer.Get("Net_ColAvg")} / {Localizer.Get("Net_ColMax")} / " +
                           $"{Localizer.Get("Net_ColJitter")} (ms) / {Localizer.Get("Net_ColLoss")}");
        foreach (var row in Rows)
            _report.AppendLine($"{row.Name}: {row.Min} / {row.Average} / {row.Max} / {row.Jitter} / {row.Loss}");
        _report.AppendLine($"{Localizer.Get("Net_Download")}: {Mbps(down)} · " +
                           $"{Localizer.Get("Net_Upload")}: {Mbps(up)} · " +
                           $"{Localizer.Get("Net_Peak")}: {PeakText}");
        foreach (var a in addresses) _report.AppendLine(a);
        _report.AppendLine(Verdict);
    }

    /// <summary>What Copy puts on the clipboard.</summary>
    internal string Report => _report.ToString();

    private bool CanCopy => !IsTesting && _report.Length > 0;

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private async Task CopyReport()
    {
        if (await Shell.Window.CopyAsync(Report)) CopyText = Localizer.Get("Net_Copied");
    }

    // ---------------------------------------------------------------- formats

    /// <summary>A step's state as the report names it; one never reached was not tested.</summary>
    private static string StateName(StepState state) => Localizer.Get(state switch
    {
        StepState.Good => "Net_StateGood",
        StepState.Fair => "Net_StateFair",
        StepState.Bad => "Net_StateBad",
        _ => "Net_StateSkipped",
    });

    private static string Ms(double ms) => ProbeRow.Number(ms) + " ms";

    private static string Mbps(Throughput t) =>
        t.Mbps <= 0 ? "—" : t.Mbps.ToString(t.Mbps < 10 ? "0.0" : "0", CultureInfo.CurrentCulture) + " Mb/s";

    /// <summary>The upload peak, in decimal units like the Mb/s beside it: 8 Mb/s is 1 MB/s.</summary>
    private static string Bytes(double bytes) =>
        bytes >= 1_000_000 ? ByteSize.Megabytes(bytes / 1_000_000, "0.0")
        : Localizer.Format("Unit_KbFmt", (bytes / 1_000).ToString("0", CultureInfo.CurrentCulture));
}
