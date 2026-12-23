using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace McServerLauncher.ViewModels;

/// <summary>
/// The banner over the store and the details page that says what the last install did.
/// </summary>
/// <remarks>
/// Installing needs a surface of its own. The search's status line is only drawn when the result
/// list is EMPTY, which is precisely when you cannot be installing anything, and the details page
/// never showed it at all — so a checksum that didn't match, a dropped connection or a jar locked
/// by a running server all failed in complete silence.
/// </remarks>
public sealed partial class InstallNoticeViewModel : ObservableObject
{
    /// <summary>What the last install said, shown as a banner over the store and the details page.</summary>
    [ObservableProperty]
    private string? _installNotice;

    /// <summary>True when the notice reports a failure, which draws it in red rather than green.</summary>
    [ObservableProperty]
    private bool _installFailed;

    public bool HasInstallNotice => !string.IsNullOrWhiteSpace(InstallNotice);

    partial void OnInstallNoticeChanged(string? value) => OnPropertyChanged(nameof(HasInstallNotice));

    /// <summary>Clears a success notice on its own; failures stay until read.</summary>
    private DispatcherTimer? _noticeTimer;

    [RelayCommand]
    private void DismissInstallNotice()
    {
        _noticeTimer?.Stop();
        InstallNotice = null;
    }

    /// <summary>
    /// Shows <paramref name="message"/> in the install banner. A success disappears by itself after
    /// a few seconds; a failure does not — an error nobody read is the bug this exists to fix.
    /// </summary>
    internal void Show(string message, bool failed, bool transient = false)
    {
        _noticeTimer?.Stop();
        InstallFailed = failed;
        InstallNotice = message;

        if (failed || transient) return;

        _noticeTimer ??= CreateNoticeTimer();
        _noticeTimer.Start();
    }

    private DispatcherTimer CreateNoticeTimer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.UIThread)
        {
            Interval = TimeSpan.FromSeconds(6),
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!InstallFailed) InstallNotice = null;
        };
        return timer;
    }

    /// <summary>Stops the countdown, for an app that is closing.</summary>
    internal void StopTimer()
    {
        _noticeTimer?.Stop();
        _noticeTimer = null;
    }
}
