using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using SkiaSharp;

namespace McServerLauncher.Tests;

/// <summary>
/// A server folder comes from anywhere, so its <c>server-icon.png</c> is not decoded whatever its
/// size: that happens on the UI thread, at startup and on every refresh.
/// </summary>
[Collection("avalonia")]
public sealed class ServerIconImageTests(AvaloniaFixture ui) : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-icon-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private bool Loads(byte[] png)
    {
        File.WriteAllBytes(Path.Combine(_folder, ServerIconService.FileName), png);
        var loaded = false;
        ui.Run(() => loaded = ServerIconImage.Load(_folder) is not null);
        return loaded;
    }

    private static byte[] Png(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.SeaGreen);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Theory]
    [InlineData(64, 64)]
    [InlineData(1024, 1024)]
    public void AnIconOfAReasonableSizeIsShown(int width, int height) => Assert.True(Loads(Png(width, height)));

    [Theory]
    [InlineData(1025, 64)]
    [InlineData(64, 1025)]
    [InlineData(6000, 6000)]
    public void AnOversizedOneIsLeftOut(int width, int height) => Assert.False(Loads(Png(width, height)));

    [Fact]
    public void AHugeFileIsNotRead()
    {
        // A real 64x64 icon with megabytes stuck after it.
        var padded = Png(64, 64).Concat(new byte[ServerIconImage.MaxBytes]).ToArray();

        Assert.False(Loads(padded));
    }

    [Fact]
    public void SomethingThatIsNotAnImageIsLeftOut() => Assert.False(Loads("not a png"u8.ToArray()));
}
