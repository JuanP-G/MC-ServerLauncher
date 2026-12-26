using System.Text.RegularExpressions;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>What a player's row needs from the list it is in.</summary>
/// <param name="ToggleOp">Gives operator rights, or takes them back.</param>
/// <param name="Kick">Throws the player off the server.</param>
/// <param name="Ban">Bans the player, with the reason written.</param>
/// <param name="Unban">Lifts the ban.</param>
/// <param name="AskBan">The question about banning them opens; any other closes.</param>
/// <param name="CloseBan">The question closes without banning anybody.</param>
internal sealed record PlayerRowHost(
    Func<PlayerRowViewModel, Task> ToggleOp,
    Func<PlayerRowViewModel, Task> Kick,
    Func<PlayerRowViewModel, string, Task> Ban,
    Func<PlayerRowViewModel, Task> Unban,
    Action<PlayerRowViewModel> AskBan,
    Action CloseBan);

/// <summary>
/// One player: who they are, what they are on this server, and what can be done to them from here.
/// </summary>
/// <remarks>
/// Kept for as long as the list knows the player and changed in place, not made again on each refresh:
/// a row holds the face already fetched and the reason somebody is halfway through writing.
/// </remarks>
public sealed partial class PlayerRowViewModel : ObservableObject
{
    private readonly PlayerRowHost _host;

    internal PlayerRowViewModel(string name, PlayerRowHost host)
    {
        Name = name;
        _host = host;
    }

    public string Name { get; }

    /// <summary>What stands in for the face until there is one: the name's first letter, past any prefix.</summary>
    public string Initial => (Name.FirstOrDefault(char.IsLetterOrDigit) is var c && c != default ? c : '?')
        .ToString().ToUpperInvariant();

    /// <summary>What a screen reader calls the row, whose button has no text of its own.</summary>
    public string OpenLabel => Localizer.Format("Players_OpenProfileFmt", Name);

    public string BanQuestion => Localizer.Format("Players_BanQuestionFmt", Name);

    [ObservableProperty] private Bitmap? _head;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanKick))]
    private bool _isOnline;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OpText), nameof(CanToggleOp))]
    private bool _isOp;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChange), nameof(CanToggleOp), nameof(CanKick), nameof(CanUnban))]
    private bool _isBanned;

    /// <summary>Whether the row is asking if the player is really to be banned.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Asking))]
    private bool _isAskingBan;

    /// <summary>The row itself while it asks, for the view to make the question only then; null otherwise.</summary>
    public PlayerRowViewModel? Asking => IsAskingBan ? this : null;

    /// <summary>What the player will read when they try to join.</summary>
    [ObservableProperty] private string _banReason = "";

    /// <summary>Whether the ban takes operator rights away too. Only asked about somebody who has them.</summary>
    [ObservableProperty] private bool _takesOpAway;

    /// <summary>Under the name in the list: when they were last on and, if banned, why.</summary>
    [ObservableProperty] private string _rowText = "";

    /// <summary>The same on a card, where only one of the two fits: why, for somebody banned.</summary>
    [ObservableProperty] private string _cardText = "";

    /// <summary>Both in full, for when they do not fit.</summary>
    [ObservableProperty] private string? _rowTip;

    /// <summary>For the profile: since when they are banned and why; null for somebody who is not.</summary>
    [ObservableProperty] private string? _banStory;

    [ObservableProperty] private DateTime? _lastSeenUtc;
    [ObservableProperty] private string _lastSeenText = "";

    public string OpText => Localizer.Get(IsOp ? "RemoveOp" : "Players_GiveOp");

    /// <summary>Whether the everyday buttons show: not for somebody already banned.</summary>
    /// <remarks>Nor while asking, but that is the view's: they keep their room, for nothing to move.</remarks>
    public bool CanChange => !IsBanned;

    /// <summary>A ban does not take operator rights away, so they can still be taken from somebody banned.</summary>
    public bool CanToggleOp => CanChange || IsOp;

    public bool CanKick => CanChange && IsOnline;
    public bool CanUnban => IsBanned;

    /// <summary>When the face was last asked for, so that a refresh does not ask again at once.</summary>
    internal DateTime? HeadAskedUtc { get; set; }

    /// <summary>Takes in what is known about the player now.</summary>
    internal void Update(bool isOnline, bool isOp, PlayerBan? ban, DateTime? lastSeenUtc, DateTime nowUtc)
    {
        IsOnline = isOnline;
        IsOp = isOp;
        IsBanned = ban is not null;
        LastSeenUtc = lastSeenUtc;
        LastSeenText = isOnline
            ? Localizer.Get("History_OnlineNow")
            : lastSeenUtc is { } t ? RelativeTime.Ago(t, nowUtc) : Localizer.Get("History_NeverRecorded");
        // Colour codes are for the game's screen; here they are stray letters.
        var why = PlayerAdmin.CleanReason(ban?.Reason is { } raw ? ColourCode().Replace(raw, "") : null);
        var whyText = ban is null ? null
            : why.Length == 0 ? Localizer.Get("Players_BanNoReason") : Localizer.Format("Players_BanWhyFmt", why);
        RowText = whyText is null ? LastSeenText : LastSeenText + " · " + whyText;
        CardText = whyText ?? LastSeenText;
        RowTip = Joined("\n", lastSeenUtc is { } exact ? RelativeTime.Exact(exact) : null, whyText);
        BanStory = Joined(" ", ban?.SinceUtc is { } since
            ? Localizer.Format("PlayerDetails_BannedSinceFmt", RelativeTime.Exact(since)) : null, whyText);
    }

    private static string? Joined(string between, params string?[] parts) =>
        string.Join(between, parts.Where(p => p is not null)) is { Length: > 0 } text ? text : null;

    [GeneratedRegex("\u00a7.")] private static partial Regex ColourCode();

    [RelayCommand] private Task ToggleOp() => _host.ToggleOp(this);
    [RelayCommand] private Task Kick() => _host.Kick(this);
    [RelayCommand] private Task Unban() => _host.Unban(this);
    [RelayCommand] private void AskBan() => _host.AskBan(this);
    [RelayCommand] private void CancelBan() => _host.CloseBan();

    [RelayCommand]
    private Task ConfirmBan()
    {
        var reason = BanReason;
        _host.CloseBan();
        return _host.Ban(this, reason);
    }
}
