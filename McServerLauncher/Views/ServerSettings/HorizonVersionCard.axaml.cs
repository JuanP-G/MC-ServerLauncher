using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using McServerLauncher.Localization;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views.ServerSettings;

/// <summary>
/// The Horizon build of a server: moves it to the newest one, and back to the one it had.
/// </summary>
/// <remarks>
/// The new build is downloaded and prepared before anything of the server is touched, and the world is
/// copied before either move. The server cannot start meanwhile
/// (<see cref="ServerViewModel.IsConverting"/>), and the newest build is only asked for when the card is
/// first shown.
/// </remarks>
public partial class HorizonVersionCard : UserControl
{
    private readonly ServerSettingsDraft _draft;
    private readonly ServerViewModel _server;
    private readonly HorizonUpdate _update = new();
    private readonly LogBatcher _log;

    /// <summary>The newest build there is, or null until it is known.</summary>
    private string? _latest;

    private bool _asked;

    // Parameterless constructor for the Avalonia XAML loader / designer only.
    public HorizonVersionCard()
        : this(new ServerSettingsDraft(new Models.ServerConfig()), new ServerViewModel(new Models.ServerConfig())) { }

    public HorizonVersionCard(ServerSettingsDraft draft, ServerViewModel server)
    {
        InitializeComponent();
        _draft = draft;
        _server = server;
        _log = new LogBatcher(ProgressLog);
        draft.Changed += Refresh;
        Refresh();
    }

    /// <summary>Raised once the server uses another build: the live config and server.toml changed.</summary>
    public event Action? Switched;

    /// <summary>Raised with a build this server no longer uses, so it can be deleted if no other does.</summary>
    public event Action<string>? BuildDropped;

    /// <summary>True while a build is being downloaded, prepared or switched to.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Asks for the newest build. Replaced in tests, which have no network.</summary>
    internal Func<Task<string>> Latest { get; set; } =
        async () => (await new HorizonReleases().GetLatestAsync()).Tag;

    public void ShowError(string? message)
    {
        Error.Text = message;
        Error.IsVisible = message is not null;
    }

    /// <summary>Puts what the config and the known newest build say on the card.</summary>
    public void Refresh()
    {
        var config = _draft.Live;
        InstalledText.Text = Localizer.Format("HorizonUpdate_InstalledFmt",
            HorizonUpdate.Display(config.ModLoaderVersion));

        var newer = _latest is not null && HorizonUpdate.IsNewer(_latest, config.ModLoaderVersion);
        if (_latest is not null)
            AvailableText.Text = newer
                ? Localizer.Format("HorizonUpdate_AvailableFmt", HorizonUpdate.Display(_latest))
                : Localizer.Get("HorizonUpdate_UpToDate");

        var back = _update.CanGoBack(config);
        PreviousCard.IsVisible = back;
        if (back)
            PreviousText.Text = Localizer.Format("HorizonUpdate_PreviousFmt",
                HorizonUpdate.Display(config.PreviousModLoaderVersion));

        var free = !_draft.IsDirty && !IsBusy && !ServerIsUp;
        UpdateButton.IsEnabled = free && newer;
        BackButton.IsEnabled = free;
        NeedsSaveNote.IsVisible = _draft.IsDirty && !IsBusy;
    }

    private bool ServerIsUp => _server.IsRunning || _server.IsPreparing;

    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _log.Start();
        Refresh();
        if (_asked) return;
        _asked = true;
        await CheckAsync();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _log.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Looks up the newest build and says whether there is one to move to.</summary>
    internal async Task CheckAsync()
    {
        AvailableText.Text = Localizer.Get("HorizonUpdate_Checking");
        try
        {
            _latest = await Latest();
        }
        catch (Exception ex)
        {
            AvailableText.Text = ErrorMessages.Describe(ex);
        }
        Refresh();
    }

    private async void Update_Click(object? sender, RoutedEventArgs e) =>
        await RunAsync(HorizonUpdate.BeforeUpdate, async () =>
        {
            var build = await new HorizonSetup().EnsureReadyAsync(new Progress<string>(_log.Append));
            _latest = build.Tag;
            return HorizonUpdate.IsNewer(build.Tag, _draft.Live.ModLoaderVersion) ? build.Tag : null;
        });

    private async void Back_Click(object? sender, RoutedEventArgs e) =>
        await RunAsync(HorizonUpdate.BeforeGoingBack,
            () => Task.FromResult<string?>(_draft.Live.PreviousModLoaderVersion));

    /// <summary>
    /// Gets the build to move to from <paramref name="target"/>, copies the world as <paramref name="trigger"/>
    /// and switches.
    /// </summary>
    private async Task RunAsync(string trigger, Func<Task<string?>> target)
    {
        ShowError(null);
        if (ServerIsUp)
        {
            ShowError(Localizer.Get("Loader_StopServerFirst"));
            return;
        }

        _log.Clear();
        SetBusy(true);
        var switched = false;
        string? dropped = null;
        try
        {
            if (await target() is { } tag)
            {
                if (await _server.BackupCoordinator.BackupAsync(trigger) == BackupResult.Busy)
                    throw new UserFacingException(Localizer.Get("Msg_BackupAlreadyRunning"));

                var config = _draft.Live;
                dropped = await Task.Run(() => _update.Switch(config, tag));
                switched = true;
                _log.Append(Localizer.Format("HorizonUpdate_DoneFmt", HorizonUpdate.Display(tag)));
            }
        }
        catch (Exception ex)
        {
            _log.Append(Localizer.Format("Msg_ErrorFmt", ErrorMessages.Describe(ex)));
            ShowError(ErrorMessages.Describe(ex));
        }
        finally
        {
            SetBusy(false);
        }

        if (!switched) return;
        try
        {
            Switched?.Invoke();
            if (dropped is not null) BuildDropped?.Invoke(dropped);
        }
        catch (Exception ex)
        {
            ShowError(Localizer.Format("Msg_ConfigSaveError", ErrorMessages.Describe(ex)));
        }
    }

    private void SetBusy(bool busy)
    {
        IsBusy = busy;
        _server.IsConverting = busy;
        ProgressBox.IsVisible = true;
        Spinner.IsIndeterminate = busy;
        Spinner.IsVisible = busy;
        Refresh();
    }
}
