using System.Text.RegularExpressions;

namespace McServerLauncher.Services;

/// <summary>One file of a world that the server holds still, and how much of it may be copied.</summary>
/// <param name="Path">Its path inside <c>worlds/</c>, with <c>/</c>: <c>My world/db/000003.log</c>.</param>
/// <param name="Length">
/// How many bytes belong to the copy. The server goes on appending to its database while it is held,
/// so what comes after is newer than the rest and must be left out.
/// </param>
internal sealed record BedrockSavedFile(string Path, long Length);

/// <summary>
/// Reads the console of Mojang's Bedrock server, which has a log prefix of its own.
/// </summary>
/// <remarks>
/// <para>Captured from version 1.26.71.1 run through a pipe:</para>
/// <code>
/// NO LOG FILE! - setting up server logging...
/// [2026-12-24 16:35:46:417 INFO] Server started.
/// [2026-12-24 16:35:46:417 WARN]
/// Alternatively, the allow list can be turned off by typing allowlist off
/// [2026-12-24 16:35:57:064 INFO] Data saved. Files are now ready to be copied.
/// </code>
/// <para>
/// There is no colon after the bracket, which is what every detector in the app looks for, so each
/// line is rewritten once, where it arrives: <c>[16:35:46 INFO]: Server started.</c>
/// </para>
/// <para>
/// <strong>Who joins and leaves is not taken from it.</strong> Those lines have not been seen with a
/// real client, and a guess would have the idle timer stop a server with people on it: see
/// <see cref="ServerProcessManager.PlayerTrackingReliable"/>. The server is asked instead
/// (<see cref="BedrockPlayerCount"/>), and what others say those lines are like is only a reason to ask
/// sooner (<see cref="ParsePlayer"/>).
/// </para>
/// </remarks>
internal static partial class BedrockConsole
{
    private const string ReadyMessage = "Server started.";

    /// <summary>Rewrites a line of the server's into the shape the rest of the app reads.</summary>
    internal static string Normalize(string line)
    {
        var match = Prefix().Match(line);
        if (match.Success)
            return $"[{match.Groups["time"].Value} {match.Groups["level"].Value}]: {match.Groups["message"].Value}";

        // A bare line must never pass for somebody joining or leaving: indented, what stands before
        // the marker is no longer a name. Same rule as PumpkinConsole.
        return line.Contains(" joined the game", StringComparison.Ordinal)
               || line.Contains(" left the game", StringComparison.Ordinal)
            ? "  " + line
            : line;
    }

    /// <summary>Whether a normalised line is the server saying it accepts players.</summary>
    internal static bool IsReady(string line) => ConsoleLineClassifier.MessageBody(line) == ReadyMessage;

    /// <summary>
    /// The version a normalised line says the server is, as Mojang's list writes it, and whether it is a
    /// Preview; null when the line does not say. A Preview calls itself <c>1.27.0-beta22</c>, and the list
    /// calls that build <c>1.27.0.22</c>.
    /// </summary>
    internal static (string Version, bool Preview)? ParseVersion(string line)
    {
        if (ConsoleLineClassifier.MessageBody(line) is not { } body || Version().Match(body) is not { Success: true } said)
            return null;
        var beta = said.Groups["beta"];
        return (said.Groups["version"].Value + (beta.Success ? "." + beta.Value : string.Empty), beta.Success);
    }

    [GeneratedRegex(@"^Version: (?<version>\d+(?:\.\d+){2,3})(?:-beta(?<beta>\d+))?$")]
    private static partial Regex Version();

    /// <summary>
    /// Who a normalised line says has come or gone, with their account when it has one; null when it is
    /// about nobody.
    /// </summary>
    /// <remarks>
    /// <c>Player connected: Marta Craft, xuid: 2535…</c>, as server owners quote it: not captured by us.
    /// Nothing may depend on it being right.
    /// </remarks>
    internal static (string Name, string? Account)? ParsePlayer(string line)
    {
        if (ConsoleLineClassifier.MessageBody(line) is not { } body || PlayerLine().Match(body) is not { Success: true } said)
            return null;
        var name = said.Groups["name"].Value.Trim();
        if (!XboxNames.IsValid(name)) return null;
        var account = said.Groups["xuid"].Value;
        return (name, BedrockPermissions.IsAccount(account) ? account : null);
    }

    [GeneratedRegex(@"^Player (?:connected|disconnected|Spawned): (?<name>[^,:]+?),? xuid: (?<xuid>\d*)(?:, .*)?$")]
    private static partial Regex PlayerLine();

    /// <summary>Whether a normalised line announces the list of files to copy, which is the next line.</summary>
    internal static bool IsSaveReady(string line) =>
        ConsoleLineClassifier.MessageBody(line)?.StartsWith("Data saved.", StringComparison.Ordinal) == true;

    /// <summary>
    /// The files in the answer to <c>save query</c>, or null when the line is not that list.
    /// </summary>
    /// <remarks>
    /// <c>World/db/000003.log:575, World/level.dat:3059</c>. A world's name may hold commas and
    /// spaces but never a colon, so the length is what ends each entry. All of the line or none of
    /// it: a list understood in part would make a backup with part of a world.
    /// </remarks>
    internal static IReadOnlyList<BedrockSavedFile>? ParseSavedFiles(string line)
    {
        var files = new List<BedrockSavedFile>();
        var at = 0;
        line = line.Trim();
        while (at < line.Length)
        {
            var match = SavedFile().Match(line, at);
            if (!match.Success || !long.TryParse(match.Groups["length"].Value, out var length)) return null;
            files.Add(new BedrockSavedFile(match.Groups["path"].Value, length));
            at += match.Length;
        }
        return files.Count > 0 ? files : null;
    }

    // "[2026-12-24 16:35:46:417 WARN]" on its own is an empty line of a banner: no space follows.
    [GeneratedRegex(@"^\[\d{4}-\d{2}-\d{2} (?<time>\d{2}:\d{2}:\d{2}):\d{1,3} (?<level>[A-Z]+)\] ?(?<message>.*)$")]
    private static partial Regex Prefix();

    [GeneratedRegex(@"\G(?<path>[^:]+/[^:]+):(?<length>\d+)(?:, |$)")]
    private static partial Regex SavedFile();
}

/// <summary>Follows the console for the answer to <c>save query</c>, which takes two lines.</summary>
/// <remarks>Fed every line of standard output, in order, from the one thread that reads it.</remarks>
internal sealed class BedrockSaveReader
{
    private bool _listIsNext;

    /// <summary>The files ready to be copied, on the line that lists them; null on every other.</summary>
    internal IReadOnlyList<BedrockSavedFile>? Read(string normalized)
    {
        var expected = _listIsNext;
        _listIsNext = BedrockConsole.IsSaveReady(normalized);
        return expected ? BedrockConsole.ParseSavedFiles(normalized) : null;
    }
}
