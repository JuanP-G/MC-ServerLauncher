using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using Xunit;

namespace McServerLauncher.Tests;

/// <summary>The list of Novedades as articles: what is in it, what is "for you" and what the chips let through.</summary>
public class NewsEntriesTests
{
    private static readonly Version Current = new(1, 23, 4);

    private static IReadOnlyList<NewsEntry> Build(params ServerFact[] servers)
    {
        var board = NewsBoard.Build(Changelog.All(Current), Current, null, false, _ => false);
        return NewsEntries.Build(board.Versions, board.Notices, servers);
    }

    private static ServerFact Server(string type, bool crossplay = false, string? tunnel = null) =>
        new("Mine", type, crossplay, tunnel);

    [Fact]
    public void AStructuredReleaseIsOneEntryWithAllItsNotesAndAnOldOneListsItself()
    {
        var entries = Build();

        Assert.Contains(entries, e => e.Key == "release:1.23.4" && e.Categories.Contains(NewsCategory.Fix) && e.Notes.Any(n => n.Note.Id == "console-utf8"));
        Assert.Contains(entries, e => e.IsLegacy && e.Key.StartsWith("release:", StringComparison.Ordinal));
        Assert.Equal(entries.Select(e => e.Key).Distinct().Count(), entries.Count);
    }

    [Fact]
    public void ANoteWithoutAudienceIsForNobodyInParticular()
    {
        var entries = Build(Server("vanilla"), Server("paper"));

        Assert.All(entries.Where(e => e.Notes.Count > 0 && e.Notes.All(n => n.Note.Audience.Count == 0)), e => Assert.False(e.IsForYou));
    }

    [Fact]
    public void AnAudienceIsCheckedAgainstTheServers()
    {
        Assert.True(new ReleaseAudience("bedrock", null).Matches(Server("vanilla", crossplay: true)));
        Assert.False(new ReleaseAudience("bedrock", null).Matches(Server("vanilla")));
        Assert.True(new ReleaseAudience("paper", null).Matches(Server("paper")));
        Assert.False(new ReleaseAudience("paper", null).Matches(Server("fabric")));
        Assert.True(new ReleaseAudience(null, "playit").Matches(Server("fabric", tunnel: "playit")));
        Assert.False(new ReleaseAudience("paper", "playit").Matches(Server("paper")));
    }

    [Fact]
    public void TheChipsFilterByCategoryAndByWhatIsForYou()
    {
        var entries = Build();
        var fix = entries.First(e => e.Categories.Contains(NewsCategory.Fix));

        Assert.True(NewsEntries.Passes(fix, null, false));
        Assert.True(NewsEntries.Passes(fix, NewsCategory.Fix, false));
        Assert.False(NewsEntries.Passes(fix, NewsCategory.Security, false));
        Assert.False(NewsEntries.Passes(fix, null, true));
    }
}
