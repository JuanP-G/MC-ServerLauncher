using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>
/// The tunnels screen: the Playit account, every tunnel on it, and what to do about them.
/// </summary>
/// <remarks>
/// <para>
/// It exists because the account used to be visible only one server at a time, from inside each
/// server, and connecting to it lived at the bottom of Settings. Nobody could see that a tunnel
/// pointed at nothing, or that two servers were fighting for one, because no screen had both lists
/// in front of it. The rules for reading them are <see cref="TunnelInventory"/>; this class only
/// asks the account, shows the answer, and carries out what the person clicks.
/// </para>
/// <para>
/// Nothing destructive happens by itself. The one thing done without asking is renaming a tunnel
/// that still carries the exact name the app gave it, after its server was renamed — and then only
/// that: a name somebody chose is left alone.
/// </para>
/// </remarks>
public partial class TunnelsViewModel : ObservableObject
{
    private static readonly IBrush Green = new ImmutableSolidColorBrush(Color.Parse(NotificationPalette.DefaultSuccess));
    private static readonly IBrush Grey = new ImmutableSolidColorBrush(Color.Parse("#8B949E"));
    private static readonly IBrush Red = new ImmutableSolidColorBrush(Color.Parse(NotificationPalette.DefaultError));
    private static readonly IBrush Amber = new ImmutableSolidColorBrush(Color.Parse(NotificationPalette.DefaultWarning));

    private readonly ObservableCollection<ServerViewModel> _servers;
    private readonly AppSettings _appSettings;
    private readonly AppSettingsService _settingsService;
    private readonly Func<ServerViewModel, Task> _configure;
    private readonly Action<IReadOnlyList<string>> _tell;
    private readonly PlayitApiService _api = new();
    private readonly ServerPropertiesService _props = new();
    private bool _busy;
    private bool _refreshAgain;   // asked while one was running: one more follows

    public TunnelsViewModel(ObservableCollection<ServerViewModel> servers, AppSettings appSettings,
        AppSettingsService settingsService, Func<ServerViewModel, Task> configure,
        Action<IReadOnlyList<string>> tell)
    {
        _tell = tell;
        _servers = servers;
        _appSettings = appSettings;
        _settingsService = settingsService;
        _configure = configure;

        PlayitAgentRunner.Shared.StateChanged += _ => Dispatcher.UIThread.Post(OnAgentsChanged);
        PlayitManager.Shared.StateChanged += _ => Dispatcher.UIThread.Post(OnAgentsChanged);
        Network = new PlayitNetworkViewModel(CopyAsync);
    }

    public ObservableCollection<TunnelRowViewModel> Rows { get; } = new();
    public ObservableCollection<TunnelSuggestionViewModel> Suggestions { get; } = new();

    // ---------------------------------------------------------------- Playit's network

    /// <summary>Playit's regions as seen from here: the line above the table and the page behind it.</summary>
    public PlayitNetworkViewModel Network { get; }

    /// <summary>
    /// Whether the screen shows the network page instead of the account and its tunnels. A page within
    /// this screen, with a way back, rather than a window: everything stays inside the app.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMainPage))]
    private bool _isNetworkPage;

    public bool IsMainPage => !IsNetworkPage;

    [RelayCommand]
    private void OpenNetwork()
    {
        IsNetworkPage = true;
        _ = Network.MeasureIfStaleAsync();
    }

    [RelayCommand]
    private void BackToTunnels() => IsNetworkPage = false;

    /// <summary>
    /// What opening the screen does besides reading the account: back to the main page, and the
    /// network measured if the last measurement is old.
    /// </summary>
    public void OnShown()
    {
        IsNetworkPage = false;
        _ = Network.MeasureIfStaleAsync();
    }

    // ---------------------------------------------------------------- following the account

    /// <summary>How often the table is read again while it is being looked at.</summary>
    internal static readonly TimeSpan FollowInterval = TimeSpan.FromSeconds(8);

    private DispatcherTimer? _follow;
    private string _drawn = "";

    /// <summary>
    /// Reads the account again every few seconds for as long as <paramref name="onScreen"/> says the
    /// table is in front of somebody: a tunnel just made gets its address without a button.
    /// </summary>
    public void Follow(Func<bool> onScreen)
    {
        if (_follow is null)
        {
            _follow = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.UIThread)
            {
                Interval = FollowInterval,
            };
            _follow.Tick += (_, _) =>
            {
                if (!onScreen()) { _follow.Stop(); return; }
                if (Shell.Window.IsHidden) return;
                // Not under somebody typing a name: redrawing the rows would take the box away.
                if (_busy || !IsMainPage || Rows.Any(r => r.IsEditing)) return;
                _ = RefreshAsync();
            };
        }
        _follow.Start();
    }

    // ---------------------------------------------------------------- the account

    // Every way this machine has into the account. Read each time rather than kept: the installed
    // agent can appear or go while the app runs, and the key it holds is cached for a few seconds
    // by the service that reads it, so asking again is cheap.
    private IReadOnlyList<PlayitConnection.Source> Sources() => PlayitConnection.Sources(_appSettings);

    // What the last reading found out about each way in.
    private List<(string, string)> _statuses = new();
    private readonly HashSet<PlayitConnection.SourceKind> _refused = new();
    private readonly Dictionary<string, string> _keyFor = new();
    private List<string> _workingKeys = new();

    // Which of the keys that answered may also change tunnels. Asked without changing anything; see
    // PlayitApiService.CanManageTunnelsAsync. A key not asked yet is given the benefit of the doubt.
    private readonly Dictionary<string, bool> _writable = new();

    private bool CanWrite(string? key) => key is null || !_writable.TryGetValue(key, out var w) || w;

    /// <summary>Whether this tunnel can be changed from here, with the key that read it.</summary>
    private bool CanChange(string? tunnelId) => CanWrite(KeyFor(tunnelId));

    /// <summary>A key that may create tunnels, or null when every key that answered can only read.</summary>
    private string? WritableKey() => _workingKeys.FirstOrDefault(k => CanWrite(k));

    /// <summary>
    /// Changes Playit will not let this app make go through its website, where the account owner can.
    /// </summary>
    internal void OpenWebForChange() => BrowserLauncher.Open(AppLinks.PlayitTunnels);

    private bool IsReadOnly(PlayitConnection.Source source) =>
        _writable.TryGetValue(source.Key, out var w) && !w;

    /// <summary>
    /// True when there is any way into the account: the app's own agent, the installed one, or a saved key.
    /// </summary>
    public bool IsConnected => Sources().Count > 0;
    public bool IsNotConnected => !IsConnected;

    // What the installed Playit last said for itself, when its key cannot be read.
    private InstalledReading _installed = InstalledReading.NotNeeded;

    /// <summary>
    /// Whether there are tunnels to show: read with a key, or told by the installed Playit's service.
    /// </summary>
    public bool CanReadTunnels => IsConnected || ToldTunnels;

    // It answered, or it is off and these are the ones it had.
    private bool ToldTunnels => _installed.Answer == InstalledAnswer.Running || _installed.Tunnels.Count > 0;

    // The user let the app read the installed Playit's key, and it keeps a copy.
    private bool HasKeyCopy => !string.IsNullOrWhiteSpace(_appSettings.PlayitInstalledSecretKey);

    /// <summary>Whether the card has the button that finds out the names, for the rows to mention it.</summary>
    internal bool OffersNames => Card().Lanes.Any(l => l.Actions.Contains(LaneAction.ShowNames));

    private bool UsesAgent => !string.IsNullOrWhiteSpace(_appSettings.PlayitAgentSecretKey);

    // Whether Playit has answered at least once since the app opened. Until it has, a key on disk is
    // only a key: the card says it is checking rather than claiming a connection nobody has tried.
    private bool _hasReading;

    private static readonly IBrush[] LevelBrushes = [Grey, Green, Amber, Red];

    private static IBrush BrushOf(AccountLevel level) => LevelBrushes[(int)level];

    /// <summary>The card as the facts stand now; see <see cref="PlayitAccountStatus"/>.</summary>
    internal AccountCard Card()
    {
        var sources = Sources();
        bool Has(PlayitConnection.SourceKind kind) => sources.Any(s => s.Kind == kind);
        var installed = sources.FirstOrDefault(s => s.Kind == PlayitConnection.SourceKind.InstalledAgent);
        var refused = _refused.Contains(PlayitConnection.SourceKind.InstalledAgent);
        // Asked for want of its key: one found in the user's folder may be an older agent's.
        var asked = _installed.Answer != InstalledAnswer.NotNeeded;

        return PlayitAccountStatus.Build(new PlayitAccountStatus.Input(
            HasAppCode: Has(PlayitConnection.SourceKind.AppAgent),
            Agent: PlayitAgentRunner.Shared.State,
            AgentError: PlayitAgentRunner.Shared.LastError,
            AppRefused: _refused.Contains(PlayitConnection.SourceKind.AppAgent),
            HasInstalledKey: ToldTunnels || (installed is not null && !(asked && refused)),
            ServiceInstalled: PlayitManager.Shared.HasService || PlayitManager.Shared.RunningByHand,
            ServiceState: PlayitManager.Shared.State,
            RunningByHand: PlayitManager.Shared.RunningByHand,
            InstalledRefused: refused && !asked,
            InstalledReadOnly: installed is not null && IsReadOnly(installed),
            InstalledProtected: asked && !HasKeyCopy,
            CanShowNames: asked && PlayitInstalledKey.CanAsk,
            HasKeyCopy: HasKeyCopy,
            Installed: _installed.Answer,
            Found: PlayitManager.Shared.IsInstalled,
            HasSavedKey: Has(PlayitConnection.SourceKind.SavedKey),
            SavedRefused: _refused.Contains(PlayitConnection.SourceKind.SavedKey),
            Checking: sources.Count > 0 && !_hasReading)
        {
            Statuses = _statuses,
        });
    }

    /// <summary>The headline: whether the account is connected and whether any agent is carrying traffic.</summary>
    public string AccountHeadline => Card().Headline;

    /// <summary>The headline's dot: grey with nothing to say, then green, amber or red.</summary>
    public IBrush AccountBrush => BrushOf(Card().Level);

    /// <summary>What Playit says is wrong with the account, shown under the headline.</summary>
    public string AccountNotice => Card().Notice;
    public bool HasAccountNotice => AccountNotice.Length > 0;

    /// <summary>The messages Playit has for the account, each with its way to settle it.</summary>
    public ObservableCollection<TunnelNoticeViewModel> Notices { get; } = new();

    // They change far more slowly than the table, which is read every few seconds.
    private static readonly TimeSpan NoticesTtl = TimeSpan.FromMinutes(5);
    private DateTime _noticesReadUtc = DateTime.MinValue;

    private async Task ReadNoticesAsync(IReadOnlyList<string> keys)
    {
        if (DateTime.UtcNow - _noticesReadUtc < NoticesTtl) return;
        var answers = await Task.WhenAll(keys.Select(key => _api.TryGetNoticesAsync(key)));
        if (answers.All(a => a is null)) return;   // nobody said: keep what is on screen
        _noticesReadUtc = DateTime.UtcNow;
        ShowNotices(answers.Where(a => a is not null).SelectMany(a => a!));
    }

    /// <summary>Public so what the screen looks like can be checked without an account to ask.</summary>
    public void ShowNotices(IEnumerable<PlayitNotice> notices)
    {
        Notices.Clear();
        // Both agents are told what concerns the whole account.
        foreach (var notice in notices.Distinct()) Notices.Add(new TunnelNoticeViewModel(notice));
    }

    /// <summary>One line for each way in, so it is clear which one is in use and in what state.</summary>
    public IReadOnlyList<TunnelLaneViewModel> Lanes =>
        Card().Lanes.Select(l => new TunnelLaneViewModel(l, BrushOf(l.Level), this)).ToList();

    // A row says whether the agent that owns its tunnel is running, so it follows the agents too.
    private void OnAgentsChanged()
    {
        RaiseAccount();
        foreach (var row in Rows) row.RaiseState();
        RaiseSummary();
    }

    private void RaiseAccount()
    {
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(IsNotConnected));
        OnPropertyChanged(nameof(CanReadTunnels));
        OnPropertyChanged(nameof(AccountHeadline));
        OnPropertyChanged(nameof(AccountBrush));
        OnPropertyChanged(nameof(AccountNotice));
        OnPropertyChanged(nameof(HasAccountNotice));
        OnPropertyChanged(nameof(Lanes));
        OnPropertyChanged(nameof(ShowEmpty));
    }

    [RelayCommand]
    private async Task Connect()
    {
        if (!Shell.Window.Exists) return;
        await PlayitConnection.ConnectAsync(_appSettings, _settingsService,
            Shell.Dialogs.AskPlayitAccountAsync, _tell);
        _hasReading = false;   // a new code has not been tried yet
        _noticesReadUtc = DateTime.MinValue;
        RaiseAccount();
        await RefreshAsync();
    }

    [RelayCommand]
    private void Disconnect()
    {
        PlayitConnection.Disconnect(_appSettings, _settingsService);
        _tell([]);   // what was said about that connection no longer applies
        Rows.Clear();
        Suggestions.Clear();
        _statuses.Clear();
        Notices.Clear();
        _noticesReadUtc = DateTime.MinValue;
        _drawn = "";
        Ports = null;
        RaiseSummary();
        RaiseAccount();
        // The installed Playit's tunnels do not depend on the account that was just let go.
        if (ToldTunnels) _ = RefreshAsync();
    }

    [RelayCommand]
    private void RetryAgent()
    {
        if (!string.IsNullOrWhiteSpace(_appSettings.PlayitAgentSecretKey))
            _ = PlayitAgentRunner.Shared.StartAsync(_appSettings.PlayitAgentSecretKey);
    }

    [RelayCommand]
    private async Task ToggleService()
    {
        try
        {
            if (PlayitManager.Shared.IsRunning) await PlayitManager.Shared.StopServiceAsync();
            else await PlayitManager.Shared.StartServiceAsync();
        }
        catch (Exception ex)
        {
            ErrorText = Localizer.Format("Msg_PlayitServiceChangeFail",
                ErrorMessages.Describe(ex));
            RaiseAccount();
            return;   // reading again would take the message away
        }
        RaiseAccount();

        // A service just started takes some seconds to know its tunnels. One whose key can be read is
        // not asked.
        for (var attempt = 0; attempt < ServiceRetries; attempt++)
        {
            await RefreshAsync();
            if (_installed.Answer is not (InstalledAnswer.Silent or InstalledAnswer.Connecting)) return;
            await Task.Delay(ServiceRetryDelay);
        }
    }

    /// <summary>Reads the installed Playit's key, with the user's leave and the system's.</summary>
    [RelayCommand]
    private async Task ShowNames()
    {
        // Said before the system asks: its prompt names a command, not what it is for.
        if (!await Shell.Dialogs.ConfirmAsync(Localizer.Get("Pa_Unlock_Confirm"), Localizer.Get("Pa_Unlock_Title")))
            return;

        try
        {
            ErrorText = null;
            var kept = await PlayitInstalledKey.UnlockAsync(_appSettings, _settingsService, _installed.AgentId,
                PlayitInstalledKey.ReadAsAdministratorAsync, async key => (await _api.GetRunDataAsync(key)).AgentId);
            PlayitKeys.SetInstalledKey(_appSettings.PlayitInstalledSecretKey);
            _tell(kept ? [] : [Localizer.Get("Msg_PlayitKeyNotProtected")]);
        }
        catch (OperationCanceledException) { return; }   // they said no: nothing to report
        catch (Exception ex)
        {
            ErrorText = Localizer.Format("Pa_Unlock_FailFmt", Describe(ex));
            return;   // reading again would take the message away
        }
        RaiseAccount();
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ForgetKey()
    {
        ForgetKeyCopy();
        RaiseAccount();
        await RefreshAsync();
    }

    private void ForgetKeyCopy()
    {
        PlayitInstalledKey.Forget(_appSettings, _settingsService);
        PlayitKeys.SetInstalledKey(null);
        Ports = null;   // read with it; the next reading says them again if another key can
    }

    private const int ServiceRetries = 6;
    private static readonly TimeSpan ServiceRetryDelay = TimeSpan.FromSeconds(3);

    [RelayCommand]
    private void OpenWeb() => BrowserLauncher.Open(AppLinks.PlayitTunnels);

    // ---------------------------------------------------------------- what the account says

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(LastReadText))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LastReadText), nameof(ShowEmpty))]
    private DateTime? _lastRead;

    public bool HasError => !string.IsNullOrEmpty(ErrorText);
    public bool HasSuggestions => Suggestions.Count > 0;

    /// <summary>The table's empty state, shown only once the account has actually answered.</summary>
    public bool ShowEmpty => CanReadTunnels && LastRead is not null && !IsLoading && Rows.Count == 0
        && !HasError;

    public string LastReadText => IsLoading
        ? Localizer.Get("Tun_Loading")
        : LastRead is { } at ? Localizer.Format("Tun_LastReadFmt", at.ToString("t")) : "";

    public bool AllGood => Rows.Count > 0 && Rows.All(r => !r.NeedsAttention)
        && !Suggestions.Any(s => s.IsProblem);

    public string SummaryText => Rows.Count == 0
        ? ""
        : Suggestions.Count(s => s.IsProblem) is var n and > 0
            ? Localizer.Format("Tun_Summary_ProblemsFmt", n)
            : Rows.Count(r => r.IsDown) is var down and > 0
                ? Localizer.Format("Tun_Summary_DownFmt", down)
                : Rows.Count(r => r.IsExpiring) is var expiring and > 0
                    ? Localizer.Format("Tun_Summary_ExpiringFmt", expiring)
                    : Localizer.Get("Tun_Summary_Ok");

    public IBrush SummaryBrush => AllGood ? Green : Amber;

    private void RaiseSummary()
    {
        OnPropertyChanged(nameof(HasSuggestions));
        OnPropertyChanged(nameof(AllGood));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(SummaryBrush));
        OnPropertyChanged(nameof(ShowEmpty));
    }

    /// <summary>Everything the screen needs to know about each server, taken fresh each time.</summary>
    /// <remarks>
    /// Read live rather than kept: servers are added, renamed and have their ports changed while the
    /// app runs, and a snapshot taken at startup would go stale the first time any of that happened.
    /// </remarks>
    private List<ServerPorts> Snapshot() => _servers.Select(s => new ServerPorts(
        s.Config.Id,
        s.Name,
        _props.GetServerPort(s.Config.PropertiesPath),
        CrossplayService.EffectiveBedrockPort(s.Config),
        s.Config.PlayitEnabled, s.Config.BedrockNetherNet)).ToList();

    /// <summary>
    /// Puts a reading of the account on screen: the table, the suggestions and the summary.
    /// </summary>
    /// <remarks>Public so what the screen looks like can be checked without an account to ask.</remarks>
    public void ShowReport(TunnelReport report)
    {
        Rows.Clear();
        // Trouble first: the rows that need a decision should not be the ones scrolled out of sight.
        foreach (var row in report.Rows.OrderBy(r => r.Health == TunnelHealth.Ok)
            .ThenBy(r => r.Tunnel.Name, StringComparer.OrdinalIgnoreCase))
            Rows.Add(new TunnelRowViewModel(this, row, !row.Tunnel.FromService && CanChange(row.Tunnel.Id)));
        Suggestions.Clear();
        foreach (var s in report.Suggestions)
            Suggestions.Add(new TunnelSuggestionViewModel(this, s, CanFixHere(s, report)));

        LastRead = DateTime.Now;
        RaiseSummary();
    }

    /// <summary>What reading the account with every way in came back with.</summary>
    private sealed record Reading(
        List<PlayitTunnel> Tunnels, Dictionary<string, string> KeyFor,
        List<string> WorkingKeys, HashSet<PlayitConnection.SourceKind> Refused, Exception? Error);

    /// <summary>
    /// Asks the account with <em>each</em> way in and puts the answers together.
    /// </summary>
    /// <remarks>
    /// Not just the first that works: the app's agent and one the user installed are different agents
    /// of the same account, and each is told only about its own tunnels. A key that Playit rejects is
    /// noted and the others carry on — one stale key must not hide tunnels another can see. Each
    /// tunnel remembers which key read it, because that is the one to change it with.
    /// <para>
    /// All the ways in are asked at once, not one after the other: each is a round trip to Playit
    /// (and up to three when a key needs another auth scheme), and waiting for them in turn is what
    /// made the screen take seconds to fill the first time. The answers are still put together in
    /// the order of the sources, so which key a tunnel is credited to does not depend on which
    /// answer happened to come back first.
    /// </para>
    /// </remarks>
    private async Task<Reading> ReadAsync()
    {
        var sources = Sources().ToList();
        var asking = PlayitInstalledAgent.ReadAsync();
        AccountPorts? latest = null;
        var statuses = new string[sources.Count];
        var answers = await Task.WhenAll(sources.Select(async (source, index) =>
        {
            try
            {
                var (tunnels, ports, status) = await _api.GetAgentTunnelsAsync(source.Key);
                statuses[index] = status;
                if (ports is not null) latest = ports;   // the limits are the account's, whoever asks
                return ((List<PlayitTunnel>?)tunnels, (Exception?)null);
            }
            catch (Exception ex) { return (null, ex); }
        }));
        var reading = Merge(sources.Zip(answers, (s, a) => (s, a.Item1, a.Item2)).ToList());
        _installed = await asking;
        reading = reading with
        {
            Tunnels = PlayitTunnelCache.With(reading.Tunnels, _installed),
            Error = ErrorWith(reading.Error, _installed, everyKeyRefused: reading.Refused.Count == sources.Count),
        };
        // Not part of the reading: it says nothing about the tunnels. A reading that got nowhere keeps
        // what the last one said.
        if (reading.Error is null)
            _statuses = [.. sources.Select((s, n) => (NameKeyOf(s.Kind), statuses[n] ?? "")),
                ("Pa_Inst_Name", _installed.AccountStatus)];
        Ports = latest ?? Ports;
        _ = ReadPremiumPriceAsync();
        return reading;
    }

    /// <summary>
    /// What is left of a failure once the installed Playit has told its tunnels: they are enough for the
    /// table when Playit refuses every key, and not when one could not be asked, which may hold more.
    /// </summary>
    internal static Exception? ErrorWith(Exception? error, InstalledReading installed, bool everyKeyRefused) =>
        everyKeyRefused && (installed.Answer == InstalledAnswer.Running || installed.Tunnels.Count > 0)
            ? null : error;

    /// <summary>Puts together what each source answered, in the order of the sources.</summary>
    /// <remarks>
    /// The first source to report a tunnel keeps it: seen through two agents is still one tunnel,
    /// and the key that read it first is the one to change it with.
    /// </remarks>
    private static Reading Merge(
        IReadOnlyList<(PlayitConnection.Source Source, List<PlayitTunnel>? Tunnels,
            Exception? Error)> answers)
    {
        var tunnels = new List<PlayitTunnel>();
        var keyFor = new Dictionary<string, string>();
        var working = new List<string>();
        var refused = new HashSet<PlayitConnection.SourceKind>();
        Exception? last = null;

        foreach (var (source, list, error) in answers)
        {
            if (list is null)
            {
                last = error;
                if (error is PlayitApiException { IsAuthError: true }) refused.Add(source.Kind);
                continue;
            }

            working.Add(source.Key);
            foreach (var tunnel in list)
            {
                if (!string.IsNullOrEmpty(tunnel.Id) && keyFor.ContainsKey(tunnel.Id)) continue;
                // Each key answers for one agent only, so the way in says whose tunnel this is.
                tunnels.Add(tunnel with { Owner = OwnerOf(source.Kind) });
                if (!string.IsNullOrEmpty(tunnel.Id)) keyFor[tunnel.Id] = source.Key;
            }
        }

        return new Reading(tunnels, keyFor, working, refused, working.Count == 0 ? last : null);
    }

    private static string NameKeyOf(PlayitConnection.SourceKind kind) => kind switch
    {
        PlayitConnection.SourceKind.AppAgent => "Pa_App_Name",
        PlayitConnection.SourceKind.InstalledAgent => "Pa_Inst_Name",
        _ => "Pa_Saved_Name",
    };

    private static TunnelOwner OwnerOf(PlayitConnection.SourceKind kind) => kind switch
    {
        PlayitConnection.SourceKind.AppAgent => TunnelOwner.App,
        PlayitConnection.SourceKind.InstalledAgent => TunnelOwner.Installed,
        _ => TunnelOwner.Unknown,
    };

    /// <summary>For tests: whose each merged tunnel is.</summary>
    internal static List<TunnelOwner> OwnersForTest(
        IReadOnlyList<(PlayitConnection.Source Source, List<PlayitTunnel>? Tunnels,
            Exception? Error)> answers) => Merge(answers).Tunnels.Select(t => t.Owner).ToList();

    /// <summary>For tests: <see cref="Merge"/> reduced to what it decides.</summary>
    internal static (List<string> TunnelIds, Dictionary<string, string> KeyFor, List<string> Working,
        Exception? Error) MergeForTest(
        IReadOnlyList<(PlayitConnection.Source Source, List<PlayitTunnel>? Tunnels,
            Exception? Error)> answers)
    {
        var r = Merge(answers);
        return (r.Tunnels.Select(t => t.Id).ToList(), r.KeyFor, r.WorkingKeys, r.Error);
    }

    /// <summary>The account's port limits, from the last reading that said.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PortsText), nameof(HasPorts), nameof(PortsBrush), nameof(OfferPremium))]
    private AccountPorts? _ports;

    public bool HasPorts => Ports is { Tcp.Allowed: > 0 };

    public string PortsText => Ports is { } p
        ? Localizer.Format("Tun_PortsFmt", p.Tcp.Wanted, p.Tcp.Allowed, p.Udp.Wanted, p.Udp.Allowed)
        : "";

    public IBrush PortsBrush => Ports is { } p && (p.Tcp.IsFull || p.Udp.IsFull) ? Amber : Grey;

    /// <summary>Offered only when the account has run out of ports.</summary>
    public bool OfferPremium => Ports is { } p && (p.Tcp.IsFull || p.Udp.IsFull);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PremiumText))]
    private PlayitPremium.Price? _premiumPrice;

    public string PremiumText => PremiumPrice is { } price
        ? Localizer.Format("Tun_PremiumPriceFmt", price.Text)
        : Localizer.Get("Tun_Premium");

    [RelayCommand]
    private void OpenPremium() => BrowserLauncher.Open(AppLinks.PlayitUpgrade);

    private async Task ReadPremiumPriceAsync()
    {
        if (OfferPremium) PremiumPrice = await PlayitPremium.TryGetAsync();
    }

    /// <summary>Says there is no room, on this screen, before asking for a tunnel that would not fit.</summary>
    private bool NoRoomFor(bool udp)
    {
        if ((udp ? Ports?.Udp : Ports?.Tcp) is not { IsFull: true } full) return false;
        ErrorText = PlayitApiService.PortLimitMessage(udp ? "udp" : "tcp", full);
        return true;
    }

    /// <summary>What to tell a person about a failure, rather than what the API said.</summary>
    /// <remarks>
    /// A refused key means something different when it was trying to change the account: the key
    /// works, it just may not write. Everything else is <see cref="ErrorMessages.Describe(Exception)"/>.
    /// </remarks>
    private static string Describe(Exception? ex, bool write = false) => ex switch
    {
        null => "",
        PlayitApiException { IsAuthError: true, IsReadOnlyRefusal: false } when write =>
            Localizer.Get("Tun_Err_NoPermission"),
        _ => ErrorMessages.Describe(ex),
    };

    /// <summary>Whether a suggestion can be carried out from here, or only on playit.gg.</summary>
    private bool CanFixHere(TunnelSuggestion s, TunnelReport report) => s.Kind switch
    {
        TunnelSuggestionKind.DeleteOrphan or TunnelSuggestionKind.DeleteDuplicate
            or TunnelSuggestionKind.DeleteLegacyBedrock => CanChange(s.TunnelId)
                && !report.Rows.Any(r => r.Tunnel.FromService && r.Tunnel.Id == s.TunnelId),
        TunnelSuggestionKind.CreateJava or TunnelSuggestionKind.CreateBedrock => WritableKey() is not null,
        _ => true,   // a shared port is fixed on this machine, not in the account
    };

    /// <summary>How long after the app opens the account is read for the first time.</summary>
    internal static readonly TimeSpan PrefetchDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Reads the account once, shortly after the app opens, so the screen is already filled the first
    /// time it is shown.
    /// </summary>
    /// <remarks>
    /// Without it, opening Túneles was the moment the first request left, and the table stayed empty
    /// for as long as Playit took to answer. A short wait first keeps it out of the way of the start
    /// itself. It is one reading, not a timer: after this the screen reads again only when opened,
    /// showing the last reading straight away while the new one comes in.
    /// </remarks>
    public async Task PrefetchAsync()
    {
        await Task.Delay(PrefetchDelay);
        if (LastRead is null) await RefreshAsync();
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        PlayitManager.Shared.RefreshState();   // whether the installed service is on, before the card says
        RaiseAccount();
        if (!IsConnected)
        {
            // Installed and stopped raises no change event, so the card is drawn again once it is known.
            await PlayitManager.Shared.RefreshStateAsync(force: true);
            _installed = await PlayitInstalledAgent.ReadAsync();
            RaiseAccount();
            if (!CanReadTunnels)
            {
                // Its tunnels were on screen and it has been stopped since.
                Rows.Clear();
                Suggestions.Clear();
                _drawn = "";
                RaiseSummary();
                return;
            }
        }
        if (_busy) { _refreshAgain = true; return; }

        _busy = true;
        IsLoading = true;
        ErrorText = null;
        try
        {
            var reading = await ReadAsync();
            if (PlayitInstalledKey.IsStale(_appSettings,
                    reading.Refused.Contains(PlayitConnection.SourceKind.InstalledAgent), _installed.AgentId))
            {
                // Playit was linked again: the button to read the new key comes back.
                ForgetKeyCopy();
                reading = await ReadAsync();
            }

            _refused.Clear();
            foreach (var kind in reading.Refused) _refused.Add(kind);
            _keyFor.Clear();
            foreach (var (id, key) in reading.KeyFor) _keyFor[id] = key;
            _workingKeys = reading.WorkingKeys;
            _ = ReadNoticesAsync(_workingKeys.ToList());   // not waited for: the table comes first
            // At once too, for the same reason as the reading (cached after the first time anyway).
            var probes = await Task.WhenAll(_workingKeys.Select(async key
                => (key, writable: await _api.CanManageTunnelsAsync(key))));
            foreach (var (key, writable) in probes)
                if (writable is { } w) _writable[key] = w;

            if (reading.Error is not null)
            {
                // Nothing could be read: say why, and leave the table as it was rather than empty,
                // which would read as "you have no tunnels".
                ErrorText = Describe(reading.Error);
                return;
            }

            // Before the rows are drawn: until asked, the installed service counts as stopped.
            await PlayitManager.Shared.RefreshStateAsync(force: true);

            var tunnels = _renames.Apply(reading.Tunnels, DateTime.UtcNow);
            var servers = Snapshot();
            // Nothing new: keep the rows as they are, and leave the server cards alone.
            var drawing = string.Join("|", tunnels) + string.Join("|", servers) + _installed.IsPartial;
            if (drawing == _drawn && Rows.Count > 0)
            {
                LastRead = DateTime.Now;
                return;
            }
            ShowReport(TunnelInventory.Build(tunnels, servers, _installed.IsPartial));
            _drawn = drawing;

            // The one thing synced without asking: each server's remembered address follows what the
            // account says. The servers already do this every 30 s; doing it now means a change made
            // here shows up on the server card straight away instead of up to half a minute later.
            PlayitTunnelCache.Invalidate();
            foreach (var server in _servers) _ = server.RefreshTunnelInfoAsync();
        }
        catch (Exception ex)
        {
            ErrorText = Describe(ex);
        }
        finally
        {
            IsLoading = false;
            _busy = false;
            _hasReading = true;   // answered or failed, the checking is over
            RaiseAccount();
            RaiseSummary();

            // The button pressed during an automatic reading used to do nothing visible.
            if (_refreshAgain)
            {
                _refreshAgain = false;
                _ = RefreshAsync();
            }
        }
    }

    // ---------------------------------------------------------------- what the person asks for

    /// <summary>
    /// The key that can change this tunnel: the one that read it, else the first that works.
    /// </summary>
    private string? KeyFor(string? tunnelId) =>
        tunnelId is not null && _keyFor.TryGetValue(tunnelId, out var key)
            ? key
            : _workingKeys.FirstOrDefault() ?? Sources().FirstOrDefault()?.Key;

    /// <summary>
    /// Runs a change against the account and reads the result back, reporting a failure on screen.
    /// </summary>
    private async Task ChangeAsync(Func<string, Task> change, string? tunnelId = null)
    {
        if (KeyFor(tunnelId) is not { } key) return;

        try
        {
            ErrorText = null;
            await change(key);
        }
        catch (Exception ex)
        {
            ErrorText = Describe(ex, write: true);
        }
        await RefreshAsync();
    }

    // Renames Playit has accepted and its next replies may not show yet.
    private readonly RecentRenames _renames = new();

    internal Task RenameAsync(string tunnelId, string oldName, string name) =>
        ChangeAsync(async key =>
        {
            try
            {
                await _api.RenameTunnelAsync(key, tunnelId, name);
                _renames.Add(tunnelId, oldName, name.Trim(), DateTime.UtcNow);
            }
            catch (PlayitApiException ex)
            {
                // Said as what to do next, not as what the API said: renaming is the one change here
                // that a key may be refused for even though it can read, and playit.gg can always do it.
                throw new UserFacingException(
                    Localizer.Format("Tun_RenameFailFmt", Describe(ex, write: true)), ex);
            }
        }, tunnelId);

    internal async Task SetEnabledAsync(string tunnelId, string name, bool enabled)
    {
        // Switching off drops whoever is playing through it, so it is asked; switching on is not.
        if (!enabled && !await Shell.Dialogs.ConfirmAsync(
                Localizer.Format("Tun_DisableConfirmFmt", name),
                Localizer.Get("Title_DisableTunnel")))
            return;

        await ChangeAsync(key => _api.SetTunnelEnabledAsync(key, tunnelId, enabled), tunnelId);
    }

    internal async Task DeleteAsync(string tunnelId, string name)
    {
        if (!await Shell.Dialogs.ConfirmAsync(
                Localizer.Format("Tun_DeleteConfirmFmt", name),
                Localizer.Get("Title_DeleteTunnel")))
            return;

        await ChangeAsync(key => _api.DeleteTunnelAsync(key, tunnelId), tunnelId);
    }

    internal async Task CopyAsync(string text)
    {
        if (string.IsNullOrEmpty(text) || text == "—") return;
        await Shell.Window.CopyAsync(text);
    }

    internal async Task ApplyAsync(TunnelSuggestion suggestion)
    {
        var server = suggestion.ServerId is null ? null
            : _servers.FirstOrDefault(s => s.Config.Id == suggestion.ServerId);

        switch (suggestion.Kind)
        {
            case TunnelSuggestionKind.DeleteOrphan:
            case TunnelSuggestionKind.DeleteDuplicate:
            case TunnelSuggestionKind.DeleteLegacyBedrock:
                if (suggestion.TunnelId is { } id) await DeleteAsync(id, suggestion.Subject);
                break;

            case TunnelSuggestionKind.SharedPort when suggestion.Udp:
                // The Bedrock port lives in servers.json and Geyser's config, not in server.properties,
                // and any free port will do: nothing about it is the owner's choice to make here.
                if (server is not null)
                    await ChangeAsync(_ => server.Crossplay.MoveBedrockPortAsync(WritableKey()));
                break;

            case TunnelSuggestionKind.SharedPort:
                // A Java port is the server's own setting, and the owner may care which number it is:
                // open the server's configuration instead of picking one for them.
                if (server is not null)
                {
                    await _configure(server);
                    await RefreshAsync();
                }
                break;

            case TunnelSuggestionKind.CreateJava:
                if (NoRoomFor(udp: false)) break;
                if (server is not null && WritableKey() is { } javaKey)
                    await ChangeAsync(_ => server.Tunnel.CreateTunnelAsync(javaKey));
                break;

            case TunnelSuggestionKind.CreateBedrock:
                if (NoRoomFor(udp: true)) break;
                if (server is not null && WritableKey() is { } bedrockKey)
                    await ChangeAsync(_ => server.Crossplay.CreateBedrockTunnelAsync(bedrockKey));
                break;

        }
    }

    // ---------------------------------------------------------------- following a renamed server

    /// <summary>
    /// After a server was renamed, gives its tunnels the matching name — those that still carry the
    /// name the app gave them. Quiet: it reports in that server's console and never opens a dialog.
    /// </summary>
    public async Task RenameTunnelsForServerAsync(ServerViewModel server, string oldName)
    {
        if (string.Equals(oldName, server.Name, StringComparison.Ordinal)) return;
        if (!IsConnected) return;

        try
        {
            var reading = await ReadAsync();
            var all = Snapshot();
            var me = all.FirstOrDefault(s => s.Id == server.Config.Id);
            if (me is null) return;

            var renames = TunnelInventory.RenamesFor(me, oldName, reading.Tunnels, all);
            foreach (var (tunnelId, newName) in renames)
            {
                var before = reading.Tunnels.First(t => t.Id == tunnelId).Name;
                if (await _api.CanManageTunnelsAsync(reading.KeyFor[tunnelId]) == false)
                {
                    server.LogLauncher(Localizer.Format("Tun_AutoRenameReadOnlyFmt", before,
                        newName));
                    continue;
                }
                try
                {
                    await _api.RenameTunnelAsync(reading.KeyFor[tunnelId], tunnelId, newName);
                    server.LogLauncher(Localizer.Format("Tun_AutoRenamedFmt", before, newName));
                }
                catch (Exception ex)
                {
                    server.LogLauncher(Localizer.Format("Tun_AutoRenameFailFmt", before,
                        Describe(ex, write: true)));
                }
            }

            if (renames.Count > 0) await RefreshAsync();
        }
        catch
        {
            // No connection, or the account would not say: the tunnels keep their old names, which
            // still work. Not worth interrupting a rename for.
        }
    }
}
