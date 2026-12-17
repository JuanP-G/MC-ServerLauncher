using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace McServerLauncher.Services;

/// <summary>One picture of an animation and for how long it stays.</summary>
public sealed record GifFrame(IImage Image, TimeSpan Duration);

/// <summary>Opens an animated GIF as its pictures, for the articles that show one.</summary>
/// <remarks>
/// Avalonia draws a GIF as its first picture only. SkiaSharp, which the app already carries, knows
/// how to read each frame, so this asks it for them one by one.
/// </remarks>
public static class GifFrames
{
    private const int MaxFrames = 600;
    private static readonly TimeSpan Shortest = TimeSpan.FromMilliseconds(20);

    /// <summary>The frames of the GIF in <paramref name="stream"/>, or none when it cannot be read.</summary>
    public static IReadOnlyList<GifFrame> Read(Stream stream)
    {
        try
        {
            using var codec = SKCodec.Create(stream);
            if (codec is null) return [];

            var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            var infos = codec.FrameInfo;
            var count = Math.Min(Math.Max(infos.Length, 1), MaxFrames);
            var frames = new List<GifFrame>(count);
            using var canvas = new SKBitmap(info);

            for (var i = 0; i < count; i++)
            {
                // A frame can be drawn over the one before it: the bitmap is kept between calls so that it is.
                var options = new SKCodecOptions(i);
                if (infos.Length > i && infos[i].RequiredFrame >= 0) options = new SKCodecOptions(i, infos[i].RequiredFrame);
                if (codec.GetPixels(info, canvas.GetPixels(), options) != SKCodecResult.Success) break;

                var duration = infos.Length > i ? TimeSpan.FromMilliseconds(infos[i].Duration) : TimeSpan.FromMilliseconds(100);
                frames.Add(new GifFrame(Copy(canvas), duration < Shortest ? TimeSpan.FromMilliseconds(100) : duration));
            }

            return frames;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException)
        {
            return [];
        }
    }

    private static WriteableBitmap Copy(SKBitmap source)
    {
        var bitmap = new WriteableBitmap(new PixelSize(source.Width, source.Height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var buffer = bitmap.Lock();
        var bytes = source.GetPixelSpan();
        var rowBytes = source.RowBytes;
        for (var y = 0; y < source.Height; y++)
            System.Runtime.InteropServices.Marshal.Copy(
                bytes.Slice(y * rowBytes, source.Width * 4).ToArray(), 0, buffer.Address + y * buffer.RowBytes, source.Width * 4);
        return bitmap;
    }
}
