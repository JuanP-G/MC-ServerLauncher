using System.IO.Compression;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// What the profile reads out of the world: the advancements, how the player was at the last save, and
/// where they stand among the others.
/// </summary>
/// <remarks>The server owns these files and may be writing them: nothing here may throw.</remarks>
public sealed class PlayerWorldFilesTests : IDisposable
{
    private const string Uuid = "11111111-2222-4333-8444-000000000001";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mcl-world-files-" + Guid.NewGuid().ToString("N"));

    public PlayerWorldFilesTests()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "server.properties"), "level-name=earth\n");
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* temp */ }
    }

    private string InWorld(string folder, string file)
    {
        var path = Path.Combine(_folder, "earth", folder.Replace('/', Path.DirectorySeparatorChar), file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    [Fact]
    public void OnlyAdvancementsThatAreDoneAndWorthShowingCount()
    {
        const string json = """
            {
              "minecraft:recipes/misc/stick": { "criteria": { "a": "2026-06-26 18:45:11 +0200" }, "done": true },
              "minecraft:story/root": { "criteria": { "a": "2026-06-26 18:45:11 +0200" }, "done": true },
              "minecraft:adventure/kill_all_mobs": { "criteria": { "zombie": "2026-07-01 10:00:00 +0200" }, "done": false },
              "minecraft:story/mine_diamond": { "criteria": { "diamond": "2026-07-03 21:30:00 +0200" }, "done": true },
              "minecraft:husbandry/balanced_diet": { "criteria": { "apple": "2026-07-02 10:00:00 +0200", "bread": "2026-08-01 12:00:00 +0200" }, "done": true },
              "DataVersion": 4700
            }
            """;

        var earned = PlayerAdvancements.Parse(json);

        Assert.Equal(["minecraft:husbandry/balanced_diet", "minecraft:story/mine_diamond"], earned.Select(e => e.Id));
        // The day the last thing it asks for was done, not the first.
        Assert.Equal(new DateTime(2026, 8, 1, 10, 0, 0, DateTimeKind.Utc), earned[0].AtUtc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ \"minecraft:story/mine_diamond\": { \"done\": tr")]
    [InlineData("[]")]
    [InlineData("{ \"a\": 1, \"b\": { \"done\": true }, \"c\": { \"done\": true, \"criteria\": 3 } }")]
    public void AFileThatIsNotOneGivesNoAdvancements(string? json) => Assert.Empty(PlayerAdvancements.Parse(json));

    [Theory]
    [InlineData("players/advancements")]
    [InlineData("advancements")]
    public void BothPlacesAWorldKeepsThemInAreLookedIn(string folder)
    {
        File.WriteAllText(InWorld(folder, Uuid + ".json"),
            """{ "minecraft:story/mine_diamond": { "criteria": { "d": "2026-07-03 21:30:00 +0200" }, "done": true } }""");

        Assert.Single(PlayerAdvancements.Read(_folder, Uuid));
        Assert.Empty(PlayerAdvancements.Read(_folder, "../../" + Uuid));
    }

    [Theory]
    [InlineData("players/data")]
    [InlineData("playerdata")]
    public void HowThePlayerWasAtTheLastSave(string folder)
    {
        var path = InWorld(folder, Uuid + ".dat");
        File.WriteAllBytes(path, PlayerDat());

        var state = PlayerStateReader.Read(_folder, Uuid);

        Assert.NotNull(state);
        Assert.Equal((34, 18.5, 15, 0), (state.Level, state.Health, state.Food, state.GameMode));
        Assert.Equal("minecraft:the_nether", state.Dimension);
        Assert.Equal((-215, 71, 988), (state.X, state.Y, state.Z));   // the block they are in, as F3 says it
        Assert.Equal(File.GetLastWriteTimeUtc(path), state.SavedUtc);
    }

    [Fact]
    public void HalfASaveSaysNothing()
    {
        var whole = PlayerDat();
        File.WriteAllBytes(InWorld("playerdata", Uuid + ".dat"), whole[..(whole.Length / 2)]);

        Assert.Null(PlayerStateReader.Read(_folder, Uuid));
        Assert.Null(PlayerStateReader.Read(_folder, null));
    }

    [Fact]
    public void PlayersLevelWithEachOtherShareAPlace()
    {
        PlayerStats With(long deaths) => new(0, deaths, 0, 0, 0);

        var standing = PlayerRanking.Among([With(9), With(5), With(5), With(1)], With(5));

        Assert.Equal(new RankedAt(2, 4), standing.Deaths);
        Assert.Equal(new RankedAt(1, 4), standing.PlayTime);
    }

    [Fact]
    public void NobodyIsRankedAlone()
    {
        File.WriteAllText(InWorld("stats", Uuid + ".json"), """{ "stats": { "minecraft:custom": { "minecraft:deaths": 2 } } }""");
        var own = PlayerStatsReader.Read(_folder, Uuid)!;
        Assert.Null(PlayerRanking.Read(_folder, own));

        File.WriteAllText(InWorld("players/stats", Uuid.Replace("0001", "0002") + ".json"),
            """{ "stats": { "minecraft:custom": { "minecraft:deaths": 7 } } }""");
        // The same player in the two places a world has kept them is one player.
        File.Copy(InWorld("stats", Uuid + ".json"), InWorld("players/stats", Uuid + ".json"));
        Assert.Equal(new RankedAt(2, 2), PlayerRanking.Read(_folder, own)!.Deaths);
    }

    /// <summary>A player file with what is read, and around it things of every kind that are not.</summary>
    private static byte[] PlayerDat()
    {
        using var buffer = new MemoryStream();
        using (var w = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
        {
            void Bytes(params byte[] b) => w.Write(b);
            void Int(int n) => Bytes((byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n);
            void Long(long n) { Int((int)(n >> 32)); Int((int)n); }
            void Text(string s) { var b = System.Text.Encoding.UTF8.GetBytes(s); Bytes((byte)(b.Length >> 8), (byte)b.Length); w.Write(b); }
            void Tag(byte type, string name) { Bytes(type); Text(name); }

            Tag(10, "");
            Tag(11, "UUID"); Int(4); for (var i = 0; i < 4; i++) Int(i);
            Tag(10, "Brain"); Tag(5, "Health"); Int(0); Bytes(0);   // the same name deeper is another thing
            Tag(9, "Inventory"); Bytes(10); Int(1); Tag(8, "id"); Text("minecraft:bread"); Bytes(0);
            Tag(5, "Health"); Int(BitConverter.SingleToInt32Bits(18.5f));
            Tag(3, "XpLevel"); Int(34);
            Tag(3, "foodLevel"); Int(15);
            Tag(3, "playerGameType"); Int(0);
            Tag(8, "Dimension"); Text("minecraft:the_nether");
            Tag(9, "Pos"); Bytes(6); Int(3);
            foreach (var d in new[] { -214.3, 71.0, 988.7 }) Long(BitConverter.DoubleToInt64Bits(d));
            Bytes(0);
        }
        return buffer.ToArray();
    }
}
