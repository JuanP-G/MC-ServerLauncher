using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using McServerLauncher.Converters;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>Taking over a folder that already holds a server: reading it, showing it, adding it.</summary>
public partial class NewServerView
{
    /// <summary>What the chosen existing folder turned out to be, and which folder that was.</summary>
    private ServerDetection? _detected;
    private string? _detectedFolder;
    private readonly ServerDetectionService _detection = new();

    /// <summary>How a folder is read; the real detection unless a test replaces it.</summary>
    internal Func<string, ServerDetection> Detect { get; set; }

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
    /// A native server's folder says what it is (Horizon's by its server.toml, Bedrock's by its program),
    /// so those are offered for an existing folder only once one has been recognised.
    /// None is offered for a world made by the game, which they do not open.
    /// </remarks>
    private void RestrictTypes(bool existing, ServerDetection? found)
    {
        var picked = TypePicker.SelectedType;
        TypePicker.Restrict(ServerTypeCatalog.All
            .Where(e => existing ? !e.Native || found?.Type == e.Type : _world is null || !e.Native)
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
        if (found.Type == ServerType.Bedrock) return null;   // its first start says the version
        if (string.IsNullOrEmpty(found.GameVersion)) return Localizer.Get("Cs_ExistingPickVersion");
        if (needsJar) return Localizer.Get("Cs_ExistingPickJar");
        return null;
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

        var port = WholeNumberConverter.ToWhole(PortBox.Value ?? 25565m);
        var check = NewServerChecks.CheckExisting(form, found, port, _usedPorts, _registeredFolders, _ports.IsPortInUse);
        if (check.Refusal is { } refusal)
        {
            Warn(refusal);
            return;
        }
        if (check.Question is { } question
            && !await AskAsync(question, "New_Title", "New_AddAnyway"))
            return;

        await AdoptAsync(form, found, port);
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
            SetBusy(false);
            Warn(Localizer.Format("Msg_ErrorFmt", ErrorMessages.Describe(ex)));
        }
    }
}
