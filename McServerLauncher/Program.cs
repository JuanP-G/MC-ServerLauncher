using Avalonia;
using McServerLauncher.Services;

namespace McServerLauncher;

/// <summary>Cross-platform entry point (Avalonia desktop lifetime).</summary>
public static class Program
{
    /// <summary>
    /// This copy's claim to being the only one running, held for as long as the app lives.
    /// Null when the guard could not be used at all (see <see cref="SingleInstance.TryAcquire"/>).
    /// </summary>
    public static SingleInstance? Instance { get; private set; }

    /// <summary>Another launch asked for the window. Raised on a background thread.</summary>
    /// <remarks>
    /// Here rather than on <see cref="Instance"/>, which can be let go of and claimed again (see
    /// <see cref="ReleaseInstance"/>): whoever listens keeps listening across that.
    /// </remarks>
    public static event Action? ActivationRequested;

    private static void Claimed(SingleInstance? instance)
    {
        Instance = instance;
        if (instance is not null) instance.ActivationRequested += () => ActivationRequested?.Invoke();
    }

    /// <summary>
    /// Lets go of the claim, so a copy started to replace this one can take it straight away.
    /// </summary>
    /// <remarks>
    /// Restarting (for a new language, or after an update) starts the new copy before this one has
    /// finished exiting. Still holding the claim, this copy answered the new one's nudge — and the
    /// new one, told that a copy was running, quietly closed itself, leaving none at all.
    /// </remarks>
    internal static void ReleaseInstance()
    {
        Instance?.Dispose();
        Instance = null;
    }

    /// <summary>
    /// True when another copy holds the claim and did not answer: the launch shows
    /// <see cref="Views.BlockedLaunchWindow"/> instead of the app until that changes.
    /// </summary>
    internal static bool LaunchBlocked { get; private set; }

    /// <summary>
    /// One more try at what a blocked launch is waiting for. Blocks for a few seconds at most.
    /// </summary>
    /// <remarks>
    /// The other copy is asked first: if it answers, its window comes up and this launch is not
    /// needed. Only then is the claim tried, which succeeds once that copy has gone. A guard that
    /// cannot be used at all lets the launch through, as it does on the first attempt (see
    /// <see cref="SingleInstance.TryAcquire"/>).
    /// </remarks>
    internal static ViewModels.BlockedLaunchOutcome RetryBlockedLaunch()
    {
        if (SingleInstance.SignalExistingInstance()) return ViewModels.BlockedLaunchOutcome.Answered;

        var instance = SingleInstance.TryAcquire(out var alreadyRunning);
        if (instance is null && alreadyRunning) return ViewModels.BlockedLaunchOutcome.StillBlocked;

        Claimed(instance);
        LaunchBlocked = false;
        return ViewModels.BlockedLaunchOutcome.Freed;
    }

    /// <summary>Claims it again when the copy that was to replace this one did not start.</summary>
    internal static void ReacquireInstance()
    {
        if (Instance is null) Claimed(SingleInstance.TryAcquire(out _));
    }

    // Initialization code. Don't use any Avalonia, third-party APIs or any SynchronizationContext-reliant
    // code before AppMain is called: things aren't initialized yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        // First of all, so nothing that fails from here on can do it without leaving a trace.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) CrashLog.Write("AppDomain", ex);
            ConsoleLogService.Shared.Flush();
        };
        // A task nobody awaited that failed: recorded and marked seen, rather than lost.
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashLog.Write("Task", e.Exception);
            e.SetObserved();
        };

        // The copy that runs the Windows installer once the app has exited (see UpdateHelper): it
        // must not claim the app, build a window or touch the settings, so it is decided first.
        if (UpdateHelper.IsHelper(args)) { Environment.Exit(UpdateHelper.Run(args)); return; }

        // Before Avalonia, on purpose: a second launch must not build a window, a tray icon or a
        // set of ViewModels — each of which would start timers and wake listeners of its own —
        // only to tear them all down again.
        Claimed(SingleInstance.TryAcquire(out var alreadyRunning));
        if (alreadyRunning)
        {
            // The normal case: hand over to the copy that is already up and stop here.
            if (SingleInstance.SignalExistingInstance()) return;

            // Nobody answered. The likeliest reason is that the other copy is on its way out and
            // has not let go yet — an update relaunches the app the moment the installer finishes,
            // and refusing to start then would leave the user with no app at all after updating.
            //
            // Retrying the claim is safe in a way that "start anyway" would not be: the lock is
            // exclusive, so getting it proves the other process is gone. If it is still held, this
            // gives up rather than risk two copies running the same servers.
            for (var attempt = 0; attempt < 4 && Instance is null; attempt++)
            {
                Thread.Sleep(500);
                Claimed(SingleInstance.TryAcquire(out _));
            }

            // Still held and still silent. This used to end the launch right here, with no window
            // and no word: the user clicked the icon and nothing happened, which reads as a broken
            // app. Now the launch goes on to say so and keeps asking (see BlockedLaunchViewModel),
            // unless nobody clicked anything: a sign-in launch that is meant to stay out of sight
            // has a copy running already, which is all it was for.
            if (Instance is null)
            {
                if (LoginStartupService.IsLoginLaunch(args)) return;
                LaunchBlocked = true;
            }
        }

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            Instance?.Dispose();
        }
    }

    // Avalonia configuration, don't remove; also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
