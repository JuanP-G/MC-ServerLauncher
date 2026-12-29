using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Behaviors;
using McServerLauncher.Controls;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views;
using Xunit;

namespace McServerLauncher.Tests;

/// <summary>
/// The animations that must play again every time: seen moving, not only declared. A selector that
/// stays matched while its classes take turns plays once and never again, with nothing said.
/// </summary>
[Collection("avalonia")]
public class MotionRestartTests(AvaloniaFixture ui)
{
    /// <summary>Does <paramref name="change"/> right after a step of the clock.</summary>
    /// <remarks>
    /// An animation counts from the clock's last step. After other tests that step is long past, and
    /// a short fade would be over by the first look at it.
    /// </remarks>
    private void Change(Action change) => ui.Run(() =>
    {
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        AvaloniaFixture.Pump();
        change();
    });

    /// <summary>Drives the render clock from the test thread until <paramref name="seen"/> says so.</summary>
    private bool Until(Func<bool> seen)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        var done = false;
        while (!done && DateTime.UtcNow < deadline)
        {
            ui.Run(() =>
            {
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                AvaloniaFixture.Pump();
                done = seen();
            });
            if (!done) Thread.Sleep(10);
        }

        return done;
    }

    /// <summary>A message comes in from its side, and what was there goes up instead of jumping.</summary>
    [Fact]
    public void AChatMessageSlidesInAndTheRestMakeRoom()
    {
        Window window = null!;
        ListBox list = null!;
        ServerChatViewModel chat = null!;
        var folder = Path.Combine(Path.GetTempPath(), "mcl-chatmotion-" + Guid.NewGuid().ToString("N"));
        using var store = new PlayerHistoryStore(folder, () => new PlayerHistorySettings(), () => DateTime.UtcNow);
        ui.Run(() =>
        {
            chat = new ServerChatViewModel(new(), new ChatHost(() => ServerState.Running, _ => { }, () => false,
                () => new HashSet<string>(), () => ".", () => store, _ => { }, () => null, new RelayCommand(() => { })));
            var view = new ServerChatView { DataContext = chat };
            AvaloniaFixture.WithoutIcons(view);
            window = new Window { Content = view, Width = 900, Height = 300 };
            window.Show();
            list = view.FindControl<ListBox>("ChatList")!;
        });
        Assert.True(Until(() => chat.Reading.IsCompleted && list.ItemsPanelRoot is not null));
        for (var i = 0; i < 20; i++) Say("<Alice> hola");
        Assert.True(Until(() => Up() == 0 && Side() == 0));

        foreach (var (line, side) in new[] { ("<Alice> uno", -1), ("[Server] dos", 1), ("<Alice> tres", -1) })
        {
            double farthest = 0, highest = 0;
            Say(line);
            Assert.True(Until(() =>
            {
                if (Math.Abs(Side()) > Math.Abs(farthest)) farthest = Side();
                highest = Math.Max(highest, Up());
                return farthest != 0 && highest > 0;
            }), $"{line}: side {farthest}, up {highest}");
            Assert.Equal(side, Math.Sign(farthest));
            Assert.True(Until(() => Up() == 0 && Side() == 0));
        }
        ui.Run(window.Close);

        void Say(string body) => Change(() => chat.Take(new ConsoleLine("[12:00:00] [Server thread/INFO]: " + body, ConsoleLineKind.Chat)));
        double Up() => list.ItemsPanelRoot?.RenderTransform?.Value.M32 ?? 0;
        double Side() => list.ContainerFromIndex(list.ItemCount - 1)?.GetVisualDescendants().OfType<Grid>()
            .FirstOrDefault(g => g.Classes.Contains("arriving"))?.RenderTransform?.Value.M31 ?? 0;
    }

    [Fact]
    public void TheShineCrossesAgainOnEveryReminder()
    {
        Window window = null!;
        Panel panel = null!;
        TranslateTransform shine = null!;
        var halo = default(Border);

        ui.Run(() =>
        {
            shine = new TranslateTransform();
            halo = new Border { Classes = { "halo" }, Width = 40, Height = 20 };
            panel = new Panel
            {
                Width = 40,
                Height = 20,
                Classes = { "newserver" },
                Children = { new Border { Classes = { "shine" }, RenderTransform = shine }, halo }
            };
            BeaconBehavior.SetIsEnabled(panel, true);
            window = new Window { Width = 200, Height = 100, Content = panel };
            window.Show();
        });

        // Three in a row, each one over the one before: a, b and a again.
        for (var turn = 1; turn <= 3; turn++)
        {
            Change(() => BeaconBehavior.Fire(panel));
            Assert.True(Until(() => shine.X < -20), $"Reminder {turn} did not start over.");
            Assert.True(Until(() => shine.X > 60), $"Reminder {turn} did not cross.");
        }

        // The halo of both classes opens as well.
        foreach (var turn in new[] { "b", "a" })
        {
            Change(() => BeaconBehavior.Fire(panel));
            Assert.True(Until(() => halo!.BoxShadow.Count > 0 && halo.BoxShadow[0].Spread > 1),
                $"The halo of beacon-{turn} did not open.");
        }

        ui.Run(window.Close);
    }

    [Fact]
    public void ThePageFadesInOnEveryChangeOfTab()
    {
        Window window = null!;
        TabControl tabs = null!;
        ContentPresenter host = null!;

        ui.Run(() =>
        {
            tabs = new TabControl
            {
                Items =
                {
                    new TabItem { Header = "1", Content = new TextBlock { Text = "1" } },
                    new TabItem { Header = "2", Content = new TextBlock { Text = "2" } },
                }
            };
            window = new Window
            {
                Width = 400,
                Height = 300,
                Content = new Panel { Children = { tabs, new TabUnderline { Tabs = tabs } } }
            };
            window.Show();
            for (var i = 0; i < 3; i++) { AvaloniaFixture.Pump(); window.UpdateLayout(); }
            host = tabs.GetVisualDescendants().OfType<ContentPresenter>()
                .First(p => p.Name == "PART_SelectedContentHost");
        });

        for (var turn = 1; turn <= 4; turn++)
        {
            Assert.True(Until(() => host.Opacity >= 1), $"Change {turn}: the page before never settled.");
            Change(() => tabs.SelectedIndex = turn % 2);
            Assert.True(Until(() => host.Opacity < 0.9), $"Change {turn} did not fade in.");
        }

        ui.Run(window.Close);
    }

    [Fact]
    public void ASectionFadesInEveryTimeItShows()
    {
        Window window = null!;
        Border section = null!;

        ui.Run(() =>
        {
            section = new Border { Classes = { "fadein" }, IsVisible = false, Width = 40, Height = 20 };
            window = new Window { Width = 200, Height = 100, Content = section };
            window.Show();
        });

        for (var turn = 1; turn <= 3; turn++)
        {
            Change(() => section.IsVisible = true);
            Assert.True(Until(() => section.Opacity < 0.9), $"Appearance {turn} did not fade in.");
            Assert.True(Until(() => section.Opacity >= 1), $"Appearance {turn} never settled.");
            ui.Run(() => section.IsVisible = false);
        }

        ui.Run(window.Close);
    }
}
