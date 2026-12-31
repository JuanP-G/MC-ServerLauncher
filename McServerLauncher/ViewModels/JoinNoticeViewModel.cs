using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>What the notice of a player turned away needs from the server.</summary>
/// <param name="FloodgatePrefix">What this server puts in front of a Bedrock player's name.</param>
/// <param name="HasMods">Whether a player may have to install something to get in.</param>
/// <param name="AddToWhitelist">Lets a player in; false when it could not.</param>
/// <param name="Pardon">Lifts a player's ban; false when they are still banned after it.</param>
/// <param name="CanSendMods">Whether there is an address to invite somebody to.</param>
/// <param name="SendMods">Opens the invitation, for the mods to be sent.</param>
/// <param name="OpenPlayerLimit">Opens the settings where the number of players is.</param>
internal sealed record JoinNoticeHost(
    Func<string> FloodgatePrefix,
    Func<bool> HasMods,
    Func<string, Task<bool>> AddToWhitelist,
    Func<string, Task<bool>> Pardon,
    Func<bool> CanSendMods,
    Action SendMods,
    Action OpenPlayerLimit);

/// <summary>
/// The line that says who could not get into the server and why, with the way to let them in when there
/// is one.
/// </summary>
/// <remarks>
/// One line for the last player turned away: somebody who tries five times is one notice, not five. Its
/// button acts on the player it names, and while it works a new rejection waits, so nobody lets in a
/// player they had not read about. It goes when it is dismissed, when that player gets in and when the
/// server stops.
/// </remarks>
public sealed partial class JoinNoticeViewModel : ObservableObject
{
    private readonly JoinNoticeHost _host;
    private JoinRejection? _next;

    internal JoinNoticeViewModel(JoinNoticeHost host) => _host = host;

    /// <summary>The player it is about, or null while there is nothing to say.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown), nameof(Player), nameof(Text), nameof(FixLabel), nameof(HasFix))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    private JoinRejection? _current;

    /// <summary>The button did its job: the notice turns into good news.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text), nameof(HasFix))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    private bool _isDone;

    /// <summary>The button was pressed and it did not work.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text))]
    private bool _hasFailed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFix))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    private bool _isBusy;

    /// <summary>Flips with each new text, so that the view can fade it in.</summary>
    [ObservableProperty]
    private bool _turn;

    public bool IsShown => Current is not null;
    public string Player => Current?.Player ?? "";

    /// <summary>What happened to the player, to go after their name.</summary>
    public string Text => Current is not { } who ? ""
        : IsDone ? Localizer.Get(who.Reason == JoinRejectionReason.Banned ? "Join_Pardoned" : "Join_Added")
        : HasFailed ? Localizer.Get(who.Reason == JoinRejectionReason.Banned ? "Join_StillBanned" : "Join_NotAdded")
        : who.Reason switch
        {
            JoinRejectionReason.NotWhitelisted => Localizer.Get("Join_NotWhitelisted"),
            JoinRejectionReason.Banned => Localizer.Get("Join_Banned"),
            JoinRejectionReason.AddressBanned => Localizer.Get("Join_AddressBanned"),
            JoinRejectionReason.ServerFull => Localizer.Get("Join_Full"),
            JoinRejectionReason.UnverifiedName => Localizer.Get("Join_Unverified"),
            JoinRejectionReason.AuthenticationDown => Localizer.Get("Join_AuthDown"),
            JoinRejectionReason.MissingMods => Localizer.Get(IsBedrock(who) ? "Join_ModsBedrock" : "Join_Mods"),
            JoinRejectionReason.Dropped => Localizer.Get("Join_MaybeMods"),
            _ => Localizer.Format("Join_OtherFmt", who.Said)
        };

    public string FixLabel => Current?.Reason switch
    {
        JoinRejectionReason.NotWhitelisted => Localizer.Get("Join_FixAdd"),
        JoinRejectionReason.Banned => Localizer.Get("Join_FixPardon"),
        JoinRejectionReason.ServerFull => Localizer.Get("Join_FixLimit"),
        JoinRejectionReason.MissingMods or JoinRejectionReason.Dropped => Localizer.Get("Join_FixMods"),
        _ => ""
    };

    /// <summary>
    /// Whether there is something the app can do. Not for a Bedrock player on the lists: their names go
    /// through Floodgate, and the server's own commands do not know them.
    /// </summary>
    public bool HasFix => !IsDone && !IsBusy && Current is { } who && who.Reason switch
    {
        JoinRejectionReason.NotWhitelisted or JoinRejectionReason.Banned => PlayerNames.IsValid(who.Player),
        JoinRejectionReason.ServerFull => true,
        JoinRejectionReason.MissingMods or JoinRejectionReason.Dropped => !IsBedrock(who) && _host.CanSendMods(),
        _ => false
    };

    private bool IsBedrock(JoinRejection who) =>
        _host.FloodgatePrefix() is { Length: > 0 } prefix && who.Player.StartsWith(prefix, StringComparison.Ordinal);

    /// <summary>Looks for a player turned away in a line of the server's console.</summary>
    internal void Read(string line)
    {
        if (JoinRejectionParser.Parse(line, _host.FloodgatePrefix()) is not { } who) return;

        // Playit's own visitor, turned away by the whitelist: there is nobody to let in.
        if (PlayitProbe.Is(who.Player)) return;

        // A connection that just ended is nobody's news on a server without mods: they closed the game.
        if (who.Reason == JoinRejectionReason.Dropped && (!_host.HasMods() || IsBedrock(who))) return;

        // The same player trying again: the notice is already there, with whatever its button did.
        if (who == Current && !IsDone) return;

        if (IsBusy) _next = who;
        else Show(who);
    }

    /// <summary>Somebody got in: if it is the player of the notice, there is nothing left to say.</summary>
    internal void Joined(string player)
    {
        if (_next?.Player.Equals(player, StringComparison.OrdinalIgnoreCase) == true) _next = null;
        if (Player.Equals(player, StringComparison.OrdinalIgnoreCase)) Dismiss();
    }

    internal void ServerStopped()
    {
        _next = null;
        Dismiss();
    }

    private void Show(JoinRejection? who)
    {
        IsDone = false;
        HasFailed = false;
        Current = who;
        if (who is not null) Turn = !Turn;
    }

    [RelayCommand]
    private void Dismiss() => Show(null);

    [RelayCommand(CanExecute = nameof(HasFix))]
    private async Task Fix()
    {
        if (Current is not { } who) return;
        switch (who.Reason)
        {
            case JoinRejectionReason.ServerFull:
                _host.OpenPlayerLimit();
                break;
            case JoinRejectionReason.MissingMods or JoinRejectionReason.Dropped:
                _host.SendMods();
                break;
            case JoinRejectionReason.NotWhitelisted:
                await LetIn(who, _host.AddToWhitelist);
                break;
            case JoinRejectionReason.Banned:
                await LetIn(who, _host.Pardon);
                break;
        }
    }

    private async Task LetIn(JoinRejection who, Func<string, Task<bool>> how)
    {
        IsBusy = true;
        HasFailed = false;
        var worked = false;
        try
        {
            worked = await how(who.Player);
        }
        finally
        {
            IsBusy = false;
            if (_next is { } next && next.Player != who.Player)
            {
                Show(next);
            }
            else if (Current == who)
            {
                IsDone = worked;
                HasFailed = !worked;
                Turn = !Turn;
            }
            _next = null;
        }
    }
}
