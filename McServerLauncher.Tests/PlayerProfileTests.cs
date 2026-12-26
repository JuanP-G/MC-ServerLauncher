using Avalonia.Controls;
using Avalonia.VisualTree;
using McServerLauncher.Imaging;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views;

namespace McServerLauncher.Tests;

/// <summary>The lists, the figures and the activity of a player's profile.</summary>
[Collection("avalonia")]
public class PlayerProfileTests(AvaloniaFixture ui)
{
    private static StatListViewModel List(int lines, int few = 5)
    {
        var list = new StatListViewModel("Mined", few);
        list.Show(Enumerable.Range(0, lines).Select(i => (GameRowViewModel)new StatBarViewModel(
            new StatEntry("minecraft:b" + i, 1000 - i), 100_000, 1000)).ToList(), "a hint");
        return list;
    }

    [Fact]
    public void AListShowsAFewAndThenAll()
    {
        var list = List(300);
        Assert.Equal(5, list.Rows.Count);
        Assert.Contains("300", list.ToggleText);

        list.ToggleCommand.Execute(null);
        Assert.Equal(300, list.Rows.Count);

        list.ToggleCommand.Execute(null);
        Assert.Equal(5, list.Rows.Count);
    }

    [Fact]
    public void AListWithNothingLeftToShowOffersNothing()
    {
        Assert.False(List(5).HasMore);
        Assert.True(List(6).HasMore);
        Assert.True(List(0).IsEmpty);
    }

    [Fact]
    public void NewFiguresDoNotCloseAnOpenList()
    {
        var list = List(300);
        list.ToggleCommand.Execute(null);
        list.Show(list.Rows.Take(299).ToList(), "another");   // the game's names have just arrived

        Assert.Equal(299, list.Rows.Count);
    }

    /// <summary>
    /// With all its lines the card is exactly as tall as before, so nothing under it moves; and only the
    /// lines in sight are made, however many there are.
    /// </summary>
    [Theory]
    [InlineData(420, 900)]
    [InlineData(700, 900)]
    [InlineData(700, 60)]   // under the edge of a low window
    public void ShowingThemAllScrollsInTheSameRoom(double width, double height) => ui.Run(() =>
    {
        var list = List(300, few: 8);
        var view = new StatListView { DataContext = list };
        var window = new Window { Width = width, Height = height, Content = new ScrollViewer { Content = new StackPanel { Children = { view } } } };
        window.Show();
        try
        {
            window.UpdateLayout();
            var before = view.Bounds.Height;
            Assert.True(before > 8 * 37);

            list.ToggleCommand.Execute(null);
            window.UpdateLayout();
            var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().First();
            Assert.Equal(8 * 37, scroll.Bounds.Height, 1);
            Assert.Equal(before, view.Bounds.Height, 1);
            Assert.True(scroll.Extent.Height > 300 * 30, $"only {scroll.Extent.Height} px of lines");
            Assert.InRange(view.GetVisualDescendants().OfType<GamePictureView>().Count(), 1, 30);

            scroll.Offset = new Avalonia.Vector(0, 5000);
            list.ToggleCommand.Execute(null);
            window.UpdateLayout();
            Assert.Equal(before, view.Bounds.Height, 1);
            Assert.Equal(0, scroll.Offset.Y);
        }
        finally { window.Close(); }
    });

    private static PlayerStats With(params (string Id, long Count)[] custom) => new(0, 0, 0, 0, 0)
    { Custom = custom.Select(c => new StatEntry(c.Id, c.Count)).ToList() };

    [Fact]
    public void WaysOfTravelAreGroupedAndFallingIsNotOne()
    {
        var ways = PlayerFigures.WaysOfTravel(With(("minecraft:walk_one_cm", 300), ("minecraft:sprint_one_cm", 500),
            ("minecraft:boat_one_cm", 600), ("minecraft:fall_one_cm", 9000), ("minecraft:strider_one_cm", 5), ("minecraft:jump", 7)));

        Assert.Equal([800, 600, 5], ways.Select(w => w.Centimetres));
        // One the app has no name for still counts, under the game's.
        Assert.Null(ways[2].Label);
        Assert.Equal("Strider", PlayerFigures.StatName(null, ways[2].Id));
        Assert.Equal(("minecraft:strider", GameThing.Mob), (ways[2].IconId, ways[2].IconIs));
    }

    [Fact]
    public void AnOreCountsTheSameInStoneAndInDeepslate()
    {
        var stats = new PlayerStats(0, 0, 0, 0, 0)
        {
            Mined = [new("minecraft:stone", 900), new("minecraft:deepslate_diamond_ore", 54), new("minecraft:iron_ore", 60),
                new("minecraft:diamond_ore", 20)]
        };

        Assert.Equal([new StatEntry("minecraft:diamond_ore", 74), new StatEntry("minecraft:iron_ore", 60)],
            PlayerFigures.OresIn(stats));
    }

    /// <summary>What they have never done is left out, and what the profile says in another place too.</summary>
    [Fact]
    public void TheCuriositiesAreTheRest()
    {
        var rows = PlayerFigures.Curiosities(With(("minecraft:deaths", 4), ("minecraft:walk_one_cm", 900),
            ("minecraft:jump", 7), ("minecraft:fall_one_cm", 900), ("minecraft:bell_ring", 2)), null);

        Assert.Equal(["Bell ring", "Fall"], rows.Skip(1).Select(r => r.Label));
    }

    /// <summary>Damage is kept in tenths of a point, and a heart is two points.</summary>
    [Fact]
    public void TwentyOfDamageAreOneHeart() => Assert.Equal("3", PlayerFigures.Hearts(60));

    [Fact]
    public void TheActivityIsPutUnderTheVisitItBelongsTo()
    {
        var start = DateTime.UtcNow.AddDays(-3);
        StoredEvent E(double hours, PlayerEventKind kind, string? text = null) => new(start.AddHours(hours), kind, text);
        var activity = new PlayerActivityViewModel();
        activity.Show(PlayerVisits.From([E(0, PlayerEventKind.Join), E(1, PlayerEventKind.Death, "fell"), E(2, PlayerEventKind.Leave),
            E(30, PlayerEventKind.Join), E(31, PlayerEventKind.Leave)], null, DateTime.UtcNow), "");

        Assert.Equal(["PlayerVisitRowViewModel", "Leave", "Join", "PlayerVisitRowViewModel", "Leave", "Death", "Join"],
            activity.Rows.Select(r => r is PlayerEventRowViewModel e ? e.Kind.ToString() : r.GetType().Name));

        activity.ShowDeathsCommand.Execute(null);   // and a visit without any is not named
        Assert.Equal(2, activity.Rows.Count);
        activity.ShowChatCommand.Execute(null);
        Assert.True(activity.IsEmpty);
    }

    [Fact]
    public void AVeryLongHistoryComesInPages()
    {
        var start = DateTime.UtcNow.AddHours(-10);
        var activity = new PlayerActivityViewModel();
        activity.Show(PlayerVisits.From(Enumerable.Range(0, 250).Select(i => new StoredEvent(start.AddSeconds(i),
            i == 0 ? PlayerEventKind.Join : PlayerEventKind.Chat, "x")), null, DateTime.UtcNow), "");

        Assert.Equal((101, true), (activity.Rows.Count, activity.HasMore));
        activity.ShowMoreCommand.Execute(null);
        activity.ShowMoreCommand.Execute(null);
        Assert.Equal((251, false), (activity.Rows.Count, activity.HasMore));
    }
}
