using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using McServerLauncher.Models;
using McServerLauncher.ViewModels;
using McServerLauncher.Views;

namespace McServerLauncher.Tests;

/// <summary>
/// The buttons of the Players tab have room for the pixel they rise under the pointer
/// (Styles/Motion.axaml).
/// </summary>
/// <remarks>
/// A user control clips what is drawn outside it, and so does what scrolls. One that is exactly as
/// tall as its buttons cuts the top edge off the one being pointed at.
/// </remarks>
[Collection("avalonia")]
public sealed class PlayersTabHoverTests(AvaloniaFixture ui) : IDisposable
{
    private readonly string _folder =
        Path.Combine(Path.GetTempPath(), "mcl-players-hover-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* temp */ }
    }

    [Theory]
    [InlineData("list")]
    [InlineData("cards")]
    [InlineData("profile", 0)]
    [InlineData("profile", 1)]
    [InlineData("profile", 2)]
    [InlineData("profile", 3)]
    [InlineData("profile", 4)]
    public void NothingCutsAButtonThatRises(string shown, int page = 0) => ui.Run(() =>
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "usercache.json"),
            """[{"name":"Steve","uuid":"11111111-2222-4333-8444-000000000001"}]""");
        // Enough of everything for its lists to offer the rest.
        var many = string.Join(",", Enumerable.Range(0, 30).Select(i => $"\"minecraft:thing_{i}\":{100 - i}"));
        var stats = Directory.CreateDirectory(Path.Combine(_folder, "world", "stats")).FullName;
        File.WriteAllText(Path.Combine(stats, "11111111-2222-4333-8444-000000000001.json"), "{\"stats\":{"
            + string.Join(",", new[] { "mined", "used", "crafted", "broken", "picked_up", "dropped", "killed", "killed_by", "custom" }
                .Select(group => $"\"minecraft:{group}\":{{{many}}}")) + "}}");
        var players = new ServerViewModel(new ServerConfig { Name = "survival", FolderPath = _folder }).Players;
        players.ConnectedPlayers.Add("Steve");
        players.List.EnsureLoaded();
        if (shown == "cards") players.List.ShowAsGridCommand.Execute(null);
        else players.List.ShowAsListCommand.Execute(null);
        if (shown == "profile") players.History.OpenCommand.Execute(players.List.Rows.Single());

        var view = new PlayersTabView { DataContext = players };
        AvaloniaFixture.WithoutIcons(view);
        var window = new Window { Width = 980, Height = 900, Content = view };
        window.Show();
        try
        {
            window.UpdateLayout();
            if (shown == "profile")
                Assert.True(SpinWait.SpinUntil(() =>
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    return players.History.Details!.HasStats;
                }, TimeSpan.FromSeconds(10)));
            if (window.GetVisualDescendants().OfType<TabControl>().SingleOrDefault() is { } pages)
            {
                pages.SelectedIndex = page;
                window.UpdateLayout();
            }
            AssertRoomToRise(window);
            if (shown == "profile" && page < 3)
                Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Classes.Contains("seeall") && b.IsEffectivelyVisible);

            var row = players.List.Rows.Single();
            row.AskBanCommand.Execute(null);
            window.UpdateLayout();
            AssertRoomToRise(window);
            row.CancelBanCommand.Execute(null);
        }
        finally { window.Close(); }
    });

    private static void AssertRoomToRise(Window window)
    {
        // The ones with these classes, and the arrows of a scroll bar, stay where they are.
        var buttons = window.GetVisualDescendants().OfType<Button>()
            .Where(b => b is not Avalonia.Controls.RepeatButton && b.IsEffectivelyVisible && b.Bounds.Width > 0
                && !b.Classes.Contains("rowaction") && !b.Classes.Contains("accent")).ToList();
        Assert.NotEmpty(buttons);

        foreach (var button in buttons)
            foreach (var clip in button.GetVisualAncestors().Where(a => a.ClipToBounds && a is not Window))
            {
                // What scrolls may well have it out of sight; only what it shows can be cut.
                if (button.TranslatePoint(default, clip) is not { } top || top.Y >= clip.Bounds.Height) continue;
                Assert.True(top.Y >= 1, $"{clip.GetType().Name} cuts the top of '{button.Content}' ({top.Y} px)");
            }
    }
}
