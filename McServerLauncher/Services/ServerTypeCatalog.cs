using System.Collections.Generic;
using System.Linq;
using FluentIcons.Common;
using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>What a server type accepts: plugins, mods, or neither.</summary>
/// <remarks>
/// The distinction users actually care about, and the one the old picker never showed. It also
/// happens to be the right question for half the code that used to ask "is this Paper?" — the mod
/// store, the content folder, and whether mods can shut Bedrock players out all key off the family
/// rather than off one particular member of it.
/// </remarks>
public enum ServerFamily
{
    /// <summary>Neither: unmodified Minecraft.</summary>
    None,

    /// <summary>The Bukkit family — plugins in <c>plugins/</c>, running only on the server.</summary>
    Plugins,

    /// <summary>Mod loaders — mods in <c>mods/</c>, usually needed on the client too.</summary>
    Mods
}

/// <summary>How well Bedrock players can actually play on a server type.</summary>
/// <remarks>
/// <para>
/// A yes/no answer was not honest enough. Geyser publishes a build for four of the six types, but
/// "a build exists" and "your friend on a phone can play" are different claims, and the gap between
/// them is exactly where the questions came from.
/// </para>
/// <para>
/// The levels below are what has actually been observed, not what the projects advertise.
/// </para>
/// </remarks>
public enum CrossplayLevel
{
    /// <summary>No Geyser build for this type. Bedrock cannot reach it at all.</summary>
    None,

    /// <summary>
    /// It connects, and then depends on the mods. Every mod the client is required to have is a
    /// door closed to Bedrock, which cannot install any of them.
    /// </summary>
    Partial,

    /// <summary>Works. Plugins run on the server alone, so a Bedrock client needs nothing.</summary>
    Full
}

/// <summary>Which game a server is for: who can join it without anything in between.</summary>
public enum GameEdition
{
    /// <summary>Java Edition, on a computer.</summary>
    Java,

    /// <summary>Bedrock Edition: phones, consoles and the Windows edition.</summary>
    Bedrock
}

/// <summary>
/// One row per server type: what it is called, what it takes, and whether Bedrock can reach it.
/// </summary>
/// <remarks>
/// <para>
/// This used to be six separate <c>switch</c> statements — badge colours in one file, the plugin/mod
/// question in another, the Geyser config path in a third, and the list of types spelled out again
/// as strings in two XAML files. Adding a type meant finding all of them, and missing one produced a
/// server that looked right and behaved as something else.
/// </para>
/// <para>
/// Same instinct as <see cref="LoaderPaths"/>: one table, and everything reads from it.
/// </para>
/// </remarks>
public static class ServerTypeCatalog
{
    /// <summary>Everything the app knows about one server type.</summary>
    /// <param name="Type">The enum value, carried around instead of its name as a string.</param>
    /// <param name="DisplayName">The brand name. Not translated — these are proper nouns.</param>
    /// <param name="Family">Plugins, mods, or neither.</param>
    /// <param name="BadgeColor">Hex, so this table stays free of any UI framework.</param>
    /// <param name="Crossplay">How well Bedrock players fare, not merely whether Geyser installs.</param>
    /// <param name="DescriptionKey">resx key for the one line shown under the name in the picker.</param>
    /// <param name="Native">
    /// The server is its own executable rather than a jar run by Java: no JVM, no memory flags.
    /// Everything that is about Java asks this before it does anything. It says nothing about how the
    /// server is configured: Bedrock has a <c>server.properties</c>, Pumpkin and Horizon do not.
    /// </param>
    /// <param name="Experimental">
    /// The project itself says it is not finished. Shown as a badge in the picker and as a warning
    /// before creating one, so nobody moves a world they care about onto it by accident.
    /// </param>
    /// <param name="Edition">Which game it is a server for.</param>
    public record Entry(
        ServerType Type,
        string DisplayName,
        ServerFamily Family,
        string BadgeColor,
        CrossplayLevel Crossplay,
        string DescriptionKey,
        bool Native = false,
        bool Experimental = false,
        GameEdition Edition = GameEdition.Java)
    {
        /// <summary>Whether Geyser publishes a build that runs on it — the checkbox's question.</summary>
        public bool SupportsCrossplay => Crossplay != CrossplayLevel.None;
    }

    /// <summary>
    /// The types, in the order the picker shows them.
    /// </summary>
    /// <remarks>
    /// Display order only — it is deliberately not the enum order, which is a file format and cannot
    /// be rearranged. Vanilla leads because it is the default; the plugin family is grouped together
    /// and put before the mod loaders, because it is the one that takes Bedrock players.
    /// </remarks>
    public static readonly Entry[] All =
    {
        new(ServerType.Vanilla, "Vanilla", ServerFamily.None, "#5A8A42", CrossplayLevel.None,
            "TypeDesc_Vanilla"),
        new(ServerType.Paper, "Paper", ServerFamily.Plugins, "#C0503A", CrossplayLevel.Full,
            "TypeDesc_Paper"),
        new(ServerType.Purpur, "Purpur", ServerFamily.Plugins, "#8C5CC0", CrossplayLevel.Full,
            "TypeDesc_Purpur"),
        // Full, but only with the Hydraulic checkbox: without it Bedrock connects and sees none of
        // the content the mods add. That is the checkbox's whole job, and it exists only here.
        new(ServerType.Fabric, "Fabric", ServerFamily.Mods, "#A8841C", CrossplayLevel.Full,
            "TypeDesc_Fabric"),
        // Partial, and measured: Geyser and Floodgate install and authenticate, and then whether a
        // Bedrock player gets in depends on which mods are on the server. One that the client is
        // required to have kicks them with "install NeoForge", which a phone cannot do.
        new(ServerType.NeoForge, "NeoForge", ServerFamily.Mods, "#1F8A80", CrossplayLevel.Partial,
            "TypeDesc_NeoForge"),
        new(ServerType.Forge, "Forge", ServerFamily.Mods, "#4F7DAE", CrossplayLevel.None, "TypeDesc_Forge"),
        // Last, and apart from the rest: the only one that is not Java. Family None because its
        // plugins are its own (WebAssembly), which no store the app knows publishes; crossplay None
        // because that level is about Geyser, and Pumpkin speaks Bedrock by itself.
        new(ServerType.Pumpkin, "Pumpkin", ServerFamily.None, "#C8641E", CrossplayLevel.None,
            "TypeDesc_Pumpkin", Native: true, Experimental: true),
        new(ServerType.Horizon, "Horizon", ServerFamily.None, "#B83E7C", CrossplayLevel.None,
            "TypeDesc_Horizon", Native: true, Experimental: true),
        // Crossplay None for the same reason as Pumpkin's: that level is about Geyser bringing Bedrock
        // players to a Java server, and here there is no Java server to bring them to.
        new(ServerType.Bedrock, "Bedrock", ServerFamily.None, "#5C5E85", CrossplayLevel.None,
            "TypeDesc_Bedrock", Native: true, Edition: GameEdition.Bedrock),
    };

    /// <summary>How well Bedrock players fare on this type.</summary>
    public static CrossplayLevel Crossplay(ServerType type) => For(type).Crossplay;

    /// <summary>The row for a type. Never null for a value that exists in the enum.</summary>
    public static Entry For(ServerType type) =>
        All.FirstOrDefault(e => e.Type == type)
        ?? new Entry(type, type.ToString(), ServerFamily.None, "#6E7681", CrossplayLevel.None, string.Empty);

    /// <summary>Whether this type is its own executable instead of a jar that Java runs.</summary>
    public static bool IsNative(ServerType type) => For(type).Native;

    /// <summary>Whether this is a server for Bedrock Edition, not a Java one that lets its players in.</summary>
    public static bool IsBedrock(ServerType type) => For(type).Edition == GameEdition.Bedrock;

    /// <summary>Whether the project behind this type says it is still unfinished.</summary>
    public static bool IsExperimental(ServerType type) => For(type).Experimental;

    /// <summary>The resx key of the warning shown for an experimental type: each project lacks its own things.</summary>
    public static string ExperimentalNoteKey(ServerType type) =>
        type == ServerType.Horizon ? "Horizon_ExperimentalNote" : "Experimental_Note";

    /// <summary>Whether this type takes mods or plugins the app can browse, install and update.</summary>
    /// <remarks>
    /// The question half the app used to ask as "is it not Vanilla?", which stopped being the same
    /// question the day a second type with nothing to install arrived.
    /// </remarks>
    public static bool HasContent(ServerType type) => For(type).Family != ServerFamily.None;

    /// <summary>Whether this type keeps its content in <c>plugins/</c> rather than <c>mods/</c>.</summary>
    public static bool IsPluginBased(ServerType type) => For(type).Family == ServerFamily.Plugins;

    /// <summary>The content folder name, which follows directly from the family.</summary>
    public static string ContentFolder(ServerType type) => IsPluginBased(type) ? "plugins" : "mods";

    /// <summary>The types of one family, in display order.</summary>
    public static IEnumerable<Entry> InFamily(ServerFamily family) => All.Where(e => e.Family == family);

    /// <summary>The badge shown on the card: "Plugins", "Mods", or nothing for Vanilla.</summary>
    public static string FamilyLabel(ServerFamily family) => family switch
    {
        ServerFamily.Plugins => Localizer.Get("Family_Plugins"),
        ServerFamily.Mods => Localizer.Get("Family_Mods"),
        _ => string.Empty
    };

    /// <summary>
    /// The badge's icon. Plugins get a jigsaw piece, mods a cog.
    /// </summary>
    /// <remarks>
    /// The two badges have to be told apart at a glance and in colour-blind-safe terms: shape does
    /// that where colour alone would not. An icon rather than an emoji, because every system draws
    /// its own emoji in its own colours, and since Avalonia 12 they show: a grey cog on an orange badge.
    /// </remarks>
    public static Icon FamilyIcon(ServerFamily family) =>
        family == ServerFamily.Plugins ? Icon.PuzzlePiece : Icon.Settings;
}
