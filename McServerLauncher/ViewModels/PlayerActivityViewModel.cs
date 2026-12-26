using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Imaging;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>One line of a player's activity.</summary>
public sealed class PlayerEventRowViewModel
{
    public PlayerEventRowViewModel(StoredEvent e, GameArt? art = null)
    {
        Kind = e.Kind;
        // The day is on the line that opens the visit.
        TimeText = e.At.ToLocalTime().ToString("t", CultureInfo.CurrentUICulture);
        ExactText = RelativeTime.Exact(e.At);
        Icon = e.Kind switch
        {
            PlayerEventKind.Join => FluentIcons.Common.Icon.PersonAdd,
            PlayerEventKind.Leave => FluentIcons.Common.Icon.SignOut,
            PlayerEventKind.Chat => FluentIcons.Common.Icon.Chat,
            PlayerEventKind.Death => FluentIcons.Common.Icon.PersonDelete,
            _ => FluentIcons.Common.Icon.Trophy
        };
        Text = e.Kind switch
        {
            PlayerEventKind.Join => Localizer.Get("History_EventJoin"),
            PlayerEventKind.Leave => Localizer.Get("History_EventLeave"),
            PlayerEventKind.Advancement => Localizer.Format("History_EventAdvancementFmt",
                e.Text is { } title && art is not null ? art.AdvancementTitle(title) : e.Text),
            _ => e.Text ?? ""
        };
    }

    public PlayerEventKind Kind { get; }
    public string TimeText { get; }
    public string ExactText { get; }

    /// <summary>The mark beside the line: the same ones the notifications use for the same events.</summary>
    public FluentIcons.Common.Icon Icon { get; }
    public string Text { get; }
}

/// <summary>The line that opens a visit: what day it was, how long it lasted and what came of it.</summary>
public sealed class PlayerVisitRowViewModel
{
    public PlayerVisitRowViewModel(PlayerVisit visit, DateTime nowUtc)
    {
        DayText = RelativeTime.Day(visit.FromUtc, nowUtc);
        if (DayText.Length > 0) DayText = char.ToUpper(DayText[0], CultureInfo.CurrentUICulture) + DayText[1..];

        var parts = new List<string>
        {
            visit.IsOpen
                ? Localizer.Format("PlayerDetails_VisitOpenFmt", RelativeTime.Duration(visit.Length))
                : RelativeTime.Duration(visit.Length)
        };
        var deaths = visit.Events.Count(e => e.Kind == PlayerEventKind.Death);
        var advancements = visit.Events.Count(e => e.Kind == PlayerEventKind.Advancement);
        if (deaths > 0) parts.Add(Localizer.Format("PlayerDetails_VisitDeathsFmt", deaths));
        if (advancements > 0) parts.Add(Localizer.Format("PlayerDetails_VisitAdvancementsFmt", advancements));
        SummaryText = string.Join(" · ", parts);
    }

    public string DayText { get; }
    public string SummaryText { get; }
}

/// <summary>Which of a player's events the profile shows.</summary>
public enum PlayerEventFilter { All, Connections, Chat, Deaths, Advancements }

/// <summary>What a player has done, visit by visit.</summary>
public sealed partial class PlayerActivityViewModel : ObservableObject
{
    private const int PageSize = 100;

    private IReadOnlyList<PlayerVisit> _visits = [];
    private int _shown = PageSize;
    private GameArt? _art;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilterAll), nameof(IsFilterConnections), nameof(IsFilterChat),
        nameof(IsFilterDeaths), nameof(IsFilterAdvancements))]
    private PlayerEventFilter _filter;

    /// <summary>The lines: a <see cref="PlayerVisitRowViewModel"/> and under it its <see cref="PlayerEventRowViewModel"/>s.</summary>
    [ObservableProperty] private IReadOnlyList<object> _rows = [];
    [ObservableProperty] private string _hint = "";
    [ObservableProperty] private string _emptyText = "";
    [ObservableProperty] private bool _hasMore;
    [ObservableProperty] private bool _isEmpty;

    public bool IsFilterAll => Filter == PlayerEventFilter.All;
    public bool IsFilterConnections => Filter == PlayerEventFilter.Connections;
    public bool IsFilterChat => Filter == PlayerEventFilter.Chat;
    public bool IsFilterDeaths => Filter == PlayerEventFilter.Deaths;
    public bool IsFilterAdvancements => Filter == PlayerEventFilter.Advancements;

    public void Show(IReadOnlyList<PlayerVisit> visits, string hint)
    {
        _visits = visits;
        Hint = hint;
        Fill();
    }

    /// <summary>Says the advancements in the app's language, once the game's names are here.</summary>
    public void Use(GameArt art)
    {
        _art = art;
        Fill();
    }

    partial void OnFilterChanged(PlayerEventFilter value)
    {
        _shown = PageSize;
        Fill();
    }

    private bool Matches(StoredEvent e) => Filter switch
    {
        PlayerEventFilter.Connections => e.Kind is PlayerEventKind.Join or PlayerEventKind.Leave,
        PlayerEventFilter.Chat => e.Kind == PlayerEventKind.Chat,
        PlayerEventFilter.Deaths => e.Kind == PlayerEventKind.Death,
        PlayerEventFilter.Advancements => e.Kind == PlayerEventKind.Advancement,
        _ => true
    };

    private void Fill()
    {
        var now = DateTime.UtcNow;
        var rows = new List<object>();
        var left = _shown;
        var more = false;
        foreach (var visit in _visits)
        {
            // Newest first inside the visit too: the page is read from the top down into the past.
            var matching = visit.Events.Where(Matches).Reverse().ToList();
            if (matching.Count == 0) continue;
            if (left == 0) { more = true; break; }

            rows.Add(new PlayerVisitRowViewModel(visit, now));
            rows.AddRange(matching.Take(left).Select(e => new PlayerEventRowViewModel(e, _art)));
            more = matching.Count > left;
            left = Math.Max(0, left - matching.Count);
            if (more) break;
        }

        Rows = rows;
        HasMore = more;
        IsEmpty = rows.Count == 0;
        EmptyText = Localizer.Get(_visits.Count == 0 ? "PlayerDetails_NoActivity" : "PlayerDetails_NoSuchActivity");
    }

    [RelayCommand] private void ShowAll() => Filter = PlayerEventFilter.All;
    [RelayCommand] private void ShowConnections() => Filter = PlayerEventFilter.Connections;
    [RelayCommand] private void ShowChat() => Filter = PlayerEventFilter.Chat;
    [RelayCommand] private void ShowDeaths() => Filter = PlayerEventFilter.Deaths;
    [RelayCommand] private void ShowAdvancements() => Filter = PlayerEventFilter.Advancements;

    [RelayCommand]
    private void ShowMore()
    {
        _shown += PageSize;
        Fill();
    }
}
