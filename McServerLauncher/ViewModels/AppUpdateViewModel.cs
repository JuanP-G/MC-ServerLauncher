using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.Views;

namespace McServerLauncher.ViewModels;

/// <summary>What an update of the app needs from the window.</summary>
/// <param name="ReceiveBetas">Whether betas are offered too.</param>
/// <param name="Offer">Tells Novedades which version is on offer; null for none.</param>
/// <param name="AnyServerRunning">Whether updating now would stop somebody's server.</param>
/// <param name="ShutdownAll">Stops everything before the app is replaced; false if a server is still up.</param>
/// <param name="ResumeAfterShutdown">Switches back on what that shutdown stopped.</param>
/// <param name="ReacquireInstance">Claims being the running copy again.</param>
internal sealed record AppUpdateHost(
    Func<bool> ReceiveBetas,
    Action<string?, bool> Offer,
    Func<bool> AnyServerRunning,
    Func<Task<bool>> ShutdownAll,
    Action ResumeAfterShutdown,
    Action ReacquireInstance);

/// <summary>
/// The app's own updates: looking for a newer version, offering it in the banner and in About, and
/// downloading and installing it.
/// </summary>
public sealed partial class AppUpdateViewModel : ObservableObject
{
    private readonly AppUpdateHost _host;

    /// <summary>True once <see cref="Activate"/> has run: nothing here calls GitHub before.</summary>
    private bool _activated;

    internal AppUpdateViewModel(AppUpdateHost host)
    {
        _host = host;

        // Checking only at startup missed the case this app is designed for: it lives in the tray
        // with the servers running, so on a machine that is never turned off it would simply never
        // look again. Built here, started in Activate.
        _timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.UIThread) { Interval = UpdateCheckInterval };
        _timer.Tick += (_, _) => _ = CheckForUpdatesAsync();
    }

    /// <summary>The first look, and the ones that follow while the app stays open.</summary>
    internal void Activate()
    {
        _activated = true;
        _ = CheckForUpdatesAsync();
        _timer.Start();
    }

    [ObservableProperty]
    private bool _updateAvailable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateCheckText))]
    private string _updateText = string.Empty;

    [ObservableProperty]
    private bool _isUpdating;

    /// <summary>
    /// True while the update's package is downloading or being checked, the stretch in which it can
    /// still be abandoned. It turns false once the servers start closing for the swap.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelUpdateCommand))]
    private bool _canCancelUpdate;

    private CancellationTokenSource? _updateCancel;

    /// <summary>Abandons the update that is downloading; nothing is installed and the banner comes back.</summary>
    [RelayCommand(CanExecute = nameof(CanCancelUpdate))]
    private void CancelUpdate() => _updateCancel?.Cancel();

    /// <summary>What the About screen says about updates; the banner keeps its own flag.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCheckingUpdates), nameof(IsUpToDate), nameof(UpdateCheckFailed),
        nameof(UpdateCheckText))]
    private UpdateCheckState _updateCheckState = UpdateCheckState.Unknown;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateCheckText))]
    private DateTime? _lastUpdateCheck;

    public bool IsCheckingUpdates => UpdateCheckState == UpdateCheckState.Checking;
    public bool IsUpToDate => UpdateCheckState == UpdateCheckState.UpToDate;
    public bool UpdateCheckFailed => UpdateCheckState == UpdateCheckState.Failed;

    /// <summary>The line under the version in About: what the last look found, and when.</summary>
    public string UpdateCheckText => UpdateCheckState switch
    {
        UpdateCheckState.Checking => Localizer.Get("Upd_Checking"),
        UpdateCheckState.UpToDate => Localizer.Format("Upd_UpToDateFmt", LastCheckClock()),
        UpdateCheckState.Available => UpdateText,
        UpdateCheckState.Failed => Localizer.Get("Upd_Failed"),
        _ => Localizer.Get("Upd_NotChecked"),
    };

    private string LastCheckClock() => LastUpdateCheck?.ToString("t", CultureInfo.CurrentCulture) ?? "";

    /// <summary>The release being offered: its page, its package, its checksum and signature.</summary>
    /// <remarks>Null until a check has found one, and again once a check says there is nothing newer.</remarks>
    private UpdateService.UpdateInfo? _offer;

    /// <summary>Downloads and verifies the package of <see cref="_offer"/>.</summary>
    private readonly AppUpdateCoordinator _updates = new();

    /// <summary>
    /// How often to look for a new version while the app stays open.
    /// </summary>
    /// <remarks>
    /// Four requests a day against GitHub's 60-per-hour unauthenticated limit, for something that
    /// changes every few weeks. Frequent enough that an app left running for a month still finds
    /// out the same day.
    /// </remarks>
    private static readonly TimeSpan UpdateCheckInterval = TimeSpan.FromHours(6);

    private readonly DispatcherTimer _timer;

    /// <summary>The version already announced, so the same one is never announced twice.</summary>
    /// <remarks>
    /// Kept in memory only. Persisting it would mean an update that appeared while the app was
    /// closed goes unannounced on the next launch, and the point of this is to reach people who
    /// leave the app running — for whom in-memory is exactly as good.
    /// </remarks>
    private string? _notifiedVersion;

    partial void OnIsUpdatingChanged(bool value) => UpdateNowCommand.NotifyCanExecuteChanged();

    /// <summary>
    /// Asks GitHub whether a newer version exists. <paramref name="manual"/> is a person pressing the
    /// button in About, who is owed an answer either way; the startup and six-hourly checks stay
    /// silent unless there is news, as before.
    /// </summary>
    private async Task CheckForUpdatesAsync(bool manual = false)
    {
        if (IsCheckingUpdates) return;
        // Not while an update is being downloaded or installed: the check wrote its own offer over
        // the banner's progress ("Downloading…" turned back into "Version X is available").
        if (IsUpdating) return;
        if (manual) UpdateCheckState = UpdateCheckState.Checking;

        var current = Changelog.Running();
        var (state, info) = await UpdateCheck.RunAsync(
            () => new UpdateService().CheckAsync(current, _host.ReceiveBetas()));

        if (state != UpdateCheckState.Failed || manual)
        {
            LastUpdateCheck = DateTime.Now;
            UpdateCheckState = state;
        }
        else if (UpdateCheckState == UpdateCheckState.Checking)
        {
            UpdateCheckState = UpdateCheckState.Unknown;
        }

        // A clear "nothing newer" takes back whatever was being offered: a beta, after betas were
        // switched off, would otherwise stay in the banner until the app was restarted. A failed
        // check says nothing about it either way, so it leaves the offer alone.
        if (state == UpdateCheckState.UpToDate && UpdateAvailable)
        {
            UpdateAvailable = false;
            _offer = null;
        }
        if (state == UpdateCheckState.UpToDate) _host.Offer(null, false);

        if (info is null) return;

        _offer = info;
        _host.Offer(info.Version, info.IsPreRelease);
        // A beta says so before the button, not after installing.
        UpdateText = Localizer.Format(
            info.IsPreRelease ? "Msg_UpdateBetaAvailableFmt" : "Msg_UpdateAvailableFmt",
            info.Version);
        UpdateAvailable = true;
        OnPropertyChanged(nameof(UpdateCheckText));
        NotifyUpdateOnce(info.Version, info.IsPreRelease);
    }

    /// <summary>The "Check for updates" button in About.</summary>
    [RelayCommand]
    private Task CheckForUpdatesNow() => CheckForUpdatesAsync(manual: true);

    /// <summary>The betas switch in Settings moved: ask again, so what is offered follows it.</summary>
    /// <remarks>Not before <see cref="Activate"/>: nothing here calls GitHub until the app is up.</remarks>
    internal void OnReceiveBetasChanged()
    {
        if (_activated) _ = CheckForUpdatesAsync();
    }

    /// <summary>
    /// Raises a desktop notification the first time a given version is seen, and only while the
    /// window is out of sight — the banner already says it when the window is there to be read.
    /// </summary>
    private void NotifyUpdateOnce(string version, bool isBeta)
    {
        if (_notifiedVersion == version) return;
        _notifiedVersion = version;

        if (!ToastService.MainWindowInactive) return;

        // The global master switch silences this like everything else: someone who turned
        // notifications off does not want the launcher tapping them on the shoulder either.
        if (!NotificationPreferences.Global.Enabled) return;

        // Updating restarts the app, which stops every server with it. Saying so is the difference
        // between an informed choice and pulling the rug out from under whoever is playing.
        var key = isBeta
            ? (_host.AnyServerRunning() ? "Notif_UpdateBetaWhileRunningFmt" : "Notif_UpdateBetaFmt")
            : (_host.AnyServerRunning() ? "Notif_UpdateWhileRunningFmt" : "Notif_UpdateFmt");

        var message = Localizer.Format(key, version);

        // The one notification with no NotificationKind behind it: it belongs to the app, not to a
        // server, so there is no kind to look up and no per-server override to consult. Info and a
        // download arrow, said here rather than left to the default, so adding a level later cannot
        // silently move it.
        ToastService.Shared.Notify(Localizer.Get("Notif_Head_Update"), Localizer.Get("Notif_UpdateTitle"),
            message, FluentIcons.Common.Icon.ArrowDownload, NotificationLevel.Info,
            NotificationPreferences.Global);
    }

    private bool CanUpdateNow => !IsUpdating;

    /// <summary>
    /// Downloads the new version's installer and runs it to update the app without going through
    /// GitHub. If the release has no installer, opens the page as a fallback.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUpdateNow))]
    private async Task UpdateNow()
    {
        // Every platform updates itself now; only the mechanism differs (see SelfUpdater). The
        // release page stays as the fallback for when this release ships nothing for us, or when
        // this particular install can't be replaced in place — an AppImage under /opt, say.
        if (_offer is not { PackageUrl.Length: > 0 } offer || !SelfUpdater.CanUpdateInPlace)
        {
            var blocker = _offer is { PackageUrl.Length: > 0 } ? SelfUpdater.Blocker : null;
            if (!string.IsNullOrEmpty(blocker))
                await Dialogs.Current.ShowAsync(blocker, Localizer.Get("Update_Now"), AppWindows.Main);
            OpenRelease();
            return;
        }

        IsUpdating = true;
        var bannerText = UpdateText;
        UpdateText = Localizer.Get("Update_Downloading");

        // Cancellable until the servers start closing for the swap: a download on a slow link can
        // take minutes, and the only way out used to be to wait for it or to quit the app.
        using var cancel = new CancellationTokenSource();
        _updateCancel = cancel;
        CanCancelUpdate = true;

        var updateDir = AppUpdateCoordinator.NewPackageFolder();
        var stoppedEverything = false;
        try
        {
            // Everything that decides whether this package is installed is in the coordinator: a
            // release without a checksum or a signature, a download that does not match, or a
            // signature that is not the publisher's all end here with a message for the user.
            var package = await _updates.DownloadAndVerifyAsync(offer, updateDir, ShowUpdatePhase, cancel.Token);

            // The point of no return: after this line Cancel is gone and the servers are closing.
            cancel.Token.ThrowIfCancellationRequested();
            CanCancelUpdate = false;
            UpdateText = Localizer.Get("Update_Installing");
            var allStopped = await _host.ShutdownAll();
            stoppedEverything = true;
            // Replacing the app under a server that is still running would leave it with nobody
            // to stop it.
            if (!allStopped)
            {
                // Not through the catches below: nothing is wrong with the release, so its page
                // is not opened.
                RecoverFromFailedUpdate(bannerText, updateDir, stoppedEverything);
                await Dialogs.Current.ShowAsync(Localizer.Get("Msg_UpdateServerStillRunning"),
                    Localizer.Get("Update_Now"), AppWindows.Main);
                return;
            }

            // From here the platform decides: run the silent installer, swap the AppImage, or
            // hand the .dmg to a script that replaces the bundle once we are gone. The claim on
            // being the running copy goes first, so the new one does not hand itself over to this.
            McServerLauncher.Program.ReleaseInstance();
            await SelfUpdater.ApplyAsync(package);
            Environment.Exit(0);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            // The user said no. Not a failure: no dialog, and no browser opened on the release page.
            RecoverFromFailedUpdate(bannerText, updateDir, stoppedEverything);
        }
        catch (Exception ex)
        {
            RecoverFromFailedUpdate(bannerText, updateDir, stoppedEverything);
            await ReportUpdateFailureAsync(ex);
        }
    }

    /// <summary>Says why an update could not be installed, then opens its page to do it by hand.</summary>
    /// <remarks>
    /// Every failure, not only the refusals of the checks: a checksum that does not match, a release
    /// without a usable SHA256SUMS.txt or signature (all InvalidOperationException) used to be the
    /// only ones explained. A download that broke off, a full disk or an installer that would not
    /// start opened the browser on the release with no word of why, which reads as the button
    /// having done something else.
    /// </remarks>
    internal async Task ReportUpdateFailureAsync(Exception error)
    {
        await Dialogs.Current.ShowAsync(ErrorMessages.Describe(error), Localizer.Get("Update_Now"), AppWindows.Main);
        OpenRelease();
    }

    /// <summary>Tells the banner which step of the update is running.</summary>
    private void ShowUpdatePhase(AppUpdateCoordinator.Phase phase) =>
        UpdateText = Localizer.Get(phase switch
        {
            AppUpdateCoordinator.Phase.Downloading => "Update_Downloading",
            AppUpdateCoordinator.Phase.VerifyingChecksum => "Msg_VerifyingChecksum",
            _ => "Msg_VerifyingSignature",
        });

    /// <summary>Puts the app back the way it was when an update could not be applied.</summary>
    /// <remarks>
    /// It used to empty the banner — which went on showing, with nothing in it — leave the Playit
    /// agent stopped after a failure on Linux or macOS, where everything had already been shut down
    /// for the swap, and leave the downloaded package in a temporary folder for good.
    /// </remarks>
    internal void RecoverFromFailedUpdate(string bannerText, string updateDir, bool stoppedEverything)
    {
        _host.ReacquireInstance();   // still the running copy after all
        CanCancelUpdate = false;
        _updateCancel = null;
        IsUpdating = false;
        UpdateText = bannerText;

        if (stoppedEverything) _host.ResumeAfterShutdown();

        AppUpdateCoordinator.DiscardFolder(updateDir);
    }

    // Through BrowserLauncher, not Process.Start directly: the release's page is the html_url the
    // GitHub API returned, i.e. a remote value, and UseShellExecute hands whatever it gets to the
    // shell. The guard that rejects anything but absolute http(s) already exists for exactly this —
    // it was simply not being used here.
    private void OpenRelease() => BrowserLauncher.Open(_offer?.Url);

    [RelayCommand]
    private void DismissUpdate() => UpdateAvailable = false;
}
