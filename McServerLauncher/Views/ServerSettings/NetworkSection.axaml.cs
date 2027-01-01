using Avalonia;
using Avalonia.Controls;
using McServerLauncher.Converters;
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
    private bool _loading;

    // Parameterless constructor for the Avalonia XAML loader / designer only.
    public NetworkSection() : this(new ServerSettingsDraft(new ServerConfig())) { }

    /// <param name="draft">What the page edits.</param>
    /// <param name="test">The server's connection test; the card is left out without one.</param>
    public NetworkSection(ServerSettingsDraft draft, ConnectionTestViewModel? test = null)
    {
        InitializeComponent();
        _draft = draft;
        _test = test;
        // The card first: it must never inherit the config, which it does not bind to.
        TestCard.DataContext = test;
        TestCard.IsVisible = test is not null;
        DataContext = draft.Config;

        _bindings = new PropertyBindings(draft);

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
        OwnAddressBox.TextChanged += (_, _) => OnOwnAddressChanged();

        Reload();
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
        _loading = true;
        BedrockPortBox.Value = CrossplayService.EffectiveBedrockPort(_draft.Config)
            ?? CrossplayService.DefaultBedrockPort;
        OwnAddressBox.Text = _draft.Config.OwnAddress;
        _loading = false;
    }

    /// <inheritdoc />
    public void ShowError(string? message) => ShowError(message, null);

    /// <inheritdoc />
    /// <remarks>
    /// Each problem under its own box: the Bedrock card is hidden without crossplay, and a
    /// problem with the server's own port shown there would not be seen at all.
    /// </remarks>
    public void ShowError(string? message, string? field)
    {
        var under = field switch
        {
            "server-port" => PortWarning,
            nameof(ServerConfig.OwnAddress) => OwnAddressWarning,
            _ => BedrockPortWarning
        };
        foreach (var warning in new[] { PortWarning, OwnAddressWarning, BedrockPortWarning })
        {
            warning.Text = warning == under ? message : null;
            warning.IsVisible = warning == under && message is not null;
        }
    }

    /// <remarks>Null when it is empty, as it is saved, so that writing one and erasing it is not a change.</remarks>
    private void OnOwnAddressChanged()
    {
        if (_loading) return;
        ShowError(null);
        _draft.Config.OwnAddress = string.IsNullOrWhiteSpace(OwnAddressBox.Text) ? null : OwnAddressBox.Text.Trim();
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
