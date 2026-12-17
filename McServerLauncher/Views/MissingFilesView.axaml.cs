using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.Views;

/// <summary>
/// The files a modpack could not ship, brought in one at a time. See <see cref="MissingFilesAssistant"/>
/// for what is taken and what is not.
/// </summary>
public partial class MissingFilesView : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private MissingFilesAssistant? _assistant;
    private bool _checking;

    public MissingFilesView()
    {
        InitializeComponent();
        _timer.Tick += async (_, _) => await CheckAsync();
    }

    /// <summary>The person is done for now (<c>false</c>) or every file is in place (<c>true</c>).</summary>
    public event Action<bool>? Finished;

    /// <summary>Starts watching for these files.</summary>
    /// <param name="serverFolder">The server they are for.</param>
    /// <param name="files">What is missing.</param>
    /// <param name="downloads">The folder to watch; the person's Downloads by default.</param>
    public void Begin(string serverFolder, IReadOnlyList<MissingFile> files, string? downloads = null)
    {
        _assistant = new MissingFilesAssistant(serverFolder, files, downloads);
        Status.Text = string.Empty;
        Intro.Text = Localizer.Format("Files_IntroFmt", _assistant.Downloads);
        Refresh();
        _timer.Start();
    }

    /// <summary>Stops watching. Called when the view is left.</summary>
    public void Stop() => _timer.Stop();

    internal async Task CheckAsync()
    {
        if (_assistant is not { } assistant || _checking) return;
        _checking = true;
        try
        {
            var placed = await Task.Run(assistant.Collect);
            if (placed.Count == 0) return;

            Status.Text = placed.Count == 1
                ? Localizer.Format("Files_PlacedFmt", placed[0].FileName, placed[0].Folder)
                : Localizer.Format("Files_PlacedManyFmt", placed.Count);
            Refresh();
        }
        finally
        {
            _checking = false;
        }
    }

    private void Refresh()
    {
        if (_assistant is not { } assistant) return;

        var done = assistant.Next is null;
        Counter.Text = done
            ? Localizer.Get("Files_AllDone")
            : Localizer.Format("Files_CounterFmt", assistant.Placed + 1, assistant.Total);
        Bar.Value = assistant.Total == 0 ? 1 : (double)assistant.Placed / assistant.Total;

        CurrentBox.IsVisible = !done;
        OpenButton.IsVisible = !done;
        LaterButton.IsVisible = !done;
        DoneButton.IsVisible = done;
        if (done)
        {
            _timer.Stop();
            return;
        }

        var next = assistant.Next!;
        CurrentName.Text = next.FileName;
        CurrentWhere.Text = Localizer.Format("Files_WhereFmt", next.Folder);
        var hasPage = next.Url is not null;
        CurrentHow.Text = Localizer.Get(hasPage ? "Files_How" : "Files_HowNoLink");
        OpenButton.IsEnabled = hasPage;
        OpenButton.Content = Localizer.Get("Files_Open");
    }

    private void Open_Click(object? sender, RoutedEventArgs e)
    {
        // The address was checked when the list was read (a CurseForge page over https); it is
        // checked once more here, since it is the one thing that is handed to the system's browser.
        if (_assistant?.Next?.Url is { } url && MissingList.WebPage(url) is { } page)
            BrowserLauncher.Open(page);
    }

    private void Later_Click(object? sender, RoutedEventArgs e)
    {
        _timer.Stop();
        Finished?.Invoke(false);
    }

    private void Done_Click(object? sender, RoutedEventArgs e) => Finished?.Invoke(true);

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _timer.Stop();
        base.OnDetachedFromVisualTree(e);
    }
}
