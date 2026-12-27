using System.IO;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace McServerLauncher.Imaging;

/// <summary>Draws a player from the waist up, from the front, out of their skin.</summary>
/// <remarks>
/// A skin is the figure unfolded: each side of the head, the body and the arms has its place on it, and
/// a second layer (a hat, a jacket) its own. Put together here, one pixel of the skin is one of the
/// picture, so it can be enlarged without a blur.
/// </remarks>
internal static class PlayerBust
{
    /// <summary>The two arms at either side of the body, and down to the belt.</summary>
    internal const int Width = 16, Height = 18;

    /// <summary>The picture, or null when it is not a skin.</summary>
    public static Bitmap? From(byte[] png) => Read(png, Draw);

    /// <summary>Only the face, as big as the ones that come already cut.</summary>
    public static Bitmap? FaceFrom(byte[] png) => Read(png, skin =>
    {
        using var bust = Draw(skin);
        if (bust is null) return null;
        const int by = 8;
        var face = new SKBitmap(new SKImageInfo(8 * by, 8 * by, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        for (var y = 0; y < face.Height; y++)
            for (var x = 0; x < face.Width; x++) face.SetPixel(x, y, bust.GetPixel(4 + x / by, y / by));
        return face;
    });

    private static Bitmap? Read(byte[] png, Func<SKBitmap, SKBitmap?> draw)
    {
        // What answers may be a page saying it is down; and a skin is never bigger than this.
        using var data = SKData.CreateCopy(png);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.Info.Width != 64 || codec.Info.Height > 64) return null;

        using var skin = SKBitmap.Decode(codec);
        using var drawn = skin is null ? null : draw(skin);
        if (drawn is null) return null;
        using var encoded = drawn.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = new MemoryStream(encoded.ToArray());
        return new Bitmap(stream);
    }

    internal static SKBitmap? Draw(SKBitmap skin)
    {
        // Until 2014 they were half as tall: the left arm was the right one again, and only the head had a hat.
        var isOld = skin.Height == 32;
        if (skin.Width != 64 || !isOld && skin.Height != 64) return null;

        // The game shows Dinnerbone and Grumm upside down, and mc-heads.net follows the joke by turning their
        // whole skin over. A head has no holes, so where there is one tells which way up the skin is.
        var isUpsideDown = !IsSolid(skin, 8, 8) && IsSolid(skin, 8, skin.Height - 16);
        SKColor At(int x, int y) => skin.GetPixel(x, isUpsideDown ? skin.Height - 1 - y : y);

        var bust = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        bust.Erase(SKColors.Transparent);

        void Put(int fromX, int fromY, int width, int height, int x, int y, bool isMirrored = false)
        {
            for (var py = 0; py < height && y + py < Height; py++)
                for (var px = 0; px < width; px++)
                    if (At(fromX + (isMirrored ? width - 1 - px : px), fromY + py) is { Alpha: > 127 } pixel)
                        bust.SetPixel(x + px, y + py, pixel);
        }

        // The arms of the slim figure are three wide, and leave the fourth column empty.
        var arm = !isOld && At(54, 20).Alpha == 0 ? 3 : 4;
        Put(20, 20, 8, 12, 4, 8);
        Put(44, 20, arm, 12, 4 - arm, 8);
        if (isOld) Put(44, 20, arm, 12, 12, 8, isMirrored: true);
        else
        {
            Put(36, 52, arm, 12, 12, 8);
            Put(20, 36, 8, 12, 4, 8);
            Put(44, 36, arm, 12, 4 - arm, 8);
            Put(52, 52, arm, 12, 12, 8);
        }
        Put(8, 8, 8, 8, 4, 0);
        // An old skin with no hat may have that corner painted a solid colour, which would cover the face.
        if (!isOld || At(32, 0).Alpha == 0) Put(40, 8, 8, 8, 4, 0);
        return bust;
    }

    /// <summary>Whether the eight by eight from here on have no hole.</summary>
    private static bool IsSolid(SKBitmap skin, int x, int y)
    {
        for (var py = 0; py < 8; py++)
            for (var px = 0; px < 8; px++)
                if (skin.GetPixel(x + px, y + py).Alpha <= 127) return false;
        return true;
    }
}
