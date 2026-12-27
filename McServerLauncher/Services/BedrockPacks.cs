using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>What a pack changes.</summary>
internal enum BedrockPackKind
{
    /// <summary>How the game works, on the server.</summary>
    Behavior,

    /// <summary>How it looks and sounds, downloaded by each player.</summary>
    Resource
}

/// <summary>A pack another one needs.</summary>
internal sealed record BedrockPackNeed(string Id, string Version);

/// <summary>One pack in a Bedrock server's folder.</summary>
/// <param name="Id">Its identifier, which is what tells packs apart.</param>
/// <param name="Name">Its name, in English when it has several.</param>
/// <param name="Version">Its version, with dots.</param>
/// <param name="Kind">What it changes.</param>
/// <param name="Needs">The packs it does not work without.</param>
/// <param name="Folder">Where it is.</param>
/// <param name="IsWorlds">Whether it came inside the world, and so cannot be taken out from here.</param>
/// <param name="Active">Whether the world being played uses it.</param>
internal sealed record BedrockPack(
    string Id, string Name, string Version, BedrockPackKind Kind, IReadOnlyList<BedrockPackNeed> Needs,
    string Folder, bool IsWorlds, bool Active);

/// <summary>
/// The packs of a Bedrock server: bringing them from the files players share, and choosing which the
/// world being played uses.
/// </summary>
/// <remarks>
/// <para>
/// A pack is in <c>behavior_packs/</c> or <c>resource_packs/</c>, and does nothing until the world lists
/// it in <c>world_behavior_packs.json</c> or <c>world_resource_packs.json</c>, by identifier and exact
/// version. The server reads both when it starts, says nothing useful about a pack it cannot find and
/// leaves it out, so what a pack needs is checked here.
/// </para>
/// <para>
/// An <c>.mcpack</c> is a zip with one pack; an <c>.mcaddon</c>, a zip with several, as folders or as
/// <c>.mcpack</c> files inside it.
/// </para>
/// </remarks>
internal static partial class BedrockPacks
{
    /// <summary>What a pack is shared as.</summary>
    internal static readonly string[] Extensions = [".mcpack", ".mcaddon", ".zip"];

    /// <summary>The names of the packs the build came with, one to a line.</summary>
    internal const string ShippedFile = ".bedrock-shipped";

    /// <summary>The folders, inside the server's, that hold them.</summary>
    internal static readonly string[] Folders = [FolderOf(BedrockPackKind.Behavior), FolderOf(BedrockPackKind.Resource)];

    private const string ManifestFile = "manifest.json";
    private const string StagingFolder = ".bedrock-import";
    private const long MaxManifestBytes = 1 << 20;
    private const int MaxPacksInFile = 32;
    private const int MaxFolderName = 60;

    /// <summary>What the build's own packs are called, for a folder that was not installed from here.</summary>
    [GeneratedRegex("^(vanilla|chemistry|experimental|editor|server)(_|$)")]
    private static partial Regex ShippedName();

    /// <summary>
    /// The manifests people write have comments and commas left over, and the game reads them.
    /// </summary>
    private static readonly JsonDocumentOptions Lenient = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static string FolderOf(BedrockPackKind kind) =>
        kind == BedrockPackKind.Behavior ? "behavior_packs" : "resource_packs";

    private static string ActiveFile(string serverFolder, string world, BedrockPackKind kind) =>
        Path.Combine(serverFolder, BedrockServer.WorldsFolder, world, $"world_{FolderOf(kind)}.json");

    /// <summary>Whether the world can be told which packs to use: only once the server has made it.</summary>
    internal static bool CanChoose(string serverFolder, string world) =>
        File.Exists(Path.Combine(serverFolder, BedrockServer.WorldsFolder, world, "level.dat"));

    /// <summary>
    /// The packs of one kind: the ones in use first, in their order, and then the rest by name. The ones
    /// the build ships are left out unless the world uses them.
    /// </summary>
    internal static IReadOnlyList<BedrockPack> List(string serverFolder, string world, BedrockPackKind kind)
    {
        var active = ReadActive(serverFolder, world, kind).Select(a => a.Id).ToList();
        var shipped = Shipped(serverFolder);
        var packs = new Dictionary<string, BedrockPack>(StringComparer.OrdinalIgnoreCase);
        foreach (var (root, isWorlds) in new[]
                 {
                     (Path.Combine(serverFolder, FolderOf(kind)), false),
                     (Path.Combine(serverFolder, BedrockServer.WorldsFolder, world, FolderOf(kind)), true),
                 })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var folder in Directory.EnumerateDirectories(root))
            {
                // With none in use there is no need to open the build's own, which are dozens.
                var isShipped = !isWorlds && shipped(FolderOf(kind), Path.GetFileName(folder));
                if (isShipped && active.Count == 0) continue;
                if (ReadManifest(folder) is not { } pack) continue;
                var isActive = active.Contains(pack.Id, StringComparer.OrdinalIgnoreCase);
                if (isShipped && !isActive) continue;
                packs.TryAdd(pack.Id, pack with { Kind = kind, IsWorlds = isWorlds, Active = isActive });
            }
        }

        return packs.Values
            .OrderBy(p => p.Active ? active.FindIndex(id => id.Equals(p.Id, StringComparison.OrdinalIgnoreCase)) : int.MaxValue)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// Brings every pack in a file. One that is already there is replaced, which is how a pack is updated,
    /// so the server must be stopped then.
    /// </summary>
    /// <returns>The packs brought.</returns>
    /// <exception cref="UserFacingException">The file holds no pack, or one that cannot go in now.</exception>
    internal static IReadOnlyList<BedrockPack> Import(string serverFolder, string file, bool serverIsStopped,
        CancellationToken ct = default)
    {
        var staging = Path.Combine(serverFolder, StagingFolder);
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);
        try
        {
            var found = Unpack(file, staging, ct);
            if (found.Count == 0) throw NotAPack();

            var moves = found.Select(p => (Pack: p, Old: Existing(serverFolder, p))).ToList();
            if (!serverIsStopped && moves.Any(m => m.Old is not null))
                throw new UserFacingException(Localizer.Get("Packs_StopToReplace"));

            var brought = new List<BedrockPack>();
            foreach (var (pack, old) in moves)
            {
                var root = Path.Combine(serverFolder, FolderOf(pack.Kind));
                Directory.CreateDirectory(root);
                var target = old ?? FreeFolder(root, pack.Name);
                // Aside first, so that a pack is never half one version and half another.
                var aside = Path.Combine(staging, "old-" + brought.Count);
                if (old is not null) Patiently.Do(() => Directory.Move(old, aside));
                try
                {
                    Patiently.Do(() => Directory.Move(pack.Folder, target));
                }
                catch
                {
                    if (old is not null) Patiently.Do(() => Directory.Move(aside, old));
                    throw;
                }
                brought.Add(pack with { Folder = target });
            }
            return brought;
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Safe.Note("Bedrock", "the folder of an import could not be deleted", ex);
            }
        }
    }

    /// <summary>The identifiers of every pack there is, the build's own included.</summary>
    internal static IReadOnlySet<string> Ids(string serverFolder, string world) =>
        Enum.GetValues<BedrockPackKind>().SelectMany(k => All(serverFolder, world, k))
            .Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="pack"/> needs one that is not among <paramref name="ids"/>.</summary>
    internal static bool IsMissingSomething(BedrockPack pack, IReadOnlySet<string> ids) =>
        pack.Needs.Any(n => !ids.Contains(n.Id));

    /// <summary>
    /// Has the world use <paramref name="pack"/> from the next start, with the packs it needs, or stop
    /// using it.
    /// </summary>
    /// <exception cref="UserFacingException">Something it needs is missing, or something in use needs it.</exception>
    internal static void SetActive(string serverFolder, string world, BedrockPack pack, bool active)
    {
        if (!CanChoose(serverFolder, world)) throw new UserFacingException(Localizer.Get("Packs_NoWorld"));
        if (!active)
        {
            var user = Enum.GetValues<BedrockPackKind>().SelectMany(k => List(serverFolder, world, k))
                .FirstOrDefault(p => p.Active && p.Id != pack.Id && NeedsPack(p, pack));
            if (user is not null) throw new UserFacingException(Localizer.Format("Packs_UsedByFmt", user.Name));
            var left = ReadActive(serverFolder, world, pack.Kind).Where(a => !Same(a.Id, pack.Id)).ToList();
            WriteActive(serverFolder, world, pack.Kind, left);
            return;
        }

        if (IsMissingSomething(pack, Ids(serverFolder, world)))
            throw new UserFacingException(Localizer.Get("Packs_MissingNeed"));
        foreach (var each in WithNeeds(serverFolder, world, pack))
        {
            var list = ReadActive(serverFolder, world, each.Kind);
            // Written again even if it is there: the version has to be the one the folder has.
            var at = list.FindIndex(a => Same(a.Id, each.Id));
            var entry = new ActivePack(each.Id, each.Version);
            if (at < 0) list.Add(entry);
            else list[at] = entry;
            WriteActive(serverFolder, world, each.Kind, list);
        }
    }

    /// <summary>Moves a pack in use one place up or down the list.</summary>
    internal static void Move(string serverFolder, string world, BedrockPack pack, int by)
    {
        // Past the neighbour that is on screen: the world can also list packs that are not here.
        var shown = List(serverFolder, world, pack.Kind).Where(p => p.Active).ToList();
        var at = shown.FindIndex(p => Same(p.Id, pack.Id));
        if (at < 0 || at + by < 0 || at + by >= shown.Count) return;

        var list = ReadActive(serverFolder, world, pack.Kind);
        var from = list.FindIndex(a => Same(a.Id, pack.Id));
        var to = list.FindIndex(a => Same(a.Id, shown[at + by].Id));
        (list[from], list[to]) = (list[to], list[from]);
        WriteActive(serverFolder, world, pack.Kind, list);
    }

    /// <summary>Stops using a pack and deletes its folder. The server must be stopped.</summary>
    internal static void Delete(string serverFolder, string world, BedrockPack pack)
    {
        if (pack.IsWorlds) return;
        if (pack.Active) SetActive(serverFolder, world, pack, active: false);
        Directory.Delete(pack.Folder, recursive: true);
    }

    /// <summary>Writes down which packs a build brings, so that they are not listed as the owner's.</summary>
    /// <remarks>
    /// Added to the ones of the builds before it: an update leaves in place what the new one no longer
    /// brings, and going back brings the old ones again.
    /// </remarks>
    internal static void RememberShipped(string buildFolder, string serverFolder)
    {
        var file = Path.Combine(serverFolder, ShippedFile);
        // With no list yet the folder was not installed from here, and only the names tell.
        var before = File.Exists(file)
            ? File.ReadAllLines(file)
            : FoldersIn(serverFolder).Where(name => ShippedName().IsMatch(Path.GetFileName(name)));
        File.WriteAllLines(file, before.Union(FoldersIn(buildFolder), StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>The pack folders in <paramref name="root"/>, as <c>behavior_packs/vanilla</c>.</summary>
    private static IEnumerable<string> FoldersIn(string root) =>
        Enum.GetValues<BedrockPackKind>().Select(FolderOf)
            .Where(f => Directory.Exists(Path.Combine(root, f)))
            .SelectMany(f => Directory.EnumerateDirectories(Path.Combine(root, f))
                .Select(d => f + "/" + Path.GetFileName(d)));

    private static Func<string, string, bool> Shipped(string serverFolder)
    {
        try
        {
            var file = Path.Combine(serverFolder, ShippedFile);
            if (File.Exists(file))
            {
                var known = File.ReadAllLines(file).ToHashSet(StringComparer.OrdinalIgnoreCase);
                return (folder, name) => known.Contains(folder + "/" + name);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Safe.Note("Bedrock", "the list of the build's own packs could not be read", ex);
        }
        return (_, name) => ShippedName().IsMatch(name);
    }

    // ---------------------------------------------------------------- which are in use

    private sealed record ActivePack(string Id, string Version);

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private static List<ActivePack> ReadActive(string serverFolder, string world, BedrockPackKind kind)
    {
        var active = new List<ActivePack>();
        try
        {
            if (ReadJson(ActiveFile(serverFolder, world, kind)) is not { } json) return active;
            using (json)
            {
                if (json.RootElement.ValueKind != JsonValueKind.Array) return active;
                foreach (var entry in json.RootElement.EnumerateArray())
                    if (Text(entry, "pack_id") is { } id && VersionOf(entry) is { } version)
                        active.Add(new ActivePack(id, version));
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Safe.Note("Bedrock", "the packs a world uses could not be read", ex);
        }
        return active;
    }

    private static void WriteActive(string serverFolder, string world, BedrockPackKind kind, List<ActivePack> packs)
    {
        using var memory = new MemoryStream();
        using (var json = new Utf8JsonWriter(memory, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartArray();
            foreach (var pack in packs)
            {
                json.WriteStartObject();
                json.WriteString("pack_id", pack.Id);
                WriteVersion(json, pack.Version);
                json.WriteEndObject();
            }
            json.WriteEndArray();
        }
        AtomicTextFile.WriteIfChanged(ActiveFile(serverFolder, world, kind), Encoding.UTF8.GetString(memory.ToArray()));
    }

    /// <summary>Three numbers as a list, which every version reads; anything else as it was written.</summary>
    private static void WriteVersion(Utf8JsonWriter json, string version)
    {
        var parts = version.Split('.');
        if (parts.Length != 3 || !parts.All(p => int.TryParse(p, out _)))
        {
            json.WriteString("version", version);
            return;
        }
        json.WriteStartArray("version");
        foreach (var part in parts) json.WriteNumberValue(int.Parse(part));
        json.WriteEndArray();
    }

    private static bool NeedsPack(BedrockPack user, BedrockPack needed) => user.Needs.Any(n => Same(n.Id, needed.Id));

    /// <summary>The pack and everything it needs, each once, however they point at each other.</summary>
    private static List<BedrockPack> WithNeeds(string serverFolder, string world, BedrockPack pack)
    {
        var all = Enum.GetValues<BedrockPackKind>().SelectMany(k => All(serverFolder, world, k)).ToList();
        var chosen = new List<BedrockPack> { pack };
        for (var i = 0; i < chosen.Count; i++)
            chosen.AddRange(all.Where(p => NeedsPack(chosen[i], p) && !chosen.Any(c => Same(c.Id, p.Id))).ToList());
        return chosen;
    }

    // ---------------------------------------------------------------- reading packs

    /// <summary>Every pack there is of a kind, the build's own included: something can need one of those.</summary>
    private static IEnumerable<BedrockPack> All(string serverFolder, string world, BedrockPackKind kind) =>
        new[]
            {
                Path.Combine(serverFolder, FolderOf(kind)),
                Path.Combine(serverFolder, BedrockServer.WorldsFolder, world, FolderOf(kind)),
            }
            .Where(Directory.Exists).SelectMany(Directory.EnumerateDirectories)
            .Select(ReadManifest).OfType<BedrockPack>().Select(p => p with { Kind = kind });

    private static string? Existing(string serverFolder, BedrockPack pack)
    {
        var root = Path.Combine(serverFolder, FolderOf(pack.Kind));
        return !Directory.Exists(root) ? null
            : Directory.EnumerateDirectories(root).FirstOrDefault(d => ReadManifest(d) is { } p && Same(p.Id, pack.Id));
    }

    /// <summary>Unpacks a file, and the packs inside it that are files themselves, and finds every pack.</summary>
    private static List<BedrockPack> Unpack(string file, string staging, CancellationToken ct)
    {
        var outer = Path.Combine(staging, "0");
        Directory.CreateDirectory(outer);
        UnpackOne(file, outer, ct);

        var inside = Directory.EnumerateFiles(outer, "*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f).Equals(".mcpack", StringComparison.OrdinalIgnoreCase)).ToList();
        if (inside.Count > MaxPacksInFile) throw NotAPack();
        for (var i = 0; i < inside.Count; i++)
        {
            var folder = Path.Combine(staging, (i + 1).ToString());
            Directory.CreateDirectory(folder);
            UnpackOne(inside[i], folder, ct);
        }

        // A pack can have a "manifest.json" deeper in it that is not one: only the outermost count.
        var packs = new List<BedrockPack>();
        foreach (var manifest in Directory.EnumerateFiles(staging, ManifestFile, SearchOption.AllDirectories)
                     .OrderBy(f => f.Length))
        {
            var folder = Path.GetDirectoryName(manifest)!;
            if (packs.Any(p => folder.StartsWith(p.Folder + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
                continue;
            if (ReadManifest(folder) is { } pack && !packs.Any(p => Same(p.Id, pack.Id))) packs.Add(pack);
        }
        return packs.Count <= MaxPacksInFile ? packs : throw NotAPack();
    }

    private static void UnpackOne(string file, string folder, CancellationToken ct)
    {
        try
        {
            BoundedZip.Unpack(file, folder, NotAPack, ct);
        }
        catch (InvalidDataException)
        {
            throw NotAPack();   // not a zip at all
        }
    }

    /// <summary>The pack in a folder, or null when there is none, or one of a kind a server has no use for.</summary>
    internal static BedrockPack? ReadManifest(string folder)
    {
        try
        {
            using var json = ReadJson(Path.Combine(folder, ManifestFile));
            if (json?.RootElement is not { ValueKind: JsonValueKind.Object } root
                || !root.TryGetProperty("header", out var header)
                || Text(header, "uuid") is not { } id || !Guid.TryParse(id, out _)
                || VersionOf(header) is not { } version
                || KindOf(root) is not { } kind)
                return null;

            return new BedrockPack(id, NameOf(folder, Text(header, "name")), version, kind, NeedsOf(root),
                folder, IsWorlds: false, Active: false);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static JsonDocument? ReadJson(string path)
    {
        var file = new FileInfo(path);
        // Read as text, which drops the mark some editors leave at the start and the parser refuses.
        return file.Exists && file.Length <= MaxManifestBytes
            ? JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8), Lenient)
            : null;
    }

    private static BedrockPackKind? KindOf(JsonElement root)
    {
        if (!root.TryGetProperty("modules", out var modules) || modules.ValueKind != JsonValueKind.Array) return null;
        foreach (var module in modules.EnumerateArray())
            switch (Text(module, "type"))
            {
                case "data" or "script" or "javascript": return BedrockPackKind.Behavior;
                case "resources": return BedrockPackKind.Resource;
            }
        return null;   // a skin pack or a world template
    }

    /// <remarks>The ones by name are modules of the server's own, such as its script library.</remarks>
    private static List<BedrockPackNeed> NeedsOf(JsonElement root)
    {
        var needs = new List<BedrockPackNeed>();
        if (root.TryGetProperty("dependencies", out var all) && all.ValueKind == JsonValueKind.Array)
            foreach (var need in all.EnumerateArray())
                if (Text(need, "uuid") is { } id && VersionOf(need) is { } version)
                    needs.Add(new BedrockPackNeed(id, version));
        return needs;
    }

    /// <summary>A version is a list of numbers, or since format 3 a text.</summary>
    private static string? VersionOf(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("version", out var version)) return null;
        return version.ValueKind switch
        {
            JsonValueKind.String => version.GetString(),
            JsonValueKind.Array when version.GetArrayLength() is > 0 and <= 4
                && version.EnumerateArray().All(n => n.ValueKind == JsonValueKind.Number) =>
                string.Join('.', version.EnumerateArray().Select(n => n.GetRawText())),
            _ => null,
        };
    }

    /// <summary>The name to show: many packs put a key there, and the text in their language files.</summary>
    private static string NameOf(string folder, string? name)
    {
        var fallback = Path.GetFileName(folder);
        if (string.IsNullOrWhiteSpace(name)) return fallback;
        if (name.Contains(' ') || !name.Contains('.')) return Plain(name, fallback);

        var texts = new FileInfo(Path.Combine(folder, "texts", "en_US.lang"));
        if (!texts.Exists || texts.Length > MaxManifestBytes) return Plain(name, fallback);
        var line = File.ReadLines(texts.FullName).FirstOrDefault(l => l.StartsWith(name + "=", StringComparison.Ordinal));
        return Plain(line?[(name.Length + 1)..] ?? name, fallback);
    }

    /// <summary>Without colour codes or control characters, and on one line.</summary>
    private static string Plain(string text, string fallback)
    {
        var plain = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
            if (text[i] == (char)0xA7) i++;
            else if (!char.IsControl(text[i])) plain.Append(text[i]);
        var name = plain.ToString().Trim();
        return name.Length == 0 ? fallback : name.Length > 80 ? name[..80] : name;
    }

    private static string FreeFolder(string root, string name)
    {
        var clean = BedrockWorlds.CleanName(name) ?? "pack";
        if (ShippedName().IsMatch(clean)) clean = "pack " + clean;   // or it would pass for the build's own
        if (clean.Length > MaxFolderName) clean = clean[..MaxFolderName].TrimEnd(' ', '.');
        var free = Path.Combine(root, clean);
        for (var n = 2; Path.Exists(free); n++) free = Path.Combine(root, $"{clean} ({n})");
        return free;
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static UserFacingException NotAPack() => new(Localizer.Get("Packs_NotAPack"));
}
