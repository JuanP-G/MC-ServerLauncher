using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Imaging;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>A way of getting about and how far with it: a line, and a stretch of the bar over them.</summary>
public sealed class TravelRowViewModel(string label, long centimetres, IBrush colour, GameArt? art, string iconId, GameThing iconIs)
    : GameRowViewModel(label, PlayerFigures.Distance(centimetres), art, iconId, iconIs)
{
    public long Centimetres { get; } = centimetres;
    public IBrush Colour { get; } = colour;
}

/// <summary>
/// A player's profile: everything the app and the server know about them.
/// </summary>
/// <remarks>
/// <para>
/// What the app recorded (<see cref="Reload"/>) is read again when something about this player happens
/// while it is on screen. What the world keeps is read once, off the UI thread, when it opens: it walks
/// every block they have ever broken and, to say who is first, everybody else's too.
/// </para>
/// <para>
/// The game's names and pictures come after, and may take a download. Until then, and if they never
/// come, the names are made out of the ids and there are no pictures.
/// </para>
/// </remarks>
public sealed partial class PlayerDetailsViewModel : ObservableObject
{
    /// <summary>The calendar never shows more than half a year: past that its days are too small to tell apart.</summary>
    private const int MaxWeeks = 26;

    private readonly PlayerHistoryStore _store;
    private readonly string _serverFolder;
    private readonly string _gameVersion;
    private readonly Func<bool> _isOnlineNow;
    private readonly string? _uuidFromCache;
    private readonly Action<string> _onCleared;
    private readonly Action _close;

    private WorldFiles _world = new(null, [], null, null);
    private GameArt? _art;
    private IReadOnlyList<PlayerVisit> _visits = [];
    private int _worldLoading;

    /// <summary>What the world keeps about them.</summary>
    private sealed record WorldFiles(PlayerStats? Stats, IReadOnlyList<EarnedAdvancement> Advancements,
        PlayerState? State, PlayerStanding? Standing);

    /// <param name="row">The player as the list has them: what they are now, and what can be done to them.</param>
    /// <param name="store">Where their history is.</param>
    /// <param name="serverFolder">Where the server keeps its world.</param>
    /// <param name="gameVersion">The server's version of Minecraft, for the names and pictures of things.</param>
    /// <param name="isOnline">Whether they are on at this moment.</param>
    /// <param name="isWhitelisted">Whether they are on the whitelist.</param>
    /// <param name="uuidFromCache">The UUID the server remembers, for when the history has none.</param>
    /// <param name="onCleared">Their history has been forgotten.</param>
    /// <param name="close">Goes back to the list.</param>
    /// <param name="isBedrock">Whether it is a Bedrock server, whose world says nothing of its players that can be read.</param>
    public PlayerDetailsViewModel(PlayerRowViewModel row, PlayerHistoryStore store, string serverFolder,
        string gameVersion, Func<bool> isOnline, bool isWhitelisted, string? uuidFromCache,
        Action<string> onCleared, Action close, bool isBedrock = false)
    {
        Row = row;
        _store = store;
        _serverFolder = serverFolder;
        _gameVersion = gameVersion;
        _isOnlineNow = isOnline;
        IsWhitelisted = isWhitelisted;
        _uuidFromCache = uuidFromCache;
        _onCleared = onCleared;
        _close = close;
        HasWorldFiles = !isBedrock;

        Reload();
        // Java's statistics, names, pictures and skins: none of them is about somebody on Bedrock.
        if (!HasWorldFiles) return;
        ShowWorld();
        _ = LoadWorldAsync();
        _ = LoadArtAsync();
        _ = LoadBustAsync();
    }

    public PlayerRowViewModel Row { get; }
    public string Name => Row.Name;
    public bool IsWhitelisted { get; }

    /// <summary>What the badge of whoever is on the list of who may join says.</summary>
    public string AllowedText => Localizer.Get(HasWorldFiles ? "Players_Whitelist" : "Guests_Badge");

    /// <summary>Whether the world keeps files about its players that the app can read.</summary>
    public bool HasWorldFiles { get; }

    /// <summary>Whether there should be statistics and there are not, which is worth explaining.</summary>
    public bool LacksStats => HasWorldFiles && !HasStats;

    // --- Who they are ---

    [ObservableProperty] private Bitmap? _bust;
    [ObservableProperty] private string? _uuid;
    [ObservableProperty] private bool _isOnline;
    [ObservableProperty] private string _seenText = "";
    [ObservableProperty] private string _seenExactText = "";
    [ObservableProperty] private string _storyText = "";

    /// <summary>How they were at the last save of the world, a line per thing; empty when it is not known.</summary>
    [ObservableProperty] private IReadOnlyList<GameRowViewModel> _state = [];
    [ObservableProperty] private string _stateSavedText = "";

    // --- What they have done ---

    /// <summary>Whether the world has statistics of them. Without, three of the tabs say why they are empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LacksStats))]
    private bool _hasStats;

    [ObservableProperty] private bool _isFetchingArt;

    /// <summary>The five figures at the top, each with their place on the server.</summary>
    [ObservableProperty] private IReadOnlyList<GameRowViewModel> _figures = [];

    [ObservableProperty] private IReadOnlyList<PlayedDay> _days = [];
    [ObservableProperty] private IReadOnlyList<TimeSpan> _hours = [];
    [ObservableProperty] private string _daysHint = "";
    [ObservableProperty] private string _hoursHint = "";
    [ObservableProperty] private bool _hasVisits;

    [ObservableProperty] private IReadOnlyList<GameRowViewModel> _ores = [];
    [ObservableProperty] private string _oresHint = "";
    [ObservableProperty] private bool _hasOres;
    [ObservableProperty] private IReadOnlyList<GameRowViewModel> _damage = [];
    [ObservableProperty] private IReadOnlyList<TravelRowViewModel> _travel = [];

    public StatListViewModel Mined { get; } = new(Localizer.Get("PlayerDetails_Mined"), 8);

    /// <summary>
    /// Items used, by item — which for a block means placed. See <see cref="PlayerStats.Used"/>.
    /// </summary>
    public StatListViewModel Used { get; } = new(Localizer.Get("PlayerDetails_Used"), 8);
    public StatListViewModel Crafted { get; } = new(Localizer.Get("PlayerDetails_Crafted"), 5);
    public StatListViewModel Broken { get; } = new(Localizer.Get("PlayerDetails_Broken"), 5);
    public StatListViewModel PickedUp { get; } = new(Localizer.Get("PlayerDetails_PickedUp"), 5);
    public StatListViewModel Dropped { get; } = new(Localizer.Get("PlayerDetails_Dropped"), 5);
    public StatListViewModel Killed { get; } = new(Localizer.Get("PlayerDetails_Killed"), 6);
    public StatListViewModel KilledBy { get; } = new(Localizer.Get("PlayerDetails_KilledBy"), 6);
    public StatListViewModel Journeys { get; } = new(Localizer.Get("PlayerDetails_Journeys"), 6);
    public StatListViewModel Advancements { get; } = new(Localizer.Get("PlayerDetails_Advancements"), 5);
    public StatListViewModel Curiosities { get; } = new(Localizer.Get("PlayerDetails_Curiosities"), 8);

    public PlayerActivityViewModel Activity { get; } = new();

    [ObservableProperty] private bool _confirmingClear;

    /// <summary>Reads again what the app has recorded: who they are, their visits and what they did in them.</summary>
    public void Reload()
    {
        var now = DateTime.UtcNow;
        var rec = _store.Get(Name);

        IsOnline = _isOnlineNow();
        Uuid = rec?.Uuid ?? _uuidFromCache;
        _visits = PlayerVisits.From(_store.Events(Name), IsOnline ? rec?.OpenSince : null, now);

        SeenText = IsOnline
            ? rec?.OpenSince is { } since && now > since
                ? Localizer.Format("PlayerDetails_OnForFmt", RelativeTime.Duration(now - since))
                : Localizer.Get("History_OnlineNow")
            : rec?.LastSeen is { } last
                ? Localizer.Format("PlayerDetails_SeenFmt", RelativeTime.Ago(last, now))
                : Localizer.Get("History_NeverRecorded");
        SeenExactText = rec?.LastSeen is { } at ? RelativeTime.Exact(at) : "";
        StoryText = Story(rec, now);

        ShowWhen(now);
        Activity.Show(_visits, rec is null ? "" : !HasWorldFiles ? Localizer.Get("PlayerDetails_BedrockActivity") : Localizer.Format("PlayerDetails_ActivityHintFmt",
            rec.Messages.ToString("N0", CultureInfo.CurrentUICulture)));
    }

    private static string Story(PlayerRecord? rec, DateTime now)
    {
        if (rec?.FirstSeen is not { } first) return Localizer.Get("PlayerDetails_NoStory");

        var played = TimeSpan.FromSeconds(rec.SecondsPlayed);
        if (rec.OpenSince is { } open && now > open) played += now - open;   // the session in progress counts
        return Localizer.Format(rec.Sessions == 1 ? "PlayerDetails_StoryOnceFmt" : "PlayerDetails_StoryFmt",
            first.ToLocalTime().ToString("D", CultureInfo.CurrentUICulture),
            rec.Sessions.ToString("N0", CultureInfo.CurrentUICulture), RelativeTime.Duration(played));
    }

    private void ShowWhen(DateTime now)
    {
        var zone = TimeZoneInfo.Local;
        HasVisits = _visits.Count > 0;
        var kept = (PlayerHistoryPreferences.Current.RetentionDays + 6) / 7 + 1;
        Days = PlayerVisits.Calendar(_visits, Math.Min(MaxWeeks, kept), now, zone);
        Hours = PlayerVisits.PerHour(_visits, zone);

        DaysHint = HasVisits
            ? Localizer.Format("PlayerDetails_DaysHintFmt", RelativeTime.Duration(_visits.Max(v => v.Length)))
            : Localizer.Get(PlayerHistoryPreferences.Current.Enabled ? "PlayerDetails_NoVisits" : "History_DisabledHint");
        HoursHint = PlayerVisits.UsualHours(Hours) switch
        {
            null => "",
            { Hours: > 12 } => Localizer.Get("PlayerDetails_AnyHour"),
            var (from, hours) => Localizer.Format("PlayerDetails_UsualHoursFmt",
                PlayerFigures.Clock(from), PlayerFigures.Clock((from + hours) % 24))
        };
    }

    /// <summary>Reads what the world keeps of this player, off the UI thread.</summary>
    /// <remarks>Nothing is cleared while it loads, and asking again meanwhile does nothing: the read that
    /// is running will see the newer files anyway.</remarks>
    public async Task LoadWorldAsync()
    {
        if (!HasWorldFiles || Interlocked.Exchange(ref _worldLoading, 1) == 1) return;

        var folder = _serverFolder;
        var uuid = Uuid;
        try
        {
            var world = await Task.Run(() =>
            {
                var stats = PlayerStatsReader.Read(folder, uuid);
                return new WorldFiles(stats, PlayerAdvancements.Read(folder, uuid), PlayerStateReader.Read(folder, uuid),
                    stats is null ? null : PlayerRanking.Read(folder, stats));
            });
            Dispatcher.UIThread.Post(() =>
            {
                _world = world;
                ShowWorld();
            });
        }
        catch (Exception ex)
        {
            // The files belong to the server; if they cannot be read, the profile says there are none.
            Safe.Note("Players", "a player's files in the world could not be read", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _worldLoading, 0);
        }
    }

    private async Task LoadArtAsync()
    {
        var art = GameArt.ForAsync(_gameVersion, _serverFolder);
        // They are nearly always here already; it is said only when they have to be waited for.
        if (await Task.WhenAny(art, Task.Delay(700)) != art) Dispatcher.UIThread.Post(() => IsFetchingArt = !art.IsCompleted);
        var found = await art;
        Dispatcher.UIThread.Post(() =>
        {
            IsFetchingArt = false;
            if (found is null) return;
            _art = found;
            Activity.Use(found);
            ShowWorld();
        });
    }

    private async Task LoadBustAsync()
    {
        var bust = await PlayerHeads.BustAsync(Name);
        Dispatcher.UIThread.Post(() => Bust = bust);
    }

    private void ShowWorld()
    {
        var now = DateTime.UtcNow;
        ShowState(_world.State, now);
        ShowAdvancements(_world.Advancements, now);

        HasStats = _world.Stats is not null;
        if (_world.Stats is not { } stats) return;

        ShowFigures(stats, _world.Standing);
        ShowBlocks(stats);
        ShowCombat(stats, now);
        ShowTravel(stats);
        Curiosities.Show(PlayerFigures.Curiosities(stats, _art), Localizer.Get("PlayerDetails_CuriositiesHint"));
    }

    private void ShowState(PlayerState? state, DateTime now)
    {
        if (state is null)
        {
            State = [];
            return;
        }

        string Of20(double n) => Localizer.Format("PlayerDetails_Of20Fmt", Math.Ceiling(n).ToString("N0", CultureInfo.CurrentUICulture));
        State =
        [
            new(Localizer.Get("PlayerDetails_Level"), state.Level.ToString("N0", CultureInfo.CurrentUICulture), _art, "minecraft:experience_bottle"),
            new(Localizer.Get("PlayerDetails_Health"), Of20(state.Health), _art, "minecraft:golden_apple"),
            new(Localizer.Get("PlayerDetails_Food"), Of20(state.Food), _art, "minecraft:bread"),
            new(Localizer.Get("PlayerDetails_Mode"), PlayerFigures.ModeName(state.GameMode), _art, "minecraft:grass_block"),
            new(Localizer.Get("PlayerDetails_Where"),
                PlayerFigures.PlaceName(state, CultureInfo.InvariantCulture), _art, "minecraft:ender_eye")
        ];
        StateSavedText = Localizer.Format("PlayerDetails_StateSavedFmt", RelativeTime.Ago(state.SavedUtc, now));
    }

    private void ShowAdvancements(IReadOnlyList<EarnedAdvancement> earned, DateTime now) =>
        Advancements.Show(earned.Select(a => new GameRowViewModel(GameArt.NameOf(_art, GameThing.Advancement, a.Id),
                RelativeTime.Day(a.AtUtc, now), _art, a.Id, GameThing.Advancement)).ToList(),
            earned.Count == 0 ? "" : Localizer.Format("PlayerDetails_AdvancementsHintFmt",
                earned.Count.ToString("N0", CultureInfo.CurrentUICulture)));

    private void ShowFigures(PlayerStats stats, PlayerStanding? standing)
    {
        GameRowViewModel Figure(string label, string value, RankedAt? place, string icon) =>
            new(Localizer.Get(label), value, _art, icon, note: place is null ? null
                : Localizer.Format("PlayerDetails_PlaceFmt", place.Place, place.Of));

        Figures =
        [
            Figure("PlayerDetails_StatPlayTime", RelativeTime.Duration(stats.PlayTime), standing?.PlayTime, "minecraft:clock"),
            Figure("PlayerDetails_StatMined", PlayerFigures.Number(stats.BlocksMined), standing?.Mined, "minecraft:diamond_pickaxe"),
            Figure("PlayerDetails_StatMobKills", PlayerFigures.Number(stats.MobKills), standing?.MobKills, "minecraft:diamond_sword"),
            Figure("PlayerDetails_StatDeaths", PlayerFigures.Number(stats.Deaths), standing?.Deaths, "minecraft:bone"),
            Figure("PlayerDetails_StatDistance", PlayerFigures.Distance(stats.DistanceCm), standing?.Distance, "minecraft:iron_boots")
        ];
    }

    private void ShowBlocks(PlayerStats stats)
    {
        var hours = stats.PlayTime.TotalHours;

        Mined.Show(Bars(stats.Mined, GameThing.Item), hours < 0.1
            ? PlayerFigures.Total(stats.Mined)
            : Localizer.Format("PlayerDetails_MinedHintFmt", PlayerFigures.Number(stats.BlocksMined),
                (stats.BlocksMined / hours).ToString("N0", CultureInfo.CurrentUICulture)));
        Used.Show(Bars(stats.Used, GameThing.Item),
            PlayerFigures.Total(stats.Used) + " " + Localizer.Get("PlayerDetails_UsedHint"));
        Crafted.Show(Bars(stats.Crafted, GameThing.Item), PlayerFigures.Total(stats.Crafted));
        Broken.Show(Bars(stats.Broken, GameThing.Item), PlayerFigures.Total(stats.Broken));
        PickedUp.Show(Bars(stats.PickedUp, GameThing.Item), PlayerFigures.Total(stats.PickedUp));
        Dropped.Show(Bars(stats.Dropped, GameThing.Item), PlayerFigures.Total(stats.Dropped));

        Ores = PlayerFigures.OresIn(stats).Select(e => new GameRowViewModel(
            GameArt.NameOf(_art, GameThing.Item, e.Id), PlayerFigures.Number(e.Count), _art, e.Id)).ToList();
        HasOres = Ores.Count > 0;
        // Per hour played, which is the only way these compare between two players.
        OresHint = !HasOres ? Localizer.Get("PlayerDetails_Nothing")
            : hours < 0.1 ? Localizer.Get("PlayerDetails_OresHint")
            : Localizer.Format("PlayerDetails_OresPerHourFmt", (stats.OresMined / hours).ToString("N1", CultureInfo.CurrentUICulture))
              + " " + Localizer.Get("PlayerDetails_OresHint");
    }

    private IReadOnlyList<GameRowViewModel> Bars(IReadOnlyList<StatEntry> entries, GameThing thing)
    {
        var total = entries.Sum(e => e.Count);
        var most = entries.Count == 0 ? 0 : entries[0].Count;
        return entries.Select(e => new StatBarViewModel(e, total, most, thing, _art)).ToList();
    }

    private void ShowCombat(PlayerStats stats, DateTime now)
    {
        Killed.Show(Bars(stats.Killed, GameThing.Mob), Localizer.Format("PlayerDetails_KilledHintFmt",
            PlayerFigures.Number(stats.MobKills), PlayerFigures.Number(stats.PlayerKills)));

        // The game counts who killed them, not what: a fall, lava or hunger only show as deaths left over.
        var others = stats.Deaths - stats.KilledBy.Sum(e => e.Count);
        var causes = others <= 0 ? stats.KilledBy
            : stats.KilledBy.Append(new StatEntry("", others)).OrderByDescending(e => e.Count).ToList();
        var most = causes.Count == 0 ? 0 : causes[0].Count;
        var last = _visits.SelectMany(v => v.Events).Where(e => e.Kind == PlayerEventKind.Death).MaxBy(e => e.At);
        KilledBy.Show(causes.Select(e => e.Id.Length > 0
                ? new StatBarViewModel(e, stats.Deaths, most, GameThing.Mob, _art)
                : new StatBarViewModel(Localizer.Get("PlayerDetails_OtherCauses"), new StatEntry("minecraft:lava_bucket", others),
                    stats.Deaths, most, GameThing.Item, _art)).ToList<GameRowViewModel>(),
            last is null ? PlayerFigures.Total(causes)
                : PlayerFigures.Total(causes) + " " + Localizer.Format("PlayerDetails_LastDeathFmt", RelativeTime.Day(last.At, now), last.Text));

        var hours = stats.PlayTime.TotalHours;
        string Per(double n) => n.ToString("N1", CultureInfo.CurrentUICulture);
        var figures = new List<GameRowViewModel>
        {
            new(Localizer.Get("PlayerDetails_StatDamageDealt"), PlayerFigures.Hearts(stats.DamageDealt), _art, "minecraft:iron_sword"),
            new(Localizer.Get("PlayerDetails_StatDamageTaken"), PlayerFigures.Hearts(stats.DamageTaken), _art, "minecraft:iron_chestplate")
        };
        if (hours >= 0.1) figures.Add(new(Localizer.Get("PlayerDetails_StatKillsPerHour"), Per(stats.MobKills / hours), _art, "minecraft:bow"));
        if (stats.Deaths > 0) figures.Add(new(Localizer.Get("PlayerDetails_StatHoursPerDeath"), Per(hours / stats.Deaths), _art, "minecraft:bone"));
        if (stats.Deaths > 0 && stats.Custom.FirstOrDefault(e => e.Id == "minecraft:time_since_death") is { } since)
            figures.Add(new(Localizer.Get("PlayerDetails_StatSinceDeath"), PlayerFigures.Ticks(since.Count), _art, "minecraft:clock"));
        Damage = figures;
    }

    private void ShowTravel(PlayerStats stats)
    {
        var ways = PlayerFigures.WaysOfTravel(stats);
        Travel = ways.Select((w, i) => new TravelRowViewModel(w.Label ?? PlayerFigures.StatName(_art, w.Id), w.Centimetres,
            PlayerFigures.TravelColours[Math.Min(i, PlayerFigures.TravelColours.Length - 1)], _art, w.IconId, w.IconIs)).ToList();
        Journeys.Show(Travel, ways.Count == 0 ? ""
            : Localizer.Format("PlayerDetails_TotalFmt", PlayerFigures.Distance(stats.DistanceCm)));
    }

    // --- What can be done from here ---

    [RelayCommand] private void Back() => _close();

    /// <summary>First click asks, second click forgets: it cannot be undone.</summary>
    [RelayCommand]
    private void ClearHistory()
    {
        if (!ConfirmingClear)
        {
            ConfirmingClear = true;
            return;
        }
        ConfirmingClear = false;
        _store.Clear(Name);
        _onCleared(Name);
        Reload();
        _ = LoadWorldAsync();
    }

    [RelayCommand] private void CancelClear() => ConfirmingClear = false;
}
