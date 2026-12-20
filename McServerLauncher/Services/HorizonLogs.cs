using System.IO;
using System.Text;

namespace McServerLauncher.Services;

/// <summary>What Horizon's anticheat and chat filter write down, read for the Protection page.</summary>
public static class HorizonLogs
{
    /// <summary>How much of the end of a record is read: a long-lived server's can be large.</summary>
    private const int TailBytes = 64 * 1024;

    /// <summary>
    /// The path of a record: what <c>server.toml</c> names for <paramref name="table"/>, else Horizon's
    /// own. <c>null</c> when the file turns the record off with <c>log = ""</c>.
    /// </summary>
    /// <param name="folder">The server's folder.</param>
    /// <param name="table"><c>anticheat</c> or <c>chat_filter</c>.</param>
    public static string? PathOf(string folder, string table)
    {
        var toml = PumpkinConfig.Read(HorizonConfig.PathIn(folder));
        var name = toml.TryGetValue(table + ".log", out var set)
            ? set
            : table == "anticheat" ? "logs/anticheat.log" : "logs/chat-filter.log";
        return name.Length == 0 ? null : Path.Combine(folder, name);
    }

    /// <summary>
    /// The last <paramref name="count"/> lines of a record, oldest first; none when there is no record
    /// yet or it cannot be read.
    /// </summary>
    public static IReadOnlyList<string> Tail(string folder, string table, int count = 100)
    {
        try
        {
            if (PathOf(folder, table) is not { } path || !File.Exists(path)) return [];
            // Shared for writing: a running server keeps the file open.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var cut = stream.Length > TailBytes;
            if (cut) stream.Seek(-TailBytes, SeekOrigin.End);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var lines = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.TrimEnd('\r'));
            // The first line of a cut read is only the end of one.
            return lines.Skip(cut ? 1 : 0).TakeLast(count).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException)
        {
            return [];
        }
    }
}
