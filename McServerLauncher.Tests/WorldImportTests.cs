using System.IO.Compression;
using System.Text.Json;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using static McServerLauncher.Tests.TestNbt;

namespace McServerLauncher.Tests;

/// <summary>Making a server out of a world of the player's own, whose original must never change.</summary>
public sealed class WorldImportTests : IDisposable
{
    private readonly TestWorld _w = new();
    private readonly string _server;

    public WorldImportTests() => _server = Path.Combine(_w.Root, "server");

    public void Dispose() => _w.Dispose();

    private static readonly MinecraftVersion V1_21_11 = new() { Id = "1.21.11" };

    private NewServerPlan Plan(ServerType type = ServerType.Vanilla, MinecraftVersion? version = null) => new(
        "Mine", _server, type, version ?? V1_21_11, MemoryMode.Automatic, 1, 2, 25565, Seed: null,
        MultiVersion: false, Hydraulic: false, Playit: false, Crossplay: false);

    private Task<ServerConfig> CreateAsync(string source, int jarFormat = 4671, NewServerPlan? plan = null,
        bool op = false, List<string>? log = null, long? free = null, Action? whileInstalling = null) =>
        new ServerProvisioningService(new OfflineVersions(), new FakeInstaller(jarFormat, whileInstalling), java: new NoJava(),
                worlds: new WorldImporter(_ => free))
            .CreateFromWorldAsync(plan ?? Plan(), source, op, line => { lock (_w) log?.Add(line); });

    private string World => Path.Combine(_server, "world");

    private static NbtDocument Nbt(string path)
    {
        using var stream = File.OpenRead(path);
        return NbtDocument.Read(stream)!;
    }

    private string PlayerDat => Path.Combine(World, "playerdata", $"{TestWorld.Owner:D}.dat");

    /// <summary>The raw bytes of what somebody carries: equal only if nothing at all was lost.</summary>
    private static byte[] InventoryOf(string file, params string[] path) => Nbt(file).Find([.. path, "Inventory"])!.Value.Payload.ToArray();

    private async Task<string> FailsAsync(string source, int jarFormat = 4671, NewServerPlan? plan = null, long? free = null)
    {
        var ex = await Assert.ThrowsAsync<UserFacingException>(() => CreateAsync(source, jarFormat, plan, free: free));
        // No half world and no leftovers: a server started now must not find anything of it.
        Assert.False(Directory.Exists(Path.Combine(_server, WorldImporter.StagingFolder)));
        return ex.Message;
    }

    // --- The original ---

    [Fact]
    public async Task TheOriginalIsExactlyAsItWas()
    {
        var source = _w.Old("Mi casa");
        var before = TestWorld.Fingerprint(source);

        await CreateAsync(source, op: true);

        Assert.Equal(before, TestWorld.Fingerprint(source));
        Assert.Equal(File.ReadAllBytes(Path.Combine(source, "region", "r.0.0.mca")),
            File.ReadAllBytes(Path.Combine(World, "region", "r.0.0.mca")));
        Assert.False(File.Exists(Path.Combine(World, "session.lock")));
    }

    [Fact]
    public async Task AWorldThatChangesWhileItIsCopiedIsNotUsed()
    {
        var source = _w.Old("Mi casa");
        Directory.CreateDirectory(_server);
        // The game saves when the copy is already under way: at its first line.
        var game = new SyncProgress(_ => File.SetLastWriteTimeUtc(Path.Combine(source, "level.dat"), DateTime.UtcNow.AddMinutes(1)));

        var ex = await Assert.ThrowsAsync<UserFacingException>(() =>
            new WorldImporter(_ => null).StageAsync(source, _server, game));

        Assert.Equal(Localizer.Get("Msg_WorldChanged"), ex.Message);
        Assert.False(Directory.Exists(Path.Combine(_server, WorldImporter.StagingFolder)));
    }

    [Fact]
    public async Task AServerInsideTheWorldItselfIsRefusedWithoutWritingInIt()
    {
        var source = _w.Old("Mi casa");
        var before = TestWorld.Fingerprint(source);
        var inside = Path.Combine(source, "server");

        await Assert.ThrowsAsync<UserFacingException>(() => new WorldImporter(_ => null).StageAsync(source, inside, null));

        Assert.Equal(before, TestWorld.Fingerprint(source));
        Assert.False(Directory.Exists(inside));
    }

    // --- The owner ---

    [Fact]
    public async Task TheOwnersThingsGoWhereAServerLooksForThem()
    {
        var source = _w.Old("Mi casa");

        await CreateAsync(source);

        Assert.Equal(InventoryOf(Path.Combine(source, "level.dat"), "Data", "Player"), InventoryOf(PlayerDat));
        Assert.Equal(Nbt(Path.Combine(source, "level.dat")).Find("Data", "Player", "Pos")!.Value.Payload.ToArray(),
            Nbt(PlayerDat).Find("Pos")!.Value.Payload.ToArray());
        Assert.Equal(4671, Nbt(PlayerDat).Find("DataVersion")?.Number);
    }

    /// <summary>The game loads level.dat's copy whatever the file says, so that one is the good one.</summary>
    [Fact]
    public async Task AnOlderFileOfTheOwnerIsReplaced()
    {
        var source = _w.Old("Mi casa");
        TestWorld.Put(source, $"playerdata/{TestWorld.Owner:D}.dat", Gzip(Compound("", TestWorld.Carrying("minecraft:dirt"))));

        await CreateAsync(source);

        Assert.Equal(InventoryOf(Path.Combine(source, "level.dat"), "Data", "Player"), InventoryOf(PlayerDat));
    }

    [Fact]
    public async Task AServersWorldKeepsItsOwnFilesWhichAreTheNewOnes()
    {
        var source = _w.Old("world");
        File.WriteAllText(Path.Combine(_w.Saves, "server.properties"), "level-name=world\n");
        var newer = Gzip(Compound("", TestWorld.Carrying("minecraft:netherite_ingot")));
        TestWorld.Put(source, $"playerdata/{TestWorld.Owner:D}.dat", newer);

        await CreateAsync(source);

        Assert.Equal(newer, File.ReadAllBytes(PlayerDat));
    }

    /// <summary>
    /// Left in level.dat it would grow old while the server is played, and give the owner their old things
    /// the day a backup of the server is made into another one.
    /// </summary>
    [Fact]
    public async Task ABackupOfTheServerDoesNotBringTheOldThingsBack()
    {
        await CreateAsync(_w.Old("Mi casa"));
        Assert.Null(Nbt(Path.Combine(World, "level.dat")).Find("Data", "Player"));
        Assert.Equal(42, WorldSeed.FromWorldFolder(World));   // and nothing else is gone

        var played = Gzip(Compound("", TestWorld.Carrying("minecraft:netherite_ingot")));
        File.WriteAllBytes(PlayerDat, played);
        var zip = Path.Combine(_w.Root, "backup.zip");
        ZipFile.CreateFromDirectory(World, zip);
        Directory.Delete(_server, recursive: true);
        await CreateAsync(zip);

        Assert.Equal(played, File.ReadAllBytes(PlayerDat));
    }

    [Fact]
    public async Task AnOwnerWithoutAFormatGetsTheWorlds()
    {
        await CreateAsync(_w.Old("Mi casa", player: TestWorld.Carrying("minecraft:diamond", withVersion: false)));

        Assert.Equal(4671, Nbt(PlayerDat).Find("DataVersion")?.Number);
        Assert.Contains("minecraft:diamond", System.Text.Encoding.UTF8.GetString(InventoryOf(PlayerDat)));
    }

    [Fact]
    public async Task FromAWorldOf26_1NothingIsMoved()
    {
        var source = _w.New("Nuevo");

        await CreateAsync(source, 5141, Plan(version: new MinecraftVersion { Id = "26.4.1" }));

        foreach (var file in new[] { "level.dat", $"players/data/{TestWorld.Owner:D}.dat" })
            Assert.Equal(File.ReadAllBytes(Path.Combine(source, file)), File.ReadAllBytes(Path.Combine(World, file)));
    }

    [Fact]
    public async Task AnOwnerWhoseThingsAreNotThereIsSaidAndNotHidden()
    {
        var source = _w.New("Nuevo");
        Directory.Delete(Path.Combine(source, "players"), recursive: true);
        var log = new List<string>();

        await CreateAsync(source, 5141, Plan(version: new MinecraftVersion { Id = "26.4.1" }), log: log);

        Assert.Contains(Localizer.Get("Msg_WorldOwnerMissing"), log);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheOwnerIsAnOperatorOnlyWhenAsked(bool asked)
    {
        File.WriteAllText(Path.Combine(_w.Root, "usercache.json"), $$"""[{"name":"Steve","uuid":"{{TestWorld.Owner}}"}]""");

        await CreateAsync(_w.Old("Mi casa"), op: asked);

        var ops = Path.Combine(_server, "ops.json");
        Assert.Equal(asked, File.Exists(ops));
        if (!asked) return;
        var op = Assert.Single(JsonDocument.Parse(File.ReadAllText(ops)).RootElement.EnumerateArray());
        Assert.Equal((TestWorld.Owner.ToString(), "Steve", 4),
            (op.GetProperty("uuid").GetString(), op.GetProperty("name").GetString(), op.GetProperty("level").GetInt32()));
    }

    // --- The rules it was played with ---

    [Fact]
    public async Task ItKeepsItsModeAndDifficultyWhichAServerWouldChange()
    {
        await CreateAsync(_w.Old("Mi casa"));

        var props = new ServerPropertiesService().Read(Path.Combine(_server, "server.properties"));
        Assert.Equal(("creative", "peaceful", "false", "world", "25565"),
            (props["gamemode"], props["difficulty"], props["hardcore"], props["level-name"], props["server-port"]));
        Assert.DoesNotContain("level-seed", props.Keys);
    }

    [Theory]
    [InlineData("1.13.2", "1", "0")]
    [InlineData("1.14", "creative", "peaceful")]
    [InlineData("25w46a", "creative", "peaceful")]
    public void Before1_14TheyAreNumbers(string version, string mode, string difficulty)
    {
        var props = WorldSettings.ToProperties(SinglePlayerWorldReader.Read(_w.Old("Mi casa")), version);

        Assert.Equal((mode, difficulty), (props["gamemode"], props["difficulty"]));
    }

    // --- The version ---

    [Fact]
    public async Task AServerOlderThanTheWorldGetsNoWorld()
    {
        var plan = Plan(version: new MinecraftVersion { Id = "26.1" });

        Assert.Equal(Localizer.Format("Msg_WorldOlderVersionFmt", "26.4.1", "26.1"), await FailsAsync(_w.New("Nuevo"), 4786, plan));
        Assert.False(Directory.Exists(World));
    }

    // --- The folder it goes to ---

    [Fact]
    public async Task AWorldAlreadyThereIsNeverReplaced()
    {
        TestWorld.Put(_server, "world/level.dat", [1, 2, 3]);

        Assert.Equal(Localizer.Get("Msg_WorldFolderHasOne"), await FailsAsync(_w.Old("Mi casa")));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(World, "level.dat")));
    }

    [Fact]
    public async Task ADownloadThatFailsLeavesNoWorldBehind()
    {
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            CreateAsync(_w.Old("Mi casa"), whileInstalling: () => throw new HttpRequestException("offline")));

        Assert.False(Directory.Exists(World));
        Assert.False(Directory.Exists(Path.Combine(_server, WorldImporter.StagingFolder)));
    }

    [Fact]
    public async Task ADiskWithoutRoomIsSaidBeforeCopying() =>
        Assert.StartsWith(Localizer.Get("Msg_WorldNoSpaceFmt").Split('{')[0], await FailsAsync(_w.Old("Mi casa"), free: 1024));

    // --- The other dimensions ---

    [Fact]
    public async Task TheNetherAndTheEndBesideAPaperWorldComeInside()
    {
        var source = _w.Old("world");
        Directory.Delete(Path.Combine(source, "DIM-1"), recursive: true);
        TestWorld.Put(source + "_nether", "level.dat", [1]);
        TestWorld.Put(source + "_nether", "DIM-1/region/r.0.0.mca", [7]);
        TestWorld.Put(source + "_the_end", "DIM1/region/r.0.0.mca", [8]);

        await CreateAsync(_w.Saves);   // the folder they are all in, as a server's is picked

        Assert.Equal([7], File.ReadAllBytes(Path.Combine(World, "DIM-1", "region", "r.0.0.mca")));
        Assert.Equal([8], File.ReadAllBytes(Path.Combine(World, "DIM1", "region", "r.0.0.mca")));
    }

    [Fact]
    public async Task AnotherWorldThatOnlyLooksLikeItsNetherIsNotTakenForIt()
    {
        var source = _w.Old("Survival");
        Directory.Delete(Path.Combine(source, "DIM-1"), recursive: true);
        _w.Old("Survival_nether");

        await CreateAsync(source);

        Assert.False(Directory.Exists(Path.Combine(World, "DIM-1")));
    }

    [Fact]
    public async Task AZipOfThisAppsBackupsBringsItsDimensions()
    {
        var zip = Zip(("level.dat", LevelDat()), ("region/r.0.0.mca", [1]),
            (".mcserverlauncher-dimensions/_nether/DIM-1/region/r.0.0.mca", [7]),
            (".mcserverlauncher-dimensions/_nether/level.dat", [1]));

        await CreateAsync(zip);

        Assert.Equal([7], File.ReadAllBytes(Path.Combine(World, "DIM-1", "region", "r.0.0.mca")));
        Assert.False(Directory.Exists(Path.Combine(World, ".mcserverlauncher-dimensions")));
    }

    // --- Zips ---

    [Theory]
    [InlineData("")]
    [InlineData("Mi mundo/")]
    [InlineData("a/b/Mi mundo/")]
    [InlineData("Mi mundo\\")]       // made by a Windows program that writes the wrong separator
    public async Task TheWorldIsFoundWhereverTheZipHasIt(string root)
    {
        var s = root.EndsWith('\\') ? "\\" : "/";
        await CreateAsync(Zip((root + "level.dat", LevelDat()), ($"{root}region{s}r.0.0.mca", [5]),
            ($"{root}datapacks{s}x{s}level.dat", [1]), ("__MACOSX/Mi mundo/level.dat", [1]), ("readme.txt", [1])));

        Assert.Equal([5], File.ReadAllBytes(Path.Combine(World, "region", "r.0.0.mca")));
        // At the root of the zip there is no telling it from the world's own files.
        if (root.Length > 0) Assert.False(File.Exists(Path.Combine(World, "readme.txt")));
        Assert.True(File.Exists(PlayerDat));
    }

    [Theory]
    [InlineData("../../evil.txt")]
    [InlineData("region/../../../evil.txt")]
    [InlineData("/evil.txt")]
    [InlineData("C:/evil.txt")]
    [InlineData("region/nul.mca")]
    [InlineData("region\\..\\..\\evil.txt")]
    public async Task AZipThatWritesOutsideIsRefusedWhole(string name)
    {
        // Inside the world's folder of the zip, the only part of it that is copied.
        var zip = Zip(("w/level.dat", LevelDat()), ("w/" + name, [1]));

        Assert.StartsWith(Localizer.Get("Msg_WorldUnsafePathFmt").Split('{')[0], await FailsAsync(zip));
        Assert.False(Directory.Exists(World));
        Assert.Empty(Directory.EnumerateFiles(_w.Root, "evil.txt", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task TwoNamesThatAreTheSameFileAreRefused() =>
        Assert.StartsWith(Localizer.Get("Msg_WorldUnsafePathFmt").Split('{')[0],
            await FailsAsync(Zip(("level.dat", LevelDat()), ("region/a.mca", [1]), ("region/A.mca", [2]))));

    /// <summary>A few megabytes that say they are thousands of gigabytes, with the disk to hold them.</summary>
    [Fact]
    public async Task AZipThatGrowsWithoutEndIsNotUnpacked()
    {
        var zip = Zip(("level.dat", LevelDat()), ("region/r.0.0.mca", new byte[100_000]));
        Declare(zip, "region/r.0.0.mca", 0xF000_0000);

        Assert.Equal(Localizer.Get("Msg_WorldZipTooBig"), await FailsAsync(zip));
    }

    /// <summary>.NET hands over such a file cut or changed without a word: a world with a hole in it.</summary>
    [Theory]
    [InlineData(24, 10)]              // the size: less than it holds
    [InlineData(16, 0x12345678)]      // the checksum: not what was packed, as after a bad download
    public async Task AZipWithAFileThatIsNotWholeIsNotUsed(int field, uint value)
    {
        var zip = Zip(("level.dat", LevelDat()), ("region/r.0.0.mca", new byte[3_000_000]));
        Declare(zip, "region/r.0.0.mca", value, field);

        Assert.Equal(Localizer.Get("Msg_WorldZipUnreadable"), await FailsAsync(zip));
        Assert.False(Directory.Exists(World));
    }

    [Fact]
    public async Task SeveralWorldsInAZipAreNamedAndNotGuessed() =>
        Assert.Equal(Localizer.Format("Msg_WorldZipSeveralFmt", "uno, zwei"),
            await FailsAsync(Zip(("uno/level.dat", LevelDat()), ("zwei/level.dat", LevelDat()))));

    [Fact]
    public async Task AZipWithoutAWorldOrThatIsNotOneSaysSo()
    {
        Assert.Equal(Localizer.Get("Msg_WorldZipEmpty"), await FailsAsync(Zip(("readme.txt", [1]))));

        var broken = Path.Combine(_w.Root, "broken.zip");
        File.WriteAllText(broken, "not a zip");
        Assert.Equal(Localizer.Get("Msg_WorldZipUnreadable"), await FailsAsync(broken));
    }

    // --- Helpers ---

    private byte[] LevelDat()
    {
        var folder = _w.Old("plantilla" + Guid.NewGuid().ToString("N"));
        var bytes = File.ReadAllBytes(Path.Combine(folder, "level.dat"));
        Directory.Delete(folder, recursive: true);
        return bytes;
    }

    private string Zip(params (string Name, byte[] Bytes)[] files)
    {
        var path = Path.Combine(_w.Root, Guid.NewGuid().ToString("N") + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, bytes) in files)
        {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(bytes);
        }
        return path;
    }

    /// <summary>
    /// Rewrites what an entry declares in the directory at the end of the zip: its size, or the field at
    /// another offset.
    /// </summary>
    private static void Declare(string zip, string name, uint value, int field = 24)
    {
        var bytes = File.ReadAllBytes(zip);
        var wanted = System.Text.Encoding.ASCII.GetBytes(name);
        for (var at = 0; at < bytes.Length - 46 - wanted.Length; at++)
        {
            if (!bytes.AsSpan(at, 4).SequenceEqual("PK\x01\x02"u8) || !bytes.AsSpan(at + 46, wanted.Length).SequenceEqual(wanted))
                continue;
            BitConverter.GetBytes(value).CopyTo(bytes, at + field);
            File.WriteAllBytes(zip, bytes);
            return;
        }
        Assert.Fail("entry not found");
    }

    /// <summary>Told on the thread that copies, unlike <see cref="Progress{T}"/>, which tells later.</summary>
    private sealed class SyncProgress : IProgress<string>
    {
        private readonly Action<string> _told;

        public SyncProgress(Action<string> told) => _told = told;

        public void Report(string value) => _told(value);
    }

    private sealed class OfflineVersions : MinecraftVersionService
    {
        public override Task<VersionDetails> GetVersionDetailsAsync(MinecraftVersion version,
            CancellationToken ct = default) => Task.FromResult(new VersionDetails("", 21, null));
    }

    private sealed class NoJava : JavaService
    {
        public override Task<string> EnsureJavaAsync(int requiredMajor, IProgress<string>? log,
            CancellationToken ct = default) => Task.FromResult("java");
    }

    private sealed class FakeInstaller : ServerJarInstaller
    {
        private readonly int _format;
        private readonly Action? _before;

        public FakeInstaller(int format, Action? before)
        {
            _format = format;
            _before = before;
        }

        public override Task<InstallResult> InstallAsync(ServerType type, string folder, string mcVersion,
            MinecraftVersionService.VersionDetails? details, string javaPath, int minRamGb, int maxRamGb,
            IProgress<string>? log, bool writeLoaderJvmArgs = true, string? loaderVersion = null,
            CancellationToken ct = default)
        {
            _before?.Invoke();
            TestJars.Write(Path.Combine(folder, "server.jar"), _format);
            return Task.FromResult(new InstallResult("server.jar", "", ""));
        }
    }
}
