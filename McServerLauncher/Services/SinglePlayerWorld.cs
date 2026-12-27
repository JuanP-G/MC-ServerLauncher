using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>Why a world cannot go on a server as it is.</summary>
public enum WorldProblem
{
    None,

    /// <summary>The game has it open: what is on disk is half of it.</summary>
    InUse,

    /// <summary>Its <c>level.dat</c> is not one: cut short, empty, or something else.</summary>
    Unreadable,

    /// <summary>A Bedrock world, in a format no Java server reads.</summary>
    Bedrock,

    /// <summary>From before Minecraft 1.2: the game converts it when it is opened there, a server does not.</summary>
    TooOld
}

/// <summary>Where the things of the player the world belongs to are.</summary>
public enum OwnerData
{
    /// <summary>The world has no owner: it was made by a server, or never played.</summary>
    None,

    /// <summary>
    /// Inside <c>level.dat</c>, up to 1.21.11. It is what single-player loads, and what a server never reads.
    /// </summary>
    InWorldFile,

    /// <summary>In a file of their own, as every other player's: from 26.1, or a world a server played.</summary>
    InPlayerFile,

    /// <summary>The world says whose it is, but their things are not there.</summary>
    Missing
}

/// <summary>What the app knows about a world without having touched it.</summary>
public sealed record SinglePlayerWorld
{
    /// <summary>The folder or the <c>.zip</c> it is in.</summary>
    public required string Path { get; init; }

    /// <summary>The folder's name, which tells apart two worlds the player gave the same name.</summary>
    public required string FolderName { get; init; }

    /// <summary>The name the player gave it, or the folder's when it has none.</summary>
    public string Name { get; init; } = string.Empty;

    public WorldProblem Problem { get; init; }

    /// <summary>The Minecraft version it was last played with; null before 1.9, which did not write it.</summary>
    public string? VersionName { get; init; }

    /// <summary>The number of that version's world format, which only grows.</summary>
    public int? DataVersion { get; init; }

    /// <summary>0 survival, 1 creative, 2 adventure, 3 spectator.</summary>
    public int GameMode { get; init; }

    /// <summary>0 peaceful to 3 hard; null when the world does not say.</summary>
    public int? Difficulty { get; init; }

    public bool Hardcore { get; init; }

    /// <summary>Whether its player could use commands.</summary>
    public bool Cheats { get; init; }

    public DateTimeOffset? LastPlayed { get; init; }

    /// <summary>The mod loader it was played with, or null when none is known.</summary>
    public ServerType? Loader { get; init; }

    public OwnerData OwnerData { get; init; }

    /// <summary>The account the world belongs to.</summary>
    public Guid? Owner { get; init; }

    /// <summary>That account's name, when this computer's Minecraft remembers it.</summary>
    public string? OwnerName { get; init; }

    /// <summary>What its files take.</summary>
    public long Size { get; init; }

    /// <summary>The picture the game took of it, or null.</summary>
    public byte[]? Picture { get; init; }

    /// <summary>
    /// Whether a server has had it since: the per-player files are then the ones up to date, and what
    /// <c>level.dat</c> keeps of its owner is from before.
    /// </summary>
    internal bool PlayedOnAServer { get; init; }

    /// <summary>The sentence for <see cref="Problem"/>, or null when there is none.</summary>
    public string? ProblemText => Problem switch
    {
        WorldProblem.InUse => Localizer.Get("Msg_WorldInUse"),
        WorldProblem.Unreadable => Localizer.Get("Msg_WorldUnreadable"),
        WorldProblem.Bedrock => Localizer.Get("Msg_WorldBedrock"),
        WorldProblem.TooOld => Localizer.Get("Msg_WorldTooOld"),
        _ => null
    };
}
