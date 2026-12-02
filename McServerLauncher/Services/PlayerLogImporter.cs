using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace McServerLauncher.Services;

/// <summary>
/// Fills a new player history from the logs the server already kept, once.
/// </summary>
/// <remarks>
/// <para>
/// So the Players tab does not start empty on a server that has been running for months. The server
/// keeps its own logs in <c>logs/</c>: one gzipped file per start or per day
/// (<c>2026-09-18-1.log.gz</c>) and the current one, <c>latest.log</c>. Every line goes through the
/// same <see cref="PlayerEventParser"/> as the live console.
/// </para>
/// <para>
/// A log line carries only the time of day, so the date comes from the file. A gzipped log's name
/// starts with the day it began. <c>latest.log</c> has no date in its name: its last write is the
/// day it ended, and every time the clock goes backwards between two lines a midnight was crossed,
/// so the day it began is that many days earlier.
/// </para>
/// <para>
/// <c>latest.log</c> is skipped while the server runs: the live console is recording those very
/// lines at the same moment.
/// </para>
/// </remarks>
public static partial class PlayerLogImporter
{
    /// <summary>
    /// Imports the server's logs into <paramref name="store"/>, unless that was done already.
    /// </summary>
    /// <returns>How many events were read (duplicates included, those are dropped by the store).</returns>
    public static int ImportOnce(string serverFolder, PlayerHistoryStore store, bool serverRunning,
        CancellationToken ct = default, string floodgatePrefix = PlayerNames.DefaultFloodgatePrefix)
    {
        if (store.Imported) return 0;

        var logs = Path.Combine(serverFolder, "logs");
        var count = 0;

        store.BeginImport();
        try
        {
            if (Directory.Exists(logs))
            {
                foreach (var (file, day) in ArchivedLogs(logs))
                {
                    ct.ThrowIfCancellationRequested();
                    count += ImportLines(ReadLines(file, gzip: true), day, store, floodgatePrefix);
                }

                var latest = Path.Combine(logs, "latest.log");
                if (!serverRunning && File.Exists(latest))
                {
                    // Read twice, once to count the midnights and once to import, rather than kept:
                    // a log can be far bigger than anything worth holding in memory.
                    var endDay = File.GetLastWriteTime(latest).Date;
                    var midnights = Midnights(ReadLines(latest, gzip: false));
                    count += ImportLines(ReadLines(latest, gzip: false), endDay.AddDays(-midnights), store,
                        floodgatePrefix);
                }
            }
        }
        finally
        {
            // Even when nothing was there, or it failed half-way: whatever was read stays, and the
            // import is not attempted again on every start.
            store.EndImport();
        }

        return count;
    }

    /// <summary>
    /// Records the player events in one log, whose first line is on <paramref name="startDay"/>.
    /// </summary>
    internal static int ImportLines(IEnumerable<string> lines, DateTime startDay, PlayerHistoryStore store,
        string floodgatePrefix = PlayerNames.DefaultFloodgatePrefix)
    {
        var online = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var day = startDay.Date;
        TimeSpan? previous = null;
        var count = 0;

        foreach (var line in lines)
        {
            if (TimeOf(line) is not { } time) continue;
            if (previous is { } p && time < p) day = day.AddDays(1);
            previous = time;

            var local = DateTime.SpecifyKind(day + time, DateTimeKind.Local);

            if (PlayerEventParser.UuidOf(line, floodgatePrefix) is { } uuid)
            {
                store.RecordUuid(uuid.Player, uuid.Uuid);
                continue;
            }

            if (PlayerEventParser.Parse(line, online, floodgatePrefix) is not { } e) continue;

            if (e.Kind == PlayerEventKind.Join) online.Add(e.Player);
            else if (e.Kind == PlayerEventKind.Leave) online.Remove(e.Player);

            store.Record(e, local.ToUniversalTime());
            count++;
        }

        // A log that ends with players still on it is a server that stopped or crashed without
        // saying so. Their sessions end at the last thing each of them did — and only theirs: a
        // player on the live server right now must not have their session closed by an old file.
        store.CloseOpenSessions(online, atUtc: null);
        return count;
    }

    /// <summary>How many times the clock goes backwards in a log: the midnights it crosses.</summary>
    internal static int Midnights(IEnumerable<string> lines)
    {
        var count = 0;
        TimeSpan? previous = null;
        foreach (var line in lines)
        {
            if (TimeOf(line) is not { } time) continue;
            if (previous is { } p && time < p) count++;
            previous = time;
        }
        return count;
    }

    /// <summary>
    /// The time at the start of a log line, <c>[12:34:56]</c> or Paper's <c>[12:34:56 INFO]</c>.
    /// </summary>
    internal static TimeSpan? TimeOf(string line)
    {
        var m = LineTime().Match(line);
        if (!m.Success) return null;
        var h = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        var min = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        var s = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        return h < 24 && min < 60 && s < 60 ? new TimeSpan(h, min, s) : null;
    }

    /// <summary>
    /// The server's archived logs, oldest first, with the day each began. A file whose name only looks
    /// like one (a day that does not exist, a number too big) is not a log of the server's: it is
    /// skipped, where it used to stop the whole import and mark it done.
    /// </summary>
    private static IEnumerable<(string File, DateTime Day)> ArchivedLogs(string logs)
    {
        var found = new List<(string File, DateTime Day, int Index)>();
        foreach (var file in Directory.EnumerateFiles(logs, "*.log.gz"))
        {
            var name = ArchiveName().Match(Path.GetFileName(file));
            if (!name.Success) continue;
            if (!DateTime.TryParseExact(name.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var day)) continue;
            if (!int.TryParse(name.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture,
                    out var index)) continue;
            found.Add((file, day, index));
        }
        return found.OrderBy(f => f.Day).ThenBy(f => f.Index).Select(f => (f.File, f.Day));
    }

    /// <summary>
    /// The lines of a log, one at a time. A file that cannot be opened has none, and one that breaks
    /// halfway (a damaged archive) ends where it breaks, with what was read before kept.
    /// </summary>
    private static IEnumerable<string> ReadLines(string path, bool gzip)
    {
        using var file = TryOpen(path);
        if (file is null) yield break;

        using Stream data = gzip ? new GZipStream(file, CompressionMode.Decompress) : file;
        using var reader = new StreamReader(data, Encoding.UTF8);
        while (true)
        {
            string? line = null;
            var broken = false;
            try { line = reader.ReadLine(); }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { broken = true; }

            if (broken || line is null) yield break;
            yield return line;
        }
    }

    private static FileStream? TryOpen(string path)
    {
        try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    [GeneratedRegex(@"^(\d{4}-\d{2}-\d{2})-(\d+)\.log\.gz$")]
    private static partial Regex ArchiveName();

    [GeneratedRegex(@"^\[(\d{2}):(\d{2}):(\d{2})[\] ]")]
    private static partial Regex LineTime();
}
