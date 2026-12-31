using System;
using System.Threading.Tasks;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>What a server's tunnel needs from the server it belongs to.</summary>
/// <param name="Name">The server's name, which a tunnel made for it is called after.</param>
/// <param name="State">Whether the server is up: half of what the signal bars show.</param>
/// <param name="Say">Writes a line in the server's console.</param>
/// <param name="Save">The config changed and has to be written down.</param>
internal sealed record ServerTunnelHost(
    Func<string> Name,
    Func<ServerState> State,
    Action<string> Say,
    Action Save);

/// <summary>
/// A server's Playit tunnel: which agent serves it, its public address, and the signal bars that
/// sum up whether anybody can get in.
/// </summary>
public sealed partial class ServerTunnelViewModel : ObservableObject
{
    private static readonly IBrush BrushSignalGreen = FixedBrush.Of(ReachabilitySignal.ReachableColour);

    private readonly ServerTunnelHost _host;
    private readonly PlayitManager _playit = PlayitManager.Shared;
    private readonly PlayitAgentRunner _agent = PlayitAgentRunner.Shared;
    private readonly Action<PlayitState> _onPlayitStateChanged;
    private readonly Action<AgentRunState> _onAgentStateChanged;

    /// <summary>Finds the public address of this server's Playit tunnel, and makes the tunnel.</summary>
    private readonly TunnelAddressTracker _tunnel;
    // Whose the server's tunnel is and whether it is switched off, from the last lookup.
    private TunnelOwner _tunnelOwner;
    private bool _tunnelDisabled;
    private string? _tunnelBlocked;

    internal ServerTunnelViewModel(ServerConfig config, ServerPropertiesService properties,
        PlayitApiService playitApi, ServerTunnelHost host)
    {
        Config = config;
        _host = host;
        _tunnelAddress = config.TunnelAddress;

        // Keep a reference to the handler: the manager is shared, so it must be unsubscribed
        // in Deactivate or replaced view models would leak.
        // Both the legacy system service (PlayitManager) and our embedded agent (PlayitAgentRunner)
        // can drive the tunnel; the panel reflects whichever is in play (see PlayitStatus.Effective).
        _onPlayitStateChanged = _ => UiThread.Run(RefreshPlayit);
        _onAgentStateChanged = _ => UiThread.Run(RefreshPlayit);

        _tunnel = CreateTunnelTracker(config, properties, playitApi);
    }

    private ServerConfig Config { get; }

    /// <summary>Starts following the shared Playit state and looks the address up.</summary>
    internal void Activate()
    {
        _playit.StateChanged += _onPlayitStateChanged;
        _agent.StateChanged += _onAgentStateChanged;

        _playit.RefreshState();
        // Sync directly: the shared manager/agent may already know the state (another view model
        // refreshed it before we subscribed), in which case no change event will fire.
        RefreshPlayit();

        _ = _tunnel.RefreshAsync();
    }

    /// <summary>The mirror of <see cref="Activate"/>; only to be called after it.</summary>
    internal void Deactivate()
    {
        _playit.StateChanged -= _onPlayitStateChanged;
        _agent.StateChanged -= _onAgentStateChanged;
    }

    /// <summary>Asks the system's own Playit service how it is, when that matters.</summary>
    internal void RefreshSystemState()
    {
        // The system's own Playit service only matters when the app's agent is not the one in use:
        // asking it otherwise meant a systemctl every three seconds, per server, for an answer the
        // panel then ignored.
        if (!_agent.HasSecret || _tunnelOwner == TunnelOwner.Installed)
            _playit.RefreshState();
    }

    /// <summary>Looks the public address up again.</summary>
    internal Task RefreshAsync() => _tunnel.RefreshAsync();

    [ObservableProperty]
    private PlayitState _playitState = PlayitState.Stopped;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLongStatus))]
    private string _playitStatusText = Localizer.Get("Playit_Checking");

    /// <summary>
    /// Whether what Playit says is a sentence and not a word: "Active (background service)" is wide
    /// enough to leave the address beside it without room, so the buttons give up theirs.
    /// </summary>
    public bool HasLongStatus => !UsesOwnAddress && PlayitStatusText.Length > 16;

    /// <summary>The address Playit gave this server, whether or not it is the one friends are given.</summary>
    [ObservableProperty]
    private string? _tunnelAddress;

    /// <summary>Whether the owner wrote an address of their own, which goes before Playit's.</summary>
    public bool UsesOwnAddress => !string.IsNullOrWhiteSpace(Config.OwnAddress);

    /// <summary>The address friends are given: the owner's own when there is one, or else Playit's.</summary>
    public string? PublicAddress => UsesOwnAddress ? Config.OwnAddress!.Trim() : TunnelAddress;

    /// <summary>The owner wrote, changed or erased their own address.</summary>
    internal void OwnAddressChanged()
    {
        OnPropertyChanged(nameof(UsesOwnAddress));
        OnPropertyChanged(nameof(PublicAddress));
        OnPropertyChanged(nameof(HasLongStatus));
        OnPropertyChanged(nameof(TunnelStateText));
        CopyPublicAddressCommand.NotifyCanExecuteChanged();
        UpdateSignal();
    }

    /// <summary>How far along the public address is. Drives the line under the Playit row.</summary>
    [ObservableProperty]
    private TunnelAddressState _tunnelState = TunnelAddressState.Waiting;

    partial void OnTunnelStateChanged(TunnelAddressState value) =>
        OnPropertyChanged(nameof(TunnelStateText));

    /// <summary>One line saying what is happening, so the box is never blank without a reason.</summary>
    public string TunnelStateText => Localizer.Get(
        UsesOwnAddress ? "Tunnel_StateOwn" :
        // A tunnel Playit is not serving has no address to wait for: say why instead.
        PlayitStatus.BlockedKey(_tunnelBlocked) ??
        (TunnelState == TunnelAddressState.Ready
            ? PlayitStatus.ProblemKey(_tunnelOwner, _tunnelDisabled, _agent.State, _playit.State)
            : null)
        ?? TunnelAddressStates.KeyFor(TunnelState));

    private void SetTunnel(PlayitTunnel? tunnel)
    {
        _tunnelOwner = tunnel?.Owner ?? TunnelOwner.Unknown;
        _tunnelBlocked = tunnel?.Blocked;
        _tunnelDisabled = (tunnel?.Disabled ?? false) || (tunnel?.IsRefused ?? false);
        if (_tunnelOwner == TunnelOwner.Installed) _playit.RefreshState();
        RefreshPlayit();
    }

    [ObservableProperty]
    private IBrush _signalBrush = ServerViewModel.BrushGray;

    [ObservableProperty]
    private string _signalHint = Localizer.Get("Signal_Off");

    [ObservableProperty]
    private bool _showTunnelWarning;

    private TunnelAddressTracker CreateTunnelTracker(ServerConfig config,
        ServerPropertiesService properties, PlayitApiService playitApi) =>
        new(config, properties, playitApi, new TunnelHost(
            State: () => TunnelState,
            SetState: state => TunnelState = state,
            SetAddress: address => TunnelAddress = address,
            Say: line => _host.Say(line),
            RunOnUi: UiThread.Run,
            SetTunnel: SetTunnel));

    /// <summary>Recomputes the tunnel status/signal from whichever data-plane is in play.</summary>
    private void RefreshPlayit()
    {
        PlayitState = PlayitStatus.Effective(_tunnelOwner, _tunnelDisabled,
            _agent.HasSecret, _agent.State, _playit.State);
        // The wording follows the same agent the state does.
        var appAgent = _tunnelOwner switch
        {
            TunnelOwner.App => true,
            TunnelOwner.Installed => false,
            _ => _agent.HasSecret
        };
        PlayitStatusText = _tunnelDisabled
            ? Localizer.Get("Playit_TunnelDisabled")
            : PlayitStatus.Text(appAgent, _agent.State, PlayitState, _playit.IsInstalled);
        OnPropertyChanged(nameof(TunnelStateText));
        UpdateSignal();
    }

    /// <summary>Shows how reachable the server is: see <see cref="ReachabilitySignal"/>.</summary>
    internal void UpdateSignal()
    {
        var signal = ReachabilitySignal.For(_host.State(), Config.PlayitEnabled && !UsesOwnAddress, PlayitState);

        SignalBrush = signal.Kind switch
        {
            SignalKind.Transition => ServerViewModel.BrushAmber,
            SignalKind.Off => ServerViewModel.BrushGray,
            SignalKind.NoTunnel => ServerViewModel.BrushRed,
            _ => BrushSignalGreen
        };
        SignalHint = Localizer.Get(signal.HintKey);
        ShowTunnelWarning = signal.ShowTunnelWarning;
    }

    [RelayCommand(CanExecute = nameof(HasPublicAddress))]
    private async Task CopyPublicAddress()
    {
        if (PublicAddress is { Length: > 0 } address) await Shell.Window.CopyAsync(address);
    }

    private bool HasPublicAddress => !string.IsNullOrEmpty(PublicAddress);

    partial void OnTunnelAddressChanged(string? value)
    {
        var normalized = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (Config.TunnelAddress != normalized)
        {
            Config.TunnelAddress = normalized;
            _host.Save();
        }
        OnPropertyChanged(nameof(PublicAddress));
        CopyPublicAddressCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Creates (if it doesn't exist) the Playit tunnel for this server's port, using the write
    /// key. Messages are shown in the server's console.
    /// </summary>
    public Task CreateTunnelAsync(string writeKey) => _tunnel.CreateAsync(writeKey, _host.Name());
}
