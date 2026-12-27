using Avalonia;
using Avalonia.Controls;
using McServerLauncher.Converters;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views.ServerSettings;

/// <summary>
/// Who can reach the server: its port, the Bedrock port, the account checks and the tunnel — and
/// the connection test that says where a slow game is coming from.
/// </summary>
public partial class NetworkSection : UserControl, IServerSettingsSection
{
    private readonly ServerSettingsDraft _draft;
    private readonly PropertyBindings _bindings;
    private readonly ConnectionTestViewModel? _test;
    private readonly BedrockCards? _bedrock;
    private readonly ServerViewModel? _server;
    private bool _loading;

    // Parameterless constructor for the Avalonia XAML loader / designer only.
    public NetworkSection() : this(new ServerSettingsDraft(new ServerConfig())) { }

    /// <param name="draft">What the page edits.</param>
    /// <param name="test">The server's connection test; the card is left out without one.</param>
    /// <param name="server">The server itself, whose guest list is changed here on Bedrock.</param>
    public NetworkSection(ServerSettingsDraft draft, ConnectionTestViewModel? test = null,
        ServerViewModel? server = null)
    {
        InitializeComponent();
        _draft = draft;
        _server = server;
        var bedrock = ServerTypeCatalog.IsBedrock(draft.Live.Type);
        // It speaks to a Java server; asked of a Bedrock one it would call every healthy server broken.
        if (bedrock) test = null;
        _test = test;
        // The card first: it must never inherit the config, which it does not bind to.
        TestCard.DataContext = test;
        TestCard.IsVisible = test is not null;
        DataContext = draft.Config;

        _bindings = new PropertyBindings(draft);

        if (bedrock)
        {
            BindBedrock();
            _bedrock = new BedrockCards(draft, ServerSettingsPage.Network);
            BedrockHost.Content = _bedrock;
            BedrockHost.IsVisible = true;
            Reload();
            return;
        }

        // Pumpkin keeps these three in pumpkin.toml, which the app does not write. Not bound at all
        // for it, rather than bound and hidden: an untracked key is one a save cannot try to write.
        // Horizon's go to its server.toml through Horizon itself, so it has them like a Java server.
        var native = ServerTypeCatalog.IsNative(draft.Live.Type) && draft.Live.Type != ServerType.Horizon;
        NativeCard.IsVisible = native;
        NativeCard.Folder = draft.Live.FolderPath;
        PortCard.IsVisible = OnlineModeCard.IsVisible = WhitelistCard.IsVisible = !native;
        if (!native)
        {
            _bindings.Number(PortBox, "server-port", 25565);
            _bindings.Toggle(OnlineModeToggle, "online-mode", true);
            _bindings.Toggle(WhitelistToggle, "white-list", false);
        }

        BedrockPortBox.ValueChanged += (_, _) => OnBedrockPortChanged();

        Reload();
    }

    /// <summary>
    /// The same port and account check as a Java server's, in the words that are true here, and the
    /// guest list in place of the whitelist.
    /// </summary>
    private void BindBedrock()
    {
        // Its tunnels are two, and of another kind than the ones the app makes.
        PlayitCard.IsVisible = WhitelistCard.IsVisible = false;
        PortDesc.Text = Localizer.Get("Bds_PortDesc");
        OnlineModeTitle.Text = Localizer.Get("Bds_OnlineMode");
        OnlineModeDesc.Text = Localizer.Get("Bds_OnlineModeDesc");
        _bindings.Number(PortBox, "server-port", BedrockServer.DefaultPort);
        _bindings.Toggle(OnlineModeToggle, "online-mode", true);

        RouterCard.IsVisible = IdentityCard.IsVisible = true;
        _bindings.Line(PublicAddressBox, BedrockServer.PublicAddressKey);
        _bindings.Line(UdpPortsBox, BedrockServer.UdpPortsKey);
        PortBox.ValueChanged += (_, _) => ShowRouterSteps();

        GuestsCard.IsVisible = true;
        GuestsEditor.IsVisible = _server is not null;
        _bindings.Toggle(GuestListToggle, BedrockServer.GuestListKey, true);
        GuestsEditor.Added += name => ChangeGuest(name, invited: true);
        GuestsEditor.Removed += name => ChangeGuest(name, invited: false);
        if (_server is not null) GuestsEditor.Show(_server.Guests);
    }

    /// <summary>What to open in the router, with the port that is on the page.</summary>
    private void ShowRouterSteps() => RouterSteps.Text = Localizer.Format("Bds_RouterStepsFmt",
        WholeNumberConverter.ToWhole(PortBox.Value ?? BedrockServer.DefaultPort));

    private void ChangeGuest(string name, bool invited)
    {
        try
        {
            _server!.SetGuest(name, invited);
        }
        catch (Exception ex)
        {
            GuestsEditor.Show(_server!.Guests);   // what is really on the list, not what was asked for
            GuestsEditor.ShowProblem(ErrorMessages.Describe(ex));
        }
    }

    /// <remarks>
    /// A test left running when the page goes away — another page, the settings closed — would go
    /// on downloading 25 MB for nobody to read.
    /// </remarks>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _test?.Cancel();
        base.OnDetachedFromVisualTree(e);
    }

    /// <inheritdoc />
    public void Reload()
    {
        // Only with crossplay set up: without Geyser there is no Bedrock port to change. Asked on
        // every reload, since crossplay can be set up while the page is open.
        BedrockPortCard.IsVisible = CrossplayService.EffectiveBedrockPort(_draft.Live) is not null;
        _bindings.Load();
        _bedrock?.Reload();
        if (_bedrock is not null)
        {
            ShowRouterSteps();
            IdentityText.Text = Localizer.Get(BedrockServer.HasIdentity(_draft.Live.FolderPath)
                ? "Bds_IdentitySaved"
                : "Bds_IdentityPending");
        }
        _loading = true;
        BedrockPortBox.Value = CrossplayService.EffectiveBedrockPort(_draft.Config)
            ?? CrossplayService.DefaultBedrockPort;
        _loading = false;
    }

    /// <inheritdoc />
    public void ShowError(string? message) => ShowError(message, null);

    /// <inheritdoc />
    /// <remarks>
    /// Each port's problem under its own box: the Bedrock card is hidden without crossplay, and a
    /// problem with the server's own port shown there would not be seen at all.
    /// </remarks>
    public void ShowError(string? message, string? field)
    {
        var bedrockOnly = new[]
        {
            (BedrockServer.GuestListKey, GuestListWarning),
            (BedrockServer.PublicAddressKey, PublicAddressWarning),
            (BedrockServer.UdpPortsKey, UdpPortsWarning),
        };
        foreach (var (key, warning) in bedrockOnly)
        {
            warning.Text = key == field ? message : null;
            warning.IsVisible = key == field && message is not null;
        }
        if (bedrockOnly.Any(w => w.Item1 == field)) return;

        var onJavaPort = field == "server-port";
        PortWarning.Text = onJavaPort ? message : null;
        PortWarning.IsVisible = onJavaPort && message is not null;
        BedrockPortWarning.Text = onJavaPort ? null : message;
        BedrockPortWarning.IsVisible = !onJavaPort && message is not null;
    }

    /// <remarks>
    /// The config keeps 0 for "Geyser's default". Typing the port it already has puts that 0 back
    /// instead of writing the number out, so going there and back is not a change.
    /// </remarks>
    private void OnBedrockPortChanged()
    {
        if (_loading) return;
        ShowError(null);

        var wanted = WholeNumberConverter.ToWhole(
            BedrockPortBox.Value ?? CrossplayService.DefaultBedrockPort);
        var saved = (int)_draft.Saved(nameof(ServerConfig.BedrockPort))!;
        var savedEffective = saved > 0 ? saved : CrossplayService.DefaultBedrockPort;
        _draft.Config.BedrockPort = wanted == savedEffective ? saved : wanted;
    }
}
