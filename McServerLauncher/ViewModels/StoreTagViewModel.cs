using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using McServerLauncher.Models.Store;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>A tag as the interface shows it: translated name and its colour.</summary>
public partial class StoreTagViewModel : ObservableObject
{
    public StoreTagDefinition Definition { get; }

    public string Label { get; }

    public IBrush Brush { get; }

    /// <summary>
    /// Set on the chip currently filtering the browser. Unused on the read-only chips of a card or
    /// a details page, which are never selectable.
    /// </summary>
    [ObservableProperty]
    private bool _isActive;

    public StoreTagViewModel(StoreTagDefinition definition)
    {
        Definition = definition;
        Label = StoreTagService.LabelFor(definition);
        Brush = ParseBrush(definition.Color);
    }

    private static readonly IBrush Neutral = new ImmutableSolidColorBrush(Color.Parse("#6E7681"));

    /// <summary>Colours come from an editable catalogue, so an invalid one must not throw.</summary>
    private static IBrush ParseBrush(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return Neutral;
        return Color.TryParse(hex, out var color) ? new ImmutableSolidColorBrush(color) : Neutral;
    }
}
