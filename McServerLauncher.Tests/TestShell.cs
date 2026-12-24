using System.Runtime.CompilerServices;
using McServerLauncher.ViewModels;
using McServerLauncher.Views;

namespace McServerLauncher.Tests;

/// <summary>Connects the view models to the app around them before any test runs, as starting the app does.</summary>
/// <remarks>
/// Collections run in parallel, and plenty of tests build a view model without the headless app: left to
/// it, those would find nothing connected or not depending on whether another collection had started it.
/// </remarks>
internal static class TestShell
{
    /// <summary>The dialogs put in here, which the app replaces with its own when it starts.</summary>
    internal static IDialogService? Before { get; private set; }

    [ModuleInitializer]
    internal static void Connect()
    {
        AppShell.Connect();
        Before = Shell.Dialogs;
    }
}
