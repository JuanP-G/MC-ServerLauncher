using System;
using Avalonia;

namespace McServerLauncher.Imaging;

/// <summary>How large a picture of an article may be drawn: never larger than it was made, nor too tall.</summary>
public static class PictureFit
{
    /// <summary>The tallest a picture is drawn among the text; enlarged, it has no limit but the window.</summary>
    public const double MaxHeight = 420;

    /// <summary>The widest a picture made at <paramref name="size"/> gets, or no limit when there is none.</summary>
    public static double MaxWidth(Size size) => size is { Width: > 0, Height: > 0 }
        ? Math.Min(size.Width, MaxHeight * size.Width / size.Height)
        : double.PositiveInfinity;
}
