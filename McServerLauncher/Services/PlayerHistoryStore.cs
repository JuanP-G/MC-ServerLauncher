using System.Text.Json;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// One server's player history: who came, when, for how long, and what they did and said.
/// </summary>
/// <remarks>
/// <para>
/// Lives in <c>%APPDATA%\McServerLauncher\players\&lt;serverId&gt;\</c>, outside the server's
/// folder, so it neither travels with the world nor fills its backups. <c>index.json</c> holds one
/// summary per player; <c>events/&lt;name&gt;.jsonl</c> holds that player's events, one short JSON
/// object per line.
/// </para>
/// <para>
/// <strong>Kept small on purpose.</strong> Events files (<see cref="PlayerEventLog"/>) are only ever appended to, and compacted in
/// one go when they pass the per-player limit by a quarter — the same trick the console uses to
/// avoid rewriting on every line. Old events and long-gone players are dropped at start-up. The IP
/// address the server logs at every login is never read, so it cannot be stored.
/// </para>
/// <para>
/// The number of players is bounded too (<see cref="DefaultMaxPlayers"/>): a server open to the
/// internet can be joined by thousands of made-up names, each a record, a file and a heavier index
/// to rewrite. Those who played least go first, so the swarm goes and the regulars stay.
/// </para>
/// <para>
/// Every public member takes the one lock: the live console records from the UI thread, the import
/// from a background one, and the settings dialog can clear everything at any moment.
/// </para>
/// </remarks>
public sealed class PlayerHistoryStore : IDisposable
{
    private static readonly PerServerFolders<PlayerHistoryStore> Folders = new("players");

    /// <summary>Where every server's history lives.</summary>
    public static string RootDirectory { get => Folders.Root; set => Folders.Root = value; }

    /// <summary>The store for a server, shared by everything that asks for it.</summary>
    public static PlayerHistoryStore For(string serverId) =>
        For(serverId, directory => new PlayerHistoryStore(directory));

    /// <summary>As <see cref="For(string)"/>, saying how one is built: for the test.</summary>
    internal static PlayerHistoryStore For(string serverId, Func<string, PlayerHistoryStore> open) =>
        Folders.For(serverId, open);

    /// <summary>Whether a store has been opened for this server, which is a thing tests check.</summary>
    /// <remarks>
    /// Opening one starts a timer and takes a place in a process-wide table, so the things that
    /// only want to look at a server — showing how much it takes on disk, say — must not do it.
    /// Nothing outside a test has any business asking.
    /// </remarks>
    internal static bool IsOpen(string serverId) => Folders.IsOpen(serverId);

    /// <summary>The players kept per server; a tenth more may pile up before they are trimmed.</summary>
    public const int DefaultMaxPlayers = 2000;

    private readonly int _maxPlayers;
    private readonly object _lock = new();
    private readonly string _directory;
    private readonly PlayerEventLog _events;

    /// <summary>What was said as the server. Not in <see cref="_events"/>: a player can be called Server.</summary>
    private readonly PlayerEventLog _said;
    private const string SaidKey = "server";
    private int? _saidCount;

    private readonly Func<PlayerHistorySettings> _settings;
    private readonly Func<DateTime> _utcNow;
    private readonly Timer _saveTimer;
    private Index _index;
    private bool _dirty;

    // Only while importing: the events already on disk, per player, so the same line is not added twice.
    private Dictionary<string, HashSet<string>>? _importSeen;

    public PlayerHistoryStore(string directory, Func<PlayerHistorySettings>? settings = null,
        Func<DateTime>? utcNow = null, int maxPlayers = DefaultMaxPlayers)
    {
        _maxPlayers = maxPlayers;
        _directory = directory;
        _events = new PlayerEventLog(directory);
        _said = new PlayerEventLog(directory, "said");
        _settings = settings ?? (() => PlayerHistoryPreferences.Current.Clamped());
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _index = LoadIndex();
        _saveTimer = new Timer(_ => Flush(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    private string IndexPath => Path.Combine(_directory, "index.json");

    // --- Recording ---

    /// <summary>Records something a player did at <paramref name="atUtc"/>.</summary>
    public void Record(PlayerEvent e, DateTime atUtc)
    {
        if (!IsName(e.Player)) return;

        lock (_lock)
        {
            var settings = _settings();
            if (!settings.Enabled) return;
            if (e.Kind == PlayerEventKind.Chat && !settings.RecordChat) return;
            if (atUtc < _utcNow() - TimeSpan.FromDays(settings.RetentionDays)) return;

            var key = Key(e.Player);
            var text = e.Text is { Length: > MaxText } longText ? longText[..MaxText] : e.Text;
            var line = PlayerEventLog.Serialize(atUtc, e.Kind, text);

            if (_importSeen is not null)
            {
                if (!_importSeen.TryGetValue(key, out var seen))
                    _importSeen[key] = seen = _events.Lines(key).ToHashSet(StringComparer.Ordinal);
                if (!seen.Add(line)) return;
            }

            var rec = GetOrAdd(key, e.Player);
            rec.Apply(e.Kind, atUtc);
            _dirty = true;   // the summary changed even if the event line below cannot be written
            DeleteEventsOf(TrimPlayers(keep: key, slack: _maxPlayers / 10));

            if (!_events.TryAppend(key, line)) return;
            rec.EventCount++;
            if (rec.EventCount > settings.MaxEventsPerPlayer * 5 / 4) Compact(key, rec,
                settings.MaxEventsPerPlayer, null);
        }
    }

    /// <summary>
    /// Keeps something said as the server, with the limits of a player's chat, so that a conversation
    /// read back later has both halves.
    /// </summary>
    public void RecordServerMessage(string text, DateTime atUtc)
    {
        lock (_lock)
        {
            var settings = _settings();
            if (!settings.Enabled || !settings.RecordChat) return;

            _saidCount ??= _said.Lines(SaidKey).Count();
            var kept = text.Length > MaxText ? text[..MaxText] : text;
            if (!_said.TryAppend(SaidKey, PlayerEventLog.Serialize(atUtc, PlayerEventKind.Chat, kept))) return;
            _saidCount++;
            if (_saidCount > settings.MaxEventsPerPlayer * 5 / 4) CompactSaid(settings.MaxEventsPerPlayer, null);
        }
    }

    /// <summary>
    /// Remembers a player's UUID, which is what the server's own statistics are filed under.
    /// </summary>
    public void RecordUuid(string player, string uuid)
    {
        if (!IsName(player)) return;
        lock (_lock)
        {
            if (!_settings().Enabled) return;
            var rec = GetOrAdd(Key(player), player);
            if (rec.Uuid == uuid) return;
            rec.Uuid = uuid;
            _dirty = true;
            DeleteEventsOf(TrimPlayers(keep: Key(player), slack: _maxPlayers / 10));
        }
    }

    /// <summary>
    /// Ends every session still open: the server stopped or crashed without saying who left.
    /// </summary>
    /// <param name="atUtc">When they ended; null means each player's own last event, for a log that just
    /// stops.</param>
    public void CloseOpenSessions(DateTime? atUtc) => CloseOpenSessions(null, atUtc);

    /// <summary>The same, for only these players; null means everyone.</summary>
    public void CloseOpenSessions(IEnumerable<string>? players, DateTime? atUtc)
    {
        lock (_lock)
        {
            var only = players?.Where(IsName).Select(Key).ToHashSet(StringComparer.Ordinal);
            foreach (var (key, rec) in _index.Players.Where(p => p.Value.OpenSince is not null).ToList())
            {
                if (only is not null && !only.Contains(key)) continue;
                rec.CloseSession(atUtc);
                _dirty = true;
            }
        }
        Flush();
    }

    // --- Importing old logs ---

    /// <summary>Whether this server's old logs have already been imported.</summary>
    public bool Imported
    {
        get { lock (_lock) return _index.Imported; }
    }

    /// <summary>From here until <see cref="EndImport"/>, a line already stored is not stored again.</summary>
    public void BeginImport()
    {
        lock (_lock) _importSeen = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
    }

    /// <summary>Marks the import done, so it never runs again for this server.</summary>
    public void EndImport()
    {
        lock (_lock)
        {
            _importSeen = null;
            _index.Imported = true;
            _dirty = true;
        }
        Flush();
        ImportEnded?.Invoke();
    }

    /// <summary>The old logs have just been read in. Raised on the thread that read them.</summary>
    public event Action? ImportEnded;

    // --- Reading ---

    /// <summary>A copy of every player's summary.</summary>
    public IReadOnlyList<PlayerRecord> Players()
    {
        lock (_lock) return _index.Players.Values.Select(r => r.Copy()).ToList();
    }

    /// <summary>A copy of one player's summary, or null.</summary>
    public PlayerRecord? Get(string player)
    {
        if (!IsName(player)) return null;
        lock (_lock) return _index.Players.TryGetValue(Key(player), out var r) ? r.Copy() : null;
    }

    /// <summary>One player's events, newest first.</summary>
    /// <remarks>
    /// Sorted rather than read backwards: an import can add older events after newer live ones, and
    /// a file this small (a few hundred lines at most) costs nothing to sort.
    /// </remarks>
    public IReadOnlyList<StoredEvent> Events(string player)
    {
        if (!IsName(player)) return Array.Empty<StoredEvent>();
        lock (_lock)
        {
            return _events.Read(Key(player))
                .OrderByDescending(e => e.At)
                .ToList();
        }
    }

    /// <summary>
    /// The last <paramref name="max"/> things said, and who came and went between them, oldest first.
    /// </summary>
    /// <remarks>
    /// One player's file at a time, letting go of the lock in between: the thread reading the server's
    /// output waits on it. Whoever was last seen before the oldest line already in hand has nothing to
    /// add, so a server that knows thousands of players does not have thousands of files read.
    /// </remarks>
    public IReadOnlyList<ChatEntry> RecentChat(int max)
    {
        List<StoredEvent> said;
        lock (_lock) said = _said.Read(SaidKey).ToList();
        var found = Newest(said.Select(e => new ChatEntry(e.At, ChatEntryKind.Said, null, e.Text ?? "")), max);

        foreach (var player in Players().OrderByDescending(p => p.LastSeen ?? DateTime.MinValue))
        {
            if (found.Count >= max && (player.LastSeen ?? DateTime.MinValue) < found[0].At) break;

            List<StoredEvent> events;
            lock (_lock) events = _events.Read(Key(player.Name)).ToList();
            found = Newest(found.Concat(events.Select(e => ChatEntry.From(e, player.Name)).OfType<ChatEntry>()), max);
        }
        return found;
    }

    /// <remarks>Times are kept to the second, and within one the server is more likely the one answering.</remarks>
    private static List<ChatEntry> Newest(IEnumerable<ChatEntry> entries, int max) =>
        entries.OrderBy(e => e.At).ThenBy(e => e.Who is null).TakeLast(max).ToList();

    // --- Forgetting ---

    /// <summary>
    /// A player was forgotten, or everyone when it is null: whatever still shows what they said must
    /// stop. Raised on the thread that asked.
    /// </summary>
    public event Action<string?>? Forgotten;

    /// <summary>Forgets one player completely.</summary>
    public void Clear(string player)
    {
        if (!IsName(player)) return;
        lock (_lock)
        {
            var key = Key(player);
            _index.Players.Remove(key);
            _events.Delete(key);
            _dirty = true;
        }
        Flush();
        Forgotten?.Invoke(player);
    }

    /// <summary>Forgets every player of this server. Imported logs are not imported again.</summary>
    public void ClearAll()
    {
        lock (_lock)
        {
            _index = new Index { Imported = true };
            _events.DeleteAll();
            _said.DeleteAll();
            _saidCount = 0;
            _dirty = true;
        }
        Flush();
        Forgotten?.Invoke(null);
    }

    /// <summary>
    /// Drops what the settings no longer allow: events past the retention, players not seen within
    /// it, and anything over the per-player limit.
    /// </summary>
    public void Prune()
    {
        List<string> trimmed;
        lock (_lock)
        {
            var settings = _settings();
            var cutoff = _utcNow() - TimeSpan.FromDays(settings.RetentionDays);

            foreach (var (key, rec) in _index.Players.ToList())
            {
                if ((rec.LastSeen ?? rec.FirstSeen ?? DateTime.MinValue) < cutoff && rec.OpenSince is null)
                {
                    _index.Players.Remove(key);
                    _events.Delete(key);
                    _dirty = true;
                    continue;
                }
                Compact(key, rec, settings.MaxEventsPerPlayer, cutoff);
            }
            CompactSaid(settings.MaxEventsPerPlayer, cutoff);
            trimmed = TrimPlayers(keep: null, slack: 0);
        }
        // Outside the lock: a history already swollen means thousands of files, and the thread
        // reading the server's output waits on the lock, with the server waiting on that thread.
        DeleteEventsOf(trimmed);
        Flush();
    }

    /// <summary>
    /// Once there are more than the limit plus <paramref name="slack"/>, forgets down to the limit:
    /// whoever is not on the server first, then the least time played, the fewest messages and the
    /// longest unseen. Under <see cref="_lock"/>.
    /// </summary>
    /// <param name="keep">The player being recorded right now, never the one forgotten.</param>
    /// <param name="slack">Room above the limit, so the sorting is not done for every new name.</param>
    /// <returns>Who was forgotten, whose events <see cref="DeleteEventsOf"/> still has to delete.</returns>
    private List<string> TrimPlayers(string? keep, int slack)
    {
        if (_index.Players.Count <= _maxPlayers + slack) return [];

        var leaving = _index.Players
            .Where(p => p.Key != keep)
            .OrderBy(p => p.Value.OpenSince is not null)
            .ThenBy(p => p.Value.SecondsPlayed)
            .ThenBy(p => p.Value.Messages)
            .ThenBy(p => p.Value.LastSeen ?? DateTime.MinValue)
            .Take(_index.Players.Count - _maxPlayers)
            .Select(p => p.Key)
            .ToList();

        foreach (var key in leaving)
        {
            _index.Players.Remove(key);
            _importSeen?.Remove(key);
        }
        _dirty = true;
        return leaving;
    }

    /// <summary>Deletes the events of forgotten players, one at a time so the lock is never held long.</summary>
    private void DeleteEventsOf(List<string> keys)
    {
        foreach (var key in keys)
        {
            lock (_lock)
            {
                // Back since it was forgotten: the file is theirs again.
                if (!_index.Players.ContainsKey(key)) _events.Delete(key);
            }
        }
    }

    /// <summary>Compacts a player's events and keeps the count of them. Under <see cref="_lock"/>.</summary>
    private void Compact(string key, PlayerRecord rec, int max, DateTime? cutoff)
    {
        // A refused rewrite leaves the count as it was, so the next record tries again.
        if (_events.Compact(key, max, cutoff) is not { } result) return;
        if (result.Rewritten) _dirty = true;
        rec.EventCount = result.Count;
    }

    /// <summary>The same for what was said as the server. Under <see cref="_lock"/>.</summary>
    private void CompactSaid(int max, DateTime? cutoff)
    {
        if (_said.Compact(SaidKey, max, cutoff) is { } result) _saidCount = result.Count;
    }

    // --- Disk ---

    /// <summary>Writes the index if anything changed. Called on a timer, on stop and on exit.</summary>
    public void Flush()
    {
        lock (_lock)
        {
            if (!_dirty) return;
            try
            {
                Directory.CreateDirectory(_directory);
                var tmp = IndexPath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_index, IndexJson), PlayerEventLog.Utf8);
                File.Move(tmp, IndexPath, overwrite: true);
                _dirty = false;
            }
            catch
            {
                // Best-effort, like the console log: tried again on the next tick.
            }
        }
    }

    public void Dispose()
    {
        _saveTimer.Dispose();
        Flush();
    }

    /// <summary>Writes every open store's index. Called when the app exits.</summary>
    public static void FlushAll()
    {
        foreach (var store in Folders.Opened) store.Flush();
    }

    /// <summary>How much every server's history takes on disk, in bytes.</summary>
    public static long SizeOnDisk() => BytesIn(RootDirectory);

    /// <summary>
    /// How much one server's history takes on disk, in bytes, without opening its store.
    /// </summary>
    /// <remarks>
    /// What the server's own configuration shows beside its "forget this server's players" button —
    /// a total across every server would be the wrong number next to a button that deletes one of
    /// them. Deliberately static: merely looking at a size must not create a store, and so a folder,
    /// for a server whose history nobody has ever opened.
    /// </remarks>
    public static long SizeOf(string serverId) => BytesIn(Folders.PathOf(serverId));

    /// <summary>How much this store's own folder takes on disk, in bytes.</summary>
    public long DirectorySize() => BytesIn(_directory);

    private static long BytesIn(string directory)
    {
        try
        {
            return Directory.Exists(directory)
                ? new DirectoryInfo(directory).EnumerateFiles("*", SearchOption.AllDirectories)
                    .Sum(f => f.Length)
                : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>Forgets every player of every server.</summary>
    public static void ClearEverything()
    {
        foreach (var store in Folders.Opened) store.ClearAll();
        Folders.DeleteNotOpen();
    }

    /// <summary>
    /// Deletes the history of servers that are no longer in the app and have not been touched within
    /// the retention period. A server removed and added back straight away keeps nothing either way —
    /// it gets a new id — so there is no reason to keep these for ever.
    /// </summary>
    public static void PruneOrphans(IEnumerable<string> liveServerIds, DateTime utcNow, int retentionDays)
    {
        var cutoff = utcNow - TimeSpan.FromDays(retentionDays);
        Folders.DeleteOrphans(liveServerIds, folder => LastWrittenUtc(folder) < cutoff);
    }

    /// <summary>When anything in the folder was last written; the earliest possible when it holds nothing.</summary>
    private static DateTime LastWrittenUtc(string folder) =>
        new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)
            .Select(f => f.LastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max();

    // --- Helpers ---

    private const int MaxText = 256;   // Minecraft's own chat limit

    private static readonly JsonSerializerOptions IndexJson = new() { WriteIndented = false };

    private sealed class Index
    {
        public int Version { get; set; } = 1;
        public bool Imported { get; set; }
        public Dictionary<string, PlayerRecord> Players { get; set; } = new(StringComparer.Ordinal);
    }

    private PlayerRecord GetOrAdd(string key, string name)
    {
        if (!_index.Players.TryGetValue(key, out var rec))
            _index.Players[key] = rec = new PlayerRecord();
        rec.Name = name;   // the spelling the player uses now
        return rec;
    }

    private Index LoadIndex()
    {
        try
        {
            if (File.Exists(IndexPath) &&
                JsonSerializer.Deserialize<Index>(File.ReadAllText(IndexPath, PlayerEventLog.Utf8), IndexJson) is { } loaded)
            {
                loaded.Players = new Dictionary<string, PlayerRecord>(loaded.Players, StringComparer.Ordinal);
                return loaded;
            }
        }
        catch (Exception ex)
        {
            Safe.Note("Players", "the player history index could not be read, starting it over", ex);
            // A damaged index starts over rather than taking the Players tab down with it.
        }
        return new Index();
    }

    /// <summary>
    /// The file and index key: the name in lower case. Names are ASCII letters, digits and _, behind
    /// Floodgate's prefix for a Bedrock player of a Java server; on a Bedrock server they are Xbox names.
    /// What cannot be in a file name is written out (<see cref="PlayerNames.FileKey"/>).
    /// </summary>
    private static string Key(string player) => PlayerNames.FileKey(player);

    // Also what keeps a name from ever becoming a path: nothing but [A-Za-z0-9_], behind at most a
    // short Floodgate prefix with no separator in it, or an Xbox name, which has no dot nor separator
    // either, reaches Key(). ".." and "../x" do not pass.
    // Which prefix a given server uses was already checked by whoever read the line; the store
    // keeps names from every server and only has to hold the shape.
    private static bool IsName(string? player) => PlayerNames.IsStorable(player) || XboxNames.IsValid(player);
}
