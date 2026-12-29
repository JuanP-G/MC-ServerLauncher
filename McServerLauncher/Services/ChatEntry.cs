using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>What one line of the chat page is.</summary>
public enum ChatEntryKind
{
    /// <summary>Somebody said something.</summary>
    Said,

    /// <summary>A player came in.</summary>
    Joined,

    /// <summary>A player went.</summary>
    Left
}

/// <summary>One line of a server's conversation: something said, or somebody coming or going.</summary>
/// <param name="At">When, in UTC.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Who">
/// The player, or <see cref="Rcon"/> or <see cref="CommandBlock"/>; null for the server's own console,
/// which is the owner talking.
/// </param>
/// <param name="Text">What was said; empty for a join or a leave.</param>
public sealed record ChatEntry(DateTime At, ChatEntryKind Kind, string? Who, string Text)
{
    /// <summary>Who a message sent through RCON is from. No player can be called this: see <see cref="Read"/>.</summary>
    public const string Rcon = "[Rcon]";

    /// <summary>Who a message from a command block is from.</summary>
    public const string CommandBlock = "[@]";

    /// <summary>What a line of the console adds to the conversation, or null when it adds nothing.</summary>
    /// <param name="line">A line the console has already told apart.</param>
    /// <param name="atUtc">When it arrived.</param>
    /// <param name="online">Who is connected.</param>
    /// <param name="floodgatePrefix">What this server's Floodgate puts in front of a Bedrock name.</param>
    /// <remarks>
    /// Only the two kinds that can be about it are read at all. The launcher's lines and the echo of what
    /// was typed in the console have no log prefix, so a <c>]: </c> inside them would pass for one, and
    /// <c>say x]: &lt;Bob&gt; hi</c> would be Bob talking.
    /// </remarks>
    public static ChatEntry? Read(ConsoleLine line, DateTime atUtc, IReadOnlySet<string> online, string floodgatePrefix)
    {
        if (line.Kind == ConsoleLineKind.Chat)
            return ConsoleLineClassifier.ChatOf(line.Text, online, floodgatePrefix) is { } said
                ? new ChatEntry(atUtc, ChatEntryKind.Said, WhoSaid(line.Text, said.Sender, online), said.Message)
                : null;

        if (line.Kind != ConsoleLineKind.Players) return null;
        return PlayerEventParser.Parse(line.Text, online, floodgatePrefix) is { } e
            ? From(new StoredEvent(atUtc, e.Kind, e.Text), e.Player)
            : null;
    }

    /// <summary>A player's stored event as a line of the conversation, or null for a death or an advancement.</summary>
    internal static ChatEntry? From(StoredEvent e, string player) => e.Kind switch
    {
        PlayerEventKind.Chat => new ChatEntry(e.At, ChatEntryKind.Said, player, e.Text ?? ""),
        PlayerEventKind.Join => new ChatEntry(e.At, ChatEntryKind.Joined, player, ""),
        PlayerEventKind.Leave => new ChatEntry(e.At, ChatEntryKind.Left, player, ""),
        _ => null
    };

    /// <remarks>
    /// On a server that does not check accounts anybody can be called Server, and must not pass for the
    /// owner here: the server never writes its own name between <c>&lt; &gt;</c>, and a player's does.
    /// </remarks>
    private static string? WhoSaid(string line, string sender, IReadOnlySet<string> online)
    {
        if (!ConsoleLineClassifier.IsServerSender(sender) || online.Contains(sender)
            || ConsoleLineClassifier.IsPlayerChat(line)) return sender;
        return sender switch { "Rcon" => Rcon, "@" => CommandBlock, _ => null };
    }
}
