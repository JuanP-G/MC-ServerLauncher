using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// When a server's folder is measured again: only once somebody has looked, and whenever the answer
/// has just changed.
/// </summary>
[Collection("avalonia")]
public class ServerDiskTests : IDisposable
{
    private readonly AvaloniaFixture _ui;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mcl-disk-" + Guid.NewGuid().ToString("N"));
    private readonly string _previousPlayers = PlayerHistoryStore.RootDirectory;

    public ServerDiskTests(AvaloniaFixture ui)
    {
        _ui = ui;
        Directory.CreateDirectory(Path.Combine(_root, "server", "world"));
        File.WriteAllText(Path.Combine(_root, "server", "world", "level.dat"), new string('x', 1000));
        PlayerHistoryStore.RootDirectory = Path.Combine(_root, "players");
    }

    public void Dispose()
    {
        PlayerHistoryStore.RootDirectory = _previousPlayers;
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { /* a temp folder; the next run does not mind it */ }
    }

    private ServerViewModel Server()
    {
        ServerViewModel server = null!;
        _ui.Run(() => server = new ServerViewModel(
            new ServerConfig { Name = "s", FolderPath = Path.Combine(_root, "server") }));
        return server;
    }

    /// <summary>Runs something asynchronous on the UI thread and pumps it until it is done.</summary>
    private void Await(Func<Task> start)
    {
        Task task = null!;
        _ui.Run(() => task = start());
        for (var i = 0; i < 2000 && !task.IsCompleted; i++)
        {
            _ui.Run(AvaloniaFixture.Pump);
            Thread.Sleep(5);
        }
        Assert.True(task.IsCompleted, "Still running after ten seconds.");
        task.GetAwaiter().GetResult();
        _ui.Run(AvaloniaFixture.Pump);
    }

    private void Until(Func<bool> done)
    {
        for (var i = 0; i < 2000; i++)
        {
            var yes = false;
            _ui.Run(() => { AvaloniaFixture.Pump(); yes = done(); });
            if (yes) return;
            Thread.Sleep(5);
        }
        Assert.Fail("Not there after ten seconds.");
    }

    [Fact]
    public void AServerNobodyHasLookedAtIsNotMeasuredByABackup()
    {
        var server = Server();

        Await(() => server.BackupCoordinator.BackupAsync("manual"));

        _ui.Run(() =>
        {
            Assert.Null(server.Disk.DiskUsage);
            Assert.False(server.Disk.IsMeasuringDisk);
        });
        Await(() => server.ShutdownAsync());
    }

    [Fact]
    public void AMeasuredServerIsMeasuredAgainAfterABackup()
    {
        var server = Server();
        Await(() => server.Disk.MeasureDiskAsync());
        _ui.Run(() => Assert.Equal(0, server.Disk.DiskUsage!.BackupCount));

        Await(() => server.BackupCoordinator.BackupAsync("manual"));

        Until(() => server.Disk.DiskUsage is { BackupCount: 1 } && !server.Disk.IsMeasuringDisk);
        Await(() => server.ShutdownAsync());
    }

    [Fact]
    public void TheButtonWaitsWhileAMeasurementRunsAndAsksOnlyOnceForTheLastOne()
    {
        var server = Server();
        var announced = new List<string?>();
        _ui.Run(() => server.Disk.PropertyChanged += (_, e) => announced.Add(e.PropertyName));

        Await(() =>
        {
            var first = server.Disk.MeasureDiskAsync();
            Assert.False(server.Disk.MeasureDiskCommand.CanExecute(null));
            var second = server.Disk.MeasureDiskAsync();
            return Task.WhenAll(first, second);
        });

        _ui.Run(() =>
        {
            Assert.True(server.Disk.MeasureDiskCommand.CanExecute(null));
            Assert.NotNull(server.Disk.DiskUsage);
            // The first one was dropped for the second: one answer, not two.
            Assert.Single(announced, nameof(ServerDiskViewModel.DiskUsage));
        });
        Await(() => server.ShutdownAsync());
    }
}
