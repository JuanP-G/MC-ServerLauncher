using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// A server's memory is set aside in the same step that decides it, and given back when the start
/// does not get as far as a process.
/// </summary>
/// <remarks>
/// The two used to be apart: the plan read what was free, and the ceiling was written down only when
/// the process was launched, after a backup that can take minutes. A second server started in between
/// read the same free memory, and both were given all of it. There is no server.jar here, so a start
/// that gets to the end fails there.
/// </remarks>
[Collection("avalonia")]
public sealed class MemoryReservationTests : IDisposable
{
    private readonly AvaloniaFixture _ui;
    private readonly string _folder = Directory.CreateTempSubdirectory("mcl-reserve").FullName;
    private readonly ServerConfig _config;

    public MemoryReservationTests(AvaloniaFixture ui)
    {
        _ui = ui;
        var world = Directory.CreateDirectory(Path.Combine(_folder, "world")).FullName;
        // Noise, which does not compress: the copy lasts long enough to look while it is being made.
        var level = new byte[4 * 1024 * 1024];
        new Random(1).NextBytes(level);
        File.WriteAllBytes(Path.Combine(world, "level.dat"), level);
        File.WriteAllText(Path.Combine(_folder, "server.properties"), $"server-port={TestPorts.Next()}\n");
        _config = new ServerConfig
        {
            Name = "survival",
            FolderPath = _folder,
            Type = ServerType.Vanilla,
            MemoryMode = MemoryMode.Manual,
            MinRamGb = 1,
            MaxRamGb = 3
        };
    }

    public void Dispose()
    {
        MemoryBudget.Release(_config.Id);
        try { Directory.Delete(_folder, recursive: true); } catch { /* temporary folder */ }
    }

    private long? Reserved => MemoryBudget.ReservedMb(_config.Id);

    /// <summary>Lets the window go on until <paramref name="done"/>, as its loop would.</summary>
    private static void PumpUntil(Func<bool> done)
    {
        var limit = DateTime.UtcNow.AddSeconds(20);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < limit, "it never ended");
            AvaloniaFixture.Pump();
            Thread.Sleep(1);
        }
    }

    [Fact]
    public void DecidingTheMemorySetsItAside() =>
        _ui.Run(() =>
        {
            var server = new ServerViewModel(_config);

            var decision = server.Resources.DecideMemoryAsync();
            PumpUntil(() => decision.IsCompleted);

            Assert.Equal(3072, decision.GetAwaiter().GetResult().CeilingMb);
            Assert.Equal(3072, Reserved);
        });

    [Fact]
    public void AStartThatFailsGivesTheMemoryBack() =>
        _ui.Run(() =>
        {
            var server = new ServerViewModel(_config);

            var start = server.StartInternalAsync(isAutoRestart: true);
            PumpUntil(() => Reserved is not null);           // held while the world is copied
            Assert.False(start.IsCompleted);
            PumpUntil(() => start.IsCompleted);

            Assert.Null(Reserved);
        });

    /// <remarks>The launch is reached and does nothing: no process, no error, nothing to release it but the end.</remarks>
    [Fact]
    public void AStartTheAppClosesOnGivesTheMemoryBack() =>
        _ui.Run(() =>
        {
            var server = new ServerViewModel(_config);

            var start = server.StartInternalAsync(isAutoRestart: true);
            PumpUntil(() => Reserved is not null);
            var shutdown = server.ShutdownAsync();
            PumpUntil(() => start.IsCompleted && shutdown.IsCompleted);

            Assert.Null(Reserved);
        });

    [Fact]
    public void ASecondStartLeavesTheFirstOnesMemoryAlone() =>
        _ui.Run(() =>
        {
            var server = new ServerViewModel(_config);

            var first = server.StartInternalAsync(isAutoRestart: true);
            PumpUntil(() => Reserved is not null);
            var second = server.StartInternalAsync(isAutoRestart: true);

            Assert.True(second.IsCompleted);
            Assert.False(first.IsCompleted);
            Assert.Equal(3072, Reserved);
            PumpUntil(() => first.IsCompleted);
        });

    /// <remarks>A Restart: the last run's Stopped is queued, and the next start does not wait for it.</remarks>
    [Fact]
    public void TheLastRunsStopDoesNotTakeTheNextOnesMemory() =>
        _ui.Run(() =>
        {
            var server = new ServerViewModel(_config);

            var start = server.StartInternalAsync(isAutoRestart: true);
            PumpUntil(() => Reserved is not null);
            server.OnServerStateChanged(ServerState.Stopped);

            Assert.False(start.IsCompleted);
            Assert.Equal(3072, Reserved);
            PumpUntil(() => start.IsCompleted);
            Assert.Null(Reserved);
        });
}
