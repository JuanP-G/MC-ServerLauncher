using System.Collections.Concurrent;
using System.IO;

namespace McServerLauncher.Services;

/// <summary>
/// Finds the structured notes of a release among the files embedded in the app.
/// </summary>
/// <remarks>
/// A release has them when <c>Resources/Releases/X.Y.Z.json</c> exists. Older releases only have the
/// plain text of their resx key, and keep working: see <see cref="Changelog.Release"/>. Parsed notes
/// are kept, since the screen asks for the same release every time a row is opened.
/// </remarks>
public static class ReleaseNotesCatalog
{
    private const string ResourcePrefix = "McServerLauncher.Resources.Releases.";

    private static readonly ConcurrentDictionary<string, ReleaseNotes?> Cache = new(StringComparer.Ordinal);

    /// <summary>The notes of <paramref name="version"/>, or null when it has none in the new format.</summary>
    /// <exception cref="InvalidDataException">The file exists and is wrong.</exception>
    public static ReleaseNotes? Find(Version version) =>
        Cache.GetOrAdd(Changelog.Format(version), label => Read(label));

    /// <summary>Whether <paramref name="version"/> has notes in the new format.</summary>
    public static bool Has(Version version) => ResourceName(Changelog.Format(version)) is not null;

    /// <summary>The versions that have notes in the new format, whatever the table says.</summary>
    internal static IReadOnlyList<string> Labels() =>
        typeof(ReleaseNotesCatalog).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal)
                        && n.EndsWith(".json", StringComparison.Ordinal))
            .Select(n => n[ResourcePrefix.Length..^".json".Length])
            .ToList();

    private static ReleaseNotes? Read(string label)
    {
        var name = ResourceName(label);
        if (name is null) return null;

        using var stream = typeof(ReleaseNotesCatalog).Assembly.GetManifestResourceStream(name)!;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return ReleaseNotesParser.Parse(memory.ToArray());
    }

    private static string? ResourceName(string label)
    {
        var wanted = ResourcePrefix + label + ".json";
        return typeof(ReleaseNotesCatalog).Assembly.GetManifestResourceNames()
            .FirstOrDefault(n => string.Equals(n, wanted, StringComparison.Ordinal));
    }
}
