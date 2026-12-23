using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>What joins the view models to the windows.</summary>
[Collection("avalonia")]   // others in it swap what the shell holds
public sealed class ShellTests(AvaloniaFixture ui)
{
    [Fact]
    public void TheAppConnectsItAsItStarts() => ui.Run(() =>
    {
        // The tests connect it on their own before anything runs, which would hide an app that forgot.
        Assert.NotNull(TestShell.Before);
        Assert.NotSame(TestShell.Before, Shell.Dialogs);
    });
}
