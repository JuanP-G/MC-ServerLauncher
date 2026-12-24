using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Imaging;
using McServerLauncher.Models.Store;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>A dependency or a related project: a card that opens its own details page.</summary>
public partial class StoreLinkViewModel : ObservableObject
{
    private readonly ServerModsViewModel _parent;
    private readonly StoreItem _item;

    /// <summary>The project's own name. Never translated: it is how the user will find it on
    /// Modrinth, and it is the name of the .jar that ends up in the server's folder.</summary>
    public string Title => _item.Title;

    /// <summary>Optional label above the summary, e.g. whether a dependency is required.</summary>
    public string Badge { get; }

    public bool HasBadge => !string.IsNullOrEmpty(Badge);

    /// <summary>What the project does, in the user's language.</summary>
    public string Summary { get; }

    /// <summary>The author's own line, when it adds something. Empty otherwise.</summary>
    public string Tagline { get; }

    public bool HasTagline => !string.IsNullOrEmpty(Tagline);

    [ObservableProperty]
    private Bitmap? _icon;

    public bool HasIcon => Icon is not null;

    public StoreLinkViewModel(ServerModsViewModel parent, StoreItem item,
        string badge = "", bool withTagline = false)
    {
        _parent = parent;
        _item = item;
        Badge = badge;

        // Same rule as everywhere else in the store: our catalogue first, then a sentence built
        // and translated from Modrinth's data — never the author's English as the main text.
        var blurb = StoreSummaryService.Shared.Blurb(item);
        Summary = blurb.Summary;
        Tagline = withTagline ? blurb.Tagline : string.Empty;

        _ = LoadIconAsync(item.IconUrl);
    }

    private async Task LoadIconAsync(string? url)
    {
        var bitmap = await ImageCache.GetAsync(url);
        if (bitmap is not null) Icon = bitmap;
    }

    partial void OnIconChanged(Bitmap? value) => OnPropertyChanged(nameof(HasIcon));

    [RelayCommand]
    private void Open() => _parent.ShowDetails(_item);
}
