using System.IO.Compression;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// The update a start makes of the library mods: which jars it touches, and what it leaves alone.
/// </summary>
public class LibraryUpdaterTests : IDisposable
{
    private readonly string _folder = Path.Combine(
        Path.GetTempPath(), "mcl-libupd-" + Guid.NewGuid().ToString("N"));

    private readonly FakeModrinthStore _store = new();
    private readonly ServerConfig _config;

    public LibraryUpdaterTests()
    {
        _config = new ServerConfig
        {
            Name = "test",
            FolderPath = _folder,
            Type = ServerType.Fabric,
            GameVersion = "1.21.1",
        };
        Directory.CreateDirectory(Mods);
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* a temp folder that stays is harmless */ }
    }

    private string Mods => Path.Combine(_folder, "mods");

    /// <summary>A real jar whose <c>fabric.mod.json</c> gives it <paramref name="id"/>.</summary>
    private string Jar(string fileName, string id)
    {
        var path = Path.Combine(Mods, fileName);
        using var zip = new ZipArchive(File.Create(path), ZipArchiveMode.Create);
        using var entry = new StreamWriter(zip.CreateEntry("fabric.mod.json").Open());
        entry.Write($$"""{"schemaVersion": 1, "id": "{{id}}"}""");
        return path;
    }

    private LibraryUpdater Updater() =>
        new(_config, _store, new InstalledContentIndex(_store), (_, _) => { });

    [Fact]
    public void OnlyAnEnabledLibraryIsPicked()
    {
        var api = Jar("fabric-api-1.0.jar", "fabric-api");
        var mod = Jar("lithium-1.0.jar", "lithium");
        var off = Jar("cloth-config-1.0.jar.disabled", "cloth-config");

        var picked = LibraryUpdater.LibraryJars([api, mod, off], ContentManifest.Read);

        Assert.Equal([api], picked);
    }

    [Fact]
    public void AJarThatCannotBeReadIsLeftAlone()
    {
        var broken = Path.Combine(Mods, "broken.jar");
        File.WriteAllText(broken, "not a zip");

        var picked = LibraryUpdater.LibraryJars([broken], _ => throw new InvalidDataException());

        Assert.Empty(picked);
    }

    [Fact]
    public async Task ALibraryIsUpdatedAndAnOrdinaryModIsNot()
    {
        var api = Jar("fabric-api-1.0.jar", "fabric-api");
        var mod = Jar("lithium-1.0.jar", "lithium");
        var modBytes = File.ReadAllBytes(mod);
        _store.LatestByHash = new()
        {
            [FakeModrinthStore.Sha1Of(api)] = FakeModrinthStore.Version("fabric-api", "fabric-api-2.0.jar", "newsha"),
            [FakeModrinthStore.Sha1Of(mod)] = FakeModrinthStore.Version("lithium", "lithium-2.0.jar", "newsha2"),
        };

        var result = await Updater().RunAsync(CancellationToken.None);

        Assert.True(result.CouldAsk);
        Assert.Equal(["fabric-api-1.0.jar"], result.Updated);
        Assert.Empty(result.Failed);
        Assert.True(File.Exists(Path.Combine(Mods, "fabric-api-2.0.jar")));
        Assert.False(File.Exists(api));

        // The ordinary mod is neither downloaded nor replaced, even though the store offered it one.
        Assert.True(File.Exists(mod));
        Assert.Equal(modBytes, File.ReadAllBytes(mod));
        Assert.DoesNotContain(_store.Downloaded, url => url.Contains("lithium"));
    }

    [Fact]
    public async Task AStoreThatDoesNotAnswerChangesNothing()
    {
        var api = Jar("fabric-api-1.0.jar", "fabric-api");
        _store.LatestByHash = null;

        var result = await Updater().RunAsync(CancellationToken.None);

        Assert.False(result.CouldAsk);
        Assert.Empty(result.Updated);
        Assert.True(File.Exists(api));
        Assert.Empty(_store.Downloaded);
    }

    [Fact]
    public async Task AFailedDownloadKeepsTheLibraryThatWorked()
    {
        var api = Jar("fabric-api-1.0.jar", "fabric-api");
        _store.LatestByHash = new()
        {
            [FakeModrinthStore.Sha1Of(api)] = FakeModrinthStore.Version("fabric-api", "fabric-api-2.0.jar", "newsha"),
        };
        _store.DownloadFails = new UserFacingException("no connection");

        var result = await Updater().RunAsync(CancellationToken.None);

        Assert.True(result.CouldAsk);
        Assert.Empty(result.Updated);
        Assert.Equal(["fabric-api-1.0.jar"], result.Failed);
        Assert.True(File.Exists(api));
    }

    [Fact]
    public async Task AServerWithNoLibrariesAsksTheStoreNothing()
    {
        Jar("lithium-1.0.jar", "lithium");

        var result = await Updater().RunAsync(CancellationToken.None);

        Assert.True(result.IsQuiet);
        Assert.Equal(0, _store.LatestByHashCalls);
    }

    [Theory]
    [InlineData(ServerType.Fabric, "1.21.1", true)]
    [InlineData(ServerType.Paper, "1.21.1", true)]
    [InlineData(ServerType.Fabric, "", false)]
    [InlineData(ServerType.Vanilla, "1.21.1", false)]
    [InlineData(ServerType.Pumpkin, "1.21.1", false)]
    public void OnlyAServerWithContentAndAVersionIsEligible(ServerType type, string version, bool expected)
    {
        var config = new ServerConfig { Name = "t", Type = type, GameVersion = version };

        Assert.Equal(expected, LibraryUpdater.Applies(config));
    }

    [Theory]
    [InlineData(false, false, ServerType.Fabric, false)]   // off: nothing changes for anyone
    [InlineData(true, false, ServerType.Fabric, true)]     // asked for, started by hand
    [InlineData(true, true, ServerType.Fabric, false)]     // a crash restart or the app opening
    [InlineData(true, false, ServerType.Pumpkin, false)]   // no JVM, no mods folder
    [InlineData(true, false, ServerType.Vanilla, false)]   // nothing to update
    public void AStartUpdatesOnlyWhenAskedForAndSomebodyIsWatching(bool on, bool autoRestart, ServerType type,
        bool expected)
    {
        var config = new ServerConfig { Name = "t", Type = type, GameVersion = "1.21.1", AutoUpdateLibraries = on };

        Assert.Equal(expected, LibraryUpdater.ShouldRunOnStart(config, autoRestart));
    }

    [Fact]
    public void ARunWithNothingToReportSaysNothing()
    {
        Assert.Null(LibraryUpdater.Describe(new LibraryUpdater.Result(true, [], [])));
    }

    [Fact]
    public void AStoreThatDidNotAnswerIsNeverReportedAsUpToDate()
    {
        var line = LibraryUpdater.Describe(new LibraryUpdater.Result(false, [], []));

        Assert.False(string.IsNullOrWhiteSpace(line));
    }

    [Fact]
    public void TheFeatureIsOffUntilSomebodyAsksForIt()
    {
        Assert.False(new ServerConfig().AutoUpdateLibraries);
    }
}
