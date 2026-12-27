using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using FluentIcons.Avalonia;
using FluentIcons.Common;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views.ServerSettings;

namespace McServerLauncher.Views;

/// <summary>
/// A server's settings, in the window: every page of them behind one index, saved together from a
/// bar that only shows while something is unsaved.
/// </summary>
/// <remarks>
/// <para>
/// It replaces three dialogs that overlapped — the edit dialog, the <c>server.properties</c> editor
/// and the card's appearance editor — two of which had the name and two the MOTD. Each page is a
/// control of its own under <c>Views/ServerSettings</c>; they all edit one
/// <see cref="ServerSettingsDraft"/>, and nothing reaches the server until Save.
/// </para>
/// <para>
/// The pages are made the first time they are shown. Most of them cost nothing, but the type page
/// reaches the network for the list of versions, and a page nobody opens should not.
/// </para>
/// <para>
/// Leaving with something unsaved is not allowed, and is not asked about in a window either:
/// <see cref="TryLeave"/> refuses and makes the bar say why. Saving or discarding is one click away
/// on that same bar.
/// </para>
/// </remarks>
public partial class ServerSettingsView : UserControl, IServerSettingsPanel
{
    /// <summary>Below this width the index turns into a strip of chips above the page.</summary>
    private const double NarrowWidth = 640;

    private readonly ServerSettingsDraft _draft;
    private readonly Dictionary<ServerSettingsPage, Control> _sections = new();
    private readonly Dictionary<ServerSettingsPage,
        (Button Nav, ToggleButton Chip, Control Dot, Control ChipDot)> _items = new();
    private bool _nudged;
    private bool _closeHeld;
    private bool _saving;
    private bool _detached;

    /// <summary>
    /// True once a close of the window has put these unsaved settings on screen, until they are
    /// saved or thrown away. A second close then goes ahead; new unsaved settings are held again.
    /// </summary>
    /// <remarks>
    /// Not while they are being saved: closing then would leave the files written and the server's own
    /// config without its half.
    /// </remarks>
    public bool CloseHeld => _closeHeld && !_saving;
    private bool _wasRunning;
    private string? _problem;

    /// <summary>The server these are the settings of.</summary>
    public ServerViewModel Server { get; }

    /// <summary>The page on screen.</summary>
    public ServerSettingsPage Page { get; private set; }

    /// <summary>True while something on any page is unsaved.</summary>
    public bool IsDirty => _draft.IsDirty;

    /// <summary>Raised when the back button is pressed with nothing unsaved.</summary>
    public event Action? Closed;

    /// <summary>Raised after a save, with what it changed.</summary>
    public event Action<ServerSettingsSaved>? Saved;

    /// <summary>Raised once a loader install has changed the live config and the disk.</summary>
    public event Action? LoaderInstalled;

    /// <summary>Raised with a Horizon build this server no longer uses.</summary>
    public event Action<string>? HorizonBuildDropped;

    /// <summary>Raised once this server's player history has been forgotten.</summary>
    public event Action? HistoryCleared;

    // Parameterless constructor for the Avalonia XAML loader / designer only.
    public ServerSettingsView() : this(new ServerViewModel(new ServerConfig()), ServerSettingsPage.Game) { }

    /// <param name="server">The server to configure.</param>
    /// <param name="page">The page to open on.</param>
    /// <param name="portOwners">Whose is a port, when another server already has it.</param>
    public ServerSettingsView(ServerViewModel server, ServerSettingsPage page, PortOwners? portOwners = null)
    {
        InitializeComponent();
        Server = server;
        DataContext = server;
        _draft = new ServerSettingsDraft(server.Config, portOwners, server.Properties);

        BuildIndex();
        _draft.Changed += () =>
        {
            // Whatever stopped the last save may be what was just changed.
            _problem = null;
            Refresh();
        };
        _draft.ChangedOutside += ReloadSections;
        _wasRunning = server.IsRunning;
        Server.PropertyChanged += OnServerChanged;
        SizeChanged += (_, e) => ApplyWidth(e.NewSize.Width);

        Show(ServerSettingsPages.Offered(page, server.Config.Type));
        Refresh();
    }

    /// <summary>Stops following the server: the page is closed.</summary>
    public void Detach()
    {
        _detached = true;
        _draft.Detach();
        Server.PropertyChanged -= OnServerChanged;
    }

    // Starting or stopping the server changes what the bar and the Appearance preview say. Only on a
    // real change, and only those two: reloading a page puts its text back and moves the caret of
    // whoever is typing in it.
    private void OnServerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ServerViewModel.IsRunning) || Server.IsRunning == _wasRunning) return;
        _wasRunning = Server.IsRunning;
        if (_sections.TryGetValue(ServerSettingsPage.Appearance, out var appearance))
            ((IServerSettingsSection)appearance).Reload();
        Refresh();
    }

    /// <summary>The draft the pages edit. For tests, and for nothing else.</summary>
    internal ServerSettingsDraft Draft => _draft;

    /// <summary>The control behind <paramref name="page"/>, made now if it has not been shown yet.</summary>
    internal Control Section(ServerSettingsPage page)
    {
        if (_sections.TryGetValue(page, out var made)) return made;

        Control section = page switch
        {
            ServerSettingsPage.Appearance => new AppearanceSection(_draft, () => Server.IsRunning),
            // Bedrock's pages: the same places in the index, with that game's settings in them.
            ServerSettingsPage.Game or ServerSettingsPage.Protection
                when ServerTypeCatalog.IsBedrock(Server.Config.Type) => new BedrockSection(_draft, page, Server),
            ServerSettingsPage.Game => new GameSection(_draft),
            ServerSettingsPage.World => new WorldSection(_draft, Server),
            ServerSettingsPage.Protection => new ProtectionSection(_draft),
            ServerSettingsPage.Loader => Loader(),
            ServerSettingsPage.Performance => new PerformanceSection(_draft),
            ServerSettingsPage.Network => new NetworkSection(_draft, Server.ConnectionTest, Server),
            ServerSettingsPage.Crossplay => new CrossplaySection(_draft),
            ServerSettingsPage.Power => new PowerSection(_draft),
            ServerSettingsPage.Backups => new BackupsSection(_draft),
            ServerSettingsPage.Notifications => new NotificationsSection(_draft),
            ServerSettingsPage.Storage => new StorageSection(Server),
            ServerSettingsPage.Advanced => Advanced(),
            _ => throw new ArgumentOutOfRangeException(nameof(page)),
        };
        _sections[page] = section;
        return section;
    }

    private LoaderSection Loader()
    {
        var loader = new LoaderSection(_draft, Server);
        loader.Installed += () =>
        {
            // The install wrote these into the live config; the page takes them as saved, and
            // every page that depends on the type looks again.
            _draft.Adopt(LoaderSection.InstalledFields);
            ReloadSections();
            LoaderInstalled?.Invoke();
        };
        loader.BuildDropped += tag => HorizonBuildDropped?.Invoke(tag);
        return loader;
    }

    private AdvancedSection Advanced()
    {
        var advanced = new AdvancedSection(_draft);
        advanced.HistoryCleared += () => HistoryCleared?.Invoke();
        return advanced;
    }

    // ---------------------------------------------------------------- navigation

    /// <summary>Puts <paramref name="page"/> on screen.</summary>
    public void Show(ServerSettingsPage page)
    {
        Page = page;
        var info = ServerSettingsPages.For(page);
        PageTitle.Text = Localizer.Get(info.Title);
        PageHint.Text = Localizer.Get(ServerSettingsPages.HintFor(info, Server.Config.Type));
        SectionHost.Content = Section(page);
        PageScroller.Offset = default;

        foreach (var (p, item) in _items)
        {
            item.Nav.Classes.Set("on", p == page);
            item.Chip.IsChecked = p == page;
        }
        if (_items.TryGetValue(page, out var current)) current.Chip.BringIntoView();
    }

    /// <summary>
    /// True when the page can be left; otherwise the bar says it cannot, and why.
    /// </summary>
    public bool TryLeave()
    {
        if (LoaderBusy())
        {
            ShowBarProblem(Localizer.Get("Loader_StillInstalling"));
            return false;
        }
        if (!IsDirty && !_saving) return true;
        Nudge();
        return false;
    }

    /// <summary>An install on the Loader page is still writing into the server's folder.</summary>
    /// <remarks>
    /// Leaving would leave it running unseen, with its failures on a page nobody can open again — a
    /// new one would let a second install into the same folder. Saving would copy a folder or a
    /// Java path into the live config under it.
    /// </remarks>
    private bool LoaderBusy() =>
        _sections.TryGetValue(ServerSettingsPage.Loader, out var loader)
        && loader is LoaderSection { IsBusy: true };

    /// <summary>Holds a close of the window once for these unsaved settings, and says so.</summary>
    public void HoldClose()
    {
        _closeHeld = true;
        Nudge();
    }

    /// <summary>Makes the bar say that the unsaved changes are what is in the way.</summary>
    public void Nudge()
    {
        _nudged = true;
        Refresh();
    }

    private void BuildIndex()
    {
        var type = Server.Config.Type;
        // A heading whose first page is not offered still has to be shown, over the next page that is.
        string? pendingGroup = null;

        foreach (var row in ServerSettingsPages.All)
        {
            if (!ServerSettingsPages.IsOffered(row.Page, type))
            {
                // The nearest heading wins: two hidden pages in a row leave the second one's.
                pendingGroup = row.Group ?? pendingGroup;
                continue;
            }

            var info = row.Group is null && pendingGroup is not null ? row with { Group = pendingGroup } : row;
            pendingGroup = null;

            if (info.Group is not null)
                PageItems.Children.Add(new TextBlock
                {
                    Classes = { "group" },
                    Text = info.Group.Length > 0 ? Localizer.Get(info.Group) : string.Empty,
                    IsVisible = info.Group.Length > 0,
                });
            // The last page stands alone: a gap above it instead of a heading.
            if (info.Group == string.Empty)
                PageItems.Children.Add(new Border { Height = 10 });

            var dot = Dot();
            var nav = new Button
            {
                Classes = { "page" },
                Content = Row(info, dot, chip: false),
                [ToolTip.TipProperty] = Localizer.Get(ServerSettingsPages.HintFor(info, Server.Config.Type)),
            };
            nav.Click += (_, _) => Show(info.Page);
            PageItems.Children.Add(nav);

            var chipDot = Dot();
            var chip = new ToggleButton { Classes = { "chip" }, Content = Row(info, chipDot, chip: true) };
            chip.Click += (_, _) => Show(info.Page);
            ChipItems.Children.Add(chip);

            _items[info.Page] = (nav, chip, dot, chipDot);
        }

        // After the items: the marker follows the children the host has when it is given it.
        Marker.Host = PageItems;
    }

    private static Control Row(ServerSettingsPageInfo info, Control dot, bool chip)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = chip ? 5 : 8 };
        if (!chip) row.Children.Add(new FluentIcon { Icon = info.Icon, FontSize = 16 });
        row.Children.Add(new TextBlock
        {
            Text = Localizer.Get(info.Title),
            VerticalAlignment = VerticalAlignment.Center
        });
        row.Children.Add(dot);
        return row;
    }

    // Says a page has something unsaved, beside its name.
    private Control Dot()
    {
        var dot = new Ellipse
        {
            Width = 7,
            Height = 7,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false
        };
        dot.Bind(Shape.FillProperty, this.GetResourceObservable("SemanticWarn"));
        return dot;
    }

    private void ApplyWidth(double width)
    {
        var narrow = width < NarrowWidth;
        Classes.Set("narrow", narrow);
        Index.IsVisible = !narrow;
        ChipStrip.IsVisible = narrow;
    }

    // ---------------------------------------------------------------- the bar

    private void Refresh()
    {
        var dirty = _draft.IsDirty;
        if (!dirty) _nudged = _closeHeld = false;

        foreach (var (page, item) in _items)
            item.Dot.IsVisible = item.ChipDot.IsVisible = _draft.IsPageDirty(page);

        // A problem shows the bar on its own too: one found after the page was saved (servers.json
        // could not be written) leaves nothing unsaved, and Save is how it is tried again.
        SaveBar.IsVisible = dirty || _problem is not null;
        SaveBar.Classes.Set("nudged", _nudged);
        SaveBarText.Text = Localizer.Get(_saving ? "Sset_Saving"
            : _nudged ? "Sset_LeaveBlocked"
            : dirty ? "Sset_Unsaved"
            : "Sset_SaveUnfinished");   // saved, but what follows the save did not finish

        var hint = _problem ?? (Server.IsRunning ? Localizer.Get("Sset_UnsavedRestart") : null);
        SaveBarHint.Text = hint;
        SaveBarHint.IsVisible = hint is not null;
        SaveBarHint.Classes.Set("error", _problem is not null);
    }

    private void ShowBarProblem(string? text)
    {
        _problem = text;
        Refresh();
    }

    /// <summary>Says on the bar that something after the save itself went wrong.</summary>
    public void ReportProblem(string text) => ShowBarProblem(text);

    /// <summary>Locks the page while it is being saved, and says so on the bar.</summary>
    private void SetSaving(bool saving)
    {
        _saving = saving;
        SectionHost.IsEnabled = SaveButton.IsEnabled = DiscardButton.IsEnabled = !saving;
        Refresh();
    }

    private async void Save_Click(object? sender, RoutedEventArgs e) => await SaveAsync();

    /// <summary>
    /// Checks every page and writes what changed. Returns false when nothing could be saved, or when a
    /// save is already running.
    /// </summary>
    /// <remarks>
    /// It ends before returning except on a Horizon server, whose settings another program writes. The
    /// page stays locked until then: a second save, a Discard or a change half way would be lost or would
    /// reach the server unchecked.
    /// </remarks>
    internal async Task<bool> SaveAsync()
    {
        if (_saving) return false;

        foreach (var section in _sections.Values.OfType<IServerSettingsSection>()) section.ShowError(null);
        ShowBarProblem(null);

        if (LoaderBusy())
        {
            ShowBarProblem(Localizer.Get("Loader_StillInstalling"));
            return false;
        }

        var problems = _draft.Validate();
        if (problems.Count > 0)
        {
            foreach (var problem in problems)
                ((IServerSettingsSection)Section(problem.Page)).ShowError(problem.Message, problem.Field);
            Show(problems[0].Page);
            ShowBarProblem(Localizer.Get("Sset_FixErrors"));
            return false;
        }

        ServerSettingsSaved? saved = null;
        string? failure = null;
        SetSaving(true);
        try
        {
            saved = await _draft.ApplyAsync();
        }
        catch (Exception ex)
        {
            failure = Localizer.Format("Msg_ConfigSaveError", ErrorMessages.Describe(ex));
        }
        finally
        {
            SetSaving(false);
        }

        if (saved is null)
        {
            ShowBarProblem(failure);
            return false;
        }

        // The server was removed meanwhile: what follows a save would be done to one that is gone.
        if (_detached) return true;

        ReloadSections();
        Saved?.Invoke(saved);
        return true;
    }

    private void Discard_Click(object? sender, RoutedEventArgs e) => Discard();

    /// <summary>Puts every page back the way it was saved.</summary>
    internal void Discard()
    {
        if (_saving) return;
        _draft.Revert();
        foreach (var section in _sections.Values.OfType<IServerSettingsSection>()) section.ShowError(null);
        ShowBarProblem(null);
        ReloadSections();
    }

    private void ReloadSections()
    {
        foreach (var section in _sections.Values.OfType<IServerSettingsSection>()) section.Reload();
        Refresh();
    }

    private void Back_Click(object? sender, RoutedEventArgs e)
    {
        if (TryLeave()) Closed?.Invoke();
    }
}
