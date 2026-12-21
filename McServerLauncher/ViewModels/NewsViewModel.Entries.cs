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
    internal const double TabWidth = 160;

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

    /// <summary>
    /// How many notices the list shows before "See N more": the versions must always show under them,
    /// however many notices there are at once.
    /// </summary>
    internal const int NoticesShown = 3;

    private bool _noticesExpanded;

    /// <summary>
    /// The rows read on this run: their mark does not come back when the list is built again (the
    /// section left and opened, a filter changed). Not saved: what is read for good is in the state.
    /// </summary>
    private readonly HashSet<string> _readRows = new(StringComparer.Ordinal);
    private int _noticeCount;

    private int _unreadNotices;
    private int _unreadReleases;

    /// <summary>
    /// The notices still unread, folded ones included: the number beside the heading. Only what is
    /// unread, so it goes back to nothing instead of growing with every release.
    /// </summary>
    public int NoticeCount => _unreadNotices;

    /// <summary>The versions still unread: the number beside their heading.</summary>
    public int ReleaseCount => _unreadReleases;

    public bool HasUnreadNotices => _unreadNotices > 0;
    public bool HasUnreadReleases => _unreadReleases > 0;

    private List<NewsEntryViewModel> _allNotices = [];

    /// <summary>Counts the marks again and tells the headings.</summary>
    private void CountUnread()
    {
        _unreadNotices = _allNotices.Count(e => e.ShowDot);
        _unreadReleases = ReleaseEntries.Count(e => e.ShowDot);
        OnPropertyChanged(nameof(NoticeCount));
        OnPropertyChanged(nameof(ReleaseCount));
        OnPropertyChanged(nameof(HasUnreadNotices));
        OnPropertyChanged(nameof(HasUnreadReleases));
    }

    /// <summary>There are more notices than the list shows folded, and the chips have not left only notices.</summary>
    public bool HasMoreNotices => _noticeCount > NoticesShown && _category != NewsCategory.Notice;

    public string MoreNoticesText => _noticesExpanded
        ? Localizer.Get("News_FewerNotices")
        : Localizer.Format("News_MoreNoticesFmt", _noticeCount - NoticesShown);

    /// <summary>Unfolds the notices the list keeps folded, or folds them again.</summary>
    [RelayCommand]
    private void ToggleNotices()
    {
        _noticesExpanded = !_noticesExpanded;
        // Folding away the notice being read would only unfold the list again to keep it in sight: the
        // reader asked to fold, so the first notice is read instead.
        if (!_noticesExpanded && Selected is { IsNotice: true } selected
            && NoticeEntries.IndexOf(selected) >= NoticesShown)
            _selectedKey = NoticeEntries[0].Key;
        ApplyFilters();
    }

    /// <summary>The chips: "All" and the four categories, then "For me".</summary>
    public IReadOnlyList<NewsFilterChipViewModel> Chips { get; }

    /// <summary>The entry being read; null when the chips leave nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(ShowTabs), nameof(IsSummaryTab), nameof(IsTechnicalTab))]
    private NewsEntryViewModel? _selected;

    /// <summary>Whether the row of chips is unfolded under the title.</summary>
    [ObservableProperty]
    private bool _filtersOpen;

    /// <summary>0 for the summary, 1 for the technical tab.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSummaryTab), nameof(IsTechnicalTab), nameof(TabIndicatorX))]
    private int _tab;

    /// <summary>The row of chips is as tall as its content when open, and nothing when closed: it unfolds with an animation.</summary>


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
        _readRows.Add(entry.Key);
        _selectedKey = entry.Key;
        CountUnread();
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
        _noticesExpanded = false;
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
    /// <remarks>
    /// The board is worked out again on every look at the file, every time the window comes back and
    /// every time the section opens, and almost always it is what it was. Building the list anew then
    /// threw away every row and drew it again, and put back the one being read; now a list that would
    /// come out the same, with the same rows marked, is left as it is.
    /// </remarks>
    private void RebuildEntries()
    {
        var entries = NewsEntries.Build(_board.Versions, _board.Notices, ServersNow());
        var marks = MarkedKeys(entries);
        if (_built && marks.SetEquals(_builtMarks) && SameEntries(_entries, entries)) return;

        _entries = entries;
        _builtMarks = marks;
        _built = true;
        ApplyFilters();
    }

    /// <summary>Whether the list has been built at least once.</summary>
    private bool _built;

    /// <summary>The entries marked the last time the list was built.</summary>
    private HashSet<string> _builtMarks = [];

    /// <summary>How many times the rows were built; for a test.</summary>
    internal int RowBuilds { get; private set; }

    private HashSet<string> MarkedKeys(IReadOnlyList<NewsEntry> entries) =>
        entries.Where(e => e.Notice is { } n ? n.Unread || _visitMarks.Contains(n.Key) : e.IsFresh)
            .Select(e => e.Key)
            .ToHashSet();

    /// <summary>
    /// Whether two lists would draw the same rows: same entries, same text, same servers named.
    /// </summary>
    internal static bool SameEntries(IReadOnlyList<NewsEntry> a, IReadOnlyList<NewsEntry> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            var (x, y) = (a[i], b[i]);
            if (x.Key != y.Key || x.Tag != y.Tag || x.Release != y.Release || !Equals(x.Notice, y.Notice)
                || x.Notes.Count != y.Notes.Count)
                return false;
            // Note by note: the same total of servers named could hide one moving to another note.
            for (var n = 0; n < x.Notes.Count; n++)
                if (!ReferenceEquals(x.Notes[n].Note, y.Notes[n].Note) && !Equals(x.Notes[n].Note, y.Notes[n].Note)
                    || !x.Notes[n].Affected.SequenceEqual(y.Notes[n].Affected))
                    return false;
        }
        return true;
    }

    private void ApplyFilters()
    {
        RowBuilds++;
        var shown = _entries.Where(e => NewsEntries.Passes(e, _category, OnlyForYou)).ToList();

        var notices = new List<NewsEntryViewModel>();
        var releases = new List<NewsEntryViewModel>();
        foreach (var entry in shown)
        {
            // A notice is marked while unread (or for the visit); a version while it is new.
            var marked = (entry.Notice is { } n ? n.Unread || _visitMarks.Contains(n.Key) : entry.IsFresh)
                && !_readRows.Contains(entry.Key);
            var viewModel = new NewsEntryViewModel(entry, marked, OpenLink);
            (entry.Notice is null ? releases : notices).Add(viewModel);
        }

        _noticeCount = notices.Count;
        _allNotices = notices;
        // The one being read is never folded away: the list unfolds to keep it in sight.
        if (HasMoreNotices && notices.Skip(NoticesShown).Any(e => e.Key == _selectedKey)) _noticesExpanded = true;
        var folded = HasMoreNotices && !_noticesExpanded;

        NoticeEntries.Clear();
        ReleaseEntries.Clear();
        foreach (var notice in folded ? notices.Take(NoticesShown) : notices) NoticeEntries.Add(notice);
        foreach (var release in releases) ReleaseEntries.Add(release);

        var keep = Shown.FirstOrDefault(e => e.Key == _selectedKey) ?? Shown.FirstOrDefault();
        Selected = keep;
        if (keep is not null)
        {
            // The one open on the right is being read, whether the reader clicked it or it opened first.
            keep.IsSelected = true;
            keep.ShowDot = false;
            _readRows.Add(keep.Key);
        }
        _selectedKey = keep?.Key;
        if (Selected?.HasTechnical != true) Tab = 0;

        OnPropertyChanged(nameof(HasNoticeEntries));
        OnPropertyChanged(nameof(HasReleaseEntries));
        CountUnread();
        OnPropertyChanged(nameof(HasMoreNotices));
        OnPropertyChanged(nameof(MoreNoticesText));
        OnPropertyChanged(nameof(NothingMatches));
        OnPropertyChanged(nameof(ActiveFilters));
        OnPropertyChanged(nameof(HasActiveFilters));
    }
}
