using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>
/// The memory half: what the server starts with, and the notice a server moved to Automatic mode by
/// the update shows.
/// </summary>
/// <remarks>
/// The decision itself is <see cref="MemoryProfile.Plan"/>, which is pure. This part gathers what it
/// needs, which means starting a JVM to ask what it is and whether it takes the flags, so it runs off
/// the UI thread, and it keeps the budget in step with the process.
/// </remarks>
public sealed partial class ServerResourcesViewModel
{
    /// <summary>What the current, or last, run started with. Null before the first start.</summary>
    public MemoryPlan? MemoryPlan { get; private set; }

    /// <summary>True while the server runs Automatic without its owner having chosen it.</summary>
    public bool ShowMemoryNotice => MemoryProfile.ShowsMigrationNotice(Config);

    /// <summary>The notice's way back, with the numbers it goes back to.</summary>
    public string MemoryNoticeManualText =>
        Localizer.Format("Mem_NoticeManualFmt", Config.MinRamGb, Config.MaxRamGb);

    /// <summary>What the RAM card explains on hover. A native server has no Java line under the figure.</summary>
    public string RamTipText => Localizer.Get(ServerTypeCatalog.IsNative(Config.Type) ? "Mem_RamTipNative" : "Mem_RamTip");

    /// <summary>Stays Automatic, which is a choice now, so the notice goes.</summary>
    [RelayCommand]
    private void KeepAutomaticMemory()
    {
        Config.MemoryMode = MemoryMode.Automatic;
        _host.Save();
    }

    /// <summary>Goes back to the two numbers the server had, from its next start.</summary>
    [RelayCommand]
    private void ReturnToManualMemory()
    {
        Config.MemoryMode = MemoryMode.Manual;
        _host.Save();
    }

    /// <summary>
    /// Decides what this start gets, and the console lines that say so. Off the UI thread: it may
    /// start a JVM twice, once to read what it is and once to check it takes the flags.
    /// </summary>
    /// <remarks>
    /// The ceiling is set aside in <see cref="MemoryBudget"/> from here on; whoever asked gives it back
    /// if the server does not start. Everything slow is worked out before taking the budget, or after
    /// letting go of it: dropping flags does not change the ceiling.
    /// </remarks>
    private (MemoryPlan Plan, List<string> Notes) PlanMemory()
    {
        var config = Config;

        // A native server has no heap to size and no JVM to pass flags to. Ceiling 0 is "unknown"
        // to everything that judges memory against it, which is the truth.
        if (ServerTypeCatalog.IsNative(config.Type))
        {
            _runJavaMajor = 0;
            _runModCount = 0;
            return (new MemoryPlan(MemoryMode.Manual, 0, [], MemoryCeilingReason.Manual, false), []);
        }

        var java = _java.GetRuntime(config.JavaPath);
        var mods = MemoryProfile.CountMods(config);
        var history = MemoryHistoryStore.For(config.Id);
        var boost = history.TakeNextStartBoost();
        var learned = MemoryLearner.Next(history.Sessions, MemoryProfile.FloorMb(mods),
            MemoryProfile.EstimateCeilingMb(mods));
        var inputs = new MemoryInputs(config, java, mods, SystemMemory.TotalMb(), 0,
            MemoryPreferences.DedicatedMachine, boost, learned);
        var plan = MemoryBudget.PlanAndReserve(config.Id,
            others => MemoryProfile.Plan(inputs with { ReservedByOthersMb = others }));

        _runJavaMajor = java.Major;
        _runModCount = mods;

        var notes = new List<string>();
        if (plan.Mode == MemoryMode.Manual) return (WithGcLog(plan, java), notes);

        var dropped = false;
        while (!_java.AcceptsFlags(config.JavaPath, plan.Flags) && MemoryProfile.WithoutLastOptionalFlag(plan) is { } fewer)
        {
            plan = fewer;
            dropped = true;
        }
        // Only said when the smaller set is one the Java took: a Java that does not run at all fails
        // every check, and its own error says far more than this would.
        if (dropped && _java.AcceptsFlags(config.JavaPath, plan.Flags))
            notes.Add(Localizer.Get("Msg_MemoryFlagsFallback"));

        notes.Add(Localizer.Format("Msg_MemoryPlanFmt",
            ByteSize.Format(plan.CeilingMb * 1024 * 1024), ReasonText(plan.Reason, mods)));
        if (plan.CappedTo32Bit)
            notes.Add(Localizer.Get("Msg_Java32BitCap"));
        plan = WithGcLog(plan, java);
        if (MemoryAgent.ShouldUse(config, java, MemoryPreferences.AgentEnabled) && MemoryAgent.Install(config.FolderPath))
        {
            plan = plan with { Flags = plan.Flags.Concat([MemoryAgent.Flag]).ToList() };
            notes.Add(Localizer.Get("Msg_AgentOn"));
        }
        _runJavaMajorForAgent = java.Major;
        return (plan, notes);
    }

    /// <summary>The plan with the GC log flag after its memory flags, when the Java takes it.</summary>
    private MemoryPlan WithGcLog(MemoryPlan plan, JavaService.JavaRuntime java)
    {
        var log = GcLogging.FlagsFor(Config, java);
        return log.Count == 0 ? plan : plan with { Flags = plan.Flags.Concat(log).ToList() };
    }

    /// <summary>Why the ceiling is what it is, in a few words for the console and the settings.</summary>
    internal static string ReasonText(MemoryCeilingReason reason, int modCount) => reason switch
    {
        MemoryCeilingReason.KeptPrevious => Localizer.Get("Mem_ReasonKept"),
        MemoryCeilingReason.Budget => Localizer.Get("Mem_ReasonBudget"),
        MemoryCeilingReason.Boosted => Localizer.Get("Mem_ReasonBoost"),
        MemoryCeilingReason.Learned => Localizer.Get("Mem_ReasonLearned"),
        MemoryCeilingReason.RaisedAfterPressure => Localizer.Get("Mem_ReasonPressure"),
        MemoryCeilingReason.Floor => Localizer.Get("Mem_ReasonFloor"),
        _ when modCount > 0 => Localizer.Format("Mem_ReasonModsFmt", modCount),
        _ => Localizer.Get("Mem_ReasonNoMods")
    };

    // --- Measuring ---------------------------------------------------------------------------------
    // The JVM writes a GC log; this reads it as the run goes, and keeps what it says in the server's
    // memory history when the run ends. All of it is for the later phases to decide with; none of it
    // changes how a server starts.

    private MemorySessionTracker? _memTracker;
    private GcLogTail? _gcTail;
    private Task _gcPump = Task.CompletedTask;

    /// <summary>
    /// The end of the last run being written to the history. The next start waits for it: a server
    /// that crashed out of memory restarts at once, and its next ceiling is decided from that run.
    /// </summary>
    private Task _memoryFinish = Task.CompletedTask;
    private volatile bool _sawOutOfMemory;
    private int _runJavaMajor;
    private int _runModCount;

    // --- the memory agent ---

    private int _runJavaMajorForAgent;
    private bool _agentRun;
    private volatile bool _sawAgentLoadError;
    private HeapMargins _margins = HeapMargins.Relaxed;
    private int _agentTicks;

    /// <summary>One check of the machine's free memory in this many ticks of the 2 s stats timer: every 10 s.</summary>
    private const int AgentEveryTicks = 5;

    /// <summary>The line under the RAM figure: what Java has in use and what it holds, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRamDetail))]
    private string _ramDetailText = "";

    /// <summary>True when there is a Java reading to show under the RAM figure.</summary>
    public bool HasRamDetail => RamDetailText.Length > 0;

    /// <summary>Starts measuring the run that is about to launch.</summary>
    internal void BeginMemoryRun(MemoryPlan plan)
    {
        var props = _properties.Read(Config.PropertiesPath);
        _sawOutOfMemory = false;
        _saidNoWindows = false;
        _agentRun = plan.Flags.Contains(MemoryAgent.Flag);
        _sawAgentLoadError = false;
        _margins = HeapMargins.Relaxed;
        _agentTicks = 0;
        _memTracker = new MemorySessionTracker(new MemorySessionStart(
            DateTime.UtcNow, plan.Mode, plan.CeilingMb, _runJavaMajor, _runModCount,
            ServerPropertiesService.GetInt(props, "view-distance", ServerPropertiesService.DefaultViewDistance),
            ServerPropertiesService.GetInt(props, "simulation-distance",
                ServerPropertiesService.DefaultSimulationDistance)));
        _gcTail = plan.Flags.Any(f => f.StartsWith("-Xlog:gc:file=", StringComparison.Ordinal))
            ? new GcLogTail(GcLogging.LogPath(Config.FolderPath))
            : null;
        _gcPump = Task.CompletedTask;
        _gcLogFailureNoted = false;
    }

    /// <summary>Gives up on a run whose process never started.</summary>
    internal void AbandonMemoryRun()
    {
        _memTracker = null;
        _gcTail = null;
    }

    /// <summary>One look at the GC log, off the UI thread, and what it says shown on the card.</summary>
    private void PumpGcLog()
    {
        if (_memTracker is not { } tracker || _gcTail is not { } tail || !_gcPump.IsCompleted) return;
        _gcPump = ReadGcLogAsync(tracker, tail);
    }

    /// <remarks>
    /// A look that fails (the log rotated away under it, a line it cannot take) is logged, once per
    /// run, and the next pulse looks again. It used to fault a task nobody observed: nothing said why
    /// the card stopped moving, and the error surfaced later as an unobserved task exception.
    /// </remarks>
    internal async Task ReadGcLogAsync(MemorySessionTracker tracker, GcLogTail tail)
    {
        try
        {
            var folder = Config.FolderPath;
            var useAgent = _agentRun;
            var (lines, status) = await Task.Run(() => (tail.ReadNewLines(),
                useAgent ? MemoryAgent.ReadStatus(folder, DateTime.UtcNow, TimeSpan.FromSeconds(20)) : null));
            ApplyGcLines(tracker, lines);
            if (ReferenceEquals(tracker, _memTracker)) ShowJavaHeap(tracker, status);
        }
        catch (Exception ex)
        {
            if (_gcLogFailureNoted) return;
            _gcLogFailureNoted = true;
            Safe.Note("memory", "read the GC log", ex);
        }
    }

    /// <summary>
    /// Whether this run's GC log has already failed once (it is logged only the first time).
    /// </summary>
    private bool _gcLogFailureNoted;

    private void ApplyGcLines(MemorySessionTracker tracker, IReadOnlyList<string> lines)
    {
        foreach (var line in lines)
        {
            if (GcLogLine.TryParse(line, out var gc))
            {
                tracker.Add(gc);
                _perf.AddGc(DateTime.UtcNow, gc);
            }
            else if (GcLogLine.TryParseCollector(line, out var collector)) tracker.NoteCollector(collector);
        }
    }

    /// <summary>
    /// The line under the RAM figure. The agent's own report, when it is recent, is preferred to the GC
    /// log: it comes from inside the JVM, a few seconds old at most, instead of from the last collection.
    /// </summary>
    private void ShowJavaHeap(MemorySessionTracker tracker, AgentStatus? status = null)
    {
        const long Mb = 1024 * 1024;
        var live = status?.LiveAfterGc is { } l ? l : tracker.LiveMb * Mb;
        var held = status is { HeapCommitted: > 0 } ? status.HeapCommitted : tracker.CommittedMb * Mb;
        RamDetailText = held > 0
            ? Localizer.Format("Mem_RamJavaFmt", ByteSize.Format(live), ByteSize.Format(held))
            : "";
    }

    /// <summary>
    /// Holds the heap tighter while the machine is short of memory, and lets it go once it is not.
    /// The app decides here; the agent in the server only carries out what the control file says.
    /// </summary>
    internal void AdjustAgent()
    {
        if (!_agentRun || ++_agentTicks % AgentEveryTicks != 0) return;

        var total = SystemMemory.TotalMb();
        var free = SystemMemory.AvailableMb();
        var share = total > 0 && free > 0 ? (double)free / total : -1;
        var next = MemoryAgentPolicy.Decide(_margins, share, _host.PlayersOnline());
        if (next == _margins) return;

        try
        {
            MemoryAgent.WriteControl(Config.FolderPath, next);
        }
        catch
        {
            return;   // tried again at the next check
        }
        _margins = next;
        _host.Say(Localizer.Get(next == HeapMargins.Tight ? "Msg_AgentTight" : "Msg_AgentRelaxed"));
    }

    /// <summary>
    /// If the server died at its start over the agent, notes the pair of this Java and this agent so no
    /// start uses it again, and starts the server without it. True when that is what happened.
    /// </summary>
    internal bool TryRecoverFromAgentFailure()
    {
        if (!_agentRun || !_sawAgentLoadError || DateTime.UtcNow - _host.StartedAtUtc() > MemoryAgent.StartupWindow)
            return false;

        MemoryAgent.RecordFailure(_runJavaMajorForAgent, MemoryAgent.EmbeddedHash);
        _agentRun = false;
        _host.Say(Localizer.Get("Msg_AgentFailed"));
        _host.RestartWithoutAgent();
        return true;
    }

    /// <summary>Notes a console line that says the JVM could not load the agent.</summary>
    internal void WatchForAgentError(string line)
    {
        if (_agentRun && MemoryAgent.IsLoadError(line)) _sawAgentLoadError = true;
    }

    private bool _saidNoWindows;

    /// <summary>Says why, once a run, when a mod fails because it wanted to open a window.</summary>
    internal void WatchForWindow(string line)
    {
        if (_saidNoWindows || !line.Contains("java.awt.HeadlessException", StringComparison.Ordinal)) return;
        _saidNoWindows = true;
        UiThread.Run(() => _host.Say(Localizer.Get("Msg_ModWantedWindow")));
    }

    /// <summary>Notes a console line that says the server ran out of memory.</summary>
    internal void WatchForOutOfMemory(string line)
    {
        if (!line.Contains("java.lang.OutOfMemoryError", StringComparison.Ordinal)) return;
        _sawOutOfMemory = true;
        UiThread.Run(_perf.OutOfMemory);
    }

    /// <summary>
    /// Ends the run being measured: reads what the log still has, and keeps the run in the history
    /// if it taught anything. Safe to call twice; the second call finds nothing to do.
    /// </summary>
    internal async Task FinishMemoryRunAsync(SessionEnd end)
    {
        if (_memTracker is not { } tracker) return;
        var tail = _gcTail;
        var pump = _gcPump;
        var oom = _sawOutOfMemory;
        _memTracker = null;
        _gcTail = null;
        RamDetailText = "";

        try
        {
            await pump;
            if (tail is not null) ApplyGcLines(tracker, await Task.Run(tail.ReadNewLines));
            if (oom) tracker.NoteOutOfMemory();
            if (!tracker.HasData) return;

            var session = tracker.Finish(DateTime.UtcNow, end);
            var id = Config.Id;
            await Task.Run(() => MemoryHistoryStore.For(id).Add(session));
        }
        catch
        {
            // What the history keeps is for tuning; failing to write it is not worth a message.
        }
    }

    /// <summary>
    /// The memory this run gets. Decided in the background because it asks the Java what it is,
    /// which also leaves the version remembered for the one Start asks when building the command
    /// line, instead of starting a JVM on the UI thread.
    /// </summary>
    internal async Task<MemoryPlan> DecideMemoryAsync()
    {
        await _memoryFinish;
        var (plan, notes) = await Task.Run(PlanMemory);
        foreach (var note in notes) _host.Say(note);
        MemoryPlan = plan;
        return plan;
    }

    /// <summary>Starts writing the run that just ended into the history; the next start waits for it.</summary>
    internal void FinishRun(SessionEnd end) => _memoryFinish = FinishMemoryRunAsync(end);
}
