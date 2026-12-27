using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views.ServerSettings;

namespace McServerLauncher.Views;

/// <summary>The app's panels for the detail area: the controls behind <see cref="IServerPanels"/>.</summary>
internal sealed class ServerPanels : IServerPanels
{
    /// <summary>Where the person's own worlds are; null shows none. Only the app itself sets it.</summary>
    public string? SavesFolder { get; init; }

    /// <summary>Whether the worlds are shown as cards, kept with the app's settings.</summary>
    public Func<bool> WorldsAsCards { get; init; } = () => false;

    public Action<bool> KeepWorldsAsCards { get; init; } = _ => { };

    public INewServerPanel NewServer(IReadOnlyList<int> usedPorts, IEnumerable<string> registeredFolders,
        IEnumerable<int> usedBedrockPorts) =>
        new NewServerView(usedPorts, registeredFolders, usedBedrockPorts)
            .WithWorlds(SavesFolder, WorldsAsCards(), KeepWorldsAsCards);

    public async Task<DeleteServerChoice?> AskToDeleteAsync(string serverName, string folder)
    {
        if (AppWindows.Main is not { } owner) return null;
        var dialog = new DeleteServerDialog(serverName, folder);
        return await dialog.ShowDialog<bool>(owner)
            ? new DeleteServerChoice(dialog.DeleteFiles, dialog.DeleteTunnel)
            : null;
    }

    public IServerSettingsPanel Settings(ServerViewModel server, ServerSettingsPage page, PortOwners portOwners) =>
        new ServerSettingsView(server, page, portOwners);
}
