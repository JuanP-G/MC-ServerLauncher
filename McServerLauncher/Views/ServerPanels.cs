using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views.ServerSettings;

namespace McServerLauncher.Views;

/// <summary>The app's panels for the detail area: the controls behind <see cref="IServerPanels"/>.</summary>
internal sealed class ServerPanels : IServerPanels
{
    public INewServerPanel NewServer(IReadOnlyList<int> usedPorts, IEnumerable<string> registeredFolders,
        IEnumerable<int> usedBedrockPorts) => new NewServerView(usedPorts, registeredFolders, usedBedrockPorts);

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
