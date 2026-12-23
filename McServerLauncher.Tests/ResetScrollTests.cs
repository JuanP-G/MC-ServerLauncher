using Avalonia.Controls;
using McServerLauncher.Behaviors;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// The store's list goes back to the top when its contents are replaced, and stays where it is when
/// more is appended.
/// </summary>
[Collection("avalonia")]
public class ResetScrollTests(AvaloniaFixture ui)
{
    private static BulkObservableCollection<string> Lines(string prefix)
    {
        var lines = new BulkObservableCollection<string>();
        lines.AddRange(Enumerable.Range(0, 100).Select(i => $"{prefix} {i}").ToList());
        return lines;
    }

    private static void Settle(Window window)
    {
        for (var i = 0; i < 3; i++) { AvaloniaFixture.Pump(); window.UpdateLayout(); }
    }

    private static (Window Window, ListBox List) Show(BulkObservableCollection<string> lines)
    {
        var list = new ListBox { ItemsSource = lines };
        ResetScrollBehavior.SetResetOnReset(list, true);
        var window = new Window { Content = list, Width = 400, Height = 300 };
        window.Show();
        Settle(window);
        return (window, list);
    }

    private static double ScrollDown(Window window, ListBox list)
    {
        var scroll = (ScrollViewer)list.Scroll!;
        scroll.Offset = scroll.Offset.WithY(500);
        Settle(window);
        Assert.True(scroll.Offset.Y > 0, "The list did not scroll.");
        return scroll.Offset.Y;
    }

    private static double Offset(ListBox list) => ((ScrollViewer)list.Scroll!).Offset.Y;

    [Fact]
    public void ReplacingTheContentsGoesBackToTheTop() =>
        ui.Run(() =>
        {
            var lines = Lines("old");
            var (window, list) = Show(lines);
            ScrollDown(window, list);

            lines.ReplaceAll(Enumerable.Range(0, 100).Select(i => $"new {i}"));
            Settle(window);

            Assert.Equal(0, Offset(list));
            window.Close();
        });

    [Fact]
    public void AppendingKeepsThePlace() =>
        ui.Run(() =>
        {
            var lines = Lines("old");
            var (window, list) = Show(lines);
            var at = ScrollDown(window, list);

            lines.AddRange(["more", "and more"]);
            Settle(window);

            Assert.Equal(at, Offset(list));
            window.Close();
        });

    [Fact]
    public void ItFollowsTheListBoundNowAndForgetsTheOneBefore() =>
        ui.Run(() =>
        {
            var first = Lines("first");
            var second = Lines("second");
            var (window, list) = Show(first);
            list.ItemsSource = second;
            Settle(window);

            ScrollDown(window, list);
            var at = Offset(list);
            first.ReplaceAll(["gone"]);
            Settle(window);
            Assert.Equal(at, Offset(list));

            second.ReplaceAll(Enumerable.Range(0, 100).Select(i => $"new {i}"));
            Settle(window);
            Assert.Equal(0, Offset(list));
            window.Close();
        });
}
