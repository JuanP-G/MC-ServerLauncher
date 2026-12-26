using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using McServerLauncher.Behaviors;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// The console follows new lines only while the reader is at the bottom: scrolling up to read an
/// error is not undone by the next line the server prints.
/// </summary>
[Collection("avalonia")]
public class ConsoleFollowTests(AvaloniaFixture ui)
{
    private sealed class Console
    {
        private int _next;

        public BulkObservableCollection<string> Lines { get; private set; } = new();
        public ListBox List { get; }
        public Window Window { get; }

        public Console(int lines = 200)
        {
            Add(lines);
            List = new ListBox { ItemsSource = Lines };
            AutoScrollBehavior.SetAutoScroll(List, true);
            Window = new Window { Content = List, Width = 400, Height = 300 };
            Window.Show();
            Settle();
        }

        private ScrollViewer Scroll => (ScrollViewer)List.Scroll!;

        public double Offset => Scroll.Offset.Y;

        public bool LastLineIsOnScreen =>
            List.ContainerFromIndex(Lines.Count - 1) is { } last
            && last.Bounds.Top < Offset + Scroll.Viewport.Height
            && Scroll.Extent.Height - Scroll.Viewport.Height - Offset < 8;

        /// <summary>The line at the top of what is on screen.</summary>
        public string TopLine => List.GetRealizedContainers()
            .Where(c => c.Bounds.Bottom > Offset + 1)
            .OrderBy(c => c.Bounds.Top)
            .Select(c => (string)List.ItemFromContainer(c)!)
            .First();

        // Some lines wrap over three rows, as long console lines do.
        private IReadOnlyList<string> Make(int count) => Enumerable.Range(0, count)
            .Select(_ => ++_next % 7 == 0 ? $"line {_next}\n  at one\n  at two" : $"line {_next}")
            .ToList();

        public void Add(int count) => Lines.AddRange(Make(count));

        public void Settle()
        {
            for (var i = 0; i < 3; i++)
            {
                Dispatcher.UIThread.RunJobs();
                Window.UpdateLayout();
            }
        }

        public void ScrollTo(double y)
        {
            Scroll.Offset = new Vector(0, y);
            Settle();
        }

        public void ScrollToBottom()
        {
            // Twice: a virtualized list learns its real height as the last rows are measured.
            ScrollTo(Scroll.Extent.Height);
            ScrollTo(Scroll.Extent.Height);
        }

        public void SwapTo(int lines)
        {
            Lines = new BulkObservableCollection<string>();
            Add(lines);
            List.ItemsSource = Lines;
            Settle();
        }
    }

    [Fact]
    public void NewLinesAreFollowedAtTheBottom() => ui.Run(() =>
    {
        var console = new Console();
        Assert.True(console.LastLineIsOnScreen);

        for (var i = 0; i < 20; i++)
        {
            console.Add(i % 2 == 0 ? 1 : 15);
            console.Settle();
            Assert.True(console.LastLineIsOnScreen, $"lost the end at batch {i}");
        }

        console.Window.Close();
    });

    [Fact]
    public void ScrollingUpStaysPut() => ui.Run(() =>
    {
        var console = new Console();
        console.ScrollTo(console.Offset - 600);
        var reading = console.Offset;

        for (var i = 0; i < 20; i++)
        {
            console.Add(3);
            console.Settle();
        }

        Assert.Equal(reading, console.Offset, 1.0);
        Assert.False(console.LastLineIsOnScreen);
        console.Window.Close();
    });

    /// <summary>
    /// The list guesses the height of the lines it has not measured, and corrects itself as they come into
    /// sight. A correction is not a new line, and must not take the reader back to the end.
    /// </summary>
    [Fact]
    public void ScrollingUpThroughLongAndShortLinesNeverJumps() => ui.Run(() =>
    {
        var lines = new BulkObservableCollection<string>();
        lines.AddRange(Enumerable.Range(0, 500).Select(i => string.Join('\n', Enumerable.Repeat("line " + i, 1 + i * 7 % 9))).ToList());
        var list = new ListBox { ItemsSource = lines };
        AutoScrollBehavior.SetAutoScroll(list, true);
        var window = new Window { Content = list, Width = 400, Height = 300 };
        window.Show();
        Settle();
        var scroll = (ScrollViewer)list.Scroll!;

        for (var step = 0; step < 150; step++)
        {
            var from = scroll.Offset.Y;
            scroll.Offset = new Vector(0, from - 50);
            Settle();
            Assert.True(scroll.Offset.Y < from, $"step {step}: from {from} to {scroll.Offset.Y}");
        }
        window.Close();

        void Settle()
        {
            for (var i = 0; i < 3; i++)
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
        }
    });

    [Fact]
    public void GoingBackToTheBottomFollowsAgain() => ui.Run(() =>
    {
        var console = new Console();
        console.ScrollTo(console.Offset - 600);
        console.Add(30);
        console.Settle();

        console.ScrollToBottom();
        console.Add(10);
        console.Settle();

        Assert.True(console.LastLineIsOnScreen);
        console.Window.Close();
    });

    [Fact]
    public void TrimmingTheOldestLinesDoesNotStopFollowing() => ui.Run(() =>
    {
        var console = new Console(400);

        for (var i = 0; i < 5; i++)
        {
            console.Add(50);
            console.Lines.RemoveFromStart(100);
            console.Settle();
            console.Add(1);
            console.Settle();
            Assert.True(console.LastLineIsOnScreen, $"lost the end after trim {i}");
        }

        console.Window.Close();
    });

    [Fact]
    public void TheLineBeingReadStaysWhenTheOldestAreTrimmed() => ui.Run(() =>
    {
        var console = new Console(2000);
        console.ScrollTo(console.Offset - 600);
        var reading = console.TopLine;

        for (var i = 0; i < 3; i++)
        {
            console.Add(201);
            console.Lines.RemoveFromStart(201);
            console.Settle();
        }

        Assert.Equal(reading, console.TopLine);
        console.Window.Close();
    });

    [Fact]
    public void WhenTheLineBeingReadFallsOffTheOldestIsShown() => ui.Run(() =>
    {
        var console = new Console(2000);
        console.ScrollTo(0);

        console.Add(201);
        console.Lines.RemoveFromStart(201);
        console.Settle();

        Assert.Equal(console.Lines[0], console.TopLine);
        console.Add(50);
        console.Settle();
        Assert.False(console.LastLineIsOnScreen);

        console.ScrollToBottom();
        console.Add(5);
        console.Settle();
        Assert.True(console.LastLineIsOnScreen);
        console.Window.Close();
    });

    [Fact]
    public void AnotherServersConsoleOpensAtTheBottom() => ui.Run(() =>
    {
        var console = new Console();
        console.ScrollTo(0);

        console.SwapTo(150);

        Assert.True(console.LastLineIsOnScreen);
        console.Add(5);
        console.Settle();
        Assert.True(console.LastLineIsOnScreen);
        console.Window.Close();
    });

    [Fact]
    public void ANewFilterShowsTheEnd() => ui.Run(() =>
    {
        var console = new Console();
        console.ScrollTo(0);

        console.Lines.ReplaceAll(console.Lines.Where((_, i) => i % 2 == 0).ToList());
        console.Settle();

        Assert.True(console.LastLineIsOnScreen);
        console.Window.Close();
    });
}
