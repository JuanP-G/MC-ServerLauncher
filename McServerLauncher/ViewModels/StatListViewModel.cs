using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Imaging;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>One line of a "most of what" list: a name, a count and its share of the total.</summary>
public sealed class StatBarViewModel : GameRowViewModel
{
    /// <param name="entry">What, and how many.</param>
    /// <param name="total">How many there are of everything in the list.</param>
    /// <param name="most">How many there are of the first one, which the bars are measured against.</param>
    /// <param name="thing">What the id is of.</param>
    /// <param name="art">The game's names and pictures, once they are here.</param>
    public StatBarViewModel(StatEntry entry, long total, long most, GameThing thing = GameThing.Item, GameArt? art = null)
        : this(GameArt.NameOf(art, thing, entry.Id), entry, total, most, thing, art) { }

    /// <summary>The same with a name of the app's own.</summary>
    public StatBarViewModel(string label, StatEntry entry, long total, long most, GameThing thing, GameArt? art)
        : base(label, entry.Count.ToString("N0", CultureInfo.CurrentUICulture), art, entry.Id, thing)
    {
        Percent = total > 0 ? entry.Count * 100.0 / total : 0;
        // One decimal, because the tail of a long list is all fractions of a percent and a column
        // of "0 %" would say nothing at all.
        PercentText = Percent.ToString("N1", CultureInfo.CurrentUICulture) + " %";
        BarLength = most > 0 ? entry.Count * 100.0 / most : 0;
    }

    /// <summary>Its share of the list it belongs to, 0 to 100.</summary>
    public double Percent { get; }

    public string PercentText { get; }

    /// <summary>How long its bar is, 0 to 100. The first one's is full: what is compared is one line with another.</summary>
    public double BarLength { get; }
}

/// <summary>A list of the profile: the first few, and all of them when asked for.</summary>
/// <remarks>
/// Showing them all does not make the card taller. The same room gets a scroll bar, so nothing under it
/// moves; see <c>Views/StatListView</c>.
/// </remarks>
public sealed partial class StatListViewModel : ObservableObject
{
    private IReadOnlyList<GameRowViewModel> _all = [];

    /// <param name="title">What the list is of.</param>
    /// <param name="few">How many are shown at first.</param>
    public StatListViewModel(string title, int few)
    {
        Title = title;
        Few = few;
    }

    public string Title { get; }

    /// <summary>How many are shown at first, which is also how many fit when they all are.</summary>
    public int Few { get; }

    /// <summary>A line under the title.</summary>
    [ObservableProperty] private string _hint = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Rows), nameof(ToggleText))]
    private bool _isExpanded;

    /// <summary>The ones on screen.</summary>
    public IReadOnlyList<GameRowViewModel> Rows => IsExpanded ? _all : _all.Take(Few).ToList();

    public bool HasMore => _all.Count > Few;
    public bool IsEmpty => _all.Count == 0;

    public string ToggleText => IsExpanded
        ? Localizer.Get("PlayerDetails_ShowLess")
        : Localizer.Format("PlayerDetails_ShowAllFmt", _all.Count.ToString("N0", CultureInfo.CurrentUICulture));

    [RelayCommand] private void Toggle() => IsExpanded = !IsExpanded;

    /// <summary>Puts other rows in it, leaving it as open as it was.</summary>
    public void Show(IReadOnlyList<GameRowViewModel> rows, string hint)
    {
        _all = rows;
        Hint = hint;
        if (!HasMore) IsExpanded = false;
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(HasMore));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ToggleText));
    }
}
