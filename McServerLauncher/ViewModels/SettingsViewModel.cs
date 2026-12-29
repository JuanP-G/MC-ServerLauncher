using System.IO;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>The pages of the settings screen.</summary>
public enum SettingsPage
{
    General,
    Notifications,
    News,
    Colors,
    Players,
}

/// <summary>One entry of the picker for how the rail marks something unread in Novedades.</summary>
/// <param name="Style">What is stored in the settings.</param>
/// <param name="Name">What the picker says, in the language of the interface.</param>
public record NewsBadgeOption(NewsBadgeStyle Style, string Name);

/// <summary>One entry of the picker for where the strip of an urgent notice shows.</summary>
/// <param name="Style">What is stored in the settings.</param>
/// <param name="Name">What the picker says, in the language of the interface.</param>
public record NewsStripOption(NewsStripStyle Style, string Name);

/// <summary>
/// The settings screen: language, window behaviour, the desktop shortcut, notifications, colours
/// and the player history.
/// </summary>
/// <remarks>
/// <para>
/// It used to be a dialog with Cancel and Save, editing a copy. As a screen of the app it saves as
/// it goes: every change lands in the one <see cref="AppSettings"/> the app runs on and is written
/// to disk straight away, so there is no "did I save that?" and nothing to lose by switching away.
/// </para>
/// <para>
/// The one thing not saved as typed is a colour that is not a colour yet. <c>#E0</c> is what a box
/// holds half way through typing <c>#E05561</c>; written to disk it would come back next launch as
/// a broken value. The box keeps what was typed; the file only ever gets something drawable.
/// </para>
/// </remarks>
public partial class SettingsViewModel : ObservableObject
{
    private static readonly IBrush Good = new ImmutableSolidColorBrush(Color.Parse(NotificationPalette.DefaultSuccess));
    private static readonly IBrush Bad = new ImmutableSolidColorBrush(Color.Parse(NotificationPalette.DefaultError));

    private readonly MainViewModel? _main;
    private readonly AppSettings _settings;
    private readonly AppSettingsService _service;
    private readonly Action _applyConsoleColours;
    private readonly Action _applyWindowBehavior;

    /// <param name="main">For the language, which the main view model already persists; null in
    /// tests.</param>
    /// <param name="settings">The settings the app runs on, edited in place.</param>
    /// <param name="service">Writes them to disk.</param>
    /// <param name="applyConsoleColours">Repaints the consoles after a console colour changes.</param>
    /// <param name="applyWindowBehavior">Applies the tray options after they change.</param>
    public SettingsViewModel(MainViewModel? main, AppSettings settings, AppSettingsService service,
        Action applyConsoleColours, Action applyWindowBehavior)
    {
        _main = main;
        _settings = settings;
        _service = service;
        _applyConsoleColours = applyConsoleColours;
        _applyWindowBehavior = applyWindowBehavior;

        _colorSuccess = settings.Notifications.ColorSuccess;
        _colorInfo = settings.Notifications.ColorInfo;
        _colorWarning = settings.Notifications.ColorWarning;
        _colorError = settings.Notifications.ColorError;
        _consoleChatColor = settings.ConsoleChatColor;
        _consolePlayersColor = settings.ConsolePlayersColor;

        var history = (settings.PlayerHistory ?? new PlayerHistorySettings()).Clamped();
        _historyEnabled = history.Enabled;
        _historyRecordChat = history.RecordChat;
        _historyMaxEvents = history.MaxEventsPerPlayer;
        _historyRetentionDays = history.RetentionDays;
    }

    /// <summary>
    /// Where saving happens. A parameter only so a test can watch it instead of touching the disk.
    /// </summary>
    internal Action<AppSettings>? SaveOverride { get; set; }

    /// <summary>
    /// How the new-server panel shows the person's worlds. Changed there and not in Settings, but kept here
    /// so that there is one writer of the file.
    /// </summary>
    internal bool WorldsAsCards
    {
        get => _settings.WorldsAsCards;
        set
        {
            _settings.WorldsAsCards = value;
            Persist();
        }
    }

    // ---------------------------------------------------------------- pages

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGeneralPage), nameof(IsNotificationsPage), nameof(IsNewsPage),
        nameof(IsColorsPage), nameof(IsPlayersPage))]
    private SettingsPage _page = SettingsPage.General;

    public bool IsGeneralPage => Page == SettingsPage.General;
    public bool IsNotificationsPage => Page == SettingsPage.Notifications;
    public bool IsNewsPage => Page == SettingsPage.News;
    public bool IsColorsPage => Page == SettingsPage.Colors;
    public bool IsPlayersPage => Page == SettingsPage.Players;

    [RelayCommand] private void ShowGeneral() => Page = SettingsPage.General;
    [RelayCommand] private void ShowNotifications() => Page = SettingsPage.Notifications;
    [RelayCommand] private void ShowNews() => Page = SettingsPage.News;
    [RelayCommand] private void ShowColors() => Page = SettingsPage.Colors;

    [RelayCommand]
    private void ShowPlayers()
    {
        Page = SettingsPage.Players;
        _ = MeasureHistoryAsync();   // it grows while servers run
    }

    // ---------------------------------------------------------------- player history

    [ObservableProperty] private bool _historyEnabled;
    [ObservableProperty] private bool _historyRecordChat;
    [ObservableProperty] private decimal _historyMaxEvents;
    [ObservableProperty] private decimal _historyRetentionDays;

    partial void OnHistoryEnabledChanged(bool value) => ApplyHistory();
    partial void OnHistoryRecordChatChanged(bool value) => ApplyHistory();
    partial void OnHistoryMaxEventsChanged(decimal value) => ApplyHistory();
    partial void OnHistoryRetentionDaysChanged(decimal value) => ApplyHistory();

    /// <summary>
    /// How much the player history takes on disk, for every server together; empty until measured.
    /// </summary>
    [ObservableProperty] private string _historySizeText = "";

    /// <summary>Where the size is measured. A seam: a test checks which thread does it.</summary>
    internal Func<long> MeasureHistory { get; set; } = PlayerHistoryStore.SizeOnDisk;

    /// <remarks>
    /// Off the UI thread: it adds up every file of every server's history, and it used to do so
    /// on the UI thread each time the page was opened, from the getter the binding reads.
    /// </remarks>
    internal async Task MeasureHistoryAsync()
    {
        try
        {
            var bytes = await Task.Run(MeasureHistory);
            HistorySizeText = Localizer.Format("History_SizeFmt", ByteSize.Format(bytes));
        }
        catch (Exception ex)
        {
            Safe.Note("history", "measure the history folder", ex);
        }
    }

    /// <summary>
    /// Puts the history settings to work straight away: the app-wide preferences, every server's
    /// recorder, and the file.
    /// </summary>
    private void ApplyHistory()
    {
        _settings.PlayerHistory = new PlayerHistorySettings
        {
            Enabled = HistoryEnabled,
            RecordChat = HistoryRecordChat,
            MaxEventsPerPlayer = (int)HistoryMaxEvents,
            RetentionDays = (int)HistoryRetentionDays,
        }.Clamped();
        AppPreferences.PlayerHistory(_settings);
        _main?.OnHistorySettingsChanged();
        Persist();
    }

    // ---------------------------------------------------------------- general

    public IReadOnlyList<MainViewModel.LanguageOption> Languages =>
        _main?.Languages ?? Array.Empty<MainViewModel.LanguageOption>();

    /// <summary>The main view model already persists the language and offers the restart it needs.</summary>
    public MainViewModel.LanguageOption? SelectedLanguage
    {
        get => _main?.SelectedLanguage;
        set
        {
            if (_main is null || value is null || ReferenceEquals(value, _main.SelectedLanguage)) return;
            _main.SelectedLanguage = value;
            OnPropertyChanged();
        }
    }

    public bool MinimizeToTray
    {
        get => _settings.MinimizeToTray;
        set
        {
            if (_settings.MinimizeToTray == value) return;
            _settings.MinimizeToTray = value;
            _applyWindowBehavior();
            OnPropertyChanged();
            Persist();
        }
    }

    public bool CloseToTray
    {
        get => _settings.CloseToTray;
        set
        {
            if (_settings.CloseToTray == value) return;
            _settings.CloseToTray = value;
            _applyWindowBehavior();
            OnPropertyChanged();
            Persist();
        }
    }

    /// <summary>The card is hidden in a build with no Discord application to speak as.</summary>
    public bool DiscordSupported => DiscordPresenceService.IsAvailable;

    /// <summary>What the last round found; null while the switch is off or before the first one.</summary>
    private bool? _discordFound;

    public string DiscordStatus => _discordFound switch
    {
        true => Localizer.Get("Discord_Found"),
        false => Localizer.Get("Discord_Waiting"),
        null => string.Empty,
    };

    internal void SetDiscordFound(bool? found)
    {
        if (_discordFound == found) return;
        _discordFound = found;
        OnPropertyChanged(nameof(DiscordStatus));
    }

    public bool DiscordPresence
    {
        get => _settings.DiscordPresence;
        set
        {
            if (_settings.DiscordPresence == value) return;
            _settings.DiscordPresence = value;
            OnPropertyChanged();
            Persist();
            _ = _main?.Discord.UpdateAsync();
        }
    }

    // ---------------------------------------------------------------- open at sign-in

    private bool? _openAtLogin;

    /// <summary>Whether this system can open the app at sign-in at all. The card is hidden otherwise.</summary>
    public bool OpenAtLoginSupported => LoginStartupService.IsSupported;

    /// <summary>"Open with Windows" on Windows; "Open at sign-in" elsewhere, where Windows means nothing.</summary>
    public bool IsWindowsSystem => OperatingSystem.IsWindows();

    public string OpenAtLoginTitle => Localizer.Get(OperatingSystem.IsWindows() ? "Boot_TitleWindows" : "Boot_Title");

    /// <summary>
    /// Whether the system opens the app at sign-in. Read from the system the first time it is asked
    /// rather than stored: it can be switched off from outside the app (Task Manager, for one).
    /// </summary>
    public bool OpenAtLogin
    {
        get => _openAtLogin ??= LoginStartupService.IsEnabled();
        set
        {
            if (OpenAtLogin == value) return;
            try
            {
                if (value) LoginStartupService.Enable();
                else LoginStartupService.Disable();
                OpenAtLoginError = "";
            }
            catch (Exception ex)
            {
                OpenAtLoginError = Localizer.Format("Boot_ErrorFmt", ErrorMessages.Describe(ex));
            }
            // What the system now says, not what was asked: a refusal leaves the switch where it was.
            _openAtLogin = LoginStartupService.IsEnabled();
            OnPropertyChanged();
        }
    }

    /// <summary>Why the last change of <see cref="OpenAtLogin"/> did not happen; empty when it did.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpenAtLoginError))]
    private string _openAtLoginError = "";

    public bool HasOpenAtLoginError => OpenAtLoginError.Length > 0;

    /// <summary>Whether the launch at sign-in stays in the tray instead of showing the window.</summary>
    public bool OpenAtLoginHidden
    {
        get => _settings.OpenAtLoginHidden;
        set
        {
            if (_settings.OpenAtLoginHidden == value) return;
            _settings.OpenAtLoginHidden = value;
            OnPropertyChanged();
            Persist();
        }
    }

    /// <summary>Whether the update check offers betas as well as stable versions.</summary>
    /// <remarks>
    /// Asks again straight away, so the answer on screen follows the switch: turning it off takes
    /// back a beta already being offered, and turning it on shows one that is there.
    /// </remarks>
    public bool ReceiveBetas
    {
        get => _settings.ReceiveBetas;
        set
        {
            if (_settings.ReceiveBetas == value) return;
            _settings.ReceiveBetas = value;
            OnPropertyChanged();
            Persist();
            _main?.Updates.OnReceiveBetasChanged();
        }
    }

    /// <summary>Whether the servers may use all the machine's memory but 2 GB, instead of half.</summary>
    /// <remarks>Read at each start: a server already running keeps the ceiling it started with.</remarks>
    public bool DedicatedServerMachine
    {
        get => _settings.DedicatedServerMachine;
        set
        {
            if (_settings.DedicatedServerMachine == value) return;
            _settings.DedicatedServerMachine = value;
            AppPreferences.Memory(_settings);
            OnPropertyChanged();
            Persist();
        }
    }

    /// <summary>Whether the memory agent may hold a server's heap tighter while the PC is short of memory.</summary>
    /// <remarks>Read at each start: a server already running keeps the agent it started with.</remarks>
    public bool MemoryAgentEnabled
    {
        get => _settings.MemoryAgentEnabled;
        set
        {
            if (_settings.MemoryAgentEnabled == value) return;
            _settings.MemoryAgentEnabled = value;
            AppPreferences.Memory(_settings);
            OnPropertyChanged();
            Persist();
        }
    }

    [ObservableProperty]
    private string? _shortcutStatus;

    [ObservableProperty]
    private IBrush? _shortcutStatusBrush;

    /// <summary>
    /// Puts the app on the desktop, and says so next to the button rather than in a dialog.
    /// </summary>
    [RelayCommand]
    private void CreateShortcut()
    {
        try
        {
            var path = DesktopShortcutService.Create();
            ShortcutStatus = Localizer.Format("Shortcut_DoneFmt", Path.GetFileName(path));
            ShortcutStatusBrush = Good;
        }
        catch (Exception ex)
        {
            ShortcutStatus = ErrorMessages.Describe(ex);
            ShortcutStatusBrush = Bad;
        }
    }

    // ---------------------------------------------------------------- notifications

    /// <summary>
    /// The live notification settings: the same object <see cref="NotificationPreferences.Global"/>
    /// points at, so a switch flipped here takes effect on the next notification without any copying.
    /// </summary>
    public NotificationSettings Notifications => _settings.Notifications;

    // ---------------------------------------------------------------- announcements

    /// <summary>
    /// Whether Novedades marks the rail and lets notices speak up. Off, it only lists versions.
    /// </summary>
    public bool ShowAnnouncements
    {
        get => _settings.ShowAnnouncements;
        set
        {
            if (_settings.ShowAnnouncements == value) return;
            _settings.ShowAnnouncements = value;
            OnPropertyChanged();
            Persist();
            _main?.OnNewsSettingsChanged();
        }
    }

    /// <summary>The ways the rail can mark something unread, for the picker.</summary>
    public IReadOnlyList<NewsBadgeOption> BadgeOptions { get; } = new[]
    {
        new NewsBadgeOption(NewsBadgeStyle.Number, Localizer.Get("News_BadgeNumber")),
        new NewsBadgeOption(NewsBadgeStyle.Dot, Localizer.Get("News_BadgeDot")),
        new NewsBadgeOption(NewsBadgeStyle.Pulse, Localizer.Get("News_BadgePulse")),
        new NewsBadgeOption(NewsBadgeStyle.None, Localizer.Get("News_BadgeNone")),
    };

    /// <summary>The way picked. Saved in its own setter: the picker is not one of the switches the view watches.</summary>
    public NewsBadgeOption SelectedBadgeOption
    {
        get => BadgeOptions.FirstOrDefault(o => o.Style == _settings.NewsBadge) ?? BadgeOptions[0];
        set
        {
            if (value is null || value.Style == _settings.NewsBadge) return;
            _settings.NewsBadge = value.Style;
            OnPropertyChanged();
            Persist();
            _main?.OnNewsSettingsChanged();
        }
    }

    /// <summary>The places the strip can show, for the picker.</summary>
    public IReadOnlyList<NewsStripOption> StripOptions { get; } = new[]
    {
        new NewsStripOption(NewsStripStyle.Everywhere, Localizer.Get("News_StripAll")),
        new NewsStripOption(NewsStripStyle.TunnelsOnly, Localizer.Get("News_StripTunnels")),
        new NewsStripOption(NewsStripStyle.None, Localizer.Get("News_StripNone")),
    };

    /// <summary>The place picked. Saved in its own setter, like the badge picker.</summary>
    public NewsStripOption SelectedStripOption
    {
        get => StripOptions.FirstOrDefault(o => o.Style == _settings.NewsStrip) ?? StripOptions[0];
        set
        {
            if (value is null || value.Style == _settings.NewsStrip) return;
            _settings.NewsStrip = value.Style;
            OnPropertyChanged();
            Persist();
            _main?.OnNewsSettingsChanged();
        }
    }

    /// <summary>Whether an incident or a security notice also raises a notification.</summary>
    public bool NewsToast
    {
        get => _settings.NewsToast;
        set
        {
            if (_settings.NewsToast == value) return;
            _settings.NewsToast = value;
            OnPropertyChanged();
            Persist();
            _main?.OnNewsSettingsChanged();
        }
    }

    /// <summary>Whether incidents are listed and announced.</summary>
    public bool NewsIncidents
    {
        get => _settings.NewsIncidents;
        set
        {
            if (_settings.NewsIncidents == value) return;
            _settings.NewsIncidents = value;
            OnPropertyChanged();
            Persist();
            _main?.OnNewsSettingsChanged();
        }
    }

    /// <summary>Whether tips are listed.</summary>
    public bool NewsTips
    {
        get => _settings.NewsTips;
        set
        {
            if (_settings.NewsTips == value) return;
            _settings.NewsTips = value;
            OnPropertyChanged();
            Persist();
            _main?.OnNewsSettingsChanged();
        }
    }

    // ---------------------------------------------------------------- colours

    [ObservableProperty] private string _colorSuccess;
    [ObservableProperty] private string _colorInfo;
    [ObservableProperty] private string _colorWarning;
    [ObservableProperty] private string _colorError;
    [ObservableProperty] private string _consoleChatColor;
    [ObservableProperty] private string _consolePlayersColor;

    partial void OnColorSuccessChanged(string value) => SetLevel(NotificationLevel.Success, value);
    partial void OnColorInfoChanged(string value) => SetLevel(NotificationLevel.Info, value);
    partial void OnColorWarningChanged(string value) => SetLevel(NotificationLevel.Warning, value);
    partial void OnColorErrorChanged(string value) => SetLevel(NotificationLevel.Error, value);

    private void SetLevel(NotificationLevel level, string value)
    {
        if (!NotificationPalette.IsValid(value)) return;
        _settings.Notifications.SetColorFor(level, value.Trim());
        SettleColours(repaintConsoles: false);
    }

    partial void OnConsoleChatColorChanged(string value)
    {
        if (!NotificationPalette.IsValid(value)) return;
        _settings.ConsoleChatColor = value.Trim();
        SettleColours(repaintConsoles: true);
    }

    partial void OnConsolePlayersColorChanged(string value)
    {
        if (!NotificationPalette.IsValid(value)) return;
        _settings.ConsolePlayersColor = value.Trim();
        SettleColours(repaintConsoles: true);
    }

    /// <summary>How long typing in a colour box has to pause before the colour is used and saved.</summary>
    internal static readonly TimeSpan ColourSettle = TimeSpan.FromMilliseconds(500);

    private Avalonia.Threading.DispatcherTimer? _colourTimer;
    private bool _colourPending;
    private bool _repaintPending;

    /// <remarks>
    /// "#1", "#12", "#123"… several of the lengths on the way to a colour are colours already, and
    /// each one repainted every open console and wrote the settings (secrets encrypted again
    /// included) while the user was still typing. The value is kept at once; using and saving it
    /// waits for typing to pause, and leaving the page does it straight away.
    /// </remarks>
    private void SettleColours(bool repaintConsoles)
    {
        _colourPending = true;
        _repaintPending |= repaintConsoles;
        // Left for CommitColours where there is no app window to time it (tests that build only the
        // view model). Asking the dispatcher first would make the caller's thread its owner.
        if (Avalonia.Application.Current is null || !Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
            return;
        if (_colourTimer is null)
        {
            _colourTimer = new Avalonia.Threading.DispatcherTimer(
                Avalonia.Threading.DispatcherPriority.Normal,
                Avalonia.Threading.Dispatcher.UIThread)
            {
                Interval = ColourSettle
            };
            _colourTimer.Tick += (_, _) => CommitColours();
        }
        _colourTimer.Stop();
        _colourTimer.Start();
    }

    /// <summary>Uses and saves the colours typed so far, if any are waiting.</summary>
    internal void CommitColours()
    {
        _colourTimer?.Stop();
        if (!_colourPending) return;
        _colourPending = false;
        if (_repaintPending) _applyConsoleColours();
        _repaintPending = false;
        Persist();
    }

    partial void OnPageChanged(SettingsPage value) => CommitColours();

    /// <summary>
    /// One sample toast per level, drawn with the colours as they are now, so the four can be judged
    /// side by side. Bypasses the enable and window-in-front checks on purpose: it is a preview.
    /// </summary>
    [RelayCommand]
    private void TestNotification()
    {
        foreach (var level in Enum.GetValues<NotificationLevel>())
        {
            var sample = NotificationCatalog.All.FirstOrDefault(x => x.Level == level);
            Shell.Popups.Notify(
                Localizer.Get("Notif_Level" + level),
                Localizer.Get("Notif_UpdateTitle"),
                Localizer.Get("Notif_TestBody"),
                sample?.Icon ?? FluentIcons.Common.Icon.Alert,
                level,
                _settings.Notifications,
                preview: true);
        }
    }

    /// <summary>Puts every colour back to what the app ships with.</summary>
    [RelayCommand]
    private void ResetColors()
    {
        ColorSuccess = NotificationPalette.DefaultSuccess;
        ColorInfo = NotificationPalette.DefaultInfo;
        ColorWarning = NotificationPalette.DefaultWarning;
        ColorError = NotificationPalette.DefaultError;
        ConsoleChatColor = ConsoleColors.DefaultChat;
        ConsolePlayersColor = ConsoleColors.DefaultPlayers;
        CommitColours();   // a button, not typing: nothing to wait for
    }

    // ---------------------------------------------------------------- saving

    /// <summary>Why the settings could not be saved the last time, or null when they were.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSaveProblem))]
    private string? _saveProblem;

    public bool HasSaveProblem => SaveProblem is not null;

    /// <summary>
    /// Writes the settings as they stand. Called after every change, including the notification
    /// switches the view binds straight to the model.
    /// </summary>
    /// <remarks>
    /// Called from the setters of the page, as each thing changes. A write that failed (a full disk,
    /// the file held by another program) used to escape the setter as an unhandled error, and one
    /// skipped because the file could not be read at start was only a line in the log: either way
    /// the page went on looking saved. It now says so at the top, until a save works.
    /// </remarks>
    public void Persist()
    {
        try
        {
            if (SaveOverride is { } save) save(_settings);
            else if (!_service.Save(_settings))
            {
                SaveProblem = Localizer.Get("Settings_NotSavedUnreadable");
                return;
            }
            SaveProblem = null;
        }
        catch (Exception ex)
        {
            SaveProblem = Localizer.Format("Settings_NotSavedFmt", ErrorMessages.Describe(ex));
        }
    }
}
