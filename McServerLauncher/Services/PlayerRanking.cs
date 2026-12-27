namespace McServerLauncher.Services;

/// <summary>A player's place in something, out of how many.</summary>
public sealed record RankedAt(int Place, int Of);

/// <summary>What a server's players are compared in, and where one of them stands.</summary>
public sealed record PlayerStanding(RankedAt PlayTime, RankedAt Mined, RankedAt MobKills, RankedAt Deaths,
    RankedAt Distance);

/// <summary>Where a player stands among everybody the world has statistics for.</summary>
public static class PlayerRanking
{
    /// <summary>
    /// How many players are read. Each is a file, and a profile is opened with a click: past this many
    /// there is no place to say.
    /// </summary>
    internal const int MaxPlayers = 500;

    /// <summary>Null when there is nobody to compare with, or too many.</summary>
    public static PlayerStanding? Read(string serverFolder, PlayerStats own)
    {
        var files = PlayerDataFiles.All(serverFolder, PlayerDataKind.Stats);
        if (files.Count is < 2 or > MaxPlayers) return null;

        var everyone = files.AsParallel()
            .Select(path => PlayerStatsReader.Parse(PlayerDataFiles.ReadText(path)))
            .OfType<PlayerStats>().ToList();
        return everyone.Count < 2 ? null : Among(everyone, own);
    }

    /// <remarks>Players level with each other share a place, as in any ranking.</remarks>
    internal static PlayerStanding Among(IReadOnlyCollection<PlayerStats> everyone, PlayerStats own)
    {
        RankedAt In(Func<PlayerStats, long> what)
        {
            var mine = what(own);
            return new RankedAt(everyone.Count(other => what(other) > mine) + 1, everyone.Count);
        }

        return new PlayerStanding(In(s => s.PlayTicks), In(s => s.BlocksMined), In(s => s.MobKills),
            In(s => s.Deaths), In(s => s.DistanceCm));
    }
}
