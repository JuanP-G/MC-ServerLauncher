using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// Hands the saved settings to the static holders that code without a view model reads. The one place
/// that says which setting goes to which holder, at start-up and when the settings screen changes one.
/// </summary>
internal static class AppPreferences
{
    /// <summary>Everything, when the settings have just been loaded.</summary>
    /// <param name="settings">The loaded settings.</param>
    /// <param name="unreadable">The file was there and could not be read: see <see cref="PlayerHistory"/>.</param>
    public static void Publish(AppSettings settings, bool unreadable)
    {
        NotificationPreferences.Global = settings.Notifications;
        PlayerHistory(settings, unreadable);
        Memory(settings);
    }

    /// <summary>How the player history is kept.</summary>
    /// <remarks>
    /// Unread settings do not say how long the history is kept, so nothing of it is dropped.
    /// </remarks>
    public static void PlayerHistory(AppSettings settings, bool unreadable = false) =>
        PlayerHistoryPreferences.Current = unreadable
            ? new PlayerHistorySettings
            {
                RetentionDays = PlayerHistorySettings.MaxDays,
                MaxEventsPerPlayer = PlayerHistorySettings.MaxEvents
            }
            : settings.PlayerHistory.Clamped();

    /// <summary>How much of the machine the servers may use, and whether the agent watches it.</summary>
    public static void Memory(AppSettings settings)
    {
        MemoryPreferences.DedicatedMachine = settings.DedicatedServerMachine;
        MemoryPreferences.AgentEnabled = settings.MemoryAgentEnabled;
    }
}
