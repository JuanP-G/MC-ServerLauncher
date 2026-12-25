using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using static McServerLauncher.Tests.TestNbt;

namespace McServerLauncher.Tests;

/// <summary>A server that opens the player's own world where it is, instead of a copy.</summary>
public sealed class SharedWorldTests : IDisposable
{
    private readonly TestWorld _w = new();
    private readonly string _server;

    public SharedWorldTests() => _server = Path.Combine(_w.Root, "server");

    public void Dispose() => _w.Dispose();

    private Task<ServerConfig> CreateAsync(string world, ServerType type = ServerType.Vanilla, string version = "1.21.11",
        int jarFormat = 4671) =>
        FakeProvisioning.Service(jarFormat).CreateAroundWorldAsync(new NewServerPlan("Mine", _server, type,
            new MinecraftVersion { Id = version }, MemoryMode.Automatic, 1, 2, 25565, Seed: null, MultiVersion: false,
            Hydraulic: false, Playit: false, Crossplay: false), world, ownerIsOperator: false, _ => { });

    private static Dictionary<string, string> Properties(ServerConfig config) => new ServerPropertiesService().Read(config.PropertiesPath);

    private static string? ItemIn(string file, params string[] path)
    {
        using var stream = File.OpenRead(file);
        var found = NbtDocument.Read(stream)!.Find([.. path, "Inventory"]);
        return found is null ? null
            : new[] { "stone", "diamond", "gold", "iron" }.Single(i =>
                System.Text.Encoding.UTF8.GetString(found.Value.Payload.Span).Contains("minecraft:" + i, StringComparison.Ordinal));
    }

    private static string PlayerFile(string world) => Path.Combine(world, "playerdata", $"{TestWorld.Owner:D}.dat");

    /// <summary>Saves the world as the game does up to 1.21.11: the player in both places.</summary>
    private void PlayInTheGame(string name, string item)
    {
        var world = _w.Old(name, player: TestWorld.Carrying("minecraft:" + item));
        TestWorld.Put(world, $"playerdata/{TestWorld.Owner:D}.dat", Gzip(Compound("", TestWorld.Carrying("minecraft:" + item))));
    }

    /// <summary>Saves it as a server does: only in the player's file.</summary>
    private static void PlayOnTheServer(string world, string item) =>
        TestWorld.Put(world, $"playerdata/{TestWorld.Owner:D}.dat", Gzip(Compound("", TestWorld.Carrying("minecraft:" + item))));

    /// <summary>Holds the world as the game does while it is open.</summary>
    private static FileStream OpenInTheGame(string world)
    {
        var held = new FileStream(Path.Combine(world, "session.lock"), FileMode.Open, FileAccess.ReadWrite,
            FileShare.ReadWrite | FileShare.Delete);
        if (!OperatingSystem.IsMacOS()) held.Lock(0, long.MaxValue);
        return held;
    }

    // --- Making it ---

    [Fact]
    public async Task ItPointsAtTheWorldAndKeepsABackupWithoutTouchingIt()
    {
        if (OperatingSystem.IsMacOS()) return;
        var world = _w.Old("Mi mundo ñ");
        var before = TestWorld.Fingerprint(world);

        var config = await CreateAsync(world);

        Assert.Equal(before, TestWorld.Fingerprint(world));
        Assert.Equal(world, SharedWorld.FolderOf(config));
        Assert.False(Directory.Exists(Path.Combine(_server, "world")));
        Assert.Equal("creative", Properties(config)["gamemode"]);
        Assert.Equal("manual", Assert.Single(new WorldBackupService().ListBackups(config)).Trigger);
    }

    [Fact]
    public void ThePathIsWrittenSoThatEveryVersionReadsIt()
    {
        var folder = Path.Combine(_w.Root, "Mi mundo ñ 世界");
        var written = SharedWorld.LevelNameFor(folder);

        Assert.All(written, c => Assert.InRange(c, ' ', '~'));   // Latin-1 for some versions, UTF-8 for others
        Assert.Contains(@"\u00F1", written);
        Assert.Equal(folder.Replace('\\', '/'), WorldSeed.Unescape(written));
    }

    [Theory]
    [InlineData(@"C\:/juegos/saves/Uno")]   // as Java writes the file back
    [InlineData("C:/juegos/saves/Uno")]
    [InlineData(@"c\:/juegos/saves/uno/")]
    public void ItIsStillTheSharedOneAfterTheServerRewritesTheFile(string levelName)
    {
        if (!OperatingSystem.IsWindows()) return;
        var config = new ServerConfig { FolderPath = Directory.CreateDirectory(_server).FullName, SharedWorldFolder = @"C:\juegos\saves\Uno" };
        File.WriteAllText(config.PropertiesPath, "level-name=" + levelName);

        Assert.Equal(@"C:\juegos\saves\Uno", SharedWorld.FolderOf(config));
    }

    [Fact]
    public void AnyOtherFolderOutsideIsStillRefused()
    {
        // The check that keeps a downloaded server from naming a folder of the user's to be replaced.
        var config = new ServerConfig { FolderPath = _server, SharedWorldFolder = Path.Combine(_w.Saves, "Uno") };

        Assert.NotNull(WorldLayout.WorldFolderFor(config, Path.Combine(_w.Saves, "Uno")));
        Assert.Null(WorldLayout.WorldFolderFor(config, Path.Combine(_w.Saves, "Otro")));
        Assert.Null(WorldLayout.WorldFolderFor(config, _w.Saves));
        Assert.Null(WorldLayout.WorldFolderFor(new ServerConfig { FolderPath = _server }, Path.Combine(_w.Saves, "Uno")));
        Assert.Equal(Path.Combine(_server, "world"), WorldLayout.WorldFolderFor(config, "world"));
    }

    [Theory]
    [InlineData(ServerType.Paper, "1.21.11", "Shared_NotThisTypeFmt")]
    [InlineData(ServerType.Pumpkin, "1.21.11", "Shared_NotThisTypeFmt")]
    [InlineData(ServerType.Vanilla, "26.1", "Shared_SameVersionFmt")]
    [InlineData(ServerType.Vanilla, "1.21.10", "Shared_SameVersionFmt")]
    public async Task AServerThatWouldChangeTheWorldIsRefused(ServerType type, string version, string key)
    {
        if (OperatingSystem.IsMacOS()) return;
        var world = _w.Old("Uno");
        var ex = await Assert.ThrowsAsync<UserFacingException>(() => CreateAsync(world, type, version));

        Assert.StartsWith(Localizer.Get(key).Split('{')[0].Split('.')[0], ex.Message.Replace(ServerTypeCatalog.For(type).DisplayName, ""));
        Assert.False(Directory.Exists(_server));
    }

    // --- Starting it ---

    [Fact]
    public async Task ItDoesNotStartWhileTheGameHasTheWorld()
    {
        if (OperatingSystem.IsMacOS()) return;
        var world = _w.Old("Uno");
        var config = await CreateAsync(world);
        Assert.Null(SharedWorld.ProblemOf(config));

        using (OpenInTheGame(world))
        {
            Assert.Equal(Localizer.Get("Shared_InUse"), SharedWorld.ProblemOf(config));
            Assert.Throws<UserFacingException>(() => SharedWorld.HandOver(config));   // opened during the backup
        }
        Assert.Null(SharedWorld.ProblemOf(config));
    }

    [Fact]
    public async Task ItDoesNotStartOnAWorldPlayedWithANewerMinecraft()
    {
        if (OperatingSystem.IsMacOS()) return;
        var config = await CreateAsync(_w.Old("Uno"));
        _w.New("Uno");   // the player updated the game and opened it

        Assert.Equal(Localizer.Format("Shared_VersionMovedFmt", "26.4.1", "1.21.11", Localizer.Get("Configure"),
            Localizer.Get("Sset_Loader")), SharedWorld.ProblemOf(config));
    }

    [Fact]
    public async Task AWorldThatIsGoneIsSaid()
    {
        if (OperatingSystem.IsMacOS()) return;
        var world = _w.Old("Uno");
        var config = await CreateAsync(world);
        Directory.Delete(world, recursive: true);   // else the server would make a new one in its place

        Assert.Equal(Localizer.Format("Shared_GoneFmt", world), SharedWorld.ProblemOf(config));
    }

    [Fact]
    public async Task WhatIsCarriedFollowsThePlayerBackAndForth()
    {
        if (OperatingSystem.IsMacOS()) return;
        PlayInTheGame("Uno", "stone");
        var world = Path.Combine(_w.Saves, "Uno");
        var config = await CreateAsync(world);

        // To the server: the only place it looks, and nothing left in the one that would go stale.
        SharedWorld.HandOver(config);
        Assert.Equal("stone", ItemIn(PlayerFile(world)));
        Assert.Null(ItemIn(Path.Combine(world, "level.dat"), "Data", "Player"));

        // Twice on the server, with the game not in between: what it saved is not undone.
        PlayOnTheServer(world, "diamond");
        SharedWorld.HandOver(config);
        Assert.Equal("diamond", ItemIn(PlayerFile(world)));

        // Then in the game, and back.
        PlayInTheGame("Uno", "gold");
        SharedWorld.HandOver(config);
        Assert.Equal("gold", ItemIn(PlayerFile(world)));
        PlayOnTheServer(world, "iron");
        SharedWorld.HandOver(config);
        Assert.Equal("iron", ItemIn(PlayerFile(world)));
    }

    [Fact]
    public async Task TheGamesPlayerWinsEvenInAWorldAServerHadBefore()
    {
        if (OperatingSystem.IsMacOS()) return;
        var world = _w.Old("Uno", player: TestWorld.Carrying("minecraft:gold"));
        File.WriteAllText(Path.Combine(_w.Saves, "server.properties"), "");   // reads as one of a server
        PlayOnTheServer(world, "stone");
        var config = await CreateAsync(world);

        SharedWorld.HandOver(config);

        Assert.Equal("gold", ItemIn(PlayerFile(world)));
    }

    [Theory]
    [InlineData(true, "peaceful")]    // the game saved it last: its rules
    [InlineData(false, "hard")]       // the server did: what was set on the server
    public async Task TheRulesAreThoseOfWhoeverPlayedItLast(bool gameLast, string expected)
    {
        if (OperatingSystem.IsMacOS()) return;
        var world = _w.Old("Uno");
        var config = await CreateAsync(world);
        new ServerPropertiesService().Update(config.PropertiesPath, new Dictionary<string, string> { ["difficulty"] = "hard" });
        var log = Path.Combine(_server, "logs", "latest.log");
        TestWorld.Put(_server, "logs/latest.log", "stopped"u8.ToArray());
        File.SetLastWriteTimeUtc(log, File.GetLastWriteTimeUtc(Path.Combine(world, "level.dat")).AddMinutes(gameLast ? -5 : 5));

        SharedWorld.HandOver(config);

        Assert.Equal(expected, Properties(config)["difficulty"]);
        Assert.Equal(world, SharedWorld.FolderOf(config));
    }

    [Fact]
    public void AServerWithAWorldOfItsOwnIsLeftAlone()
    {
        TestWorld.Put(_server, "server.properties", "level-name=world\ndifficulty=hard\n"u8.ToArray());
        TestWorld.Put(_server, "world/level.dat", "anything"u8.ToArray());
        var before = TestWorld.Fingerprint(_server);
        var config = new ServerConfig { FolderPath = _server };

        Assert.Null(SharedWorld.ProblemOf(config));
        SharedWorld.HandOver(config);

        Assert.Equal(before, TestWorld.Fingerprint(_server));
    }

    // --- Backups ---

    [Fact]
    public async Task ABackupIsTakenAndPutBackWhereTheWorldIs()
    {
        if (OperatingSystem.IsMacOS()) return;
        var world = _w.Old("Uno");
        var config = await CreateAsync(world);
        var level = File.ReadAllBytes(Path.Combine(world, "level.dat"));
        var backup = new WorldBackupService().ListBackups(config).Single().FilePath;
        File.Delete(Path.Combine(world, "region", "r.0.0.mca"));
        _w.New("Uno");

        await new WorldBackupService().RestoreBackupAsync(config, backup);

        Assert.Equal(level, File.ReadAllBytes(Path.Combine(world, "level.dat")));
        Assert.True(File.Exists(Path.Combine(world, "region", "r.0.0.mca")));
        Assert.Equal([world], Directory.GetDirectories(_w.Saves));   // nothing that the game would list as a world
    }

    [Fact]
    public async Task WhileTheGameHasTheWorldItIsNeitherCopiedNorReplaced()
    {
        if (OperatingSystem.IsMacOS()) return;
        var world = _w.Old("Uno");
        var config = await CreateAsync(world);
        var backup = new WorldBackupService().ListBackups(config).Single().FilePath;
        var host = new FakeBackupHost(_server);
        host.Config.SharedWorldFolder = config.SharedWorldFolder;
        using var coordinator = new BackupCoordinator(host, new WorldBackupService());

        using (OpenInTheGame(world))
        {
            await Assert.ThrowsAsync<UserFacingException>(() => coordinator.BackupAsync("manual"));
            await Assert.ThrowsAsync<UserFacingException>(() => new WorldBackupService().RestoreBackupAsync(config, backup));
        }
        Assert.Single(new WorldBackupService().ListBackups(config));
        Assert.Equal(BackupResult.Made, await coordinator.BackupAsync("manual"));
    }

    [Fact]
    public async Task ThePreflightSaysWhyInTheConsole()
    {
        if (OperatingSystem.IsMacOS()) return;
        var world = _w.Old("Uno");
        var config = await CreateAsync(world);
        var said = new List<string>();
        var preflight = new StartPreflight(config, new PreflightHost(() => "Mine", said.Add, () => { }, (_, _) => Task.CompletedTask),
            new JavaService(), new PortService(), new ServerPropertiesService());

        Assert.True(await preflight.SharedWorldIsReadyAsync());
        using (OpenInTheGame(world)) Assert.False(await preflight.SharedWorldIsReadyAsync());

        Assert.Equal([Localizer.Get("Shared_InUse")], said);
    }
}
