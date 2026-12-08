namespace McServerLauncher.Views;

/// <summary>What a request to close the main window leads to.</summary>
internal enum CloseStep
{
    /// <summary>The window hides and the app carries on in the tray.</summary>
    HideToTray,

    /// <summary>Stay open and show the server settings that have not been saved.</summary>
    HoldForUnsavedSettings,

    /// <summary>Stop the servers, save and exit.</summary>
    ShutDown,

    /// <summary>A shutdown is already on its way: stay until it has finished.</summary>
    Wait,
}

/// <summary>The order in which <see cref="MainWindow"/> answers a request to close.</summary>
internal static class CloseDecision
{
    /// <remarks>
    /// <paramref name="holdForUnsaved"/> is asked only when a hold is possible: asking puts the
    /// unsaved settings on screen.
    /// </remarks>
    public static CloseStep Next(bool shuttingDown, bool exitRequested, bool closeToTray,
        bool windowVisible, bool alreadyHeld, Func<bool> holdForUnsaved)
    {
        if (!exitRequested && closeToTray) return CloseStep.HideToTray;

        // The shutdown ends the process itself. Letting this close through would end it first.
        if (shuttingDown) return CloseStep.Wait;

        if (!alreadyHeld && windowVisible && holdForUnsaved()) return CloseStep.HoldForUnsavedSettings;

        return CloseStep.ShutDown;
    }
}
