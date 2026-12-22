using System.Globalization;

namespace McServerLauncher.Services;

/// <summary>What kind of change a note describes. It sets the colour and the word the reader sees.</summary>
public enum ReleaseNoteKind { Feature, Improvement, Fix, Security }

/// <summary>The weight of the box that closes a note.</summary>
public enum ReleaseCalloutKind { Note, Important }

/// <summary>How a picture is shown.</summary>
public enum ReleaseMediaKind
{
    /// <summary>A still image.</summary>
    Image,

    /// <summary>An animation, played in a loop.</summary>
    Gif,

    /// <summary>Two images of the same thing with a bar the reader drags: before and after.</summary>
    Compare,
}

/// <summary>How the pictures of a note are laid out. The writer of the note picks it.</summary>
public enum ReleaseMediaLayout
{
    /// <summary>Framed cards with their captions, side by side when there is room. The default.</summary>
    Gallery,

    /// <summary>One large picture, with thumbnails under it to change which.</summary>
    Showcase,

    /// <summary>Each picture beside a piece of the text, on alternating sides.</summary>
    Side,
}

/// <summary>Whether a file of the change is new or was already there.</summary>
public enum CodeChangeStatus { New, Modified }

/// <summary>
/// A text in the languages the author wrote it in. Spanish and English are always there; the others
/// are optional and fall back to English, the same rule the notices file follows.
/// </summary>
public sealed record LocalizedText(IReadOnlyDictionary<string, string> ByLanguage)
{
    /// <summary>The text in <paramref name="language"/> (two letters), or the nearest one that exists.</summary>
    public string Resolve(string language)
    {
        if (ByLanguage.TryGetValue(language, out var exact)) return exact;
        if (ByLanguage.TryGetValue("en", out var english)) return english;
        foreach (var code in NewsFeedParser.Languages)
            if (ByLanguage.TryGetValue(code, out var any)) return any;
        return ByLanguage.Values.FirstOrDefault() ?? string.Empty;
    }

    /// <summary>The text in the language the interface is shown in.</summary>
    public string Current => Resolve(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
}

/// <summary>A heading and the paragraph under it.</summary>
public sealed record ReleaseSection(LocalizedText Heading, LocalizedText Body);

/// <summary>A numbered list of things to do.</summary>
public sealed record ReleaseSteps(LocalizedText Title, IReadOnlyList<LocalizedText> Items);

/// <summary>The boxed remark at the end of a note.</summary>
public sealed record ReleaseCallout(ReleaseCalloutKind Kind, LocalizedText Text);

/// <summary>
/// A picture of a note. <paramref name="File"/> is a name inside the release's media folder;
/// <paramref name="AfterFile"/> is only for <see cref="ReleaseMediaKind.Compare"/>, where
/// <paramref name="File"/> is the "before".
/// </summary>
public sealed record ReleaseMedia(ReleaseMediaKind Kind, string File, string? AfterFile, LocalizedText Caption);

/// <summary>
/// One file of the change and why it was touched. "What" says what it does now, "how" how it works,
/// "why" what was wrong before or what was rejected: that is the part a reader cannot get from the diff.
/// </summary>
public sealed record CodeChange(string File, CodeChangeStatus Status, LocalizedText What, LocalizedText How,
    LocalizedText Why, int? Pr);

/// <summary>
/// Who a note is for. Every field that is set must match for a server to be affected, and a note is
/// for a person when any of its audiences matches any of their servers. No audience means everybody.
/// </summary>
/// <param name="ServerType">A server type ("bedrock", "paper"...), or null for any.</param>
/// <param name="Tunnel">A tunnel provider ("playit"), or null for any.</param>
public sealed record ReleaseAudience(string? ServerType, string? Tunnel)
{
    /// <summary>Whether <paramref name="server"/> is one of the servers this audience describes.</summary>
    public bool Matches(ServerFact server) =>
        (ServerType is null
            || string.Equals(ServerType, server.Type, StringComparison.OrdinalIgnoreCase)
            // "bedrock" is not a server type of its own: it is a Java server that Bedrock players join.
            || (server.Crossplay && string.Equals(ServerType, "bedrock", StringComparison.OrdinalIgnoreCase)))
        && (Tunnel is null || string.Equals(Tunnel, server.Tunnel, StringComparison.OrdinalIgnoreCase));
}

/// <summary>One article of a release: a change explained for the people it matters to.</summary>
public sealed record ReleaseNote(
    string Id,
    ReleaseNoteKind Kind,
    IReadOnlyList<string> Areas,
    LocalizedText Title,
    LocalizedText Summary,
    IReadOnlyList<ReleaseAudience> Audience,
    IReadOnlyList<ReleaseSection> Sections,
    ReleaseSteps? Steps,
    ReleaseCallout? Callout,
    IReadOnlyList<ReleaseMedia> Media,
    IReadOnlyList<CodeChange> Changes,
    IReadOnlyList<int> Prs,
    ReleaseMediaLayout MediaLayout = ReleaseMediaLayout.Gallery);

/// <summary>Everything a release says about itself.</summary>
/// <param name="Version">The release.</param>
/// <param name="Date">The day it came out.</param>
/// <param name="Notes">What it brought, one note for each thing.</param>
/// <param name="Headline">One line for the whole release, for its title in the list; without it a release with several notes is called by its version.</param>
public sealed record ReleaseNotes(Version Version, DateOnly Date, IReadOnlyList<ReleaseNote> Notes, LocalizedText? Headline = null)
{
    /// <summary>The notes as plain text, for a place that cannot show the article (a window title, a log).</summary>
    public string ToPlainText()
    {
        var lines = new List<string>();
        foreach (var note in Notes)
        {
            lines.Add("• " + note.Title.Current + ". " + note.Summary.Current);
            foreach (var section in note.Sections)
                lines.Add("  " + section.Heading.Current + ": " + section.Body.Current);
        }
        return string.Join('\n', lines);
    }
}

/// <summary>Where a release's pieces live on GitHub, so a note can point at them.</summary>
public static class ReleaseLinks
{
    internal const string Repository = "https://github.com/JuanP-G/MC-ServerLauncher";

    /// <summary>A file as it was in the release (its tag, not <c>main</c>, which moves on).</summary>
    public static string File(Version version, string path) =>
        $"{Repository}/blob/v{Changelog.Format(version)}/{path.TrimStart('/')}";

    /// <summary>A pull request.</summary>
    public static string PullRequest(int number) => $"{Repository}/pull/{number}";

    /// <summary>What a pull request changed, file by file.</summary>
    public static string PullRequestFiles(int number) => $"{Repository}/pull/{number}/files";
}
