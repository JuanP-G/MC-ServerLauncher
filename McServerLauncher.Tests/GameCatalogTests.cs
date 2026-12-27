using System.IO.Compression;
using System.Text;
using System.Text.Json;
using McServerLauncher.Imaging;
using McServerLauncher.Services;
using SkiaSharp;

namespace McServerLauncher.Tests;

/// <summary>
/// The names and pictures of the game: which file of its jar is the one of a block, an item or a mob.
/// </summary>
/// <remarks>The jar here is made by the test, with the same shape and nothing of Minecraft in it.</remarks>
public sealed class GameCatalogTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mcl-game-" + Guid.NewGuid().ToString("N"));

    public GameCatalogTests() => Directory.CreateDirectory(Path.Combine(_folder, "mods"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* temp */ }
    }

    private string Zip(string name, params (string Path, string Text)[] files)
    {
        var path = Path.Combine(_folder, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, text) in files)
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
            writer.Write(text);
        }
        return path;
    }

    private const string Textures = "assets/minecraft/textures/", Models = "assets/minecraft/models/";

    private string Game() => Zip("client.jar",
        ("net/minecraft/Main.class", "code"),
        ("assets/minecraft/sounds.json", "{}"),
        ("data/minecraft/recipe/stick.json", "{}"),
        ("data/minecraft/advancement/recipes/misc/stick.json", "{}"),
        ("data/minecraft/advancement/story/mine_diamond.json",
            """{"display":{"icon":{"id":"minecraft:diamond"},"title":{"translate":"advancements.story.mine_diamond.title"}}}"""),
        ("assets/minecraft/lang/en_us.json",
            """{"block.minecraft.furnace":"Furnace","item.minecraft.diamond":"Diamond","entity.minecraft.zombie":"Zombie","stat.minecraft.jump":"Jumps","advancements.story.mine_diamond.title":"Diamonds!"}"""),
        (Textures + "item/diamond.png", "diamond"),
        (Textures + "block/furnace_front.png", "furnace front"),
        (Textures + "block/furnace_side.png", "furnace side"),
        (Textures + "block/oak_leaves.png", "leaves"),
        (Textures + "entity/zombie/zombie.png", "zombie"),
        (Textures + "item/axolotl_spawn_egg.png", "egg"),
        (Models + "item/furnace.json", """{"parent":"minecraft:block/furnace"}"""),
        (Models + "block/furnace.json",
            """{"parent":"minecraft:block/cube","textures":{"side":"minecraft:block/furnace_side","front":"minecraft:block/furnace_front"}}"""),
        ("assets/minecraft/items/clock.json",
            """{"model":{"type":"minecraft:select","cases":[{"model":{"type":"minecraft:model","model":"minecraft:item/clock_00"}}]}}"""),
        (Models + "item/clock_00.json", """{"textures":{"layer0":"minecraft:item/clock_00"}}"""),
        (Textures + "item/clock_00.png", "clock"),
        ("assets/minecraft/blockstates/carrots.json",
            """{"variants":{"age=0":{"model":"minecraft:block/carrots_stage0"},"age=7":[{"model":"minecraft:block/carrots_stage3","y":90}]}}"""),
        (Models + "block/carrots_stage0.json", """{"textures":{"crop":"minecraft:block/carrots_stage0"}}"""),
        (Models + "block/carrots_stage3.json", """{"textures":{"crop":"minecraft:block/carrots_stage3"}}"""),
        (Textures + "block/carrots_stage0.png", "sprout"),
        (Textures + "block/carrots_stage3.png", "carrots"),
        ("assets/minecraft/blockstates/red_banner.json", """{"variants":{"":{"model":"minecraft:block/banner"}}}"""),
        (Models + "block/banner.json", """{"textures":{"particle":"minecraft:block/furnace_side"}}"""),
        (Models + "block/cube.json", """{"textures":{"particle":"#side"}}"""),
        (Models + "block/round.json", """{"parent":"minecraft:block/round","textures":{"all":"#all"}}"""));

    private GameCatalog Catalog(string? language = null)
    {
        var pack = Path.Combine(_folder, "pack.zip");
        GameFiles.Trim(Game(), pack);
        return new GameCatalog(pack, language, "es_es", Path.Combine(_folder, "mods"));
    }

    private static string? Text(GamePicture? picture) => picture is null ? null : Encoding.UTF8.GetString(picture.Png);

    [Fact]
    public void AnAdvancementAnnouncedInEnglishIsSaidInTheLanguageOfTheApp()
    {
        var spanish = Path.Combine(_folder, "es.json");
        File.WriteAllText(spanish, """{"advancements.story.mine_diamond.title":"¡Diamantes!"}""");
        var catalog = Catalog(spanish);

        Assert.Equal("¡Diamantes!", catalog.AdvancementTitle("Diamonds!"));
        Assert.Null(catalog.AdvancementTitle("Diamond"));   // the name of an item, not of an advancement
    }

    [Theory]
    [InlineData("minecraft:clock", "clock")]        // a picture per hour, which only its definition names
    [InlineData("minecraft:carrots", "carrots")]    // one per state: the full-grown
    [InlineData("minecraft:red_banner", null)]      // nothing, rather than the planks it breaks into
    public void WhatHasNoModelOfItsNameIsLookedUpInItsDefinition(string id, string? expected) =>
        Assert.Equal(expected, Text(Catalog().ItemPicture(id)));

    [Fact]
    public void OnlyWhatIsLookedAtIsKept()
    {
        Catalog();
        using var pack = ZipFile.OpenRead(Path.Combine(_folder, "pack.zip"));
        var names = pack.Entries.Select(e => e.FullName).ToList();

        Assert.DoesNotContain(names, n => n.EndsWith(".class") || n.Contains("recipe") || n.EndsWith("sounds.json"));
        Assert.Contains("data/minecraft/advancement/story/mine_diamond.json", names);
        Assert.False(File.Exists(Path.Combine(_folder, "pack.zip.part")));
    }

    [Fact]
    public void ABlockIsShownByItsFrontAndAnItemByItsDrawing()
    {
        var game = Catalog();
        Assert.Equal("diamond", Text(game.ItemPicture("minecraft:diamond")));
        Assert.Equal("furnace front", Text(game.ItemPicture("minecraft:furnace")));
        Assert.True(game.ItemPicture("minecraft:oak_leaves")!.IsTinted);
        Assert.Null(game.ItemPicture("minecraft:round"));       // a model that is its own parent
        Assert.Null(game.ItemPicture("minecraft:../../secret"));
        Assert.Null(game.ItemPicture("nosuchmod:thing"));
    }

    [Fact]
    public void AMobIsShownByItsFaceOrItsEgg()
    {
        var game = Catalog();
        Assert.Equal((8, 8, 8, 8), game.MobPicture("minecraft:zombie")!.Crop);
        Assert.Equal("egg", Text(game.MobPicture("minecraft:axolotl")));
        Assert.Null(game.MobPicture("minecraft:warden"));
    }

    [Fact]
    public void TheOtherLanguageWinsAndEnglishFillsIn()
    {
        var spanish = Path.Combine(_folder, "es.json");
        File.WriteAllText(spanish, """{"item.minecraft.diamond":"Diamante","advancements.story.mine_diamond.title":"¡Diamantes!"}""");
        var game = Catalog(spanish);

        Assert.Equal("Diamante", game.ItemName("minecraft:diamond"));
        Assert.Equal("Furnace", game.ItemName("minecraft:furnace"));
        Assert.Equal(("¡Diamantes!", "minecraft:diamond"), game.Advancement("minecraft:story/mine_diamond"));
        Assert.Equal(default, game.Advancement("minecraft:story/unknown"));
    }

    [Fact]
    public void AModBringsItsOwnAndCannotRenameOrRedrawTheGames()
    {
        Zip(Path.Combine("mods", "bags.jar"),
            ("assets/bags/lang/en_us.json", """{"item.bags.red_bag":"Red Bag"}"""),
            ("assets/bags/lang/es_es.json", """{"item.bags.red_bag":"Mochila roja"}"""),
            ("assets/bags/textures/item/red_bag.png", "bag"),
            ("assets/minecraft/textures/item/diamond.png", "not a diamond"));
        File.WriteAllText(Path.Combine(_folder, "mods", "broken.jar"), "not a zip");
        var game = Catalog();

        Assert.Equal("Mochila roja", game.ItemName("bags:red_bag"));
        Assert.Equal("bag", Text(game.ItemPicture("bags:red_bag")));
        Assert.Equal("diamond", Text(game.ItemPicture("minecraft:diamond")));

        // The server's mods stay free: they can be updated or removed while the app runs.
        File.Delete(Path.Combine(_folder, "mods", "bags.jar"));
        Assert.Null(game.ItemPicture("bags:red_bag"));
    }

    [Fact]
    public void WithoutTheGamesNamesTheyAreMadeOutOfTheId()
    {
        Assert.Equal("Oak planks", GameArt.NameOf(null, GameThing.Item, "minecraft:oak_planks"));
        Assert.Equal("Mine diamond", GameArt.NameOf(null, GameThing.Advancement, "minecraft:story/mine_diamond"));
        Assert.Equal("Bell ring", GameArt.NameOf(new GameArt(Catalog()), GameThing.Stat, "minecraft:bell_ring"));
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef01234567", true)]
    [InlineData("../../../../../../../../etc/passwd/xxxxxx", false)]
    [InlineData("0123", false)]
    public void ALanguageIsFetchedOnlyByAHash(string hash, bool isOne)
    {
        using var index = JsonDocument.Parse($$"""{"objects":{"minecraft/lang/es_es.json":{"hash":"{{hash}}"} } }""");
        Assert.Equal(isOne ? hash : null, GameFiles.HashOf(index.RootElement, "es_es"));
        Assert.Null(GameFiles.HashOf(index.RootElement, "de_de"));
    }

    // --- The skin ---

    private static SKBitmap Skin(int height, params (int X, int Y, int W, int H, SKColor Colour)[] parts)
    {
        var skin = new SKBitmap(new SKImageInfo(64, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        skin.Erase(SKColors.Transparent);
        foreach (var (x, y, w, h, colour) in parts)
            for (var i = 0; i < w * h; i++) skin.SetPixel(x + i % w, y + i / w, colour);
        return skin;
    }

    [Fact]
    public void AFigureIsPutTogetherFromItsSkin()
    {
        using var skin = Skin(64, (8, 8, 8, 8, SKColors.Red), (20, 20, 8, 12, SKColors.Blue), (44, 20, 3, 12, SKColors.Green),
            (36, 52, 3, 12, SKColors.Yellow), (40, 8, 8, 2, SKColors.White));
        using var bust = PlayerBust.Draw(skin)!;

        Assert.Equal(SKColors.White, bust.GetPixel(4, 0));       // the hat over the face
        Assert.Equal(SKColors.Red, bust.GetPixel(11, 7));
        Assert.Equal(SKColors.Blue, bust.GetPixel(4, 8));
        Assert.Equal(0, bust.GetPixel(0, 8).Alpha);              // slim arms: three wide, against the body
        Assert.Equal(SKColors.Green, bust.GetPixel(1, 8));
        Assert.Equal(SKColors.Yellow, bust.GetPixel(14, 8));
    }

    [Fact]
    public void AnOldSkinHasTheSameArmTwice()
    {
        using var skin = Skin(32, (8, 8, 8, 8, SKColors.Red), (44, 20, 1, 12, SKColors.Green), (45, 20, 3, 12, SKColors.Black),
            (32, 0, 32, 16, SKColors.Black));   // where a hat would be, painted over: the face is what counts
        using var bust = PlayerBust.Draw(skin)!;

        Assert.Equal(SKColors.Red, bust.GetPixel(4, 0));
        Assert.Equal(SKColors.Green, bust.GetPixel(0, 8));
        Assert.Equal(SKColors.Green, bust.GetPixel(15, 8));
    }

    /// <summary>Dinnerbone's and Grumm's come turned over whole, the legs where the head should be.</summary>
    [Fact]
    public void ASkinGivenUpsideDownIsTurnedOver()
    {
        using var skin = Skin(64, (8, 48, 8, 4, SKColors.Black), (8, 52, 8, 4, SKColors.Red), (20, 32, 8, 12, SKColors.Blue));
        using var bust = PlayerBust.Draw(skin)!;

        Assert.Equal(SKColors.Red, bust.GetPixel(4, 0));
        Assert.Equal(SKColors.Black, bust.GetPixel(4, 7));
        Assert.Equal(SKColors.Blue, bust.GetPixel(4, 8));
    }

    [Fact]
    public void AnythingElseIsNotASkin()
    {
        using var tall = new SKBitmap(64, 200);
        Assert.Null(PlayerBust.Draw(tall));
        Assert.Null(PlayerBust.From("<html>"u8.ToArray()));
        Assert.Null(PlayerBust.From([]));
    }
}
