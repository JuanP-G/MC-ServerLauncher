using Avalonia.Controls;
using McServerLauncher.Views;
using McServerLauncher.Views.ServerSettings;

namespace McServerLauncher.ViewModels;

/// <summary>What was ticked in the question asked before a server is removed.</summary>
public sealed record DeleteServerChoice(bool DeleteFiles, bool DeleteTunnel);

/// <summary>
/// Makes what the view models show but do not build: the panels of the detail area and the question
/// asked before removing a server. Which control draws each one is the window's business.
/// </summary>
internal interface IServerPanels
{
    /// <summary>The panel that makes a new server or adds a folder.</summary>
    INewServerPanel NewServer(IReadOnlyList<int> usedPorts, IEnumerable<string> registeredFolders,
        IEnumerable<int> usedBedrockPorts);

    /// <summary>Asks before a server is removed; null when the answer is to keep it.</summary>
    Task<DeleteServerChoice?> AskToDeleteAsync(Window owner, string serverName, string folder);

    /// <summary>A server's settings, open on a page.</summary>
    IServerSettingsPanel Settings(ServerViewModel server, ServerSettingsPage page, PortOwners portOwners);
}

/// <summary>What the detail area asks of the new-server panel.</summary>
public interface INewServerPanel
{
    /// <summary>The user gave up on it.</summary>
    event Action? Cancelled;

    /// <summary>A server was made or a folder taken over.</summary>
    event Action<NewServerResult>? Completed;
}

/// <summary>What the detail area asks of a server's settings.</summary>
public interface IServerSettingsPanel
{
    /// <summary>The server the settings belong to.</summary>
    ServerViewModel Server { get; }

    /// <summary>The page showing.</summary>
    ServerSettingsPage Page { get; }

    /// <summary>Something on the pages is not saved.</summary>
    bool IsDirty { get; }

    /// <summary>A close has already been held for what is unsaved now.</summary>
    bool CloseHeld { get; }

    event Action? Closed;
    event Action<ServerSettingsSaved>? Saved;
    event Action? LoaderInstalled;
    event Action<string>? HorizonBuildDropped;
    event Action? HistoryCleared;

    /// <summary>Turns to a page.</summary>
    void Show(ServerSettingsPage page);

    /// <summary>False when something is unsaved, and it says so.</summary>
    bool TryLeave();

    /// <summary>Says the window did not close because of what is unsaved.</summary>
    void HoldClose();

    /// <summary>Stops following its server.</summary>
    void Detach();

    /// <summary>Says on the save bar that something after saving failed.</summary>
    void ReportProblem(string text);
}
