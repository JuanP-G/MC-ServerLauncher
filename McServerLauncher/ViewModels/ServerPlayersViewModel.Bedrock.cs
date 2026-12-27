using System.Collections.Concurrent;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>
/// The players of a Bedrock server: its own files instead of Java's, and who is on from what it answers.
/// </summary>
public sealed partial class ServerPlayersViewModel
{
    /// <summary>The accounts told by the console in this run of the app, by name.</summary>
    private readonly ConcurrentDictionary<string, string> _accounts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What each player with a known account was given, as the file has it.</summary>
    private IReadOnlyDictionary<string, BedrockPermission> _permissions = new Dictionary<string, BedrockPermission>();
    private IReadOnlyDictionary<string, string> _guestAccounts = new Dictionary<string, string>();
    private BedrockPermission _newcomers = BedrockPermission.Member;

    /// <summary>Whether this is a Bedrock server, with guests and permissions instead of Java's four lists.</summary>
    public bool IsBedrock { get; }

    /// <summary>Whether this server has bans, which a Bedrock one does not.</summary>
    public bool HasBans => !IsBedrock;

    public string ListHint => Localizer.Get(IsBedrock ? "Players_BedrockHint" : "Players_ListHint");
    public string AllowedTitle => Localizer.Get(IsBedrock ? "Guests_Title" : "Players_Whitelist");
    public string AllowedTip => Localizer.Get(IsBedrock ? "Guests_ToggleTip" : "Whitelist_ToggleTip");
    public string AllowedOnHint => Localizer.Get(IsBedrock ? "Guests_HintOn" : "Whitelist_HintOn");
    public string AllowedOffHint => Localizer.Get(IsBedrock ? "Guests_HintOff" : "Whitelist_HintOff");
    public string AllowedPlaceholder => Localizer.Get(IsBedrock ? "Guests_Placeholder" : "Player_Placeholder");

    private void RefreshBedrock()
    {
        var folder = Config.FolderPath;
        var props = _properties.Read(Config.PropertiesPath);
        _newcomers = BedrockPermissions.DefaultOf(props);
        _permissions = BedrockPermissions.Read(folder);
        _guestAccounts = BedrockGuestList.ReadAccounts(folder);
        WhitelistEnabled = ServerPropertiesService.GetBool(props, BedrockServer.GuestListKey, fallback: true);
        ReplaceAll(WhitelistPlayers, BedrockGuestList.Read(folder));
        List.RequestRefresh();
    }

    /// <summary>The number of a player's account, once the server has said it; null until then.</summary>
    internal string? AccountOf(string name) =>
        _guestAccounts.GetValueOrDefault(name) ?? _accounts.GetValueOrDefault(name) ?? History.UuidOf(name);

    /// <summary>The console told whose account a name is.</summary>
    internal void LearnAccount(string name, string account)
    {
        if (_accounts.TryGetValue(name, out var known) && known == account) return;
        _accounts[name] = account;
        History.RecordAccount(name, account);
        List.RequestRefresh();
    }

    /// <summary>What a player is here, or null on a Java server.</summary>
    internal BedrockStanding? StandingOf(string name)
    {
        if (!IsBedrock) return null;
        var account = AccountOf(name);
        return new BedrockStanding(
            account is not null && _permissions.TryGetValue(account, out var given) ? given : _newcomers,
            WhitelistPlayers.Contains(name, StringComparer.OrdinalIgnoreCase), WhitelistEnabled, account is not null);
    }

    /// <summary>Says what a player may do. Only on a Bedrock server.</summary>
    internal Task SetPermissionAsync(string name, BedrockPermission permission) =>
        Admin is BedrockPlayerAdmin admin ? admin.SetPermissionAsync(name, permission) : Task.CompletedTask;

    /// <summary>
    /// The server said who is on: whoever is new has just joined, and whoever is missing has left.
    /// </summary>
    internal void TakeRoster(IReadOnlyList<string> names)
    {
        if (!_host.IsProcessRunning()) return;   // its last answer, read after it had gone

        var joined = names.Except(ConnectedPlayers, StringComparer.OrdinalIgnoreCase).ToList();
        var left = ConnectedPlayers.Except(names, StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count > 0) _host.WorldTouched();
        if (joined.Count == 0 && left.Count == 0) return;

        foreach (var name in left) ConnectedPlayers.Remove(name);
        foreach (var name in joined) ConnectedPlayers.Add(name);
        SnapshotOnline();
        _host.CountChanged();
        History.RecordVisits(joined, left);
        // The server writes a guest's account down when they come in, which is when it can be read.
        if (joined.Count > 0) RefreshPlayers();

        foreach (var name in joined)
            _host.Notify(NotificationKind.PlayerJoined, Localizer.Format("Notif_PlayerJoinedFmt", name));
        foreach (var name in left)
            _host.Notify(NotificationKind.PlayerLeft, Localizer.Format("Notif_PlayerLeftFmt", name));
    }

    void IPlayerAdminHost.LearnAccount(string name, string account) => LearnAccount(name, account);

    bool IPlayerAdminHost.IsConnected(string name) => ConnectedPlayers.Contains(name, StringComparer.OrdinalIgnoreCase);
}
