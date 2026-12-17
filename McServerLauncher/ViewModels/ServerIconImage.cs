using System.IO;
using Avalonia.Media.Imaging;
using McServerLauncher.Services;
using SkiaSharp;

namespace McServerLauncher.ViewModels;

/// <summary>A server's <c>server-icon.png</c> as an image the window can show.</summary>
/// <remarks>
/// The server's card and the Appearance page each read it with a copy of the same code, one of them
/// with the file name written out by hand. <see cref="ServerIconService"/> makes the icon; this is
/// the one place that reads it back, kept out of the service because an image is a UI type.
/// </remarks>
internal static class ServerIconImage
{
    /// <summary>The longest side shown. The game only takes 64 by 64; this leaves room to spare.</summary>
    internal const int MaxSide = 1024;

    /// <summary>The largest file read: more than an icon of <see cref="MaxSide"/> ever weighs.</summary>
    internal const int MaxBytes = 4 * 1024 * 1024;

    /// <summary>The icon in <paramref name="serverFolder"/>, or null if none can be shown.</summary>
    /// <remarks>
    /// Read fully into memory, so the file is not locked and a new one is picked up. This runs on
    /// the UI thread, at startup and on every refresh, and the folder can come from anywhere: the
    /// size of the file and of the picture its header declares are checked before decoding.
    /// </remarks>
    public static Bitmap? Load(string serverFolder)
    {
        var path = Path.Combine(serverFolder, ServerIconService.FileName);
        if (!File.Exists(path)) return null;
        try
        {
            if (new FileInfo(path).Length > MaxBytes) return null;
            var png = File.ReadAllBytes(path);

            using (var codec = SKCodec.Create(new SKMemoryStream(png)))
            {
                if (codec is null || Math.Max(codec.Info.Width, codec.Info.Height) > MaxSide) return null;
            }

            return Decode(png);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>An icon not written yet, as <see cref="ServerIconService.RenderIcon"/> made it.</summary>
    public static Bitmap Decode(byte[] png)
    {
        using var memory = new MemoryStream(png);
        return new Bitmap(memory);
    }
}
