using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentIcons.Common;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>
/// Switches the computer off once the servers that asked for it are empty: the last two minutes, with a
/// way to call it off in the window and in the corner of the screen.
/// </summary>
/// <remarks>
/// <para>
/// Each server with it switched on (<see cref="ServerPcShutdownViewModel"/>) gets itself emptied and
/// stopped. The computer waits for all of them, and for anything else that is going: another server, or a
/// backup of any. Two servers with it on do not wait for each other, since each one stops by itself.
/// </para>
/// <para>
/// All of it is asked again every second, and once more as the time runs out. A friend knocking on the
/// sleeping server during those two minutes starts it, and that is enough to call the computer's end off
/// until they have left.
/// </para>
/// </remarks>
public sealed partial class PcShutdownViewModel : ObservableObject
{
    /// <summary>How long there is to call it off.</summary>
    public static readonly TimeSpan LastCall = TimeSpan.FromMinutes(2);

    /// <summary>
    /// More than this between two seconds is a computer that was asleep. The two minutes start over: they
    /// passed with the screen off, and whoever has just opened the lid would see it go dark again.
    /// </summary>
    private static readonly TimeSpan Slept = TimeSpan.FromSeconds(15);

    private readonly Func<IEnumerable<ServerPcShutdownViewModel>> _servers;
    private readonly Func<Task<string?>> _turnOff;
    private readonly Func<DateTime> _utcNow;
    private readonly DispatcherTimer _timer;

    private TimeSpan _left;
    private DateTime _lastLook;
    private ICountdownPopup? _popup;

    /// <summary>Switching it off server by server: looking between one and the next would start again.</summary>
    private bool _cancelling;

    /// <param name="servers">Every server in the list.</param>
    /// <param name="turnOff">Closes the app and the computer. Only returns when it could not: why.</param>
    /// <param name="utcNow">The clock. The real one unless a test supplies its own.</param>
    public PcShutdownViewModel(Func<IEnumerable<ServerPcShutdownViewModel>> servers, Func<Task<string?>> turnOff,
        Func<DateTime>? utcNow = null)
    {
        _servers = servers;
        _turnOff = turnOff;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.UIThread) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Look();
    }

    /// <summary>The last two minutes are running.</summary>
    [ObservableProperty]
    private bool _isLastCall;

    /// <summary>"The PC will switch off in 1:47."</summary>
    [ObservableProperty]
    private string _lastCallText = string.Empty;

    /// <summary>Which servers are empty, and what switching off means for whoever wants to join.</summary>
    [ObservableProperty]
    private string _lastCallDetail = string.Empty;

    /// <summary>The strip that says the system refused.</summary>
    public NoticeViewModel Failure { get; } = new();

    /// <summary>A server switched it on or off: looks at once, and goes on looking while any has it on.</summary>
    internal void ArmedChanged()
    {
        if (_cancelling) return;

        Look();
        if (Armed().Count > 0) _timer.Start();
        else _timer.Stop();
    }

    /// <summary>Calls it off, for every server.</summary>
    [RelayCommand]
    internal void Cancel()
    {
        _cancelling = true;
        try { foreach (var server in Armed()) server.IsArmed = false; }
        finally { _cancelling = false; }
        ArmedChanged();
    }

    /// <summary>Decides where things stand, and switches the computer off when the time is up.</summary>
    internal void Look()
    {
        var all = _servers().ToList();
        var armed = all.Where(server => server.IsArmed).ToList();
        var waitingFor = WaitingFor(all, armed);

        if (armed.Count == 0 || waitingFor is not null || !armed.All(server => server.IsDone)) EndLastCall();
        else CountDown(armed);

        // During the last two minutes the window's own strip says it, over every section.
        foreach (var server in all)
        {
            if (IsLastCall) server.BandText = string.Empty;
            else server.RefreshBand(waitingFor);
        }

        if (IsLastCall && _left <= TimeSpan.Zero) _ = TurnOffAsync(armed);
    }

    /// <summary>For tests: as if the two minutes were over.</summary>
    internal void RunOut()
    {
        _left = TimeSpan.Zero;
        Look();
    }

    private List<ServerPcShutdownViewModel> Armed() => _servers().Where(server => server.IsArmed).ToList();

    /// <summary>What keeps the computer on besides the servers' own players, or null for nothing.</summary>
    private static string? WaitingFor(List<ServerPcShutdownViewModel> all, List<ServerPcShutdownViewModel> armed)
    {
        if (all.FirstOrDefault(server => server.IsOn) is { } on)
            return Localizer.Format("Pc_BandOtherOnFmt", on.Name);
        if (all.FirstOrDefault(server => server.WorldInUse) is { } copying)
            return Localizer.Format("Pc_BandBackupFmt", copying.Name);
        return armed.FirstOrDefault(server => !server.IsDone) is { } waiting
            ? Localizer.Format("Pc_BandOtherWaitingFmt", waiting.Name)
            : null;
    }

    private void CountDown(List<ServerPcShutdownViewModel> armed)
    {
        var now = _utcNow();
        var passed = now - _lastLook;
        _lastLook = now;

        if (!IsLastCall || passed > Slept || passed < TimeSpan.Zero) _left = LastCall;
        else _left -= passed;

        LastCallText = Localizer.Format("Pc_LastCallFmt", IdlePolicy.FormatCountdown(_left > TimeSpan.Zero ? _left : TimeSpan.Zero));
        if (!IsLastCall)
        {
            IsLastCall = true;
            var names = string.Join(", ", armed.Select(server => server.Name));
            LastCallDetail = Localizer.Format("Pc_LastCallDetailFmt", names);
            // Whatever the notification settings say, and even in front of a game: unlike the rest of
            // them, this one is about something that is about to happen to the person reading it.
            _popup = Shell.Popups.Countdown(Localizer.Get("Pc_PopupHead"), names, Localizer.Get("Cancel"),
                Icon.Power, Cancel, NotificationPreferences.Global);
        }

        _popup?.Update(LastCallText, _left / LastCall);
    }

    private void EndLastCall()
    {
        IsLastCall = false;
        _popup?.Dispose();
        _popup = null;
    }

    private async Task TurnOffAsync(List<ServerPcShutdownViewModel> servers)
    {
        // For this time only, and before anything else: whatever happens next, it does not happen twice.
        Cancel();
        foreach (var server in servers) server.Say(Localizer.Get("Msg_PcTurningOff"));

        string? refusal;
        try { refusal = await _turnOff(); }
        catch (Exception ex) { refusal = ErrorMessages.Describe(ex); }
        if (refusal is null) return;

        var said = Localizer.Format("Msg_PcNotTurnedOffFmt", refusal);
        foreach (var server in servers) server.Say(said);
        Failure.Say(said);
    }
}
