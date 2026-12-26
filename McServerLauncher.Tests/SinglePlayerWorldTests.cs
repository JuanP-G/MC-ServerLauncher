using System.Diagnostics;
using System.IO.Compression;
using McServerLauncher.Models;
using McServerLauncher.Services;
using static McServerLauncher.Tests.TestNbt;

namespace McServerLauncher.Tests;

/// <summary>What a single-player world is, read from files as Minecraft writes them.</summary>
public sealed class SinglePlayerWorldTests : IDisposable
{
    private readonly TestWorld _w = new();

    public void Dispose() => _w.Dispose();

    [Fact]
    public void AWorldUpTo1_21_11SaysItsVersionItsRulesAndItsOwner()
    {
        var world = SinglePlayerWorldReader.Read(_w.Old("Mi casa"));

        Assert.Equal(WorldProblem.None, world.Problem);
        Assert.Equal(("Mi casa", "Mi mundo"), (world.FolderName, world.Name));
        Assert.Equal(("1.21.11", 4671), (world.VersionName, world.DataVersion));
        Assert.Equal((1, 0, false, true), (world.GameMode, world.Difficulty, world.Hardcore, world.Cheats));
        Assert.Equal((OwnerData.InWorldFile, TestWorld.Owner), (world.OwnerData, world.Owner));
        Assert.Equal(ServerType.Fabric, world.Loader);
        Assert.Equal(2026, world.LastPlayed!.Value.Year);
    }

    [Fact]
    public void AWorldFrom26_1KeepsItsOwnerInAFileOfTheirOwn()
    {
        var world = SinglePlayerWorldReader.Read(_w.New("Nuevo"));

        Assert.Equal((OwnerData.InPlayerFile, TestWorld.Owner), (world.OwnerData, world.Owner));
        Assert.Equal((3, true), (world.Difficulty, world.Hardcore));
        Assert.Null(world.Loader);
    }

    [Fact]
    public void AWorldFrom26_1WithoutThatFileSaysTheOwnersThingsAreMissing()
    {
        var folder = _w.New("Nuevo");
        Directory.Delete(Path.Combine(folder, "players"), recursive: true);

        Assert.Equal(OwnerData.Missing, SinglePlayerWorldReader.Read(folder).OwnerData);
    }

    [Fact]
    public void AnOwnerFromBefore1_16IsTwoLongs()
    {
        var folder = _w.Folder("Viejo");
        TestWorld.Put(folder, "level.dat", Gzip(Compound("", Compound("Data", Int("version", 19133),
            Compound("Player", Long("UUIDMost", 0x1122334455667788), Long("UUIDLeast", unchecked((long)0x99AABBCCDDEEFF00)))))));

        Assert.Equal(Guid.Parse("11223344-5566-7788-99aa-bbccddeeff00"), SinglePlayerWorldReader.Read(folder).Owner);
    }

    [Fact]
    public void TheListIsNewestFirstAndSkipsWhatIsNotAWorld()
    {
        _w.Old("Vieja", played: 1_700_000_000_000);
        _w.Old("Nueva", played: 1_790_000_000_000);
        Directory.CreateDirectory(Path.Combine(_w.Saves, "Demo_World"));
        TestWorld.Put(_w.Folder("Rota"), "level.dat", [1, 2, 3]);

        var worlds = SinglePlayerWorldReader.List(_w.Saves);

        Assert.Equal(["Nueva", "Vieja", "Rota"], worlds.Select(w => w.FolderName));
        Assert.Equal(WorldProblem.Unreadable, worlds[2].Problem);
    }

    [Fact]
    public void NoMinecraftOnThisComputerIsAnEmptyList() =>
        Assert.Empty(SinglePlayerWorldReader.List(Path.Combine(_w.Root, "nowhere")));

    [Fact]
    public void TheOwnersNameComesFromTheGamesOwnCache()
    {
        _w.Old("Mi casa");
        File.WriteAllText(Path.Combine(_w.Root, "usercache.json"),
            $$"""[{"name":"Alex","uuid":"{{Guid.NewGuid()}}"},{"name":"Steve","uuid":"{{TestWorld.Owner}}","expiresOn":"2020-01-01"}]""");

        Assert.Equal("Steve", Assert.Single(SinglePlayerWorldReader.List(_w.Saves)).OwnerName);
    }

    [Fact]
    public void ABedrockWorldIsToldApartFromADamagedOne()
    {
        var folder = _w.Folder("Movil");
        TestWorld.Put(folder, "level.dat", [10, 0, 0, 0, 1, 2, 3, 4]);
        TestWorld.Put(folder, "db/CURRENT", [1]);

        Assert.Equal(WorldProblem.Bedrock, SinglePlayerWorldReader.Read(folder).Problem);
    }

    [Fact]
    public void AWorldFromBeforeAnvilHasToBeConvertedByTheGame()
    {
        var folder = _w.Folder("Beta");
        TestWorld.Put(folder, "level.dat", Gzip(Compound("", Compound("Data", Int("version", 19132)))));

        Assert.Equal(WorldProblem.TooOld, SinglePlayerWorldReader.Read(folder).Problem);
    }

    /// <summary>
    /// Windows only: there two handles of one process compete for a lock. On Linux a process never
    /// competes with itself, so this same test would pass with nothing being checked.
    /// </summary>
    [Fact]
    public void AWorldTheGameHoldsOpenIsInUse()
    {
        if (!OperatingSystem.IsWindows()) return;
        var folder = _w.Old("Abierto");
        using (var game = new FileStream(Path.Combine(folder, "session.lock"), FileMode.Create,
                   FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            game.Write("☃"u8);
            game.Flush();
            game.Lock(0, long.MaxValue);   // what the game's FileChannel.tryLock() takes
            Assert.Equal(WorldProblem.InUse, SinglePlayerWorldReader.Read(folder).Problem);
        }

        Assert.Equal(WorldProblem.None, SinglePlayerWorldReader.Read(folder).Problem);
    }

    /// <summary>
    /// The same on Linux, where only another process can hold the lock: Python stands for the game and
    /// takes the lock Java's <c>FileChannel.tryLock()</c> takes there, one of <c>fcntl</c>.
    /// </summary>
    [Fact]
    public void OnLinuxAWorldAnotherProcessHoldsOpenIsInUse()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/usr/bin/python3")) return;
        var folder = _w.Old("Abierto en Linux");

        var game = new ProcessStartInfo("/usr/bin/python3") { RedirectStandardInput = true, RedirectStandardOutput = true };
        game.ArgumentList.Add("-c");
        game.ArgumentList.Add("import fcntl, sys; f = open(sys.argv[1], 'r+b'); fcntl.lockf(f, fcntl.LOCK_EX); print('held', flush=True); sys.stdin.read()");
        game.ArgumentList.Add(Path.Combine(folder, "session.lock"));
        using var process = Process.Start(game)!;
        try
        {
            Assert.Equal("held", process.StandardOutput.ReadLine());
            Assert.Equal(WorldProblem.InUse, SinglePlayerWorldReader.Read(folder).Problem);
            // Asking must not have taken anything away from whoever holds it.
            Assert.True(SinglePlayerWorldReader.IsOpen(folder));
        }
        finally
        {
            process.StandardInput.Close();   // the end of its input is what it waits for
            if (!process.WaitForExit(10_000)) process.Kill();
        }

        Assert.False(SinglePlayerWorldReader.IsOpen(folder));
    }

    // --- Damaged files ---

    [Fact]
    public void ALevelDatCutAnywhereIsUnreadableAndNothingThrows()
    {
        var whole = Unzipped(File.ReadAllBytes(Path.Combine(_w.Old("Entero"), "level.dat")));

        for (var length = 0; length < whole.Length; length++)
            Assert.Null(NbtDocument.Read(new MemoryStream(Zipped(whole[..length]))));
        Assert.NotNull(NbtDocument.Read(new MemoryStream(Zipped(whole))));
    }

    [Fact]
    public void AListThatClaimsMoreThanTheFileHasIsNotBelieved()
    {
        // A list of "nothing" with two thousand million of them: no bytes to run out of.
        var endless = new Tag(9, "x", [0, 0x7F, 0xFF, 0xFF, 0xFF]);

        Assert.Null(NbtDocument.Read(new MemoryStream(Gzip(Compound("", endless)))));
    }

    private static byte[] Unzipped(byte[] gz)
    {
        using var raw = new MemoryStream();
        using (var stream = new GZipStream(new MemoryStream(gz), CompressionMode.Decompress)) stream.CopyTo(raw);
        return raw.ToArray();
    }

    private static byte[] Zipped(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true)) gz.Write(raw);
        return ms.ToArray();
    }
}
