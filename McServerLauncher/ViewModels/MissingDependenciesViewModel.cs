using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>The offer to install the library mods that the installed ones need.</summary>
public sealed partial class MissingDependenciesViewModel : ObservableObject
{
    private readonly ModDependencyInstaller _dependencyInstaller;

    /// <summary>Writes the line under the installed list.</summary>
    private readonly Action<string> _status;

    /// <summary>Reads the content folder again, once jars have arrived.</summary>
    private readonly Action _reload;

    internal MissingDependenciesViewModel(ModDependencyInstaller dependencyInstaller, Action<string> status,
        Action reload)
    {
        _dependencyInstaller = dependencyInstaller;
        _status = status;
        _reload = reload;
    }

    private IReadOnlyList<ModDependencyService.Needed> _missingDependencies =
        Array.Empty<ModDependencyService.Needed>();

    [ObservableProperty]
    private string? _missingDependencyText;

    [ObservableProperty]
    private bool _isInstallingDependencies;

    public bool HasMissingDependencies => _missingDependencies.Count > 0;

    /// <summary>
    /// Looks for library mods that the installed ones need and that nobody installed.
    /// </summary>
    /// <remarks>
    /// Runs off the hashes the update check already computed, so it costs one extra request. It
    /// exists for the servers that were built before the installer started pulling dependencies in:
    /// those fail at start-up with the loader listing what is missing, and there is nothing in the
    /// app that would otherwise say so.
    /// </remarks>
    internal async Task ScanForMissingDependenciesAsync(IEnumerable<string> sha1Hashes,
        IReadOnlyList<string> jars, CancellationToken ct)
    {
        ClearMissingDependencies();
        var plan = await _dependencyInstaller.FindMissingAsync(sha1Hashes, jars, ct);
        if (plan is not null) ShowMissingDependencies(plan);
    }

    /// <summary>Puts a resolved plan on screen. Separated from the scan so it can be shown a plan.</summary>
    internal void ShowMissingDependencies(ModDependencyService.Plan plan)
    {
        if (plan.Install.Count == 0)
        {
            ClearMissingDependencies();
            return;
        }

        _missingDependencies = plan.Install;
        MissingDependencyText = Localizer.Format("Msg_MissingDepsFoundFmt",
            plan.Install.Count, string.Join(", ", plan.Install.Select(d => d.Label)));
        OnPropertyChanged(nameof(HasMissingDependencies));
    }

    internal void ClearMissingDependencies()
    {
        _missingDependencies = Array.Empty<ModDependencyService.Needed>();
        MissingDependencyText = null;
        OnPropertyChanged(nameof(HasMissingDependencies));
    }

    /// <summary>
    /// Fetches the mods or plugins named by <paramref name="ids"/>, for the check before a start.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The ids come from the jars, and a mod id is not a store id: <c>cristallib</c> is published on
    /// Modrinth as <c>cristel-lib</c>, and there is no rule that maps one to the other. So anything
    /// the store does not recognise is skipped rather than reported as an error — the caller checks
    /// again afterwards and says what is still missing, which is the honest answer.
    /// </para>
    /// <para>
    /// Progress goes to the caller's log rather than to this tab's status line: the user pressed
    /// Start and is looking at the server's console, not at the Mods tab.
    /// </para>
    /// </remarks>
    public async Task InstallMissingAsync(IEnumerable<string> ids, IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        if (!await _dependencyInstaller.InstallByIdAsync(ids, log, ct)) return;

        // The list backs an ItemsControl, so it has to be rebuilt on the UI thread — and this is
        // called from the start flow, which may be anywhere by the time the downloads finish.
        if (Dispatcher.UIThread.CheckAccess()) _reload();
        else Dispatcher.UIThread.Post(_reload);
    }

    /// <summary>Downloads the library mods the scan found missing.</summary>
    [RelayCommand]
    private async Task InstallMissingDependencies(CancellationToken ct)
    {
        if (_missingDependencies.Count == 0 || IsInstallingDependencies) return;

        IsInstallingDependencies = true;
        try
        {
            // Inline, not posted: the line below must not be overtaken by a late "downloading".
            var (installed, rejected) = await _dependencyInstaller.InstallListedAsync(_missingDependencies,
                new InlineProgress<string>(message => _status(message)), ct);

            // What was left out is said after the count: it would otherwise be overwritten by it.
            _status(string.Join(" ",
                rejected.Prepend(Localizer.Format("Msg_DepsInstalledFmt", installed))));
            ClearMissingDependencies();
            _reload();
        }
        catch (Exception ex)
        {
            _status(Localizer.Format("Msg_ModErrorFmt", ErrorMessages.Describe(ex)));
        }
        finally
        {
            IsInstallingDependencies = false;
        }
    }
}
