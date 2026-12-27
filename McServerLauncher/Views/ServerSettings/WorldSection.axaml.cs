using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views.ServerSettings;

/// <summary>The world: its seed, and the distances and structures that shape it.</summary>
public partial class WorldSection : UserControl, IServerSettingsSection
{
    private readonly ServerSettingsDraft _draft;
    private readonly PropertyBindings _bindings;
    private readonly BedrockCards? _bedrock;
    private SeedInfo _seed = SeedInfo.None;

    // Parameterless constructor for the Avalonia XAML loader / designer only.
    public WorldSection() : this(new ServerSettingsDraft(new ServerConfig())) { }

    /// <param name="draft">What the page edits.</param>
    /// <param name="server">The server, whose worlds a Bedrock one lists here.</param>
    public WorldSection(ServerSettingsDraft draft, ServerViewModel? server = null)
    {
        InitializeComponent();
        _draft = draft;
        _bindings = new PropertyBindings(draft);
        if (ServerTypeCatalog.IsBedrock(draft.Live.Type))
        {
            // The Java cards are not bound at all, rather than bound and hidden: see NetworkSection.
            JavaCards.IsVisible = false;
            BedrockHost.IsVisible = true;
            BedrockHost.Content = _bedrock = new BedrockCards(draft, ServerSettingsPage.World);
            if (server is not null)
            {
                var worlds = new BedrockWorldsCard(server);
                worlds.WorldChanged += ShowSeed;
                WorldsHost.Content = worlds;
            }
            Reload();
            return;
        }

        _bindings.Number(ViewDistanceBox, "view-distance", ServerPropertiesService.DefaultViewDistance);
        _bindings.Number(SimulationDistanceBox, "simulation-distance",
            ServerPropertiesService.DefaultSimulationDistance);
        _bindings.Toggle(GenerateStructuresToggle, "generate-structures", true);
        Reload();
    }

    /// <inheritdoc />
    public void Reload()
    {
        _bindings.Load();
        _bedrock?.Reload();
        ShowSeed();
    }

    /// <inheritdoc />
    public void ShowError(string? message) { }

    /// <summary>
    /// The world's seed, shown and not edited.
    /// </summary>
    /// <remarks>
    /// Read-only on purpose. <c>level-seed</c> only matters when a world is generated, and a server
    /// here keeps its world through every change of type or version, so a seed box would promise a
    /// change that never happens. The seed is chosen once, when the server is created.
    /// </remarks>
    private void ShowSeed()
    {
        var config = _draft.Live;
        _seed = WorldSeed.Read(config.FolderPath, config.LastKnownSeed);

        SeedText.Text = _seed.Seed?.ToString(CultureInfo.InvariantCulture) ?? "—";
        SeedNote.Text = Localizer.Get(_seed.Source switch
        {
            SeedSource.World => "Cfg_SeedFromWorld",
            SeedSource.Console => "Cfg_SeedFromConsole",
            SeedSource.Pending => "Cfg_SeedPending",
            _ => ServerTypeCatalog.IsBedrock(config.Type) ? "Bds_SeedUnknown" : "Cfg_SeedUnknownHint"
        });

        CopySeedButton.IsEnabled = SeedMapButton.IsEnabled = _seed.Seed is not null;
    }

    private async void CopySeed_Click(object? sender, RoutedEventArgs e)
    {
        if (_seed.Seed is not { } seed || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        try { await clipboard.SetTextAsync(seed.ToString(CultureInfo.InvariantCulture)); }
        catch { /* clipboard busy */ }
    }

    private void SeedMap_Click(object? sender, RoutedEventArgs e)
    {
        if (_seed.Seed is { } seed) BrowserLauncher.Open(SeedMapLink.For(seed, _draft.Live));
    }
}
