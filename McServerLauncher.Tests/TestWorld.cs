using System.Security.Cryptography;
using static McServerLauncher.Tests.TestNbt;

namespace McServerLauncher.Tests;

/// <summary>
/// A <c>.minecraft</c> in a temporary folder, with worlds shaped like the real ones that were measured.
/// </summary>
internal sealed class TestWorld : IDisposable
{
    public static readonly Guid Owner = Guid.Parse("0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d");

    public string Root { get; } = Directory.CreateTempSubdirectory("mcl-world").FullName;
    public string Saves => Path.Combine(Root, "saves");

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch { /* best-effort */ }
    }

    public string Folder(string name) => Directory.CreateDirectory(Path.Combine(Saves, name)).FullName;

    public static void Put(string folder, string name, byte[] bytes)
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    /// <summary>What a player carries, told apart by one item.</summary>
    public static Tag[] Carrying(string item, bool withVersion = true) =>
    [
        .. withVersion ? [Int("DataVersion", 4671)] : Array.Empty<Tag>(),
        Uuid("UUID", Owner),
        Doubles("Pos", 12.5, 70, -3.25),
        Compounds("Inventory", Compound("", Text("id", item), Int("count", 3), Byte("Slot", 0))),
    ];

    /// <summary>A world as 1.21.11 saves it, Creative and Peaceful, played with Fabric.</summary>
    public string Old(string name, long played = 1_769_891_909_321, params Tag[] player)
    {
        var folder = Folder(name);
        Put(folder, "level.dat", Gzip(Compound("", Compound("Data",
            Int("version", 19133), Int("DataVersion", 4671), Text("LevelName", "Mi mundo"),
            Compound("Version", Int("Id", 4671), Text("Name", "1.21.11")),
            Int("GameType", 1), Byte("Difficulty", 0), Byte("hardcore", 0), Byte("allowCommands", 1),
            Long("LastPlayed", played), Texts("ServerBrands", "vanilla", "fabric"),
            Compound("Player", player.Length > 0 ? player : Carrying("minecraft:diamond")),
            Compound("WorldGenSettings", Long("seed", 42))))));
        Put(folder, "session.lock", "☃"u8.ToArray());
        Put(folder, "region/r.0.0.mca", RandomNumberGenerator.GetBytes(4096));
        Put(folder, "DIM-1/region/r.0.0.mca", RandomNumberGenerator.GetBytes(2048));
        return folder;
    }

    /// <summary>A world as 26.4.1 saves it, hard and hardcore.</summary>
    public string New(string name)
    {
        var folder = Folder(name);
        Put(folder, "level.dat", Gzip(Compound("", Compound("Data",
            Int("version", 19133), Int("DataVersion", 5141), Text("LevelName", "Mi mundo"),
            Compound("Version", Int("Id", 5141), Text("Name", "26.4.1")), Int("GameType", 0),
            Compound("difficulty_settings", Text("difficulty", "hard"), Byte("hardcore", 1), Byte("locked", 0)),
            Uuid("singleplayer_uuid", Owner), Texts("ServerBrands", "vanilla")))));
        Put(folder, "session.lock", "☃"u8.ToArray());
        Put(folder, "dimensions/minecraft/overworld/region/r.0.0.mca", RandomNumberGenerator.GetBytes(4096));
        Put(folder, $"players/data/{Owner:D}.dat", Gzip(Compound("", Carrying("minecraft:diamond"))));
        return folder;
    }

    /// <summary>Every file of a folder with its bytes and its date: what "not changed" means.</summary>
    public static string Fingerprint(string folder) => string.Join("\n",
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(f =>
            $"{Path.GetRelativePath(folder, f)} {File.GetLastWriteTimeUtc(f).Ticks} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))}"));
}
