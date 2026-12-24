using Avalonia.Threading;
using McServerLauncher.Models;
using McServerLauncher.ViewModels;
using McServerLauncher.Views;

namespace McServerLauncher.Tests;

/// <summary>
/// Closing the app and coming back from a failed update (#160): what has to be saved is saved, and
/// the servers that stay are whole.
/// </summary>
[Collection("avalonia")]
public class CloseAndShutdownTests : IDisposable
{
    private readonly AvaloniaFixture _ui;

    private readonly string _dataDir = Path.Combine(
        Path.GetTempPath(), "mcl-close-" + Guid.NewGuid().ToString("N"));

    public CloseAndShutdownTests(AvaloniaFixture ui)
    {
        _ui = ui;
        Directory.CreateDirectory(_dataDir);
    }

    private ServerConfig Config(string name)
    {
        var folder = Path.Combine(_dataDir, name);
        Directory.CreateDirectory(folder);
        return new ServerConfig { Id = name, Name = name, FolderPath = folder };
    }

    private static CloseStep Next(bool shuttingDown = false, bool exitRequested = false,
        bool closeToTray = false, bool visible = true, bool alreadyHeld = false, bool unsaved = false) =>
        CloseDecision.Next(shuttingDown, exitRequested, closeToTray, visible, alreadyHeld, () => unsaved);

    [Fact]
    public void ASecondCloseWaitsForTheShutdownInProgress()
    {
        // It used to fall through to the window's own close, which ended the app before the
        // servers had been saved.
        Assert.Equal(CloseStep.Wait, Next(shuttingDown: true));
        Assert.Equal(CloseStep.Wait, Next(shuttingDown: true, exitRequested: true, unsaved: true));
    }

    [Fact]
    public void TheOtherClosesKeepTheirOrder()
    {
        Assert.Equal(CloseStep.ShutDown, Next());
        Assert.Equal(CloseStep.HideToTray, Next(closeToTray: true, unsaved: true));
        Assert.Equal(CloseStep.ShutDown, Next(closeToTray: true, exitRequested: true));
        Assert.Equal(CloseStep.HoldForUnsavedSettings, Next(unsaved: true));
        Assert.Equal(CloseStep.ShutDown, Next(unsaved: true, alreadyHeld: true));
        Assert.Equal(CloseStep.ShutDown, Next(unsaved: true, visible: false));
    }

    [Fact]
    public async Task OneServerFailingToShutDownDoesNotSkipTheSave()
    {
        var path = Path.Combine(_dataDir, "servers.json");
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(
            new[] { Config("broken"), Config("fine") }));

        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var main = new MainViewModel(_dataDir);
            var asked = new List<string>();
            main.ShutDownServer = server =>
            {
                asked.Add(server.Config.Id);
                if (server.Config.Id == "broken") throw new IOException("no");
                return Task.CompletedTask;
            };
            main.Servers[1].Config.Name = "renamed";

            Assert.True(await main.ShutdownAllAsync());

            Assert.Equal(new[] { "broken", "fine" }, asked);
        });

        Assert.Contains("renamed", File.ReadAllText(path));
    }

    [Fact]
    public async Task AServerThatWasShutDownStillFollowsItsConfig()
    {
        // A failed update brings the same view models back; they had stopped listening for good.
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var server = new ServerViewModel(Config("before"));
            await server.ShutdownAsync();

            server.Config.Name = "after";

            Assert.Equal("after", server.Name);
            server.Dispose();
        });
    }

    [Fact]
    public async Task ComingBackFromAFailedUpdateActivatesEveryServer()
    {
        File.WriteAllText(Path.Combine(_dataDir, "servers.json"),
            System.Text.Json.JsonSerializer.Serialize(new[] { Config("one"), Config("two") }));

        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var main = new MainViewModel(_dataDir);
            var activated = new List<string>();
            main.ActivateServer = server => activated.Add(server.Config.Id);
            main.ShutDownServer = _ => Task.CompletedTask;
            main.ReacquireInstance = () => { };
            var package = Path.Combine(_dataDir, "package");

            // Nothing had been stopped yet (the download failed): nothing to switch back on.
            main.Updates.RecoverFromFailedUpdate("banner", package, stoppedEverything: false);
            Assert.Empty(activated);

            main.Updates.RecoverFromFailedUpdate("banner", package, stoppedEverything: true);
            Assert.Equal(new[] { "one", "two" }, activated);

            await main.ShutdownAllAsync();   // stops what coming back switched on
        });
    }

    public void Dispose()
    {
        try { Directory.Delete(_dataDir, recursive: true); } catch { /* temp */ }
        GC.SuppressFinalize(this);
    }
}
