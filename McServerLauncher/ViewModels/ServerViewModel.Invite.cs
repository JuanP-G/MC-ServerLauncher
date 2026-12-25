using System.ComponentModel;

namespace McServerLauncher.ViewModels;

/// <summary>Letting people in: the invitation, and the notice of who could not get in.</summary>
public partial class ServerViewModel
{
    /// <summary>The page that invites a friend, which takes the place of what is under the header.</summary>
    public InviteViewModel Invite { get; private set; } = null!;

    /// <summary>The line that says who was turned away and why.</summary>
    public JoinNoticeViewModel JoinNotice { get; private set; } = null!;

    /// <summary>Whether the figures and the address show: the invitation needs their room.</summary>
    public bool ShowingOverview => !Invite.IsOpen;

    /// <summary>Opens this server's settings where the number of players is. Set by <c>MainViewModel</c>.</summary>
    public Action? OpenPlayerLimit { get; set; }

    /// <summary>Builds both. Only called by the constructor, once the tunnel and the crossplay exist.</summary>
    private void CreateInvite()
    {
        Invite = new InviteViewModel(Config, new InviteHost(
            JavaAddress: () => Tunnel.TunnelAddress,
            BedrockHost: () => Crossplay.BedrockHost,
            BedrockPort: () => Crossplay.BedrockPortText,
            BuildPack: (path, ct) => Mods.Export.BuildModpackAsync(path, includeEverything: false, ct)));
        JoinNotice = new JoinNoticeViewModel(new JoinNoticeHost(
            FloodgatePrefix: () => Players.FloodgatePrefix,
            HasMods: Invite.MayNeedMods,
            AddToWhitelist: name => Players.LetInAsync(name),
            Pardon: name => Players.PardonAsync(name),
            CanSendMods: () => Invite.CanInvite,
            SendMods: () => Invite.OpenFor(Services.InviteAudience.Java),
            OpenPlayerLimit: () => OpenPlayerLimit?.Invoke()));

        Tunnel.PropertyChanged += OnAddressChanged;
        Crossplay.PropertyChanged += OnAddressChanged;
        Invite.PropertyChanged += OnInviteChanged;
    }

    private void OnAddressChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ServerTunnelViewModel.TunnelAddress) or nameof(CrossplayViewModel.BedrockHost)
            or nameof(CrossplayViewModel.BedrockPortText))
            UiThread.Run(Invite.AddressesChanged);
    }

    private void OnInviteChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(InviteViewModel.IsOpen)) return;
        if (Invite.IsOpen) CloseSolutions();
        OnPropertyChanged(nameof(ShowingOverview));
        OnPropertyChanged(nameof(ShowingTabs));
    }
}
