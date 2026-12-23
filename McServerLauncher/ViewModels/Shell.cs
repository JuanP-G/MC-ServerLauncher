namespace McServerLauncher.ViewModels;

/// <summary>What the app around the view models does for them: whatever takes a window.</summary>
/// <remarks>
/// <para>
/// View models know these interfaces and nothing of what is behind them. The views put the real ones in
/// with <see cref="Connect"/> as the app starts, all in one call, so a new one cannot be forgotten: it
/// would not compile. Asking for one before that throws, instead of doing nothing where nobody looks.
/// </para>
/// <para>
/// One for the whole app rather than a constructor parameter: view models are created in a dozen places
/// with just their config, and there is only one window. A test that swaps one belongs in the
/// "avalonia" collection, because the others would see it too.
/// </para>
/// </remarks>
public static class Shell
{
    /// <summary>The questions and notices put to the user.</summary>
    public static IDialogService Dialogs
    {
        get => field ?? throw NotConnected(nameof(Dialogs));
        set;
    }

    /// <summary>The main window: whether anybody is looking at it, and its clipboard.</summary>
    public static IAppWindow Window
    {
        get => field ?? throw NotConnected(nameof(Window));
        set;
    }

    /// <summary>The cards in the corner of the screen.</summary>
    public static IPopups Popups
    {
        get => field ?? throw NotConnected(nameof(Popups));
        set;
    }

    /// <summary>Puts the real ones in.</summary>
    public static void Connect(IDialogService dialogs, IAppWindow window, IPopups popups)
    {
        Dialogs = dialogs;
        Window = window;
        Popups = popups;
    }

    private static InvalidOperationException NotConnected(string what) =>
        new($"Shell.{what} was asked for before Shell.Connect was called.");
}
