using System.IO;
using System.Linq;
using System.Text.Json;

namespace McServerLauncher.Services;

/// <summary>A mod, or a resource pack, that a modpack asks for and cannot carry.</summary>
/// <param name="Folder">Where it goes, inside the server folder.</param>
/// <param name="FileName">The exact name the file has to have.</param>
/// <param name="Url">The page it can be downloaded from, when the pack gave a safe one.</param>
public sealed record MissingFile(string Folder, string FileName, string? Url);

/// <summary>
/// Reads what a pack lists for the "Missing Mods Checker" mod: the way packs hand over files they are
/// not allowed to redistribute. The list comes from the pack, so nothing in it is trusted.
/// </summary>
internal static class MissingList
{
    /// <summary>Where the pack keeps the list, inside its overrides.</summary>
    public const string ConfigPath = "config/missing_mods_checker.json";

    public const int MaxBytes = 1024 * 1024;
    private const int MaxEntries = 200;

    /// <param name="json">The file's text.</param>
    /// <param name="exists">Whether a file, given its folder and name, is already there.</param>
    public static IReadOnlyList<MissingFile> Parse(string json, Func<string, string, bool> exists)
    {
        var missing = new List<MissingFile>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];

            foreach (var entry in doc.RootElement.EnumerateArray().Take(MaxEntries))
            {
                if (Text(entry, "pattern") is not { } name || !AtomicDownload.IsSafeFileName(name)) continue;
                var where = Text(entry, "destination") is { } d && AtomicDownload.IsSafeFileName(d) ? d : "mods";

                // Only mods: a server never loads a resource pack on its own, and a pack that asks for
                // them is asking for what its players' game needs. Starting without them was tried.
                if (!where.Equals("mods", StringComparison.OrdinalIgnoreCase)) continue;
                // However the pack spelled it: on a system that tells cases apart, "Mods" is not the folder.
                where = "mods";
                if (exists(where, name)) continue;

                missing.Add(new MissingFile(where, name, WebPage(Text(entry, "url"))));
            }
        }
        catch (JsonException ex)
        {
            CrashLog.Write("modpack", ex);
        }

        return missing;
    }

    /// <summary>The page to open, only when it is a CurseForge one over https.</summary>
    internal static string? WebPage(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps &&
        (u.Host.Equals("www.curseforge.com", StringComparison.OrdinalIgnoreCase) ||
         u.Host.Equals("curseforge.com", StringComparison.OrdinalIgnoreCase))
            ? u.AbsoluteUri
            : null;

    private static string? Text(JsonElement entry, string property) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
