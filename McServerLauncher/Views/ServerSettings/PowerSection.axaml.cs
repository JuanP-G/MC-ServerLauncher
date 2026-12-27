using Avalonia.Controls;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Views.ServerSettings;

/// <summary>Starting the server when someone joins, and stopping it when nobody is left.</summary>
/// <remarks>Bound to the draft's copy of the config, so there is nothing to reload by hand.</remarks>
public partial class PowerSection : UserControl, IServerSettingsSection
{
    // Parameterless constructor for the Avalonia XAML loader / designer only.
    public PowerSection() : this(new ServerSettingsDraft(new ServerConfig())) { }

    public PowerSection(ServerSettingsDraft draft)
    {
        InitializeComponent();
        DataContext = draft.Config;
        // Nothing here wakes a Bedrock server yet, its console does not say when it is empty, and it
        // has no libraries: the switches would be there and do nothing.
        if (!ServerTypeCatalog.IsBedrock(draft.Live.Type)) return;
        // Who is knocking cannot be told there, and it has no mods with libraries.
        WhitelistRow.IsVisible = LibrariesCard.IsVisible = false;
        WakeHint.Text = Localizer.Get("Bds_WakeHint");
    }

    /// <inheritdoc />
    public void Reload() { }

    /// <inheritdoc />
    public void ShowError(string? message) { }
}
