using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using McServerLauncher.Models;
using McServerLauncher.ViewModels;
using McServerLauncher.Views;

namespace McServerLauncher.Tests;

/// <summary>
/// Asking about a ban moves nothing: the question takes the place of what the row or the card had.
/// </summary>
/// <remarks>
/// With real controls, because a row that grows by a line builds just as well. It used to: the card
/// opened downwards and took every card below with it, right under the pointer.
/// </remarks>
[Collection("avalonia")]
public sealed class PlayerBanQuestionLayoutTests(AvaloniaFixture ui) : IDisposable
{
    private readonly string _folder =
        Path.Combine(Path.GetTempPath(), "mcl-ban-layout-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* temp */ }
    }

    // The narrowest the tab gets, a usual window and a wide screen.
    [Theory]
    [InlineData(500, false)]
    [InlineData(500, true)]
    [InlineData(760, true)]
    [InlineData(980, false)]
    [InlineData(980, true)]
    [InlineData(2100, false)]
    [InlineData(2100, true)]
    public void TheListKeepsItsShapeWhileItAsks(int width, bool asCards) => ui.Run(() =>
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "usercache.json"),
            """
            [{"name":"Alex","uuid":"11111111-2222-4333-8444-000000000001"},
             {"name":"LongestName_1234","uuid":"11111111-2222-4333-8444-000000000002"},
             {"name":"Steve","uuid":"11111111-2222-4333-8444-000000000003"}]
            """);
        // An operator is asked one thing more.
        File.WriteAllText(Path.Combine(_folder, "ops.json"),
            """
            [{"name":"LongestName_1234","uuid":"11111111-2222-4333-8444-000000000002"},
             {"name":"Steve","uuid":"11111111-2222-4333-8444-000000000003"}]
            """);
        var players = new ServerViewModel(new ServerConfig { Name = "survival", FolderPath = _folder }).Players;
        players.ConnectedPlayers.Add("Steve");
        players.List.EnsureLoaded();
        if (asCards) players.List.ShowAsGridCommand.Execute(null);
        else players.List.ShowAsListCommand.Execute(null);

        var view = new PlayersTabView { DataContext = players };
        AvaloniaFixture.WithoutIcons(view);
        var window = new Window { Width = width, Height = 900, Content = view };
        window.Show();
        try
        {
            window.UpdateLayout();
            var before = Shape(window);
            Assert.Equal(3, before.Count);

            foreach (var row in players.List.Rows.ToList())
            {
                row.AskBanCommand.Execute(null);
                window.UpdateLayout();

                Assert.Single(Visible<PlayerBanQuestion>(window));
                Assert.Equal(row.IsOp ? 1 : 0, Visible<CheckBox>(window).Count(c => c.Name == "TakesOpAway"));
                // What is asked about their rights is read whole on a card. Not measured on a row: with no
                // fonts here every letter is as wide as an M, and the narrowest one has no room for that.
                if (asCards) Assert.All(Visible<TextBlock>(window).Where(t => t.Name is "TakesOpLong" or "TakesOpShort"),
                    t => Assert.DoesNotContain(t.TextLayout.TextLines, l => l.HasCollapsed));
                Assert.Equal(before, Shape(window));

                row.CancelBanCommand.Execute(null);
                window.UpdateLayout();
                Assert.Equal(before, Shape(window));
            }
        }
        finally { window.Close(); }
    });

    private static List<Rect> Shape(Window window)
    {
        // From the first one, for the page may scroll to bring the question into view.
        var rows = Visible<Border>(window).Where(b => b.Classes.Contains("playerrow")).ToList();
        return rows.Select(r => new Rect(r.TranslatePoint(default, rows[0])!.Value, r.Bounds.Size)).ToList();
    }

    private static IEnumerable<T> Visible<T>(Window window) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
}
