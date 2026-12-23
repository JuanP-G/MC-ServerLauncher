using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using McServerLauncher.Imaging;
using McServerLauncher.Models.Modrinth;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>One gallery image: a thumbnail for the strip and the full picture for the viewer.</summary>
public partial class GalleryImageViewModel : ObservableObject
{
    private readonly string _thumbnailUrl;
    private readonly string _fullUrl;

    public string? Caption { get; }

    public bool HasCaption => !string.IsNullOrWhiteSpace(Caption);

    [ObservableProperty]
    private Bitmap? _thumbnail;

    [ObservableProperty]
    private Bitmap? _full;

    [ObservableProperty]
    private bool _isSelected;

    public GalleryImageViewModel(GalleryImage image)
    {
        _thumbnailUrl = image.Url;
        // Modrinth's "url" is a resized thumbnail; the raw one is what deserves the large view.
        _fullUrl = BrowserLauncher.IsWebUrl(image.RawUrl) ? image.RawUrl! : image.Url;
        Caption = !string.IsNullOrWhiteSpace(image.Title) ? image.Title : image.Description;
    }

    public async Task LoadThumbnailAsync(CancellationToken ct)
    {
        if (Thumbnail is not null) return;
        var bitmap = await ImageCache.GetAsync(_thumbnailUrl, ImageCache.MaxIconBytes, ct);
        if (bitmap is not null && !ct.IsCancellationRequested) Thumbnail = bitmap;
    }

    public async Task LoadFullAsync(CancellationToken ct)
    {
        if (Full is not null) return;
        var bitmap = await ImageCache.GetAsync(_fullUrl, ImageCache.MaxGalleryBytes, ct);
        if (bitmap is not null && !ct.IsCancellationRequested) Full = bitmap;
        // A full image that won't load (too big, odd format) still shows as its thumbnail.
        else if (!ct.IsCancellationRequested) await LoadThumbnailAsync(ct);
    }
}
