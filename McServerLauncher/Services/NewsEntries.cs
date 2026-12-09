namespace McServerLauncher.Services;

/// <summary>
/// What the app knows about one of the user's servers, for deciding which news are for it. Worked out
/// on this side and never sent anywhere, like <see cref="NewsContext"/>.
/// </summary>
/// <param name="Name">The name the person gave it, to say "your server Survival".</param>
/// <param name="Type">The server type as <see cref="ReleaseAudience.ServerType"/> spells it: the enum name in lower case.</param>
/// <param name="Crossplay">Whether Bedrock players can join it ("bedrock" in an audience matches those).</param>
/// <param name="Tunnel">The tunnel provider it uses ("playit"), or null for none.</param>
public sealed record ServerFact(string Name, string Type, bool Crossplay, string? Tunnel);

/// <summary>The groups the filter chips of the News screen sort entries into.</summary>
public enum NewsCategory
{
    /// <summary>New things and improvements, and every release written before the articles existed.</summary>
    Release,

    /// <summary>Corrections.</summary>
    Fix,

    /// <summary>Security: a note about it or a notice.</summary>
    Security,

    /// <summary>Incidents and tips from the signed file.</summary>
    Notice,
}

/// <summary>
/// One entry of the News list: a notice, an article of a release, or a release that only has plain text.
/// </summary>
/// <param name="Key">Names it for the selection to survive a refresh of the list.</param>
/// <param name="Category">Which chip it belongs under.</param>
/// <param name="Release">The release it is about; null for a notice.</param>
/// <param name="Note">The article, for a release written as articles.</param>
/// <param name="Notice">The notice, for an entry from the signed file.</param>
/// <param name="Tag">What to say next to its version (installed, new).</param>
/// <param name="Affected">The user's servers it is for; empty when it is for nobody in particular or not for them.</param>
public sealed record NewsEntry(string Key, NewsCategory Category, Changelog.Release? Release, ReleaseNote? Note,
    NewsNoticeRow? Notice, NewsTag Tag, IReadOnlyList<ServerFact> Affected)
{
    /// <summary>Whether it is for at least one of the user's servers.</summary>
    public bool IsForYou => Affected.Count > 0;

    /// <summary>A release listed with its plain text, from before the notes were articles.</summary>
    public bool IsLegacy => Release is not null && Note is null;

    /// <summary>Unread notices and the versions that came with the last update.</summary>
    public bool IsFresh => Notice is { Unread: true } || Tag == NewsTag.New;
}

/// <summary>Turns what the app knows into the list the News screen shows.</summary>
public static class NewsEntries
{
    /// <summary>
    /// The entries, in the order they are listed: the notices first (what is going on before what
    /// ended), then every release newest first, each with its notes in the order the file has them.
    /// </summary>
    /// <param name="versions">The releases and what to say about each (<see cref="NewsBoardModel.Versions"/>).</param>
    /// <param name="notices">The notices that apply to this machine (<see cref="NewsBoardModel.Notices"/>).</param>
    /// <param name="servers">The user's servers, to say which entries are for them.</param>
    public static IReadOnlyList<NewsEntry> Build(IReadOnlyList<NewsVersionRow> versions,
        IReadOnlyList<NewsNoticeRow> notices, IReadOnlyList<ServerFact> servers)
    {
        var entries = new List<NewsEntry>();

        foreach (var notice in notices)
            entries.Add(new NewsEntry("notice:" + notice.Key, CategoryOf(notice.Item.Kind), null, null, notice,
                NewsTag.None, []));

        foreach (var row in versions)
        {
            if (row.Release.Structured is not { } notes)
            {
                entries.Add(new NewsEntry("release:" + row.Release.Label, NewsCategory.Release, row.Release, null, null,
                    row.Tag, []));
                continue;
            }

            foreach (var note in notes.Notes)
                entries.Add(new NewsEntry($"note:{row.Release.Label}:{note.Id}", CategoryOf(note.Kind), row.Release, note,
                    null, row.Tag, AffectedBy(note, servers)));
        }

        return entries;
    }

    /// <summary>
    /// The servers an article is for: those that match any of its audiences. An article with no
    /// audience is for everybody, and so for nobody in particular: it gets no "for you" mark.
    /// </summary>
    internal static IReadOnlyList<ServerFact> AffectedBy(ReleaseNote note, IReadOnlyList<ServerFact> servers) =>
        note.Audience.Count == 0
            ? []
            : servers.Where(s => note.Audience.Any(a => a.Matches(s))).ToList();

    internal static NewsCategory CategoryOf(ReleaseNoteKind kind) => kind switch
    {
        ReleaseNoteKind.Fix => NewsCategory.Fix,
        ReleaseNoteKind.Security => NewsCategory.Security,
        _ => NewsCategory.Release,
    };

    internal static NewsCategory CategoryOf(NewsKind kind) => kind == NewsKind.Security ? NewsCategory.Security : NewsCategory.Notice;

    /// <summary>Whether <paramref name="entry"/> passes the chips: a category (null for all) and "only mine".</summary>
    public static bool Passes(NewsEntry entry, NewsCategory? category, bool onlyForYou) =>
        (category is null || entry.Category == category) && (!onlyForYou || entry.IsForYou);
}
