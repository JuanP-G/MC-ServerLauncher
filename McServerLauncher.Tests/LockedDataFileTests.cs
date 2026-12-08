using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// A data file somebody else has open for a moment is not a damaged file: it is neither set aside
/// nor written over with an empty one.
/// </summary>
public sealed class LockedDataFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mcsl-locked-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string PathTo(string name) => Path.Combine(_dir, name);

    private static FileStream Hold(string path) =>
        new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    /// <summary>A servers.json with an older ".bak" beside it, as after two saves.</summary>
    private ServerStorageService TwoSaves()
    {
        var storage = new ServerStorageService(_dir);
        storage.Save([new ServerConfig { Name = "old" }]);
        storage.Save([new ServerConfig { Name = "old" }, new ServerConfig { Name = "new" }]);
        return storage;
    }

    [Fact]
    public void ALockedServerListIsNeitherSetAsideNorReplacedByItsBackup()
    {
        TwoSaves();
        var storage = new ServerStorageService(_dir);

        using (Hold(PathTo("servers.json")))
        {
            Assert.Empty(storage.Load());
            Assert.Equal(AtomicJsonFile.LoadOutcome.Unreadable, storage.LastLoadOutcome);
        }

        Assert.False(File.Exists(PathTo("servers.json.bad")));
        Assert.Equal(2, new ServerStorageService(_dir).Load().Count);
    }

    [Fact]
    public void WhatWasNotReadIsNotWrittenOver()
    {
        TwoSaves();
        var storage = new ServerStorageService(_dir);
        using (Hold(PathTo("servers.json")))
            storage.Load();

        storage.Save([new ServerConfig { Name = "added afterwards" }]);

        Assert.Equal(["old", "new"], new ServerStorageService(_dir).Load().Select(s => s.Name));
    }

    [Fact]
    public void ALockThatLetsGoIsWaitedFor()
    {
        TwoSaves();
        var held = Hold(PathTo("servers.json"));
        // A thread of its own: a busy pool must not decide how long the file stays held.
        var release = new Thread(() =>
        {
            Thread.Sleep(50);
            held.Dispose();
        });
        release.Start();

        var storage = new ServerStorageService(_dir);
        Assert.Equal(2, storage.Load().Count);
        Assert.Equal(AtomicJsonFile.LoadOutcome.Ok, storage.LastLoadOutcome);
        release.Join();
    }

    [Fact]
    public void ABrokenFileWithALockedBackupKeepsBoth()
    {
        TwoSaves();
        File.WriteAllText(PathTo("servers.json"), "{ cut");
        var storage = new ServerStorageService(_dir);

        using (Hold(PathTo("servers.json.bak")))
            storage.Load();

        Assert.Equal(AtomicJsonFile.LoadOutcome.Unreadable, storage.LastLoadOutcome);
        Assert.Equal("{ cut", File.ReadAllText(PathTo("servers.json")));
    }

    [Fact]
    public void LockedSettingsAreNotReplacedByTheDefaults()
    {
        new AppSettingsService(_dir).Save(new AppSettings { Language = "de" });
        var service = new AppSettingsService(_dir);
        AppSettings loaded;
        using (Hold(PathTo("settings.json")))
            loaded = service.Load();

        service.Save(loaded);

        Assert.Equal("de", new AppSettingsService(_dir).Load().Language);
    }

    [Fact]
    public async Task ALockedWhitelistIsNotRewrittenWithOnlyTheNewName()
    {
        var whitelist = new WhitelistService();
        await whitelist.AddAsync(_dir, "Alex", onlineMode: false);

        using (Hold(PathTo("whitelist.json")))
        {
            await Assert.ThrowsAsync<UserFacingException>(
                () => whitelist.AddAsync(_dir, "Steve", onlineMode: false));
            Assert.Throws<UserFacingException>(() => whitelist.Remove(_dir, "Alex"));
        }

        Assert.Equal(["Alex"], whitelist.ReadNames(_dir));
    }

    [Theory]
    [InlineData("[ { \"name\": \"Alex\"")]
    [InlineData("{ \"name\": \"Alex\" }")]
    public async Task AWhitelistThatCannotBeUnderstoodIsLeftAsItIs(string content)
    {
        File.WriteAllText(PathTo("whitelist.json"), content);

        await Assert.ThrowsAsync<UserFacingException>(
            () => new WhitelistService().AddAsync(_dir, "Steve", onlineMode: false));

        Assert.Equal(content, File.ReadAllText(PathTo("whitelist.json")));
    }

    [Fact]
    public void AnUnbanThatCannotReadTheListSaysSo()
    {
        File.WriteAllText(PathTo("banned-players.json"), """[{"name":"Alex"}]""");

        using (Hold(PathTo("banned-players.json")))
            Assert.Throws<UserFacingException>(() => new PlayersService().Unban(_dir, "Alex"));

        Assert.True(new PlayersService().Unban(_dir, "Alex"));
        Assert.Empty(new PlayersService().ReadBanned(_dir));
        Assert.False(File.Exists(PathTo("banned-players.json.tmp")));
    }
}
