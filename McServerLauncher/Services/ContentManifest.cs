using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// What a mod or plugin jar says about itself: the names it provides, and the ones it needs.
/// </summary>
/// <remarks>
/// <para>
/// The jar is the authority, not the store. Verified live in August 2026: Explorify declares no
/// dependencies at all on Modrinth while its own <c>fabric.mod.json</c> requires <c>fabric-api</c>,
/// which is exactly the crash that started this. Asking the store also means asking the network,
/// and the two calls that would answer swallow every error and return an empty result — offline,
/// the app would cheerfully report that nothing is missing right before the server failed to boot.
/// Reading the jars answers the same question in milliseconds, with no network and no lying.
/// </para>
/// <para>
/// Three formats, because "all your mods and plugins" is not true otherwise: Fabric's
/// <c>fabric.mod.json</c>, Bukkit's <c>plugin.yml</c> (which Paper and Purpur use), and
/// Forge/NeoForge's <c>mods.toml</c>. Only the handful of keys that name things is parsed — no YAML
/// or TOML library is added for it, the same choice already made for Geyser's config. Anything this
/// does not understand reads as "declares nothing", which is the safe direction: the check stays
/// quiet rather than blocking a start over something it misread.
/// </para>
/// </remarks>
public static class ContentManifest
{
    /// <summary>One jar: what it offers under what names, and what it needs to be there.</summary>
    /// <param name="FileName">The jar's own file name, for saying who needs what.</param>
    /// <param name="Provides">Every id this jar answers to, including its own.</param>
    /// <param name="Requires">Ids that must be present for it to load.</param>
    public record Manifest(string FileName, IReadOnlyList<string> Provides, IReadOnlyList<string> Requires)
    {
        /// <summary>
        /// Where the jar says it runs, if it says.
        /// </summary>
        /// <remarks>
        /// An <c>init</c> property with a default rather than a fourth positional parameter, so
        /// that not one existing call site or test has to change to gain it. Everything that does
        /// not set it keeps reading <see cref="ContentSide.Unspecified"/>, which is what the jars
        /// that say nothing mean anyway.
        /// </remarks>
        public ContentSide Side { get; init; } = ContentSide.Unspecified;

        /// <summary>
        /// The id the jar gives itself, or null if it gives none.
        /// </summary>
        /// <remarks>
        /// Only the jar's own: Fabric's <c>id</c>, the first <c>modId</c> under <c>[[mods]]</c>, a
        /// plugin's <c>name</c>. Not its <c>provides</c> aliases and not anything bundled inside it,
        /// which <see cref="Provides"/> does include. The difference is the whole point: a mod that
        /// carries fabric-api inside itself provides <c>fabric-api</c>, but it is not fabric-api, and
        /// deciding it was another copy of fabric-api would delete it.
        /// </remarks>
        public string? Id { get; init; }

        /// <summary>True when what is here was read from a <c>fabric.mod.json</c>.</summary>
        public bool FromFabricJson { get; init; }

        /// <summary>The name the jar shows people, if it declares one.</summary>
        public string? Name { get; init; }

        /// <summary>
        /// Every id the jar mentions needing in any way: hard requirements, but also the ones it only
        /// recommends, suggests, softly depends on or marks optional.
        /// </summary>
        /// <remarks>
        /// <see cref="Requires"/> is what blocks a start, so it is strict. This is the opposite: it
        /// answers "does anything here still use that library?", where counting too little means
        /// offering to delete something a mod uses. Raw, as the jar wrote them — the loader's own ids
        /// are not filtered, and Fabric's old <c>fabric</c> alias is left for the reader to resolve.
        /// <c>breaks</c>, <c>conflicts</c> and incompatible dependencies are not references.
        /// </remarks>
        public IReadOnlyList<string> References { get; init; } = Array.Empty<string>();

        /// <summary>
        /// The ids the jar answers to by itself: its own and its <c>provides</c> aliases, without
        /// anything bundled inside it. <see cref="Provides"/> when it bundles nothing.
        /// </summary>
        /// <remarks>
        /// malilib carries three Fabric API modules inside itself. Asked "who provides
        /// fabric-resource-loader-v1?", <see cref="Provides"/> rightly says malilib does — and then
        /// every mod that uses that module looked like it used malilib.
        /// </remarks>
        public IReadOnlyList<string> OwnProvides
        {
            get => _ownProvides ?? Provides;
            init => _ownProvides = value;
        }

        private readonly IReadOnlyList<string>? _ownProvides;

        public static Manifest Empty(string fileName) =>
            new(fileName, Array.Empty<string>(), Array.Empty<string>());

        /// <summary>True when the jar said nothing this app can act on.</summary>
        public bool IsSilent => Provides.Count == 0 && Requires.Count == 0;
    }

    /// <summary>
    /// Where a jar declares it runs, read out of its own manifest.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="Unspecified"/> and <see cref="Both"/> are kept apart because they are different
    /// things to have read in a file, not because one is worth more than the other. Measured
    /// against a real modpack, <c>environment: "*"</c> turned out to carry no information at all:
    /// eleven jars out of eleven declared it, Floodgate among them, which is a Bedrock
    /// authentication plugin with nothing to do on a client. It is what the template writes.
    /// <c>ExportSelection</c> therefore treats the two identically, and only <c>client</c> and
    /// <c>server</c> count as anybody having said anything.
    /// </para>
    /// <para>
    /// Anything unrecognised reads as <see cref="Unspecified"/>, like every other value this file
    /// does not understand.
    /// </para>
    /// </remarks>
    public enum ContentSide
    {
        /// <summary>The jar did not say. Not the same as having said "both".</summary>
        Unspecified,

        /// <summary>The jar says it runs on both sides.</summary>
        Both,

        /// <summary>The jar says it is client-side only.</summary>
        Client,

        /// <summary>The jar says it is server-side only.</summary>
        Server
    }

    /// <summary>
    /// Ids the loader itself supplies, which no download could ever satisfy.
    /// </summary>
    /// <remarks>
    /// One set for every loader rather than one per format. A Fabric jar never asks for
    /// <c>neoforge</c>, so the extra names cost nothing, and keeping a single list means a loader
    /// name can never be missed in one reader and handled in another.
    /// <para>
    /// <c>mixinextras</c> is here because the loaders ship it inside themselves — Fabric Loader has
    /// since 0.15, and so do current Forge and NeoForge — so it lives in the server's
    /// <c>libraries/</c> and never in <c>mods/</c>. Lithium asks for it by name, and the check
    /// reported it missing on servers where the loader's own startup log lists it as loaded.
    /// </para>
    /// </remarks>
    private static readonly HashSet<string> LoaderProvided = new(StringComparer.OrdinalIgnoreCase)
    {
        "minecraft", "java", "fabricloader", "fabric",      // Fabric
        "mixinextras",                                       // bundled by every current loader
        "forge", "neoforge", "fml",                          // Forge and NeoForge
        "bukkit", "spigot", "paper", "purpur", "server"      // Bukkit and its descendants
    };

    /// <summary>
    /// Reads a jar's manifest with no server in mind: a jar with several formats reads as Fabric.
    /// Anything about a particular server uses <see cref="Read(string, ServerType)"/>.
    /// </summary>
    public static Manifest Read(string jarPath) => Read(jarPath, ServerType.Fabric);

    /// <summary>
    /// Reads a jar's manifest as a server of this type would. Never throws: an unreadable jar
    /// declares nothing.
    /// </summary>
    /// <remarks>
    /// Some jars are universal: ViaVersion and ViaBackwards carry both <c>plugin.yml</c> and
    /// <c>fabric.mod.json</c>, and only the second asks for <c>viafabric</c>. Read as Fabric on a
    /// Paper server, they held up the start over a mod that server would never load.
    /// </remarks>
    public static Manifest Read(string jarPath, ServerType type) => Read(jarPath, type, MaxNestedTotalBytes);

    /// <summary>The same, with a smaller budget for nested jars; for tests.</summary>
    internal static Manifest Read(string jarPath, ServerType type, long nestedTotalBytes)
    {
        var name = Path.GetFileName(jarPath);
        try
        {
            using var zip = ZipFile.OpenRead(jarPath);
            return FromArchive(zip, name, type, depth: 0, new NestedBudget { Left = nestedTotalBytes });
        }
        catch
        {
            // A jar that cannot be opened is a problem for the loader to report, not a reason for
            // this app to refuse to start the server.
            return Manifest.Empty(name);
        }
    }

    /// <summary>
    /// How deep to follow jars inside jars. Real mods go one level down, occasionally two.
    /// </summary>
    private const int MaxNesting = 3;

    /// <summary>A nested jar bigger than this is not metadata worth reading into memory.</summary>
    private const long MaxNestedBytes = 64L * 1024 * 1024;

    /// <summary>What all the jars inside one jar may expand to, at every depth together.</summary>
    private const long MaxNestedTotalBytes = 256L * 1024 * 1024;

    /// <summary>What is left of <see cref="MaxNestedTotalBytes"/> while one jar is read.</summary>
    private sealed class NestedBudget
    {
        public long Left;
    }

    /// <summary>One archive's manifest, with everything bundled inside it counted as provided.</summary>
    /// <remarks>
    /// <para>
    /// Both loaders let a mod carry other mods inside itself — Fabric under <c>META-INF/jars/</c>,
    /// Forge and NeoForge under <c>META-INF/jarjar/</c> — and load them as if they had been
    /// installed separately. <c>fabric-api</c> is forty-odd modules shipped that way, and Xaero's
    /// minimap carries <c>xaerolib</c> in its own jar. Reading only the outer manifest reported every
    /// one of those as missing: a server that started perfectly was told, before starting, that six
    /// dependencies had to be installed by hand, and the store was then asked for ids it could never
    /// resolve because they are modules, not projects.
    /// </para>
    /// <para>
    /// What a bundled jar <em>provides</em> is added; what it <em>requires</em> is not. The author
    /// ships the bundle as a unit, and a gap inside it is the loader's to report — pulling nested
    /// requirements in would invent missing dependencies, which is the very failure this fixes.
    /// </para>
    /// </remarks>
    private static Manifest FromArchive(ZipArchive zip, string name, ServerType type, int depth,
        NestedBudget budget)
    {
        var own = OwnManifest(zip, name, type);

        if (depth >= MaxNesting) return own;

        var bundled = zip.Entries
            .Where(IsNestedJar)
            .SelectMany(entry => ProvidedByNested(entry, type, depth + 1, budget))
            .ToList();

        if (bundled.Count == 0) return own;

        var provides = own.Provides
            .Concat(bundled)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // A jar that needs something it carries itself is not waiting on anything.
        var requires = own.Requires
            .Where(r => !provides.Contains(r, StringComparer.OrdinalIgnoreCase))
            .ToList();

        return own with { Provides = provides, Requires = requires, OwnProvides = own.Provides };
    }

    /// <summary>
    /// The one format that counts: a jar shipping two is one jar, not two. The server's own comes
    /// first; a jar that does not have it is read from whatever else it carries.
    /// </summary>
    private static Manifest OwnManifest(ZipArchive zip, string name, ServerType type)
    {
        var found = type switch
        {
            ServerType.Paper or ServerType.Purpur =>
                FromPluginYml(zip, name) ?? FromFabric(zip, name) ?? FromModsToml(zip, name),
            ServerType.Forge or ServerType.NeoForge =>
                FromModsToml(zip, name) ?? FromFabric(zip, name) ?? FromPluginYml(zip, name),
            _ => FromFabric(zip, name) ?? FromPluginYml(zip, name) ?? FromModsToml(zip, name)
        };

        return found ?? Manifest.Empty(name);
    }

    /// <summary>Where the two loaders put the jars they carry inside another jar.</summary>
    /// <remarks>
    /// Matched on the location both loaders use rather than on each one's index file, so a nested
    /// jar is found whichever format listed it — and one the index forgot is still counted, which
    /// errs towards reporting less missing, the safe direction for a check that can block a start.
    /// </remarks>
    private static bool IsNestedJar(ZipArchiveEntry entry) =>
        entry.FullName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) &&
        (entry.FullName.StartsWith("META-INF/jars/", StringComparison.OrdinalIgnoreCase) ||
         entry.FullName.StartsWith("META-INF/jarjar/", StringComparison.OrdinalIgnoreCase));

    /// <summary>The ids a jar inside a jar answers to. Empty if it cannot be read.</summary>
    private static IReadOnlyList<string> ProvidedByNested(ZipArchiveEntry entry, ServerType type, int depth,
        NestedBudget budget)
    {
        var limit = Math.Min(MaxNestedBytes, budget.Left);
        if (limit <= 0) return Array.Empty<string>();

        try
        {
            // ZipArchive needs a seekable stream, and an entry's is not.
            MemoryStream expanded;
            try
            {
                expanded = ZipEntryReader.Open(entry, limit);
            }
            catch (InvalidDataException)
            {
                // Charged even though nothing is kept: it was inflated all the same.
                budget.Left -= limit;
                return Array.Empty<string>();
            }

            using var buffer = expanded;
            budget.Left -= buffer.Length;

            using var inner = new ZipArchive(buffer, ZipArchiveMode.Read);
            return FromArchive(inner, Path.GetFileName(entry.FullName), type, depth, budget).Provides;
        }
        catch
        {
            // Same rule as the outer jar: unreadable means it declares nothing.
            return Array.Empty<string>();
        }
    }

    /// <summary>Every enabled jar in a server's content folder.</summary>
    /// <remarks>
    /// <c>.jar.disabled</c> files are skipped, and that is the whole point of the extension: a
    /// disabled mod neither provides anything nor needs anything, and counting it would both hide a
    /// real gap and invent a fake one.
    /// </remarks>
    public static IReadOnlyList<Manifest> ReadFolder(string folder, ServerType type)
    {
        if (!Directory.Exists(folder)) return Array.Empty<Manifest>();

        return Directory.EnumerateFiles(folder, "*.jar", SearchOption.TopDirectoryOnly)
            .Select(path => Read(path, type))
            .ToList();
    }

    /// <summary>One jar in a content folder, switched on or off.</summary>
    /// <param name="Path">The file as it is on disk, <c>.disabled</c> included.</param>
    /// <param name="Enabled">False for a <c>.jar.disabled</c>.</param>
    /// <param name="Manifest">What the jar says about itself.</param>
    public sealed record Entry(string Path, bool Enabled, Manifest Manifest);

    /// <summary>
    /// Every jar in a content folder, the disabled ones too.
    /// </summary>
    /// <remarks>
    /// The opposite choice to <see cref="ReadFolder"/>, for the opposite question. Which jars load is
    /// a question about enabled ones only; which jars are copies of the same mod is not — a disabled
    /// old version is exactly the leftover that has to go when the mod is updated.
    /// </remarks>
    /// <param name="folder">The content folder.</param>
    /// <param name="read">How to read one jar; a cache passes itself here.</param>
    public static IReadOnlyList<Entry> ReadAll(string folder, Func<string, Manifest>? read = null)
    {
        if (!Directory.Exists(folder)) return Array.Empty<Entry>();
        read ??= Read;

        return Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
            .Where(IsContentFile)
            .Select(path => new Entry(path, !IsDisabled(path), read(path)))
            .ToList();
    }

    /// <summary>A <c>.jar</c> or a <c>.jar.disabled</c>: what the content tab lists.</summary>
    public static bool IsContentFile(string path) =>
        path.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) || IsDisabled(path);

    /// <summary>A <c>.jar.disabled</c>: switched off, kept in the folder.</summary>
    public static bool IsDisabled(string path) =>
        path.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase);

    /// <summary>The content folder of a server, whether it takes mods or plugins.</summary>
    public static string FolderOf(ServerConfig config) =>
        Path.Combine(config.FolderPath, ServerTypeCatalog.ContentFolder(config.Type));

    // --- Fabric: fabric.mod.json ---

    private static Manifest? FromFabric(ZipArchive zip, string fileName)
    {
        var entry = zip.GetEntry("fabric.mod.json");
        if (entry is null) return null;

        using var stream = ZipEntryReader.Open(entry);
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;

        var provides = new List<string>();
        var ownId = root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
            ? id.GetString()
            : null;
        if (ownId is not null) provides.Add(ownId);

        var display = root.TryGetProperty("name", out var named) && named.ValueKind == JsonValueKind.String
            ? named.GetString()
            : null;

        // "provides" is how a mod says it also answers to another id — a fork standing in for the
        // original, or one jar carrying what used to be several. Ignoring it invents missing
        // dependencies for mods that are in fact perfectly satisfied.
        if (root.TryGetProperty("provides", out var alias) && alias.ValueKind == JsonValueKind.Array)
            provides.AddRange(alias.EnumerateArray()
                .Where(v => v.ValueKind == JsonValueKind.String)
                .Select(v => v.GetString()!));

        // "depends" only. "recommends" and "suggests" are the author's advice, and blocking a start
        // over advice would make the check something people turn off.
        var requires = new List<string>();
        if (root.TryGetProperty("depends", out var depends) && depends.ValueKind == JsonValueKind.Object)
            requires.AddRange(depends.EnumerateObject().Select(p => p.Name));

        var references = new List<string>(requires);
        foreach (var advice in new[] { "recommends", "suggests" })
            if (root.TryGetProperty(advice, out var block) && block.ValueKind == JsonValueKind.Object)
                references.AddRange(block.EnumerateObject().Select(p => p.Name));

        // "environment" is Fabric's own word for the side. The entrypoints are deliberately not
        // consulted as well: a jar with both a client and a server entrypoint is a jar that runs on
        // both, which is what the absence of an "environment" already says.
        var side = root.TryGetProperty("environment", out var env) && env.ValueKind == JsonValueKind.String
            ? env.GetString() switch
            {
                "*" => ContentSide.Both,
                "client" => ContentSide.Client,
                "server" => ContentSide.Server,
                _ => ContentSide.Unspecified
            }
            : ContentSide.Unspecified;

        return Build(fileName, provides, requires) with
        {
            Side = side,
            FromFabricJson = true,
            Id = Clean(ownId),
            Name = Clean(display),
            References = CleanList(references)
        };
    }

    // --- Bukkit, Paper, Purpur: plugin.yml ---

    private static Manifest? FromPluginYml(ZipArchive zip, string fileName)
    {
        var entry = zip.GetEntry("plugin.yml") ?? zip.GetEntry("paper-plugin.yml");
        if (entry is null) return null;

        using var reader = new StreamReader(ZipEntryReader.Open(entry));
        var text = reader.ReadToEnd();

        var provides = new List<string>();
        var name = ScalarValue(text, "name");
        if (name is not null) provides.Add(name);

        // "provides" exists in plugin.yml too, and means the same thing it does in Fabric.
        provides.AddRange(ListValue(text, "provides"));

        // "depend" blocks loading; "softdepend" only asks to be loaded later if present, so a
        // missing one is not a failure and must not stop a start.
        //
        // Server by definition, and the one side that needs no parsing to know: a Bukkit plugin
        // runs in the server and there is no client half of the platform for it to run in.
        var depend = ListValue(text, "depend");
        var references = depend
            .Concat(ListValue(text, "softdepend"))
            .Concat(PaperPluginDependencies(text));

        return Build(fileName, provides, depend) with
        {
            Side = ContentSide.Server,
            Id = Clean(name),
            Name = Clean(name),
            References = CleanList(references)
        };
    }

    /// <summary>
    /// The plugins named in a <c>paper-plugin.yml</c>'s <c>dependencies:</c> block.
    /// </summary>
    /// <remarks>
    /// Paper's own format nests them two levels down, under <c>server:</c> and <c>bootstrap:</c>,
    /// each name a key with its options beneath it:
    /// <code>
    /// dependencies:
    ///   server:
    ///     Vault:
    ///       load: BEFORE
    ///       required: false
    /// </code>
    /// The levels are told apart by indentation alone — the first one seen is the section, the next
    /// deeper one the names, anything deeper still their options — since no YAML library is used here.
    /// Every name counts, required or not: this feeds <see cref="Manifest.References"/>.
    /// </remarks>
    private static IEnumerable<string> PaperPluginDependencies(string yaml)
    {
        var lines = yaml.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var start = lines.FindIndex(l => l.StartsWith("dependencies:", StringComparison.OrdinalIgnoreCase));
        if (start < 0) yield break;

        int? sectionIndent = null, nameIndent = null;
        for (var i = start + 1; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#')) continue;
            if (!char.IsWhiteSpace(line[0])) yield break;   // the block is over

            var indent = line.Length - line.TrimStart().Length;
            sectionIndent ??= indent;
            if (indent <= sectionIndent) { nameIndent = null; continue; }   // server:, bootstrap:
            nameIndent ??= indent;
            if (indent != nameIndent) continue;                               // load:, required:

            var key = line.Trim();
            var colon = key.IndexOf(':');
            if (colon > 0) yield return key[..colon].Trim().Trim('"', '\'');
        }
    }

    // --- Forge and NeoForge: mods.toml ---

    private static Manifest? FromModsToml(ZipArchive zip, string fileName)
    {
        var entry = zip.GetEntry("META-INF/neoforge.mods.toml") ?? zip.GetEntry("META-INF/mods.toml");
        if (entry is null) return null;

        using var reader = new StreamReader(ZipEntryReader.Open(entry));
        var scan = new ModsTomlScan();
        foreach (var raw in reader.ReadToEnd().Split('\n')) scan.Feed(raw.Trim());
        scan.Finish();

        return Build(fileName, scan.Provides, scan.Requires) with
        {
            Side = scan.Side,
            Id = Clean(scan.OwnId),
            Name = Clean(scan.DisplayName),
            References = CleanList(scan.References)
        };
    }

    /// <summary>
    /// A tiny state machine over the two table headers of a mods.toml that matter, fed one trimmed
    /// line at a time. Everything else is skipped, including values spanning lines, which none of
    /// the keys read here ever do.
    /// </summary>
    private sealed class ModsTomlScan
    {
        public readonly List<string> Provides = new();
        public readonly List<string> Requires = new();
        public readonly List<string> References = new();
        public ContentSide Side = ContentSide.Unspecified;

        /// <summary>The first [[mods]] entry is the jar itself; any further ones are mods it also carries.</summary>
        public string? OwnId;
        public string? DisplayName;

        private bool _inMods;
        private bool _inDependency;
        private string? _dependencyId;
        private bool _dependencyRequired = true;   // both formats default a dependency to mandatory
        private bool _dependencyRefused;           // NeoForge's "incompatible" and "discouraged"
        private bool _dependencyClientOnly;        // needed by the player's game, not by a server
        private bool _platformForClient;           // the game or the loader is asked for on the client
        private bool _platformForOthers;           // ... or anywhere else

        /// <summary>Reads one line: a table header moves the state, a key inside a table is taken.</summary>
        public void Feed(string line)
        {
            if (line.Length == 0 || line.StartsWith('#')) return;

            if (line.StartsWith('['))
            {
                FlushDependency();
                _inMods = line.StartsWith("[[mods]]", StringComparison.OrdinalIgnoreCase);
                _inDependency = line.StartsWith("[[dependencies.", StringComparison.OrdinalIgnoreCase);
                return;
            }

            if (_inMods) ReadModKey(line);
            if (_inDependency) ReadDependencyKey(line);
            if (!_inMods && !_inDependency && TomlBool(line, "clientSideOnly") == true)
                Side = ContentSide.Client;
        }

        /// <summary>Closes the dependency still open when the file ends.</summary>
        /// <remarks>
        /// Many client mods say what they are only here: the game and the loader they depend on are
        /// asked for on the client side and nowhere else.
        /// </remarks>
        public void Finish()
        {
            FlushDependency();
            if (Side == ContentSide.Unspecified && _platformForClient && !_platformForOthers)
                Side = ContentSide.Client;
        }

        private void ReadModKey(string line)
        {
            if (TomlKey(line, "modId") is { } own)
            {
                Provides.Add(own);
                OwnId ??= own;
            }

            if (DisplayName is null && TomlKey(line, "displayName") is { } shown) DisplayName = shown;

            // Only inside [[mods]]. "side" appears in [[dependencies.x]] as well, where it means
            // which side that dependency is needed on — read there, a mod that merely requires a
            // server-side library would be filed as server-side itself.
            //
            // displayTest is not read, on purpose. It controls the version handshake, not where the
            // mod loads; it correlates with being server-side without ever asserting it, and acting
            // on a correlation is the one mistake this function cannot afford to make.
            if (TomlKey(line, "side") is { } declared)
                Side = declared.ToUpperInvariant() switch
                {
                    "CLIENT" => ContentSide.Client,
                    "SERVER" => ContentSide.Server,
                    "BOTH" => ContentSide.Both,
                    _ => ContentSide.Unspecified
                };
        }

        private void ReadDependencyKey(string line)
        {
            if (TomlKey(line, "modId") is { } needed) _dependencyId = needed;
            if (TomlKey(line, "side") is { } side)
                _dependencyClientOnly = side.Equals("CLIENT", StringComparison.OrdinalIgnoreCase);

            // NeoForge writes type = "required"; older Forge writes mandatory = true. Both appear
            // in the wild, and a jar built for either has to be read correctly by the same code.
            if (TomlKey(line, "type") is { } type)
            {
                _dependencyRequired = type.Equals("required", StringComparison.OrdinalIgnoreCase);
                _dependencyRefused = type.Equals("incompatible", StringComparison.OrdinalIgnoreCase)
                                     || type.Equals("discouraged", StringComparison.OrdinalIgnoreCase);
            }
            else if (TomlBool(line, "mandatory") is { } mandatory)
                _dependencyRequired = mandatory;
        }

        private void FlushDependency()
        {
            if (_dependencyId is { Length: > 0 } && _dependencyRequired && !_dependencyClientOnly)
                Requires.Add(_dependencyId);
            if (_dependencyId is { Length: > 0 } && !_dependencyRefused) References.Add(_dependencyId);
            if (_dependencyId?.ToLowerInvariant() is "minecraft" or "forge" or "neoforge")
            {
                if (_dependencyClientOnly) _platformForClient = true;
                else _platformForOthers = true;
            }
            _dependencyId = null;
            _dependencyRequired = true;
            _dependencyRefused = false;
            _dependencyClientOnly = false;
        }
    }

    // --- Shared ---

    /// <summary>Trimmed, without blanks or repeats.</summary>
    private static IReadOnlyList<string> CleanList(IEnumerable<string> values) =>
        values.Select(v => v.Trim())
            .Where(v => v.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>A trimmed value, or null when there is nothing left of it.</summary>
    private static string? Clean(string? value) =>
        value?.Trim() is { Length: > 0 } trimmed ? trimmed : null;

    private static Manifest Build(string fileName, IEnumerable<string> provides, IEnumerable<string> requires)
    {
        var offered = provides
            .Select(p => p.Trim())
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var needed = requires
            .Select(r => r.Trim())
            .Where(r => r.Length > 0 && !LoaderProvided.Contains(r))
            // A jar that lists itself is not waiting on anything.
            .Where(r => !offered.Contains(r, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new Manifest(fileName, offered, needed);
    }

    /// <summary>A <c>key: value</c> at the top level of a YAML document.</summary>
    /// <remarks>
    /// Top level only, on purpose. <c>name</c> also appears inside <c>commands:</c> and
    /// <c>permissions:</c> blocks, and taking the first match anywhere in the file would read a
    /// command's name as the plugin's. Indentation is the only thing separating them.
    /// </remarks>
    private static string? ScalarValue(string yaml, string key)
    {
        foreach (var raw in yaml.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || char.IsWhiteSpace(line[0]) || line.StartsWith('#')) continue;
            if (!line.StartsWith(key + ":", StringComparison.OrdinalIgnoreCase)) continue;

            var value = line[(key.Length + 1)..].Trim().Trim('"', '\'');
            return value.Length > 0 ? value : null;
        }
        return null;
    }

    /// <summary>
    /// A top-level YAML list, written either inline or as indented dashes.
    /// </summary>
    /// <remarks>
    /// Both spellings are equally common in real plugin.yml files — <c>depend: [Vault]</c> and a
    /// block of <c>- Vault</c> lines under <c>depend:</c> — so reading only one of them would miss
    /// half the plugins for no reason a user could ever guess.
    /// </remarks>
    private static IReadOnlyList<string> ListValue(string yaml, string key)
    {
        var found = new List<string>();
        var lines = yaml.Split('\n');

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (line.Length == 0 || char.IsWhiteSpace(line[0]) || line.StartsWith('#')) continue;
            if (!line.StartsWith(key + ":", StringComparison.OrdinalIgnoreCase)) continue;

            var inline = line[(key.Length + 1)..].Trim();
            if (inline.StartsWith('[') && inline.EndsWith(']'))
            {
                found.AddRange(inline[1..^1]
                    .Split(',')
                    .Select(p => p.Trim().Trim('"', '\''))
                    .Where(p => p.Length > 0));
                break;
            }

            // A block list: indented "- item" lines until something stops being indented.
            for (var j = i + 1; j < lines.Length; j++)
            {
                var item = lines[j].TrimEnd('\r');
                if (item.Trim().Length == 0) continue;
                if (!char.IsWhiteSpace(item[0])) break;

                var trimmed = item.Trim();
                if (!trimmed.StartsWith('-')) break;

                var value = trimmed[1..].Trim().Trim('"', '\'');
                if (value.Length > 0) found.Add(value);
            }
            break;
        }

        return found;
    }

    /// <summary>A quoted TOML string value for a key, or null.</summary>
    private static string? TomlKey(string line, string key)
    {
        var value = TomlRawValue(line, key);
        if (value is null) return null;

        value = value.Trim().Trim('"', '\'');
        return value.Length > 0 ? value : null;
    }

    /// <summary>A TOML boolean value for a key, or null.</summary>
    private static bool? TomlBool(string line, string key) =>
        bool.TryParse(TomlRawValue(line, key)?.Trim(), out var parsed) ? parsed : null;

    private static string? TomlRawValue(string line, string key)
    {
        var eq = line.IndexOf('=');
        if (eq < 0) return null;
        if (!line[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) return null;

        // Trailing comments are legal TOML and common in generated mods.toml files.
        var value = line[(eq + 1)..];
        var hash = value.IndexOf('#');
        return hash >= 0 ? value[..hash] : value;
    }
}
