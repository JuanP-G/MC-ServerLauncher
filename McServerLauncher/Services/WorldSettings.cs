using System.Globalization;

namespace McServerLauncher.Services;

/// <summary>
/// The rules a single-player world was played with, as a server has to be told them.
/// </summary>
/// <remarks>
/// A server does not take these from the world: its <c>server.properties</c> wins, and what is missing
/// there is the default. Measured on a real one, a Creative and Peaceful world came up in Survival with
/// monsters. So they are written before the first start.
/// </remarks>
internal static class WorldSettings
{
    internal static readonly string[] GameModes = { "survival", "creative", "adventure", "spectator" };
    internal static readonly string[] Difficulties = { "peaceful", "easy", "normal", "hard" };

    /// <summary>The keys that keep the world's rules on a server of <paramref name="gameVersion"/>.</summary>
    public static Dictionary<string, string> ToProperties(SinglePlayerWorld world, string gameVersion)
    {
        // Before 1.14 both are numbers, and a name is read as the default.
        var names = WorldVersionOrder.Number(gameVersion) is not { } version || version >= new Version(1, 14, 0);

        var properties = new Dictionary<string, string>
        {
            ["gamemode"] = Value(GameModes, world.GameMode, names),
            ["hardcore"] = world.Hardcore ? "true" : "false",
            // Always on in single-player and off by default on a server: whatever the player built with
            // them would stop working. From 1.21.11 it is a rule of the world and this line is ignored.
            ["enable-command-block"] = "true"
        };
        if (world.Difficulty is { } difficulty) properties["difficulty"] = Value(Difficulties, difficulty, names);
        return properties;
    }

    private static string Value(string[] all, int index, bool name)
    {
        index = index >= 0 && index < all.Length ? index : 0;
        return name ? all[index] : index.ToString(CultureInfo.InvariantCulture);
    }
}
