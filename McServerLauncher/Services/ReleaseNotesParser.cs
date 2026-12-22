using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace McServerLauncher.Services;

/// <summary>
/// Reads the notes of one release (<c>Resources/Releases/X.Y.Z.json</c>).
/// </summary>
/// <remarks>
/// <para>
/// These files ship inside the app, so they are written by the maintainer and not by the internet:
/// the parser is strict rather than forgiving. A mistake throws with the path of the field, and
/// <c>ReleaseNotesTests</c> parses every file, so it is found when the tests run and never on a
/// user's screen.
/// </para>
/// <para>
/// Every text needs Spanish and English. The others are optional because a translation that is
/// missing falls back to English; what must not happen is a note that says nothing in the language
/// of the person who wrote it.
/// </para>
/// </remarks>
public static class ReleaseNotesParser
{
    /// <summary>The only layout this build reads.</summary>
    public const int SupportedSchema = 1;

    /// <summary>The areas a note may name: what the filter chips and the audience are made of.</summary>
    internal static readonly string[] KnownAreas =
    [
        "servers", "console", "tunnels", "playit", "bedrock", "java", "mods", "backups", "performance",
        "network", "security", "interface", "updates", "docs",
    ];

    private static readonly Regex FilePattern = new(@"^[A-Za-z0-9_./-]+$", RegexOptions.Compiled);
    private static readonly Regex IdPattern = new(@"^[a-z0-9][a-z0-9-]*$", RegexOptions.Compiled);
    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 12 };

    /// <summary>Reads a release file.</summary>
    /// <exception cref="InvalidDataException">The file is not a release file; the message names the field.</exception>
    public static ReleaseNotes Parse(byte[] raw)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(raw, Options); }
        catch (JsonException ex) { throw new InvalidDataException("not JSON", ex); }

        using (document)
        {
            var root = Object(document.RootElement, "$");
            if (Int(root, "schema", "$") != SupportedSchema)
                throw new InvalidDataException("$.schema: a layout this build does not know");

            var versionText = String(root, "version", "$");
            if (!Version.TryParse(versionText, out var version))
                throw new InvalidDataException("$.version: not a version");
            if (!DateOnly.TryParseExact(String(root, "date", "$"), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date))
                throw new InvalidDataException("$.date: not yyyy-MM-dd");

            var notes = new List<ReleaseNote>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var index = 0;
            foreach (var element in Array(root, "notes", "$"))
            {
                var path = $"$.notes[{index++}]";
                var note = ParseNote(Object(element, path), path);
                if (!ids.Add(note.Id)) throw new InvalidDataException($"{path}.id: repeated");
                notes.Add(note);
            }
            if (notes.Count == 0) throw new InvalidDataException("$.notes: a release with nothing to say");

            LocalizedText? headline = root.TryGetProperty("headline", out var headlineElement)
                ? Localized(headlineElement, "$.headline")
                : null;
            return new ReleaseNotes(version, date, notes, headline);
        }
    }

    private static ReleaseNote ParseNote(JsonElement e, string path)
    {
        var id = String(e, "id", path);
        if (!IdPattern.IsMatch(id)) throw new InvalidDataException($"{path}.id: lower case, digits and hyphens");

        var kind = String(e, "kind", path) switch
        {
            "feature" => ReleaseNoteKind.Feature,
            "improvement" => ReleaseNoteKind.Improvement,
            "fix" => ReleaseNoteKind.Fix,
            "security" => ReleaseNoteKind.Security,
            _ => throw new InvalidDataException($"{path}.kind: feature, improvement, fix or security"),
        };

        var areas = new List<string>();
        foreach (var area in Array(e, "areas", path))
        {
            var name = area.ValueKind == JsonValueKind.String ? area.GetString()! : "";
            if (!KnownAreas.Contains(name)) throw new InvalidDataException($"{path}.areas: unknown area \"{name}\"");
            areas.Add(name);
        }

        var audience = new List<ReleaseAudience>();
        if (e.TryGetProperty("audience", out var audienceArray))
        {
            var i = 0;
            foreach (var a in Items(audienceArray, $"{path}.audience"))
            {
                var ap = $"{path}.audience[{i++}]";
                var o = Object(a, ap);
                var type = OptionalString(o, "serverType", ap);
                var tunnel = OptionalString(o, "tunnel", ap);
                // An audience that says nothing would match everybody and look like a rule.
                if (type is null && tunnel is null) throw new InvalidDataException($"{ap}: it sets nothing");
                audience.Add(new ReleaseAudience(type, tunnel));
            }
        }

        var sections = new List<ReleaseSection>();
        if (e.TryGetProperty("sections", out var sectionArray))
        {
            var i = 0;
            foreach (var s in Items(sectionArray, $"{path}.sections"))
            {
                var sp = $"{path}.sections[{i++}]";
                var o = Object(s, sp);
                sections.Add(new ReleaseSection(Text(o, "heading", sp), Text(o, "body", sp)));
            }
        }

        ReleaseSteps? steps = null;
        if (e.TryGetProperty("steps", out var stepsElement))
        {
            var sp = $"{path}.steps";
            var o = Object(stepsElement, sp);
            var list = new List<LocalizedText>();
            var i = 0;
            foreach (var item in Array(o, "items", sp)) list.Add(Localized(item, $"{sp}.items[{i++}]"));
            if (list.Count == 0) throw new InvalidDataException($"{sp}.items: empty");
            steps = new ReleaseSteps(Text(o, "title", sp), list);
        }

        ReleaseCallout? callout = null;
        if (e.TryGetProperty("callout", out var calloutElement))
        {
            var cp = $"{path}.callout";
            var o = Object(calloutElement, cp);
            var calloutKind = String(o, "kind", cp) switch
            {
                "note" => ReleaseCalloutKind.Note,
                "important" => ReleaseCalloutKind.Important,
                _ => throw new InvalidDataException($"{cp}.kind: note or important"),
            };
            callout = new ReleaseCallout(calloutKind, Text(o, "text", cp));
        }

        var media = new List<ReleaseMedia>();
        if (e.TryGetProperty("media", out var mediaArray))
        {
            var i = 0;
            foreach (var m in Items(mediaArray, $"{path}.media"))
            {
                var mp = $"{path}.media[{i++}]";
                var o = Object(m, mp);
                var mediaKind = String(o, "type", mp) switch
                {
                    "image" => ReleaseMediaKind.Image,
                    "gif" => ReleaseMediaKind.Gif,
                    "compare" => ReleaseMediaKind.Compare,
                    _ => throw new InvalidDataException($"{mp}.type: image, gif or compare"),
                };
                var file = FileName(String(o, "file", mp), $"{mp}.file");
                var after = OptionalString(o, "after", mp);
                if (mediaKind == ReleaseMediaKind.Compare && after is null)
                    throw new InvalidDataException($"{mp}.after: a before-and-after needs both pictures");
                if (mediaKind != ReleaseMediaKind.Compare && after is not null)
                    throw new InvalidDataException($"{mp}.after: only a before-and-after has two pictures");
                media.Add(new ReleaseMedia(mediaKind, file, after is null ? null : FileName(after, $"{mp}.after"),
                    Text(o, "caption", mp)));
            }
        }

        var layout = OptionalString(e, "mediaLayout", path) switch
        {
            null or "gallery" => ReleaseMediaLayout.Gallery,
            "showcase" => ReleaseMediaLayout.Showcase,
            "side" => ReleaseMediaLayout.Side,
            _ => throw new InvalidDataException($"{path}.mediaLayout: gallery, showcase or side"),
        };

        var changes = new List<CodeChange>();
        if (e.TryGetProperty("changes", out var changeArray))
        {
            var i = 0;
            foreach (var c in Items(changeArray, $"{path}.changes"))
            {
                var cp = $"{path}.changes[{i++}]";
                var o = Object(c, cp);
                var file = String(o, "file", cp);
                if (!FilePattern.IsMatch(file) || file.Contains("..", StringComparison.Ordinal))
                    throw new InvalidDataException($"{cp}.file: a path inside the repository");
                var status = String(o, "status", cp) switch
                {
                    "new" => CodeChangeStatus.New,
                    "modified" => CodeChangeStatus.Modified,
                    _ => throw new InvalidDataException($"{cp}.status: new or modified"),
                };
                int? pr = o.TryGetProperty("pr", out _) ? PullRequest(o, "pr", cp) : null;
                changes.Add(new CodeChange(file, status, Text(o, "what", cp), Text(o, "how", cp), Text(o, "why", cp), pr));
            }
        }

        var prs = new List<int>();
        if (e.TryGetProperty("prs", out var prArray))
        {
            var i = 0;
            foreach (var p in Items(prArray, $"{path}.prs"))
            {
                if (p.ValueKind != JsonValueKind.Number || !p.TryGetInt32(out var n) || n < 1)
                    throw new InvalidDataException($"{path}.prs[{i}]: a pull request number");
                prs.Add(n);
                i++;
            }
        }
        // A change that names its pull request is listed under the note's too, so the two never disagree.
        foreach (var change in changes)
            if (change.Pr is { } n && !prs.Contains(n)) prs.Add(n);

        return new ReleaseNote(id, kind, areas, Text(e, "title", path), Text(e, "summary", path), audience, sections,
            steps, callout, media, changes, prs, layout);
    }

    private static string FileName(string name, string path)
    {
        if (name.Length == 0 || !FilePattern.IsMatch(name) || name.Contains('/', StringComparison.Ordinal)
            || name.Contains("..", StringComparison.Ordinal))
            throw new InvalidDataException($"{path}: a plain file name");
        return name;
    }

    private static int PullRequest(JsonElement o, string name, string path)
    {
        var n = Int(o, name, path);
        if (n < 1) throw new InvalidDataException($"{path}.{name}: a pull request number");
        return n;
    }

    private static LocalizedText Text(JsonElement o, string name, string path)
    {
        if (!o.TryGetProperty(name, out var value)) throw new InvalidDataException($"{path}.{name}: missing");
        return Localized(value, $"{path}.{name}");
    }

    private static LocalizedText Localized(JsonElement value, string path)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in Object(value, path).EnumerateObject())
        {
            if (!NewsFeedParser.Languages.Contains(property.Name))
                throw new InvalidDataException($"{path}.{property.Name}: not a language the app has");
            if (property.Value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(property.Value.GetString()))
                throw new InvalidDataException($"{path}.{property.Name}: empty");
            map[property.Name] = property.Value.GetString()!.Trim();
        }
        foreach (var required in new[] { "es", "en" })
            if (!map.ContainsKey(required)) throw new InvalidDataException($"{path}.{required}: missing");
        return new LocalizedText(map);
    }

    private static JsonElement Object(JsonElement e, string path) =>
        e.ValueKind == JsonValueKind.Object ? e : throw new InvalidDataException($"{path}: not an object");

    private static IEnumerable<JsonElement> Array(JsonElement o, string name, string path)
    {
        if (!o.TryGetProperty(name, out var value)) throw new InvalidDataException($"{path}.{name}: missing");
        return Items(value, $"{path}.{name}");
    }

    private static IEnumerable<JsonElement> Items(JsonElement e, string path) =>
        e.ValueKind == JsonValueKind.Array ? e.EnumerateArray() : throw new InvalidDataException($"{path}: not a list");

    private static string String(JsonElement o, string name, string path)
    {
        if (!o.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(value.GetString()))
            throw new InvalidDataException($"{path}.{name}: missing or empty");
        return value.GetString()!.Trim();
    }

    private static string? OptionalString(JsonElement o, string name, string path) =>
        o.TryGetProperty(name, out _) ? String(o, name, path) : null;

    private static int Int(JsonElement o, string name, string path)
    {
        if (!o.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt32(out var n))
            throw new InvalidDataException($"{path}.{name}: not a whole number");
        return n;
    }
}
