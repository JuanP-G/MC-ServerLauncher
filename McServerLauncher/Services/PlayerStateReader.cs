using System.IO;

namespace McServerLauncher.Services;

/// <summary>How a player was when the world was last saved.</summary>
/// <param name="SavedUtc">When that was.</param>
/// <param name="Level">Their experience level.</param>
/// <param name="Health">Health in half hearts, out of 20 unless something raises it.</param>
/// <param name="Food">Hunger, out of 20.</param>
/// <param name="GameMode">0 survival, 1 creative, 2 adventure, 3 spectator.</param>
/// <param name="Dimension">The dimension's id, or null when the file does not say it in a way known here.</param>
/// <param name="X">Blocks east.</param>
/// <param name="Y">Height.</param>
/// <param name="Z">Blocks south.</param>
public sealed record PlayerState(DateTime SavedUtc, int Level, double Health, int Food, int GameMode,
    string? Dimension, int X, int Y, int Z);

/// <summary>Reads how a player is out of the file the world keeps for them.</summary>
/// <remarks>
/// The server writes it when they leave and at every save of the world, so while they play it is some
/// minutes behind. That is why it carries its date.
/// </remarks>
public static class PlayerStateReader
{
    public static PlayerState? Read(string serverFolder, string? uuid)
    {
        foreach (var path in PlayerDataFiles.Of(serverFolder, uuid, PlayerDataKind.State))
            if (ReadFile(path) is { } state) return state;
        return null;
    }

    internal static PlayerState? ReadFile(string path)
    {
        var values = NbtReader.ReadRoot(path, "XpLevel", "Health", "foodLevel", "playerGameType", "Dimension", "Pos");
        // Without these it is not the file of a player.
        if (!values.TryGetValue("Health", out var health) || health is not double hearts
            || !values.TryGetValue("Pos", out var pos) || pos is not double[] { Length: 3 } at) return null;

        int Int(string name) => values.TryGetValue(name, out var v) && v is double n ? Whole(n) : 0;
        DateTime saved;
        try { saved = File.GetLastWriteTimeUtc(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }

        return new PlayerState(saved, Int("XpLevel"), hearts, Int("foodLevel"), Int("playerGameType"),
            values.TryGetValue("Dimension", out var where) ? DimensionOf(where) : null,
            Whole(Math.Floor(at[0])), Whole(Math.Floor(at[1])), Whole(Math.Floor(at[2])));
    }

    /// <summary>A name from 1.16 on; a number before.</summary>
    private static string? DimensionOf(object value) => value switch
    {
        string id => id,
        0d => "minecraft:overworld",
        -1d => "minecraft:the_nether",
        1d => "minecraft:the_end",
        _ => null
    };

    private static int Whole(double n) => double.IsNaN(n) ? 0 : (int)Math.Clamp(n, int.MinValue, int.MaxValue);
}
