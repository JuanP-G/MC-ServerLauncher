using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using McServerLauncher.Imaging;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.Views;

/// <summary>A modpack the person has picked, read and ready to be made into a server.</summary>
/// <param name="Hit">What the search found; null for a file the person opened.</param>
/// <param name="Versions">The versions on offer, newest release first; empty for an opened file.</param>
/// <param name="Version">The one that was downloaded; null for an opened file.</param>
/// <param name="Pack">The file, as read.</param>
public sealed record PackChoice(
    ModpackHit? Hit, IReadOnlyList<ModpackVersion> Versions, ModpackVersion? Version, ModpackCatalog.LoadedPack Pack);

/// <summary>
/// Where a modpack is chosen: searched on Modrinth, or a <c>.mrpack</c> the person already has.
/// </summary>
public partial class ModpackPickerView : UserControl
{
    private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(400);

    private CancellationTokenSource? _search;
    private CancellationTokenSource? _load;
    private bool _started;

    public ModpackPickerView()
    {
        InitializeComponent();
        SearchBox.TextChanged += (_, _) => _ = SearchAfterPauseAsync();
    }

    /// <summary>Where the packs come from. A test puts its own here.</summary>
    internal ModpackCatalog Catalog { get; set; } = new();

    /// <summary>
    /// The server the pack is for, when one exists already: only packs for its loader and game version
    /// are offered, and a file of another kind is refused.
    /// </summary>
    internal PackTarget? Target { get; set; }

    /// <summary>Where a downloaded pack is kept until a server has been made from it.</summary>
    internal static string TempFolder => Path.Combine(Path.GetTempPath(), "McServerLauncher-packs");

    /// <summary>A pack was chosen and read.</summary>
    public event Action<PackChoice>? Chosen;

    /// <summary>Shows the popular packs the first time the step is opened.</summary>
    public void Start()
    {
        if (_started) return;
        _started = true;
        _ = SearchAsync(string.Empty);
    }

    /// <summary>Forgets the list and looks again, for when what is wanted has changed.</summary>
    public void Restart()
    {
        _started = false;
        Rows.Children.Clear();
        Start();
    }

    // ---------------------------------------------------------------- searching

    private async Task SearchAfterPauseAsync()
    {
        _search?.Cancel();
        var source = _search = new CancellationTokenSource();
        try
        {
            await Task.Delay(TypingPause, source.Token);
            await SearchAsync(SearchBox.Text ?? string.Empty, source.Token);
        }
        catch (OperationCanceledException)
        {
            // A newer search replaced this one.
        }
    }

    internal async Task SearchAsync(string query, CancellationToken ct = default)
    {
        Say(Localizer.Get("Pack_Searching"), busy: true);
        try
        {
            var hits = await Catalog.SearchAsync(query, Target, ct);
            ct.ThrowIfCancellationRequested();
            Rows.Children.Clear();
            foreach (var hit in hits) Rows.Children.Add(Row(hit));
            Say(hits.Count == 0 ? Localizer.Get("Pack_NoResults") : null, busy: false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Rows.Children.Clear();
            Fail(ex);
        }
    }

    private Control Row(ModpackHit hit)
    {
        var icon = new Border
        {
            Width = 48,
            Height = 48,
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Background = Brush("SurfaceChip"),
            VerticalAlignment = VerticalAlignment.Top,
        };
        _ = FillIconAsync(icon, hit.IconUrl);

        var loaders = string.Join(" · ", hit.Loaders.Select(l => char.ToUpperInvariant(l[0]) + l[1..]));
        var facts = string.IsNullOrEmpty(loaders)
            ? Localizer.Format("Pack_DownloadsFmt", Compact(hit.Downloads))
            : loaders + " · " + Localizer.Format("Pack_DownloadsFmt", Compact(hit.Downloads));

        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = hit.Title, FontSize = 14, FontWeight = FontWeight.SemiBold });
        text.Children.Add(new TextBlock
        {
            Text = hit.Description,
            FontSize = 12,
            Opacity = 0.8,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        text.Children.Add(new TextBlock { Text = facts, FontSize = 11, Opacity = 0.6, Margin = new Thickness(0, 2, 0, 0) });

        var choose = new Button
        {
            Content = Localizer.Get("Pack_Choose"),
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(16, 6),
        };
        choose.Classes.Add("accent");
        choose.Click += (_, _) => _ = ChooseAsync(hit);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        icon.Margin = new Thickness(0, 0, 12, 0);
        Grid.SetColumn(text, 1);
        Grid.SetColumn(choose, 2);
        choose.Margin = new Thickness(12, 0, 0, 0);
        grid.Children.Add(icon);
        grid.Children.Add(text);
        grid.Children.Add(choose);

        return new Border
        {
            Child = grid,
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Background = Brush("SurfaceCard"),
            BorderBrush = Brush("SurfaceEdge"),
        };
    }

    private static async Task FillIconAsync(Border well, string? url)
    {
        if (string.IsNullOrEmpty(url)) return;
        var bitmap = await ImageCache.GetAsync(url);
        if (bitmap is not null) well.Child = new Image { Source = bitmap, Stretch = Stretch.UniformToFill };
    }

    private IBrush Brush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var found) && found is IBrush brush ? brush : Brushes.Transparent;

    private static string Compact(long n) => n switch
    {
        >= 1_000_000 => (n / 1_000_000.0).ToString("0.#", System.Globalization.CultureInfo.CurrentCulture) + " M",
        >= 1_000 => (n / 1_000.0).ToString("0.#", System.Globalization.CultureInfo.CurrentCulture) + " k",
        _ => n.ToString(System.Globalization.CultureInfo.CurrentCulture),
    };

    // ---------------------------------------------------------------- choosing

    /// <summary>Downloads the newest finished version of the pack and reads it.</summary>
    private async Task ChooseAsync(ModpackHit hit)
    {
        _load?.Cancel();
        var source = _load = new CancellationTokenSource();
        Lock(true);
        Say(Localizer.Format("Pack_PreparingFmt", hit.Title), busy: true);
        try
        {
            var versions = await Catalog.VersionsAsync(hit.ProjectId, Target, source.Token);
            if (versions.Count == 0) throw new UserFacingException(Localizer.Get("Pack_NoVersions"));

            var version = versions[0];
            var pack = await Catalog.LoadAsync(version, TempFolder, source.Token);
            Say(null, busy: false);
            Chosen?.Invoke(new PackChoice(hit, versions, version, pack));
        }
        catch (OperationCanceledException)
        {
            // Left the step.
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
        finally
        {
            Lock(false);
        }
    }

    private async void OpenFile_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Localizer.Get("Pack_OpenFile"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Modrinth modpack") { Patterns = ["*.mrpack"] }],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        await OpenAsync(path);
    }

    /// <summary>Reads a pack file the person already has.</summary>
    internal async Task OpenAsync(string path)
    {
        Lock(true);
        Say(Localizer.Get("Pack_Reading"), busy: true);
        try
        {
            var pack = await Catalog.OpenAsync(path);
            if (Target is { } server && !server.Fits(pack.Index))
                throw new UserFacingException(Localizer.Format("Msg_PackDoesNotFitFmt", pack.Index.Name,
                    pack.Index.GameVersion, pack.Index.Type, server.GameVersion, server.Type));
            Say(null, busy: false);
            Chosen?.Invoke(new PackChoice(null, [], null, pack));
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
        finally
        {
            Lock(false);
        }
    }

    // ---------------------------------------------------------------- state

    private void Lock(bool busy)
    {
        Rows.IsEnabled = !busy;
        OpenFileButton.IsEnabled = !busy;
        SearchBox.IsEnabled = !busy;
    }

    private void Say(string? text, bool busy)
    {
        ErrorText.IsVisible = false;
        StatusText.IsVisible = !string.IsNullOrEmpty(text);
        StatusText.Text = text;
        Busy.IsVisible = busy;
        Busy.IsIndeterminate = busy;
    }

    private void Fail(Exception ex)
    {
        Say(null, busy: false);
        ErrorText.Text = ErrorMessages.Describe(ex);
        ErrorText.IsVisible = true;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _search?.Cancel();
        _load?.Cancel();
        base.OnDetachedFromVisualTree(e);
    }
}
