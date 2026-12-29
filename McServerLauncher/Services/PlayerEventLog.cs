using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace McServerLauncher.Services;

/// <summary>
/// The events of one server's players on disk: <c>events/&lt;name&gt;.jsonl</c>, one file a player and
/// one short JSON object a line. What the server itself says is kept the same way, in a folder of its own.
/// </summary>
/// <remarks>
/// Takes no lock: <see cref="PlayerHistoryStore"/> calls it under its own, which is what keeps an
/// append, a rewrite and a delete of the same file from crossing.
/// </remarks>
internal sealed class PlayerEventLog
{
    internal static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _folder;

    // Set while writes are failing, so a full disk is logged once rather than at every chat line.
    private bool _failing;

    public PlayerEventLog(string directory, string folder = "events") => _folder = Path.Combine(directory, folder);

    private string PathOf(string key) => Path.Combine(_folder, key + ".jsonl");

    /// <summary>A player's lines as they are in the file; none if it is missing or cannot be read.</summary>
    public IEnumerable<string> Lines(string key)
    {
        var path = PathOf(key);
        if (!File.Exists(path)) return Array.Empty<string>();
        try
        {
            return File.ReadAllLines(path, Utf8).Where(l => l.Length > 0).ToList();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>A player's events in the order of the file, skipping what is not one.</summary>
    public IEnumerable<StoredEvent> Read(string key) => Lines(key).Select(Deserialize).OfType<StoredEvent>();

    /// <summary>Appends one event line. A refused write is survived, never thrown.</summary>
    /// <remarks>
    /// This runs on the server process's output thread, and an exception nobody catches there ends
    /// the whole launcher while the Java process goes on holding the port. A disk that is full, a file
    /// an antivirus has open, a read-only folder: the history loses an event, the server does not.
    /// </remarks>
    public bool TryAppend(string key, string line)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            File.AppendAllText(PathOf(key), line + "\n", Utf8);
            _failing = false;
            return true;
        }
        catch (Exception ex)
        {
            NoteWriteFailure(ex);
            return false;
        }
    }

    /// <summary>
    /// Rewrites a player's events keeping the newest <paramref name="max"/>, none older than the cutoff.
    /// </summary>
    /// <returns>
    /// How many are left and whether the file had to change, or null when the rewrite was refused and
    /// the file is as it was.
    /// </returns>
    public (int Count, bool Rewritten)? Compact(string key, int max, DateTime? cutoff)
    {
        var lines = Lines(key).ToList();
        var kept = lines
            .Select(l => (Line: l, Event: Deserialize(l)))
            .Where(x => x.Event is not null && (cutoff is null || x.Event.At >= cutoff))
            .OrderBy(x => x.Event!.At)
            .Select(x => x.Line)
            .ToList();
        if (kept.Count > max) kept = kept.Skip(kept.Count - max).ToList();

        if (kept.Count == lines.Count) return (kept.Count, false);
        try
        {
            if (kept.Count == 0) FileCleanup.TryDelete(PathOf(key));
            else File.WriteAllText(PathOf(key), string.Join("\n", kept) + "\n", Utf8);
        }
        catch (Exception ex)
        {
            // Same reason as in TryAppend.
            NoteWriteFailure(ex);
            return null;
        }
        return (kept.Count, true);
    }

    public void Delete(string key) => FileCleanup.TryDelete(PathOf(key));

    public void DeleteAll()
    {
        try
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }
        catch { /* a file in use: whatever is left is dropped by the next prune */ }
    }

    private void NoteWriteFailure(Exception ex)
    {
        if (_failing) return;
        _failing = true;
        Safe.Note("Players", "the player history could not be written, carrying on without it", ex);
    }

    private sealed record Line(
        [property: JsonPropertyName("t")] long T,
        [property: JsonPropertyName("k")] string K,
        [property: JsonPropertyName("m")][property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? M);

    private static readonly JsonSerializerOptions LineJson = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>One event as its line in the file.</summary>
    public static string Serialize(DateTime atUtc, PlayerEventKind kind, string? text) =>
        JsonSerializer.Serialize(new Line(new DateTimeOffset(DateTime.SpecifyKind(atUtc, DateTimeKind.Utc))
            .ToUnixTimeSeconds(),
            KindName(kind), text), LineJson);

    private static StoredEvent? Deserialize(string line)
    {
        try
        {
            var l = JsonSerializer.Deserialize<Line>(line, LineJson);
            if (l is null || KindOf(l.K) is not { } kind) return null;
            return new StoredEvent(DateTimeOffset.FromUnixTimeSeconds(l.T).UtcDateTime, kind, l.M);
        }
        catch
        {
            return null;   // a line cut short by a crash is skipped, not fatal
        }
    }

    private static string KindName(PlayerEventKind kind) => kind switch
    {
        PlayerEventKind.Join => "join",
        PlayerEventKind.Leave => "leave",
        PlayerEventKind.Chat => "chat",
        PlayerEventKind.Death => "death",
        _ => "adv"
    };

    private static PlayerEventKind? KindOf(string name) => name switch
    {
        "join" => PlayerEventKind.Join,
        "leave" => PlayerEventKind.Leave,
        "chat" => PlayerEventKind.Chat,
        "death" => PlayerEventKind.Death,
        "adv" => PlayerEventKind.Advancement,
        _ => null
    };
}
