using McServerLauncher.ViewModels;
using McServerLauncher.Views.ServerSettings;

namespace McServerLauncher.Views;

/// <summary>The app's panels for the detail area: the controls behind <see cref="IServerPanels"/>.</summary>
internal sealed class ServerPanels : IServerPanels
{
    public INewServerPanel NewServer(IReadOnlyList<int> usedPorts, IEnumerable<string> registeredFolders,
        IEnumerable<int> usedBedrockPorts) => new NewServerView(usedPorts, registeredFolders, usedBedrockPorts);

    public IServerSettingsPanel Settings(ServerViewModel server, ServerSettingsPage page, PortOwners portOwners) =>
        new ServerSettingsView(server, page, portOwners);
}
