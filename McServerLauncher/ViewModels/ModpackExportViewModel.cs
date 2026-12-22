using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>The export of a server's content for its players, and the notice it leaves.</summary>
public sealed partial class ModpackExportViewModel : ObservableObject
{
    private readonly ServerConfig _config;

    /// <summary>Builds the zip a server's owner hands to their players.</summary>
    private readonly ModpackExporter _exporter;

    /// <summary>Asks where to save, given a suggested file name. Null when the user backs out.</summary>
    private readonly Func<string, Task<string?>> _pickDestination;

    internal ModpackExportViewModel(ServerConfig config, ModpackExporter exporter,
        Func<string, Task<string?>>? pickDestination = null)
    {
        _config = config;
        _exporter = exporter;
        _pickDestination = pickDestination ?? AskWhereToSaveAsync;
    }

    private static async Task<string?> AskWhereToSaveAsync(string suggestedName)
    {
        if (AppWindows.Main is not { } top) return null;

        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Localizer.Get("Export_Modpack"),
            DefaultExtension = "zip",
            SuggestedFileName = suggestedName,
            FileTypeChoices = new[] { new FilePickerFileType("ZIP Archive") { Patterns = new[] { "*.zip" } } }
        });

        return file?.Path.LocalPath;
    }

    /// <summary>Asks where to put the pack, and builds it there.</summary>
    /// <remarks>
    /// Everything except the file picker lives in <see cref="BuildModpackAsync"/>, which takes a
    /// path and therefore runs without a window. What is left here is the dozen lines that cannot
    /// be tested at all, rather than the whole export being untestable because it begins with a
    /// dialog.
    /// </remarks>
    [RelayCommand]
    private async Task ExportModpack()
    {
        var contentFolder = ServerTypeCatalog.ContentFolder(_config.Type);
        if (!Directory.Exists(Path.Combine(_config.FolderPath, contentFolder))) return;

        var destination = await _pickDestination($"{_config.Name}-{contentFolder}.zip");
        if (destination is null) return;

        try
        {
            var result = await BuildModpackAsync(destination, includeEverything: false,
                CancellationToken.None);
            _lastExportPath = destination;
            _lastExportLeftSomethingOut = result.Excluded.Count > 0;
            ExportNotice = ModpackExporter.NoticeFor(result);
        }
        catch (Exception ex)
        {
            await Dialogs.Current.ShowAsync(
                Localizer.Format("Msg_ExportError",
                    ErrorMessages.Describe(ex)), Localizer.Get("Export_Modpack"));
        }
    }

    /// <summary>
    /// Builds the pack at <paramref name="destination"/>; see <see cref="ModpackExporter"/>.
    /// </summary>
    internal Task<ModpackResult> BuildModpackAsync(string destination, bool includeEverything,
        CancellationToken ct) =>
        _exporter.BuildAsync(destination, includeEverything, ct);

    /// <summary>The half of the export that decides and writes, with the store's answers in hand.</summary>
    internal Task<ModpackResult> BuildModpackWithSidesAsync(
        string destination,
        IReadOnlyDictionary<string,
            (ExportSelection.StoreSide Client, ExportSelection.StoreSide Server)> storeSides,
        bool includeEverything,
        ClientLoaderInstall.Plan? loader,
        CancellationToken ct) =>
        _exporter.BuildWithSidesAsync(destination, storeSides, includeEverything, loader, ct);

    // --- The notice the export leaves behind ---

    /// <summary>What the last export did, shown under the installed list until dismissed.</summary>
    /// <remarks>
    /// Deliberately after the fact and not a dialog beforehand. A dialog charges a click to the
    /// normal case — the one where the detection is right — in order to serve the rare one, and
    /// per-mod checkboxes are precision nobody needs when including one jar too many costs a few
    /// megabytes. Naming the excluded files is what makes this actionable instead of unsettling.
    /// </remarks>
    [ObservableProperty]
    private string? _exportNotice;

    public bool HasExportNotice => !string.IsNullOrEmpty(ExportNotice);

    partial void OnExportNoticeChanged(string? value)
    {
        OnPropertyChanged(nameof(HasExportNotice));
        IncludeExcludedAnywayCommand.NotifyCanExecuteChanged();
    }

    private string? _lastExportPath;
    private bool _lastExportLeftSomethingOut;

    /// <summary>True while there is something to put back, which is what the button hangs off.</summary>
    public bool CanIncludeExcludedAnyway => _lastExportLeftSomethingOut && _lastExportPath is not null;

    [RelayCommand]
    private void DismissExportNotice() => ExportNotice = null;

    /// <summary>Rebuilds the same pack with nothing left out, over the same file.</summary>
    /// <remarks>
    /// One click, no picker and no dialog. If a detection is wrong the cost of undoing it has to be
    /// smaller than the cost of checking it was right.
    /// </remarks>
    [RelayCommand(CanExecute = nameof(CanIncludeExcludedAnyway))]
    private async Task IncludeExcludedAnyway()
    {
        if (_lastExportPath is not { } path) return;

        try
        {
            var result = await BuildModpackAsync(path, includeEverything: true, CancellationToken.None);
            _lastExportLeftSomethingOut = false;
            ExportNotice = ModpackExporter.NoticeFor(result);
        }
        catch (Exception ex)
        {
            await Dialogs.Current.ShowAsync(
                Localizer.Format("Msg_ExportError",
                    ErrorMessages.Describe(ex)), Localizer.Get("Export_Modpack"));
        }
    }
}
