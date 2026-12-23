using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Threading;
using McServerLauncher.Behaviors;

namespace McServerLauncher.Tests;

/// <summary>
/// A mod's description on screen (#160): built without freezing the window, and with every link
/// saying where it goes.
/// </summary>
[Collection("avalonia")]
public class MarkdownBodyTests(AvaloniaFixture ui)
{
    private static string Paragraphs(int count) =>
        string.Join("\n\n", Enumerable.Range(0, count).Select(i => $"Paragraph {i}."));

    [Fact]
    public async Task ALongDescriptionLetsTheWindowInBetweenBlocks()
    {
        _ = ui;
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var panel = new StackPanel();
            var seenAtFirstTurn = -1;
            panel.Children.CollectionChanged += (_, _) =>
            {
                if (panel.Children.Count != 1) return;
                // Queued when the first block arrives: it runs at the window's next turn.
                Dispatcher.UIThread.Post(() => seenAtFirstTurn = panel.Children.Count, DispatcherPriority.Background);
            };

            MarkdownBody.SetSource(panel, Paragraphs(200));
            for (var i = 0; i < 500 && panel.Children.Count < 200; i++) await Task.Delay(10);

            Assert.Equal(200, panel.Children.Count);
            // It used to build all 200 before the window could draw or take a click.
            Assert.Equal(MarkdownBody.BlocksPerTurn, seenAtFirstTurn);
        });
    }

    [Fact]
    public async Task OpeningAnotherModStopsBuildingTheLastOne()
    {
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var panel = new StackPanel();
            var switched = false;
            var mostBlocks = 0;
            panel.Children.CollectionChanged += (_, _) =>
            {
                mostBlocks = Math.Max(mostBlocks, panel.Children.Count);
                if (switched || panel.Children.Count != MarkdownBody.BlocksPerTurn) return;
                switched = true;
                MarkdownBody.SetSource(panel, "Other mod.");
            };

            MarkdownBody.SetSource(panel, Paragraphs(200));
            // Until the new page is there, however long a busy machine takes to parse it.
            for (var i = 0; i < 3000 && !(switched && panel.Children.Count > 0); i++) await Task.Delay(10);
            // And then a few turns more, in which the old one would go on if nobody had stopped it.
            for (var i = 0; i < 20; i++)
                await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);

            // The new page replaced the old one, and the old one did not go on to its 200 blocks.
            Assert.True(switched);
            Assert.Single(panel.Children);
            Assert.Equal(MarkdownBody.BlocksPerTurn, mostBlocks);
        });
    }

    [Theory]
    [InlineData("Download on Modrinth", "https://modrinth.com/mod/x", "modrinth.com")]
    [InlineData("Join our Discord", "https://www.discord.gg/abc", "discord.gg")]
    [InlineData("https://github.com/owner/repo", "https://github.com/owner/repo", null)]
    [InlineData("github.com/owner", "https://www.github.com/owner", null)]
    [InlineData("Wiki", "https://xn--modrnth-zcb.com/", "xn--modrnth-zcb.com")]
    public void ALinkWhoseTextHidesItsSiteNamesIt(string label, string url, string? host) =>
        Assert.Equal(host, MarkdownBody.HiddenHost(label, url));

    [Fact]
    public void TheSiteIsShownBesideTheLinkText()
    {
        ui.Run(() =>
        {
            // Unicode look-alike of modrinth: shown in the punycode form, not as the look-alike.
            var link = (TextBlock)MarkdownBody.BuildLink("Modrinth page", "https://modrınth.com/mod/x");
            var runs = link.Inlines!.OfType<Run>().Select(r => r.Text ?? "").ToArray();

            Assert.Equal(2, runs.Length);
            Assert.Equal("Modrinth page", runs[0]);
            Assert.StartsWith(" (xn--", runs[1]);
        });
    }
}
