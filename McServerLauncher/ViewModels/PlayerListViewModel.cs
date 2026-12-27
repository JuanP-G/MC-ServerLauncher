using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Imaging;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>Which players the list shows.</summary>
public enum PlayerFilter { All, Online, Ops, Banned, Visitors }

/// <summary>
/// The Players tab's list: everybody the server knows, once each, with what they are and what can be
/// done to them. Shown as rows or as cards, which is only how it is drawn.
/// </summary>
/// <remarks>
/// The same person used to be in up to four lists (connected, everyone, operators, banned), each with
/// some of the buttons. What the lists were is now a filter over this one.
/// </remarks>
public sealed partial class PlayerListViewModel : ObservableObject
{
    /// <summary>How many are drawn at first and how many more each time: a server can know two thousand.</summary>
    internal const int PageSize = 30;

    /// <summary>How long requests to rebuild the list are gathered before one of them is obeyed.</summary>
    private static readonly TimeSpan CoalesceWindow = TimeSpan.FromMilliseconds(250);

    /// <summary>How long a face that did not come is left alone before it is asked for again.</summary>
    private static readonly TimeSpan HeadRetry = TimeSpan.FromMinutes(5);

    private readonly ServerPlayersViewModel _players;
    private readonly PlayerRowHost _rowHost;
    private readonly Func<string, Task<Bitmap?>> _head;
    private readonly Dictionary<string, PlayerRowViewModel> _byName = new(StringComparer.OrdinalIgnoreCase);

    private PlayerRowViewModel? _asking;
    private bool _rowsWaiting;
    private bool _hasLoadedOnce;
    private int _shown = PageSize;
    private DispatcherTimer? _coalescer;

    internal PlayerListViewModel(ServerPlayersViewModel players, Func<string, Task<Bitmap?>>? head = null)
    {
        _players = players;
        // An Xbox name can also be the name of somebody on Java, and theirs is the face that would come.
        _head = head ?? (players.IsBedrock ? _ => Task.FromResult<Bitmap?>(null) : PlayerHeads.GetAsync);
        _rowHost = new PlayerRowHost(
            ToggleOp: row => row.IsOp ? players.Admin.DeopAsync(row.Name) : players.Admin.OpAsync(row.Name),
            Kick: row => players.Admin.KickAsync(row.Name),
            Ban: Ban,
            Unban: row => players.Admin.PardonAsync(row.Name),
            AskBan: AskBan,
            CloseBan: CloseBan,
            SetPermission: (row, permission) => players.SetPermissionAsync(row.Name, permission));
        // Whoever comes, goes or is dropped because the server stopped. Both live as long as the server.
        players.ConnectedPlayers.CollectionChanged += (_, _) => RequestRefresh();
    }

    /// <summary>Raised when the user changes how the list is drawn, for whoever keeps the choice.</summary>
    internal event Action<bool>? GridChosen;

    /// <summary>What the question about banning an operator starts with: what was answered last.</summary>
    /// <remarks>Kept instead of being a setting of its own: whoever always answers the same, answers once.</remarks>
    internal bool BanTakesOpAway { get; set; }

    /// <summary>Raised when that answer changes, for whoever keeps it.</summary>
    internal event Action<bool>? BanTakesOpAwayChosen;

    /// <summary>The players on screen.</summary>
    public ObservableCollection<PlayerRowViewModel> Rows { get; } = new();

    /// <summary>The players on the whitelist, in its own order: the same rows, so with their faces.</summary>
    public BulkObservableCollection<PlayerRowViewModel> Whitelisted { get; } = new();

    [ObservableProperty] private string _search = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAll), nameof(IsOnline), nameof(IsOps), nameof(IsBanned), nameof(IsVisitors))]
    private PlayerFilter _filter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsList), nameof(RowsAsList), nameof(RowsAsCards))]
    private bool _isGrid;

    [ObservableProperty] private string _allText = "";
    [ObservableProperty] private string _onlineText = "";
    [ObservableProperty] private string _opsText = "";
    [ObservableProperty] private string _bannedText = "";
    [ObservableProperty] private string _visitorsText = "";
    [ObservableProperty] private bool _hasMore;
    [ObservableProperty] private bool _isEmpty;

    /// <summary>What an empty list says: that nobody has been here, or that nobody matches.</summary>
    [ObservableProperty] private string _emptyText = "";

    public bool IsAll => Filter == PlayerFilter.All;
    public bool IsOnline => Filter == PlayerFilter.Online;
    public bool IsOps => Filter == PlayerFilter.Ops;
    public bool IsBanned => Filter == PlayerFilter.Banned;
    public bool IsVisitors => Filter == PlayerFilter.Visitors;
    public bool IsList => !IsGrid;

    /// <summary>The players, for the view that draws them as rows; nothing while it is the other's turn.</summary>
    /// <remarks>A hidden view given the players would still build a control for each on every change.</remarks>
    public ObservableCollection<PlayerRowViewModel>? RowsAsList => IsGrid ? null : Rows;

    /// <summary>The same, for the view that draws them as cards.</summary>
    public ObservableCollection<PlayerRowViewModel>? RowsAsCards => IsGrid ? Rows : null;

    // From the top each time, and no longer about to ban somebody who may not be in sight.

    /// <remarks>Gathered like any other request: a name typed at speed is one search, not one per letter.</remarks>
    partial void OnSearchChanged(string value)
    {
        _shown = PageSize;
        CloseBan();
        RequestRefresh();
    }

    partial void OnFilterChanged(PlayerFilter value)
    {
        _shown = PageSize;
        CloseBan();
        if (_hasLoadedOnce) ShowRows();
    }

    [RelayCommand] private void ShowAll() => Filter = PlayerFilter.All;
    [RelayCommand] private void ShowOnline() => Filter = PlayerFilter.Online;
    [RelayCommand] private void ShowOps() => Filter = PlayerFilter.Ops;
    [RelayCommand] private void ShowBanned() => Filter = PlayerFilter.Banned;
    [RelayCommand] private void ShowVisitors() => Filter = PlayerFilter.Visitors;

    [RelayCommand]
    private void ShowMore()
    {
        _shown += PageSize;
        CloseBan();
        ShowRows();
    }

    [RelayCommand] private void ShowAsList() => ChooseGrid(false);
    [RelayCommand] private void ShowAsGrid() => ChooseGrid(true);

    private void ChooseGrid(bool grid)
    {
        if (IsGrid == grid) return;
        IsGrid = grid;
        GridChosen?.Invoke(grid);
    }

    /// <summary>
    /// Builds the list the first time the Players tab is actually shown.
    /// </summary>
    /// <remarks>
    /// Until then nothing here is rebuilt, however much the server talks. Every running server used
    /// to rebuild its whole list on every join and every leave, selected or not, visible or not —
    /// a copy of every record, a sort, and a notification per row, for a tab that in most sessions
    /// is never opened at all.
    /// </remarks>
    public void EnsureLoaded()
    {
        if (_hasLoadedOnce) return;
        _hasLoadedOnce = true;
        Refresh();
    }

    /// <summary>
    /// Asks for a rebuild: soon, once, and only if there is a list on screen to be wrong.
    /// </summary>
    /// <remarks>
    /// Ten players joining at once is one rebuild, not ten. If the tab has never been opened there
    /// is nothing to rebuild: <see cref="EnsureLoaded"/> reads the current state when it is.
    /// </remarks>
    public void RequestRefresh()
    {
        if (!_hasLoadedOnce) return;

        _coalescer ??= CreateCoalescer();
        if (_coalescer.IsEnabled) return;
        _coalescer.Start();
    }

    private DispatcherTimer CreateCoalescer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.UIThread) { Interval = CoalesceWindow };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Refresh();
        };
        return timer;
    }

    /// <summary>Stops the pending rebuild, if any. Mirrors nothing else: there is nothing to start.</summary>
    public void Shutdown() => _coalescer?.Stop();

    /// <summary>
    /// Brings the list up to date: everyone in the history, everyone the server itself remembers
    /// (usercache.json), the names on its lists, who may never have joined, and whoever is on right now. Connected first, then by last seen.
    /// </summary>
    public void Refresh()
    {
        var now = DateTime.UtcNow;
        var online = _players.ConnectedPlayers.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ops = _players.OpPlayers.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var banned = _players.Bans.ToDictionary(b => b.Name, StringComparer.OrdinalIgnoreCase);

        var seen = new Dictionary<string, DateTime?>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in _players.History.Records()) seen[record.Name] = record.LastSeen;
        foreach (var name in _players.KnownPlayers.Concat(ops).Concat(banned.Keys)
                     .Concat(_players.WhitelistPlayers).Concat(online))
            seen.TryAdd(name, null);

        foreach (var gone in _byName.Keys.Where(name => !seen.ContainsKey(name)).ToList()) _byName.Remove(gone);
        foreach (var (name, lastSeen) in seen)
        {
            if (!_byName.TryGetValue(name, out var row)) _byName[name] = row = new PlayerRowViewModel(name, _rowHost);
            row.Update(online.Contains(name), ops.Contains(name), banned.GetValueOrDefault(name), lastSeen, now,
                _players.StandingOf(name));
        }

        // The numbers are of everybody, whatever is being searched for.
        AllText = Count("Players_FilterAll", _byName.Count);
        OnlineText = Count("Players_FilterOnline", online.Count);
        // Counted from the rows: on a Bedrock server there is no list of names to count.
        OpsText = Count("Players_Ops", _byName.Values.Count(r => r.IsOp));
        VisitorsText = Count("Players_Visitors", _byName.Values.Count(r => r.IsVisitor));
        BannedText = Count("Players_Banned", banned.Count);

        var whitelisted = _players.WhitelistPlayers.Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => _byName[name]).ToList();
        if (!whitelisted.SequenceEqual(Whitelisted)) Whitelisted.ReplaceAll(whitelisted);
        // As many faces as a page of the list: past that, a private server's initials will do.
        foreach (var row in whitelisted.Take(PageSize)) _ = LoadHeadAsync(row);

        ShowRows();
    }

    private static string Count(string key, int count) => $"{Localizer.Get(key)} ({count})";

    /// <summary>The row of a player, for the profile: the same one, so both say the same.</summary>
    internal PlayerRowViewModel? Find(string name) => _byName.GetValueOrDefault(name);

    /// <summary>The row of somebody pressed outside this tab, which may not have been opened yet nor have heard of them.</summary>
    internal PlayerRowViewModel? RowOf(string name)
    {
        EnsureLoaded();
        if (Find(name) is null) Refresh();
        return Find(name);
    }

    private void ShowRows()
    {
        // Replacing the rows takes the box the reason is being written in away from under the user.
        // What each row says is already right; who is in the list, and where, waits for the answer.
        if (_asking is not null)
        {
            _rowsWaiting = true;
            return;
        }
        _rowsWaiting = false;

        var search = Search.Trim();
        var matching = _byName.Values
            .Where(r => Filter switch
            {
                PlayerFilter.Online => r.IsOnline,
                PlayerFilter.Ops => r.IsOp,
                PlayerFilter.Banned => r.IsBanned,
                PlayerFilter.Visitors => r.IsVisitor,
                _ => true
            })
            .Where(r => search.Length == 0 || r.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(r => r.IsOnline)
            .ThenByDescending(r => r.LastSeenUtc ?? DateTime.MinValue)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var rows = matching.Take(_shown).ToList();
        HasMore = matching.Count > rows.Count;
        IsEmpty = rows.Count == 0;
        EmptyText = Localizer.Get(_byName.Count == 0 ? "Players_NobodyYet" : "Players_NobodyMatches");
        BringRowsTo(rows);
        foreach (var row in rows) _ = LoadHeadAsync(row);
    }

    /// <summary>Turns what is on screen into <paramref name="rows"/>, touching only what differs.</summary>
    /// <remarks>
    /// A row is a dozen controls, and building all of them again is a stutter that can be felt. Somebody
    /// joining moves one; a letter more in the search takes some away.
    /// </remarks>
    private void BringRowsTo(List<PlayerRowViewModel> rows)
    {
        var wanted = rows.ToHashSet();
        for (var i = Rows.Count - 1; i >= 0; i--)
            if (!wanted.Contains(Rows[i])) Rows.RemoveAt(i);

        for (var i = 0; i < rows.Count; i++)
        {
            if (i < Rows.Count && ReferenceEquals(Rows[i], rows[i])) continue;
            var from = Rows.IndexOf(rows[i]);
            if (from < 0) Rows.Insert(i, rows[i]);
            else Rows.Move(from, i);
        }
    }

    /// <summary>Fetches the face of a player on screen, once.</summary>
    private async Task LoadHeadAsync(PlayerRowViewModel row)
    {
        var now = DateTime.UtcNow;
        if (row.Head is not null || row.HeadAskedUtc is { } asked && now - asked < HeadRetry) return;
        row.HeadAskedUtc = now;
        try
        {
            if (await _head(row.Name) is { } face) UiThread.Run(() => row.Head = face);
        }
        catch (Exception ex)
        {
            Safe.Note("Players", "a player's face could not be fetched", ex);
        }
    }

    private void AskBan(PlayerRowViewModel row)
    {
        CloseBan();
        _asking = row;
        row.BanReason = "";
        row.TakesOpAway = BanTakesOpAway;
        row.IsAskingBan = true;
    }

    private Task Ban(PlayerRowViewModel row, string reason)
    {
        // Of somebody who is not an operator nothing was asked, so there is no answer to keep.
        if (row.IsOp && row.TakesOpAway != BanTakesOpAway)
        {
            BanTakesOpAway = row.TakesOpAway;
            BanTakesOpAwayChosen?.Invoke(row.TakesOpAway);
        }
        return _players.Admin.BanAsync(row.Name, reason, takeOpAway: row.IsOp && row.TakesOpAway);
    }

    /// <summary>Closes the question about banning somebody, wherever it is open.</summary>
    internal void CloseBan()
    {
        if (_asking is not { } row) return;
        _asking = null;
        row.IsAskingBan = false;
        if (_rowsWaiting) ShowRows();
    }
}
