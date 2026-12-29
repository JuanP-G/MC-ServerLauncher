using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>One line of the tunnels table.</summary>
/// <remarks>
/// Holds nothing but how to show a <see cref="TunnelRow"/> and the editing state of its name; every
/// action goes back to <see cref="TunnelsViewModel"/>, which is the only place that talks to the
/// account.
/// </remarks>
public partial class TunnelRowViewModel : ObservableObject
{
    private static readonly IBrush Ok = new ImmutableSolidColorBrush(Color.Parse(NotificationPalette.DefaultSuccess));
    private static readonly IBrush Warn = new ImmutableSolidColorBrush(Color.Parse(NotificationPalette.DefaultWarning));
    private static readonly IBrush Off = new ImmutableSolidColorBrush(Color.Parse(NotificationPalette.DefaultError));
    private static readonly IBrush Idle = new ImmutableSolidColorBrush(Color.Parse("#8B949E"));
    private static readonly IBrush NoTint = Brushes.Transparent;
    private static readonly IBrush WarnTint = new ImmutableSolidColorBrush(Color.Parse("#22" + NotificationPalette.DefaultWarning[1..]));

    private readonly TunnelsViewModel _owner;
    private readonly TunnelRow _row;

    public TunnelRowViewModel(TunnelsViewModel owner, TunnelRow row, bool canEdit = true)
    {
        _owner = owner;
        _row = row;
        _editName = row.Tunnel.Name;
        CanEdit = canEdit;
    }

    /// <summary>
    /// Whether the key this tunnel was read with may change it. The key of an agent the user installed
    /// can only read, so its tunnels are renamed and deleted on playit.gg, and the buttons say so.
    /// </summary>
    public bool CanEdit { get; }

    // A key that may only read is not the same as one the app cannot get at.
    private string LockedKey => _row.Tunnel.FromService ? "Tun_ProtectedTip" : "Tun_ReadOnlyTip";

    public string RenameTip => Localizer.Get(CanEdit ? "Tun_RenameTip" : LockedKey);
    public string DeleteTip => Localizer.Get(CanEdit ? "Title_DeleteTunnel" : LockedKey);

    public bool IsSwitchedOff => _row.Tunnel.Disabled;
    public bool IsSwitchedOn => !_row.Tunnel.Disabled;

    /// <summary>Not for a tunnel Playit itself refuses to serve: switching it would change nothing.</summary>
    public bool CanToggle => !_row.Tunnel.IsRefused;

    public string ToggleTip => Localizer.Get(!CanEdit ? LockedKey
        : IsSwitchedOff ? "Tun_EnableTip" : "Title_DisableTunnel");

    public string Id => _row.Tunnel.Id;
    public string Name => string.IsNullOrWhiteSpace(_row.Tunnel.Name) ? "—" : _row.Tunnel.Name;
    public string ProtoText => !_row.Tunnel.KnowsProtocol ? "—" : _row.Tunnel.IsUdp ? "UDP" : "TCP";
    public int LocalPort => _row.Tunnel.LocalPort;

    /// <summary>Why there is no name, for a tunnel whose agent does not tell it; else null.</summary>
    public string? NameTip => _row.Tunnel.FromService && string.IsNullOrWhiteSpace(_row.Tunnel.Name)
        ? NotTold("Tun_NoNameTip") : null;

    /// <summary>The same for the protocol, when the servers here do not settle it either.</summary>
    public string? ProtoTip => _row.Tunnel.KnowsProtocol ? null : NotTold("Tun_NoTypeTip");

    private string NotTold(string key) =>
        Localizer.Get(key) + (_owner.OffersNames ? "\n" + Localizer.Get("Tun_ShowNamesTip") : "");

    /// <summary>
    /// The agent that carries this tunnel, as it is called on playit.gg. The installed one does not say
    /// its name, but it is known to be the one on this PC.
    /// </summary>
    public string AgentText => !string.IsNullOrWhiteSpace(_row.Tunnel.AgentName) ? _row.Tunnel.AgentName
        : _row.Tunnel.FromService ? Localizer.Get("Tun_AgentInstalled") : "—";

    /// <summary>
    /// Where players connect. Bedrock has no SRV record, so its port is part of what they type.
    /// </summary>
    public string Address => _row.Tunnel.Address is not { Length: > 0 } host
        ? "—"
        : _row.Tunnel.IsUdp && _row.Tunnel.PublicPort > 0 ? $"{host}:{_row.Tunnel.PublicPort}" : host;

    public bool HasAddress => _row.Tunnel.Address is { Length: > 0 };

    public string ServerText => _row.Owners.Count == 0
        ? Localizer.Get("Tun_NoServer")
        : string.Join(", ", _row.Owners.Select(o => o.Name));

    public bool IsProblem => _row.Health != TunnelHealth.Ok;

    /// <summary>
    /// What keeps this tunnel from carrying players: switched off in Playit, or its agent stopped.
    /// </summary>
    private string? DownKey => (_row.Tunnel.IsRefused ? PlayitStatus.BlockedKey(_row.Tunnel.Blocked) : null) ?? PlayitStatus.ProblemKey(_row.Tunnel.Owner, _row.Tunnel.Disabled,
        PlayitAgentRunner.Shared.State, PlayitManager.Shared.State) switch
    {
        "Tunnel_StateDisabled" => "Tun_Hint_Disabled",
        "Tunnel_StateAppAgentOff" => "Tun_Hint_AppAgentOff",
        "Tunnel_StateInstalledOff" => "Tun_Hint_InstalledOff",
        _ => null,
    };

    public bool IsDown => DownKey is not null;

    // Playit has not published it yet: worth saying, not a fault.
    private bool IsWaiting => _row.Tunnel.Blocked == PlayitTunnel.PendingReason;

    /// <summary>Playit has announced it will switch this tunnel off or remove it.</summary>
    public bool IsExpiring => _row.Tunnel.Expiry is not null;

    public bool NeedsAttention => IsProblem || IsDown || IsExpiring;

    // The colours Playit's own site uses: red for switched off, grey for an agent that is not there.
    public IBrush DotBrush => _row.Tunnel.Disabled || _row.Tunnel.IsRefused ? Off : IsDown || IsWaiting ? Idle : IsProblem || IsExpiring ? Warn : Ok;
    public IBrush RowBackground => NeedsAttention ? WarnTint : NoTint;

    internal void RaiseState()
    {
        OnPropertyChanged(nameof(IsDown));
        OnPropertyChanged(nameof(NeedsAttention));
        OnPropertyChanged(nameof(DotBrush));
        OnPropertyChanged(nameof(RowBackground));
        OnPropertyChanged(nameof(HintText));
        OnPropertyChanged(nameof(HasHint));
    }

    public string? HintText => DownKey is { } down ? Localizer.Get(down)
        : _row.Tunnel.Expiry is { } expiry ? PlayitStatus.ExpiryText(expiry, DateTimeOffset.Now)
        : IsWaiting ? Localizer.Get("Tun_Block_Pending") : _row.Health switch
        {
            TunnelHealth.Orphan => Localizer.Get("Tun_Hint_Orphan"),
            TunnelHealth.Duplicate => Localizer.Get("Tun_Hint_Duplicate"),
            TunnelHealth.Shared => Localizer.Get("Tun_Hint_Shared"),
            _ => null,
        };

    public bool HasHint => HintText is not null;

    /// <summary>The name it would carry if named after its server, when that is not what it has.</summary>
    public string? SuggestedName => _row.NameDiffers ? _row.SuggestedName : null;

    public bool ShowSuggestion => SuggestedName is not null && !IsEditing && CanEdit;
    public string SuggestionText => Localizer.Format("Tun_UseNameFmt", SuggestedName);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSuggestion), nameof(IsNotEditing))]
    private bool _isEditing;

    public bool IsNotEditing => !IsEditing;

    [ObservableProperty]
    private string _editName;

    [RelayCommand]
    private void BeginRename()
    {
        if (!CanEdit) { _owner.OpenWebForChange(); return; }
        EditName = _row.Tunnel.Name;
        IsEditing = true;
    }

    [RelayCommand]
    private void CancelRename() => IsEditing = false;

    [RelayCommand]
    private async Task ConfirmRename()
    {
        var name = EditName?.Trim();
        IsEditing = false;
        if (string.IsNullOrEmpty(name) || name == _row.Tunnel.Name) return;
        await _owner.RenameAsync(Id, _row.Tunnel.Name, name);
    }

    [RelayCommand]
    private Task UseSuggested() =>
        SuggestedName is { } name ? _owner.RenameAsync(Id, _row.Tunnel.Name, name) : Task.CompletedTask;

    [RelayCommand]
    private Task Copy() => _owner.CopyAsync(Address);

    [RelayCommand]
    private Task Toggle()
    {
        if (CanEdit) return _owner.SetEnabledAsync(Id, Name, IsSwitchedOff);
        _owner.OpenWebForChange();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task Delete()
    {
        if (CanEdit) return _owner.DeleteAsync(Id, Name);
        _owner.OpenWebForChange();
        return Task.CompletedTask;
    }
}
