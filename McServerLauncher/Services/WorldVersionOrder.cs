using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// Whether a Minecraft version is older than the one a world was last played with.
/// </summary>
/// <remarks>
/// <para>
/// Opening a world with an older version damages it, and the game does not always say so: a 26.4.1
/// world starts on a 26.1 server without a word and is stamped as 26.1. So the app has to know.
/// </para>
/// <para>
/// Release dates alone get it wrong. 26.2's first snapshot came out two days <em>before</em> 26.1.2 and
/// is still the newer of the two (world formats 4883 and 4790). The number in front decides, and the
/// order of Mojang's list only between versions that share it or have none, such as <c>25w46a</c>.
/// The jar, once downloaded, has the last word: <see cref="WorldFormatOf"/>.
/// </para>
/// </remarks>
internal static partial class WorldVersionOrder
{
    /// <summary>
    /// Whether <paramref name="candidate"/> is older than <paramref name="world"/>; null when it cannot
    /// be told, which is not the same as "no".
    /// </summary>
    /// <param name="candidate">The id of the version a server would run.</param>
    /// <param name="world">The version's name as the world's <c>level.dat</c> has it.</param>
    /// <param name="newestFirst">Mojang's list, in its own order.</param>
    public static bool? IsOlder(string candidate, string world, IReadOnlyList<MinecraftVersion> newestFirst)
    {
        var worldId = Find(world, newestFirst)?.Id ?? world;
        if (candidate == worldId) return false;

        if (Number(candidate) is { } a && Number(worldId) is { } b && a != b) return a < b;

        var candidateAt = IndexOf(candidate, newestFirst);
        var worldAt = IndexOf(worldId, newestFirst);
        return candidateAt < 0 || worldAt < 0 ? null : candidateAt > worldAt;
    }

    /// <summary>
    /// The entry of Mojang's list a world's version name stands for, or null when it is not there.
    /// </summary>
    /// <remarks>
    /// A world keeps the name for people, "26.4 Snapshot 3", where the list has the id,
    /// <c>26.4-snapshot-3</c>; and the id of a release candidate was <c>rc2</c> before it was <c>rc-2</c>.
    /// </remarks>
    public static MinecraftVersion? Find(string worldVersion, IReadOnlyList<MinecraftVersion> versions)
    {
        if (versions.FirstOrDefault(v => v.Id == worldVersion) is { } exact) return exact;

        var m = PreviewName().Match(worldVersion);
        if (!m.Success) return null;
        var kind = m.Groups[2].Value switch
        {
            "Release Candidate" => "rc",
            "Pre-Release" => "pre",
            _ => "snapshot"
        };
        var start = $"{m.Groups[1].Value}-{kind}";
        return versions.FirstOrDefault(v =>
            v.Id == $"{start}-{m.Groups[3].Value}" || v.Id == start + m.Groups[3].Value);
    }

    /// <summary>
    /// The number a server jar writes worlds with, comparable with a world's <c>DataVersion</c>; null for
    /// a jar that does not carry it (a loader's launcher, or a version before 1.14).
    /// </summary>
    public static int? WorldFormatOf(string jarPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(jarPath);
            if (zip.GetEntry("version.json") is not { } entry) return null;
            using var stream = entry.Open();
            using var doc = JsonDocument.Parse(stream);
            return doc.RootElement.TryGetProperty("world_version", out var v) && v.TryGetInt32(out var n) ? n : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException
                                       or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The release a version belongs to: 26.2 for <c>26.2-snapshot-1</c>. Null for <c>25w46a</c>.</summary>
    internal static Version? Number(string version)
    {
        var m = LeadingNumber().Match(version);
        return m.Success
            ? new Version(Part(m, 1), Part(m, 2), m.Groups[3].Success ? Part(m, 3) : 0)
            : null;
    }

    private static int Part(Match m, int group) => int.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);

    private static int IndexOf(string id, IReadOnlyList<MinecraftVersion> versions)
    {
        for (var i = 0; i < versions.Count; i++)
            if (versions[i].Id == id) return i;
        return -1;
    }

    [GeneratedRegex(@"^(\d{1,4})\.(\d{1,4})(?:\.(\d{1,4}))?(?=$|[-_ ])")]
    private static partial Regex LeadingNumber();

    [GeneratedRegex(@"^([\d.]+) (Release Candidate|Pre-Release|Snapshot) (\d+)$")]
    private static partial Regex PreviewName();
}
