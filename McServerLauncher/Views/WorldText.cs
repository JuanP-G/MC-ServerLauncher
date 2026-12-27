using System.Globalization;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.Views;

/// <summary>What is said of a world wherever it is shown: its row, its card and the details step.</summary>
internal static class WorldText
{
    private static readonly string[] Modes = { "Gm_Survival", "Gm_Creative", "Gm_Adventure", "Gm_Spectator" };
    private static readonly string[] Difficulties = { "Diff_Peaceful", "Diff_Easy", "Diff_Normal", "Diff_Hard" };

    private const char NoBreak = (char)0xA0;

    /// <summary>
    /// The name the player gave it, with the folder's after it when they differ: the game puts two
    /// worlds with the same name in folders called apart, and it is all that tells them apart here.
    /// </summary>
    public static string Title(SinglePlayerWorld world) =>
        string.IsNullOrWhiteSpace(world.Name) || world.Name == world.FolderName
            ? world.FolderName
            : Localizer.Format("World_NamedFmt", world.Name, world.FolderName);

    /// <summary>"Minecraft 1.21.11 · Supervivencia · 412 MB · jugado el 24/12/2026".</summary>
    public static string Facts(SinglePlayerWorld world)
    {
        // Its level.dat could not be read, so all that is left is what it takes.
        if (world.Problem is WorldProblem.Unreadable or WorldProblem.Bedrock) return ByteSize.Format(world.Size);

        var parts = new List<string>
        {
            world.VersionName is { } version ? Localizer.Format("World_VersionFmt", version)
                : Localizer.Get("World_VersionUnknown"),
            world.Hardcore ? Localizer.Get("World_Hardcore") : Mode(world),
            ByteSize.Format(world.Size)
        };
        if (world.LastPlayed is { } played)
            parts.Add(Localizer.Format("World_PlayedFmt",
                played.ToLocalTime().ToString("d", CultureInfo.CurrentCulture)));
        // Broken between facts and never inside one: a card is narrow, and "412" and "MB" came out apart.
        return string.Join(" · ", parts.Select(p => p.Replace(' ', NoBreak)));
    }

    public static string Mode(SinglePlayerWorld world) =>
        Localizer.Get(Modes[Math.Clamp(world.GameMode, 0, Modes.Length - 1)]);

    public static string Difficulty(SinglePlayerWorld world) =>
        Localizer.Get(Difficulties[Math.Clamp(world.Difficulty ?? 2, 0, Difficulties.Length - 1)]);
}
