using System;
using System.Collections.Generic;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>What a server's memory and performance need from the server they belong to.</summary>
/// <param name="State">Whether the server is up.</param>
/// <param name="CurrentProcess">The process to measure, or null.</param>
/// <param name="StartedAtUtc">When that process started.</param>
/// <param name="SendToConsole">Types a command into the server's console.</param>
/// <param name="Say">Writes a line in the server's console.</param>
/// <param name="Save">The config changed and has to be written down.</param>
/// <param name="PlayersOnline">How many are on: what the memory is judged against.</param>
/// <param name="RestartWithoutAgent">Starts again after the memory agent kept the server from starting.</param>
internal sealed record ResourcesHost(
    Func<ServerState> State,
    Func<Process?> CurrentProcess,
    Func<DateTime> StartedAtUtc,
    Action<string> SendToConsole,
    Action<string> Say,
    Action Save,
    Func<int> PlayersOnline,
    Action RestartWithoutAgent);

/// <summary>
/// A server's memory and speed: what a run starts with, the CPU, RAM and uptime figures while it
/// runs, and how it is coping.
/// </summary>
public sealed partial class ServerResourcesViewModel : ObservableObject
{
    private readonly ResourcesHost _host;
    private readonly ServerPropertiesService _properties;
    private readonly JavaService _java;
    private readonly ProcessStatsService _stats = new();

    internal ServerResourcesViewModel(ServerConfig config, ServerPropertiesService properties,
        JavaService java, BackupCoordinator backups, ResourcesHost host)
    {
        Config = config;
        _properties = properties;
        _java = java;
        _host = host;
        InitPerformance(backups);
    }

    private ServerConfig Config { get; }

    /// <summary>Raises the change of one property: the config's effects table says which.</summary>
    internal void Announce(string name) => OnPropertyChanged(name);

    [ObservableProperty]
    private string _cpuText = "—";

    [ObservableProperty]
    private string _ramText = "—";

    [ObservableProperty]
    private string _uptimeText = "—";

    // --- CPU/RAM history for the mini charts (2 s sampling → 150 samples ≈ last 5 minutes) ---
    private const int MaxStatSamples = 150;
    private readonly List<double> _cpuHistory = new();
    private readonly List<double> _ramHistory = new();

    [ObservableProperty]
    private IReadOnlyList<double>? _cpuSeries;

    [ObservableProperty]
    private IReadOnlyList<double>? _ramSeries;

    /// <summary>A new process: its CPU figure is the difference from its own first sample.</summary>
    internal void ResetSampling() => _stats.Reset();

    /// <summary>Nothing is running: no figures and no chart.</summary>
    internal void ClearFigures()
    {
        CpuText = RamText = UptimeText = "—";
        _cpuHistory.Clear();
        _ramHistory.Clear();
        CpuSeries = null;
        RamSeries = null;
    }

    internal void UpdateStats()
    {
        var sample = _stats.Sample(_host.CurrentProcess(),
            Config.Type == ServerType.Horizon ? HorizonSetup.EngineProcessName : null);
        if (sample is null)
        {
            CpuText = RamText = UptimeText = "—";
            return;
        }

        // The memory only this server holds, not the working set Task Manager shows (see ProcessMemory).
        var ramMb = MemoryReadout.OwnMb(sample, _memTracker?.Collector ?? GcCollector.Unknown);
        _memTracker?.AddSample(sample.PrivateMb, _host.PlayersOnline());
        PumpGcLog();
        FeedPerformance(sample);

        CpuText = $"{sample.CpuPercent:0.#} %";
        RamText = ByteSize.Megabytes(ramMb);
        UptimeText = FormatUptime(sample.Uptime);

        // Feed the mini charts; snapshots because the Sparkline control re-renders per assignment.
        _cpuHistory.Add(sample.CpuPercent);
        _ramHistory.Add(ramMb);
        if (_cpuHistory.Count > MaxStatSamples) _cpuHistory.RemoveAt(0);
        if (_ramHistory.Count > MaxStatSamples) _ramHistory.RemoveAt(0);
        CpuSeries = _cpuHistory.ToArray();
        RamSeries = _ramHistory.ToArray();
    }

    internal static string FormatUptime(TimeSpan t) =>
        t.TotalHours >= 1
            ? Localizer.Format("Uptime_HmsFmt", (int)t.TotalHours, t.Minutes, t.Seconds)
            : Localizer.Format("Uptime_MsFmt", t.Minutes, t.Seconds);
}
