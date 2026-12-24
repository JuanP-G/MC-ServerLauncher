using System.IO.Compression;
using static McServerLauncher.Services.ContentManifest;

namespace McServerLauncher.Services;

/// <summary>
/// What a <c>plugin.yml</c> or <c>paper-plugin.yml</c> says (Bukkit, Paper, Purpur), for
/// <see cref="ContentManifest"/>.
/// </summary>
internal static class PluginManifestReader
{
    public static Manifest? Read(ZipArchive zip, string fileName)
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
}
