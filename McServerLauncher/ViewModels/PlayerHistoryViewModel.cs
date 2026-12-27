using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>
/// What this server's players have done: recorded from its console, and shown in each one's profile.
/// The list of them is <see cref="PlayerListViewModel"/>.
/// </summary>
/// <remarks>
/// <para>
/// The store is opened the first time it is needed, not when the view model is built: a view model
/// built for a test, or for a server nobody opens, must not start writing into the user's app data.
/// </para>
/// <para>
/// Recording happens on the thread the server's output arrives on, so writing a line to disk never
/// holds up the console on the UI thread.
/// </para>
/// </remarks>
public sealed partial class PlayerHistoryViewModel : ObservableObject
{
    private readonly ServerPlayersViewModel _players;
    private PlayerHistoryStore? _store;
    private int _started;

    public PlayerHistoryViewModel(ServerPlayersViewModel players) => _players = players;

    private PlayerHistoryStore Store => _store ??= PlayerHistoryStore.For(_players.Config.Id);

    /// <summary>Everyone in the history. Only from a store something has already opened: looking never creates one.</summary>
    internal IReadOnlyList<PlayerRecord> Records() => _store?.Players() ?? Array.Empty<PlayerRecord>();

    /// <summary>The UUID a player was last seen with, when the history has it.</summary>
    internal string? UuidOf(string name) => _store?.Get(name)?.Uuid;

    [ObservableProperty] private PlayerDetailsViewModel? _details;
    [ObservableProperty] private bool _isImporting;

    /// <summary>Whether the history is switched off in the settings, so the tab can say so.</summary>
    public bool IsDisabled => !PlayerHistoryPreferences.Current.Enabled;

    public bool HasDetails => Details is not null;

    partial void OnDetailsChanged(PlayerDetailsViewModel? value) => OnPropertyChanged(nameof(HasDetails));

    /// <summary>
    /// Once per run of the app: drops what the settings no longer allow, and imports the server's
    /// old logs if that was never done. In the background, since a server with years of logs takes
    /// a moment.
    /// </summary>
    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1) return;
        if (!PlayerHistoryPreferences.Current.Enabled) return;

        IsImporting = !Store.Imported;
        var folder = _players.Config.FolderPath;
        var running = _players.IsRunning;
        var prefix = _players.FloodgatePrefix;
        _ = Task.Run(() =>
        {
            try
            {
                Store.Prune();
                PlayerLogImporter.ImportOnce(folder, Store, running, floodgatePrefix: prefix);
            }
            catch
            {
                // Best-effort: the tab still works with whatever is there.
            }
            Dispatcher.UIThread.Post(() =>
            {
                IsImporting = false;
                _players.List.RequestRefresh();
            });
        });
    }

    /// <summary>
    /// Records a line of the server's output, if it is about a player. Called on the output's thread.
    /// </summary>
    public void OnServerLine(string line, IReadOnlySet<string> online)
    {
        if (!PlayerHistoryPreferences.Current.Enabled) return;

        // Whatever goes wrong in here, the history is a side record: it must never take the launcher
        // down from the server's output thread, with the Java process left running behind it.
        try
        {
            var prefix = _players.FloodgatePrefix;
            if (PlayerEventParser.UuidOf(line, prefix) is { } uuid)
            {
                Store.RecordUuid(uuid.Player, uuid.Uuid);
                return;
            }

            if (PlayerEventParser.Parse(line, online, prefix) is not { } e) return;

            Store.Record(e, DateTime.UtcNow);

            Dispatcher.UIThread.Post(() =>
            {
                if (e.Kind is PlayerEventKind.Join or PlayerEventKind.Leave) _players.List.RequestRefresh();
                if (Details is { } d && string.Equals(d.Name, e.Player,
                    StringComparison.OrdinalIgnoreCase)) d.Reload();
            });
        }
        catch (Exception ex)
        {
            Safe.Note("Players", "a console line could not be added to the player history", ex);
        }
    }

    /// <summary>
    /// Records who has come and gone on a server that is asked instead of listened to. Off the UI thread,
    /// where it is noticed.
    /// </summary>
    internal void RecordVisits(IReadOnlyList<string> joined, IReadOnlyList<string> left)
    {
        if (!PlayerHistoryPreferences.Current.Enabled) return;
        var now = DateTime.UtcNow;
        var store = Store;
        _ = Task.Run(() =>
        {
            foreach (var name in left) store.Record(new PlayerEvent(PlayerEventKind.Leave, name, null), now);
            foreach (var name in joined) store.Record(new PlayerEvent(PlayerEventKind.Join, name, null), now);
            Dispatcher.UIThread.Post(() =>
            {
                _players.List.RequestRefresh();
                if (Details is { } d && joined.Concat(left).Contains(d.Name, StringComparer.OrdinalIgnoreCase)) d.Reload();
            });
        });
    }

    /// <summary>Remembers the account of a player of a Bedrock server, to know them when they are away.</summary>
    internal void RecordAccount(string name, string account)
    {
        if (!PlayerHistoryPreferences.Current.Enabled) return;
        var store = Store;
        _ = Task.Run(() => store.RecordUuid(name, account));
    }

    /// <summary>The server stopped: whoever was still on it has left, whatever the log said.</summary>
    public void OnServerStopped()
    {
        if (_store is null) return;
        var store = _store;
        _ = Task.Run(() => store.CloseOpenSessions(DateTime.UtcNow));
    }

    /// <summary>
    /// The settings changed: the limits may be tighter now, and the tab may need to say it is off.
    /// </summary>
    public void OnSettingsChanged()
    {
        OnPropertyChanged(nameof(IsDisabled));
        if (_store is null) return;
        var store = _store;
        _ = Task.Run(() =>
        {
            store.Prune();
            Dispatcher.UIThread.Post(_players.List.RequestRefresh);
        });
    }

    [RelayCommand]
    private void Open(PlayerRowViewModel? row)
    {
        if (row is null) return;
        var name = row.Name;
        _players.List.CloseBan();   // the profile asks for itself
        Details = new PlayerDetailsViewModel(
            row, Store, _players.Config.FolderPath, _players.Config.GameVersion,
            isOnline: () => _players.ConnectedPlayers.Contains(name, StringComparer.OrdinalIgnoreCase),
            isWhitelisted: _players.WhitelistPlayers.Contains(name, StringComparer.OrdinalIgnoreCase),
            uuidFromCache: _players.IsBedrock
                ? _players.AccountOf(name)
                : new PlayersService().UuidOf(_players.Config.FolderPath, name),
            onCleared: _ => _players.List.RequestRefresh(),
            close: () =>
            {
                _players.List.CloseBan();
                Details = null;
            },
            isBedrock: _players.IsBedrock);
    }
}
