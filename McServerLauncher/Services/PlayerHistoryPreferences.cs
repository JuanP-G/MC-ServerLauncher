using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// The app-wide history settings, set from AppSettings at startup and by the settings dialog.
/// </summary>
/// <remarks>The same shape as <see cref="ConsolePreferences"/>, for the same reason.</remarks>
public static class PlayerHistoryPreferences
{
    public static PlayerHistorySettings Current { get; set; } = new();
}
