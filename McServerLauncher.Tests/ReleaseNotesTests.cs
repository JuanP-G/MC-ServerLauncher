using System.IO;
using System.Reflection;
using System.Text;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// The notes of a release written as articles (<c>Resources/Releases/X.Y.Z.json</c>).
/// </summary>
/// <remarks>
/// The files ship inside the app, so a mistake in one would reach every user on the day they update.
/// What these tests do is make that impossible to merge: every file is parsed here, the same way the
/// app parses it, and the rules the parser enforces are pinned one by one.
/// </remarks>
public class ReleaseNotesTests
{
    private static readonly Version Built = new(1, 23, 4);

    private static string Text(string es = "texto", string en = "text") => $$"""{ "es": "{{es}}", "en": "{{en}}" }""";

    /// <summary>A release with one note; <paramref name="extra"/> is spliced into the note, after a comma.</summary>
    private static byte[] Release(string extra = "", string noteId = "a-note", string kind = "fix",
        string areas = "\"console\"", string version = "1.23.4", string date = "2026-12-04", int schema = 1)
    {
        var body = $$"""
            { "schema": {{schema}}, "version": "{{version}}", "date": "{{date}}", "notes": [
              { "id": "{{noteId}}", "kind": "{{kind}}", "areas": [{{areas}}],
                "title": {{Text("título", "title")}}, "summary": {{Text("resumen", "summary")}}{{extra}} } ] }
            """;
        return Encoding.UTF8.GetBytes(body);
    }

    private static InvalidDataException Fails(byte[] raw) => Assert.Throws<InvalidDataException>(() => ReleaseNotesParser.Parse(raw));

    // ---- the files that ship ----

    [Fact]
    public void EveryFileThatShipsParses()
    {
        var labels = ReleaseNotesCatalog.Labels();
        Assert.NotEmpty(labels);

        foreach (var label in labels)
        {
            var version = Version.Parse(label);
            var notes = ReleaseNotesCatalog.Find(version);
            Assert.NotNull(notes);
            // The name of the file is the version it talks about; a copy renamed and not edited would
            // announce the wrong release.
            Assert.Equal(version, notes!.Version);
        }
    }

    [Fact]
    public void EveryFileBelongsToAVersionOfTheTable()
    {
        // A file the table does not list is never shown: the notes would be written and read by nobody.
        var table = ((IEnumerable<(Version, string?)>)typeof(Changelog)
                .GetField("Entries", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!)
            .Select(e => e.Item1).ToHashSet();

        foreach (var label in ReleaseNotesCatalog.Labels())
            Assert.Contains(Version.Parse(label), table);
    }

    [Fact]
    public void AFileOutranksTheResxKeyOfTheSameRelease()
    {
        var release = Changelog.All(Built).Single(r => r.Version == Built);

        Assert.NotNull(release.Structured);
        Assert.False(string.IsNullOrWhiteSpace(release.Notes));
    }

    [Fact]
    public void TheNotesInPlainTextCarryTheTitleAndTheSections()
    {
        var notes = ReleaseNotesCatalog.Find(Built)!;
        var original = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en");
            var plain = notes.ToPlainText();

            Assert.Contains(notes.Notes[0].Title.Resolve("en"), plain);
            Assert.Contains(notes.Notes[0].Sections[0].Heading.Resolve("en"), plain);
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = original; }
    }

    [Fact]
    public void ANoteThatNamesItsPullRequestsAndItsFilesSaysSo()
    {
        // The reason this format exists: someone who wants to know how it was done can follow a link.
        var note = ReleaseNotesCatalog.Find(Built)!.Notes[0];

        Assert.NotEmpty(note.Changes);
        Assert.Contains(246, note.Prs);
        Assert.All(note.Changes, c => Assert.True(c.Pr is not null, c.File));
    }

    // ---- the parser ----

    [Fact]
    public void AMinimalReleaseParses()
    {
        var notes = ReleaseNotesParser.Parse(Release());

        Assert.Equal(new Version(1, 23, 4), notes.Version);
        Assert.Equal(new DateOnly(2026, 12, 4), notes.Date);
        var note = Assert.Single(notes.Notes);
        Assert.Equal(ReleaseNoteKind.Fix, note.Kind);
        Assert.Equal(["console"], note.Areas);
        Assert.Empty(note.Sections);
        Assert.Null(note.Steps);
        Assert.Null(note.Callout);
    }

    [Fact]
    public void ATextWithoutEnglishIsRefused()
    {
        var raw = Encoding.UTF8.GetBytes("""
            { "schema": 1, "version": "1.0.0", "date": "2026-01-01", "notes": [
              { "id": "x", "kind": "fix", "areas": [], "title": { "es": "solo" }, "summary": { "es": "a", "en": "b" } } ] }
            """);

        Assert.Contains("title.en", Fails(raw).Message);
    }

    [Fact]
    public void ATextInALanguageTheAppDoesNotHaveIsRefused()
    {
        var raw = Release($$""", "sections": [ { "heading": { "es": "a", "en": "b", "it": "c" }, "body": {{Text()}} } ]""");

        Assert.Contains("not a language", Fails(raw).Message);
    }

    [Theory]
    [InlineData("\"nonsense\"")]
    [InlineData("\"Console\"")]
    public void AnUnknownAreaIsRefused(string areas) =>
        Assert.Contains("unknown area", Fails(Release(areas: areas)).Message);

    [Fact]
    public void AnUnknownKindIsRefused() =>
        Assert.Contains("kind", Fails(Release(kind: "bugfix")).Message);

    [Theory]
    [InlineData("Has Spaces")]
    [InlineData("UPPER")]
    [InlineData("-leading")]
    public void AnIdThatIsNotAPlainSlugIsRefused(string id) =>
        Assert.Contains("id", Fails(Release(noteId: id)).Message);

    [Fact]
    public void ARepeatedIdIsRefused()
    {
        var raw = Encoding.UTF8.GetBytes($$"""
            { "schema": 1, "version": "1.0.0", "date": "2026-01-01", "notes": [
              { "id": "same", "kind": "fix", "areas": [], "title": {{Text()}}, "summary": {{Text()}} },
              { "id": "same", "kind": "fix", "areas": [], "title": {{Text()}}, "summary": {{Text()}} } ] }
            """);

        Assert.Contains("repeated", Fails(raw).Message);
    }

    [Fact]
    public void AReleaseWithNothingInItIsRefused() =>
        Assert.Contains("nothing to say", Fails(Encoding.UTF8.GetBytes(
            """{ "schema": 1, "version": "1.0.0", "date": "2026-01-01", "notes": [] }""")).Message);

    [Theory]
    [InlineData(2)]
    [InlineData(0)]
    public void ALayoutThisBuildDoesNotKnowIsRefused(int schema) =>
        Assert.Contains("schema", Fails(Release(schema: schema)).Message);

    [Theory]
    [InlineData("not a version", "2026-12-04", "version")]
    [InlineData("1.23.4", "04/12/2026", "date")]
    public void ABadVersionOrDateIsRefused(string version, string date, string field) =>
        Assert.Contains(field, Fails(Release(version: version, date: date)).Message);

    [Fact]
    public void ABeforeAndAfterNeedsBothPicturesAndNothingElseHasTwo()
    {
        var onlyBefore = Release($$""", "media": [ { "type": "compare", "file": "a.png", "caption": {{Text()}} } ]""");
        var twoStills = Release($$""", "media": [ { "type": "image", "file": "a.png", "after": "b.png", "caption": {{Text()}} } ]""");

        Assert.Contains("after", Fails(onlyBefore).Message);
        Assert.Contains("after", Fails(twoStills).Message);
    }

    [Theory]
    [InlineData("../secret.png")]
    [InlineData("dir/a.png")]
    [InlineData("a b.png")]
    public void AMediaFileIsAPlainName(string file) =>
        Assert.Contains("file", Fails(Release($$""", "media": [ { "type": "image", "file": "{{file}}", "caption": {{Text()}} } ]""")).Message);

    [Theory]
    [InlineData("../outside.cs")]
    [InlineData("C:\\\\x.cs")]
    [InlineData("a b.cs")]
    public void AChangeNamesAPathInsideTheRepository(string file) =>
        Assert.Contains("file", Fails(Release($$""", "changes": [ { "file": "{{file}}", "status": "new", "what": {{Text()}}, "how": {{Text()}}, "why": {{Text()}} } ]""")).Message);

    [Fact]
    public void AChangeNeedsItsWhatItsHowAndItsWhy()
    {
        // The three are the point: a change with only "what" is the diff over again.
        var noWhy = Release($$""", "changes": [ { "file": "a/b.cs", "status": "new", "what": {{Text()}}, "how": {{Text()}} } ]""");

        Assert.Contains("why", Fails(noWhy).Message);
    }

    [Fact]
    public void APullRequestOfAChangeIsListedUnderTheNoteToo()
    {
        var raw = Release($$""", "prs": [ 7 ], "changes": [ { "file": "a/b.cs", "status": "modified", "pr": 9, "what": {{Text()}}, "how": {{Text()}}, "why": {{Text()}} } ]""");

        var note = ReleaseNotesParser.Parse(raw).Notes[0];

        Assert.Equal([7, 9], note.Prs);
        Assert.Equal(CodeChangeStatus.Modified, note.Changes[0].Status);
    }

    [Fact]
    public void AnAudienceThatSetsNothingIsRefused()
    {
        // It would match every server and read like a rule while meaning "everybody".
        Assert.Contains("sets nothing", Fails(Release(""", "audience": [ { } ]""")).Message);
    }

    [Fact]
    public void AnAudienceKeepsItsFields()
    {
        var note = ReleaseNotesParser.Parse(Release(""", "audience": [ { "serverType": "bedrock", "tunnel": "playit" }, { "tunnel": "playit" } ]""")).Notes[0];

        Assert.Equal(new ReleaseAudience("bedrock", "playit"), note.Audience[0]);
        Assert.Equal(new ReleaseAudience(null, "playit"), note.Audience[1]);
    }

    [Fact]
    public void StepsAndACalloutAreRead()
    {
        var raw = Release($$""", "steps": { "title": {{Text("Pasos", "Steps")}}, "items": [ {{Text("uno", "one")}}, {{Text("dos", "two")}} ] }"""
            + $$""", "callout": { "kind": "important", "text": {{Text()}} }""");

        var note = ReleaseNotesParser.Parse(raw).Notes[0];

        Assert.Equal(2, note.Steps!.Items.Count);
        Assert.Equal("Steps", note.Steps.Title.Resolve("en"));
        Assert.Equal(ReleaseCalloutKind.Important, note.Callout!.Kind);
    }

    [Fact]
    public void NotJsonIsRefusedWithoutAnUncaughtException() =>
        Assert.Throws<InvalidDataException>(() => ReleaseNotesParser.Parse(Encoding.UTF8.GetBytes("{ nope")));

    // ---- languages and links ----

    [Fact]
    public void ALanguageThatIsMissingFallsBackToEnglishAndThenToWhateverThereIs()
    {
        var both = new LocalizedText(new Dictionary<string, string> { ["es"] = "uno", ["en"] = "one" });
        var onlySpanish = new LocalizedText(new Dictionary<string, string> { ["es"] = "uno" });

        Assert.Equal("one", both.Resolve("de"));
        Assert.Equal("uno", both.Resolve("es"));
        Assert.Equal("uno", onlySpanish.Resolve("en"));
    }

    [Fact]
    public void LinksPointAtTheTagOfTheReleaseAndAtThePullRequest()
    {
        Assert.Equal("https://github.com/JuanP-G/MC-ServerLauncher/blob/v1.23.4/McServerLauncher/A.cs",
            ReleaseLinks.File(new Version(1, 23, 4), "/McServerLauncher/A.cs"));
        Assert.Equal("https://github.com/JuanP-G/MC-ServerLauncher/pull/246", ReleaseLinks.PullRequest(246));
        Assert.Equal("https://github.com/JuanP-G/MC-ServerLauncher/pull/246/files", ReleaseLinks.PullRequestFiles(246));
    }

    [Fact]
    public void EveryPictureANoteNamesIsShippedWithTheApp()
    {
        // A missing picture would leave the article without it and nobody would notice: the words
        // are the news. A recording with the app's text may sit in a folder of its language.
        var media = Path.Combine(LocalizationTests.RepoRoot(), "McServerLauncher", "Resources", "Releases", "Media");
        foreach (var label in ReleaseNotesCatalog.Labels())
        {
            var notes = ReleaseNotesCatalog.Find(Version.Parse(label))!;
            foreach (var m in notes.Notes.SelectMany(n => n.Media))
                foreach (var file in new[] { m.File, m.AfterFile }.OfType<string>())
                {
                    var folder = Path.Combine(media, label);
                    Assert.True(File.Exists(Path.Combine(folder, file)) || File.Exists(Path.Combine(folder, "en", file)),
                        $"{label}: falta la imagen {file}");
                }
        }
    }
}
