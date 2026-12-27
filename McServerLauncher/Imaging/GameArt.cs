using System.Collections.Concurrent;
using System.IO;
using Avalonia.Media.Imaging;
using McServerLauncher.Localization;
using McServerLauncher.Services;
using SkiaSharp;

namespace McServerLauncher.Imaging;

/// <summary>What a thing of the game is, since an id alone does not say it.</summary>
public enum GameThing { Item, Mob, Advancement, Stat }

/// <summary>The names and pictures of a server's things, ready to be shown.</summary>
public sealed class GameArt
{
    private readonly GameCatalog _catalog;
    private readonly ConcurrentDictionary<(GameThing, string), Lazy<Task<Bitmap?>>> _pictures = new();

    internal GameArt(GameCatalog catalog) => _catalog = catalog;

    /// <summary>The grass colour of a plain, for what the game paints by biome.</summary>
    private static readonly (int R, int G, int B) Green = (0x91, 0xbd, 0x59);

    /// <summary>
    /// Gets them for a server: its game version and its folder. Replaced once by the tests, which must
    /// not download the game.
    /// </summary>
    internal static Func<string, string, Task<GameArt?>> Source { get; set; } = LoadAsync;

    /// <summary>Null when there is no way to get them: no connection, or a version Mojang does not list.</summary>
    public static async Task<GameArt?> ForAsync(string version, string serverFolder)
    {
        if (string.IsNullOrWhiteSpace(version)) return null;
        try { return await Source(version.Trim(), serverFolder); }
        catch (Exception ex)
        {
            // Names and pictures are an extra: the profile is complete without them.
            Safe.Note("Players", "the game's names and pictures could not be fetched", ex);
            return null;
        }
    }

    private static Task<GameArt?> LoadAsync(string version, string serverFolder) => Task.Run(async () =>
    {
        var language = Localizer.Get("Game_LanguageCode");
        var files = await GameFiles.GetAsync(version, language);
        return (GameArt?)new GameArt(new GameCatalog(files.Pack, files.Language, language, Path.Combine(serverFolder, "mods")));
    });

    /// <summary>What to call it: the game's name in the app's language, or one made out of its id.</summary>
    public static string NameOf(GameArt? art, GameThing thing, string id) => thing switch
    {
        GameThing.Item => art?._catalog.ItemName(id),
        GameThing.Mob => art?._catalog.MobName(id),
        GameThing.Stat => art?._catalog.StatName(id),
        _ => art?._catalog.Advancement(id).Title
    } ?? MinecraftIds.Pretty(thing == GameThing.Advancement ? id[(id.LastIndexOf('/') + 1)..] : id);

    /// <summary>An advancement as the server announced it, in the app's language when it is known.</summary>
    public string AdvancementTitle(string announced) => _catalog.AdvancementTitle(announced) ?? announced;

    /// <summary>Its picture, or null when there is none.</summary>
    public Task<Bitmap?> PictureAsync(GameThing thing, string id) =>
        _pictures.GetOrAdd((thing, id), _ => new Lazy<Task<Bitmap?>>(() => Task.Run(() => Picture(thing, id)))).Value;

    private Bitmap? Picture(GameThing thing, string id)
    {
        try
        {
            if (thing == GameThing.Advancement)
            {
                if (_catalog.Advancement(id).IconId is not { } icon) return null;
                id = icon;
            }
            var picture = thing == GameThing.Mob ? _catalog.MobPicture(id) : _catalog.ItemPicture(id);
            if (picture is null) return null;
            // The green of the grass is a second drawing on top of the earth.
            var over = id == "minecraft:grass_block" ? _catalog.ItemPicture("minecraft:grass_block_side_overlay") : null;
            return Draw(picture, over);
        }
        catch (Exception)
        {
            return null;   // a drawing of somebody's mod, in a shape nobody expected
        }
    }

    internal static Bitmap? Draw(GamePicture picture, GamePicture? greenOver = null)
    {
        using var whole = Decode(picture.Png);
        if (whole is null) return null;
        // An animated texture is a strip of squares, one under the other.
        var side = Math.Min(whole.Width, whole.Height);
        var (x, y, width, height) = picture.Crop is { } c ? Scaled(c, whole.Width) : (0, 0, side, side);
        if (x + width > whole.Width || y + height > whole.Height) return null;

        using var part = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var over = greenOver is null ? null : Decode(greenOver.Png);
        for (var py = 0; py < height; py++)
            for (var px = 0; px < width; px++)
            {
                var pixel = whole.GetPixel(x + px, y + py);
                if (picture.IsTinted) pixel = Tint(pixel);
                if (over is not null && px < over.Width && py < over.Height && over.GetPixel(px, py) is { Alpha: > 127 } green)
                    pixel = Tint(green);
                part.SetPixel(px, py, pixel);
            }

        using var data = part.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = new MemoryStream(data.ToArray());
        return new Bitmap(stream);
    }

    /// <summary>The same place on a texture of twice the detail. They are said as if all were 64 wide.</summary>
    private static (int, int, int, int) Scaled((int X, int Y, int W, int H) c, int width)
    {
        var by = Math.Max(1, width / 64);
        return (c.X * by, c.Y * by, c.W * by, c.H * by);
    }

    private static SKColor Tint(SKColor p) =>
        new((byte)(p.Red * Green.R / 255), (byte)(p.Green * Green.G / 255), (byte)(p.Blue * Green.B / 255), p.Alpha);

    private static SKBitmap? Decode(byte[] png)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(png));
        // A texture of the game is 16 pixels wide; a detailed one of a mod, some hundreds.
        if (codec is null || codec.Info.Width > 1024 || codec.Info.Height > 32 * 1024) return null;
        return SKBitmap.Decode(codec, new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
    }
}
