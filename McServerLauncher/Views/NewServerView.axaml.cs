using System.IO;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>What the new-server panel produced: the server, and what to do with it next.</summary>
/// <param name="Config">The server to register.</param>
/// <param name="IsNew">True when it was created here; false for a folder that already held a server.</param>
/// <param name="AutoStart">Start it once registered, to generate the world.</param>
/// <param name="CreateTunnel">Create its Playit tunnel once registered.</param>
public sealed record NewServerResult(ServerConfig Config, bool IsNew, bool AutoStart, bool CreateTunnel);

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

    /// <summary>Ports already used by other registered servers (to avoid conflicts).</summary>
    private readonly HashSet<int> _usedPorts;

    /// <summary>The Bedrock ports other servers hold; a native server picks its own outside them.</summary>
    private readonly List<int> _usedBedrockPorts;

    /// <summary>Folders the app already manages, so the same one cannot be added twice.</summary>
    private readonly List<string> _registeredFolders;

    /// <summary>What the chosen existing folder turned out to be, and which folder that was.</summary>
    private ServerDetection? _detected;
    private string? _detectedFolder;
    private readonly ServerDetectionService _detection = new();

    /// <summary>How a folder is read; the real detection unless a test replaces it.</summary>
    internal Func<string, ServerDetection> Detect { get; set; }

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

        ParentFolderBox.Text = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

        // Suggest a free port that doesn't clash with existing servers.
        PortBox.Value = SuggestFreePort();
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
        PackVersionCombo.SelectionChanged += (_, _) => PackVersion_Changed();
        FilesStep.Finished += OnFilesFinished;
        UpdateTypeDependentOptions();
        ShowStep();
    }

    private Window? Owner => TopLevel.GetTopLevel(this) as Window;

    // ---------------------------------------------------------------- steps

    /// <summary>Whether the panel is taking over a folder rather than making a server.</summary>
    private bool IsExistingMode { get; set; }

    /// <summary>The modpack the server is being made from; null when it is made the usual way.</summary>
    private PackChoice? _pack;

    /// <summary>The form as it was when the pack turned out to be incomplete, waiting for "Create anyway".</summary>
    private NewServerPlan? _planWaiting;

    /// <summary>What to report once the missing files have been dealt with.</summary>
    private NewServerResult? _resultWaiting;

    private bool _onIncomplete;
    private bool _onFiles;
    private bool _fillingPack;

    /// <summary>The name filled in from the pack, so a different one the person typed is not overwritten.</summary>
    private string _suggestedName = string.Empty;

    // One click on a card is the choice and the step forward together. There used to be a selected
    // state and a Next button, and the selected card's mark disappeared under the pointer that had
    // just clicked it, so nobody could tell whether the click had taken.
    private void CreateCard_Click(object? sender, RoutedEventArgs e) => ChooseCreate();
    private void AddCard_Click(object? sender, RoutedEventArgs e) => ChooseAdd();
    private void PackCard_Click(object? sender, RoutedEventArgs e) => ChoosePack();

    /// <summary>On to choosing a modpack.</summary>
    internal void ChoosePack()
    {
        _onPick = true;
        PackPicker.Start();
        ShowStep();
    }

    /// <summary>On to making a server.</summary>
    internal void ChooseCreate() => GoToDetails(existing: false);

    /// <summary>On to taking over a folder that already holds one.</summary>
    internal void ChooseAdd() => GoToDetails(existing: true);

    private void GoToDetails(bool existing)
    {
        _onPick = false;
        DropPack();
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

    private void Back_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        // From the details of a pack, back to the list of packs; from the list, back to the origin.
        _onPick = _onDetails && _pack is not null;
        _onDetails = false;
        ShowStep();
    }

    private void ShowStep()
    {
        var inForm = _onDetails && !_onIncomplete && !_onFiles;
        OriginStep.IsVisible = !_onDetails && !_onPick;
        PackPicker.IsVisible = _onPick && !_onDetails;
        DetailsStep.IsVisible = inForm;
        IncompleteStep.IsVisible = _onIncomplete;
        FilesStep.IsVisible = _onFiles;

        StepOrigin.Classes.Set("on", !_onDetails);
        StepDetails.Classes.Set("on", _onDetails);

        BackButton.IsVisible = inForm || _onPick;
        CancelButton.IsVisible = !_onFiles && !_onIncomplete;
        CreateButton.IsVisible = inForm && !IsExistingMode;
        AddButton.IsVisible = inForm && IsExistingMode;
        UpdateEula();
    }

    // ---------------------------------------------------------------- a server from a modpack

    /// <summary>A modpack was picked and read: on to its details.</summary>
    private void OnPackChosen(PackChoice choice)
    {
        DropPack();
        _pack = choice;
        _onPick = false;
        IsExistingMode = false;
        _onDetails = true;

        ExistingPanel.IsVisible = false;
        NewFolderPanel.IsVisible = true;
        SeedPanel.IsVisible = !choice.Pack.Preview.CarriesWorld;
        TypePicker.IsEnabled = VersionCombo.IsEnabled = SnapshotsCheck.IsEnabled = true;

        FillPack(resetVersions: true);
        ApplyPackMode();
        UpdateTypeDependentOptions();
        UpdateFinalPath();
        UpdatePathWarning();
        ShowStep();
    }

    /// <summary>Shows or hides what only a pack (or only the usual way) asks for.</summary>
    private void ApplyPackMode()
    {
        var pack = _pack is not null;
        PackPanel.IsVisible = pack;
        TypePanel.IsVisible = !pack;
        if (!pack)
        {
            SeedPanel.IsVisible = !IsExistingMode;
            return;
        }

        SeedPanel.IsVisible = !_pack!.Pack.Preview.CarriesWorld;
    }

    /// <summary>Forgets the pack, and the file it was read from when the app was the one that downloaded it.</summary>
    private void DropPack()
    {
        if (_pack is { } old && old.Version is not null) TryDeleteDownloaded(old.Pack.Path);
        _pack = null;
        _planWaiting = null;
        _onIncomplete = false;
    }

    private static void TryDeleteDownloaded(string path)
    {
        try
        {
            if (Path.GetFullPath(path).StartsWith(Path.GetFullPath(ModpackPickerView.TempFolder), StringComparison.OrdinalIgnoreCase))
                File.Delete(path);
        }
        catch (IOException)
        {
            // A leftover in the temp folder is harmless.
        }
    }

    /// <summary>Puts what is known about the chosen pack on the screen.</summary>
    private void FillPack(bool resetVersions)
    {
        if (_pack is not { } choice) return;
        var index = choice.Pack.Index;

        PackName.Text = choice.Hit?.Title ?? index.Name;
        var loader = char.ToUpperInvariant(index.Type.ToString()[0]) + index.Type.ToString()[1..].ToLowerInvariant();
        PackFacts.Text = Localizer.Format("Pack_FactsFmt", index.GameVersion,
            string.IsNullOrEmpty(index.LoaderVersion) ? loader : $"{loader} {index.LoaderVersion}");

        PackIcon.Child = null;
        if (choice.Hit?.IconUrl is { } url)
            _ = FillPackIconAsync(url);

        PackUnknownBox.IsVisible = choice.Pack.Preview.UnknownMods > 0;
        PackUnknownText.Text = Localizer.Format("Pack_UnknownModsFmt", choice.Pack.Preview.UnknownMods);
        PackWorldNote.IsVisible = choice.Pack.Preview.CarriesWorld;

        if (resetVersions)
        {
            PackVersionPanel.IsVisible = choice.Versions.Count > 0;
            _fillingPack = true;
            PackVersionCombo.ItemsSource = choice.Versions.Select((v, i) =>
                $"{v.Number} · {v.Summary}" + (i == 0 && v.VersionType == "release" ? " · " + Localizer.Get("Pack_Recommended") : "")).ToList();
            PackVersionCombo.SelectedIndex = choice.Version is null ? -1 : choice.Versions.ToList().IndexOf(choice.Version);
            _fillingPack = false;
        }

        // The name comes from the pack unless the person has already typed their own.
        var suggestion = SuggestName(choice.Hit?.Title ?? index.Name);
        if (string.IsNullOrWhiteSpace(NameBox.Text) || NameBox.Text == _suggestedName)
            NameBox.Text = suggestion;
        _suggestedName = suggestion;
    }

    private async Task FillPackIconAsync(string url)
    {
        var bitmap = await ImageCache.GetAsync(url);
        if (bitmap is not null && _pack?.Hit?.IconUrl == url)
            PackIcon.Child = new Avalonia.Controls.Image { Source = bitmap, Stretch = Avalonia.Media.Stretch.UniformToFill };
    }

    /// <summary>
    /// A name for the server out of the pack's: Modrinth titles often carry a bracketed tag
    /// ("Better MC [FABRIC] - BMC2") that says nothing in a list of servers.
    /// </summary>
    internal static string SuggestName(string title)
    {
        var plain = Regex.Replace(title, @"\s*[\[\(][^\]\)]*[\]\)]", string.Empty);
        plain = Regex.Replace(plain, @"\s{2,}", " ").Trim(' ', '-', '–', '—');
        return plain.Length > 0 ? plain : title.Trim();
    }

    private void PackChange_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _onDetails = false;
        _onPick = true;
        ShowStep();
    }

    /// <summary>Another version of the same modpack was picked: it is downloaded and read again.</summary>
    private async void PackVersion_Changed()
    {
        if (_fillingPack || _pack is not { } choice || PackVersionCombo.SelectedIndex < 0) return;
        var version = choice.Versions[PackVersionCombo.SelectedIndex];
        if (version == choice.Version) return;

        FormPanel.IsEnabled = false;
        CreateButton.IsEnabled = false;
        PackStatus.IsVisible = true;
        PackStatus.Text = Localizer.Get("Pack_LoadingVersion");
        try
        {
            var loaded = await PackPicker.Catalog.LoadAsync(version, ModpackPickerView.TempFolder);
            if (choice.Version is not null) TryDeleteDownloaded(choice.Pack.Path);
            _pack = choice with { Version = version, Pack = loaded };
            PackStatus.IsVisible = false;
            FillPack(resetVersions: false);
            ApplyPackMode();
            UpdateTypeDependentOptions();
        }
        catch (Exception ex)
        {
            PackStatus.Text = ErrorMessages.Describe(ex);
            _fillingPack = true;
            PackVersionCombo.SelectedIndex = choice.Versions.ToList().IndexOf(choice.Version!);
            _fillingPack = false;
        }
        finally
        {
            FormPanel.IsEnabled = !_busy;
            UpdateEula();
        }
    }

    /// <summary>Tells the person what the pack lacks, before creating anything.</summary>
    private void ShowIncomplete(NewServerPlan plan)
    {
        _planWaiting = plan;
        var missing = _pack!.Pack.Preview.Missing;
        IncompleteBody.Text = Localizer.Format("Pack_IncompleteBodyFmt", missing.Count);
        IncompleteList.Text = string.Join(Environment.NewLine,
            missing.Select(m => $"{m.Folder}/{m.FileName}" + (m.Url is null ? string.Empty : "  " + m.Url)));
        _onIncomplete = true;
        ShowStep();
    }

    private async void CreateAnyway_Click(object? sender, RoutedEventArgs e)
    {
        if (_planWaiting is not { } plan) return;
        _onIncomplete = false;
        ShowStep();
        await CreateFromPackAsync(plan);
    }

    private void ChooseOther_Click(object? sender, RoutedEventArgs e)
    {
        _onIncomplete = false;
        _planWaiting = null;
        _onDetails = false;
        _onPick = true;
        ShowStep();
    }

    private async Task CreateFromPackAsync(NewServerPlan plan)
    {
        var choice = _pack!;
        SetBusy(true);
        try
        {
            var made = await _provisioning.CreateFromPackAsync(plan, choice.Pack.Path, choice.Pack.Index, AppendLog);
            _log.Stop();
            if (choice.Version is not null) TryDeleteDownloaded(choice.Pack.Path);

            var result = new NewServerResult(
                made.Config, IsNew: true,
                // A server that lacks files fails to start, so it is not started for them.
                AutoStart: AutoStartCheck.IsChecked == true && made.Missing.Count == 0,
                CreateTunnel: made.Config.PlayitEnabled && CreateTunnelCheck.IsChecked == true);

            if (made.Missing.Count == 0)
            {
                Completed?.Invoke(result);
                return;
            }

            _resultWaiting = result;
            _onFiles = true;
            SetBusy(false);
            ShowStep();
            FilesStep.Begin(plan.Folder, made.Missing);
        }
        catch (Exception ex)
        {
            AppendLog(Localizer.Format("Msg_ErrorFmt", ErrorMessages.Describe(ex)));
            await Warn(Localizer.Format("Msg_CreateServerError", ErrorMessages.Describe(ex)));
            SetBusy(false);
        }
    }

    private void OnFilesFinished(bool complete)
    {
        if (_resultWaiting is not { } result) return;
        _resultWaiting = null;
        FilesStep.Stop();
        Completed?.Invoke(complete ? result : result with { AutoStart = false });
    }

    // ---------------------------------------------------------------- the EULA

    /// <summary>Whether what the form is about to do needs the EULA accepted first.</summary>
    /// <remarks>
    /// Always for a new server. For one taken over, only when its folder has not accepted it already:
    /// asking again someone whose server has run for months would be noise.
    /// </remarks>
    private bool EulaNeeded => _onDetails && !_onIncomplete && !_onFiles &&
        (!IsExistingMode || !ServerCreationService.EulaAccepted(ExistingFolderBox.Text?.Trim()
            ?? string.Empty));

    /// <summary>Shows the box when it is needed, and keeps the button shut until it is ticked.</summary>
    /// <remarks>
    /// The app used to write eula=true on the user's behalf, with nothing on screen but a line in the
    /// progress log. Accepting Mojang's EULA is the person's to do, so it is a box they tick.
    /// </remarks>
    private void UpdateEula()
    {
        EulaPanel.IsVisible = EulaNeeded;
        CreateButton.IsEnabled = AddButton.IsEnabled = EulaAllowsGoingOn && !_busy;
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
        if (_busy) return;
        Cancelled?.Invoke();
    }

    // ---------------------------------------------------------------- an existing folder

    private async void BrowseExisting_Click(object? sender, RoutedEventArgs e)
    {
        if (Owner?.StorageProvider is not { } storage) return;
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Localizer.Get("Cs_ExistingFolder"),
            AllowMultiple = false
        });
        var path = folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        if (string.IsNullOrEmpty(path)) return;

        ExistingFolderBox.Text = path;
        await DetectFolderAsync(path);
    }

    /// <summary>
    /// Reads the folder off the UI thread — a big modpack has a lot of jars to open — and shows what
    /// it found.
    /// </summary>
    internal async Task DetectFolderAsync(string? folder)
    {
        folder = folder?.Trim();
        if (string.IsNullOrEmpty(folder) || folder == _detectedFolder) return;

        _detectedFolder = folder;
        ServerDetection found;
        try
        {
            found = await Task.Run(() => Detect(folder));
        }
        catch (Exception ex)
        {
            if (folder != _detectedFolder) return;
            ShowUnreadable(ErrorMessages.Describe(ex));
            return;
        }
        if (folder != _detectedFolder) return;   // another folder was chosen while this one was read

        ShowDetection(folder, found);
    }

    /// <summary>The folder could not be read: says why, and lets the same folder be tried again.</summary>
    /// <remarks>
    /// A folder without permission to list it used to fail inside a task nobody awaited (the box's
    /// LostFocus): nothing on screen, the last folder's findings left in place, and choosing the same
    /// folder again did nothing, because it counted as already read.
    /// </remarks>
    internal void ShowUnreadable(string reason)
    {
        _detectedFolder = null;
        _detected = null;
        ApplyDetection();
        DetectionMissing.Text = Localizer.Format("Cs_FolderUnreadableFmt", reason);
        DetectionMissing.IsVisible = true;
        UpdatePathWarning();
        UpdateEula();
    }

    /// <summary>Takes what a folder turned out to be and puts it on screen.</summary>
    /// <remarks>Apart from the reading so that the screen side can be tested without waiting on a
    /// thread.</remarks>
    internal void ShowDetection(string folder, ServerDetection found)
    {
        _detectedFolder = folder;
        _detected = found;
        ExistingFolderBox.Text = folder;
        if (string.IsNullOrWhiteSpace(NameBox.Text))
            NameBox.Text = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar));
        ApplyDetection();
        UpdatePathWarning();
        UpdateEula();
    }

    /// <summary>
    /// Puts what the folder said into the form and locks it, and says what is still missing.
    /// </summary>
    /// <remarks>
    /// Locked because it is not a choice: a folder with Fabric's launcher in it is a Fabric server
    /// whatever the picker says, and letting the two disagree would produce a config that launches
    /// the wrong way. Whatever could not be told stays open to pick.
    /// </remarks>
    internal void ApplyDetection()
    {
        var found = _detected;
        if (!IsExistingMode || found is null)
        {
            DetectionSummary.IsVisible = DetectionMissing.IsVisible = JarPanel.IsVisible = false;
            return;
        }

        RestrictTypes(existing: true, found);
        if (found.Type is { } type)
        {
            TypePicker.SelectedType = type;
            UpdateTypeDependentOptions();
        }
        TypePicker.IsEnabled = found.Type is null;

        if (!string.IsNullOrEmpty(found.GameVersion)) SelectVersion(found.GameVersion);
        VersionCombo.IsEnabled = SnapshotsCheck.IsEnabled = string.IsNullOrEmpty(found.GameVersion);

        if (found.Port is { } port) PortBox.Value = port;
        if (found.MinRamGb is { } min) MinRamBox.Value = min;
        if (found.MaxRamGb is { } max) MaxRamBox.Value = max;

        var needsJar = string.IsNullOrEmpty(found.ForgeArgs) && string.IsNullOrEmpty(found.JarFile);
        JarPanel.IsVisible = needsJar && found.Jars.Count > 0;
        if (JarPanel.IsVisible)
        {
            JarCombo.ItemsSource = found.Jars;
            JarCombo.SelectedIndex = 0;
        }

        DetectionSummary.IsVisible = found.Type is not null;
        DetectionSummary.Text = Summary(found);

        var missing = Missing(found, needsJar);
        DetectionMissing.IsVisible = missing is not null;
        DetectionMissing.Text = missing ?? string.Empty;
    }

    /// <summary>Offers the types the form can end up with, keeping the picked one where it still is.</summary>
    /// <remarks>
    /// A native server is made here but only Horizon's folder can be taken over, its server.toml saying
    /// what it is; so it is offered for an existing folder only once one has been recognised.
    /// </remarks>
    private void RestrictTypes(bool existing, ServerDetection? found)
    {
        var picked = TypePicker.SelectedType;
        TypePicker.Restrict(ServerTypeCatalog.All
            .Where(e => !existing || !e.Native || e.Type == ServerType.Horizon && found?.Type == e.Type)
            .Select(e => e.Type));
        TypePicker.SelectedType = picked;
        UpdateTypeDependentOptions();
    }

    /// <summary>"Fabric 1.21.1 · loader 0.16.2 · port 25565 · 4 GB · with a world".</summary>
    /// <remarks>No tick in front: the line is drawn in the "fine" colour, which already says it.</remarks>
    internal static string Summary(ServerDetection found)
    {
        if (found.Type is not { } type) return string.Empty;

        var parts = new List<string> { (ServerTypeCatalog.For(type).DisplayName + " " + found.GameVersion)
            .Trim() };
        if (!string.IsNullOrEmpty(found.LoaderVersion))
            parts.Add(Localizer.Format("Cs_DetectedLoaderFmt", found.LoaderVersion));
        if (found.Port is { } port) parts.Add(Localizer.Format("Cs_DetectedPortFmt", port));
        if (found.MaxRamGb is { } max) parts.Add(max + " GB");
        parts.Add(Localizer.Get(found.HasWorld ? "Cs_DetectedWorld" : "Cs_DetectedNoWorld"));
        return string.Join(" · ", parts);
    }

    private static string? Missing(ServerDetection found, bool needsJar)
    {
        if (found.Type is null && found.Jars.Count == 0) return Localizer.Get("Cs_ExistingNotAServer");
        if (found.Type is null) return Localizer.Get("Cs_ExistingPickType");
        if (string.IsNullOrEmpty(found.GameVersion)) return Localizer.Get("Cs_ExistingPickVersion");
        if (needsJar) return Localizer.Get("Cs_ExistingPickJar");
        return null;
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
            var (latest, list) = await _versions.GetVersionsAsync();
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
        if (issue is not null) PathWarning.Text = Describe(issue, folder);
    }

    /// <summary>Turns a rule violation into something worth reading, with the fix in it.</summary>
    private static string Describe(NameIssue issue, string folder) => issue.Kind switch
    {
        NameIssueKind.InvalidCharacter => Localizer.Format(
            "Msg_NameInvalidCharFmt", issue.Detail,
            ServerNameRule.Clean(Path.GetFileName(folder))),

        NameIssueKind.ReservedName => Localizer.Format(
            "Msg_NameReservedFmt", issue.Detail),

        NameIssueKind.TrailingDotOrSpace => Localizer.Get("Msg_NameTrailingDot"),

        NameIssueKind.ServerRejectsParentCharacter => Localizer.Format(
            "Msg_BukkitPathParentFmt", issue.Detail),

        _ => Localizer.Format("Msg_BukkitPathFmt", issue.Detail)
    };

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

        var name = NameBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(ParentFolderBox.Text))
            return string.Empty;
        return Path.Combine(ParentFolderBox.Text.Trim(), name);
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
        if (!EulaAllowsGoingOn) return;

        if (IsExistingMode)
        {
            await AddExistingAsync();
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
            await Warn(Localizer.Format("Msg_CreateServerError", ErrorMessages.Describe(ex)));
            SetBusy(false);
        }
    }

    /// <summary>
    /// Reads and checks the form for a new server. Returns null — after saying why — when anything
    /// is missing or refused, so nothing is written to disk for a form that cannot work.
    /// </summary>
    private async Task<NewServerPlan?> ReadNewServerPlanAsync()
    {
        var name = NameBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name)) { await Warn(Localizer.Get("Msg_NameRequired")); return null; }
        if (!Directory.Exists(ParentFolderBox.Text)) { await Warn(Localizer.Get("Msg_FolderNotExistCreate")); return null; }

        var serverType = SelectedServerType();
        // A native server brings its Minecraft version with its release; there is none to pick.
        // A pack brings its own Minecraft version; the plan only carries it along.
        var version = _pack is not null ? new MinecraftVersion { Id = _pack.Pack.Index.GameVersion, Type = "release" }
            : ServerTypeCatalog.IsNative(serverType)
            ? new MinecraftVersion { Id = string.Empty, Type = "release" }
            : VersionCombo.SelectedItem as MinecraftVersion;
        if (version is null) { await Warn(Localizer.Get("Msg_SelectVersion")); return null; }

        var minGb = WholeNumberConverter.ToWhole(MinRamBox.Value ?? 2m);
        var maxGb = WholeNumberConverter.ToWhole(MaxRamBox.Value ?? 4m);
        if (ChosenMemory == MemoryMode.Manual && maxGb < minGb) { await Warn(Localizer.Get("Msg_RamMaxMin")); return null; }

        var port = WholeNumberConverter.ToWhole(PortBox.Value ?? 25565m);
        if (_usedPorts.Contains(port))
        {
            await Warn(Localizer.Format("Msg_PortAssigned", port));
            return null;
        }
        if (_ports.IsPortInUse(port))
        {
            await Warn(Localizer.Format("Msg_PortInUseOther", port));
            return null;
        }

        var folder = GetTargetFolder();

        // Refused rather than warned about: depending on which rule it breaks, the folder either
        // cannot be created at all or produces a server that installs fine and then exits on every
        // start without ever reaching the world.
        if (ServerNameRule.Check(folder, serverType) is { } issue)
        {
            await Warn(Describe(issue, folder));
            return null;
        }

        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
        {
            var ok = await MessageBox.ConfirmAsync(
                Localizer.Format("Msg_FolderExists", folder),
                Localizer.Get("Title_FolderExists"), Owner);
            if (!ok) return null;
        }

        return new NewServerPlan(
            Name: name, Folder: folder, Type: serverType, Version: version,
            Memory: ChosenMemory, MinRamGb: minGb, MaxRamGb: maxGb, Port: port,
            Seed: SeedBox.Text?.Trim(),
            MultiVersion: MultiVersionCheck.IsChecked == true,
            Hydraulic: HydraulicCheck.IsChecked == true,
            Playit: PlayitCheck.IsChecked == true,
            AcceptEula: EulaCheck.IsChecked == true,
            Crossplay: CrossplayCheck.IsChecked == true,
            OtherBedrockPorts: _usedBedrockPorts);
    }

    /// <summary>What the form says about the folder being taken over.</summary>
    private ExistingServerForm ExistingForm(string folder, ServerType type) => new(
        Name: NameBox.Text?.Trim() ?? string.Empty,
        Folder: folder,
        Type: type,
        GameVersion: (VersionCombo.SelectedItem as MinecraftVersion)?.Id,
        JarFile: JarCombo.SelectedItem as string,
        MinRamGb: WholeNumberConverter.ToWhole(MinRamBox.Value ?? 2m),
        MaxRamGb: WholeNumberConverter.ToWhole(MaxRamBox.Value ?? 4m),
        JavaPath: "java",
        Playit: PlayitCheck.IsChecked == true,
        Crossplay: CrossplayCheck.IsChecked == true,
        MultiVersion: MultiVersionCheck.IsChecked == true,
        Hydraulic: HydraulicCheck.IsChecked == true,
        Memory: ChosenMemory);

    /// <summary>The memory mode picked. Automatic unless the user asked for the two numbers.</summary>
    private MemoryMode ChosenMemory => ManualMemoryRadio.IsChecked == true ? MemoryMode.Manual : MemoryMode.Automatic;

    /// <summary>The server the form would take over, or null with the reason it cannot yet.</summary>
    /// <remarks>Without touching the disk: what the Add button checks before anything is written.</remarks>
    internal ServerConfig? TryBuildExisting(out string? error)
    {
        var folder = ExistingFolderBox.Text?.Trim() ?? string.Empty;
        var found = folder == _detectedFolder && _detected is { } d ? d : ServerDetection.Nothing;
        var form = ExistingForm(folder, found.Type ?? SelectedServerType());

        error = ExistingServer.Problem(form, found, _registeredFolders) is { } problem
            ? Localizer.Get(problem) : null;
        return error is null ? ExistingServer.ToConfig(form, found) : null;
    }

    /// <summary>
    /// Takes over the chosen folder: nothing downloaded, nothing installed, nothing written but the
    /// port if it was changed.
    /// </summary>
    private async Task AddExistingAsync()
    {
        var folder = ExistingFolderBox.Text?.Trim() ?? string.Empty;
        if (folder != _detectedFolder) await DetectFolderAsync(folder);
        var found = _detected ?? ServerDetection.Nothing;

        // Judged again on this folder. The box was judged on the last one detected, and a path
        // typed in and Add pressed at once is detected only now: one that has not accepted the
        // EULA has just shown the box, and it has to be ticked before anything goes on.
        UpdateEula();
        if (!EulaAllowsGoingOn) return;

        var type = found.Type ?? SelectedServerType();
        var form = ExistingForm(folder, type);

        if (ExistingServer.Problem(form, found, _registeredFolders) is { } problem)
        {
            await Warn(Localizer.Get(problem));
            return;
        }

        var port = WholeNumberConverter.ToWhole(PortBox.Value ?? 25565m);
        if (PortProblem(port, found) is { } portProblem)
        {
            await Warn(portProblem);
            return;
        }

        // A warning rather than a refusal, unlike when creating: the folder is already there and
        // already named, and whether it works is something its owner can see for themselves.
        if (ServerNameRule.Check(folder, type) is { } issue
            && !await MessageBox.ConfirmAsync(
                Describe(issue, folder) + Environment.NewLine + Environment.NewLine + Localizer.Get("Cs_ExistingAddAnyway"),
                Localizer.Get("New_Title"), Owner))
            return;

        await AdoptAsync(form, found, port);
    }

    /// <summary>Why the port cannot be given to the server being taken over, or null if it can.</summary>
    private string? PortProblem(int port, ServerDetection found)
    {
        if (_usedPorts.Contains(port)) return Localizer.Format("Msg_PortAssigned", port);

        // Only a port the user changed is checked against the system: the one the folder already
        // uses may well be busy because this very server is running outside the app right now.
        if (port != found.Port && _ports.IsPortInUse(port))
            return Localizer.Format("Msg_PortInUseOther", port);

        return null;
    }

    /// <summary>Takes the folder over and hands the new server to whoever opened the panel.</summary>
    private async Task AdoptAsync(ExistingServerForm form, ServerDetection found, int port)
    {
        SetBusy(true);
        try
        {
            var config = await _provisioning.AdoptAsync(
                form, found, port,
                VersionCombo.SelectedItem as MinecraftVersion,
                // Only when the box was there to tick: a folder that had accepted it already is left alone.
                writeEula: EulaPanel.IsVisible && EulaCheck.IsChecked == true,
                log: AppendLog);
            _log.Stop();
            Completed?.Invoke(new NewServerResult(
                config, IsNew: false,
                AutoStart: AutoStartCheck.IsChecked == true,
                CreateTunnel: config.PlayitEnabled && CreateTunnelCheck.IsChecked == true));
        }
        catch (Exception ex)
        {
            AppendLog(Localizer.Format("Msg_ErrorFmt", ErrorMessages.Describe(ex)));
            await Warn(Localizer.Format("Msg_ErrorFmt", ErrorMessages.Describe(ex)));
            SetBusy(false);
        }
    }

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
        NativeVersionNote.Text = Localizer.Get(type != ServerType.Horizon ? "Pumpkin_VersionNote"
            : IsExistingMode ? "Horizon_ExistingNote" : "Horizon_VersionNote");
        MemoryPanel.IsVisible = !native;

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
        FormPanel.IsEnabled = !busy;
        EulaPanel.IsEnabled = !busy;
        UpdateEula();
        BackButton.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
        ProgressBox.IsVisible = busy;
        Spinner.IsIndeterminate = busy;
    }

    private void AppendLog(string line) => _log.Append(line);

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _log.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    private Task Warn(string message) =>
        MessageBox.ShowAsync(message, Localizer.Get("New_Title"), Owner);
}
