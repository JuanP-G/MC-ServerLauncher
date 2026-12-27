using System.IO;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.Views;

/// <summary>
/// Where a single-player world is chosen: from the ones this computer's Minecraft has, or from a folder
/// or a <c>.zip</c> somewhere else.
/// </summary>
/// <remarks>
/// It only reads. A world that cannot be used is still listed, with the reason: somebody looking for it
/// would otherwise think the app had not found it.
/// </remarks>
public partial class WorldPickerView : UserControl
{
    /// <summary>The picture is 64 pixels wide in the file, so this is as large as it stays sharp.</summary>
    private const int PictureWidth = 256;

    private const double CardWidth = 232;

    private IReadOnlyList<SinglePlayerWorld> _worlds = Array.Empty<SinglePlayerWorld>();
    private bool _asCards;
    private int _reading;

    public WorldPickerView()
    {
        InitializeComponent();
        ShowLook();
    }

    /// <summary>A world that can be used was chosen.</summary>
    public event Action<SinglePlayerWorld>? Chosen;

    /// <summary>Raised when the person changes between rows and cards, to remember it.</summary>
    public event Action<bool>? LookChanged;

    /// <summary>
    /// The folder with the worlds; null looks nowhere. Never the real one by default: a test or a
    /// recording that opens this would otherwise show the worlds of whoever runs it.
    /// </summary>
    internal string? SavesFolder { get; set; }

    /// <summary>Whether the worlds are shown as cards instead of rows.</summary>
    internal bool AsCards
    {
        get => _asCards;
        set
        {
            _asCards = value;
            ShowLook();
        }
    }

    /// <summary>
    /// Looks at the folder again. Every time the step is shown, since a world may have been closed in the
    /// game, or played, in between.
    /// </summary>
    internal async Task RefreshAsync()
    {
        if (SavesFolder is not { } folder)
        {
            Show(Array.Empty<SinglePlayerWorld>());
            return;
        }

        var turn = ++_reading;
        if (_worlds.Count == 0) Say(Localizer.Get("World_Looking"), busy: true);
        try
        {
            // Off the UI thread: the size of a world is the sum of its files, which can be thousands.
            var found = await Task.Run(() => SinglePlayerWorldReader.List(folder));
            if (turn != _reading) return;
            Show(found);
        }
        catch (Exception ex)
        {
            if (turn != _reading) return;
            Show(Array.Empty<SinglePlayerWorld>());
            Fail(ex);
        }
    }

    /// <summary>Reads a folder or a <c>.zip</c> from somewhere else and chooses it, or says why it cannot be.</summary>
    internal async Task OpenAsync(string path)
    {
        var turn = ++_reading;
        IsEnabled = false;
        Say(Localizer.Get("World_Reading"), busy: true);
        try
        {
            var world = await Task.Run(() => SinglePlayerWorldReader.Read(path));
            if (turn != _reading) return;
            Say(EmptyText, busy: false);
            if (world.ProblemText is { } problem) Fail(problem);
            else Chosen?.Invoke(world);
        }
        catch (Exception ex)
        {
            if (turn != _reading) return;
            Say(EmptyText, busy: false);
            Fail(ex);
        }
        finally
        {
            IsEnabled = true;
        }
    }

    // ---------------------------------------------------------------- drawing

    private string? EmptyText => _worlds.Count == 0 ? Localizer.Get("World_NoneFound") : null;

    private void Show(IReadOnlyList<SinglePlayerWorld> worlds)
    {
        _worlds = worlds;
        Say(EmptyText, busy: false);
        Rows.Children.Clear();
        Cards.Children.Clear();
        foreach (var world in worlds)
        {
            var picture = Picture(world);
            Rows.Children.Add(Row(world, picture));
            Cards.Children.Add(Card(world, picture));
        }
    }

    private Button Row(SinglePlayerWorld world, Bitmap? picture)
    {
        var frame = Frame(picture, 56);
        frame.Width = 56;
        frame.CornerRadius = new CornerRadius(6);
        frame.Margin = new Thickness(0, 0, 12, 0);

        // Looks like the button of the other lists, but the whole row is the one that is pressed.
        var choose = new Border
        {
            IsVisible = world.Problem == WorldProblem.None,
            Child = new TextBlock { Text = Localizer.Get("World_Choose") },
        };
        choose.Classes.Add("choose");

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var text = Text(world);
        text.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(text, 1);
        Grid.SetColumn(choose, 2);
        grid.Children.Add(frame);
        grid.Children.Add(text);
        grid.Children.Add(choose);
        return Pressable(world, grid, new Thickness(12));
    }

    private Button Card(SinglePlayerWorld world, Bitmap? picture)
    {
        var frame = Frame(picture, 116);
        frame.CornerRadius = new CornerRadius(9, 9, 0, 0);
        var text = Text(world);
        text.Margin = new Thickness(12);
        var button = Pressable(world, new StackPanel { Children = { frame, text } }, new Thickness(0));
        button.Width = CardWidth;
        return button;
    }

    private Button Pressable(SinglePlayerWorld world, Control content, Thickness padding)
    {
        var button = new Button
        {
            Content = content,
            Padding = padding,
            IsEnabled = world.Problem == WorldProblem.None,
            Tag = world,
        };
        button.Classes.Add("world");
        AutomationProperties.SetName(button, WorldText.Title(world) + ", " + WorldText.Facts(world));
        button.Click += (_, _) => Chosen?.Invoke(world);
        return button;
    }

    private Border Frame(Bitmap? picture, double height)
    {
        var frame = new Border
        {
            Height = height,
            ClipToBounds = true,
            Background = Brush("SurfaceChip"),
        };
        if (picture is not null)
            frame.Child = new Image { Source = picture, Stretch = Stretch.UniformToFill };
        return frame;
    }

    private StackPanel Text(SinglePlayerWorld world)
    {
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(new TextBlock
        {
            Text = WorldText.Title(world),
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(new TextBlock
        {
            Text = WorldText.Facts(world),
            FontSize = 12,
            Opacity = 0.75,
            TextWrapping = TextWrapping.Wrap,
        });
        var note = world.ProblemText
            ?? (world.Loader is { } loader ? Localizer.Format("World_LoaderFmt", ServerTypeCatalog.For(loader).DisplayName) : null);
        if (note is not null)
            panel.Children.Add(new TextBlock
            {
                Text = note,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush(world.Problem == WorldProblem.None ? "SemanticInfo" : "SemanticWarn"),
            });
        return panel;
    }

    /// <summary>The picture the game took, or null when there is none or the file is not one.</summary>
    internal static Bitmap? Picture(SinglePlayerWorld world)
    {
        if (world.Picture is not { } bytes) return null;
        try
        {
            using var stream = new MemoryStream(bytes);
            return Bitmap.DecodeToWidth(stream, PictureWidth, BitmapInterpolationMode.None);
        }
        catch (Exception ex)
        {
            Safe.Note("Worlds", "the picture of a world could not be drawn", ex);
            return null;
        }
    }

    private IBrush Brush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var found) && found is IBrush brush ? brush : Brushes.Transparent;

    private void Say(string? text, bool busy)
    {
        ErrorText.IsVisible = false;
        StatusText.Text = text;
        StatusText.IsVisible = text is not null;
        Busy.IsVisible = busy;
        Busy.IsIndeterminate = busy;
    }

    private void Fail(Exception ex) => Fail(ErrorMessages.Describe(ex));

    private void Fail(string text)
    {
        ErrorText.Text = text;
        ErrorText.IsVisible = true;
    }

    // ---------------------------------------------------------------- buttons

    private void ShowLook()
    {
        ListButton.IsChecked = !_asCards;
        CardsButton.IsChecked = _asCards;
        Rows.IsVisible = !_asCards;
        Cards.IsVisible = _asCards;
    }

    private void ListButton_Click(object? sender, RoutedEventArgs e) => ChooseLook(cards: false);
    private void CardsButton_Click(object? sender, RoutedEventArgs e) => ChooseLook(cards: true);

    private void ChooseLook(bool cards)
    {
        var changed = cards != _asCards;
        AsCards = cards;   // also puts back the button pressed twice, which would have come out
        if (changed) LookChanged?.Invoke(cards);
    }

    private void Refresh_Click(object? sender, RoutedEventArgs e) => _ = RefreshAsync();

    private async void Folder_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Localizer.Get("World_PickFolderTitle"),
            AllowMultiple = false
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { Length: > 0 } path) await OpenAsync(path);
    }

    private async void Zip_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Localizer.Get("World_PickZipTitle"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Localizer.Get("World_ZipFiles")) { Patterns = ["*.zip"] }]
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { Length: > 0 } path) await OpenAsync(path);
    }
}
