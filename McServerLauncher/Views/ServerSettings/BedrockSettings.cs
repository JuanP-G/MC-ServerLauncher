using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views.ServerSettings;

/// <summary>What a Bedrock setting is changed with.</summary>
internal enum BedrockControl
{
    /// <summary>On or off.</summary>
    Toggle,

    /// <summary>A whole number.</summary>
    Whole,

    /// <summary>A whole number where 0 stands for the server's word <c>unlimited</c>.</summary>
    WholeOrUnlimited,

    /// <summary>A number with decimals.</summary>
    Decimal,

    /// <summary>One of a few values.</summary>
    Choice
}

/// <summary>One line of a Bedrock server's <c>server.properties</c>, as the settings show it.</summary>
/// <param name="Page">The page it is on.</param>
/// <param name="Key">Its name in the file.</param>
/// <param name="Fallback">What the server takes when the file does not say.</param>
/// <param name="Title">The resource key of its name.</param>
/// <param name="Desc">The resource key of the sentence that says what it does.</param>
/// <param name="Control">What it is changed with.</param>
/// <param name="Min">The smallest number the server takes.</param>
/// <param name="Max">The largest number it makes sense to offer.</param>
/// <param name="Choices">The values to choose from: what is written, and the resource key of its name.</param>
internal sealed record BedrockSetting(
    ServerSettingsPage Page, string Key, string Fallback, string Title, string Desc,
    BedrockControl Control = BedrockControl.Toggle, decimal Min = 0, decimal Max = 0,
    (string Value, string Name)[]? Choices = null)
{
    /// <summary>The resource key of the heading over it, when it starts a group.</summary>
    public string? Heading { get; init; }
}

/// <summary>
/// Every setting of a Bedrock server that is a line of its <c>server.properties</c> and needs nothing
/// more than a control: a new one is a row here and its texts.
/// </summary>
/// <remarks>
/// <para>
/// Values, ranges and defaults are the ones the file of version 1.26.71.1 documents. The server says
/// nothing about a value it does not understand and plays with another one, so a range missed here is a
/// setting that silently does something else.
/// </para>
/// <para>
/// Left out on purpose: the name, the port, the world and who may join, which have controls of their
/// own; what the file calls internal; and everything for debugging scripts, which opens the server to a
/// debugger and is for whoever edits the file by hand.
/// </para>
/// </remarks>
internal static class BedrockSettings
{
    private static readonly (string, string)[] Validation =
        [("disabled", "Bds_Off"), ("observe", "Bds_Observe"), ("enforce", "Bds_Enforce")];

    public static readonly IReadOnlyList<BedrockSetting> All =
    [
        new(ServerSettingsPage.Game, "gamemode", "survival", "Cfg_Gamemode", "Bds_GamemodeDesc",
            BedrockControl.Choice, Choices:
            [("survival", "Gm_Survival"), ("creative", "Gm_Creative"), ("adventure", "Gm_Adventure")]),
        new(ServerSettingsPage.Game, "force-gamemode", "false", "Bds_ForceGamemode", "Bds_ForceGamemodeDesc"),
        new(ServerSettingsPage.Game, "difficulty", "easy", "Cfg_Difficulty", "Cfg_DifficultyDesc",
            BedrockControl.Choice, Choices:
            [("peaceful", "Diff_Peaceful"), ("easy", "Diff_Easy"), ("normal", "Diff_Normal"), ("hard", "Diff_Hard")]),
        new(ServerSettingsPage.Game, "max-players", "10", "Cfg_MaxPlayers", "Bds_MaxPlayersDesc",
            BedrockControl.Whole, Min: 1, Max: 1000),
        new(ServerSettingsPage.Game, "allow-cheats", "false", "Bds_Cheats", "Bds_CheatsDesc"),
        new(ServerSettingsPage.Game, "player-idle-timeout", "30", "Bds_IdleKick", "Bds_IdleKickDesc",
            BedrockControl.Whole, Max: 1440),
        new(ServerSettingsPage.Game, "texturepack-required", "false", "Bds_PackRequired", "Bds_PackRequiredDesc"),

        new(ServerSettingsPage.World, "view-distance", "32", "Cfg_ViewDist", "Bds_ViewDistDesc",
            BedrockControl.Whole, Min: 5, Max: 96),
        new(ServerSettingsPage.World, "tick-distance", "4", "Bds_TickDist", "Bds_TickDistDesc",
            BedrockControl.Whole, Min: 4, Max: 12),
        new(ServerSettingsPage.World, "client-side-chunk-generation-enabled", "true", "Bds_ClientChunks",
            "Bds_ClientChunksDesc"),
        new(ServerSettingsPage.World, "persistent-ticking-area-max-count", "10", "Bds_TickAreas",
            "Bds_TickAreasDesc", BedrockControl.WholeOrUnlimited, Max: int.MaxValue) { Heading = "Bds_GroupTickAreas" },
        new(ServerSettingsPage.World, "persistent-ticking-area-max-chunks", "100", "Bds_TickAreaSize",
            "Bds_TickAreaSizeDesc", BedrockControl.WholeOrUnlimited, Max: int.MaxValue),
        new(ServerSettingsPage.World, "transient-ticking-area-max-chunks", "300", "Bds_TickAreaPack",
            "Bds_TickAreaPackDesc", BedrockControl.WholeOrUnlimited, Max: int.MaxValue),

        new(ServerSettingsPage.Protection, "server-authoritative-movement-strict", "false", "Bds_Movement",
            "Bds_MovementDesc") { Heading = "Bds_GroupCheats" },
        new(ServerSettingsPage.Protection, "server-authoritative-dismount-strict", "false", "Bds_Dismount",
            "Bds_DismountDesc"),
        new(ServerSettingsPage.Protection, "server-authoritative-entity-interactions-strict", "false",
            "Bds_Interactions", "Bds_InteractionsDesc"),
        new(ServerSettingsPage.Protection, "server-authoritative-entity-attack-request-validation", "disabled",
            "Bds_AttackKind", "Bds_AttackKindDesc", BedrockControl.Choice, Choices: Validation),
        new(ServerSettingsPage.Protection, "server-authoritative-entity-attack-range-validation", "disabled",
            "Bds_AttackRange", "Bds_AttackRangeDesc", BedrockControl.Choice, Choices: Validation),
        new(ServerSettingsPage.Protection, "server-authoritative-entity-attack-range-tolerance", "0.5",
            "Bds_AttackMargin", "Bds_AttackMarginDesc", BedrockControl.Decimal, Max: 16),
        new(ServerSettingsPage.Protection, "player-position-acceptance-threshold", "0.5", "Bds_PositionMargin",
            "Bds_PositionMarginDesc", BedrockControl.Decimal, Max: 10),
        new(ServerSettingsPage.Protection, "player-movement-action-direction-threshold", "0.85", "Bds_Aim",
            "Bds_AimDesc", BedrockControl.Decimal, Max: 1),
        new(ServerSettingsPage.Protection, "server-authoritative-block-breaking-pick-range-scalar", "1.5",
            "Bds_Reach", "Bds_ReachDesc", BedrockControl.Decimal, Min: 0.1m, Max: 10),
        new(ServerSettingsPage.Protection, "chat-restriction", "None", "Bds_Chat", "Bds_ChatDesc",
            BedrockControl.Choice, Choices:
            [("None", "Bds_ChatNormal"), ("Dropped", "Bds_ChatDropped"), ("Disabled", "Bds_ChatDisabled")])
            { Heading = "Bds_GroupTogether" },
        new(ServerSettingsPage.Protection, "disable-player-interaction", "false", "Bds_NoInteraction",
            "Bds_NoInteractionDesc"),
        new(ServerSettingsPage.Protection, "disable-custom-skins", "false", "Bds_NoSkins", "Bds_NoSkinsDesc"),

        new(ServerSettingsPage.Network, "enable-lan-visibility", "true", "Bds_Lan", "Bds_LanDesc"),
        new(ServerSettingsPage.Network, "default-player-permission-level", "member", "Bds_Permission",
            "Bds_PermissionDesc", BedrockControl.Choice, Choices:
            [("visitor", "Bds_Visitor"), ("member", "Bds_Member"), ("operator", "Bds_Operator")]),

        new(ServerSettingsPage.Advanced, "max-threads", "8", "Bds_Threads", "Bds_ThreadsDesc",
            BedrockControl.Whole, Max: 256) { Heading = "Sset_Performance" },
        new(ServerSettingsPage.Advanced, "server-performance-warning-threshold-ms", "125", "Bds_SlowWarning",
            "Bds_SlowWarningDesc", BedrockControl.Whole, Max: 60000),
        new(ServerSettingsPage.Advanced, "server-performance-warning-cooldown-minutes", "2", "Bds_SlowCooldown",
            "Bds_SlowCooldownDesc", BedrockControl.Whole, Max: 1440),
        new(ServerSettingsPage.Advanced, "compression-threshold", "1", "Bds_CompressFrom", "Bds_CompressFromDesc",
            BedrockControl.Whole, Max: 65535),
        new(ServerSettingsPage.Advanced, "compression-algorithm", "zlib", "Bds_CompressWith",
            "Bds_CompressWithDesc", BedrockControl.Choice, Choices:
            [("zlib", "Bds_Zlib"), ("snappy", "Bds_Snappy")]),
        new(ServerSettingsPage.Advanced, "server-build-radius-ratio", "Disabled", "Bds_BuildRatio",
            "Bds_BuildRatioDesc", BedrockControl.Choice, Choices:
            [("Disabled", "Bds_BuildAuto"), ("0.25", "Bds_Build25"), ("0.5", "Bds_Build50"),
             ("0.75", "Bds_Build75"), ("1.0", "Bds_Build100")]),
        new(ServerSettingsPage.Advanced, "content-log-console-output-enabled", "false", "Bds_LogConsole",
            "Bds_LogConsoleDesc") { Heading = "Bds_GroupLog" },
        new(ServerSettingsPage.Advanced, "content-log-file-enabled", "false", "Bds_LogFile", "Bds_LogFileDesc"),
        new(ServerSettingsPage.Advanced, "content-log-level", "info", "Bds_LogLevel", "Bds_LogLevelDesc",
            BedrockControl.Choice, Choices:
            [("error", "Bds_LogError"), ("warning", "Bds_LogWarning"), ("info", "Bds_LogInfo"),
             ("verbose", "Bds_LogVerbose")]),
    ];

    /// <summary>The settings of one page, in the order they are shown.</summary>
    public static IEnumerable<BedrockSetting> On(ServerSettingsPage page) => All.Where(s => s.Page == page);

    /// <summary>
    /// The keys of a page that no Java page owns already. Some lines, such as <c>gamemode</c>, are in
    /// both kinds of file, and a key belongs to one page only.
    /// </summary>
    public static string[] OwnKeys(ServerSettingsPage page, params string[] shared) =>
        [.. On(page).Select(s => s.Key).Except(shared)];
}
