using Avalonia;

namespace McServerLauncher.Imaging;

/// <summary>A picture as the gallery of an article sees it: its size, and whether it asks for a row.</summary>
public interface IGalleryItem
{
    bool FullRow { get; }

    /// <summary>The size the picture was made at; empty when there is none.</summary>
    Size PictureSize { get; }
}
