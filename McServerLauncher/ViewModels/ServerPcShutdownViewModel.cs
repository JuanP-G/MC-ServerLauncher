using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>What <see cref="ServerPcShutdownViewModel"/> needs to know about its server.</summary>
/// <param name="Name">The server's name.</param>
/// <param name="IsRunning">Whether it is up, with players able to be on it.</param>
/// <param name="IsOn">Whether anything of it is going: starting, up, stopping or getting ready.</param>
/// <param name="WorldInUse">Whether a backup or a restore has hold of its world.</param>
/// <param name="People">How many people are on it.</param>
/// <param name="CanSeePlayers">Whether the console can be trusted to show who joins.</param>
/// <param name="ConfiguredMinutes">Its own "minutes with no players"; 0 is never.</param>
/// <param name="WakesOnDemand">Whether somebody joining starts it again.</param>
/// <param name="IdleLeft">What is left of the empty-server clock, or null while it is not running.</param>
/// <param name="Say">Writes a line in its console.</param>
public sealed record ServerPcShutdownHost(
    Func<string> Name,
    Func<bool> IsRunning,
    Func<bool> IsOn,
    Func<bool> WorldInUse,
    Func<int> People,
    Func<bool> CanSeePlayers,
    Func<int> ConfiguredMinutes,
    Func<bool> WakesOnDemand,
    Func<TimeSpan?> IdleLeft,
    Action<string> Say);

/// <summary>
/// "Switch off the PC when this server is empty", for one server: whether it is on, and how far along
/// it is. What switches the computer off is <see cref="PcShutdownViewModel"/>, which looks at all of them.
/// </summary>
/// <remarks>
/// <para>
/// It is for one time and lives in memory only. Written down, it would switch off the computer on some
/// other night, when nobody remembers having asked.
/// </para>
/// <para>
/// It has no clock of its own. The empty-server one (<see cref="IdleShutdownController"/>) already knows
/// when a server is really empty, down to asking the server itself, so this only tells it how long to
/// wait (<see cref="IdleMinutes"/>) and hears from it that the server was stopped.
/// </para>
/// <para>
/// Nothing counts until somebody has played. Switched on before the first friend arrives, a clock that
/// ran from that moment would turn the computer off before they got there, and with the computer off
/// nobody can wake the server.
/// </para>
/// </remarks>
public sealed partial class ServerPcShutdownViewModel(ServerPcShutdownHost host) : ObservableObject
{
    /// <summary>How long it has to be empty when the server has no limit of its own.</summary>
    public const int DefaultMinutes = 10;

    /// <summary>Somebody has been on since the server started, or since this was switched on.</summary>
    private bool _played;

    /// <summary>The empty-server clock is stopping it, which takes the stop's own backup too.</summary>
    private bool _idleStopping;

    /// <summary>The empty-server clock stopped it, and it has not been started since.</summary>
    private bool _idleStopped;

    /// <summary>Whether the computer is to be switched off once this server is empty.</summary>
    [ObservableProperty]
    private bool _isArmed;

    /// <summary>What the strip under the server's header says; empty for none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBand))]
    private string _bandText = string.Empty;

    public bool HasBand => BandText.Length > 0;

    /// <summary>Whether to offer it at all: see <see cref="PcPower.IsSupported"/>.</summary>
    public bool IsAvailable { get; } = PcPower.IsSupported;

    /// <summary>
    /// What it does; on Linux, also that nothing asks the open programs first, and on macOS, that the
    /// system is about to ask for a permission.
    /// </summary>
    public string ArmTip { get; } = Localizer.Get("Pc_ArmTip")
        + (OperatingSystem.IsLinux() ? Environment.NewLine + Localizer.Get("Pc_ArmTipSave") : string.Empty)
        + (OperatingSystem.IsMacOS() ? Environment.NewLine + Localizer.Get("Pc_ArmTipMac") : string.Empty);

    /// <summary>It was switched on or off.</summary>
    internal event Action? ArmedChanged;

    internal string Name => host.Name();
    internal bool IsOn => host.IsOn();
    internal bool WorldInUse => host.WorldInUse();

    /// <summary>Somebody played, everybody left, and the server is off with its world saved.</summary>
    internal bool IsDone => _played && _idleStopped && !_idleStopping && !host.IsOn();

    partial void OnIsArmedChanged(bool value)
    {
        // Called off with the server already off: who played, and that it emptied, belong to what was just
        // called off. Kept, switching it on again would end the night without anybody having joined.
        if (!value && !host.IsRunning()) _played = _idleStopped = false;
        ArmedChanged?.Invoke();
    }

    /// <summary>How many minutes empty the server is stopped after, with this switched on or not.</summary>
    /// <remarks>
    /// While nobody has come yet the server is kept up, or there would be nothing for them to join:
    /// except one that wakes on demand, which may sleep as it always does.
    /// </remarks>
    internal int IdleMinutes()
    {
        var configured = host.ConfiguredMinutes();
        if (!IsArmed) return configured;
        if (!_played) return host.WakesOnDemand() ? configured : 0;
        return configured > 0 ? configured : DefaultMinutes;
    }

    /// <summary>Called every couple of seconds while the server runs, before the empty-server clock.</summary>
    internal void Look()
    {
        if (host.People() > 0) _played = true;
        // Started again, or the stop did not work. Up, and not just "on": the word that the process has
        // ended can arrive after the stop itself has finished, and that is not a server that came back.
        if (!_idleStopping && host.IsRunning()) _idleStopped = false;
    }

    /// <summary>The server stopped, whoever stopped it.</summary>
    internal void ServerStopped()
    {
        if (!IsArmed) _played = false;   // the next run starts from nothing
    }

    /// <summary>Runs the empty-server clock's stop, and remembers that it was the one that stopped it.</summary>
    internal async Task StopForBeingEmptyAsync(Func<Task> stop)
    {
        _idleStopping = true;
        try { await stop(); }
        finally
        {
            _idleStopping = false;
            _idleStopped = true;
        }
    }

    /// <summary>The strip's Cancel.</summary>
    [RelayCommand]
    private void Disarm() => IsArmed = false;

    /// <summary>The user stopped the server themselves: they are here, and can switch the PC off too.</summary>
    internal void StoppedByHand() => IsArmed = false;

    /// <summary>Writes a line in this server's console, which is also what stays on disk.</summary>
    internal void Say(string line) => host.Say(line);

    /// <summary>Puts the strip up to date.</summary>
    /// <param name="waitingFor">What else is keeping the computer on, once this server is done.</param>
    internal void RefreshBand(string? waitingFor) =>
        BandText = !IsArmed ? string.Empty : waitingFor is not null && IsDone ? waitingFor : OwnBand();

    private string OwnBand()
    {
        if (_idleStopping) return Localizer.Get("Pc_BandStopping");
        if (host.IsRunning() && !host.CanSeePlayers()) return Localizer.Get("Pc_BandCannotSee");

        var configured = host.ConfiguredMinutes();
        var minutes = configured > 0 ? configured : DefaultMinutes;
        if (!_played || !host.IsRunning()) return Localizer.Format("Pc_BandWaitingFmt", minutes);
        return host.IdleLeft() is { } left
            ? Localizer.Format("Pc_BandCountingFmt", IdlePolicy.FormatCountdown(left))
            : Localizer.Format("Pc_BandPlayingFmt", minutes);
    }
}
