using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>Gives the view models the real dialogs, window and pop-ups. The one place that knows both sides.</summary>
internal static class AppShell
{
    /// <summary>Called once as the app starts, before any view model exists.</summary>
    /// <remarks>Makes no control and asks for no window: there is none yet.</remarks>
    public static void Connect() => Shell.Connect(new AppDialogs(), new AppMainWindow(), new AppPopups());
}
