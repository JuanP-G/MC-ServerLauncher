using System;
using System.Collections.Generic;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>
/// Per-version "what's new" notes. When the user updates across several versions at once, the notes
/// for every version they hadn't seen yet are shown together (newest first), so nothing is missed.
/// Add a new entry (newest first) with a null key and its Resources/Releases/X.Y.Z.json on each release.
/// </summary>
public static class Changelog
{
    // Newest first. A release's notes live in Resources/Releases/X.Y.Z.json (see ReleaseNotes) or, for
    // the older ones, in a localized resx key. A null key means the notes are in the file.
    private static readonly (Version Version, string? Key)[] Entries =
    {
        (new Version(1, 24, 2), null),
        (new Version(1, 24, 1), null),
        (new Version(1, 24, 0), null),
        (new Version(1, 23, 4), null),
        (new Version(1, 23, 3), null),
        (new Version(1, 23, 2), null),
        (new Version(1, 23, 1), null),
        (new Version(1, 23, 0), null),
        (new Version(1, 22, 0), null),
        (new Version(1, 21, 6), null),
        (new Version(1, 21, 5), null),
        (new Version(1, 21, 4), null),
        (new Version(1, 21, 3), null),
        (new Version(1, 21, 2), null),
        (new Version(1, 21, 1), null),
        (new Version(1, 21, 0), null),
        (new Version(1, 20, 0), null),
        (new Version(1, 19, 2), null),
        (new Version(1, 19, 1), null),
        (new Version(1, 19, 0), null),
        (new Version(1, 18, 0), null),
        (new Version(1, 17, 0), null),
        (new Version(1, 16, 0), null),
        (new Version(1, 15, 0), null),
        (new Version(1, 14, 0), null),
        (new Version(1, 13, 1), null),
        (new Version(1, 13, 0), null),
        (new Version(1, 12, 3), null),
        (new Version(1, 12, 2), null),
        (new Version(1, 12, 1), null),
        (new Version(1, 12, 0), null),
        (new Version(1, 11, 2), null),
        (new Version(1, 11, 1), null),
        (new Version(1, 11, 0), null),
        (new Version(1, 10, 3, 4), null),
        (new Version(1, 10, 3, 3), null),
        (new Version(1, 10, 3, 2), null),
        (new Version(1, 10, 3, 1), null),
        (new Version(1, 10, 3), null),
        (new Version(1, 10, 2), null),
        (new Version(1, 10, 1), null),
        (new Version(1, 10, 0), null),
        (new Version(1, 9, 2), null),
        (new Version(1, 9, 1), null),
        (new Version(1, 9, 0), null),
        (new Version(1, 8, 2), null),
        (new Version(1, 8, 1), null),
        (new Version(1, 8, 0), null),
        (new Version(1, 7, 3), null),
        (new Version(1, 7, 2), null),
        (new Version(1, 7, 1), null),
        (new Version(1, 7, 0), null),
        (new Version(1, 6, 3), null),
        (new Version(1, 6, 2), null),
        (new Version(1, 6, 1), null),
        (new Version(1, 6, 0), null),
        (new Version(1, 5, 0), null),
        (new Version(1, 4, 0), null),
        (new Version(1, 3, 0), null),
        (new Version(1, 2, 5), null),
        (new Version(1, 2, 4), null),
        (new Version(1, 2, 3), null),
        (new Version(1, 2, 2), null),
        (new Version(1, 2, 1), null),
        (new Version(1, 2, 0), null),
        (new Version(1, 1, 0), null),
    };

    /// <summary>A version and its localized notes.</summary>
    public readonly record struct Section(string Version, string Notes);

    /// <summary>A release in the table, with its notes not yet looked up.</summary>
    /// <remarks>
    /// <see cref="Notes"/> asks the resources every time it is read. There are about fifty releases and
    /// a screen that lists them all only needs the text of the ones that are open.
    /// </remarks>
    public readonly record struct Release(Version Version, string? Key)
    {
        /// <summary>The version as its release calls it: "1.22.0".</summary>
        public string Label => Format(Version);

        /// <summary>The notes written as articles, or null for a release that only has its resx text.</summary>
        public ReleaseNotes? Structured => ReleaseNotesCatalog.Find(Version);

        /// <summary>The notes as plain text, in the language of the interface.</summary>
        public string Notes => Structured?.ToPlainText()
            ?? (Key is null ? string.Empty : Localizer.Get(Key));
    }

    /// <summary>
    /// The version this build is, as the table spells versions: three numbers, plus the fourth of a
    /// beta.
    /// </summary>
    internal static Version Running()
    {
        var v = typeof(Changelog).Assembly.GetName().Version ?? new Version(0, 0);
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
    }

    /// <summary>A stored "last seen" version ("1.21.6"); null on a new install or an unreadable value.</summary>
    internal static Version? ParseSeen(string? seen)
    {
        if (string.IsNullOrWhiteSpace(seen) || !Version.TryParse(seen, out var v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
    }

    /// <summary>
    /// Every release up to <paramref name="current"/>, newest first: the whole history this build
    /// knows, for the screen that lists it.
    /// </summary>
    public static IReadOnlyList<Release> All(Version current)
    {
        var result = new List<Release>();
        foreach (var (v, key) in Entries)
            if (v <= current) result.Add(new Release(v, key));
        return result;
    }

    /// <summary>
    /// Notes for every version newer than <paramref name="lastSeen"/> up to <paramref name="current"/>,
    /// newest first. On a fresh install (<paramref name="lastSeen"/> null) only the newest applicable
    /// version's notes are returned, so a first-time user isn't shown the whole history.
    /// </summary>
    public static IReadOnlyList<Section> NotesSince(Version? lastSeen, Version current)
    {
        var result = new List<Section>();
        foreach (var (v, key) in Entries)
        {
            if (v > current) continue; // released after this build

            if (lastSeen is null)
            {
                result.Add(new Section(Format(v), new Release(v, key).Notes));
                break; // fresh install: only the newest applicable entry
            }

            if (v > lastSeen)
                result.Add(new Section(Format(v), new Release(v, key).Notes));
        }
        return result;
    }

    /// <summary>
    /// The version as the release calls itself: three numbers, or four for a beta.
    /// </summary>
    /// <remarks>
    /// The fourth number is only shown when there is one. Printing "1.10.4.0" for a stable release
    /// would not match its own tag, its installer filename, or anything the user has seen.
    /// </remarks>
    internal static string Format(Version v) =>
        v.Revision > 0
            ? $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}"
            : $"{v.Major}.{v.Minor}.{v.Build}";
}
