using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>A chip of the filter row: one category, or "for me".</summary>
public sealed partial class NewsFilterChipViewModel : ObservableObject
{
    private readonly Action<NewsFilterChipViewModel> _choose;

    public NewsFilterChipViewModel(NewsCategory? category, string labelKey, bool isForYou, Action<NewsFilterChipViewModel> choose)
    {
        Category = category;
        LabelKey = labelKey;
        IsForYou = isForYou;
        _choose = choose;
    }

    /// <summary>The category it selects; null for "All" and for "For me".</summary>
    public NewsCategory? Category { get; }

    public string LabelKey { get; }

    /// <summary>The chip that is a switch of its own, next to the categories.</summary>
    public bool IsForYou { get; }

    public string Label => Localizer.Get(LabelKey);

    [ObservableProperty]
    private bool _isOn;

    [RelayCommand]
    private void Choose() => _choose(this);
}

/// <summary>
/// The list and the article of the News screen: every entry, the chips that narrow it, and the one
/// being read.
/// </summary>
public partial class NewsViewModel
{
    /// <summary>The width of one tab, which the indicator under them moves by.</summary>
    internal const double TabWidth = 130;

    private IReadOnlyList<NewsEntry> _entries = [];
    private NewsCategory? _category;
    private string? _selectedKey;

    /// <summary>The user's servers now, to mark the entries that are for them. A seam: the window sets it.</summary>
    internal Func<IReadOnlyList<ServerFact>> ServersNow { get; set; } = () => [];

    /// <summary>The notices that pass the chips, in order.</summary>
    public ObservableCollection<NewsEntryViewModel> NoticeEntries { get; } = new();

    /// <summary>The articles and releases that pass the chips, newest first.</summary>
    public ObservableCollection<NewsEntryViewModel> ReleaseEntries { get; } = new();

    private IEnumerable<NewsEntryViewModel> Shown => NoticeEntries.Concat(ReleaseEntries);

    public bool HasNoticeEntries => NoticeEntries.Count > 0;
    public bool HasReleaseEntries => ReleaseEntries.Count > 0;

    /// <summary>The chips: "All" and the four categories, then "For me".</summary>
    public IReadOnlyList<NewsFilterChipViewModel> Chips { get; }

    /// <summary>The entry being read; null when the chips leave nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(ShowTabs), nameof(IsSummaryTab), nameof(IsTechnicalTab))]
    private NewsEntryViewModel? _selected;

    /// <summary>Whether the row of chips is unfolded under the title.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FiltersHeight), nameof(FiltersOpacity))]
    private bool _filtersOpen;

    /// <summary>0 for the summary, 1 for the technical tab.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSummaryTab), nameof(IsTechnicalTab), nameof(TabIndicatorX))]
    private int _tab;

    /// <summary>The row of chips is as tall as its content when open, and nothing when closed: it unfolds with an animation.</summary>
    public double FiltersHeight => FiltersOpen ? 36 : 0;

    public double FiltersOpacity => FiltersOpen ? 1 : 0;

    public bool HasSelection => Selected is not null;
    public bool ShowTabs => Selected?.HasTechnical == true;
    public bool IsSummaryTab => !ShowTabs || Tab == 0;
    public bool IsTechnicalTab => ShowTabs && Tab == 1;
    public double TabIndicatorX => Tab * TabWidth;

    /// <summary>Nothing passes the chips.</summary>
    public bool NothingMatches => !Shown.Any() && _entries.Count > 0;

    /// <summary>How many chips are active: the badge of the "Filter" button.</summary>
    public int ActiveFilters => (_category is null ? 0 : 1) + (Chips.Any(c => c.IsForYou && c.IsOn) ? 1 : 0);

    public bool HasActiveFilters => ActiveFilters > 0;

    private bool OnlyForYou => Chips.Any(c => c.IsForYou && c.IsOn);

    [RelayCommand]
    private void ToggleFilters() => FiltersOpen = !FiltersOpen;

    [RelayCommand]
    private void ShowSummary() => Tab = 0;

    [RelayCommand]
    private void ShowTechnical() => Tab = 1;

    /// <summary>Selects an entry to read; the tab goes back to the summary.</summary>
    [RelayCommand]
    private void Select(NewsEntryViewModel? entry)
    {
        if (entry is null) return;
        Tab = 0;
        if (Selected is { } previous) previous.IsSelected = false;
        Selected = entry;
        entry.IsSelected = true;
        entry.ShowDot = false;
        _selectedKey = entry.Key;
    }

    private void ChooseChip(NewsFilterChipViewModel chip)
    {
        if (chip.IsForYou)
            chip.IsOn = !chip.IsOn;
        else
        {
            _category = chip.Category;
            foreach (var other in Chips.Where(c => !c.IsForYou)) other.IsOn = other.Category == chip.Category;
        }
        ApplyFilters();
    }

    private IReadOnlyList<NewsFilterChipViewModel> MakeChips()
    {
        var chips = new List<NewsFilterChipViewModel>
        {
            new(null, "News_FilterAll", false, ChooseChip) { IsOn = true },
            new(NewsCategory.Release, "News_FilterReleases", false, ChooseChip),
            new(NewsCategory.Fix, "News_FilterFixes", false, ChooseChip),
            new(NewsCategory.Security, "News_FilterSecurity", false, ChooseChip),
            new(NewsCategory.Notice, "News_FilterNotices", false, ChooseChip),
            new(null, "News_FilterMine", true, ChooseChip),
        };
        return chips;
    }

    /// <summary>Works the list out again from what the board holds, keeping the entry being read if it is still there.</summary>
    private void RebuildEntries()
    {
        _entries = NewsEntries.Build(_board.Versions, _board.Notices, ServersNow());
        ApplyFilters();
    }

    private void ApplyFilters()
    {
        var shown = _entries.Where(e => NewsEntries.Passes(e, _category, OnlyForYou)).ToList();

        NoticeEntries.Clear();
        ReleaseEntries.Clear();
        foreach (var entry in shown)
        {
            // A notice is marked while unread (or for the visit); a version while it is new.
            var marked = entry.Notice is { } n ? n.Unread || _visitMarks.Contains(n.Key) : entry.IsFresh;
            var viewModel = new NewsEntryViewModel(entry, marked, OpenLink);
            (entry.Notice is null ? ReleaseEntries : NoticeEntries).Add(viewModel);
        }

        var keep = Shown.FirstOrDefault(e => e.Key == _selectedKey) ?? Shown.FirstOrDefault();
        Selected = keep;
        if (keep is not null) keep.IsSelected = true;
        _selectedKey = keep?.Key;
        if (Selected?.HasTechnical != true) Tab = 0;

        OnPropertyChanged(nameof(HasNoticeEntries));
        OnPropertyChanged(nameof(HasReleaseEntries));
        OnPropertyChanged(nameof(NothingMatches));
        OnPropertyChanged(nameof(ActiveFilters));
        OnPropertyChanged(nameof(HasActiveFilters));
    }
}
