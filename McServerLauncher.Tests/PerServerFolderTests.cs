using System.IO;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

[CollectionDefinition(PerServerFolderTests.Collection, DisableParallelization = true)]
public class PerServerFolderCollection;

/// <summary>
/// The three stores that keep one folder per server, and what each deletes. They remove folders, so
/// every test here points the store at a temporary folder before touching it.
/// </summary>
/// <remarks>
/// Alone, not beside the other classes: the root folders are static, and the ones that test the
/// ledger and the memory history point them somewhere else while these run.
/// </remarks>
[Collection(Collection)]
public class PerServerFolderTests : IDisposable
{
    internal const string Collection = "per-server-folders";

    private readonly string _root = Directory.CreateTempSubdirectory("mcsl-perserver-").FullName;
    private readonly string _previousLedgers = ContentLedgerStore.RootDirectory;
    private readonly string _previousMemory = MemoryHistoryStore.RootDirectory;
    private readonly string _previousPlayers = PlayerHistoryStore.RootDirectory;

    public void Dispose()
    {
        ContentLedgerStore.RootDirectory = _previousLedgers;
        MemoryHistoryStore.RootDirectory = _previousMemory;
        PlayerHistoryStore.RootDirectory = _previousPlayers;
        Directory.Delete(_root, recursive: true);
    }

    private string Folder(string area, string id, DateTime? writtenUtc = null)
    {
        var folder = Path.Combine(_root, area, id);
        Directory.CreateDirectory(folder);
        if (writtenUtc is { } when)
        {
            var file = Path.Combine(folder, "data.json");
            File.WriteAllText(file, "{}");
            File.SetLastWriteTimeUtc(file, when);
        }
        return folder;
    }

    [Fact]
    public void TheLedgerAndTheMemoryHistoryForgetEveryServerThatIsGone()
    {
        ContentLedgerStore.RootDirectory = Path.Combine(_root, "content");
        MemoryHistoryStore.RootDirectory = Path.Combine(_root, "memory");
        var now = DateTime.UtcNow;
        var keptLedger = Folder("content", "kept", now);
        var goneLedger = Folder("content", "gone", now);
        var keptMemory = Folder("memory", "kept", now);
        var goneMemory = Folder("memory", "gone", now);

        ContentLedgerStore.PruneOrphans(["kept"]);
        MemoryHistoryStore.PruneOrphans(["kept"]);

        Assert.True(Directory.Exists(keptLedger));
        Assert.True(Directory.Exists(keptMemory));
        Assert.False(Directory.Exists(goneLedger));
        Assert.False(Directory.Exists(goneMemory));
    }

    [Fact]
    public void AStoreIsSharedUntilItsServerIsPruned()
    {
        MemoryHistoryStore.RootDirectory = Path.Combine(_root, "memory");
        ContentLedgerStore.RootDirectory = Path.Combine(_root, "content");
        var memory = MemoryHistoryStore.For("a");
        var ledger = ContentLedgerStore.For("a");
        Folder("memory", "a");
        Folder("content", "a");

        Assert.Same(memory, MemoryHistoryStore.For("a"));
        Assert.Same(ledger, ContentLedgerStore.For("a"));

        MemoryHistoryStore.PruneOrphans([]);
        ContentLedgerStore.PruneOrphans([]);

        Assert.NotSame(memory, MemoryHistoryStore.For("a"));
        Assert.NotSame(ledger, ContentLedgerStore.For("a"));
    }

    [Fact]
    public void ThePlayerHistoryOfAGoneServerIsKeptUntilItIsOld()
    {
        PlayerHistoryStore.RootDirectory = Path.Combine(_root, "players");
        var now = new DateTime(2026, 6, 30, 12, 0, 0, DateTimeKind.Utc);
        var kept = Folder("players", "kept", now.AddDays(-400));
        var recent = Folder("players", "recent", now.AddDays(-29));
        var old = Folder("players", "old", now.AddDays(-31));
        var empty = Folder("players", "empty");

        PlayerHistoryStore.PruneOrphans(["kept"], now, retentionDays: 30);

        Assert.True(Directory.Exists(kept));
        Assert.True(Directory.Exists(recent));
        Assert.False(Directory.Exists(old));
        Assert.False(Directory.Exists(empty));
    }

    [Fact]
    public void NothingHappensWhereThereIsNoFolderYet()
    {
        ContentLedgerStore.RootDirectory = Path.Combine(_root, "none", "content");
        MemoryHistoryStore.RootDirectory = Path.Combine(_root, "none", "memory");
        PlayerHistoryStore.RootDirectory = Path.Combine(_root, "none", "players");

        ContentLedgerStore.PruneOrphans([]);
        MemoryHistoryStore.PruneOrphans([]);
        PlayerHistoryStore.PruneOrphans([], DateTime.UtcNow, 30);

        Assert.False(Directory.Exists(Path.Combine(_root, "none")));
    }

    [Fact]
    public void ForgettingEveryPlayerLeavesNoFolderOfAServerNobodyOpened()
    {
        PlayerHistoryStore.RootDirectory = Path.Combine(_root, "players");
        var unopened = Folder("players", "unopened", DateTime.UtcNow);
        using var store = PlayerHistoryStore.For("opened", directory => new PlayerHistoryStore(directory));
        var opened = Folder("players", "opened", DateTime.UtcNow);

        PlayerHistoryStore.ClearEverything();

        Assert.False(Directory.Exists(unopened));
        Assert.True(Directory.Exists(opened));
    }

    /// <summary>The names on disk must not change: what people already cached is found by them.</summary>
    [Fact]
    public void ACacheEntryIsNamedByTheHashOfItsKey()
    {
        var disk = new DiskCache(_root, ".json", TimeSpan.FromDays(30));

        Assert.Equal(Path.Combine(_root, "2C70E12B7A0646F92279F427C7B38E7334D8E5389CFF167A1DC30E73F826B683.json"),
            disk.PathFor("key"));
    }

    [Fact]
    public void WritingDropsOnlyWhatIsOlderThanTheCacheKeeps()
    {
        var disk = new DiskCache(_root, ".img", TimeSpan.FromDays(30));
        var old = Path.Combine(_root, "old.img");
        var recent = Path.Combine(_root, "recent.img");
        File.WriteAllText(old, "o");
        File.WriteAllText(recent, "r");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-31));
        File.SetLastWriteTimeUtc(recent, DateTime.UtcNow.AddDays(-29));

        disk.Write("key", [1, 2, 3]);

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(disk.PathFor("key")));
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }

    [Fact]
    public void AWriteThatCannotHappenIsSwallowed()
    {
        var file = Path.Combine(_root, "a-file");
        File.WriteAllText(file, "not a folder");

        new DiskCache(file, ".json", TimeSpan.FromDays(1)).Write("key", [1]);

        Assert.Equal("not a folder", File.ReadAllText(file));
    }
}
