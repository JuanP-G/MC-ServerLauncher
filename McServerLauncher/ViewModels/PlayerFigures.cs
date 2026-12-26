using System.Globalization;
using Avalonia.Media;
using McServerLauncher.Imaging;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>A way of getting about: the app's name for it, or its id when it has none of its own.</summary>
internal sealed record WayOfTravel(string? Label, string Id, long Centimetres, string IconId, GameThing IconIs = GameThing.Item);

/// <summary>Turns what the game counts into what is said on a profile: units, names and groups.</summary>
internal static class PlayerFigures
{
    private static CultureInfo Culture => CultureInfo.CurrentUICulture;

    public static string Number(long n) => n.ToString("N0", Culture);

    public static string Total(IReadOnlyList<StatEntry> entries) => entries.Count == 0 ? ""
        : Localizer.Format("PlayerDetails_TotalFmt", Number(entries.Sum(e => e.Count)));

    /// <summary>In kilometres, or in metres (which are blocks) when it is not one yet.</summary>
    public static string Distance(long centimetres) => centimetres < 100_000
        ? (centimetres / 100).ToString("N0", Culture) + " m"
        : (centimetres / 100_000.0).ToString("N1", Culture) + " km";

    /// <summary>Minecraft counts damage in tenths of a point, and a point is half a heart.</summary>
    public static string Hearts(long tenths) => (tenths / 20.0).ToString("N0", Culture);

    /// <summary>A time counted in ticks, of which there are twenty in a second.</summary>
    public static string Ticks(long ticks) => TimeSpan.FromSeconds(ticks / 20.0) is { TotalDays: >= 4 } days
        ? Localizer.Format("Time_DaysFmt", Number((long)days.TotalDays))
        : RelativeTime.Duration(TimeSpan.FromSeconds(ticks / 20.0));

    /// <summary>An hour of the day, as clocks here write it.</summary>
    public static string Clock(int hour) => new TimeOnly(hour, 0).ToString("t", Culture);

    public static string ModeName(int mode) => Localizer.Get(mode switch
    {
        1 => "PlayerDetails_Creative",
        2 => "PlayerDetails_Adventure",
        3 => "PlayerDetails_Spectator",
        _ => "PlayerDetails_Survival"
    });

    /// <summary>The dimension and the block, written as the game's own commands take it.</summary>
    public static string PlaceName(PlayerState state, CultureInfo plain)
    {
        var at = string.Create(plain, $"{state.X} {state.Y} {state.Z}");
        var where = state.Dimension switch
        {
            null => null,
            "minecraft:overworld" => "Overworld",
            "minecraft:the_nether" => "Nether",
            "minecraft:the_end" => "End",
            var other => MinecraftIds.Pretty(other)
        };
        return where is null ? at : where + ", " + at;
    }

    // --- Ores ---

    /// <summary>The ores dug, most first: the same one counts together in stone and in deepslate.</summary>
    public static IReadOnlyList<StatEntry> OresIn(PlayerStats stats) => stats.Mined
        .Where(e => MinecraftIds.LooksLikeOre(e.Id))
        .GroupBy(e => e.Id.Replace(":deepslate_", ":", StringComparison.Ordinal))
        .Select(g => new StatEntry(g.Key, g.Sum(e => e.Count)))
        .OrderByDescending(e => e.Count).ThenBy(e => e.Id, StringComparer.Ordinal).ToList();

    // --- Getting about ---

    /// <summary>From the lightest, for the longest way, to the greys of the ones that hardly show.</summary>
    public static readonly IBrush[] TravelColours =
        new[] { "#8CC2FF", "#4189D8", "#2B629F", "#7D8B9C", "#5D6875", "#454D57" }
            .Select(c => (IBrush)new SolidColorBrush(Color.Parse(c))).ToArray();

    private static readonly (string Label, string Icon, string[] Ids)[] Ways =
    [
        ("PlayerDetails_OnFoot", "minecraft:iron_boots", ["walk", "sprint", "crouch"]),
        ("PlayerDetails_InWater", "minecraft:water_bucket", ["swim", "walk_under_water", "walk_on_water"]),
        ("PlayerDetails_ByElytra", "minecraft:elytra", ["aviate"]),
        ("PlayerDetails_Flying", "minecraft:feather", ["fly"]),
        ("PlayerDetails_ByBoat", "minecraft:oak_boat", ["boat"]),
        ("PlayerDetails_ByHorse", "minecraft:saddle", ["horse"]),
        ("PlayerDetails_ByMinecart", "minecraft:minecart", ["minecart"]),
        ("PlayerDetails_Climbing", "minecraft:ladder", ["climb"])
    ];

    /// <summary>What the ids of the distances end in.</summary>
    private const string Centimetres = "_one_cm";

    /// <summary>The distances that are of getting about. Falling is not a way of getting anywhere.</summary>
    private static HashSet<string> WaysOfTravelIds(PlayerStats stats) => stats.Custom.Select(e => e.Id)
        .Where(id => id.EndsWith(Centimetres, StringComparison.Ordinal) && !id.Contains("fall", StringComparison.Ordinal))
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>How they get about, the most used first.</summary>
    public static IReadOnlyList<WayOfTravel> WaysOfTravel(PlayerStats stats)
    {
        var travel = WaysOfTravelIds(stats);
        return stats.Custom.Where(e => travel.Contains(e.Id))
            .GroupBy(e =>
            {
                var name = e.Id["minecraft:".Length..^Centimetres.Length];
                var way = Array.FindIndex(Ways, w => e.Id.StartsWith("minecraft:", StringComparison.Ordinal) && w.Ids.Contains(name));
                return way < 0 ? e.Id : Ways[way].Label;
            })
            .Select(g => (Way: Array.Find(Ways, w => w.Label == g.Key), Id: g.Key, Sum: g.Sum(e => e.Count)))
            .Where(w => w.Sum > 0).OrderByDescending(w => w.Sum)
            .Select(w => w.Way.Label is null
                // The rest are of riding something, and its id is the mob's: a pig, a strider.
                ? new WayOfTravel(null, w.Id, w.Sum, w.Id[..^Centimetres.Length], GameThing.Mob)
                : new WayOfTravel(Localizer.Get(w.Way.Label), w.Id, w.Sum, w.Way.Icon))
            .ToList();
    }

    // --- Everything else the game counts ---

    /// <summary>The ones that come first, with a name of the app's own and something to picture them.</summary>
    private static readonly (string Id, string Label, string Icon)[] Known =
    [
        ("minecraft:fish_caught", "PlayerDetails_StatFish", "minecraft:fishing_rod"),
        ("minecraft:animals_bred", "PlayerDetails_StatBred", "minecraft:wheat"),
        ("minecraft:traded_with_villager", "PlayerDetails_StatTrades", "minecraft:emerald"),
        ("minecraft:jump", "PlayerDetails_StatJumps", "minecraft:rabbit_foot"),
        ("minecraft:open_chest", "PlayerDetails_StatChests", "minecraft:chest_minecart"),
        ("minecraft:enchant_item", "PlayerDetails_StatEnchanted", "minecraft:enchanted_book"),
        ("minecraft:sleep_in_bed", "PlayerDetails_StatSlept", "minecraft:red_bed"),
        ("minecraft:interact_with_crafting_table", "PlayerDetails_StatTables", "minecraft:crafting_table")
    ];

    /// <summary>The ones the rest of the profile already says, as every way of travelling is.</summary>
    private static readonly string[] SaidElsewhere =
    [
        "minecraft:play_time", "minecraft:play_one_minute", "minecraft:deaths", "minecraft:time_since_death",
        "minecraft:mob_kills", "minecraft:player_kills", "minecraft:damage_dealt", "minecraft:damage_taken"
    ];

    /// <summary>
    /// What the game counts that is not of one block, item or mob and has no other place on the profile:
    /// first the ones above, then the rest by name.
    /// </summary>
    public static IReadOnlyList<GameRowViewModel> Curiosities(PlayerStats stats, GameArt? art)
    {
        var counts = stats.Custom.ToDictionary(e => e.Id, e => e.Count, StringComparer.Ordinal);
        // What they have never done is not a curiosity.
        var first = Known.Where(k => counts.GetValueOrDefault(k.Id) > 0).Select(k => new GameRowViewModel(Localizer.Get(k.Label),
            Number(counts[k.Id]), art, k.Icon));
        var travel = WaysOfTravelIds(stats);
        var rest = stats.Custom.Where(e => !Known.Any(k => k.Id == e.Id) && !SaidElsewhere.Contains(e.Id) && !travel.Contains(e.Id))
            .Select(e => new GameRowViewModel(StatName(art, e.Id), Amount(e), art, null))
            .OrderBy(r => r.Label, StringComparer.CurrentCultureIgnoreCase);
        return first.Concat(rest).ToList();
    }

    /// <summary>A statistic's name without the unit its id ends in, which goes with the number.</summary>
    public static string StatName(GameArt? art, string id)
    {
        var name = GameArt.NameOf(art, GameThing.Stat, id);
        return name.EndsWith(" one cm", StringComparison.Ordinal) ? name[..^" one cm".Length] : name;
    }

    private static string Amount(StatEntry e)
    {
        if (e.Id.EndsWith(Centimetres, StringComparison.Ordinal)) return Distance(e.Count);
        if (e.Id.StartsWith("minecraft:damage_", StringComparison.Ordinal))
            return Localizer.Format("PlayerDetails_HeartsFmt", Hearts(e.Count));
        return e.Id.StartsWith("minecraft:", StringComparison.Ordinal)
               && (e.Id.EndsWith("_time", StringComparison.Ordinal) || e.Id.Contains(":time_since", StringComparison.Ordinal)
                   || e.Id.EndsWith("play_one_minute", StringComparison.Ordinal))
            ? Ticks(e.Count) : Number(e.Count);
    }
}
