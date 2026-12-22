using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Models.Modrinth;
using McServerLauncher.Models.Store;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>
/// The Mods (or Plugins) tab of one server: what is installed, and the store it is installed from.
/// </summary>
/// <remarks>
/// <para>
/// Which of the two it is comes from the server's family, not from its type — Paper and Purpur
/// browse plugins into <c>plugins/</c>, the loaders browse mods into <c>mods/</c> — and the same
/// answer picks the folder, the search filter and the wording.
/// </para>
/// <para>
/// Three things run off one scan of the installed jars, which is why they share a
/// <see cref="FileHashCache"/>: which project each file is, which of them have a newer version, and
/// which library mods are required but absent. Installing anything resolves its required
/// dependencies in the same click (<see cref="ModDependencyService"/>), because a Fabric server
/// refusing to start over a <c>fabric-api</c> nobody was told about is the failure this tab exists
/// to prevent.
/// </para>
/// <para>
/// Search results and the details page are the store's; nothing here decides whether a version is
/// compatible or how a file is verified, which stays in <see cref="ModrinthService"/>.
/// </para>
/// </remarks>
public sealed partial class ServerModsViewModel : ObservableObject, IDisposable
{
    private readonly ServerConfig _config;
    private readonly ModrinthService _modrinthService;

    /// <summary>What the store is showing: the search, its filters and its results.</summary>
    public StoreSearchViewModel Search { get; }

    /// <summary>The banner that says what the last install did.</summary>
    public InstallNoticeViewModel Notice { get; } = new();

    /// <summary>The export for the players, and the notice it leaves.</summary>
    public ModpackExportViewModel Export { get; }

    /// <summary>The client-only mods added for the players.</summary>
    public PlayerPackViewModel PlayerPack { get; }

    /// <summary>The offer to install the libraries something here needs.</summary>
    public MissingDependenciesViewModel MissingLibraries { get; }

    /// <summary>
    /// Finds and downloads the libraries the content needs; see <see cref="ModDependencyInstaller"/>.
    /// </summary>
    private readonly ModDependencyInstaller _dependencyInstaller;

    /// <summary>Checks for newer versions and replaces jars with them.</summary>
    private readonly ModUpdater _updater;

    /// <summary>Installs one project from the store; see <see cref="ModInstaller"/>.</summary>
    private readonly ModInstaller _installer;

    /// <summary>What the store says each jar is, shared by the scans, the installs and the export.</summary>
    private readonly InstalledContentIndex _index;

    /// <summary>
    /// What the browser's buttons say about each project in the folder; see
    /// <see cref="InstallStateResolver"/>.
    /// </summary>
    private readonly InstallStateResolver _states;

    /// <summary>Cancelled when the app closes: downloads and store questions stop with it.</summary>
    private CancellationTokenSource _lifetime = new();


    // --- Local Mods State ---

    public ObservableCollection<ModItem> InstalledMods { get; } = new();

    /// <summary>
    /// What the installed list shows: <see cref="InstalledMods"/> through <see cref="InstalledFilter"/>.
    /// </summary>
    /// <remarks>
    /// A copy rather than a filter on <see cref="InstalledMods"/> itself, because that one is also
    /// what counts pending updates and what "update all" walks. Filtering it in place would make a
    /// search box quietly hide updates from both.
    /// </remarks>
    public BulkObservableCollection<ModItem> VisibleInstalledMods { get; } = new();

    /// <summary>The words typed in the installed list's search box.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInstalledFiltered))]
    private string _installedFilter = string.Empty;

    public bool IsInstalledFiltered => !string.IsNullOrWhiteSpace(InstalledFilter);

    /// <summary>Something is installed, but the search leaves none of it.</summary>
    public bool HasNoMatches => InstalledMods.Count > 0 && VisibleInstalledMods.Count == 0;

    /// <summary>"12", or "3 of 12" while searching.</summary>
    public string InstalledCountText => IsInstalledFiltered
        ? Localizer.Format("Mods_InstalledCountFmt", VisibleInstalledMods.Count,
            InstalledMods.Count)
        : InstalledMods.Count.ToString(System.Globalization.CultureInfo.CurrentUICulture);

    partial void OnInstalledFilterChanged(string value) => RebuildVisibleInstalled();

    private void RebuildVisibleInstalled()
    {
        var words = InstalledModFilter.Words(InstalledFilter);
        VisibleInstalledMods.ReplaceAll(InstalledMods.Where(m
            => InstalledModFilter.Matches(m.FileName, words)));
        OnPropertyChanged(nameof(HasNoMatches));
        OnPropertyChanged(nameof(InstalledCountText));
    }

    /// <summary>
    /// Plugins have no client side, so the choice does not exist on a Paper server and the control
    /// is not drawn.
    /// </summary>
    public bool ShowsSideFilter => !IsPluginBased;

    // --- Installed mods update-check state ---

    [ObservableProperty]
    private bool _isCheckingUpdates;

    [ObservableProperty]
    private string _updateStatus = string.Empty;

    /// <summary>
    /// The newer versions the last update check found; see <see cref="PendingUpdateStore"/>.
    /// </summary>
    private readonly PendingUpdateStore _pendingUpdates;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UpdateAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(CheckUpdatesCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedCleanupCommand))]
    [NotifyPropertyChangedFor(nameof(CanRemoveSelectedCleanup))]
    private bool _isUpdatingAll;

    /// <summary>How many rows are offering an update right now.</summary>
    public int PendingUpdateCount => InstalledMods.Count(m => m.Update is not null);

    public bool HasPendingUpdates => PendingUpdateCount > 0;

    /// <summary>The label of the button that updates them all, with how many there are.</summary>
    public string UpdateAllText => Localizer.Format("Mods_UpdateAllFmt", PendingUpdateCount);

    private void NotifyPendingUpdatesChanged()
    {
        OnPropertyChanged(nameof(PendingUpdateCount));
        OnPropertyChanged(nameof(HasPendingUpdates));
        OnPropertyChanged(nameof(UpdateAllText));
        UpdateAllCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The key a jar's pending update is kept under: its path with any .disabled removed.</summary>
    internal static string PendingKey(string filePath) => PendingUpdateStore.KeyFor(filePath);

    /// <summary>Starts a fresh set of pending updates, for the server as it is now.</summary>
    internal void BeginPendingUpdates() => _pendingUpdates.Begin();

    /// <summary>Remembers a newer version for a jar, as the check saw it.</summary>
    internal void RememberUpdate(string filePath, ModUpdateInfo info) =>
        _pendingUpdates.Remember(filePath, info);

    /// <summary>The update still waiting for this jar, or null.</summary>
    internal ModUpdateInfo? PendingUpdateFor(string filePath) => _pendingUpdates.For(filePath);

    /// <summary>Works out what the clean-up panel lists; see <see cref="CleanupScanner"/>.</summary>
    private readonly CleanupScanner _cleanupScanner;

    /// <summary>
    /// Whether the installed panel is showing. Collapsing it is the cheapest way to give the
    /// results room: it is 300px that mostly holds a short list, and on a 1150px window it is the
    /// difference between one column of results and two.
    /// </summary>
    [ObservableProperty]
    private bool _isInstalledPanelOpen = true;

    /// <summary>Whether the filters popup is open (its toggle button binds both ways).</summary>
    [ObservableProperty]
    private bool _isFiltersOpen;

    /// <summary>Whether the "how to play" popup is open.</summary>
    [ObservableProperty]
    private bool _isHowToPlayOpen;

    // --- Details page ---

    /// <summary>
    /// The open details page, or null while the browser list is showing. The list is deliberately
    /// left untouched underneath, so coming back is instant and keeps the scroll position.
    /// </summary>
    [ObservableProperty]
    private ModDetailsViewModel? _details;

    public bool IsBrowsing => Details is null;

    /// <summary>Where the user came from, so a dependency four levels deep can walk back out.</summary>
    private readonly Stack<StoreItem> _history = new();

    /// <summary>Opens the details page for a store item, remembering the current one.</summary>
    public void ShowDetails(StoreItem item)
    {
        if (Details is { } current)
            _history.Push(current.CurrentItem);

        OpenDetails(item);
    }

    /// <summary>Goes back to the previous details page, or to the list when there isn't one.</summary>
    public void GoBack()
    {
        if (_history.Count > 0)
        {
            OpenDetails(_history.Pop());
            return;
        }

        var closing = Details;
        Details = null;
        closing?.Dispose();
    }

    /// <summary>
    /// Drops the open details page, cancelling whatever it is still fetching. Called when the app
    /// closes so pending requests don't outlive the window they were going to fill.
    /// </summary>
    public void Shutdown()
    {
        CloseDetails();

        // Cut short and replaced, never left cancelled: a failed app update brings these same view
        // models back, and they must still be able to install.
        _lifetime.Cancel();
        _lifetime.Dispose();
        _lifetime = new CancellationTokenSource();
        _cleanupScan?.Cancel();
        _stateCheck?.Cancel();

        Search.CancelPending();

        Notice.StopTimer();
    }

    /// <summary>
    /// Shuts down for good and lets go of the tokens, for a server that is being removed.
    /// <see cref="Shutdown"/> is the one for an app that may carry on.
    /// </summary>
    public void Dispose()
    {
        Shutdown();
        _lifetime.Dispose();
        _cleanupScan?.Dispose();
        _cleanupScan = null;
        _stateCheck?.Dispose();
        _stateCheck = null;
        GC.SuppressFinalize(this);
    }

    /// <summary>Closes the details page and forgets the trail back, dropping what it was fetching.</summary>
    private void CloseDetails()
    {
        var open = Details;
        Details = null;
        open?.Dispose();
        _history.Clear();
    }

    private void OpenDetails(StoreItem item)
    {
        var previous = Details;
        var page = new ModDetailsViewModel(this, _modrinthService, item);
        Details = page;
        // Disposed after the swap so its cancellation can't race the new page's requests.
        previous?.Dispose();
        _ = page.LoadAsync();
        RefreshInstallStates();
    }

    partial void OnDetailsChanged(ModDetailsViewModel? value) => OnPropertyChanged(nameof(IsBrowsing));

    // --- Plugins vs mods (Paper uses plugins in plugins/; the loaders use mods in mods/) ---

    public bool IsPluginBased => ServerTypeCatalog.IsPluginBased(_config.Type);

    /// <summary>This server's loader, used by the details page to resolve compatible versions.</summary>
    internal ServerType ServerType => _config.Type;

    /// <summary>This server's Minecraft version.</summary>
    internal string GameVersion => _config.GameVersion;

    /// <summary>
    /// What this server runs, "mod" or "plugin": the tag catalogue's chip filter, and what every
    /// <see cref="StoreItem"/> shown here is stamped with. Modrinth itself calls a plugin a "mod".
    /// </summary>
    internal string ProjectTypeName => IsPluginBased ? "plugin" : "mod";

    /// <summary>The server's folder, for the files a modpack still lacks.</summary>
    internal string ServerFolder => _config.FolderPath;

    /// <summary>
    /// Whether modpacks can be added here: only the loaders a pack can be made for. A plugin server
    /// or a vanilla one has nothing for a pack to fill.
    /// </summary>
    internal bool CanAddModpacks =>
        _config.Type is ServerType.Fabric or ServerType.Forge or ServerType.NeoForge;

    /// <summary>
    /// Whether the server is on, which the owner of this view sets. A running server holds its files.
    /// </summary>
    internal Func<bool> IsServerRunning { get; set; } = () => false;

    private bool JarsInUse() => ContentReplacement.OpenFilesCanBeTaken && IsServerRunning();

    /// <summary>Remembers which modpack was added, and shows what it brought.</summary>
    internal void ModpackAdded(string name, string version)
    {
        _config.ModpackName = name;
        _config.ModpackVersion = version;
        ReloadInstalled();
    }

    /// <summary>Folder where content is installed: "plugins" for Paper, "mods" otherwise.</summary>
    private string ContentFolder => ServerTypeCatalog.ContentFolder(_config.Type);

    // Labels shown in the view, adapted to mods vs plugins.
    public string ContentTabTitle => Localizer.Get(IsPluginBased ? "Plugins" : "Mods");
    public string BrowseTitle => Localizer.Get(IsPluginBased ? "Browse_Plugins" : "Browse_Mods");
    public string InstalledTitle => Localizer.Get(IsPluginBased ? "Installed_Plugins" : "Installed_Mods");
    public string SearchPlaceholder => Localizer.Get(IsPluginBased ? "SearchPlugins_Placeholder"
        : "SearchMods_Placeholder");
    public string NoInstalledText => Localizer.Get(IsPluginBased ? "No_Installed_Plugins"
        : "No_Installed_Mods");
    public string InstalledFilterPlaceholder => Localizer.Get(IsPluginBased ? "Plugins_InstalledFilter"
        : "Mods_InstalledFilter");

    // Active filter (results are always limited to this server's type + version).
    public string FilterTypeText => _config.Type.ToString();
    public string FilterVersionText => _config.GameVersion;
    public string FilterTip => Localizer.Get("Filter_Tip");
    public IBrush FilterTypeBrush => ServerTypeBrushes.For(_config.Type);

    // --- "How to play" instructions (depend on the server type) ---

    public string HowToPlayTitle => Localizer.Get("HowToPlay_Title");

    /// <summary>Instructions to play: install the loader client (mods) or just join (plugins).</summary>
    public string HowToPlaySteps => _config.Type switch
    {
        ServerType.Fabric => Localizer.Format("HowToPlay_FabricFmt", _config.GameVersion),
        ServerType.Forge => Localizer.Format("HowToPlay_ForgeFmt", _config.GameVersion),
        ServerType.NeoForge => Localizer.Format("HowToPlay_NeoForgeFmt", _config.GameVersion),
        ServerType.Paper or ServerType.Purpur =>
            Localizer.Format("HowToPlay_PaperFmt", _config.GameVersion),
        _ => string.Empty
    };

    private readonly IDialogService? _dialogs;

    /// <summary>The dialogs this was given, or whatever the app uses at the moment of asking.</summary>
    private IDialogService Dialog => _dialogs ?? Dialogs.Current;

    public ServerModsViewModel(ServerConfig config) : this(config, new ModrinthService())
    {
    }

    /// <param name="config">The server this tab belongs to.</param>
    /// <param name="store">The one store everything in the panel asks; the tests hand it a fake.</param>
    /// <param name="dialogs">What to ask the user through; the app's own when not given.</param>
    internal ServerModsViewModel(ServerConfig config, ModrinthService store, IDialogService? dialogs = null)
    {
        _dialogs = dialogs;
        _config = config;
        _modrinthService = store;
        _pendingUpdates = new PendingUpdateStore(config);
        _index = new InstalledContentIndex(_modrinthService);
        _states = new InstallStateResolver(config, _modrinthService, _index);
        // Shares the HTTP client and the store cache with everything else the panel asks for.
        _dependencyInstaller = new ModDependencyInstaller(config, _modrinthService,
            new ModDependencyService(_modrinthService), _index);
        _updater = new ModUpdater(config, _modrinthService, _index, _pendingUpdates, CarryDisabledDate,
            JarsInUse);
        _installer = new ModInstaller(config, _modrinthService, _index, _dependencyInstaller, JarsInUse);
        _cleanupScanner = new CleanupScanner(config, _modrinthService, _index, () => Ledger);
        Export = new ModpackExportViewModel(config,
            new ModpackExporter(config, _index, _modrinthService, () => HowToPlaySteps), dialogs: dialogs);
        PlayerPack = new PlayerPackViewModel(config, Notice);
        MissingLibraries = new MissingDependenciesViewModel(_dependencyInstaller,
            message => UpdateStatus = message, RefreshInstalledMods);
        Search = new StoreSearchViewModel(this, new StoreBrowser(config, _modrinthService));
        RefreshInstalledMods();
    }

    /// <summary>
    /// Re-reads everything in this panel that comes from the server's type and Minecraft version.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The panel reads both straight off the <see cref="ServerConfig"/> it was handed, and that
    /// object is mutated in place when a server is converted or moved to another version. None of
    /// the properties derived from it announce anything on their own, so without this call the tab
    /// kept the old family's name, the old version's filter chip and the old folder's jars until
    /// the app was restarted — while every search it ran used the new values. The two disagreeing
    /// is what made an install fail later: the results on screen had been chosen for a version the
    /// server no longer runs.
    /// </para>
    /// <para>
    /// Everything here is idempotent, so callers that are not sure whether anything moved can just
    /// call it.
    /// </para>
    /// </remarks>
    public void RefreshFromConfig() =>
        ApplyConfigChange(ServerConfigEffects.Everything.ModsProperties,
                          ServerConfigEffects.Everything.Effects);

    /// <summary>
    /// Applies one row of <see cref="ServerConfigEffects"/> to this panel: announces the properties
    /// it names, then does the work a notification cannot express.
    /// </summary>
    /// <remarks>
    /// The single entry point, so that the targeted path — one field of the config changed — and
    /// the wholesale one cannot drift: <see cref="RefreshFromConfig"/> is this, called with the
    /// union of every row.
    /// </remarks>
    internal void ApplyConfigChange(IReadOnlyList<string> properties, ConfigEffect effects)
    {
        // First, because it is the page that would otherwise install a file chosen for a server
        // this no longer is: it resolved its versions against the old type and version.
        if (effects.HasFlag(ConfigEffect.CloseDetails)) CloseDetails();

        // The flag says a conversion could have changed the family; the search checks whether it did.
        if (effects.HasFlag(ConfigEffect.RebuildTags)) Search.RebuildTagsIfTheFamilyChanged();

        foreach (var name in properties)
            OnPropertyChanged(name);

        // The chips spell out the type and the version, so they follow both.
        Search.RebuildActiveFilters();

        // The content folder is named after the family, and converting between families archives
        // the old one, so the installed list is about a directory that has moved.
        if (effects.HasFlag(ConfigEffect.RescanContent)) RefreshInstalledMods();

        // Results already on screen were filtered by the old type and version. Leaving them would
        // offer mods that do not fit, under chips that now say something else.
        if (effects.HasFlag(ConfigEffect.ReSearchStore)) Search.Reload();
    }

    /// <summary>
    /// Re-reads the content folder, for jars that arrived without the user putting them there.
    /// </summary>
    /// <remarks>
    /// The panel takes its snapshot when it is built, which is the same moment the server is
    /// created — before crossplay has downloaded Geyser and Floodgate into it. Without this the two
    /// jars are on disk and loaded by the server while the Mods tab still shows nothing, and the
    /// only way to see them is the refresh button, which nobody thinks to press for mods they did
    /// not install.
    /// </remarks>
    public void ReloadInstalled() => RefreshInstalledMods();

    [RelayCommand]
    private void RefreshInstalledMods()
    {
        InstalledMods.Clear();
        // Same scan, same staleness: the missing-library offer names jars found last time round,
        // and after a refresh those may be installed, deleted, or for the family this no longer is.
        MissingLibraries.ClearMissingDependencies();
        var modsFolder = Path.Combine(_config.FolderPath, ContentFolder);
        if (Directory.Exists(modsFolder))
        {
            // Old copies an install could not finish deleting, because the server still held them.
            ContentReplacement.SweepLeftovers(modsFolder);

            // Include disabled mods (.jar.disabled) so they can be re-enabled from the app.
            var files = InstalledContentIndex.ContentFiles(modsFolder)
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .ToList();
            _index.Manifests.ForgetAllBut(files);

            foreach (var file in files)
            {
                var name = Path.GetFileName(file);
                var isEnabled = !name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
                var display = ContentReplacement.DisplayName(file);

                // Rebuilt rows get back the update the last check found for them. This is the whole
                // fix: the list is rebuilt after every update, and used to forget every other one.
                InstalledMods.Add(new ModItem(file, display, isEnabled) { Update = PendingUpdateFor(file) });
            }
        }

        // The line under the list follows what is actually still pending, instead of being blanked
        // because the rows had lost track of it.
        UpdateStatus = PendingUpdateCount > 0
            ? Localizer.Format("Msg_UpdatesFoundFmt", PendingUpdateCount)
            : string.Empty;
        NotifyPendingUpdatesChanged();

        // After the scan, so a search typed before a rescan still applies to what is there now.
        RebuildVisibleInstalled();
        PlayerPack.Refresh();

        // Whatever changed the folder may have changed what can be cleaned up.
        RescanCleanup();

        // ...and what the store's buttons should say: this runs after every install, update, switch
        // and delete, which is exactly when they go stale.
        RefreshInstallStates();
    }

    /// <summary>
    /// Identifies each installed jar by its SHA-1 through Modrinth and flags the ones with a newer
    /// compatible version. Jars Modrinth doesn't know (CurseForge, hand-built) are left untouched.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCheckUpdates))]
    private async Task CheckUpdates(CancellationToken ct)
    {
        if (InstalledMods.Count == 0) return;
        if (!ServerTypeCatalog.HasContent(_config.Type) || string.IsNullOrEmpty(_config.GameVersion))
        {
            UpdateStatus = Localizer.Get("Msg_ModBrowserNeedsLoader");
            return;
        }

        IsCheckingUpdates = true;
        UpdateStatus = Localizer.Get("Msg_CheckingUpdates");
        try
        {
            var check = await _updater.CheckAsync(InstalledMods, ct);
            if (!check.CouldAsk)
            {
                UpdateStatus = UpdateStatusText(couldAsk: false, updates: 0);
                return;
            }

            UpdateStatus = UpdateStatusText(couldAsk: true, check.Updates);
            NotifyPendingUpdatesChanged();

            await MissingLibraries.ScanForMissingDependenciesAsync(check.Hashes,
                InstalledMods.Select(m => m.FilePath).ToList(), ct);
        }
        catch (Exception ex)
        {
            UpdateStatus = Localizer.Format("Msg_ModErrorFmt", ErrorMessages.Describe(ex));
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    private bool CanCheckUpdates => !IsCheckingUpdates && !IsUpdatingAll;

    /// <summary>
    /// The line the update check leaves under the list; see <see cref="ModUpdater.StatusText"/>.
    /// </summary>
    internal static string UpdateStatusText(bool couldAsk, int updates) =>
        ModUpdater.StatusText(couldAsk, updates);

    partial void OnIsCheckingUpdatesChanged(bool value)
    {
        CheckUpdatesCommand.NotifyCanExecuteChanged();
        UpdateAllCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// The ids the enabled jars in a folder answer to; see <see cref="InstalledContentIndex"/>.
    /// </summary>
    internal static HashSet<string> ModIdsProvidedIn(string folder, ServerType type) =>
        InstalledContentIndex.ModIdsProvidedIn(folder, type);

    /// <summary>
    /// Whether a jar is the main file of its version; see <see cref="InstalledContentIndex"/>.
    /// </summary>
    internal static bool IsPrimaryFile(VersionResult version, string sha1) =>
        InstalledContentIndex.IsPrimaryFile(version, sha1);

    private Task<Dictionary<string, string>> ProjectByPathAsync(string folder,
        CancellationToken ct = default) =>
        _index.ProjectByPathAsync(folder, ct);

    private Task<List<string>> InstalledProjectIdsAsync(CancellationToken ct, string? alsoFolder = null) =>
        _index.InstalledProjectIdsAsync(ContentManifest.FolderOf(_config), alsoFolder, ct);

    /// <summary>
    /// Downloads the newer version flagged by <see cref="CheckUpdates"/> and replaces the old jar.
    /// </summary>
    [RelayCommand]
    private async Task UpdateMod(ModItem? mod)
    {
        // While "update all" is running it owns the list: a second update started from a row would
        // race it for the same folder.
        if (mod?.Update is null || mod.IsUpdating || IsUpdatingAll) return;

        var result = await _updater.UpdateOneAsync(mod, _lifetime.Token);
        RefreshInstalledMods();

        // Set after the refresh, which rewrites the line with what is still pending — before, the
        // refresh wiped "updated" the instant it was written, so it was never seen.
        UpdateStatus = result.Outcome switch
        {
            ContentReplacement.UpdateOutcome.Updated => ModUpdater.WithAlsoRemoved(PendingUpdateCount > 0
                ? Localizer.Format("Msg_ModUpdatedRemainingFmt", PendingUpdateCount)
                : Localizer.Get("Msg_ModUpdated"), result.AlsoRemoved),
            ContentReplacement.UpdateOutcome.NeedsStop => Localizer.Get("Msg_UpdateNeedsStop"),
            _ => Localizer.Format("Msg_UpdateErrorFmt", result.Error)
        };

        // The row's old version going is what updating means, not news; other copies are named.
    }

    /// <summary>
    /// Updates every mod the last check found a newer version for; see
    /// <see cref="ModUpdater.UpdateAllAsync"/>.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUpdateAll))]
    private async Task UpdateAll()
    {
        var queue = InstalledMods.Where(m => m.Update is not null && !m.IsUpdating).ToList();
        if (queue.Count == 0) return;

        IsUpdatingAll = true;
        ModUpdater.AllResult result;
        try
        {
            // Inline, not posted: the summary below must not be overtaken by a late "updating 3 of 5".
            result = await _updater.UpdateAllAsync(queue,
                new InlineProgress<string>(message => UpdateStatus = message), _lifetime.Token);
        }
        finally
        {
            IsUpdatingAll = false;
            RefreshInstalledMods();
        }

        UpdateStatus = ModUpdater.AllSummary(result);
    }

    private bool CanUpdateAll => HasPendingUpdates && !IsUpdatingAll && !IsCheckingUpdates;

    /// <summary>
    /// Updates the server's library mods; see <see cref="LibraryUpdater"/>. Run by a start, so the
    /// jars are not in use.
    /// </summary>
    internal async Task<LibraryUpdater.Result> UpdateLibrariesAsync()
    {
        var result = await new LibraryUpdater(_config, _modrinthService, _index, CarryDisabledDate)
            .RunAsync(_lifetime.Token);

        // The rows on screen are the old files' until they are read again.
        if (result.Updated.Count > 0 || result.Failed.Count > 0) RefreshInstalledMods();
        return result;
    }

    /// <summary>The line "update all" leaves behind; see <see cref="ModUpdater.AllSummary"/>.</summary>
    internal static string UpdateAllSummary(int updated, IReadOnlyList<string> failed,
        bool stoppedByServer) =>
        ModUpdater.AllSummary(new ModUpdater.AllResult(updated, failed, stoppedByServer));

    [RelayCommand]
    private void ToggleMod(ModItem? mod)
    {
        if (mod is null) return;
        var newExt = mod.IsEnabled ? ".disabled" : "";
        var newFile = mod.FilePath.Replace(".jar.disabled", ".jar") + newExt;

        try
        {
            File.Move(mod.FilePath, newFile);
            RecordToggle(newFile, nowEnabled: !mod.IsEnabled);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Windows will not rename a jar the running server has open. Saying nothing made the
            // switch look broken: it flipped back on the refresh below with no reason given.
            Notice.Show(Localizer.Format("Msg_ModToggleFailedFmt", mod.FileName), failed: true);
        }
        RefreshInstalledMods();
    }

    [RelayCommand]
    private async Task DeleteMod(ModItem? mod)
    {
        if (mod is null) return;

        // Asked first, like deleting a backup: the file is gone for good, not to the recycle bin,
        // and the button sits one row from the switch that only disables a mod.
        if (!await Dialog.ConfirmAsync(
                Localizer.Format("Mods_ConfirmDeleteFmt", mod.FileName), ContentTabTitle))
            return;

        try
        {
            File.Delete(mod.FilePath);
        }
        catch (Exception ex)
        {
            // Typically the file is locked because the server is running.
            await Dialog.ShowAsync(
                Localizer.Format("Msg_ModDeleteError",
                    ErrorMessages.Describe(ex)), ContentTabTitle);
        }
        RefreshInstalledMods();
    }

    /// <summary>Loads the first page of mods the first time the Mods tab is shown.</summary>
    public void EnsureLoaded()
    {
        // Every time the tab is shown, not just the first: what was off for 29 days yesterday may
        // be worth suggesting today.
        ArmCleanup();

        // The catalogue that tags and describes the results is a file downloaded at most once a
        // day. Asked for here, behind the first search, so that nothing waits for it: cards built
        // before it arrives use the last copy on disk, and the next ones use the new one.
        _ = StoreCatalogService.Shared.RefreshAsync(_lifetime.Token);

        // Alongside the first search, so the first cards are already right when they appear.
        RefreshInstallStates(force: true);

        Search.LoadFirstPage();
    }

    /// <summary>
    /// The newest build of a project for this server's loader and version, or null when there is none.
    /// </summary>
    /// <remarks>For the Performance page, which only offers what can actually be installed.</remarks>
    internal async Task<VersionResult?> FindCompatibleAsync(string slug, CancellationToken ct = default)
    {
        try
        {
            return await _modrinthService.GetLatestProjectVersionAsync(
                slug, _config.Type, _config.GameVersion, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;   // offline: nothing can be offered, and nothing is claimed
        }
    }

    /// <summary>
    /// The ids the installed jars answer to and their file names, for recognising what is already there.
    /// </summary>
    internal (HashSet<string> Ids, List<string> Files) InstalledContent()
    {
        var folder = Path.Combine(_config.FolderPath, ContentFolder);
        var files = Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*.jar").Select(Path.GetFileName).OfType<string>().ToList()
            : [];
        return (ModIdsProvidedIn(folder, _config.Type), files);
    }

    /// <summary>
    /// Installs a project. <paramref name="chosen"/> installs that exact version (the details page
    /// offers the last few); without it the newest compatible one is resolved, as before.
    /// This is the only install path in the app — the details page routes through it too.
    /// </summary>
    /// <param name="projectId">The project to install.</param>
    /// <param name="chosen">One exact version, or null for the newest compatible one.</param>
    /// <param name="toPlayerPack">
    /// Put it in the players' pack instead of the server's folder: for the client-only mods, which
    /// do nothing on a server. Everything else about the install is the same.
    /// </param>
    /// <param name="isUpdate">
    /// The mod is already here and <paramref name="chosen"/> is the newer build the state check
    /// found: the banner says "updated" rather than "installed", and that build is the newest one.
    /// </param>
    /// <returns>True when the mod ended up installed.</returns>
    public async Task<bool> InstallModAsync(string projectId, VersionResult? chosen = null,
        bool toPlayerPack = false, bool isUpdate = false)
    {
        // A plugin server has no players' pack: its content is the folder.
        toPlayerPack &= !IsPluginBased;

        // Its own state: sharing the search's let an install that finished clear the spinner of a
        // search still running, and the other way round.
        _installs++;
        NotifyBusy();
        try
        {
            // transient: progress, not an outcome — it must not time out while the download runs.
            var result = await _installer.InstallAsync(projectId, chosen, toPlayerPack,
                new InlineProgress<string>(message => Notice.Show(message, failed: false, transient: true)),
                _lifetime.Token);
            return ShowInstallResult(result, toPlayerPack, isUpdate, isNewest: chosen is null || isUpdate);
        }
        finally
        {
            _installs--;
            NotifyBusy();
        }
    }

    private int _installs;

    /// <summary>True while at least one install is downloading.</summary>
    public bool IsInstalling => _installs > 0;

    /// <summary>What the thin bar over the store shows: a search or an install under way.</summary>
    public bool IsBusy => Search.IsSearching || IsInstalling;

    internal void NotifyBusy()
    {
        OnPropertyChanged(nameof(IsInstalling));
        OnPropertyChanged(nameof(IsBusy));
    }

    /// <summary>
    /// Puts what an install did in the banner, and brings the list up to date with the folder.
    /// </summary>
    /// <returns>True when the mod ended up installed.</returns>
    private bool ShowInstallResult(ModInstaller.Result result, bool toPlayerPack, bool isUpdate,
        bool isNewest)
    {
        switch (result.Outcome)
        {
            case ModInstaller.Outcome.NoCompatibleVersion:
                Notice.Show(Localizer.Get("Msg_NoCompatibleVersion"), failed: true);
                return false;

            case ModInstaller.Outcome.InUse:
                // An install, not an update: say which copy is in the way, not "before updating".
                RefreshInstalledMods();
                Notice.Show(Localizer.Format("Msg_ContentInUseFmt", result.BlockingCopy), failed: true);
                return false;

            case ModInstaller.Outcome.Failed:
                // The jar may already be in the folder (a dependency failed after it was written):
                // the list has to show what is really there, not what it showed before the click.
                RefreshInstalledMods();
                Notice.Show(Localizer.Format("Msg_InstallErrorFmt", result.Error), failed: true);
                return false;
        }

        // Before the refresh below re-reads the folder: the cards take what was just written from
        // here, not from a second round trip that may fail.
        if (result.Version is { } installed && result.Sha1 is { Length: > 0 } sha1)
            _states.NoteInstalled(sha1, installed, isNewest);

        RefreshInstalledMods();

        // A dependency with no build for this Minecraft version is not an install failure — the
        // mod is on disk — but it is the reason the server will not start, so it stays on screen
        // instead of fading away with the success message.
        if (result.UnresolvedLibraries is { Count: > 0 } unresolved)
            Notice.Show(Localizer.Format("Msg_DepUnresolvedFmt", string.Join(", ", unresolved)),
                failed: true);
        else
        {
            var line = result.Libraries == 0
                ? Localizer.Get(isUpdate ? "Msg_ModUpdated"
                    : toPlayerPack ? "Msg_AddedToPlayerPack" : "Msg_ModInstalled")
                : Localizer.Format(toPlayerPack ? "Msg_AddedToPlayerPackWithDepsFmt"
                    : "Msg_ModInstalledWithDepsFmt", result.Libraries);

            // What was deleted to make room is said, and stays up until it is dismissed.
            // An update takes its own old version out, which is not news; more than that is.
            var replaced = result.Removed?.Count > (isUpdate ? 1 : 0);
            if (replaced)
                line += " " + Localizer.Format("Msg_ReplacedCopiesFmt", string.Join(", ", result.Removed!));
            Notice.Show(line, failed: false, transient: replaced);
        }
        return true;
    }
}
