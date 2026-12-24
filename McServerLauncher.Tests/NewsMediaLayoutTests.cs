using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Controls;
using McServerLauncher.Imaging;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views;

namespace McServerLauncher.Tests;

/// <summary>How the pictures of a note are laid out: what the file asks for and what the panels do with it.</summary>
[Collection("avalonia")]
public class NewsMediaLayoutTests(AvaloniaFixture ui)
{
    private static ReleaseNote Note(string extra)
    {
        var json = """
            {"schema":1,"version":"9.9.9","date":"2026-01-01","notes":[{
              "id":"a","kind":"feature","areas":["mods"],
              "title":{"es":"t","en":"t"},"summary":{"es":"resumen","en":"summary"},
              "sections":[{"heading":{"es":"h1","en":"h1"},"body":{"es":"b1","en":"b1"}},
                          {"heading":{"es":"h2","en":"h2"},"body":{"es":"b2","en":"b2"}}],
              "media":[{"type":"image","file":"a.png","caption":{"es":"a","en":"a"}},
                       {"type":"compare","file":"c.png","after":"d.png","caption":{"es":"c","en":"c"}},
                       {"type":"image","file":"b.png","caption":{"es":"b","en":"b"}}]
              EXTRA}]}
            """.Replace("EXTRA", extra);
        return ReleaseNotesParser.Parse(Encoding.UTF8.GetBytes(json)).Notes[0];
    }

    private static NewsNoteViewModel View(string extra) =>
        new(new NoteFit(Note(extra), []), new Version(9, 9, 9), false, _ => { });

    [Theory]
    [InlineData("", ReleaseMediaLayout.Gallery)]
    [InlineData(",\"mediaLayout\":\"gallery\"", ReleaseMediaLayout.Gallery)]
    [InlineData(",\"mediaLayout\":\"showcase\"", ReleaseMediaLayout.Showcase)]
    [InlineData(",\"mediaLayout\":\"side\"", ReleaseMediaLayout.Side)]
    public void TheNoteSaysHowItsPicturesGo(string extra, ReleaseMediaLayout expected) =>
        Assert.Equal(expected, Note(extra).MediaLayout);

    [Fact]
    public void ALayoutThatDoesNotExistIsRefused() =>
        Assert.Contains("mediaLayout",
            Assert.Throws<InvalidDataException>(() => Note(",\"mediaLayout\":\"mosaic\"")).Message);

    [Fact]
    public void SideBySidePairsTextsWithPicturesAndLeavesTheComparisonForTheGallery()
    {
        var vm = View(",\"mediaLayout\":\"side\"");

        Assert.Equal(["a", "b"], vm.SideRows.Select(r => r.Media.Caption));
        Assert.Equal([false, true], vm.SideRows.Select(r => r.PictureLeft));
        Assert.False(vm.ShowSummary);
        // The summary and the first section went beside a picture; the second one stays as it was.
        Assert.Equal(["h2"], vm.PlainSections.Select(s => s.Heading));
        Assert.Equal(["c"], vm.GalleryMedia.Select(m => m.Caption));
    }

    [Fact]
    public void WithThumbnailsOneIsShownAndCanBeChanged()
    {
        var vm = View(",\"mediaLayout\":\"showcase\"");

        Assert.True(vm.IsShowcase);
        Assert.Empty(vm.GalleryMedia);
        Assert.Same(vm.Media[0], vm.ShownMedia);

        vm.ShowCommand.Execute(vm.Media[2]);

        Assert.Same(vm.Media[2], vm.ShownMedia);
        Assert.Equal([false, false, true], vm.Media.Select(m => m.IsShown));
    }

    [Fact]
    public void APictureIsEnlargedInsideTheScreenAndEscClosesIt() => ui.Run(() =>
    {
        var view = new NewsView();
        AvaloniaFixture.WithoutIcons(view);
        var window = new Window { Content = view };
        window.Show();
        var lightbox = view.FindControl<NewsLightbox>("Lightbox")!;
        var media = View("").Media[0];

        lightbox.Open(media, view);
        Assert.True(lightbox.IsVisible);
        Assert.Same(media, lightbox.DataContext);

        lightbox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        Assert.False(lightbox.IsVisible);
        window.Close();
    });

    [Fact]
    public void TheFirstPictureEnlargedTakesTheKeyboard() => ui.Run(() =>
    {
        var view = new NewsView();
        AvaloniaFixture.WithoutIcons(view);
        var from = new Button();
        var window = new Window { Content = new Panel { Children = { view, from } } };
        window.Show();
        from.Focus();
        var lightbox = view.FindControl<NewsLightbox>("Lightbox")!;

        lightbox.Open(View("").Media[0], from);

        // Or Esc would go to the button underneath, and the picture would stay.
        Assert.True(lightbox.IsKeyboardFocusWithin);
        lightbox.Close();
        Assert.True(from.IsFocused);
        window.Close();
    });

    [Fact]
    public void LeavingTheSectionClosesTheEnlargedPicture() => ui.Run(() =>
    {
        var state = Path.Combine(Path.GetTempPath(), "mcl-newsmedia-" + Guid.NewGuid().ToString("N") + ".json");
        var news = new NewsViewModel(new AppSettings { LastVersionSeen = "1.22.0" }, new NewsState(state),
            new RelayCommand(() => { }), () => { }, () => { }, current: new Version(1, 22, 0));
        var view = new NewsView();
        AvaloniaFixture.WithoutIcons(view);
        view.DataContext = news;
        var window = new Window { Content = view };
        window.Show();
        var lightbox = view.FindControl<NewsLightbox>("Lightbox")!;
        lightbox.Open(View("").Media[0], view);
        Assert.True(lightbox.IsVisible);

        news.Closed();   // what the window calls when another section is chosen

        Assert.False(lightbox.IsVisible);
        window.Close();
        File.Delete(state);
    });

    [Theory]
    [InlineData(800, 400, 800)]     // fits: its own width and not one more
    [InlineData(1000, 840, 500)]    // too tall at its width: as wide as 420 of height leaves it
    [InlineData(0, 0, double.PositiveInfinity)]
    public void APictureIsNeverDrawnLargerThanItWasMade(double width, double height, double expected) =>
        Assert.Equal(expected, PictureFit.MaxWidth(new Size(width, height)));

    private sealed record Item(bool FullRow, double Width = 1000, double Height = 500) : IGalleryItem
    {
        public Size PictureSize => new(Width, Height);
    }

    [Fact]
    public void TwoPicturesShareTheirHeightWhenTheyFit() => ui.Run(() =>
    {
        var panel = Gallery(new Item(false, 1100, 760), new Item(false, 780, 300));

        Lay(panel, 1500);

        var (first, second) = (panel.Children[0].Bounds, panel.Children[1].Bounds);
        // Both at 300, the height of the shorter one, so neither is blown up.
        Assert.InRange(first.Width, 300 * 1100 / 760.0 + 1, 300 * 1100 / 760.0 + 3); // layout rounds to whole pixels
        Assert.InRange(second.Width, 781, 783);
        Assert.InRange(second.X, first.Width + 11, first.Width + 13);
    });

    [Fact]
    public void TheyAreStackedWhenOneWouldBeTooSmall() => ui.Run(() =>
    {
        var panel = Gallery(new Item(false, 1100, 760), new Item(false, 780, 300));

        Lay(panel, 620);

        Assert.All(panel.Children, c => Assert.Equal(620, c.Bounds.Width));
    });

    [Fact]
    public void AComparisonAmongPicturesTakesAWholeRowInTheList() => ui.Run(() =>
    {
        // Through an ItemsControl, as on screen: the panel's children are presenters.
        var list = new ItemsControl
        {
            ItemsSource = new[] { new Item(false), new Item(true), new Item(false) },
            ItemsPanel = new FuncTemplate<Panel?>(() => new GalleryPanel()),
            ItemTemplate = new FuncDataTemplate<Item>((_, _) => new Border { Height = 50 }),
        };
        var window = new Window { Content = list, Width = 900, Height = 600 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var cells = list.GetVisualDescendants().OfType<GalleryPanel>().Single().Children;
        Assert.All(cells, c => Assert.Equal(list.Bounds.Width, c.Bounds.Width));
        Assert.Equal([0, 62, 124], cells.Select(c => c.Bounds.Y));
        window.Close();
    });

    private static GalleryPanel Gallery(params Item[] items)
    {
        var panel = new GalleryPanel();
        foreach (var item in items) panel.Children.Add(new Border { Height = 50, DataContext = item });
        return panel;
    }

    [Theory]
    [InlineData(820, false, 0, 420)]
    [InlineData(820, true, 420, 0)]
    public void SideBySideTheSidesSwap(double width, bool pictureLeft, double textX, double pictureX) => ui.Run(() =>
    {
        var panel = Side(pictureLeft);

        Lay(panel, width);

        Assert.Equal(textX, panel.Children[0].Bounds.X);
        Assert.Equal(pictureX, panel.Children[1].Bounds.X);
    });

    [Fact]
    public void InANarrowArticleThePictureGoesUnderTheText() => ui.Run(() =>
    {
        var panel = Side(pictureLeft: true);

        Lay(panel, 500);

        Assert.Equal(0, panel.Children[1].Bounds.X);
        Assert.True(panel.Children[1].Bounds.Y >= panel.Children[0].Bounds.Bottom);
    });

    private static SidePanel Side(bool pictureLeft)
    {
        var panel = new SidePanel { PictureLeft = pictureLeft };
        panel.Children.Add(new Border { Height = 40 });
        panel.Children.Add(new Border { Height = 200 });
        return panel;
    }

    private static void Lay(Control control, double width)
    {
        control.Measure(new Size(width, double.PositiveInfinity));
        control.Arrange(new Rect(0, 0, width, control.DesiredSize.Height));
    }
}
