using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>What a blocked launch finds out each time it asks again.</summary>
public enum BlockedLaunchOutcome
{
    /// <summary>Nothing new: the other copy still holds the claim and does not answer.</summary>
    StillBlocked,

    /// <summary>The other copy answered and is showing its own window: this launch is not needed.</summary>
    Answered,

    /// <summary>The other copy is gone and this launch now holds the claim: it can open normally.</summary>
    Freed,
}

/// <summary>
/// The window a launch shows when another copy of the app holds the claim and does not answer.
/// </summary>
/// <remarks>
/// <para>
/// This used to end the launch without a word: the user clicked the icon and nothing appeared, which
/// reads as a broken app. The usual cause clears up on its own — the other copy is still closing,
/// stopping servers or just relaunched by an update — so the window keeps asking and gets out of the
/// way as soon as it can: if the other copy answers, its window comes up and this one closes; if it
/// goes away, this launch takes over and opens as usual.
/// </para>
/// <para>
/// The asking itself is handed in, so tests can drive every answer without a second process.
/// </para>
/// </remarks>
public sealed partial class BlockedLaunchViewModel : ObservableObject
{
    /// <summary>How long between two attempts.</summary>
    internal static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(2);

    /// <summary>After this long without an answer, the window says it is probably stuck.</summary>
    internal static readonly TimeSpan StuckAfter = TimeSpan.FromSeconds(30);

    private readonly Func<BlockedLaunchOutcome> _ask;
    private readonly Func<DateTime> _clock;
    private readonly DateTime _since;
    private bool _finished;

    /// <param name="ask">One attempt: signal the other copy, then try to take the claim. Blocks for a
    /// few seconds at most, and is run off the UI thread.</param>
    /// <param name="clock">The time now; the real clock unless a test replaces it.</param>
    internal BlockedLaunchViewModel(Func<BlockedLaunchOutcome> ask, Func<DateTime>? clock = null)
    {
        _ask = ask;
        _clock = clock ?? (() => DateTime.UtcNow);
        _since = _clock();
    }

    /// <summary>Raised once, on the UI thread, when the launch is no longer blocked.</summary>
    public event Action<BlockedLaunchOutcome>? Finished;

    /// <summary>True while an attempt is under way.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
    private bool _isAsking;

    /// <summary>True once it has waited <see cref="StuckAfter"/> without an answer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(DetailText))]
    private bool _looksStuck;

    /// <summary>The line in bold on the card.</summary>
    public string StatusText => Localizer.Get(LooksStuck ? "Blocked_Stuck" : "Blocked_Waiting");

    /// <summary>What it means and what the user can do about it.</summary>
    public string DetailText => LooksStuck
        ? Localizer.Format("Blocked_StuckDetailFmt", Localizer.Get(TaskManagerKey))
        : Localizer.Get("Blocked_WaitingDetail");

    /// <summary>The name of the place where a process can be ended, on this system.</summary>
    internal static string TaskManagerKey =>
        OperatingSystem.IsWindows() ? "Blocked_TaskManagerWindows"
        : OperatingSystem.IsMacOS() ? "Blocked_TaskManagerMac"
        : "Blocked_TaskManagerLinux";

    /// <summary>How long it has gone without an answer, as m:ss; shown once it looks stuck.</summary>
    [ObservableProperty]
    private string _elapsedText = "";

    /// <summary>Whether this system has a process monitor the app knows how to open.</summary>
    public bool CanOpenTaskManager => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    /// <summary>The button's text: the monitor of this system, by name.</summary>
    public string OpenTaskManagerText =>
        Localizer.Get(OperatingSystem.IsMacOS()
            ? "Blocked_OpenTaskManagerMac"
            : "Blocked_OpenTaskManagerWindows");

    /// <summary>
    /// Opens the place where the stuck copy can be ended, so nobody has to go looking for it.
    /// </summary>
    [RelayCommand]
    private void OpenTaskManager()
    {
        try
        {
            if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true });
            else if (OperatingSystem.IsMacOS())
                Process.Start(new ProcessStartInfo("open") { ArgumentList = { "-a", "Activity Monitor" } });
        }
        catch (Exception ex)
        {
            // The text above still names it; the button is a shortcut, not the only way.
            Safe.Note("Launcher", "could not open the task manager", ex);
        }
    }

    private bool CanRetry => !IsAsking && !_finished;

    /// <summary>One attempt now, without waiting for the next tick.</summary>
    [RelayCommand(CanExecute = nameof(CanRetry))]
    private Task Retry() => AskOnceAsync();

    /// <summary>One attempt, off the UI thread; its answer is acted on here.</summary>
    /// <remarks>Also what the window's timer calls. An attempt already under way is the answer to
    /// a second one, so that one does nothing.</remarks>
    internal async Task AskOnceAsync()
    {
        if (IsAsking || _finished) return;
        IsAsking = true;
        BlockedLaunchOutcome outcome;
        try
        {
            outcome = await Task.Run(_ask);
        }
        catch (Exception ex)
        {
            // An attempt that cannot even be made is not an answer: keep waiting, and leave a trace.
            Safe.Note("Launcher", "asking the running copy failed", ex);
            outcome = BlockedLaunchOutcome.StillBlocked;
        }
        finally
        {
            IsAsking = false;
        }

        if (outcome == BlockedLaunchOutcome.StillBlocked)
        {
            var waited = _clock() - _since;
            ElapsedText = Localizer.Format("Blocked_ElapsedFmt", FormatElapsed(waited));
            if (!LooksStuck && waited >= StuckAfter) LooksStuck = true;
            return;
        }

        _finished = true;
        RetryCommand.NotifyCanExecuteChanged();
        Finished?.Invoke(outcome);
    }

    /// <summary>m:ss, the same in every language.</summary>
    internal static string FormatElapsed(TimeSpan waited) =>
        $"{(int)waited.TotalMinutes}:{waited.Seconds:00}";
}
