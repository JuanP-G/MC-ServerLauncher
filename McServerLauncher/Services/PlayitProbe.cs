namespace McServerLauncher.Services;

/// <summary>
/// The player Playit itself sends to the servers behind its tunnels.
/// </summary>
/// <remarks>
/// <para>
/// An account called <c>PlayitProbe</c> joins every few hours to see which resource packs a server offers
/// and look for malware in them. Nobody is behind it, so it is no news that it joined, it does not keep an
/// empty server up and it does not wake a sleeping one.
/// </para>
/// <para>
/// It is told apart by its name alone, which on a server with <c>online-mode=false</c> anybody can use. So
/// it is never hidden: the player list, the history and the console still show it. Nor is it kept out:
/// what Playit does about a server that refuses it is not known.
/// </para>
/// </remarks>
public static class PlayitProbe
{
    /// <summary>The name it plays under.</summary>
    public const string Name = "PlayitProbe";

    /// <summary>Whether that player is Playit's and not a person.</summary>
    public static bool Is(string? player) => string.Equals(player, Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>How many of the players on are people.</summary>
    public static int PeopleIn(IEnumerable<string> players) => players.Count(p => !Is(p));

    /// <summary>
    /// How many people a server's own count leaves, knowing who the console showed; null when it gave none.
    /// </summary>
    /// <param name="online">What the server said, which counts the probe like any other player.</param>
    /// <param name="players">The players the console showed joining.</param>
    public static int? PeopleIn(int? online, IEnumerable<string> players) =>
        online is > 0 && players.Any(Is) ? online - 1 : online;
}
