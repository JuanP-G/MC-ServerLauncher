using System.Text.Json;
using System.Text.RegularExpressions;

namespace McServerLauncher.Services;

/// <summary>One rule of a Bedrock world.</summary>
/// <param name="Name">What the server calls it.</param>
/// <param name="Fallback">What a new world has: <c>true</c>, <c>false</c> or a number.</param>
/// <param name="Title">The resource key of its name.</param>
/// <param name="Desc">The resource key of the sentence that says what it does.</param>
/// <param name="Common">Whether it is shown without asking for the whole list.</param>
/// <param name="Max">The highest number it takes; meaningless for a switch.</param>
internal sealed record BedrockRule(
    string Name, string Fallback, string Title, string Desc, bool Common = false, int Max = 0)
{
    /// <summary>Whether it is on or off, rather than a number.</summary>
    internal bool IsSwitch => Fallback is "true" or "false";
}

/// <summary>What is known of a world's rules.</summary>
/// <param name="Known">What the server said last.</param>
/// <param name="Pending">What was changed with the server stopped, for its next start.</param>
internal sealed record BedrockWorldRules(Dictionary<string, string> Known, Dictionary<string, string> Pending)
{
    internal BedrockWorldRules() : this(new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase))
    {
    }

    /// <summary>What <paramref name="rule"/> is, or will be once the server starts.</summary>
    internal string ValueOf(BedrockRule rule) =>
        Pending.TryGetValue(rule.Name, out var pending) ? pending
        : Known.TryGetValue(rule.Name, out var known) ? known
        : rule.Fallback;
}

/// <summary>
/// The rules of a Bedrock world, which are the world's and not in <c>server.properties</c>.
/// </summary>
/// <remarks>
/// <para>
/// Only a running server can be asked for them or told to change them, with <c>gamerule</c>. What it
/// last answered, and what was changed while it was stopped, is kept in a file of the app's own in the
/// server's folder, per world: a server can have several, each with its rules.
/// </para>
/// <para>
/// <c>playerWaypoints</c> and <c>invisibleArmor</c> are in the server's answer and not here: which
/// values the first takes and what the second does are not known well enough to say. The console has them.
/// </para>
/// </remarks>
internal static partial class BedrockRules
{
    /// <summary>What to type to be told every rule.</summary>
    internal const string QueryCommand = "gamerule";

    /// <summary>The file, inside the server's folder.</summary>
    internal const string FileName = ".bedrock-rules.json";

    private const long MaxFileBytes = 1 << 20;

    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true };

    /// <summary>Every rule offered, with what version 1.26.71.1 gives a new world.</summary>
    internal static readonly IReadOnlyList<BedrockRule> All =
    [
        new("pvp", "true", "Rule_Pvp", "Rule_PvpDesc", Common: true),
        new("keepInventory", "false", "Rule_KeepInventory", "Rule_KeepInventoryDesc", Common: true),
        new("showCoordinates", "false", "Rule_Coordinates", "Rule_CoordinatesDesc", Common: true),
        new("showDaysPlayed", "false", "Rule_Days", "Rule_DaysDesc", Common: true),
        new("doDayLightCycle", "true", "Rule_DayCycle", "Rule_DayCycleDesc", Common: true),
        new("doWeatherCycle", "true", "Rule_Weather", "Rule_WeatherDesc", Common: true),
        new("doFireTick", "true", "Rule_Fire", "Rule_FireDesc", Common: true),
        new("tntExplodes", "true", "Rule_Tnt", "Rule_TntDesc", Common: true),
        new("mobGriefing", "true", "Rule_MobGriefing", "Rule_MobGriefingDesc", Common: true),
        new("doMobSpawning", "true", "Rule_MobSpawning", "Rule_MobSpawningDesc", Common: true),
        new("naturalRegeneration", "true", "Rule_Regeneration", "Rule_RegenerationDesc", Common: true),
        new("doImmediateRespawn", "false", "Rule_Respawn", "Rule_RespawnDesc", Common: true),
        new("doInsomnia", "true", "Rule_Phantoms", "Rule_PhantomsDesc", Common: true),
        new("fallDamage", "true", "Rule_FallDamage", "Rule_FallDamageDesc", Common: true),

        new("fireDamage", "true", "Rule_FireDamage", "Rule_FireDamageDesc"),
        new("drowningDamage", "true", "Rule_Drowning", "Rule_DrowningDesc"),
        new("freezeDamage", "true", "Rule_Freeze", "Rule_FreezeDesc"),
        new("playersSleepingPercentage", "100", "Rule_Sleeping", "Rule_SleepingDesc", Max: 100),
        new("spawnRadius", "10", "Rule_SpawnRadius", "Rule_SpawnRadiusDesc", Max: 128),
        new("randomTickSpeed", "1", "Rule_TickSpeed", "Rule_TickSpeedDesc", Max: 4096),
        new("doTileDrops", "true", "Rule_BlockDrops", "Rule_BlockDropsDesc"),
        new("doMobLoot", "true", "Rule_MobLoot", "Rule_MobLootDesc"),
        new("doEntityDrops", "true", "Rule_EntityDrops", "Rule_EntityDropsDesc"),
        new("tntExplosionDropDecay", "false", "Rule_TntDecay", "Rule_TntDecayDesc"),
        new("respawnBlocksExplode", "true", "Rule_BedsExplode", "Rule_BedsExplodeDesc"),
        new("projectilesCanBreakBlocks", "true", "Rule_Projectiles", "Rule_ProjectilesDesc"),
        new("recipesUnlock", "true", "Rule_Recipes", "Rule_RecipesDesc"),
        new("doLimitedCrafting", "false", "Rule_LimitedCrafting", "Rule_LimitedCraftingDesc"),
        new("showRecipeMessages", "true", "Rule_RecipeMessages", "Rule_RecipeMessagesDesc"),
        new("showDeathMessages", "true", "Rule_DeathMessages", "Rule_DeathMessagesDesc"),
        new("locatorbar", "true", "Rule_Locator", "Rule_LocatorDesc"),
        new("showTags", "true", "Rule_Tags", "Rule_TagsDesc"),
        new("showBorderEffect", "true", "Rule_Border", "Rule_BorderDesc"),
        new("commandBlocksEnabled", "true", "Rule_CommandBlocks", "Rule_CommandBlocksDesc"),
        new("commandBlockOutput", "true", "Rule_CommandBlockOutput", "Rule_CommandBlockOutputDesc"),
        new("sendCommandFeedback", "true", "Rule_Feedback", "Rule_FeedbackDesc"),
        new("maxCommandChainLength", "65535", "Rule_ChainLength", "Rule_ChainLengthDesc", Max: 65535),
        new("functionCommandLimit", "10000", "Rule_FunctionLimit", "Rule_FunctionLimitDesc", Max: 10000),
    ];

    /// <summary>What to type to change a rule.</summary>
    internal static string SetCommand(string name, string value) => $"gamerule {name} {value}";

    /// <summary>
    /// The rules in the answer to <see cref="QueryCommand"/>, or null when the line is not that answer.
    /// </summary>
    /// <remarks>
    /// <c>commandBlockOutput = true, doDayLightCycle = true, …</c>, all on one line. The first name is
    /// what tells it from the answer about a single rule, which somebody typed.
    /// </remarks>
    internal static IReadOnlyDictionary<string, string>? Parse(string normalized)
    {
        if (ConsoleLineClassifier.MessageBody(normalized) is not { } body) return null;
        var matches = Pair().Matches(body);
        if (matches.Count < 2 || matches.Sum(m => m.Length) != body.Length) return null;

        var rules = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in matches) rules[match.Groups["name"].Value] = match.Groups["value"].Value;
        return rules;
    }

    /// <summary>What is known of <paramref name="world"/>'s rules; nothing when there is no file.</summary>
    internal static BedrockWorldRules Read(string folder, string world) =>
        ReadAll(folder).TryGetValue(world, out var rules) ? rules : new BedrockWorldRules();

    /// <summary>Keeps what is known of <paramref name="world"/>'s rules, leaving the other worlds'.</summary>
    internal static void Write(string folder, string world, BedrockWorldRules rules)
    {
        var all = ReadAll(folder);
        all[world] = rules;
        AtomicTextFile.WriteIfChanged(Path.Combine(folder, FileName), JsonSerializer.Serialize(
            all.ToDictionary(w => w.Key, w => new Saved(w.Value.Known, w.Value.Pending)), Format));
    }

    private sealed record Saved(Dictionary<string, string>? Known, Dictionary<string, string>? Pending);

    private static Dictionary<string, BedrockWorldRules> ReadAll(string folder)
    {
        var all = new Dictionary<string, BedrockWorldRules>(StringComparer.Ordinal);
        try
        {
            var file = new FileInfo(Path.Combine(folder, FileName));
            if (!file.Exists || file.Length > MaxFileBytes) return all;
            var saved = JsonSerializer.Deserialize<Dictionary<string, Saved?>>(File.ReadAllText(file.FullName));
            foreach (var (world, rules) in saved ?? [])
                all[world] = new BedrockWorldRules(Offered(rules?.Known), Offered(rules?.Pending));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Nothing the server does not still have: it is asked again on the next start.
            Safe.Note("Bedrock", "the world's rules could not be read", ex);
        }
        return all;
    }

    /// <summary>
    /// The rules of <paramref name="saved"/> that exist, with a value they take. They end up typed in a
    /// console, and the file can have come with a folder from somebody else.
    /// </summary>
    private static Dictionary<string, string> Offered(Dictionary<string, string>? saved)
    {
        var rules = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in All)
            if (saved is not null && saved.TryGetValue(rule.Name, out var value) && Takes(rule, value))
                rules[rule.Name] = value;
        return rules;
    }

    /// <summary>Whether <paramref name="value"/> is one that <paramref name="rule"/> takes.</summary>
    internal static bool Takes(BedrockRule rule, string? value) =>
        rule.IsSwitch
            ? value is "true" or "false"
            : int.TryParse(value, out var number) && number >= 0 && number <= rule.Max;

    [GeneratedRegex(@"\G(?<name>[A-Za-z]+) = (?<value>[A-Za-z0-9_-]+)(?:, |$)")]
    private static partial Regex Pair();
}
