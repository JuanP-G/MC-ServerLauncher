namespace McServerLauncher.ViewModels;

/// <summary>What a save changed, for the steps only the main window can take afterwards.</summary>
/// <param name="OldName">The name before the save: the tunnels are found by it.</param>
/// <param name="JavaPortChanged">The server's own port moved, so the tunnels list may be out of date.</param>
/// <param name="BedrockPortChanged">Geyser's port moved, so its tunnel has to be looked up again.</param>
/// <param name="CrossplayTurnedOn">Crossplay was switched on and has to be installed.</param>
/// <param name="NetherNetChanged">The NetherNet switch moved on a server that already had crossplay.</param>
/// <param name="MultiVersionTurnedOn">Version bridging was switched on and has to be installed.</param>
/// <param name="ModContentTurnedOn">Hydraulic was switched on and has to be installed.</param>
/// <param name="PropertyChanges">The <c>server.properties</c> values written, by key.</param>
public sealed record ServerSettingsSaved(
    string OldName, bool JavaPortChanged, bool BedrockPortChanged,
    bool CrossplayTurnedOn, bool NetherNetChanged, bool MultiVersionTurnedOn, bool ModContentTurnedOn,
    IReadOnlyDictionary<string, string> PropertyChanges);
