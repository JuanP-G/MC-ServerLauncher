using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using McServerLauncher.Imaging;
using SkiaSharp;

namespace MediaRecorder;

/// <summary>
/// What a player's profile needs and a recording must not ask the Internet for: the pictures and names of
/// the game, the skins, and a world where somebody has played.
/// </summary>
/// <remarks>The pictures are the ones the website's simulation uses: web/_tools/mc_assets.py takes them from
/// the game and says which is which.</remarks>
internal sealed class Play(string repo, string temp, string lang)
{
    private static readonly string[] Skins = ["Alex", "Ari", "Efe", "Kai", "Makena", "Noor", "Steve", "Sunny", "Zuri"];

    private string Picture(string name) => Path.Combine(repo, "web", "_tools", "mc-src", name + ".png");

    private static byte[] Png(SKBitmap picture)
    {
        using var image = SKImage.FromBitmap(picture);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    /// <summary>A skin with what is seen of it on a profile, back in its place from the strip of figures.</summary>
    public byte[]? Skin(string name)
    {
        var at = Array.IndexOf(Skins, name);
        if (at < 0) return null;
        using var strip = SKBitmap.Decode(Picture("busts"));
        using var skin = new SKBitmap(new SKImageInfo(64, 64, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        skin.Erase(SKColors.Transparent);
        var isSlim = strip.GetPixel(at * 16, 8).Alpha == 0;
        var arm = isSlim ? 3 : 4;
        foreach (var (x, y, width, height, toX, toY) in new[]
                     { (4, 0, 8, 8, 8, 8), (4, 8, 8, 10, 20, 20), (4 - arm, 8, arm, 10, 44, 20), (12, 8, arm, 10, 36, 52) })
            for (var i = 0; i < width * height; i++)
                skin.SetPixel(toX + i % width, toY + i / width, strip.GetPixel(at * 16 + x + i % width, y + i / width));
        if (!isSlim) skin.SetPixel(54, 20, SKColors.Black);   // what tells wide arms from slim ones
        return Png(skin);
    }

    /// <summary>The game's files, as small as the simulation's: the same pictures under the names of the game.</summary>
    public GameArt Art()
    {
        var tool = File.ReadAllText(Path.Combine(repo, "web", "_tools", "mc_assets.py"));
        var things = Regex.Match(tool, "THINGS = \"\"\"(.+?)\"\"\"", RegexOptions.Singleline).Groups[1].Value
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        using var texts = JsonDocument.Parse(File.ReadAllText(Path.Combine(repo, "web", "_i18n", "demo.json")));
        var names = texts.RootElement.GetProperty(lang).GetProperty("things").GetString()!.Split('|');

        var pack = Path.Combine(temp, "game.zip");
        var language = new Dictionary<string, string>();
        using (var zip = ZipFile.Open(pack, ZipArchiveMode.Create))
        using (var sheet = SKBitmap.Decode(Picture("things")))
        {
            for (var i = 0; i < things.Length; i++)
            {
                var (path, face, _) = things[i].Split(':') switch { [var p, var f] => (p, f, 0), var p => (p[0], (string?)null, 0) };
                var id = path[(path.IndexOf('/') + 1)..];
                if (i < names.Length)
                    language[(face is not null ? "entity" : path.StartsWith("block/") ? "block" : "item") + ".minecraft."
                        + id.Replace("ancient_debris_side", "ancient_debris")] = names[i];

                var cut = face?.Split(',').Select(int.Parse).ToArray();
                using var picture = new SKBitmap(cut is null ? 16 : 64, cut is null ? 16 : 64);
                for (var p = 0; p < 256; p++)
                {
                    var (x, y) = (p % 16, p / 16);
                    // A face was twice its size on the sheet.
                    picture.SetPixel(cut is null ? x : cut[0] + x / 2, cut is null ? y : cut[1] + y / 2,
                        sheet.GetPixel(i % 16 * 16 + x, i / 16 * 16 + y));
                }
                // A clock has a picture per hour and a block of grass one per side, which only their models
                // tell: here they are called as the thing too.
                var plain = id.Replace("_00", "").Replace("_standby", "").Replace("_side", "").Replace("_front", "");
                string[] files = face is not null ? ["entity/" + path] : plain == id ? [path] : [path, path.Replace(id, plain)];
                foreach (var file in files)
                {
                    using var entry = zip.CreateEntry($"assets/minecraft/textures/{file}.png").Open();
                    entry.Write(Png(picture));
                }
            }
            using var writer = new StreamWriter(zip.CreateEntry("assets/minecraft/lang/en_us.json").Open());
            writer.Write(JsonSerializer.Serialize(language));
        }
        return (GameArt)Hidden.New("McServerLauncher.Imaging.GameArt",
            Hidden.New("McServerLauncher.Services.GameCatalog", pack, null, "en_us", null));
    }

    /// <summary>A world where these have played, the first one the most.</summary>
    public static void World(string folder, IReadOnlyList<(string Name, string Uuid)> players)
    {
        var world = Path.Combine(folder, "world", "players");
        foreach (var kind in new[] { "stats", "data" }) Directory.CreateDirectory(Path.Combine(world, kind));
        File.WriteAllText(Path.Combine(folder, "usercache.json"),
            JsonSerializer.Serialize(players.Select(p => new { name = p.Name, uuid = p.Uuid })));

        for (var i = 0; i < players.Count; i++)
        {
            var share = 1.0 / (1 + i * 0.4);
            Dictionary<string, long> Some(string list) => list.Split(' ').Select(e => e.Split('='))
                .ToDictionary(e => "minecraft:" + e[0], e => Math.Max(1, (long)(long.Parse(e[1]) * share)));
            File.WriteAllText(Path.Combine(world, "stats", players[i].Uuid + ".json"), JsonSerializer.Serialize(new
            {
                stats = new Dictionary<string, object>
                {
                    ["minecraft:mined"] = Some("stone=18240 deepslate=9630 dirt=5120 netherrack=3410 sand=2260 oak_log=1980 gravel=1320 andesite=1105 cobblestone=930 coal_ore=760 iron_ore=612 tuff=540 granite=402 diorite=377 copper_ore=260 clay=184 redstone_ore=149 nether_quartz_ore=97 diamond_ore=74 lapis_ore=52 gold_ore=48 obsidian=30 emerald_ore=11 ancient_debris=6"),
                    ["minecraft:used"] = Some("diamond_pickaxe=21400 stone_bricks=9310 cobblestone=4870 oak_planks=4120 stone_axe=3040 torch=2690 glass=1240 ladder=610 iron_shovel=540 cooked_beef=318 bow=260 bread=204"),
                    ["minecraft:crafted"] = Some("torch=3200 oak_planks=2840 stone_bricks=2400 stick=1650 ladder=640 glass=512 bread=210"),
                    ["minecraft:broken"] = Some("stone_axe=9 iron_pickaxe=6 iron_shovel=4 bow=2 fishing_rod=1"),
                    ["minecraft:picked_up"] = Some("cobblestone=16000 cobbled_deepslate=9000 dirt=5000 sand=2100 oak_log=1900 coal=1420 raw_iron=610 bone=402"),
                    ["minecraft:dropped"] = Some("rotten_flesh=300 dirt=210 cobblestone=128 andesite=96 string=40 bone=22"),
                    ["minecraft:killed"] = Some("zombie=214 skeleton=151 spider=96 creeper=82 enderman=31 cow=22 pig=18 drowned=9"),
                    ["minecraft:killed_by"] = Some("creeper=6 zombie=4 drowned=3 skeleton=2"),
                    ["minecraft:custom"] = Some("play_time=5500000 deaths=19 mob_kills=623 player_kills=2 damage_dealt=122000 damage_taken=59600 walk_one_cm=10600000 sprint_one_cm=10200000 aviate_one_cm=5810000 boat_one_cm=2730000 horse_one_cm=1260000 minecart_one_cm=620000 swim_one_cm=410000 fish_caught=63 animals_bred=118 traded_with_villager=204 jump=41870 open_chest=2316 enchant_item=37 sleep_in_bed=88 interact_with_crafting_table=940")
                }
            }));
            File.WriteAllBytes(Path.Combine(world, "data", players[i].Uuid + ".dat"), State((int)(29 * share), 19, 18, 427, 71, 320));
        }
    }

    /// <summary>What the world saves of a player, as far as the profile reads it.</summary>
    private static byte[] State(int level, float health, int food, params double[] position)
    {
        using var bytes = new MemoryStream();
        void Text(string s)
        {
            Number(BinaryPrimitives.WriteInt16BigEndian, 2, (short)s.Length);
            bytes.Write(Encoding.ASCII.GetBytes(s));
        }
        void Number<T>(WriteNumber<T> write, int size, T value)
        {
            Span<byte> buffer = stackalloc byte[size];
            write(buffer, value);
            bytes.Write(buffer);
        }
        void Tag(byte type, string name) { bytes.WriteByte(type); Text(name); }
        void Whole(string name, int value) { Tag(3, name); Number(BinaryPrimitives.WriteInt32BigEndian, 4, value); }

        Tag(10, "");
        Tag(5, "Health"); Number(BinaryPrimitives.WriteSingleBigEndian, 4, health);
        Whole("XpLevel", level); Whole("foodLevel", food); Whole("playerGameType", 0);
        Tag(8, "Dimension"); Text("minecraft:overworld");
        Tag(9, "Pos"); bytes.WriteByte(6); Number(BinaryPrimitives.WriteInt32BigEndian, 4, position.Length);
        foreach (var at in position) Number(BinaryPrimitives.WriteDoubleBigEndian, 8, at);
        bytes.WriteByte(0);

        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionMode.Compress, leaveOpen: true)) gzip.Write(bytes.ToArray());
        return packed.ToArray();
    }

    private delegate void WriteNumber<in T>(Span<byte> destination, T value);
}
