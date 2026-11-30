using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>A swarm of made-up names does not grow the history without end, or push out the regulars.</summary>
public class PlayerHistoryCapTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mcsl-histcap-").FullName;
    private DateTime _now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* temporary folder */ }
    }

    private PlayerHistoryStore Store(int max) =>
        new(_dir, () => new PlayerHistorySettings(), () => _now, max);

    private void Visit(PlayerHistoryStore store, string name, int seconds)
    {
        store.Record(new PlayerEvent(PlayerEventKind.Join, name, null), _now);
        _now = _now.AddSeconds(seconds);
        store.Record(new PlayerEvent(PlayerEventKind.Leave, name, null), _now);
    }

    private int EventFiles() => Directory.GetFiles(Path.Combine(_dir, "events")).Length;

    [Fact]
    public void AServerKeepsALimitedNumberOfPlayers()
    {
        using var store = new PlayerHistoryStore(_dir, () => new PlayerHistorySettings(), () => _now);

        // UUID lines only: no events file each, so this stays quick.
        for (var i = 0; i < 2300; i++) store.RecordUuid($"bot{i}", $"uuid-{i}");

        Assert.InRange(store.Players().Count, 2000, 2200);
    }

    [Fact]
    public void ASwarmIsTrimmedAndTheRegularsStay()
    {
        using var store = Store(20);
        Visit(store, "Alex", 3600);
        Visit(store, "Steve", 1800);

        for (var i = 0; i < 200; i++) Visit(store, $"bot{i}", 1);

        var names = store.Players().Select(p => p.Name).ToList();
        Assert.InRange(names.Count, 20, 22);
        Assert.Contains("Alex", names);
        Assert.Contains("Steve", names);
        Assert.Contains("bot199", names);   // whoever has just been recorded is there
        Assert.Equal(names.Count, EventFiles());
    }

    [Fact]
    public void WhoIsOnTheServerIsNotTheOneForgotten()
    {
        using var store = Store(10);
        store.Record(new PlayerEvent(PlayerEventKind.Join, "Alex", null), _now);

        for (var i = 0; i < 50; i++) Visit(store, $"bot{i}", 5);

        Assert.NotNull(store.Get("Alex"));
    }

    [Fact]
    public void AHistoryAlreadyOverTheLimitIsTrimmedWhenPruned()
    {
        using (var before = Store(1000))
            for (var i = 0; i < 40; i++) Visit(before, $"bot{i}", 1);

        using var store = Store(10);
        store.Prune();

        Assert.Equal(10, store.Players().Count);
        Assert.Equal(10, EventFiles());
    }
}
