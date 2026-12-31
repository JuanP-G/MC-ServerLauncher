using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>What a server's players need from the server they are on.</summary>
/// <param name="IsRunning">Whether the server is up, for the history to know a session is open.</param>
/// <param name="IsProcessRunning">Whether commands can be sent to it.</param>
/// <param name="SendToConsole">Types a command into the server's console.</param>
/// <param name="Echo">Shows a command the user caused as the user's own.</param>
/// <param name="Say">Writes a line of the launcher's own in the console.</param>
/// <param name="Notify">Raises a toast, if the user wants that kind.</param>
/// <param name="WorldTouched">Somebody is on: the world has changed.</param>
/// <param name="CountChanged">The number of players on has changed.</param>
/// <param name="Joined">A player got in.</param>
internal sealed record PlayersHost(
    Func<bool> IsRunning,
    Func<bool> IsProcessRunning,
    Action<string> SendToConsole,
    Action<string> Echo,
    Action<string> Say,
    Action<NotificationKind, string> Notify,
    Action WorldTouched,
    Action CountChanged,
    Action<string> Joined);

/// <summary>
/// A server's players: who is on, the op, ban and whitelist lists, what can be done to each, and
/// everyone who has been.
/// </summary>
public sealed partial class ServerPlayersViewModel : ObservableObject, IPlayerAdminHost
{
    private readonly PlayersHost _host;
    private readonly ServerPropertiesService _properties;
    private readonly WhitelistService _whitelist;
    private readonly PlayersService _players;

    internal ServerPlayersViewModel(ServerConfig config, ServerPropertiesService properties,
        WhitelistService whitelist, PlayersService players, PlayersHost host)
    {
        Config = config;
        _host = host;
        _properties = properties;
        _whitelist = whitelist;
        _players = players;
        Admin = new PlayerAdmin(this, properties, whitelist, players);
        History = new PlayerHistoryViewModel(this);
        List = new PlayerListViewModel(this);
    }

    public ServerConfig Config { get; }

    /// <summary>Whether the server is up.</summary>
    public bool IsRunning => _host.IsRunning();

    /// <summary>
    /// Who is connected, as a copy the console classifier can read from the process's thread.
    /// </summary>
    /// <remarks>
    /// The classifier runs where the line arrives, off the UI thread, and <see cref="ConnectedPlayers"/>
    /// belongs to the UI thread. It only needs the names to tell a player's <c>/say</c> from a plugin
    /// logging under its own name, so an immutable copy swapped in on every join and leave is enough.
    /// </remarks>
    private volatile IReadOnlySet<string> _onlineNames = new HashSet<string>();

    /// <summary>The cache of <see cref="FloodgatePrefix"/>.</summary>
    private volatile string? _floodgatePrefix;

    /// <summary>The names on right now, safe to read from any thread.</summary>
    internal IReadOnlySet<string> OnlineNames => _onlineNames;

    /// <summary>Reads the prefix from Floodgate's config again the next time it is asked for.</summary>
    internal void ForgetFloodgatePrefix() => _floodgatePrefix = null;

    /// <summary>Forgets what was saved while the server ran: the next start reads the file as it is.</summary>
    internal void ServerStopped() => Admin.ServerStopped();

    /// <summary>What an owner can do to the players: op, ban, kick, whitelist.</summary>
    internal PlayerAdmin Admin { get; }

    /// <summary>What the players have done on this server, and each one's profile.</summary>
    public PlayerHistoryViewModel History { get; }

    /// <summary>Everybody this server knows, as the tab shows them.</summary>
    public PlayerListViewModel List { get; }

    /// <summary>What went wrong with the last thing asked for here, if it did.</summary>
    /// <remarks>It also goes to the console, but whoever pressed the button is looking at this tab.</remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    private string? _problem;

    public bool HasProblem => Problem is not null;

    /// <summary>Players connected right now (live, read from the console).</summary>
    public BulkObservableCollection<string> ConnectedPlayers { get; } = new();

    /// <summary>How many of them are people: <see cref="PlayitProbe"/> is on the list and is not one.</summary>
    internal int PeopleOnline => PlayitProbe.PeopleIn(ConnectedPlayers);

    /// <summary>Operators (ops.json).</summary>
    public BulkObservableCollection<string> OpPlayers { get; } = new();

    /// <summary>Banned players (banned-players.json).</summary>
    public BulkObservableCollection<string> BannedPlayers { get; } = new();

    /// <summary>The same players, with why and since when.</summary>
    internal IReadOnlyList<PlayerBan> Bans { get; private set; } = [];

    /// <summary>Players who have ever joined (usercache.json).</summary>
    public BulkObservableCollection<string> KnownPlayers { get; } = new();

    // --- Whitelist ---

    /// <summary>Players currently in the whitelist (names).</summary>
    public BulkObservableCollection<string> WhitelistPlayers { get; } = new();

    [ObservableProperty]
    private bool _whitelistEnabled;

    [ObservableProperty]
    private string _newWhitelistName = string.Empty;

    /// <summary>
    /// What this server's Floodgate puts in front of a Bedrock player's name, as its config says.
    /// </summary>
    /// <remarks>
    /// Read from the file once per start, not per line: the server only reads it when it starts
    /// too, and every console line asks. Before the first start it is read on first use, which is
    /// when the history imports the old logs.
    /// </remarks>
    public string FloodgatePrefix => _floodgatePrefix ??= FloodgateConfig.ReadUsernamePrefix(Config);

    internal void SnapshotOnline() =>
        _onlineNames = new HashSet<string>(ConnectedPlayers, StringComparer.OrdinalIgnoreCase);

    // Live connected players, read from the join/leave messages in the console.
    internal void TrackPlayers(string line)
    {
        var prefix = FloodgatePrefix;
        var joined = ConsoleLineClassifier.NameBefore(line, " joined the game", prefix);
        if (joined is not null)
        {
            if (!ConnectedPlayers.Contains(joined)) ConnectedPlayers.Add(joined);
            _host.WorldTouched();   // even if they leave before the clock next looks
            SnapshotOnline();
            _host.CountChanged();
            _host.Joined(joined);
            if (!PlayitProbe.Is(joined))
                _host.Notify(NotificationKind.PlayerJoined, Localizer.Format("Notif_PlayerJoinedFmt", joined));
            return;
        }

        var left = ConsoleLineClassifier.NameBefore(line, " left the game", prefix);
        if (left is not null)
        {
            ConnectedPlayers.Remove(left);
            SnapshotOnline();
            _host.CountChanged();
            if (!PlayitProbe.Is(left))
                _host.Notify(NotificationKind.PlayerLeft, Localizer.Format("Notif_PlayerLeftFmt", left));
            return;
        }

        var death = DeathMessageDetector.Detect(line, prefix);
        if (death is not null)
            _host.Notify(NotificationKind.PlayerDeath, death);
    }

    [RelayCommand] private void DismissProblem() => Problem = null;

    /// <summary>Reads ops.json, banned-players.json, usercache.json and the whitelist.</summary>
    [RelayCommand]
    internal void RefreshPlayers()
    {
        ReplaceAll(OpPlayers, _players.ReadOps(Config.FolderPath));
        Bans = _players.ReadBans(Config.FolderPath);
        ReplaceAll(BannedPlayers, Bans.Select(b => b.Name));
        ReplaceAll(KnownPlayers, _players.ReadKnown(Config.FolderPath));
        RefreshWhitelist();
        List.RequestRefresh();
    }

    /// <summary>
    /// Refills one of the player lists, announcing the result once instead of once per name.
    /// </summary>
    private static void ReplaceAll(BulkObservableCollection<string> target, IEnumerable<string> items) =>
        target.ReplaceAll(items);

    /// <summary>Lets a player who was turned away in; see <see cref="PlayerAdmin.AddToWhitelistAsync"/>.</summary>
    internal Task<bool> LetInAsync(string name) => Admin.AddToWhitelistAsync(name);

    /// <summary>Lifts a ban and says whether it worked; see <see cref="PlayerAdmin.PardonAsync"/>.</summary>
    internal Task<bool> PardonAsync(string name) => Admin.PardonAsync(name);

    private void RefreshWhitelist(IReadOnlyDictionary<string, string>? props = null)
    {
        props ??= _properties.Read(Config.PropertiesPath);
        WhitelistEnabled = ServerPropertiesService.GetBool(props, "white-list", fallback: false);

        ReplaceAll(WhitelistPlayers, _whitelist.ReadNames(Config.FolderPath));
        List.RequestRefresh();
    }

    [RelayCommand]
    private async Task AddToWhitelist()
    {
        if (await Admin.AddToWhitelistAsync(NewWhitelistName))
            NewWhitelistName = string.Empty;
    }

    /// <summary>The switch on the whitelist card: turns it off without emptying it, or back on.</summary>
    [RelayCommand]
    private Task ToggleWhitelist() => Admin.SetWhitelistAsync(!WhitelistEnabled);

    /// <summary>
    /// The settings page wrote <paramref name="changes"/> into server.properties; see
    /// <see cref="PlayerAdmin.FollowSavedPropertiesAsync"/>.
    /// </summary>
    internal Task FollowSavedPropertiesAsync(IReadOnlyDictionary<string, string> changes) =>
        Admin.FollowSavedPropertiesAsync(changes);

    [RelayCommand]
    private Task RemoveFromWhitelist(string? name) => Admin.RemoveFromWhitelistAsync(name);

    bool IPlayerAdminHost.IsProcessRunning => _host.IsProcessRunning();
    bool IPlayerAdminHost.WhitelistEnabled => WhitelistEnabled;
    void IPlayerAdminHost.SendToConsole(string command) => _host.SendToConsole(command);
    void IPlayerAdminHost.Starting() => Problem = null;
    void IPlayerAdminHost.Echo(string command) => _host.Echo(command);

    void IPlayerAdminHost.Say(string line)
    {
        _host.Say(line);
        // The console names the part of the app a line is from ("[Players] ..."); this tab is it.
        Problem = line.StartsWith('[') ? line[(line.IndexOf(']') + 1)..].Trim() : line;
    }

    string? IPlayerAdminHost.KnownUuid(string name) => History.UuidOf(name);
    void IPlayerAdminHost.RefreshWhitelist() => RefreshWhitelist();
    void IPlayerAdminHost.RefreshPlayers() => RefreshPlayers();
    void IPlayerAdminHost.ShowWhitelistEnabled(bool on) => WhitelistEnabled = on;
    void IPlayerAdminHost.ResyncWhitelistSwitch() => OnPropertyChanged(nameof(WhitelistEnabled));
}
