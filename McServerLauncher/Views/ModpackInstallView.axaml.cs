using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.Views;

/// <summary>
/// Adds a modpack to a server that already exists: chooses one that fits it, says what it would
/// change, and writes it.
/// </summary>
public partial class ModpackInstallView : UserControl
{
    private PackChoice? _choice;
    private PackIntoServer.Prepared? _prepared;
    private CancellationTokenSource? _work;

    /// <summary>
    /// Whether a pack is being downloaded or written. A second click, or starting over, would
    /// clear the staging folder under the first.
    /// </summary>
    private bool _busy;
    private PackTarget? _target;
    private string _folder = string.Empty;
    private Func<bool> _isRunning = () => false;

    public ModpackInstallView()
    {
        InitializeComponent();
        Picker.Chosen += OnChosen;
    }

    /// <summary>What does the writing. A test puts its own here.</summary>
    internal PackIntoServer Installer { get; set; } = new();

    /// <summary>The picker, whose catalogue a test replaces.</summary>
    internal ModpackPickerView PickerView => Picker;

    /// <summary>A pack was added: its name and version, for the server to remember.</summary>
    public event Action<string, string>? Added;

    /// <summary>The person is done and wants the store back.</summary>
    public event Action? Closed;

    /// <summary>Points the view at a server and starts over at the list of packs.</summary>
    /// <param name="target">Its loader and game version.</param>
    /// <param name="folder">Its folder.</param>
    /// <param name="isRunning">Whether it is on now; a running server holds its files open.</param>
    public void Begin(PackTarget target, string folder, Func<bool> isRunning)
    {
        // Coming back while a pack is still being added: it carries on where it was.
        if (_busy) return;

        var changed = _target != target;
        _target = target;
        _folder = folder;
        _isRunning = isRunning;
        Picker.Target = target;
        Reset();
        if (changed) Picker.Restart();
        else Picker.Start();
    }

    /// <summary>Drops a pack that was being reviewed, so nothing is left in the server folder. Does nothing while one is being added.</summary>
    public void Abandon() => Reset();

    private void Reset()
    {
        if (_busy) return;

        _work?.Cancel();
        _prepared?.Dispose();
        _prepared = null;
        _choice = null;
        Show(Picker);
    }

    private void Show(Control step)
    {
        foreach (var c in new Control[] { Picker, ReviewStep, WorkingStep, ConflictStep, DoneStep })
            c.IsVisible = ReferenceEquals(c, step);
    }

    // ---------------------------------------------------------------- reviewing

    private void OnChosen(PackChoice choice)
    {
        _choice = choice;
        var index = choice.Pack.Index;
        PackName.Text = choice.Hit?.Title ?? index.Name;
        PackFacts.Text = (choice.Version is { } v ? v.Number + " · " : string.Empty) +
                         Localizer.Format("Pack_FactsFmt", index.GameVersion, index.Type);
        Intro.Text = Localizer.Format("PackAdd_IntroFmt", PackName.Text);

        var preview = choice.Pack.Preview;
        UnknownText.IsVisible = preview.UnknownMods > 0;
        UnknownText.Text = Localizer.Format("Pack_UnknownModsFmt", preview.UnknownMods);
        MissingText.IsVisible = preview.Missing.Count > 0;
        MissingText.Text = Localizer.Format("PackAdd_MissingFmt", preview.Missing.Count);
        ErrorText.IsVisible = false;
        RunningText.IsVisible = false;
        Show(ReviewStep);
    }

    private void Change_Click(object? sender, RoutedEventArgs e)
    {
        _choice = null;
        Show(Picker);
    }

    // ---------------------------------------------------------------- installing

    private async void Install_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy || _choice is null || _target is null) return;
        if (_isRunning())
        {
            RunningText.IsVisible = true;
            return;
        }

        RunningText.IsVisible = false;
        ErrorText.IsVisible = false;
        LogText.Text = string.Empty;
        Show(WorkingStep);

        _work?.Cancel();
        var source = _work = new CancellationTokenSource();
        _busy = true;
        try
        {
            var log = new Progress<string>(line => LogText.Text = line);
            var pack = _choice.Pack;
            _prepared = await Installer.PrepareAsync(_folder, _target.Type, pack.Path, pack.Index, log, source.Token);
            if (_prepared.HasConflicts) ShowConflicts(_prepared);
            else await ApplyAsync();
        }
        catch (OperationCanceledException)
        {
            // The person left.
        }
        catch (Exception ex)
        {
            _prepared?.Dispose();
            _prepared = null;
            ErrorText.Text = ErrorMessages.Describe(ex);
            ErrorText.IsVisible = true;
            Show(ReviewStep);
        }
        finally
        {
            _busy = false;
        }
    }

    private void ShowConflicts(PackIntoServer.Prepared prepared)
    {
        ConflictMods.IsVisible = prepared.ReplacedMods.Count > 0;
        ConflictMods.Text = Localizer.Format("PackAdd_ReplacedModsFmt", prepared.ReplacedMods.Count);
        ConflictFiles.IsVisible = prepared.ReplacedFiles.Count > 0;
        ConflictFiles.Text = Localizer.Format("PackAdd_ReplacedFilesFmt", prepared.ReplacedFiles.Count);
        ConflictWorld.IsVisible = prepared.SkipsWorld;

        var names = prepared.ReplacedMods.Concat(prepared.ReplacedFiles).ToList();
        ConflictList.IsVisible = names.Count > 0;
        ConflictList.IsExpanded = false;
        ConflictListText.Text = string.Join(Environment.NewLine, names);
        ConflictError.IsVisible = false;
        Show(ConflictStep);
    }

    private async void Anyway_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy || _prepared is null) return;
        if (_isRunning())
        {
            ConflictError.Text = Localizer.Get("PackAdd_Running");
            ConflictError.IsVisible = true;
            return;
        }

        _busy = true;
        try
        {
            await ApplyAsync();
        }
        catch (Exception ex)
        {
            ConflictError.Text = ErrorMessages.Describe(ex);
            ConflictError.IsVisible = true;
        }
        finally
        {
            _busy = false;
        }
    }

    private void CancelConflict_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;

        _prepared?.Dispose();
        _prepared = null;
        Show(ReviewStep);
    }

    /// <summary>Writes the prepared pack, remembers it and says so.</summary>
    private async Task ApplyAsync()
    {
        var prepared = _prepared!;
        var choice = _choice!;
        await Task.Run(() => Installer.Apply(prepared));

        var kept = prepared.KeptMods;
        var name = choice.Hit?.Title ?? choice.Pack.Index.Name;
        var version = choice.Version?.Number ?? choice.Pack.Index.VersionId;
        prepared.Dispose();
        _prepared = null;
        DeleteDownloaded(choice.Pack.Path);

        DoneText.Text = Localizer.Format("PackAdd_DoneFmt", name, kept);
        Show(DoneStep);
        Added?.Invoke(name, version);
    }

    /// <summary>A pack the app downloaded is not needed once it is in the server; one the person opened is theirs.</summary>
    private static void DeleteDownloaded(string path)
    {
        try
        {
            var temp = Path.GetFullPath(ModpackPickerView.TempFolder) + Path.DirectorySeparatorChar;
            if (Path.GetFullPath(path).StartsWith(temp, StringComparison.OrdinalIgnoreCase)) File.Delete(path);
        }
        catch (IOException ex)
        {
            CrashLog.Write("modpack", ex);
        }
    }

    private void Close_Click(object? sender, RoutedEventArgs e)
    {
        Reset();
        Closed?.Invoke();
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        if (!_busy)
        {
            _work?.Cancel();
            _prepared?.Dispose();
            _prepared = null;
        }

        base.OnDetachedFromVisualTree(e);
    }
}
