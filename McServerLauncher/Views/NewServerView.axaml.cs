using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using McServerLauncher.Converters;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>
/// Makes a server from nothing — type, version, port and RAM in, a running server out — or takes
/// over a folder that already holds one, inside the window instead of a dialog.
/// </summary>
/// <remarks>
/// <para>
/// The panel orchestrates the create path — <see cref="ServerJarInstaller"/> for the jar,
/// <see cref="JavaService"/> for the runtime, <see cref="PortService"/> for a free port and
/// <see cref="ServerCreationService"/> for the initial files — rather than owning any of it.
/// </para>
/// <para>
/// The first step asks where the server comes from; one click on a card goes on to the details.
/// Taking over a folder uses the same form: the folder is read by
/// <see cref="ServerDetectionService.Detect"/>, what it says is filled in and locked, only what it
/// could not say is asked for, and <see cref="ExistingServer"/> builds the result and keeps the
/// folder untouched beyond the port.
/// </para>
/// <para>
/// A panel rather than a dialog: the list of servers stays in view beside it, nothing covers the
/// app, and it can be put away and come back to while a download runs.
/// </para>
/// </remarks>
public partial class NewServerView : UserControl, INewServerPanel
{
    private readonly MinecraftVersionService _versions = new();
    private readonly ServerProvisioningService _provisioning = new();
    private readonly PortService _ports = new();
    private List<MinecraftVersion> _allVersions = new();
    private string _latestRelease = string.Empty;
    private bool _versionsRequested;
    private bool _busy;

    /// <summary>Where the list of Minecraft versions comes from; a test must not ask Mojang.</summary>
    internal Func<Task<(string LatestRelease, List<MinecraftVersion> Versions)>> VersionList { get; set; }

    /// <summary>What the strip above the buttons says or asks.</summary>
    private readonly NoticeViewModel _notice = new();

    internal NoticeViewModel Notice => _notice;

    /// <summary>Says a failure that happened while the panel was put away.</summary>
    internal Action<string> TellOffScreen { get; set; } = message =>
        ToastService.Shared.Notify(Localizer.Get("New_Title"), string.Empty, message,
            FluentIcons.Common.Icon.Warning, NotificationLevel.Warning, NotificationPreferences.Global);

    /// <summary>Ports already used by other registered servers (to avoid conflicts).</summary>
    private readonly HashSet<int> _usedPorts;

    /// <summary>The Bedrock ports other servers hold; a native server picks its own outside them.</summary>
    private readonly List<int> _usedBedrockPorts;

    /// <summary>Folders the app already manages, so the same one cannot be added twice.</summary>
    private readonly List<string> _registeredFolders;

    // Buffered progress log (see LogBatcher: the Forge installer prints thousands of lines).
    private readonly LogBatcher _log;

    private bool _onDetails;

    /// <summary>Whether the modpack list is what is on screen (the step between origin and details).</summary>
    private bool _onPick;

    /// <summary>Raised once the server is ready to register.</summary>
    public event Action<NewServerResult>? Completed;

    /// <summary>Raised when the person gives up; nothing was created.</summary>
    public event Action? Cancelled;

    // Parameterless constructor for the Avalonia XAML loader / designer only.
    public NewServerView() : this(null) { }

    public NewServerView(IEnumerable<int>? usedPorts, IEnumerable<string>? registeredFolders = null,
        IEnumerable<int>? usedBedrockPorts = null)
    {
        InitializeComponent();
        Detect = folder => _detection.Detect(folder);
        VersionList = () => _versions.GetVersionsAsync();
        _usedPorts = new HashSet<int>(usedPorts ?? Enumerable.Empty<int>());
        _usedBedrockPorts = (usedBedrockPorts ?? Enumerable.Empty<int>()).ToList();
        _registeredFolders = (registeredFolders ?? Enumerable.Empty<string>()).ToList();
        _log = new LogBatcher(ProgressLog);
        // A group of its own: radio buttons sharing a name are one group across every panel using it.
        // And each one clears the other itself: the group only acts while the panel is in a window,
        // and the two must never both read as chosen.
        AutoMemoryRadio.GroupName = ManualMemoryRadio.GroupName = "NewServerMemory-" + Guid.NewGuid().ToString("N");
        AutoMemoryRadio.IsCheckedChanged += (_, _) =>
        {
            if (AutoMemoryRadio.IsChecked == true) ManualMemoryRadio.IsChecked = false;
        };
        ManualMemoryRadio.IsCheckedChanged += (_, _) =>
        {
            if (ManualMemoryRadio.IsChecked == true) AutoMemoryRadio.IsChecked = false;
            ManualRamBoxes.IsVisible = ManualMemoryRadio.IsChecked == true;
        };

        SetUpBedrock();
        ParentFolderBox.Text = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

        // Suggest a free port that doesn't clash with existing servers.
        PortBox.Value = _suggestedPort = SuggestFreePort();
        if (_usedPorts.Count > 0)
            PortStatus.Text = Localizer.Format("Msg_PortsInUseByServers",
                string.Join(", ", _usedPorts.OrderBy(p => p)));

        NameBox.TextChanged += (_, _) => UpdateFinalPath();
        ParentFolderBox.TextChanged += (_, _) => UpdateFinalPath();
        TypePicker.SelectionChanged += (_, _) =>
        {
            UpdateTypeDependentOptions();
            UpdatePathWarning();     // the rule only applies to some types, so it moves with the pick
        };
        // Typed or pasted rather than browsed to: read it once the box is left.
        ExistingFolderBox.LostFocus += (_, _) => _ = DetectFolderAsync(ExistingFolderBox.Text);
        PackPicker.Chosen += OnPackChosen;
        WorldPicker.Chosen += OnWorldChosen;
        CopyWorldRadio.GroupName = SameWorldRadio.GroupName = "NewServerWorld-" + Guid.NewGuid().ToString("N");
        CopyWorldRadio.IsCheckedChanged += (_, _) => ChooseWorldUse(same: CopyWorldRadio.IsChecked != true);
        SameWorldRadio.IsCheckedChanged += (_, _) => ChooseWorldUse(same: SameWorldRadio.IsChecked == true);
        VersionCombo.SelectionChanged += (_, _) => UpdateWorldNotes();
        PackVersionCombo.SelectionChanged += (_, _) => PackVersion_Changed();
        FilesStep.Finished += OnFilesFinished;
        NoticeBar.DataContext = _notice;
        _notice.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(NoticeViewModel.IsQuestion)) return;
            ApplyEnabled();
            // The button that was pressed is now shut, so the keyboard goes to the answer that
            // changes nothing. Posted: the strip has not been laid out yet.
            if (_notice.IsQuestion) Dispatcher.UIThread.Post(NoticeBar.FocusNo);
        };
        UpdateTypeDependentOptions();
        ShowStep();
    }

    private Window? Owner => TopLevel.GetTopLevel(this) as Window;

    // ---------------------------------------------------------------- steps

    /// <summary>Whether the panel is taking over a folder rather than making a server.</summary>
    private bool IsExistingMode { get; set; }

    // One click on a card is the choice and the step forward together. There used to be a selected
    // state and a Next button, and the selected card's mark disappeared under the pointer that had
    // just clicked it, so nobody could tell whether the click had taken.
    private void CreateCard_Click(object? sender, RoutedEventArgs e) => ChooseCreate();
    private void AddCard_Click(object? sender, RoutedEventArgs e) => ChooseAdd();
    private void PackCard_Click(object? sender, RoutedEventArgs e) => ChoosePack();

    /// <summary>On to making a server.</summary>
    internal void ChooseCreate() => GoToDetails(existing: false);

    /// <summary>On to taking over a folder that already holds one.</summary>
    internal void ChooseAdd() => GoToDetails(existing: true);

    private void GoToDetails(bool existing)
    {
        _onPick = false;
        DropPack();
        DropWorld();
        IsExistingMode = existing;
        _onDetails = true;

        ExistingPanel.IsVisible = existing;
        NewFolderPanel.IsVisible = !existing;
        SeedPanel.IsVisible = !existing;

        RestrictTypes(existing, existing ? _detected : null);

        if (existing)
        {
            ApplyDetection();
        }
        else
        {
            // Back to making one: nothing a folder said still applies.
            TypePicker.IsEnabled = VersionCombo.IsEnabled = SnapshotsCheck.IsEnabled = true;
            PopulateVersions();
        }
        ApplyPackMode();
        UpdateTypeDependentOptions();
        UpdatePathWarning();
        ShowStep();
        _ = LoadVersionsAsync();
    }

    /// <summary>Esc closes the strip, which answers a question "no", as it closed the message box.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape || !_notice.IsShown) return;
        _notice.Dismiss();
        e.Handled = true;
    }

    private void Back_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy || AnswerNoIfAsking()) return;
        // From the details of a pack, back to the list of packs; from the list, back to the origin.
        _onPick = _onDetails && _pack is not null;
        _onDetails = false;
        ShowStep();
    }

    private void ShowStep()
    {
        _notice.Dismiss();   // what was said or asked belonged to the step being left

        var inForm = _onDetails && !_onIncomplete && !_onFiles;
        OriginStep.IsVisible = !_onDetails && !_onPick;
        PackPicker.IsVisible = _onPick && !_onDetails;
        DetailsStep.IsVisible = inForm;
        IncompleteStep.IsVisible = _onIncomplete;
        FilesStep.IsVisible = _onFiles;
        // Again each time: a world may have been closed in the game, or played, since the last one.
        if (OriginStep.IsVisible) _ = WorldPicker.RefreshAsync();

        StepOrigin.Classes.Set("on", !_onDetails);
        StepDetails.Classes.Set("on", _onDetails);

        BackButton.IsVisible = inForm || _onPick;
        CancelButton.IsVisible = !_onFiles && !_onIncomplete;
        CreateButton.IsVisible = inForm && !IsExistingMode;
        AddButton.IsVisible = inForm && IsExistingMode;
        UpdateEula();
    }

    // ---------------------------------------------------------------- the EULA

    /// <summary>Whether what the form is about to do needs the EULA accepted first.</summary>
    /// <remarks>
    /// Always for a new server. For one taken over, only when its folder has not accepted it already:
    /// asking again someone whose server has run for months would be noise. A Bedrock folder keeps no
    /// record of it, and whoever has one accepted it to download it.
    /// </remarks>
    private bool EulaNeeded => _onDetails && !_onIncomplete && !_onFiles &&
        (!IsExistingMode || (!IsBedrock && !ServerCreationService.EulaAccepted(ExistingFolderBox.Text?.Trim()
            ?? string.Empty)));

    /// <summary>Shows the box when it is needed, and keeps the button shut until it is ticked.</summary>
    /// <remarks>
    /// The app used to write eula=true on the user's behalf, with nothing on screen but a line in the
    /// progress log. Accepting Mojang's EULA is the person's to do, so it is a box they tick.
    /// </remarks>
    private void UpdateEula()
    {
        EulaPanel.IsVisible = EulaNeeded;
        CreateButton.IsEnabled = AddButton.IsEnabled = EulaAllowsGoingOn && !_busy && !_notice.IsQuestion;
    }

    /// <summary>True when the EULA is not in the way: not needed, or ticked.</summary>
    internal bool EulaAllowsGoingOn => !EulaPanel.IsVisible || EulaCheck.IsChecked == true;

    private void EulaCheck_Changed(object? sender, RoutedEventArgs e) => UpdateEula();

    private void EulaLink_Click(object? sender, RoutedEventArgs e)
        => BrowserLauncher.Open(AppLinks.MinecraftEula);

    /// <summary>The width from which the details sit in two columns instead of one.</summary>
    internal const double TwoColumnWidth = 880;

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        FormPanel.Classes.Set("wide", e.NewSize.Width >= TwoColumnWidth);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy || AnswerNoIfAsking()) return;
        Cancelled?.Invoke();
    }

    /// <summary>
    /// Selects a version in the list, adding it if the list does not have it — a snapshot while
    /// snapshots are hidden, a version older than the list reaches, or the list not loaded yet.
    /// </summary>
    private void SelectVersion(string id)
    {
        var known = _allVersions.FirstOrDefault(v => v.Id == id);
        if (known is { IsRelease: false } && SnapshotsCheck.IsChecked != true)
            SnapshotsCheck.IsChecked = true;   // repopulates, and lands back here

        var items = (VersionCombo.ItemsSource as IEnumerable<MinecraftVersion>)?.ToList()
            ?? new List<MinecraftVersion>();
        var match = items.FirstOrDefault(v => v.Id == id);
        if (match is null)
        {
            match = known ?? new MinecraftVersion { Id = id, Type = "release" };
            items.Insert(0, match);
            VersionCombo.ItemsSource = items;
        }
        VersionCombo.SelectedItem = match;
    }

    // ---------------------------------------------------------------- the form

    /// <summary>
    /// First free port from 25565 that is not used by another registered server NOR any other
    /// application on the system.
    /// </summary>
    private int SuggestFreePort() =>
        // null = every port is taken (absurd in practice): suggest the default anyway; the
        // Create button's own validation will refuse a busy port before anything is written.
        _ports.FindFreePort(25565, _usedPorts) ?? 25565;

    /// <summary>Loaded once, the first time the details are shown.</summary>
    private async Task LoadVersionsAsync()
    {
        UpdateFinalPath();
        if (_versionsRequested) return;
        _versionsRequested = true;
        try
        {
            var (latest, list) = await VersionList();
            _latestRelease = latest;
            _allVersions = list;
            PopulateVersions();
            VersionStatus.Text = Localizer.Format("Msg_LatestRelease", latest);
        }
        catch (Exception ex)
        {
            VersionStatus.Text = Localizer.Format("Msg_VersionsLoadError",
                ErrorMessages.Describe(ex));
        }
    }

    private void Snapshots_Changed(object? sender, RoutedEventArgs e) => PopulateVersions();

    private void PopulateVersions()
    {
        if (_allVersions.Count == 0)
            return;
        if (_world is not null)
        {
            PopulateWorldVersions();
            return;
        }

        var includeSnapshots = SnapshotsCheck.IsChecked == true;
        var filtered = includeSnapshots
            ? _allVersions
            : _allVersions.Where(v => v.IsRelease).ToList();

        VersionCombo.ItemsSource = filtered;
        var preferred = filtered.FirstOrDefault(v => v.Id == _latestRelease) ?? filtered.FirstOrDefault();
        VersionCombo.SelectedItem = preferred;

        // The list can arrive after the folder was read; the folder's version still wins.
        if (IsExistingMode && _detected?.GameVersion is { Length: > 0 } detected)
            SelectVersion(detected);
    }

    private void UpdateFinalPath()
    {
        var folder = GetTargetFolder();
        FinalPathText.Text = string.IsNullOrWhiteSpace(folder) ? string.Empty : "→ " + folder;
        UpdatePathWarning(folder);
    }

    /// <summary>
    /// Warns while the name is still being typed, for anything that would stop this server working.
    /// </summary>
    /// <remarks>
    /// Here rather than only at the Create button because the folder name comes from the server
    /// name: someone calling a server "Java+Bedrock" should find out now, not after the download and
    /// three restart attempts. It follows the picked type too, since only some server software
    /// refuses characters of its own.
    /// </remarks>
    private void UpdatePathWarning(string? folder = null)
    {
        folder ??= GetTargetFolder();
        var issue = ServerNameRule.Check(folder, SelectedServerType());

        PathWarning.IsVisible = issue is not null;
        if (issue is not null) PathWarning.Text = NewServerChecks.Describe(issue, folder);
    }

    /// <summary>
    /// The folder the server would get: the name exactly as typed under the parent, or the folder
    /// that is being taken over.
    /// </summary>
    /// <remarks>
    /// No longer stripped behind the user's back. Typing "Mi:Server" used to produce a folder called
    /// "MiServer" with nothing said about it; now the name is shown as it is and refused with a
    /// reason if it cannot be used.
    /// </remarks>
    private string GetTargetFolder()
    {
        if (IsExistingMode) return ExistingFolderBox.Text?.Trim() ?? string.Empty;

        return NewServerChecks.TargetFolder(NameBox.Text, ParentFolderBox.Text);
    }

    private async void BrowseParent_Click(object? sender, RoutedEventArgs e)
    {
        if (Owner?.StorageProvider is not { } storage) return;
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Localizer.Get("Title_SelectFolderCreate"),
            AllowMultiple = false
        });
        var path = folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        if (!string.IsNullOrEmpty(path))
            ParentFolderBox.Text = path;
    }

    private async void Create_Click(object? sender, RoutedEventArgs e)
    {
        // The button is already shut until the box is ticked; this is the same rule, said again
        // where the files are written.
        if (!EulaAllowsGoingOn || _notice.IsQuestion) return;
        _notice.Dismiss();

        if (IsExistingMode)
        {
            await AddExistingAsync();
            return;
        }

        // A name still in the box is somebody the owner meant to let in.
        if (InviteOnly && !GuestsEditor.AddTyped())
        {
            Warn(Localizer.Get("Guests_BadName"));
            return;
        }

        if (await ReadNewServerPlanAsync() is not { } plan) return;

        if (_pack is not null)
        {
            // Said before anything is created: some of its files are not the app's to download.
            if (_pack.Pack.Preview.Missing.Count > 0)
            {
                ShowIncomplete(plan);
                return;
            }

            await CreateFromPackAsync(plan);
            return;
        }
        if (_world is not null)
        {
            await CreateFromWorldAsync(plan);
            return;
        }

        SetBusy(true);
        try
        {
            var config = await _provisioning.CreateAsync(plan, AppendLog);
            _log.Stop();

            // The tunnel creation is done by MainViewModel on the already-added server, so the
            // result/errors appear in the server's console (which doesn't disappear).
            Completed?.Invoke(new NewServerResult(
                config, IsNew: true,
                AutoStart: AutoStartCheck.IsChecked == true,
                CreateTunnel: config.PlayitEnabled && CreateTunnelCheck.IsChecked == true));
        }
        catch (Exception ex)
        {
            AppendLog(Localizer.Format("Msg_ErrorFmt", ErrorMessages.Describe(ex)));
            SetBusy(false);
            Warn(Localizer.Format("Msg_CreateServerError", ErrorMessages.Describe(ex)));
        }
    }

    /// <summary>
    /// Reads the form for a new server and has it checked. Returns null — after saying why, or after a
    /// "no" to what it asked — so nothing is written to disk for a form that should not go on.
    /// </summary>
    private async Task<NewServerPlan?> ReadNewServerPlanAsync()
    {
        var check = NewServerChecks.CheckNew(ReadFields(), _usedPorts, _usedBedrockPorts, _ports.IsPortInUse,
            _ports.IsUdpPortInUse);
        if (check.Refusal is { } refusal) { Warn(refusal); return null; }
        if (check.Question is { } question
            && !await AskAsync(question, "Title_FolderExists", "New_UseThisFolder"))
            return null;

        return check.Plan;
    }

    /// <summary>What the form says about the server to make.</summary>
    private NewServerFields ReadFields() => new(
        Name: NameBox.Text,
        ParentFolder: ParentFolderBox.Text,
        Type: SelectedServerType(),
        Version: VersionCombo.SelectedItem as MinecraftVersion,
        PackGameVersion: _pack?.Pack.Index.GameVersion,
        Memory: ChosenMemory,
        MinRamGb: WholeNumberConverter.ToWhole(MinRamBox.Value ?? 2m),
        MaxRamGb: WholeNumberConverter.ToWhole(MaxRamBox.Value ?? 4m),
        Port: WholeNumberConverter.ToWhole(PortBox.Value ?? 25565m),
        Seed: SeedBox.Text?.Trim(),
        MultiVersion: MultiVersionCheck.IsChecked == true,
        Hydraulic: HydraulicCheck.IsChecked == true,
        Playit: PlayitCheck.IsChecked == true && !IsBedrock,
        AcceptEula: EulaCheck.IsChecked == true,
        Crossplay: CrossplayCheck.IsChecked == true,
        Guests: InviteOnly ? GuestsEditor.Names : null,
        BedrockPreview: IsBedrock && PreviewRadio.IsChecked == true);

    /// <summary>The memory mode picked. Automatic unless the user asked for the two numbers.</summary>
    private MemoryMode ChosenMemory => ManualMemoryRadio.IsChecked == true ? MemoryMode.Manual : MemoryMode.Automatic;

    /// <summary>
    /// Greys out the options the picked type cannot do, and says why for each.
    /// </summary>
    /// <remarks>
    /// Explained rather than merely disabled: a checkbox that is simply grey invites the reader to
    /// assume it is broken. Vanilla gets its own crossplay wording because it has a way out —
    /// changing the type to Paper keeps the world — while Forge simply has no Geyser at all.
    /// </remarks>
    private void UpdateTypeDependentOptions()
    {
        var type = SelectedServerType();

        var crossplay = CrossplayService.CanEnable(type);
        CrossplayCheck.IsEnabled = crossplay;
        CrossplayHint.IsVisible = crossplay;
        CrossplayWhyNot.IsVisible = !crossplay;
        var caveat = CrossplayService.CaveatKey(type);
        CrossplayModdedNote.IsVisible = crossplay && caveat is not null;
        if (caveat is not null) CrossplayModdedNote.Text = Localizer.Get(caveat);

        if (!crossplay)
        {
            CrossplayCheck.IsChecked = false;
            CrossplayWhyNot.Text = Localizer.Get(CrossplayService.WhyNotKey(type));
        }

        // What only a Java server is asked: which Minecraft, and how much memory.
        var native = ServerTypeCatalog.IsNative(type);
        VersionPanel.IsVisible = !native && _pack is null;
        NativeVersionNote.IsVisible = native;
        NativeVersionNote.Text = Localizer.Get(type switch
        {
            ServerType.Bedrock => IsExistingMode ? "Bedrock_ExistingNote" : "Bedrock_VersionNote",
            ServerType.Horizon => IsExistingMode ? "Horizon_ExistingNote" : "Horizon_VersionNote",
            _ => "Pumpkin_VersionNote"
        });
        MemoryPanel.IsVisible = !native;

        UpdateBedrockOptions();

        ExperimentalBox.IsVisible = ServerTypeCatalog.IsExperimental(type);
        ExperimentalText.Text = Localizer.Get(ServerTypeCatalog.ExperimentalNoteKey(type));

        var multiVersion = MultiVersionService.CanEnable(type);
        MultiVersionCheck.IsEnabled = multiVersion;
        MultiVersionHint.IsVisible = multiVersion;
        MultiVersionWhyNot.IsVisible = !multiVersion;
        if (!multiVersion) MultiVersionCheck.IsChecked = false;

        var modContent = HydraulicService.CanEnable(type);
        HydraulicCheck.IsEnabled = modContent;
        HydraulicHint.IsVisible = modContent;
        HydraulicWhyNot.IsVisible = !modContent;
        if (!modContent) HydraulicCheck.IsChecked = false;
        UpdateWorldNotes();
    }

    /// <summary>The picked server type.</summary>
    /// <remarks>
    /// The picker carries the enum value itself. This used to parse the string in a ComboBoxItem's
    /// Tag, where a typo produced no error at all: the parse failed, the fallback took over, and
    /// you got a Vanilla server having asked for something else.
    /// </remarks>
    private ServerType SelectedServerType() => _pack?.Pack.Index.Type ?? TypePicker.SelectedType;

    private void SetBusy(bool busy)
    {
        _busy = busy;
        ApplyEnabled();
        BackButton.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
        ProgressBox.IsVisible = busy;
        Spinner.IsIndeterminate = busy;
    }

    /// <summary>The form is shut while the server is being made and while a question waits.</summary>
    private void ApplyEnabled()
    {
        var open = !_busy && !_notice.IsQuestion;
        FormPanel.IsEnabled = open;
        EulaPanel.IsEnabled = open;
        UpdateEula();
    }

    /// <summary>Back and Cancel, with a question waiting, answer it "no" and go no further.</summary>
    private bool AnswerNoIfAsking()
    {
        var asking = _notice.IsQuestion;
        _notice.Dismiss();
        return asking;
    }

    private void AppendLog(string line) => _log.Append(line);

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _log.Stop();
        _notice.Dismiss();
        base.OnDetachedFromVisualTree(e);
    }

    private void Warn(string message)
    {
        _notice.Say(message, Localizer.Get("New_Title"));
        if (!IsEffectivelyVisible) TellOffScreen(message);
    }

    private Task<bool> AskAsync(string question, string titleKey, string yesKey) =>
        _notice.AskAsync(question, Localizer.Get(titleKey), Localizer.Get(yesKey),
            Localizer.Get("New_ChooseOtherFolder"));
}
