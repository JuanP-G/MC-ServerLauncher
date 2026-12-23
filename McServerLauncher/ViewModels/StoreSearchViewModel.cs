using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models.Store;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>
/// The store side of a server's Mods tab: what is typed and picked (words, order, side, categories)
/// and the page of results it gives.
/// </summary>
public sealed partial class StoreSearchViewModel : ObservableObject
{
    private readonly ServerModsViewModel _parent;

    /// <summary>
    /// Asks the store for pages and keeps track of which search counts; see <see cref="StoreBrowser"/>.
    /// </summary>
    private readonly StoreBrowser _browser;

    internal StoreSearchViewModel(ServerModsViewModel parent, StoreBrowser browser)
    {
        _parent = parent;
        _browser = browser;
        BuildTags();
        RebuildActiveFilters();
    }

    // --- Marketplace State ---

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private bool _isSearching;

    [ObservableProperty]
    private string _searchStatus = string.Empty;

    // --- Which side of the game the results run on ---

    /// <summary>
    /// The three ways to cut the browser by where a project runs: everything, what can run on the
    /// server, and the client-only mods that go in the players' pack.
    /// </summary>
    public IReadOnlyList<string> SideOptions { get; } = new[]
    {
        Localizer.Get("Side_All"),
        Localizer.Get("Side_Server"),
        Localizer.Get("Side_ClientOnly"),
    };

    /// <summary>Index into <see cref="SideOptions"/>. Everything by default: nothing is hidden.</summary>
    [ObservableProperty]
    private int _selectedSideIndex;

    private StoreSideFilter SideFilter => _parent.IsPluginBased ? StoreSideFilter.ServerSide
        : SelectedSideIndex switch
        {
            1 => StoreSideFilter.ServerSide,
            2 => StoreSideFilter.ClientOnly,
            _ => StoreSideFilter.All
        };

    partial void OnSelectedSideIndexChanged(int value)
    {
        RebuildActiveFilters();
        if (_hasLoadedOnce) _ = LoadPageAsync(append: false, CancellationToken.None);
    }

    /// <summary>Sort options shown in the UI. Index 0 = relevance, 1 = downloads.</summary>
    public IReadOnlyList<string> SortOptions { get; } = new[]
    {
        Localizer.Get("Sort_Relevance"),
        Localizer.Get("Sort_Downloads"),
    };

    [ObservableProperty]
    private int _selectedSortIndex;

    [ObservableProperty]
    private bool _canLoadMore;

    private bool _hasLoadedOnce;

    /// <summary>
    /// The results, flat. Replaced in one go rather than emptied and refilled: a list that sits
    /// empty across a network round trip makes the whole panel blink out and back.
    /// </summary>
    public BulkObservableCollection<ModrinthProjectViewModel> SearchResults { get; } = new();

    // --- Browsing by category ---

    /// <summary>
    /// The category chips, built from the tag catalogue and filtered to what makes sense for this
    /// kind of server. Tags that map to a Modrinth facet filter exactly; the rest fall back to a
    /// search term.
    /// </summary>
    /// <remarks>
    /// Rebuilt, not fixed at construction: converting a server between the two families changes
    /// which catalogue it browses, and a Paper server offering "Adventure &amp; RPG" because it used
    /// to be Fabric would search for something Modrinth has no plugins under.
    /// </remarks>
    public IReadOnlyList<StoreTagViewModel> BrowseTags { get; private set; }

    /// <summary>
    /// Categories Modrinth can filter on exactly. These stack: each adds its own facet group, and
    /// Modrinth ANDs the groups.
    /// </summary>
    public IReadOnlyList<StoreTagViewModel> FacetTags { get; private set; }

    /// <summary>
    /// Categories Modrinth has no facet for, which can only contribute words to the query. Picking
    /// a second one would blur the search instead of narrowing it, so they behave as a radio group.
    /// </summary>
    public IReadOnlyList<StoreTagViewModel> QueryTags { get; private set; }

    /// <summary>The family the chips above were built for, so a conversion knows to rebuild them.</summary>
    private bool _tagsAreForPlugins;

    /// <summary>
    /// The categories currently filtering the browse, in the order the user picked them. Shown as
    /// removable chips, so a filter can never be selected but scrolled out of sight.
    /// </summary>
    public ObservableCollection<StoreTagViewModel> SelectedTags { get; } = new();

    public bool HasSelectedTags => SelectedTags.Count > 0;

    /// <summary>
    /// Everything narrowing the results right now, as one row of chips: the server's own loader and
    /// Minecraft version (always on, not removable) followed by the categories the user picked.
    /// Putting them together answers "why am I seeing these results?" in one glance.
    /// </summary>
    public ObservableCollection<ActiveFilterViewModel> ActiveFilters { get; } = new();

    internal void RebuildActiveFilters()
    {
        ActiveFilters.Clear();
        ActiveFilters.Add(new ActiveFilterViewModel(_parent.FilterTypeText, _parent.FilterTypeBrush,
            _parent.FilterTip));
        ActiveFilters.Add(new ActiveFilterViewModel(_parent.FilterVersionText, VersionChipBrush,
            _parent.FilterTip));
        // Only when it narrows the results: "everything" is the absence of a filter, not a chip.
        if (_parent.ShowsSideFilter && SelectedSideIndex > 0)
            ActiveFilters.Add(new ActiveFilterViewModel(SideOptions[SelectedSideIndex], VersionChipBrush,
                SideOptions[SelectedSideIndex]));
        foreach (var tag in SelectedTags)
            ActiveFilters.Add(new ActiveFilterViewModel(tag));
    }

    private static readonly IBrush VersionChipBrush = new ImmutableSolidColorBrush(Color.Parse("#40FFFFFF"));

    /// <summary>
    /// Adds or removes a category from the filter.
    /// <para>
    /// Tags backed by a Modrinth facet stack: each one adds its own facet group, and groups are
    /// ANDed, so picking two means "both", the same as Modrinth's own site. Tags with no facet
    /// only have search words to offer, and concatenating several of those blurs the query instead
    /// of narrowing it — so those behave like a radio button among themselves.
    /// </para>
    /// </summary>
    [RelayCommand]
    private void ToggleTag(StoreTagViewModel? tag)
    {
        if (tag is null) return;

        if (SelectedTags.Contains(tag))
        {
            SelectedTags.Remove(tag);
        }
        else
        {
            if (tag.Definition.Facets.Count == 0)
                foreach (var other in SelectedTags.Where(t => t.Definition.Facets.Count == 0).ToList())
                    SelectedTags.Remove(other);
            SelectedTags.Add(tag);
        }

        OnSelectionChanged();
    }

    /// <summary>Removes one category from the filter (the ✕ on its chip).</summary>
    [RelayCommand]
    private void RemoveTag(StoreTagViewModel? tag)
    {
        if (tag is null || !SelectedTags.Remove(tag)) return;
        OnSelectionChanged();
    }

    [RelayCommand(CanExecute = nameof(HasSelectedTags))]
    private void ClearFilters()
    {
        if (SelectedTags.Count == 0) return;
        SelectedTags.Clear();
        OnSelectionChanged();
    }

    private void OnSelectionChanged()
    {
        foreach (var chip in BrowseTags) chip.IsActive = SelectedTags.Contains(chip);
        OnPropertyChanged(nameof(HasSelectedTags));
        ClearFiltersCommand.NotifyCanExecuteChanged();
        RebuildActiveFilters();
        _ = LoadPageAsync(append: false, CancellationToken.None);
    }

    /// <summary>Builds the category chips for the family this server currently belongs to.</summary>
    [MemberNotNull(nameof(BrowseTags), nameof(FacetTags), nameof(QueryTags))]
    private void BuildTags()
    {
        _tagsAreForPlugins = _parent.IsPluginBased;
        BrowseTags = StoreTagService.Shared.BrowseTags(_parent.ProjectTypeName)
            .Select(t => new StoreTagViewModel(t))
            .ToList();
        // The two halves behave differently when several are picked, so the panel shows them apart.
        FacetTags = BrowseTags.Where(t => t.Definition.Facets.Count > 0).ToList();
        QueryTags = BrowseTags.Where(t => t.Definition.Facets.Count == 0).ToList();
    }

    /// <summary>
    /// Rebuilds the chips when the server moved between mods and plugins. Picks are dropped: they
    /// belong to the other catalogue.
    /// </summary>
    /// <remarks>
    /// The check says whether the family did change: rebuilding for a Paper-to-Purpur move would
    /// drop the user's chosen categories for nothing.
    /// </remarks>
    internal void RebuildTagsIfTheFamilyChanged()
    {
        if (_tagsAreForPlugins == _parent.IsPluginBased) return;

        SelectedTags.Clear();
        BuildTags();
        OnPropertyChanged(nameof(BrowseTags));
        OnPropertyChanged(nameof(FacetTags));
        OnPropertyChanged(nameof(QueryTags));
        OnPropertyChanged(nameof(HasSelectedTags));
        ClearFiltersCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Loads the first page, unless one was asked for already.</summary>
    internal void LoadFirstPage()
    {
        if (_hasLoadedOnce) return;
        _ = LoadPageAsync(append: false, CancellationToken.None);
    }

    /// <summary>Asks again, when there is a page on screen to replace.</summary>
    internal void Reload()
    {
        if (_hasLoadedOnce) _ = LoadPageAsync(append: false, CancellationToken.None);
    }

    internal void CancelPending() => _browser.CancelPending();

    [RelayCommand]
    private Task Search(CancellationToken ct) => LoadPageAsync(append: false, ct);

    [RelayCommand(CanExecute = nameof(CanLoadMore))]
    private Task LoadMore(CancellationToken ct) => LoadPageAsync(append: true, ct);

    partial void OnSelectedSortIndexChanged(int value)
    {
        if (_hasLoadedOnce) _ = LoadPageAsync(append: false, CancellationToken.None);
    }

    partial void OnCanLoadMoreChanged(bool value) => LoadMoreCommand.NotifyCanExecuteChanged();

    /// <summary>
    /// Loads a page of results for the current loader+version+query+sort. When <paramref name="append"/>
    /// is false the list is reset (new search/sort); when true the next page is appended.
    /// With an empty query Modrinth returns the top mods, so the browser works without searching.
    /// </summary>
    private async Task LoadPageAsync(bool append, CancellationToken ct)
    {
        if (!_browser.CanSearch)
        {
            SearchStatus = Localizer.Get("Msg_ModBrowserNeedsLoader");
            SetResults(Array.Empty<ModrinthProjectViewModel>(), append: false);
            CanLoadMore = false;
            return;
        }

        IsSearching = true;
        _hasLoadedOnce = true;

        var result = await _browser.LoadAsync(SearchQuery, SelectedTags.Select(t => t.Definition).ToList(),
            SelectedSortIndex, SideFilter, append, ct);
        try
        {
            ShowSearchResult(result, append);
        }
        finally
        {
            // Only the search still in charge may clear the spinner.
            if (result.StillInCharge) IsSearching = false;
        }
    }

    /// <summary>Draws what a load found: the page, or the line that says why there is none.</summary>
    private void ShowSearchResult(StoreBrowser.LoadResult result, bool append)
    {
        switch (result.Kind)
        {
            case StoreBrowser.Kind.Page:
                var response = result.Response!;
                SetResults(response.Hits.Select(hit => new ModrinthProjectViewModel(hit, _parent)), append);
                _parent.RefreshInstallStates();
                CanLoadMore = response.Hits.Count > 0 && SearchResults.Count < response.TotalHits;
                SearchStatus = SearchResults.Count > 0
                    ? Localizer.Format("Msg_ModsFoundFmt", response.TotalHits)
                    : Localizer.Get("Msg_NoModsFound");
                break;

            case StoreBrowser.Kind.NoAnswer when !append:
                // Keep whatever was on screen: an empty panel says less than the old results plus
                // an explanation of why they didn't refresh.
                SearchStatus = Localizer.Get("Msg_NoModsFound");
                CanLoadMore = false;
                break;

            case StoreBrowser.Kind.Failed:
                SearchStatus = Localizer.Format("Msg_ModErrorFmt", result.Error);
                break;
        }
    }

    /// <summary>
    /// Puts a page of results on screen: appended for "load more", swapped in one operation for
    /// everything else.
    /// <para>
    /// The swap matters. Emptying the list and refilling it after the response arrives leaves the
    /// panel blank for the length of a network round trip, which reads as the view jumping. One
    /// replacement means the old results stay put until the new ones are ready.
    /// </para>
    /// <para>
    /// The two branches are also what drives the scroll position: a replacement raises a single
    /// Reset, which <c>ResetScrollBehavior</c> takes as "these are different results" and sends the
    /// list back to the top; appending raises Add, which leaves the user where they were reading.
    /// </para>
    /// </summary>
    private void SetResults(IEnumerable<ModrinthProjectViewModel> page, bool append)
    {
        if (append) foreach (var item in page) SearchResults.Add(item);
        else SearchResults.ReplaceAll(page);
    }

    partial void OnIsSearchingChanged(bool value) => _parent.NotifyBusy();
}
