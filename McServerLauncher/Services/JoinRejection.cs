namespace McServerLauncher.Services;

/// <summary>Why a server turned a player away before letting them in.</summary>
public enum JoinRejectionReason
{
    /// <summary>The whitelist is on and they are not on it.</summary>
    NotWhitelisted,

    /// <summary>The player is banned.</summary>
    Banned,

    /// <summary>Their address is banned, which lifting the ban on the name does not undo.</summary>
    AddressBanned,

    /// <summary>There is no room.</summary>
    ServerFull,

    /// <summary>Mojang does not recognise their session: signed out, or not a bought copy.</summary>
    UnverifiedName,

    /// <summary>Mojang could not be asked, which is nobody's fault here.</summary>
    AuthenticationDown,

    /// <summary>The server has a mod loader, or mods, that the player's game does not.</summary>
    MissingMods
}

/// <summary>A player who was turned away.</summary>
/// <param name="Player">Who, as the server wrote it: always a name that is safe in a command.</param>
/// <param name="Reason">Why.</param>
public sealed record JoinRejection(string Player, JoinRejectionReason Reason);

/// <summary>
/// Recognises, in the server's console, a player it did not let in.
/// </summary>
/// <remarks>
/// <para>
/// The server logs it as <c>Ana (/203.0.113.7:51880) lost connection: The server is full!</c>, or with
/// the player's UUID in the parentheses when it gets as far as checking mods. The parentheses are what
/// tells it from somebody already playing (<c>Ana lost connection: Timed out</c>). A line starting with
/// <c>Disconnecting</c> says the same thing first and is not read, or everything would count twice.
/// </para>
/// <para>
/// <b>A wrong Minecraft version is not here because the server does not log it</b>: the client is sent
/// away during the handshake, before it has said who it is, and the console shows nothing (checked on
/// Vanilla and Fabric 26.2, with an older client and a newer one).
/// </para>
/// <para>
/// The IP address in the line is dropped here, so nothing that shows or keeps a rejection has it.
/// The reasons are the server's own English texts whatever the language of the computer: a dedicated
/// server only carries en_us.
/// </para>
/// </remarks>
public static class JoinRejectionParser
{
    private const string LostConnection = ") lost connection: ";

    // By how the reason starts: a ban goes on with why, on lines of their own.
    private static readonly (string Start, JoinRejectionReason Reason)[] Reasons =
    [
        ("You are not white-listed on this server", JoinRejectionReason.NotWhitelisted),
        ("You are banned from this server", JoinRejectionReason.Banned),
        ("Your IP address is banned from this server", JoinRejectionReason.AddressBanned),
        ("The server is full", JoinRejectionReason.ServerFull),
        ("Failed to verify username", JoinRejectionReason.UnverifiedName),
        ("Authentication servers are down", JoinRejectionReason.AuthenticationDown),
        ("This server requires Fabric", JoinRejectionReason.MissingMods),
        ("You are trying to connect to a server that is running NeoForge, but you are not", JoinRejectionReason.MissingMods),
    ];

    /// <summary>Who was turned away in <paramref name="line"/> and why, or null.</summary>
    /// <param name="line">The line as the server wrote it.</param>
    /// <param name="floodgatePrefix">What this server's Floodgate puts in front of a Bedrock name.</param>
    public static JoinRejection? Parse(string line, string floodgatePrefix = PlayerNames.DefaultFloodgatePrefix)
    {
        // The reason of a ban is typed by whoever banned and comes on a line without a prefix, so
        // "Reason: x]: Ana (/1.2.3.4:5) lost connection: The server is full!" must not count.
        if (!ConsoleLineClassifier.HasLogPrefix(line)
            || ConsoleLineClassifier.MessageBody(line) is not { } body) return null;

        // Cut at the first space, not at the marker: nothing a player types comes before it, and a name
        // with anything odd in it (the server accepts "a!b:c") is refused below.
        var space = body.IndexOf(' ');
        if (space <= 0 || space + 1 >= body.Length || body[space + 1] != '(') return null;

        var name = body[..space];
        if (!PlayerNames.IsOnServer(name, floodgatePrefix)) return null;

        var close = body.IndexOf(')', space);
        if (close < 0 || string.CompareOrdinal(body, close, LostConnection, 0, LostConnection.Length) != 0) return null;

        var said = body.AsSpan(close + LostConnection.Length);
        foreach (var (start, reason) in Reasons)
            if (said.StartsWith(start, StringComparison.Ordinal)) return new JoinRejection(name, reason);

        return null;
    }
}
