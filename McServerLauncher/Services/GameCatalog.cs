using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace McServerLauncher.Services;

/// <summary>A picture inside one of the game's: which part of it, and whether the game paints it green.</summary>
/// <param name="Png">The file.</param>
/// <param name="Crop">The part, in pixels, as x, y, width and height; null for the first square.</param>
/// <param name="IsTinted">Leaves and grass are grey in the file and coloured by the biome.</param>
internal sealed record GamePicture(byte[] Png, (int X, int Y, int Width, int Height)? Crop = null, bool IsTinted = false);

/// <summary>What the blocks, items, mobs and advancements of a server are called and look like.</summary>
/// <remarks>
/// <para>
/// Minecraft's own come from <see cref="GameFiles"/>; a mod's, from its jar in the server's folder. Many
/// mods put the pictures there even in what a server installs, and when one does not there is simply none.
/// </para>
/// <para>
/// A mod's jar is opened for each thing read and closed again: held open, Windows would not let the
/// server's own mods be updated or deleted.
/// </para>
/// </remarks>
internal sealed class GameCatalog
{
    private const string Vanilla = "minecraft";
    private const int MaxEntryBytes = 8 << 20;

    private readonly string _pack;
    private readonly ZipArchive _game;
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _advancementsByTitle = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _archives = new(StringComparer.Ordinal);

    /// <param name="pack">The zip <see cref="GameFiles"/> made.</param>
    /// <param name="language">The game's names in <paramref name="languageCode"/>, or null.</param>
    /// <param name="languageCode">The language, for the mods to be asked in it too.</param>
    /// <param name="modsFolder">The server's mods, or null.</param>
    public GameCatalog(string pack, string? language, string languageCode, string? modsFolder)
    {
        // Read for every picture of the game, and small: whole in memory rather than opened each time.
        _pack = pack;
        _game = new ZipArchive(new MemoryStream(File.ReadAllBytes(pack)), ZipArchiveMode.Read);
        foreach (var jar in new[] { pack }.Concat(ModsIn(modsFolder))) Learn(jar, languageCode);
        if (language is not null && File.Exists(language)) AddNames(File.ReadAllBytes(language));
    }

    private static IEnumerable<string> ModsIn(string? folder)
    {
        try { return folder is not null && Directory.Exists(folder) ? Directory.GetFiles(folder, "*.jar") : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private void Learn(string jar, string languageCode)
    {
        try
        {
            using var zip = Open(jar);
            var spaces = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in zip.Entries)
            {
                var parts = entry.FullName.Split('/', 4);
                if (parts.Length < 4 || parts[0] != "assets" || parts[2] is not ("textures" or "models" or "lang")) continue;
                // A mod may redraw a block of the game, but the game says what its own things are.
                if (parts[1] != Vanilla || _archives.Count == 0) spaces.Add(parts[1]);
            }
            foreach (var space in spaces)
            {
                if (!_archives.TryGetValue(space, out var jars)) _archives[space] = jars = [];
                jars.Add(jar);
                // English first, so that what the other one lacks is at least that.
                foreach (var code in new[] { "en_us", languageCode }.Distinct())
                    if (ReadEntry(zip, $"assets/{space}/lang/{code}.json") is { } names) AddNames(names, isEnglish: code == "en_us");
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // A jar that is not a zip, or is being replaced at this moment: its things keep their ids.
        }
    }

    private void AddNames(byte[] json, bool isEnglish = false)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, Lenient);
            foreach (var p in doc.RootElement.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() is { Length: > 0 } text)
                {
                    _names[p.Name] = text;
                    if (isEnglish && p.Name.StartsWith("advancement", StringComparison.Ordinal)
                        && p.Name.EndsWith(".title", StringComparison.Ordinal)) _advancementsByTitle[text] = p.Name;
                }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Not a list of names.
        }
    }

    // --- What things are called ---

    public string? ItemName(string id) => Named("item", id) ?? Named("block", id);

    public string? MobName(string id) => Named("entity", id);

    /// <summary>The game's own label of a statistic, or null when it has none.</summary>
    public string? StatName(string id) => Named("stat", id);

    private string? Named(string kind, string id)
    {
        var (space, path) = Split(id);
        return _names.GetValueOrDefault($"{kind}.{space}.{path.Replace('/', '.')}");
    }

    /// <summary>
    /// The title of an advancement here, from the English one: a server announces them in English, whatever
    /// the language of who reads it. Null when no advancement is called that.
    /// </summary>
    public string? AdvancementTitle(string english) =>
        _advancementsByTitle.TryGetValue(english, out var key) ? _names.GetValueOrDefault(key) : null;

    /// <summary>An advancement's title and the item on its picture.</summary>
    public (string? Title, string? IconId) Advancement(string id)
    {
        var (space, path) = Split(id);
        foreach (var folder in new[] { "advancement", "advancements" })   // the plural, before 1.21
        {
            if (Read(space, $"data/{space}/{folder}/{path}.json") is not { } json) continue;
            try
            {
                using var doc = JsonDocument.Parse(json, Lenient);
                if (!doc.RootElement.TryGetProperty("display", out var display)) return default;

                string? title = null, icon = null;
                if (display.TryGetProperty("title", out var t))
                    title = t.ValueKind == JsonValueKind.String ? t.GetString()
                        : Text(t, "translate") is { } key ? _names.GetValueOrDefault(key) ?? Text(t, "fallback")
                        : Text(t, "text");
                if (display.TryGetProperty("icon", out var i)) icon = Text(i, "id") ?? Text(i, "item");
                return (title, icon);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                return default;
            }
        }
        return default;
    }

    private static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;

    // --- What they look like ---

    /// <summary>The faces of a model that say what a thing is, the most telling first.</summary>
    private static readonly string[] Faces =
        ["layer0", "front", "all", "side", "cross", "plant", "crop", "texture", "top", "end", "pattern", "wall",
         "fan", "rail", "torch", "lantern", "wool", "pane", "cactus", "particle"];

    /// <summary>The picture of an item, or of a block as it is seen from the side.</summary>
    public GamePicture? ItemPicture(string id)
    {
        var (space, path) = Split(id);
        // Its own drawing as an item; then whatever its model is made of; then a block of that name.
        foreach (var texture in new[] { $"{space}:item/{path}", FromModel($"{space}:item/{path}"),
                         FromModel($"{space}:block/{path}"), $"{space}:block/{path}" }
                     .Concat(FromDefinitions(space, path)))
            if (texture is not null && Texture(texture) is { } png)
                return new GamePicture(png, IsTinted: space == Vanilla && IsTinted(path));
        return null;
    }

    /// <summary>What a thing whose model is not called like it is made of.</summary>
    /// <remarks>
    /// From 1.21.4 a file says which model an item has at each moment: a clock, one per hour. And what is
    /// only a block, like the carrots of a field, has one per state, the last being the full-grown. What a
    /// model breaks into does not count here: a banner would look like planks.
    /// </remarks>
    private IEnumerable<string?> FromDefinitions(string space, string path) =>
        ModelsIn(space, $"assets/{space}/items/{path}.json")
            .Concat(Enumerable.Reverse(ModelsIn(space, $"assets/{space}/blockstates/{path}.json")))
            .Select(model => FromModel(model, orWhatItBreaksInto: false));

    private List<string> ModelsIn(string space, string file)
    {
        var models = new List<string>();
        if (Read(space, file) is not { } json) return models;
        try
        {
            using var doc = JsonDocument.Parse(json, Lenient);
            Collect(doc.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { /* no models, then */ }
        return models.Distinct().ToList();

        void Collect(JsonElement e)
        {
            if (e.ValueKind == JsonValueKind.Array)
                foreach (var one in e.EnumerateArray()) Collect(one);
            if (e.ValueKind != JsonValueKind.Object) return;
            foreach (var p in e.EnumerateObject())
                if (p.Name == "model" && p.Value.ValueKind == JsonValueKind.String) models.Add(p.Value.GetString()!);
                else Collect(p.Value);
        }
    }

    private static bool IsTinted(string path) =>
        path is "short_grass" or "grass" or "tall_grass" or "fern" or "large_fern" or "vine" or "lily_pad"
        || path.EndsWith("_leaves", StringComparison.Ordinal)
        && !path.StartsWith("cherry", StringComparison.Ordinal) && !path.StartsWith("pale_oak", StringComparison.Ordinal)
        && !path.Contains("azalea", StringComparison.Ordinal);

    /// <summary>Where each mob's face is in its texture. The rest are shown by their spawn egg.</summary>
    private static readonly Dictionary<string, (string[] Files, (int, int, int, int) Face)> MobFaces = new()
    {
        ["zombie"] = (["zombie/zombie"], (8, 8, 8, 8)),
        ["husk"] = (["zombie/husk"], (8, 8, 8, 8)),
        ["drowned"] = (["zombie/drowned"], (8, 8, 8, 8)),
        ["zombie_villager"] = (["zombie_villager/zombie_villager"], (8, 8, 8, 8)),
        ["skeleton"] = (["skeleton/skeleton"], (8, 8, 8, 8)),
        ["stray"] = (["skeleton/stray"], (8, 8, 8, 8)),
        ["bogged"] = (["skeleton/bogged"], (8, 8, 8, 8)),
        ["wither_skeleton"] = (["skeleton/wither_skeleton"], (8, 8, 8, 8)),
        ["creeper"] = (["creeper/creeper"], (8, 8, 8, 8)),
        ["enderman"] = (["enderman/enderman"], (8, 8, 8, 8)),
        ["spider"] = (["spider/spider"], (40, 12, 8, 8)),
        ["cave_spider"] = (["spider/cave_spider"], (40, 12, 8, 8)),
        ["blaze"] = (["blaze", "blaze/blaze"], (8, 8, 8, 8)),
        ["piglin"] = (["piglin/piglin"], (9, 8, 8, 8)),
        ["piglin_brute"] = (["piglin/piglin_brute"], (9, 8, 8, 8)),
        ["zombified_piglin"] = (["piglin/zombified_piglin"], (9, 8, 8, 8)),
        ["vindicator"] = (["illager/vindicator"], (8, 9, 8, 8)),
        ["pillager"] = (["illager/pillager"], (8, 9, 8, 8)),
        ["evoker"] = (["illager/evoker"], (8, 9, 8, 8)),
        ["witch"] = (["witch", "witch/witch"], (8, 9, 8, 8)),
        ["villager"] = (["villager/villager"], (8, 9, 8, 8)),
        ["wandering_trader"] = (["wandering_trader", "wandering_trader/wandering_trader"], (8, 9, 8, 8)),
        ["iron_golem"] = (["iron_golem/iron_golem"], (4, 5, 4, 4)),
        ["ghast"] = (["ghast/ghast"], (16, 16, 16, 16)),
        ["slime"] = (["slime/slime"], (8, 8, 8, 8)),
        ["pig"] = (["pig/pig_temperate", "pig/temperate_pig", "pig/pig"], (8, 8, 8, 8)),
        ["cow"] = (["cow/cow_temperate", "cow/temperate_cow", "cow/cow"], (6, 6, 8, 8)),
        ["chicken"] = (["chicken/chicken_temperate", "chicken/temperate_chicken", "chicken"], (3, 3, 4, 4)),
        ["sheep"] = (["sheep/sheep"], (8, 8, 6, 6)),
        ["wolf"] = (["wolf/wolf"], (4, 4, 6, 6)),
        ["strider"] = (["strider/strider"], (16, 16, 16, 14)),
        ["happy_ghast"] = (["ghast/happy_ghast"], (16, 16, 16, 16)),
        ["player"] = (["player/wide/steve"], (8, 8, 8, 8)),
    };

    public GamePicture? MobPicture(string id)
    {
        var (space, path) = Split(id);
        if (space == Vanilla && MobFaces.TryGetValue(path, out var mob))
            foreach (var file in mob.Files)
                if (Texture($"{Vanilla}:entity/{file}") is { } png) return new GamePicture(png, mob.Face);
        return Texture($"{space}:item/{path}_spawn_egg") is { } egg ? new GamePicture(egg) : null;
    }

    private byte[]? Texture(string id)
    {
        var (space, path) = Split(id);
        return Read(space, $"assets/{space}/textures/{path}.png");
    }

    private string? FromModel(string id, bool orWhatItBreaksInto = true)
    {
        var textures = new Dictionary<string, string>(StringComparer.Ordinal);
        // The model itself says more than what it is based on, so the first word on each face counts.
        for (string? at = id, depth = ""; at is not null && depth!.Length < 12; depth += ".")
        {
            var (space, path) = Split(at);
            at = null;
            if (Read(space, $"assets/{space}/models/{path}.json") is not { } json) break;
            try
            {
                using var doc = JsonDocument.Parse(json, Lenient);
                if (doc.RootElement.TryGetProperty("textures", out var own) && own.ValueKind == JsonValueKind.Object)
                    foreach (var t in own.EnumerateObject())
                        if ((t.Value.ValueKind == JsonValueKind.String ? t.Value.GetString() : Text(t.Value, "sprite")) is { } file)
                            textures.TryAdd(t.Name, file);
                at = Text(doc.RootElement, "parent");
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException) { break; }
        }

        foreach (var face in orWhatItBreaksInto ? Faces.Concat(textures.Keys)
                     : Faces.Append("up").Concat(textures.Keys).Where(f => f != "particle"))
        {
            var file = textures.GetValueOrDefault(face);
            for (var hops = 0; hops < 8 && file is ['#', ..]; hops++) file = textures.GetValueOrDefault(file[1..]);
            if (file is { Length: > 0 } && file[0] != '#') return file;
        }
        return null;
    }

    // --- Reading ---

    private static readonly JsonDocumentOptions Lenient = new()
    { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private readonly ConcurrentDictionary<string, byte[]?> _models = new();

    private byte[]? Read(string space, string file)
    {
        // Models share their parents, so those few are read again and again; a picture only once.
        return file.EndsWith(".json", StringComparison.Ordinal)
            ? _models.GetOrAdd(file, _ => ReadFrom(space, file)) : ReadFrom(space, file);
    }

    private byte[]? ReadFrom(string space, string file)
    {
        foreach (var jar in _archives.GetValueOrDefault(space) ?? [])
        {
            try
            {
                if (jar == _pack)
                {
                    lock (_game)
                        if (ReadEntry(_game, file) is { } own) return own;
                    continue;
                }
                using var zip = Open(jar);
                if (ReadEntry(zip, file) is { } bytes) return bytes;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // Replaced or gone since: the next one, if any.
            }
        }
        return null;
    }

    private static ZipArchive Open(string jar) => new(new FileStream(jar, FileMode.Open, FileAccess.Read,
        FileShare.ReadWrite | FileShare.Delete), ZipArchiveMode.Read);

    private static byte[]? ReadEntry(ZipArchive zip, string name)
    {
        if (zip.GetEntry(name) is not { Length: > 0 and < MaxEntryBytes } entry) return null;
        // As much as it said and no more: a zip can lie about what is inside.
        var bytes = new byte[entry.Length];
        using var stream = entry.Open();
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static (string Space, string Path) Split(string id) =>
        id.IndexOf(':') is var colon and >= 0 ? (id[..colon], id[(colon + 1)..]) : (Vanilla, id);
}
