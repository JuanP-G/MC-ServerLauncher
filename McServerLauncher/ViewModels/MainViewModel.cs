using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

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

    public ObservableCollection<ServerViewModel> Servers { get; } = new();

    [ObservableProperty]
    private ServerViewModel? _selectedServer;

    public bool HasSelection => SelectedServer is not null;

    /// <summary>The version running, as its release calls it.</summary>
    public string VersionText =>
        Changelog.Format(Changelog.Running());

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
            NewsFeed.OnSectionOpened();
        }
    }

    /// <summary>The right-hand side: the server, the new-server panel or the settings.</summary>
    public DetailAreaViewModel Detail { get; }

    /// <summary>Makes the panels of the detail area; the window says which. Tests set their own.</summary>
    internal IServerPanels? Panels { get; set; }

    private IServerPanels RequiredPanels =>
        Panels ?? throw new InvalidOperationException("MainViewModel.Panels was not set");

    /// <summary>The app's own updates: the banner and the lines in About.</summary>
    public AppUpdateViewModel Updates { get; }

    /// <summary>The looking at the signed notices file.</summary>
    internal NewsFeedWatcher NewsFeed { get; }

    /// <summary>
    /// Whether the strip of an urgent notice is on screen now: there is a notice going on that the user
    /// has not closed, and the place they chose for the strip is the one they are in.
    /// </summary>
    public bool ShowNewsBand => News.HasBand && _appSettings.NewsStrip switch
    {
        NewsStripStyle.Everywhere => true,
        NewsStripStyle.TunnelsOnly => IsTunnelsSection,
        _ => false,
    };

    /// <summary>A setting of the announcements moved: what the section shows follows it, and so does the looking.</summary>
    internal void OnNewsSettingsChanged()
    {
        News.OnSettingsChanged();
        OnPropertyChanged(nameof(ShowNewsBand));
        NewsFeed.ApplySetting();
    }

    /// <summary>The Discord presence, on while the app is.</summary>
    internal DiscordPresenceController Discord { get; }

    /// <summary>The settings screen, which saves as it goes.</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>The player-history settings changed: every server's recorder follows them now.</summary>
    internal void OnHistorySettingsChanged()
    {
        foreach (var server in Servers) server.Players.History.OnSettingsChanged();
    }

    [RelayCommand]
    private void ShowSettings()
    {
        if (!Detail.SettingsLetGo()) return;
        Section = AppSection.Settings;
    }

    /// <summary>
    /// The tunnels screen: the Playit account, every tunnel on it, and what to do about them.
    /// </summary>
    public TunnelsViewModel Tunnels { get; }

    /// <summary>The strip that says what went less than well while connecting Playit.</summary>
    public NoticeViewModel PlayitNotice { get; } = new();

    private void SayPlayitNotes(IReadOnlyList<string> notes) =>
        PlayitNotice.Say(string.Join(Environment.NewLine, notes));

    [RelayCommand]
    private void ShowServers() => Section = AppSection.Servers;

    [RelayCommand]
    private void ShowTunnels()
    {
        if (!Detail.SettingsLetGo()) return;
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
        if (!Detail.SettingsLetGo()) return;
        Section = AppSection.News;
    }

    /// <summary>Opens Settings on the page of the announcements, for the card that points to it.</summary>
    private void ShowNoticeSettings()
    {
        if (!Detail.SettingsLetGo()) return;
        Settings.Page = SettingsPage.News;
        Section = AppSection.Settings;
    }

    [RelayCommand]
    private void ShowAbout()
    {
        if (!Detail.SettingsLetGo()) return;
        Section = AppSection.About;
    }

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
        _storage = new ServerStorageService(dataDir);
        _settings = new AppSettingsService(dataDir);
        PcShutdown = new PcShutdownViewModel(() => Servers.Select(s => s.PcShutdown), TurnOffPcAsync,
            permission: () => AskToPowerOff?.Invoke());
        // Before the list is loaded: loading it picks a server, which the detail area follows.
        Detail = new DetailAreaViewModel(new DetailHost(
            Servers: Servers,
            Selected: () => SelectedServer,
            Select: server => SelectedServer = server,
            ShowServersSection: () => Section = AppSection.Servers,
            Save: Save,
            EnsurePlayitAgent: EnsurePlayitAgentAsync,
            RenameTunnels: (server, oldName) => _ = Tunnels!.RenameTunnelsForServerAsync(server, oldName),
            RefreshTunnels: () => _ = Tunnels!.RefreshAsync(),
            Finish: FinishNewServerAsync),
            () => RequiredPanels);

        Load();
        _appSettings = _settings.Load();
        // The servers were built before the settings were read.
        ShowPlayersAsGrid(_appSettings.PlayersAsGrid);
        SetBanTakesOpAway(_appSettings.BanTakesOpAway);
        Tunnels = new TunnelsViewModel(Servers, _appSettings, _settings, server => Detail.ConfigureServerAsync(server),
            SayPlayitNotes);
        Settings = new SettingsViewModel(this, _appSettings, _settings, ApplyConsoleColours,
            ApplyWindowBehavior);
        Discord = new DiscordPresenceController(_appSettings, _settings, () => Servers,
            found => Settings.SetDiscordFound(found));
        StopDiscord = Discord.StopAsync;
        Updates = new AppUpdateViewModel(new AppUpdateHost(
            ReceiveBetas: () => _appSettings.ReceiveBetas,
            Offer: (version, isBeta) => News!.SetOffer(version, isBeta),
            AnyServerRunning: () => AnyServerRunning,
            ShutdownAll: ShutdownAllAsync,
            ResumeAfterShutdown: ResumeAfterShutdown,
            ReacquireInstance: () => ReacquireInstance()));
        NewsFeed = new NewsFeedWatcher(_appSettings,
            newsFeed ?? new NewsFeedService(dataDir is null ? null : Path.Combine(dataDir, "cache")),
            new NewsWatcherHost(News: () => News!, StripShowing: () => ShowNewsBand, Servers: () => Servers));
        News = new NewsViewModel(_appSettings,
            new NewsState(Path.Combine(dataDir ?? AppPaths.DataDir, "news-state.json")),
            Updates.UpdateNowCommand, () => _settings.Save(_appSettings), ShowNoticeSettings)
        {
            // Which entries are "for you" is decided here, from the servers as they are when the list is built.
            ServersNow = () => Servers
                .Select(s => new ServerFact(s.Config.Name, s.Config.Type.ToString().ToLowerInvariant(),
                    s.Config.CrossplayEnabled, s.Config.PlayitEnabled ? "playit" : null))
                .ToList(),
        };

        // Make the saved preferences the app-wide ones for this session.
        AppPreferences.Publish(_appSettings,
            unreadable: _settings.LastLoadOutcome == AtomicJsonFile.LoadOutcome.Unreadable);
        ApplyConsoleColours();
        ApplyWindowBehavior();

        var saved = _appSettings.Language;
        var code = !string.IsNullOrWhiteSpace(saved) ? saved
            : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        SelectedLanguage = Languages.FirstOrDefault(l => l.Code == code) ?? Languages[0];
        _runningLanguage = SelectedLanguage.Code;
        _languageReady = true;

        News.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(NewsViewModel.HasBand)) OnPropertyChanged(nameof(ShowNewsBand));
        };
    }

    /// <summary>Starts the servers marked to start with the app, one after another.</summary>
    /// <remarks>
    /// In turn, not together: each start takes a backup first, and two of them at the same moment
    /// would read the disk twice over. It also gives the memory out in the order of the list.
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
        PlayitKeys.SetAgentKey(_appSettings.PlayitAgentSecretKey);
        PlayitKeys.SetInstalledKey(_appSettings.PlayitInstalledSecretKey);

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

        Updates.Activate();
        _ = Tunnels.PrefetchAsync();
        _ = Task.Run(() => SelfUpdater.DeleteOldPackages(Path.GetTempPath(), DateTime.UtcNow));
        NewsFeed.Start();
        Discord.Start();
    }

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
        if (await Shell.Dialogs.ConfirmAsync(Localizer.Get("RestartNeeded"), Localizer.Get("Language")))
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
            server.Console.RefreshConsoleColours();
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
    /// <c>MainWindow.Opened</c> can fire again each time the window comes back from the tray, so the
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
    /// What was stopped for an update that failed, or for a computer that would not switch off. The
    /// servers stay stopped: starting them is the user's call. Watching them again is not (wake-on-demand, the Playit state, the tunnel
    /// addresses), and neither are the tunnels: without the agent every one of them is down.
    /// </summary>
    private void ResumeAfterShutdown()
    {
        ResumeServers();
        if (!string.IsNullOrWhiteSpace(_appSettings.PlayitAgentSecretKey))
            _ = PlayitAgentRunner.Shared.StartAsync(_appSettings.PlayitAgentSecretKey);
        Discord.Start();
    }

    [RelayCommand]
    private void OpenLink(string? url) => BrowserLauncher.Open(url);

    /// <summary>Opens the bug form with the version and the system already filled in.</summary>
    [RelayCommand]
    private void ReportIssue() =>
        BrowserLauncher.Open(AppLinks.NewBugReport(VersionText, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName));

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
    /// showing an empty list. Called from MainWindow.Opened, which fires again every time the
    /// window is shown after being hidden (e.g. restoring from the tray), so the
    /// warning is one-shot per session.
    /// </summary>
    public async Task WarnIfServersFileWasCorruptAsync()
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
            await Shell.Dialogs.ShowAsync(Localizer.Format("Msg_FileUnreadableFmt", path),
                Localizer.Get("Title_FileUnreadable"));

        var outcome = _storage.LastLoadOutcome;
        if (outcome is AtomicJsonFile.LoadOutcome.Ok or AtomicJsonFile.LoadOutcome.Unreadable) return;

        var key = outcome == AtomicJsonFile.LoadOutcome.RecoveredFromBackup
            ? "Msg_ServersRecoveredFmt"
            : "Msg_ServersCorruptFmt";
        await Shell.Dialogs.ShowAsync(
            Localizer.Format(key, _storage.QuarantinedFilePath),
            Localizer.Get("Title_ServersDamaged"));
    }

    /// <summary>
    /// Returns the Playit credential used for tunnel management (the per-user agent secret key from
    /// the setup-code flow, or a legacy write key for users who already had one). If none is stored,
    /// runs the setup-code flow. Returns null if the user cancels or the flow is unavailable.
    /// </summary>
    private async Task<string?> EnsurePlayitAgentAsync()
    {
        if (!Shell.Window.Exists) return null;
        // Returns the stored connection if there is one, or runs the "Connect to Playit" flow (paste
        // a setup code) right here — so clicking "Create tunnel" while not connected just works.
        return await PlayitConnection.EnsureAsync(_appSettings, _settings,
            Shell.Dialogs.AskPlayitAccountAsync, SayPlayitNotes);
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
        vm.OpenPlayerLimit = () => Detail.OpenPlayerLimit(vm);
        vm.PcShutdown.ArmedChanged += PcShutdown.ArmedChanged;
        vm.Crossplay.BedrockPortsInUse = () => BedrockPortsOf(vm);
        vm.BedrockPortOwners = () =>
            CrossplayService.BedrockPortOwners(Servers.Select(s => s.Config), vm.Config);
        vm.Players.List.IsGrid = _appSettings?.PlayersAsGrid ?? false;   // null while Load builds the first ones
        vm.Players.List.GridChosen += KeepPlayersAsGrid;
        vm.Players.List.BanTakesOpAway = _appSettings?.BanTakesOpAway ?? false;
        vm.Players.List.BanTakesOpAwayChosen += KeepBanTakesOpAway;
        Servers.Add(vm);
        // A server registered while the app is already running has nobody else to switch it on. The
        // ones Load builds at startup wait for Activate, which reaches all of them at once.
        if (_activated) vm.Activate();
        return vm;
    }

    private void ShowPlayersAsGrid(bool grid)
    {
        foreach (var server in Servers) server.Players.List.IsGrid = grid;
    }

    /// <summary>The user chose rows or cards on one server's players: all of them follow, now and next time.</summary>
    private void KeepPlayersAsGrid(bool grid)
    {
        ShowPlayersAsGrid(grid);
        _appSettings.PlayersAsGrid = grid;
        KeepPlayerChoices();
    }

    private void SetBanTakesOpAway(bool takes)
    {
        foreach (var server in Servers) server.Players.List.BanTakesOpAway = takes;
    }

    /// <summary>What was answered about an operator's rights on banning them is where the next question starts.</summary>
    private void KeepBanTakesOpAway(bool takes)
    {
        SetBanTakesOpAway(takes);
        _appSettings.BanTakesOpAway = takes;
        KeepPlayerChoices();
    }

    private void KeepPlayerChoices()
    {
        try { _settings.Save(_appSettings); }
        catch (Exception ex) { Safe.Note("Players", "a choice made in the Players tab could not be saved", ex); }
    }

    /// <summary>Registers what the panel produced and does what was asked for it.</summary>
    private async Task FinishNewServerAsync(NewServerResult result, bool select)
    {
        var vm = Register(result.Config);
        if (select) SelectedServer = vm;
        Save();

        await NewServerSetup.RunAsync(vm, result, EnsurePlayitAgentAsync, Save);
    }

    /// <summary>Whether a row's own button, or the selection, names a server to act on.</summary>
    private bool CanActOn(ServerViewModel? target) => target is not null || HasSelection;

    /// <summary>A row's button acts on its row: it selects it first, so what happens is on screen.</summary>
    private ServerViewModel? Target(ServerViewModel? target)
    {
        if (target is not null && !ReferenceEquals(target, SelectedServer)) SelectedServer = target;
        return SelectedServer;
    }

    [RelayCommand(CanExecute = nameof(CanActOn))]
    private async Task RemoveServer(ServerViewModel? target)
    {
        // Captured once, and only this from here on. Stopping a running server takes up to a minute
        // (StopTimeout) with the window still usable, and reading SelectedServer again after that removed
        // whichever server had been clicked in the meantime — taking it out of servers.json and
        // leaving it running with nobody watching it.
        // Another server's unsaved settings are not given up for this one.
        if (target is not null && Detail.ServerSettingsPanel is { } open && !ReferenceEquals(open.Server, target)
            && !open.TryLeave())
            return;
        if (Target(target) is not { } server) return;

        var folder = server.Config.FolderPath;
        // Read the ports BEFORE deleting anything (we need them to locate the tunnels).
        var port = new ServerPropertiesService().GetServerPort(server.Config.PropertiesPath);

        // A crossplay server has two: the Java one and the Bedrock one. Forgetting the second
        // leaves an orphan tunnel on the account that nothing will ever clean up.
        var bedrockPort = CrossplayService.EffectiveBedrockPort(server.Config);

        if (await RequiredPanels.AskToDeleteAsync(server.Name, folder) is not { } choice)
            return;

        var name = server.Name;
        var slow = choice.DeleteTunnel || choice.DeleteFiles;
        // Playit can take a while and a world longer: without a word it looks like nothing happened.
        if (slow) SayRemoving(name, "Remove_Working");

        await ForgetServerAsync(server);

        if (choice.DeleteTunnel)
            await RemovedServerLeftovers.DeleteTunnelsAsync(port, bedrockPort, EnsurePlayitAgentAsync);

        if (choice.DeleteFiles)
            await RemovedServerLeftovers.DeleteFolderAsync(folder);

        if (slow) SayRemoving(name, "Remove_Done");
    }

    private static void SayRemoving(string server, string messageKey) =>
        Shell.Popups.Notify(Localizer.Get("Remove_Head"), server, Localizer.Get(messageKey),
            FluentIcons.Common.Icon.Delete, NotificationLevel.Info, NotificationPreferences.Global);

    /// <summary>Stops <paramref name="server"/>, takes it off the list and saves the list.</summary>
    /// <remarks>
    /// The selection only moves if it was on the server being removed: whatever the user picked
    /// while this one was stopping is theirs to keep looking at.
    /// </remarks>
    internal async Task ForgetServerAsync(ServerViewModel server)
    {
        server.PcShutdown.IsArmed = false;
        await server.ShutdownAsync();
        // Its settings go with it, saved or not: there is nothing left to save them into.
        Detail.CloseSettingsOf(server);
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

    /// <summary>Takes the Discord presence off; replaced by the tests.</summary>
    internal Func<Task> StopDiscord { get; set; }

    /// <summary>Switches one server on; replaced by the tests.</summary>
    internal Action<ServerViewModel> ActivateServer { get; set; } = server => server.Activate();

    /// <summary>Stops all servers IN PARALLEL and saves when the app closes.</summary>
    /// <returns>False if a server's process is still running afterwards.</returns>
    /// <remarks>
    /// Never throws: each step is tried and what fails is logged, so one server that cannot be
    /// shut down does not leave the list, the console log and the player history unsaved. The servers
    /// go first: Windows gives an app it is closing about half a minute, and one that has been told to
    /// stop saves its world and exits even if the app does not live to see it.
    /// </remarks>
    public async Task<bool> ShutdownAllAsync()
    {
        PcShutdown.Cancel();   // closing the app, or updating it, is the user being here
        var servers = Task.WhenAll(Servers.ToList().Select(server =>
            TryShutdownStep($"server '{server.Name}'", () => ShutDownServer(server))));
        // Stop the embedded Playit agent along with the servers.
        await TryShutdownStep("Playit agent", () => Done(PlayitAgentRunner.Shared.Stop));
        // Before waiting for anything, in case the app is not left to finish; and again at the end.
        await SaveEverything();
        await TryShutdownStep("Discord presence", StopDiscord);
        await servers;
        await SaveEverything();
        return !Servers.Any(server => server.IsProcessAlive);

        async Task SaveEverything()
        {
            await TryShutdownStep("server list", () => Done(Save));
            // The console log buffers and flushes on a timer; push the tail out before the
            // Environment.Exit that follows every shutdown path.
            await TryShutdownStep("console log", () => Done(ConsoleLogService.Shared.Flush));
            await TryShutdownStep("player history", () => Done(PlayerHistoryStore.FlushAll));
        }

        static Task Done(Action action)
        {
            action();
            return Task.CompletedTask;
        }
    }

    /// <summary>"Switch off the PC when the servers are empty": the last two minutes, and the end.</summary>
    public PcShutdownViewModel PcShutdown { get; }

    /// <summary>
    /// Switches the computer off; null until the app, as it starts, puts the real one in. Nothing that
    /// builds this view model without being the app can switch off the computer it runs on.
    /// </summary>
    internal Func<Task<string?>>? PowerOff { get; set; }

    /// <summary>Asks the system whether it will allow it; null where there is nothing to ask for.</summary>
    internal Func<Task<string?>>? AskToPowerOff { get; set; }

    /// <summary>Ends the process; replaced by the tests.</summary>
    internal Action EndProcess { get; set; } = () => Environment.Exit(0);

    /// <summary>Closes everything as leaving the app does, and then the computer.</summary>
    /// <remarks>
    /// The app goes first and leaves by itself as soon as the system accepts. Waiting to be closed would
    /// have it asked like any other program, and it answers "not yet" (see <c>App.ExitWhenWindowsAsks</c>).
    /// </remarks>
    /// <returns>Why the computer stays on, with the app watching its servers again.</returns>
    private async Task<string?> TurnOffPcAsync()
    {
        var powerOff = PowerOff ?? throw new InvalidOperationException("MainViewModel.PowerOff was not set");

        var refusal = await ShutdownAllAsync() ? await powerOff() : Localizer.Get("Pc_ServerStillOn");
        if (refusal is null) EndProcess();
        else ResumeAfterShutdown();
        return refusal;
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
        Detail.PutAwayDraftFor(newValue);

        OnPropertyChanged(nameof(HasSelection));
        Detail.AnnounceVisibility();

        // What it takes on disk is measured when someone looks, not for every server at launch.
        if (newValue is not null) _ = newValue.Disk.MeasureDiskAsync();

        Detail.LeaveSettingsFor(newValue);

        RemoveServerCommand.NotifyCanExecuteChanged();
        Detail.NotifyCommands();
    }
}
