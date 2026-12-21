using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.Views;
using McServerLauncher.Views.ServerSettings;

namespace McServerLauncher.ViewModels;

/// <summary>
/// Main ViewModel: manages the server list, the selected server and persistence.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    private readonly ServerStorageService _storage;
    private readonly AppSettingsService _settings;

    /// <summary>
    /// The settings, loaded once at startup and kept in memory: every use used to re-read
    /// and re-deserialize settings.json (and re-decrypt the Playit key). This view model is the
    /// only writer, so the cached instance can't go stale.
    /// </summary>
    private readonly AppSettings _appSettings;

    /// <summary>The main window, used as the owner of modal dialogs.</summary>
    private static Window? Owner => AppWindows.Main;

    public ObservableCollection<ServerViewModel> Servers { get; } = new();

    [ObservableProperty]
    private ServerViewModel? _selectedServer;

    public bool HasSelection => SelectedServer is not null;

    /// <summary>The new server being made or added, kept while it is unfinished; null otherwise.</summary>
    /// <remarks>
    /// Kept even while it is not on screen: opening a server from the list puts the panel away
    /// without throwing it out, and "+ Nuevo" brings it back where it was left. A download that
    /// had already started goes on meanwhile, and the server joins the list when it ends.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCreatingServer), nameof(ShowServerDetail), nameof(ShowEmptyState),
        nameof(HasNewServerDraft), nameof(NewServerTip))]
    private NewServerView? _newServerPanel;

    /// <summary>Whether the new-server panel has the detail area, instead of a server.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCreatingServer), nameof(ShowServerDetail), nameof(ShowEmptyState),
        nameof(HasNewServerDraft), nameof(NewServerTip))]
    private bool _isNewServerOpen;

    /// <summary>The new-server panel is on screen.</summary>
    public bool IsCreatingServer => IsNewServerOpen && NewServerPanel is not null;

    /// <summary>
    /// An unfinished new server is waiting, put away while another server is being looked at.
    /// </summary>
    public bool HasNewServerDraft => NewServerPanel is not null && !IsNewServerOpen;

    public string NewServerTip => Localizer.Get(HasNewServerDraft ? "New_ResumeTip" : "New_Title");

    /// <summary>What was selected when the panel opened, to go back to if it is cancelled.</summary>
    private ServerViewModel? _beforeNewServer;

    /// <summary>The selected server's settings, while they have the detail area; null otherwise.</summary>
    /// <remarks>
    /// Kept while another section of the app is looked at, like the new-server panel: going to the
    /// tunnels and back finds the page where it was left. It goes when another server is picked,
    /// and nothing that would lose an unsaved change is allowed to make it go — see
    /// <see cref="ServerSettingsView.TryLeave"/>.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingServer), nameof(ShowServerDetail))]
    private ServerSettingsView? _serverSettingsPanel;

    /// <summary>The selected server's settings are on screen.</summary>
    public bool IsEditingServer => ServerSettingsPanel is not null;

    /// <summary>The page the settings last showed, to open on next time.</summary>
    private ServerSettingsPage _lastSettingsPage = ServerSettingsPage.Game;

    /// <summary>
    /// The selected server's detail, unless the new-server panel or its settings have the space.
    /// </summary>
    public bool ShowServerDetail => HasSelection && !IsCreatingServer && !IsEditingServer;

    public bool ShowEmptyState => !HasSelection && !IsCreatingServer;

    [ObservableProperty]
    private bool _updateAvailable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateCheckText))]
    private string _updateText = string.Empty;

    [ObservableProperty]
    private bool _isUpdating;

    /// <summary>
    /// True while the update's package is downloading or being checked, the stretch in which it can
    /// still be abandoned. It turns false once the servers start closing for the swap.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelUpdateCommand))]
    private bool _canCancelUpdate;

    private CancellationTokenSource? _updateCancel;

    /// <summary>Abandons the update that is downloading; nothing is installed and the banner comes back.</summary>
    [RelayCommand(CanExecute = nameof(CanCancelUpdate))]
    private void CancelUpdate() => _updateCancel?.Cancel();

    /// <summary>What the About screen says about updates; the banner keeps its own flag.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCheckingUpdates), nameof(IsUpToDate), nameof(UpdateCheckFailed),
        nameof(UpdateCheckText))]
    private UpdateCheckState _updateCheckState = UpdateCheckState.Unknown;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateCheckText))]
    private DateTime? _lastUpdateCheck;

    public bool IsCheckingUpdates => UpdateCheckState == UpdateCheckState.Checking;
    public bool IsUpToDate => UpdateCheckState == UpdateCheckState.UpToDate;
    public bool UpdateCheckFailed => UpdateCheckState == UpdateCheckState.Failed;

    /// <summary>The line under the version in About: what the last look found, and when.</summary>
    public string UpdateCheckText => UpdateCheckState switch
    {
        UpdateCheckState.Checking => Localizer.Get("Upd_Checking"),
        UpdateCheckState.UpToDate => Localizer.Format("Upd_UpToDateFmt", LastCheckClock()),
        UpdateCheckState.Available => UpdateText,
        UpdateCheckState.Failed => Localizer.Get("Upd_Failed"),
        _ => Localizer.Get("Upd_NotChecked"),
    };

    private string LastCheckClock() => LastUpdateCheck?.ToString("t", CultureInfo.CurrentCulture) ?? "";

    /// <summary>The version running, as its release calls it.</summary>
    public string VersionText =>
        Changelog.Format(System.Reflection.Assembly.GetExecutingAssembly().GetName().Version
            ?? new Version(0, 0));

    /// <summary>"Version 1.12.1 · MIT", under the name in About.</summary>
    public string VersionLineText => Localizer.Format("About_VersionFmt", VersionText);

    // ---- Sections ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsServersSection), nameof(IsTunnelsSection), nameof(IsNewsSection),
        nameof(IsSettingsSection), nameof(IsAboutSection), nameof(ShowNewsBand))]
    private AppSection _section = AppSection.Servers;

    public bool IsServersSection => Section == AppSection.Servers;
    public bool IsTunnelsSection => Section == AppSection.Tunnels;
    public bool IsNewsSection => Section == AppSection.News;
    public bool IsSettingsSection => Section == AppSection.Settings;
    public bool IsAboutSection => Section == AppSection.About;

    /// <summary>What the section being left and the one being opened have to know about it.</summary>
    partial void OnSectionChanged(AppSection oldValue, AppSection newValue)
    {
        if (oldValue == AppSection.News) News.Closed();
        if (newValue == AppSection.News)
        {
            News.Opened();
            OnNewsSectionOpened();
        }
    }

    /// <summary>The settings screen, which saves as it goes.</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>The player-history settings changed: every server's recorder follows them now.</summary>
    internal void OnHistorySettingsChanged()
    {
        foreach (var server in Servers) server.History.OnSettingsChanged();
    }

    [RelayCommand]
    private void ShowSettings()
    {
        if (!SettingsLetGo()) return;
        Section = AppSection.Settings;
    }

    /// <summary>
    /// The tunnels screen: the Playit account, every tunnel on it, and what to do about them.
    /// </summary>
    public TunnelsViewModel Tunnels { get; }

    [RelayCommand]
    private void ShowServers() => Section = AppSection.Servers;

    [RelayCommand]
    private void ShowTunnels()
    {
        if (!SettingsLetGo()) return;
        Section = AppSection.Tunnels;
        // Read when the screen opens and then only while it stays in front of somebody: asking for the
        // account when nobody is looking would spend requests on an answer no one reads. The one
        // exception is the reading just after start (Tunnels.PrefetchAsync), so the first opening
        // shows a table straight away; this one then refreshes it without emptying it.
        _ = Tunnels.RefreshAsync();
        Tunnels.Follow(() => IsTunnelsSection);
        // Playit's network the same way: measured on opening (if the last time is a few minutes old).
        Tunnels.OnShown();
    }

    /// <summary>
    /// Novedades: the version on offer, the notices and the notes of every version, and the mark
    /// the rail wears while something in it is unread.
    /// </summary>
    public NewsViewModel News { get; }

    [RelayCommand]
    private void ShowNews()
    {
        if (!SettingsLetGo()) return;
        Section = AppSection.News;
    }

    /// <summary>Opens Settings on the page of the announcements, for the card that points to it.</summary>
    private void ShowNoticeSettings()
    {
        if (!SettingsLetGo()) return;
        Settings.Page = SettingsPage.News;
        Section = AppSection.Settings;
    }

    [RelayCommand]
    private void ShowAbout()
    {
        if (!SettingsLetGo()) return;
        Section = AppSection.About;
    }

    /// <summary>The release being offered: its page, its package, its checksum and signature.</summary>
    /// <remarks>Null until a check has found one, and again once a check says there is nothing newer.</remarks>
    private UpdateService.UpdateInfo? _offer;

    /// <summary>Downloads and verifies the package of <see cref="_offer"/>.</summary>
    private readonly AppUpdateCoordinator _updates = new();

    /// <summary>One entry of the language selector.</summary>
    /// <param name="Code">The culture code stored in <c>AppSettings.Language</c> (es, en, pt, fr,
    /// de).</param>
    /// <param name="Name">The language's name in itself, never translated — that is how a selector is
    /// read.</param>
    public record LanguageOption(string Code, string Name);

    public IReadOnlyList<LanguageOption> Languages { get; } = new List<LanguageOption>
    {
        new("es", "Español"),
        new("en", "English"),
        new("pt", "Português"),
        new("fr", "Français"),
        new("de", "Deutsch"),
    };

    [ObservableProperty]
    private LanguageOption? _selectedLanguage;

    private bool _languageReady;

    /// <summary>The language the app is showing now, which only a restart changes.</summary>
    private string _runningLanguage = "";

    /// <summary>Default constructor uses %APPDATA%; <paramref name="dataDir"/> is for tests.</summary>
    /// <remarks>
    /// Both files go in the same folder, so one parameter settles both services. A test that opened
    /// this view model without it would read the server list of whoever is running the test and
    /// write its own back over it. The notices file's copy goes in its <c>cache</c> folder, and a
    /// test that wants to see what the window does with a file passes its own service over a fake
    /// handler: nothing reaches the network before <see cref="Activate"/> either way.
    /// </remarks>
    public MainViewModel(string? dataDir = null, NewsFeedService? newsFeed = null)
    {
        _newsFeed = newsFeed ?? new NewsFeedService(dataDir is null ? null : Path.Combine(dataDir, "cache"));
        _storage = new ServerStorageService(dataDir);
        _settings = new AppSettingsService(dataDir);

        Load();
        _appSettings = _settings.Load();
        Tunnels = new TunnelsViewModel(Servers, _appSettings, _settings, () => Owner, ConfigureServerAsync);
        Settings = new SettingsViewModel(this, _appSettings, _settings, ApplyConsoleColours,
            ApplyWindowBehavior);
        News = new NewsViewModel(_appSettings,
            new NewsState(Path.Combine(dataDir ?? AppPaths.DataDir, "news-state.json")),
            UpdateNowCommand, () => _settings.Save(_appSettings), ShowNoticeSettings)
        {
            // Which entries are "for you" is decided here, from the servers as they are when the list is built.
            ServersNow = () => Servers
                .Select(s => new ServerFact(s.Config.Name, s.Config.Type.ToString().ToLowerInvariant(),
                    s.Config.CrossplayEnabled, s.Config.PlayitEnabled ? "playit" : null))
                .ToList(),
        };

        // Make the saved notification preferences the app-wide defaults for this session.
        NotificationPreferences.Global = _appSettings.Notifications;
        // Unread settings do not say how long the history is kept, so nothing of it is dropped.
        PlayerHistoryPreferences.Current = _settings.LastLoadOutcome == AtomicJsonFile.LoadOutcome.Unreadable
            ? new PlayerHistorySettings
            {
                RetentionDays = PlayerHistorySettings.MaxDays,
                MaxEventsPerPlayer = PlayerHistorySettings.MaxEvents
            }
            : _appSettings.PlayerHistory.Clamped();
        MemoryPreferences.DedicatedMachine = _appSettings.DedicatedServerMachine;
        MemoryPreferences.AgentEnabled = _appSettings.MemoryAgentEnabled;
        ApplyConsoleColours();
        ApplyWindowBehavior();

        var saved = _appSettings.Language;
        var code = !string.IsNullOrWhiteSpace(saved) ? saved
            : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        SelectedLanguage = Languages.FirstOrDefault(l => l.Code == code) ?? Languages[0];
        _runningLanguage = SelectedLanguage.Code;
        _languageReady = true;

        // Checking only at startup missed the case this app is designed for: it lives in the tray
        // with the servers running, so on a machine that is never turned off it would simply never
        // look again. Built here, started in Activate.
        _updateTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.UIThread) { Interval = UpdateCheckInterval };
        _updateTimer.Tick += (_, _) => _ = CheckForUpdatesAsync();

        // The same for the notices file, started (or not, with announcements off) in Activate.
        _newsTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.UIThread) { Interval = NewsCheckInterval };
        _newsTimer.Tick += (_, _) => _ = CheckNewsAsync(NewsTickAge);
        News.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(NewsViewModel.HasBand)) OnPropertyChanged(nameof(ShowNewsBand));
        };
    }

    /// <summary>Starts the servers marked to start with the app, one after another.</summary>
    /// <remarks>
    /// In turn, not together: each start decides its memory from what is free and takes a backup
    /// first, and two of them doing that at the same moment would size against the same free memory
    /// and read the disk twice over.
    /// </remarks>
    private async Task StartMarkedServersAsync()
    {
        foreach (var server in Servers.ToList())
        {
            try { await server.StartBecauseAppOpenedAsync(); }
            catch (Exception ex) { CrashLog.Write("StartWithApp", ex); }
        }
    }

    /// <summary>True once <see cref="Activate"/> has run, so servers added later start watching.</summary>
    private bool _activated;

    /// <summary>
    /// Starts everything that reaches outside the app: the Playit agent, the update check and its
    /// timer, and each server's own watching.
    /// </summary>
    /// <remarks>
    /// Called from <c>MainWindow</c> once the window is up, not from the constructor. The same
    /// split as <see cref="ServerViewModel.Activate"/> and for the same reasons: a constructor goes
    /// back to assembling, the app stops downloading an agent and calling GitHub before anything is
    /// on screen, and this view model becomes reachable from a test at all.
    /// </remarks>
    public void Activate()
    {
        if (_activated) return;
        _activated = true;

        // Make the per-user Playit agent key (if the user already connected) the credential for all
        // Playit API reads/writes this session.
        PlayitApiService.SetAgentKey(_appSettings.PlayitAgentSecretKey);

        // If already connected, run the embedded Playit agent so tunnels forward traffic (downloads
        // it once; nothing for the user to install).
        if (!string.IsNullOrWhiteSpace(_appSettings.PlayitAgentSecretKey))
            _ = PlayitAgentRunner.Shared.StartAsync(_appSettings.PlayitAgentSecretKey);

        foreach (var server in Servers)
            server.Activate();

        // The ones marked to start whenever the app opens. Activate first, so the wake listener of
        // such a server is already up and is what gets out of the way for the start.
        _ = StartMarkedServersAsync();

        // While it is on, the sign-in entry follows this copy of the app (see Refresh).
        _ = Task.Run(LoginStartupService.Refresh);

        // The history of servers no longer in the list, once it is past the retention period. Only
        // when the list is the real one: after a load that failed or fell back to the backup, servers
        // that do exist would look gone and lose what was kept about them. The same for the settings,
        // which say how long the user keeps it.
        if (_storage.LastLoadOutcome == AtomicJsonFile.LoadOutcome.Ok)
        {
            var liveIds = Servers.Select(s => s.Config.Id).ToList();
            var days = PlayerHistoryPreferences.Current.RetentionDays;
            if (_settings.LastLoadOutcome == AtomicJsonFile.LoadOutcome.Ok)
                _ = Task.Run(() => PlayerHistoryStore.PruneOrphans(liveIds, DateTime.UtcNow, days));
            _ = Task.Run(() => ContentLedgerStore.PruneOrphans(liveIds));   // and their cleanup dates
            _ = Task.Run(() => MemoryHistoryStore.PruneOrphans(liveIds)); // and what was learned of their memory
        }

        _ = CheckForUpdatesAsync();
        _ = Tunnels.PrefetchAsync();
        _ = Task.Run(() => SelfUpdater.DeleteOldPackages(Path.GetTempPath(), DateTime.UtcNow));
        _updateTimer.Start();
        StartNews();
        StartDiscordPresence();
    }

    /// <summary>
    /// How often to look for a new version while the app stays open.
    /// </summary>
    /// <remarks>
    /// Four requests a day against GitHub's 60-per-hour unauthenticated limit, for something that
    /// changes every few weeks. Frequent enough that an app left running for a month still finds
    /// out the same day.
    /// </remarks>
    private static readonly TimeSpan UpdateCheckInterval = TimeSpan.FromHours(6);

    private readonly DispatcherTimer _updateTimer;

    private readonly NewsFeedService _newsFeed;
    private readonly DispatcherTimer _newsTimer;

    /// <summary>The version already announced, so the same one is never announced twice.</summary>
    /// <remarks>
    /// Kept in memory only. Persisting it would mean an update that appeared while the app was
    /// closed goes unannounced on the next launch, and the point of this is to reach people who
    /// leave the app running — for whom in-memory is exactly as good.
    /// </remarks>
    private string? _notifiedVersion;

    partial void OnIsUpdatingChanged(bool value) => UpdateNowCommand.NotifyCanExecuteChanged();

    partial void OnSelectedLanguageChanged(LanguageOption? value)
    {
        if (!_languageReady || value is null) return;

        if (_appSettings.Language == value.Code) return;

        _appSettings.Language = value.Code;
        // Through the page the picker is on, so a save that fails says so there like any other.
        Settings.Persist();

        // Going back to the language on screen needs no restart. It was compared with the saved
        // setting instead, so picking another language, saying "not now", and picking the first one
        // again asked to restart into the language already showing.
        if (value.Code == _runningLanguage) return;
        _ = AskRestartAsync();
    }

    private async Task AskRestartAsync()
    {
        if (await Dialogs.Current.ConfirmAsync(Localizer.Get("RestartNeeded"), Localizer.Get("Language")))
            await RestartAppAsync();
    }

    /// <summary>
    /// Pushes the saved console colours to the app-wide state, and repaints every open console.
    /// </summary>
    /// <remarks>
    /// Every server, not just the selected one: the colours are app-wide, and a console that only
    /// updated when you happened to be looking at it would leave the others showing the old palette
    /// until something else forced them to redraw.
    /// </remarks>
    private void ApplyConsoleColours()
    {
        ConsolePreferences.ChatColor = _appSettings.ConsoleChatColor;
        ConsolePreferences.PlayersColor = _appSettings.ConsolePlayersColor;

        foreach (var server in Servers)
            server.RefreshConsoleColours();
    }

    /// <summary>Pushes the saved minimize/close preferences to the app-wide state the window reads.</summary>
    private void ApplyWindowBehavior()
    {
        WindowBehavior.MinimizeToTray = _appSettings.MinimizeToTray;
        WindowBehavior.CloseToTray = _appSettings.CloseToTray;
    }

    private async Task RestartAppAsync()
    {
        await ShutdownAllAsync();

        // What this copy is really running from: the AppImage, the .app bundle or the .exe. The
        // process's own file is inside the AppImage's temporary mount, which goes away with this
        // process, so relaunching that started a copy whose files were about to disappear.
        var target = DesktopShortcutService.LaunchTarget;
        if (!string.IsNullOrEmpty(target))
        {
            // Before starting it, so the new copy can claim the app instead of handing itself over
            // to this one, which is on its way out.
            McServerLauncher.Program.ReleaseInstance();
            try { System.Diagnostics.Process.Start(RelaunchStartInfo(target, OperatingSystem.IsMacOS())); }
            catch { /* if it can't be relaunched, at least exit */ }
        }
        Environment.Exit(0);
    }

    /// <summary>How to start a new copy of the app from <paramref name="target"/>.</summary>
    /// <remarks>
    /// A .app bundle goes through <c>open -n</c>. Opening it the plain way (which is what shell
    /// execute does on macOS) asks macOS for the app, and the app is still running — this copy,
    /// a moment before it exits — so macOS brings it to the front instead of starting another, and
    /// then it exits: changing the language closed the app. <c>-n</c> asks for a new copy even so.
    /// </remarks>
    internal static System.Diagnostics.ProcessStartInfo RelaunchStartInfo(string target, bool macOS)
    {
        if (macOS && target.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
        {
            var open = new System.Diagnostics.ProcessStartInfo("open") { UseShellExecute = false };
            open.ArgumentList.Add("-n");
            open.ArgumentList.Add(target);
            return open;
        }

        return new System.Diagnostics.ProcessStartInfo { FileName = target, UseShellExecute = true };
    }

    /// <summary>
    /// After an update, opens Novedades on the notes of every version that came with it, and
    /// remembers the version so it happens once.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This used to be a window with a button to close. It is a section now: it stays where the user
    /// can find it again, and nothing is put in front of whatever they were about to do.
    /// </para>
    /// <para>
    /// Not on a new install, which has no earlier version to compare with: the first thing there is
    /// the empty list of servers. Not either with the announcements off — versions never call out —
    /// though the notes are in the section all the same.
    /// </para>
    /// <para>
    /// <c>MainWindow.Loaded</c> can fire again each time the window comes back from the tray, so the
    /// version being already stored is what makes this once and not every time.
    /// </para>
    /// </remarks>
    public void OpenNewsIfUpdated()
    {
        var version = Changelog.Format(Changelog.Running());
        if (_appSettings.LastVersionSeen == version) return;

        var upgrading = !string.IsNullOrWhiteSpace(_appSettings.LastVersionSeen);

        // Nothing moved for someone who never had the window.
        if (!upgrading) News.AnswerMoveNotice();

        _appSettings.LastVersionSeen = version;
        _settings.Save(_appSettings);

        if (upgrading && _appSettings.ShowAnnouncements && News.HasFreshVersions)
            Section = AppSection.News;
    }

    /// <summary>
    /// Asks GitHub whether a newer version exists. <paramref name="manual"/> is a person pressing the
    /// button in About, who is owed an answer either way; the startup and six-hourly checks stay
    /// silent unless there is news, as before.
    /// </summary>
    private async Task CheckForUpdatesAsync(bool manual = false)
    {
        if (IsCheckingUpdates) return;
        // Not while an update is being downloaded or installed: the check wrote its own offer over
        // the banner's progress ("Downloading…" turned back into "Version X is available").
        if (IsUpdating) return;
        if (manual) UpdateCheckState = UpdateCheckState.Checking;

        var current = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version
            ?? new Version(0, 0);
        var (state, info) = await UpdateCheck.RunAsync(
            () => new UpdateService().CheckAsync(current, _appSettings.ReceiveBetas));

        if (state != UpdateCheckState.Failed || manual)
        {
            LastUpdateCheck = DateTime.Now;
            UpdateCheckState = state;
        }
        else if (UpdateCheckState == UpdateCheckState.Checking)
        {
            UpdateCheckState = UpdateCheckState.Unknown;
        }

        // A clear "nothing newer" takes back whatever was being offered: a beta, after betas were
        // switched off, would otherwise stay in the banner until the app was restarted. A failed
        // check says nothing about it either way, so it leaves the offer alone.
        if (state == UpdateCheckState.UpToDate && UpdateAvailable)
        {
            UpdateAvailable = false;
            _offer = null;
        }
        if (state == UpdateCheckState.UpToDate) News.SetOffer(null, false);

        if (info is null) return;

        _offer = info;
        News.SetOffer(info.Version, info.IsPreRelease);
        // A beta says so before the button, not after installing.
        UpdateText = Localizer.Format(
            info.IsPreRelease ? "Msg_UpdateBetaAvailableFmt" : "Msg_UpdateAvailableFmt",
            info.Version);
        UpdateAvailable = true;
        OnPropertyChanged(nameof(UpdateCheckText));
        NotifyUpdateOnce(info.Version, info.IsPreRelease);
    }

    /// <summary>The "Check for updates" button in About.</summary>
    [RelayCommand]
    private Task CheckForUpdatesNow() => CheckForUpdatesAsync(manual: true);

    /// <summary>The betas switch in Settings moved: ask again, so what is offered follows it.</summary>
    /// <remarks>Not before <see cref="Activate"/>: nothing here calls GitHub until the app is up.</remarks>
    internal void OnReceiveBetasChanged()
    {
        if (_activated) _ = CheckForUpdatesAsync();
    }

    [RelayCommand]
    private void OpenLink(string? url) => BrowserLauncher.Open(url);

    /// <summary>Opens the bug form with the version and the system already filled in.</summary>
    [RelayCommand]
    private void ReportIssue() =>
        BrowserLauncher.Open(AppLinks.NewBugReport(VersionText, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName));

    /// <summary>
    /// Raises a desktop notification the first time a given version is seen, and only while the
    /// window is out of sight — the banner already says it when the window is there to be read.
    /// </summary>
    private void NotifyUpdateOnce(string version, bool isBeta)
    {
        if (_notifiedVersion == version) return;
        _notifiedVersion = version;

        if (!ToastService.MainWindowInactive) return;

        // The global master switch silences this like everything else: someone who turned
        // notifications off does not want the launcher tapping them on the shoulder either.
        if (!NotificationPreferences.Global.Enabled) return;

        // Updating restarts the app, which stops every server with it. Saying so is the difference
        // between an informed choice and pulling the rug out from under whoever is playing.
        var key = isBeta
            ? (AnyServerRunning ? "Notif_UpdateBetaWhileRunningFmt" : "Notif_UpdateBetaFmt")
            : (AnyServerRunning ? "Notif_UpdateWhileRunningFmt" : "Notif_UpdateFmt");

        var message = Localizer.Format(key, version);

        // The one notification with no NotificationKind behind it: it belongs to the app, not to a
        // server, so there is no kind to look up and no per-server override to consult. Info and a
        // download arrow, said here rather than left to the default, so adding a level later cannot
        // silently move it.
        ToastService.Shared.Notify(Localizer.Get("Notif_Head_Update"), Localizer.Get("Notif_UpdateTitle"),
            message, FluentIcons.Common.Icon.ArrowDownload, NotificationLevel.Info,
            NotificationPreferences.Global);
    }

    private bool CanUpdateNow => !IsUpdating;

    /// <summary>
    /// Downloads the new version's installer and runs it to update the app without going through
    /// GitHub. If the release has no installer, opens the page as a fallback.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUpdateNow))]
    private async Task UpdateNow()
    {
        // Every platform updates itself now; only the mechanism differs (see SelfUpdater). The
        // release page stays as the fallback for when this release ships nothing for us, or when
        // this particular install can't be replaced in place — an AppImage under /opt, say.
        if (_offer is not { PackageUrl.Length: > 0 } offer || !SelfUpdater.CanUpdateInPlace)
        {
            var blocker = _offer is { PackageUrl.Length: > 0 } ? SelfUpdater.Blocker : null;
            if (!string.IsNullOrEmpty(blocker))
                await Dialogs.Current.ShowAsync(blocker, Localizer.Get("Update_Now"), Owner);
            OpenRelease();
            return;
        }

        IsUpdating = true;
        var bannerText = UpdateText;
        UpdateText = Localizer.Get("Update_Downloading");

        // Cancellable until the servers start closing for the swap: a download on a slow link can
        // take minutes, and the only way out used to be to wait for it or to quit the app.
        using var cancel = new CancellationTokenSource();
        _updateCancel = cancel;
        CanCancelUpdate = true;

        var updateDir = AppUpdateCoordinator.NewPackageFolder();
        var stoppedEverything = false;
        try
        {
            // Everything that decides whether this package is installed is in the coordinator: a
            // release without a checksum or a signature, a download that does not match, or a
            // signature that is not the publisher's all end here with a message for the user.
            var package = await _updates.DownloadAndVerifyAsync(offer, updateDir, ShowUpdatePhase, cancel.Token);

            // The point of no return: after this line Cancel is gone and the servers are closing.
            cancel.Token.ThrowIfCancellationRequested();
            CanCancelUpdate = false;
            UpdateText = Localizer.Get("Update_Installing");
            var allStopped = await ShutdownAllAsync();
            stoppedEverything = true;
            // Replacing the app under a server that is still running would leave it with nobody
            // to stop it.
            if (!allStopped)
            {
                // Not through the catches below: nothing is wrong with the release, so its page
                // is not opened.
                RecoverFromFailedUpdate(bannerText, updateDir, stoppedEverything);
                await Dialogs.Current.ShowAsync(Localizer.Get("Msg_UpdateServerStillRunning"),
                    Localizer.Get("Update_Now"), Owner);
                return;
            }

            // From here the platform decides: run the silent installer, swap the AppImage, or
            // hand the .dmg to a script that replaces the bundle once we are gone. The claim on
            // being the running copy goes first, so the new one does not hand itself over to this.
            McServerLauncher.Program.ReleaseInstance();
            await SelfUpdater.ApplyAsync(package);
            Environment.Exit(0);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            // The user said no. Not a failure: no dialog, and no browser opened on the release page.
            RecoverFromFailedUpdate(bannerText, updateDir, stoppedEverything);
        }
        catch (Exception ex)
        {
            RecoverFromFailedUpdate(bannerText, updateDir, stoppedEverything);
            await ReportUpdateFailureAsync(ex);
        }
    }

    /// <summary>Says why an update could not be installed, then opens its page to do it by hand.</summary>
    /// <remarks>
    /// Every failure, not only the refusals of the checks: a checksum that does not match, a release
    /// without a usable SHA256SUMS.txt or signature (all InvalidOperationException) used to be the
    /// only ones explained. A download that broke off, a full disk or an installer that would not
    /// start opened the browser on the release with no word of why, which reads as the button
    /// having done something else.
    /// </remarks>
    internal async Task ReportUpdateFailureAsync(Exception error)
    {
        await Dialogs.Current.ShowAsync(ErrorMessages.Describe(error), Localizer.Get("Update_Now"), Owner);
        OpenRelease();
    }

    /// <summary>Tells the banner which step of the update is running.</summary>
    private void ShowUpdatePhase(AppUpdateCoordinator.Phase phase) =>
        UpdateText = Localizer.Get(phase switch
        {
            AppUpdateCoordinator.Phase.Downloading => "Update_Downloading",
            AppUpdateCoordinator.Phase.VerifyingChecksum => "Msg_VerifyingChecksum",
            _ => "Msg_VerifyingSignature",
        });

    /// <summary>Puts the app back the way it was when an update could not be applied.</summary>
    /// <remarks>
    /// It used to empty the banner — which went on showing, with nothing in it — leave the Playit
    /// agent stopped after a failure on Linux or macOS, where everything had already been shut down
    /// for the swap, and leave the downloaded package in a temporary folder for good.
    /// </remarks>
    internal void RecoverFromFailedUpdate(string bannerText, string updateDir, bool stoppedEverything)
    {
        ReacquireInstance();   // still the running copy after all
        CanCancelUpdate = false;
        _updateCancel = null;
        IsUpdating = false;
        UpdateText = bannerText;

        // The servers stay stopped: starting them is the user's call. Watching them again is not
        // (wake-on-demand, the Playit state, the tunnel addresses), and neither are the tunnels:
        // without the agent every one of them is down.
        if (stoppedEverything) ResumeServers();

        if (stoppedEverything && !string.IsNullOrWhiteSpace(_appSettings.PlayitAgentSecretKey))
            _ = PlayitAgentRunner.Shared.StartAsync(_appSettings.PlayitAgentSecretKey);

        if (stoppedEverything) StartDiscordPresence();

        AppUpdateCoordinator.DiscardFolder(updateDir);
    }

    // Through BrowserLauncher, not Process.Start directly: the release's page is the html_url the
    // GitHub API returned, i.e. a remote value, and UseShellExecute hands whatever it gets to the
    // shell. The guard that rejects anything but absolute http(s) already exists for exactly this —
    // it was simply not being used here.
    private void OpenRelease() => BrowserLauncher.Open(_offer?.Url);

    [RelayCommand]
    private void DismissUpdate() => UpdateAvailable = false;

    private void Load()
    {
        // The app starts with no servers; the user creates a new one or adds an existing folder.
        // For servers saved before Type/GameVersion existed, detect them from the folder so the
        // mods browser works (older Fabric/Forge servers). AddServer does the same on the way in,
        // so a folder registered today does not have to wait for the next start to be recognised.
        var detector = new ServerDetectionService();
        var changed = false;
        foreach (var cfg in _storage.Load())
        {
            if (detector.DetectAndFill(cfg)) changed = true;
            Register(cfg);
        }
        if (changed) Save();

        SelectedServer = Servers.FirstOrDefault();
    }

    private bool _corruptWarned;

    /// <summary>
    /// If servers.json was corrupt at startup, tells the user what happened — recovered from the
    /// ".bak" backup, or started empty with the damaged file kept as ".bad" — instead of silently
    /// showing an empty list. Called from MainWindow.Loaded, which in Avalonia can fire again every
    /// time the window re-attaches to the visual tree (e.g. restoring from the tray), so the
    /// warning is one-shot per session.
    /// </summary>
    public async Task WarnIfServersFileWasCorruptAsync(Window owner)
    {
        if (_corruptWarned) return;
        _corruptWarned = true;

        // A file that could not be opened is not a damaged one, and the user can do something about it.
        var unreadable = new[]
        {
            (_storage.LastLoadOutcome, _storage.FilePath),
            (_settings.LastLoadOutcome, _settings.FilePath)
        };
        foreach (var (_, path) in unreadable.Where(f => f.Item1 == AtomicJsonFile.LoadOutcome.Unreadable))
            await Dialogs.Current.ShowAsync(Localizer.Format("Msg_FileUnreadableFmt", path),
                Localizer.Get("Title_FileUnreadable"), owner);

        var outcome = _storage.LastLoadOutcome;
        if (outcome is AtomicJsonFile.LoadOutcome.Ok or AtomicJsonFile.LoadOutcome.Unreadable) return;

        var key = outcome == AtomicJsonFile.LoadOutcome.RecoveredFromBackup
            ? "Msg_ServersRecoveredFmt"
            : "Msg_ServersCorruptFmt";
        await Dialogs.Current.ShowAsync(
            Localizer.Format(key, _storage.QuarantinedFilePath),
            Localizer.Get("Title_ServersDamaged"), owner);
    }

    /// <summary>
    /// Returns the Playit credential used for tunnel management (the per-user agent secret key from
    /// the setup-code flow, or a legacy write key for users who already had one). If none is stored,
    /// runs the setup-code flow. Returns null if the user cancels or the flow is unavailable.
    /// </summary>
    private async Task<string?> EnsurePlayitAgentAsync()
    {
        if (Owner is null) return null;
        // Returns the stored connection if there is one, or runs the "Connect to Playit" flow (paste
        // a setup code) right here — so clicking "Create tunnel" while not connected just works.
        return await PlayitConnection.EnsureAsync(Owner, _appSettings, _settings);
    }

    /// <summary>The Bedrock ports every server except <paramref name="except"/> already holds.</summary>
    /// <remarks>
    /// Read live rather than captured: servers are added and removed while the app runs, and a list
    /// taken when the view model was built would go stale the first time either happens.
    /// </remarks>
    private IEnumerable<int> BedrockPortsOf(ServerViewModel except) =>
        CrossplayService.PortsHeldBy(Servers.Select(s => s.Config), except.Config);

    /// <summary>Creates a server's ViewModel, adds it to the list and persists its changes.</summary>
    private ServerViewModel Register(ServerConfig config)
    {
        var vm = new ServerViewModel(config);
        vm.ConfigChanged += Save;
        vm.BedrockPortsInUse = () => BedrockPortsOf(vm);
        vm.BedrockPortOwners = () =>
            CrossplayService.BedrockPortOwners(Servers.Select(s => s.Config), vm.Config);
        Servers.Add(vm);
        // A server registered while the app is already running has nobody else to switch it on. The
        // ones Load builds at startup wait for Activate, which reaches all of them at once.
        if (_activated) vm.Activate();
        return vm;
    }

    /// <summary>
    /// Opens the new-server panel: create one from scratch, or add one that already exists.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One panel for both, in the window, where two buttons used to open two dialogs. An unfinished
    /// one is kept: pressing the button again brings it back rather than throwing it away.
    /// </para>
    /// <para>
    /// The list loses its selection while the panel is open. It used to keep the previous server
    /// highlighted, as if that server were the one on screen, and picking it again did nothing
    /// visible because it already counted as picked.
    /// </para>
    /// </remarks>
    [RelayCommand]
    private void ShowNewServer()
    {
        if (!LeaveSettings()) return;
        Section = AppSection.Servers;
        if (IsCreatingServer) return;

        NewServerPanel ??= CreateNewServerPanel();
        _beforeNewServer = SelectedServer;
        IsNewServerOpen = true;
        SelectedServer = null;
    }

    private NewServerView CreateNewServerPanel()
    {
        var propertiesService = new ServerPropertiesService();
        var usedPorts = Servers
            .Select(s => propertiesService.GetServerPort(s.Config.PropertiesPath))
            .Where(p => p.HasValue)
            .Select(p => p!.Value)
            .ToList();

        var panel = new NewServerView(usedPorts, Servers.Select(s => s.Config.FolderPath),
            CrossplayService.PortsHeldBy(Servers.Select(s => s.Config), except: null));
        panel.Cancelled += () => CloseNewServer(select: _beforeNewServer);
        panel.Completed += result =>
        {
            // Finished while on screen: show it. Finished while put away (a download left running
            // while looking at another server): it joins the list without taking the screen.
            var wasOnScreen = IsCreatingServer;
            NewServerPanel = null;
            IsNewServerOpen = false;
            _ = FinishNewServerAsync(result, select: wasOnScreen || SelectedServer is null);
        };
        return panel;
    }

    /// <summary>Throws the panel away and gives the detail area back to a server.</summary>
    private void CloseNewServer(ServerViewModel? select)
    {
        var wasOnScreen = IsCreatingServer;
        NewServerPanel = null;
        IsNewServerOpen = false;
        if (wasOnScreen && SelectedServer is null)
            SelectedServer = select is not null && Servers.Contains(select) ? select
                : Servers.FirstOrDefault();
    }
    /// <summary>Registers what the panel produced and does what was asked for it.</summary>
    private async Task FinishNewServerAsync(NewServerResult result, bool select)
    {
        var vm = Register(result.Config);
        if (select) SelectedServer = vm;
        Save();

        // The same steps for a folder that was taken over as for a server just made: the options
        // the panel showed apply to both. Each one on its own: one that fails says so in the
        // server's console and the others still run (see SetUpStepAsync).
        // Create the Playit tunnel (errors are visible in the server's console).
        string? playitKey = null;
        if (result.CreateTunnel)
        {
            await SetUpStepAsync(vm, async () =>
            {
                playitKey = await EnsurePlayitAgentAsync();
                if (playitKey is not null)
                    await vm.CreateTunnelAsync(playitKey);
            });
        }

        // Crossplay after the Java tunnel, not before: setting it up needs the Playit key that
        // step obtains, and the Bedrock tunnel is a second one alongside the Java one.
        if (result.Config.CrossplayEnabled)
        {
            await SetUpStepAsync(vm, () => vm.SetUpCrossplayAsync(playitKey));
            Save();
        }

        if (result.Config.MultiVersionEnabled)
        {
            await SetUpStepAsync(vm, vm.SetUpMultiVersionAsync);
            Save();
        }

        if (result.Config.BedrockModContentEnabled)
        {
            await SetUpStepAsync(vm, vm.SetUpBedrockModContentAsync);
            Save();
        }

        // First launch to generate the world and files.
        if (result.AutoStart)
            vm.StartCommand.Execute(null);
    }

    /// <summary>
    /// Runs one setup step of a new server; a failure is said in its console instead of ending the rest.
    /// </summary>
    /// <remarks>
    /// The steps ran one after another inside a task nobody awaited, so the first that threw
    /// skipped every later one, the first start included, and nothing said so: crossplay failing
    /// left multi-version unset and the server unstarted, with a quiet console.
    /// </remarks>
    internal static async Task SetUpStepAsync(ServerViewModel server, Func<Task> step)
    {
        try
        {
            await step();
        }
        catch (Exception ex)
        {
            server.SayInConsole(Localizer.Format("Msg_NewServerStepFailedFmt", ErrorMessages.Describe(ex)));
        }
    }

    /// <summary>Whether a row's own button, or the selection, names a server to act on.</summary>
    private bool CanActOn(ServerViewModel? target) => target is not null || HasSelection;

    /// <summary>A row's button acts on its row: it selects it first, so what happens is on screen.</summary>
    private ServerViewModel? Target(ServerViewModel? target)
    {
        if (target is not null && !ReferenceEquals(target, SelectedServer)) SelectedServer = target;
        return SelectedServer;
    }

    /// <summary>Opens the selected server's settings, on the page they were last left on.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ConfigureServer()
    {
        if (SelectedServer is { } server) OpenSettings(server, _lastSettingsPage);
    }

    /// <summary>Opens the selected server's settings on its card: icon, name and the MOTD.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void EditAppearance()
    {
        if (SelectedServer is { } server) OpenSettings(server, ServerSettingsPage.Appearance);
    }

    /// <summary>Opens the selected server's backup limits, from its backups tab.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void OpenBackupSettings()
    {
        if (SelectedServer is { } server) OpenSettings(server, ServerSettingsPage.Backups);
    }

    /// <summary>Opens the selected server's network page and runs the connection test there.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void TestConnection()
    {
        if (SelectedServer is not { } server) return;
        OpenSettings(server, ServerSettingsPage.Network);
        // Asked for from the server's card, so it starts at once: that is what the button promises.
        if (ReferenceEquals(ServerSettingsPanel?.Server, server)) _ = server.ConnectionTest.RunAsync();
    }

    /// <summary>Opens a server's network settings; the tunnels screen uses it to change a port.</summary>
    private Task ConfigureServerAsync(ServerViewModel server)
    {
        OpenSettings(server, ServerSettingsPage.Network);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Puts <paramref name="server"/>'s settings in the detail area, on <paramref name="page"/>.
    /// </summary>
    private void OpenSettings(ServerViewModel server, ServerSettingsPage page)
    {
        if (ServerSettingsPanel is { } open && ReferenceEquals(open.Server, server))
        {
            Section = AppSection.Servers;
            open.Show(page);
            return;
        }
        if (!LeaveSettings()) return;

        // The new-server panel, if it is on screen, is put away rather than thrown out.
        if (NewServerPanel is not null) IsNewServerOpen = false;
        Section = AppSection.Servers;
        SelectedServer = server;
        ServerSettingsPanel = CreateSettingsPanel(server, page);
    }

    private ServerSettingsView CreateSettingsPanel(ServerViewModel server, ServerSettingsPage page)
    {
        var properties = new ServerPropertiesService();
        string? OwnerOf(Func<ServerViewModel, int?> portOf, int port) =>
            Servers.FirstOrDefault(s => !ReferenceEquals(s, server) && portOf(s) == port)?.Name;

        var panel = new ServerSettingsView(server, page, new PortOwners(
            Java: port => OwnerOf(s => properties.GetServerPort(s.Config.PropertiesPath), port),
            Bedrock: port => OwnerOf(s => CrossplayService.BoundBedrockPort(s.Config), port)));
        panel.Closed += CloseSettings;
        panel.Saved += saved => _ = AfterSettingsSavedAsync(server, saved, panel);

        // A loader install changes the config and the disk in the act (files already downloaded),
        // so it is persisted at once, whatever then happens to the rest of the page.
        panel.LoaderInstalled += Save;
        panel.HorizonBuildDropped += tag =>
        {
            var configs = Servers.Select(s => s.Config).ToList();
            _ = Task.Run(() => HorizonUpdate.Prune(tag, configs));
        };

        // Forgetting a server's players happens the moment it is confirmed, not on Save, so the
        // Players tab would otherwise go on listing people whose history is no longer there.
        panel.HistoryCleared += () => server.History.Refresh();
        return panel;
    }

    /// <summary>
    /// What a save of the settings leaves for the main window: persisting servers.json, reading the
    /// disk again, and the steps that install or move something.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The page wrote into the config the view model is showing, the config announced each change
    /// and ServerConfigEffects said what it costs, so the card and the panels have already followed.
    /// What is left is what the config alone cannot do.
    /// </para>
    /// <para>
    /// Nothing here may fail unseen. It runs after the page has said "saved", and it used to be
    /// started and forgotten: a <c>servers.json</c> that could not be written (a full disk, no
    /// permission) left the page looking saved and the changes gone at the next start. A failure is
    /// now said on the page's bar, whose Save tries again.
    /// </para>
    /// </remarks>
    private async Task AfterSettingsSavedAsync(ServerViewModel server, ServerSettingsSaved saved,
        ServerSettingsView panel)
    {
        try
        {
            await FollowSavedSettingsAsync(server, saved);
        }
        catch (Exception ex)
        {
            panel.ReportProblem(Localizer.Format("Msg_ConfigSaveError",
                ErrorMessages.Describe(ex)));
        }
    }

    private async Task FollowSavedSettingsAsync(ServerViewModel server, ServerSettingsSaved saved)
    {
        server.Name = server.Config.Name;
        Save();
        server.RefreshFromDisk();
        await server.FollowSavedPropertiesAsync(saved.PropertyChanges);
        if (server.Name != saved.OldName) _ = Tunnels.RenameTunnelsForServerAsync(server, saved.OldName);
        if (saved.BedrockPortChanged) _ = server.RefreshTunnelInfoAsync();
        if (saved.JavaPortChanged)
        {
            server.FollowPortChange();
            _ = Tunnels.RefreshAsync();
        }

        // These three are requests to install something, not settings that take effect by being
        // remembered. Turning one on and having nothing happen is worse than not offering it,
        // because the app then claims a server can do something it cannot.
        if (saved.CrossplayTurnedOn)
        {
            var key = server.Config.PlayitEnabled ? await EnsurePlayitAgentAsync() : null;
            await server.SetUpCrossplayAsync(key);
            Save();
        }

        if (saved.NetherNetChanged)
        {
            var key = server.Config.PlayitEnabled && server.Config.BedrockNetherNet
                ? await EnsurePlayitAgentAsync() : null;
            await server.ApplyNetherNetAsync(key);
        }

        if (saved.MultiVersionTurnedOn)
        {
            await server.SetUpMultiVersionAsync();
            Save();
        }

        if (saved.ModContentTurnedOn)
        {
            await server.SetUpBedrockModContentAsync();
            Save();
        }
    }

    /// <summary>
    /// Closes the settings if nothing on them is unsaved. False when they stay, and say why.
    /// </summary>
    private bool LeaveSettings()
    {
        if (ServerSettingsPanel is not { } panel) return true;
        if (!panel.TryLeave()) return false;
        CloseSettings();
        return true;
    }

    /// <summary>
    /// Whether another section of the app can be shown. The settings stay open behind it when they
    /// let go — nothing is lost by looking at the tunnels — and refuse when something is unsaved.
    /// </summary>
    private bool SettingsLetGo() => ServerSettingsPanel?.TryLeave() ?? true;

    /// <summary>
    /// Throws the settings away, saved or not, and gives the detail area back to the server.
    /// </summary>
    private void CloseSettings()
    {
        if (ServerSettingsPanel is { } panel) _lastSettingsPage = panel.Page;
        ServerSettingsPanel = null;
    }

    // A page that is replaced or closed stops following its server, or the server would keep it alive.
    partial void OnServerSettingsPanelChanged(ServerSettingsView? oldValue, ServerSettingsView? newValue) =>
        oldValue?.Detach();

    /// <summary>
    /// True when the window should not close yet, because the settings have something unsaved: they
    /// are put on screen saying so. Asked once for those settings; closing again closes.
    /// </summary>
    /// <remarks>
    /// Once for the settings, not once for the run. The window used to keep one flag for the whole
    /// session, so after the first warning every later close went straight through, losing whatever
    /// was unsaved by then — another server's settings, or the same ones after a save.
    /// </remarks>
    internal bool HoldCloseForUnsavedSettings()
    {
        if (ServerSettingsPanel is not { IsDirty: true } panel) return false;
        Section = AppSection.Servers;
        panel.HoldClose();
        return true;
    }

    /// <summary>
    /// A close has already shown the unsaved settings that are open, and they are still unsaved.
    /// </summary>
    internal bool CloseAlreadyHeld => ServerSettingsPanel is { IsDirty: true, CloseHeld: true };

    [RelayCommand(CanExecute = nameof(CanActOn))]
    private async Task RemoveServer(ServerViewModel? target)
    {
        // Captured once, and only this from here on. Stopping a running server takes up to a minute
        // (StopTimeout) with the window still usable, and reading SelectedServer again after that removed
        // whichever server had been clicked in the meantime — taking it out of servers.json and
        // leaving it running with nobody watching it.
        // Another server's unsaved settings are not given up for this one.
        if (target is not null && ServerSettingsPanel is { } open && !ReferenceEquals(open.Server, target)
            && !open.TryLeave())
            return;
        if (Target(target) is not { } server) return;

        var folder = server.Config.FolderPath;
        // Read the ports BEFORE deleting anything (we need them to locate the tunnels).
        var port = new ServerPropertiesService().GetServerPort(server.Config.PropertiesPath);

        // A crossplay server has two: the Java one and the Bedrock one. Forgetting the second
        // leaves an orphan tunnel on the account that nothing will ever clean up.
        var bedrockPort = CrossplayService.EffectiveBedrockPort(server.Config);

        if (Owner is null) return;
        var dialog = new DeleteServerDialog(server.Name, folder);
        if (!await dialog.ShowDialog<bool>(Owner))
            return;

        var name = server.Name;
        var slow = dialog.DeleteTunnel || dialog.DeleteFiles;
        // Playit can take a while and a world longer: without a word it looks like nothing happened.
        if (slow) SayRemoving(name, "Remove_Working");

        await ForgetServerAsync(server);

        if (dialog.DeleteTunnel)
            await RemovedServerLeftovers.DeleteTunnelsAsync(port, bedrockPort, EnsurePlayitAgentAsync);

        if (dialog.DeleteFiles)
            await RemovedServerLeftovers.DeleteFolderAsync(folder);

        if (slow) SayRemoving(name, "Remove_Done");
    }

    private static void SayRemoving(string server, string messageKey) =>
        ToastService.Shared.Notify(Localizer.Get("Remove_Head"), server, Localizer.Get(messageKey),
            FluentIcons.Common.Icon.Delete, NotificationLevel.Info, NotificationPreferences.Global);

    /// <summary>Stops <paramref name="server"/>, takes it off the list and saves the list.</summary>
    /// <remarks>
    /// The selection only moves if it was on the server being removed: whatever the user picked
    /// while this one was stopping is theirs to keep looking at.
    /// </remarks>
    internal async Task ForgetServerAsync(ServerViewModel server)
    {
        await server.ShutdownAsync();
        // Its settings go with it, saved or not: there is nothing left to save them into.
        if (ReferenceEquals(ServerSettingsPanel?.Server, server)) CloseSettings();
        Servers.Remove(server);
        if (SelectedServer is null || ReferenceEquals(SelectedServer, server))
            SelectedServer = Servers.FirstOrDefault();
        Save();
        server.Dispose();
    }

    [RelayCommand]
    private void Save() => _storage.Save(Servers.Select(s => s.Config));

    /// <summary>True if any server is running (to warn on close).</summary>
    public bool AnyServerRunning => Servers.Any(s => s.IsRunning);

    /// <summary>Claims being the running copy again; replaced by the tests.</summary>
    internal Action ReacquireInstance { get; set; } = McServerLauncher.Program.ReacquireInstance;

    /// <summary>Stops one server; replaced by the tests.</summary>
    internal Func<ServerViewModel, Task> ShutDownServer { get; set; } = server => server.ShutdownAsync();

    /// <summary>Switches one server on; replaced by the tests.</summary>
    internal Action<ServerViewModel> ActivateServer { get; set; } = server => server.Activate();

    /// <summary>Stops all servers IN PARALLEL and saves when the app closes.</summary>
    /// <returns>False if a server's process is still running afterwards.</returns>
    /// <remarks>
    /// Never throws: each step is tried and what fails is logged, so one server that cannot be
    /// shut down does not leave the list, the console log and the player history unsaved.
    /// </remarks>
    public async Task<bool> ShutdownAllAsync()
    {
        await TryShutdownStep("Discord presence", StopDiscordPresenceAsync);
        // Stop the embedded Playit agent along with the servers.
        await TryShutdownStep("Playit agent", () => Done(PlayitAgentRunner.Shared.Stop));
        await Task.WhenAll(Servers.ToList().Select(server =>
            TryShutdownStep($"server '{server.Name}'", () => ShutDownServer(server))));
        await TryShutdownStep("server list", () => Done(Save));
        // The console log buffers and flushes on a timer; push the tail out before the
        // Environment.Exit that follows every shutdown path.
        await TryShutdownStep("console log", () => Done(ConsoleLogService.Shared.Flush));
        await TryShutdownStep("player history", () => Done(PlayerHistoryStore.FlushAll));
        return !Servers.Any(server => server.IsProcessAlive);

        static Task Done(Action action)
        {
            action();
            return Task.CompletedTask;
        }
    }

    private static async Task TryShutdownStep(string what, Func<Task> step)
    {
        try { await step(); }
        catch (Exception ex) { Safe.Note("Shutdown", what, ex); }
    }

    /// <summary>Switches the servers back on after a shutdown the app did not exit from.</summary>
    internal void ResumeServers()
    {
        foreach (var server in Servers)
            ActivateServer(server);
    }

    /// <summary>
    /// Everything that follows from another server being picked: the panels that were open, what the
    /// detail area shows, and which commands apply.
    /// </summary>
    /// <remarks>
    /// One hook for one event: the generator offers two, and the steps were split between them a
    /// thousand lines apart.
    /// </remarks>
    partial void OnSelectedServerChanged(ServerViewModel? oldValue, ServerViewModel? newValue)
    {
        // Picking a server while the new-server panel is open goes to that server. The unfinished
        // one is kept (see NewServerPanel), not thrown away.
        if (newValue is not null && IsNewServerOpen) IsNewServerOpen = false;

        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(ShowServerDetail));
        OnPropertyChanged(nameof(ShowEmptyState));

        // What it takes on disk is measured when someone looks, not for every server at launch.
        if (newValue is not null) _ = newValue.MeasureDiskAsync();

        // Picking another server leaves the settings that are open — unless something on them is
        // unsaved, and then the list goes back to the server they belong to. Posted, because the
        // list is still in the middle of changing its selection when this runs.
        if (ServerSettingsPanel is { } panel && !ReferenceEquals(panel.Server, newValue))
        {
            if (panel.TryLeave()) CloseSettings();
            else Dispatcher.UIThread.Post(() => SelectedServer = panel.Server);
        }

        RemoveServerCommand.NotifyCanExecuteChanged();
        ConfigureServerCommand.NotifyCanExecuteChanged();
        EditAppearanceCommand.NotifyCanExecuteChanged();
        OpenBackupSettingsCommand.NotifyCanExecuteChanged();
        TestConnectionCommand.NotifyCanExecuteChanged();
    }
}
