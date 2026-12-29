using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>What the detail area needs from the window.</summary>
/// <param name="Servers">The servers on the list.</param>
/// <param name="Selected">The one picked, or null.</param>
/// <param name="Select">Picks one, or none.</param>
/// <param name="ShowServersSection">Brings the servers section to the front.</param>
/// <param name="Save">Writes the server list.</param>
/// <param name="EnsurePlayitAgent">The Playit key, asking the user to connect if there is none.</param>
/// <param name="RenameTunnels">Follows a server's new name on the Playit account.</param>
/// <param name="RefreshTunnels">Reads the account's tunnels again.</param>
/// <param name="Finish">Takes in what the new-server panel produced; the flag says whether to show it.</param>
internal sealed record DetailHost(
    IReadOnlyList<ServerViewModel> Servers,
    Func<ServerViewModel?> Selected,
    Action<ServerViewModel?> Select,
    Action ShowServersSection,
    Action Save,
    Func<Task<string?>> EnsurePlayitAgent,
    Action<ServerViewModel, string> RenameTunnels,
    Action RefreshTunnels,
    Func<NewServerResult, bool, Task> Finish);

/// <summary>
/// What has the right-hand side of the servers section: the selected server, the new-server panel or
/// that server's settings, and the rules for leaving them.
/// </summary>
public sealed partial class DetailAreaViewModel : ObservableObject
{
    private readonly DetailHost _host;
    private readonly Func<IServerPanels> _panels;

    internal DetailAreaViewModel(DetailHost host, Func<IServerPanels> panels)
    {
        _host = host;
        _panels = panels;
    }

    private IServerPanels Panels => _panels();

    private ServerViewModel? SelectedServer
    {
        get => _host.Selected();
        set => _host.Select(value);
    }

    private bool HasSelection => _host.Selected() is not null;

    /// <summary>The new server being made or added, kept while it is unfinished; null otherwise.</summary>
    /// <remarks>
    /// Kept even while it is not on screen: opening a server from the list puts the panel away
    /// without throwing it out, and "+ Nuevo" brings it back where it was left. A download that
    /// had already started goes on meanwhile, and the server joins the list when it ends.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCreatingServer), nameof(ShowServerDetail), nameof(ShowEmptyState),
        nameof(HasNewServerDraft), nameof(NewServerTip))]
    private INewServerPanel? _newServerPanel;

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
    /// <see cref="IServerSettingsPanel.TryLeave"/>.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingServer), nameof(ShowServerDetail))]
    private IServerSettingsPanel? _serverSettingsPanel;

    /// <summary>The selected server's settings are on screen.</summary>
    public bool IsEditingServer => ServerSettingsPanel is not null;

    /// <summary>The page the settings last showed, to open on next time.</summary>
    private ServerSettingsPage _lastSettingsPage = ServerSettingsPage.Game;

    /// <summary>
    /// The selected server's detail, unless the new-server panel or its settings have the space.
    /// </summary>
    public bool ShowServerDetail => HasSelection && !IsCreatingServer && !IsEditingServer;

    public bool ShowEmptyState => !HasSelection && !IsCreatingServer;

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
        _host.ShowServersSection();
        if (IsCreatingServer) return;

        NewServerPanel ??= CreateNewServerPanel();
        _beforeNewServer = SelectedServer;
        IsNewServerOpen = true;
        SelectedServer = null;
    }

    private INewServerPanel CreateNewServerPanel()
    {
        var propertiesService = new ServerPropertiesService();
        var usedPorts = _host.Servers
            .Select(s => propertiesService.GetServerPort(s.Config.PropertiesPath))
            .Where(p => p.HasValue)
            .Select(p => p!.Value)
            .ToList();

        var panel = Panels.NewServer(usedPorts, _host.Servers.Select(s => s.Config.FolderPath),
            CrossplayService.PortsHeldBy(_host.Servers.Select(s => s.Config), except: null));
        panel.Cancelled += () => CloseNewServer(select: _beforeNewServer);
        panel.Completed += result =>
        {
            // Finished while on screen: show it. Finished while put away (a download left running
            // while looking at another server): it joins the list without taking the screen.
            var wasOnScreen = IsCreatingServer;
            NewServerPanel = null;
            IsNewServerOpen = false;
            _ = _host.Finish(result, wasOnScreen || SelectedServer is null);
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
            SelectedServer = select is not null && _host.Servers.Contains(select) ? select
                : _host.Servers.FirstOrDefault();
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

    /// <summary>Opens a server's game page, where the number of players it takes is.</summary>
    internal void OpenPlayerLimit(ServerViewModel server) => OpenSettings(server, ServerSettingsPage.Game);

    /// <summary>Opens a server's network settings; the tunnels screen uses it to change a port.</summary>
    internal Task ConfigureServerAsync(ServerViewModel server)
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
            _host.ShowServersSection();
            open.Show(page);
            return;
        }
        if (!LeaveSettings()) return;

        // The new-server panel, if it is on screen, is put away rather than thrown out.
        if (NewServerPanel is not null) IsNewServerOpen = false;
        _host.ShowServersSection();
        SelectedServer = server;
        ServerSettingsPanel = CreateSettingsPanel(server, page);
    }

    private IServerSettingsPanel CreateSettingsPanel(ServerViewModel server, ServerSettingsPage page)
    {
        var properties = new ServerPropertiesService();
        string? OwnerOf(Func<ServerViewModel, int?> portOf, int port) =>
            _host.Servers.FirstOrDefault(s => !ReferenceEquals(s, server) && portOf(s) == port)?.Name;

        var panel = Panels.Settings(server, page, new PortOwners(
            Java: port => OwnerOf(s => properties.GetServerPort(s.Config.PropertiesPath), port),
            Bedrock: port => OwnerOf(s => CrossplayService.BoundBedrockPort(s.Config), port)));
        panel.Closed += CloseSettings;
        panel.Saved += saved => _ = AfterSettingsSavedAsync(server, saved, panel);

        // A loader install changes the config and the disk in the act (files already downloaded),
        // so it is persisted at once, whatever then happens to the rest of the page.
        panel.LoaderInstalled += _host.Save;
        panel.HorizonBuildDropped += tag =>
        {
            var configs = _host.Servers.Select(s => s.Config).ToList();
            _ = Task.Run(() => HorizonUpdate.Prune(tag, configs));
        };

        // Forgetting a server's players happens the moment it is confirmed, not on Save, so the
        // Players tab would otherwise go on listing people whose history is no longer there.
        panel.HistoryCleared += () => server.Players.List.RequestRefresh();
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
        IServerSettingsPanel panel)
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
        _host.Save();
        server.RefreshFromDisk();
        await server.Players.FollowSavedPropertiesAsync(saved.PropertyChanges);
        if (server.Name != saved.OldName) _host.RenameTunnels(server, saved.OldName);
        if (saved.BedrockPortChanged) _ = server.RefreshTunnelInfoAsync();
        if (saved.JavaPortChanged)
        {
            server.FollowPortChange();
            _host.RefreshTunnels();
        }

        // These three are requests to install something, not settings that take effect by being
        // remembered. Turning one on and having nothing happen is worse than not offering it,
        // because the app then claims a server can do something it cannot.
        if (saved.CrossplayTurnedOn)
        {
            var key = server.Config.PlayitEnabled ? await _host.EnsurePlayitAgent() : null;
            await server.Crossplay.SetUpCrossplayAsync(key);
            _host.Save();
        }

        if (saved.NetherNetChanged)
        {
            var key = server.Config.PlayitEnabled && server.Config.BedrockNetherNet
                ? await _host.EnsurePlayitAgent() : null;
            await server.Crossplay.ApplyNetherNetAsync(key);
        }

        if (saved.MultiVersionTurnedOn)
        {
            await server.Crossplay.SetUpMultiVersionAsync();
            _host.Save();
        }

        if (saved.ModContentTurnedOn)
        {
            await server.Crossplay.SetUpBedrockModContentAsync();
            _host.Save();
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
    internal bool SettingsLetGo() => ServerSettingsPanel?.TryLeave() ?? true;

    /// <summary>
    /// Throws the settings away, saved or not, and gives the detail area back to the server.
    /// </summary>
    private void CloseSettings()
    {
        if (ServerSettingsPanel is { } panel) _lastSettingsPage = panel.Page;
        ServerSettingsPanel = null;
    }

    // A page that is replaced or closed stops following its server, or the server would keep it alive.
    partial void OnServerSettingsPanelChanged(IServerSettingsPanel? oldValue, IServerSettingsPanel? newValue) =>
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
        _host.ShowServersSection();
        panel.HoldClose();
        return true;
    }

    /// <summary>
    /// A close has already shown the unsaved settings that are open, and they are still unsaved.
    /// </summary>
    internal bool CloseAlreadyHeld => ServerSettingsPanel is { IsDirty: true, CloseHeld: true };

    // ---- When another server is picked ----

    /// <summary>
    /// Picking a server while the new-server panel is open goes to that server. The unfinished one
    /// is kept (see <see cref="NewServerPanel"/>), not thrown away.
    /// </summary>
    internal void PutAwayDraftFor(ServerViewModel? picked)
    {
        if (picked is not null && IsNewServerOpen) IsNewServerOpen = false;
    }

    /// <summary>What the detail area shows follows the selection.</summary>
    internal void AnnounceVisibility()
    {
        OnPropertyChanged(nameof(ShowServerDetail));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    /// <summary>
    /// Picking another server leaves the settings that are open — unless something on them is
    /// unsaved, and then the list goes back to the server they belong to. Posted, because the list
    /// is still in the middle of changing its selection when this runs.
    /// </summary>
    internal void LeaveSettingsFor(ServerViewModel? picked)
    {
        if (ServerSettingsPanel is { } panel && !ReferenceEquals(panel.Server, picked))
        {
            if (panel.TryLeave()) CloseSettings();
            else Dispatcher.UIThread.Post(() => SelectedServer = panel.Server);
        }
    }

    /// <summary>A server is going: its settings go with it, saved or not.</summary>
    internal void CloseSettingsOf(ServerViewModel server)
    {
        if (ReferenceEquals(ServerSettingsPanel?.Server, server)) CloseSettings();
    }

    /// <summary>The commands that need a server picked, asked again.</summary>
    internal void NotifyCommands()
    {
        ConfigureServerCommand.NotifyCanExecuteChanged();
        EditAppearanceCommand.NotifyCanExecuteChanged();
        OpenBackupSettingsCommand.NotifyCanExecuteChanged();
        TestConnectionCommand.NotifyCanExecuteChanged();
    }
}
