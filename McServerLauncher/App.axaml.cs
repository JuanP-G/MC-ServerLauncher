using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using McServerLauncher.Localization;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views;

namespace McServerLauncher;

/// <summary>
/// The Avalonia application: the language, the tray icon and the main window, in that order.
/// </summary>
/// <remarks>
/// The saved language is applied here, before any window is created, which is why changing it needs
/// a restart — a window already built has its texts resolved.
/// </remarks>
public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        AppShell.Connect();                 // before any view model asks for a dialog
        Views.WholeNumberBoxes.Install();   // a number box left empty gets its number back
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // An exception that reaches the dispatcher is written down and the app carries on. Closing
        // would leave every server it started running with nothing to stop them, which is the worse
        // of the two outcomes for whoever is playing.
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            CrashLog.Write("UI", e.Exception);
            e.Handled = true;
        };

        // Apply the saved language BEFORE creating the window.
        var lang = new AppSettingsService().LoadLanguage();
        if (!string.IsNullOrWhiteSpace(lang))
        {
            try
            {
                var ci = new CultureInfo(lang);
                CultureInfo.CurrentUICulture = ci;
                CultureInfo.DefaultThreadCurrentUICulture = ci;
            }
            catch (Exception ex)
            {
                Safe.Note("Launcher", "the saved language is not valid, using the system's", ex);
                // Invalid language code: fall back to the system one.
            }
        }

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (Program.LaunchBlocked)
                ShowBlockedLaunch(desktop);
            else
                StartApp(desktop, shownByLifetime: true);
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Another copy holds the claim and does not answer: say so, and keep asking. The app itself is
    /// only built once that copy has gone (see <see cref="Program.LaunchBlocked"/>).
    /// </summary>
    private void ShowBlockedLaunch(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var viewModel = new BlockedLaunchViewModel(Program.RetryBlockedLaunch);
        var blocked = new BlockedLaunchWindow(viewModel);
        viewModel.Finished += outcome =>
        {
            // Freed: the app opens as if this had been the first launch. The window is replaced
            // before this one closes, or closing the last window would end the app.
            if (outcome == BlockedLaunchOutcome.Freed) StartApp(desktop, shownByLifetime: false);
            blocked.Close();
        };
        desktop.MainWindow = blocked;
    }

    /// <summary>Builds the main window and the tray icon: the app as it opens normally.</summary>
    /// <param name="desktop">The lifetime the main window is handed to.</param>
    /// <param name="shownByLifetime">True while the lifetime has not started yet and shows its
    /// MainWindow itself; false once it is running, when a window handed over has to be shown.</param>
    private void StartApp(IClassicDesktopStyleApplicationLifetime desktop, bool shownByLifetime)
    {
        var window = new MainWindow();
        // Here and nowhere else: see PcPower.
        var main = (MainViewModel)window.DataContext!;
        main.PowerOff = PcPower.TurnOffAsync;
        if (OperatingSystem.IsMacOS()) main.AskToPowerOff = PcPower.AskPermissionAsync;
        SetupTrayIcon(desktop);
        ExitWhenWindowsAsks(desktop, window);
        if (StartsHidden(desktop.Args))
        {
            // The lifetime shows its MainWindow when it starts; one handed over afterwards is
            // not shown. So the window exists and runs everything (servers, wake listeners,
            // Playit) and appears only when the tray icon is clicked.
            if (TrayAvailable)
            {
                // With the main window never shown, the first other window to close (a
                // notification) is "the last window" and the default mode ends the app. Only
                // the main window counts here; quitting goes through it (RequestExit) anyway.
                desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;

                // Both in the post, in this order: what Activate starts may ask for the main
                // window, which must be this one by then.
                Dispatcher.UIThread.Post(() =>
                {
                    desktop.MainWindow = window;
                    window.ActivateHidden();
                });
            }
            else
            {
                // No tray to come back from: minimized on the taskbar instead.
                window.WindowState = WindowState.Minimized;
                desktop.MainWindow = window;
            }
        }
        else
        {
            desktop.MainWindow = window;
            if (!shownByLifetime) window.Show();
        }

        // Launching the app again brings this window back rather than opening a second copy.
        // The event arrives on a pipe-listener thread, so it has to hop to the UI thread before
        // touching the window.
        Program.ActivationRequested += () => Dispatcher.UIThread.Post(() => RestoreMainWindow(desktop));

        // On Linux the desktop shortcut points at a copy of the icon, and updating replaces
        // only the AppImage — so without this, changing the app icon would never reach anyone
        // who already had a shortcut. Off the UI thread: it touches the disk and may shell out
        // to gtk-update-icon-cache, and nothing on screen is waiting for it.
        Task.Run(DesktopShortcutService.RefreshInstalledIcon);
    }

    /// <summary>
    /// Windows asking the app to close (an installer that needs its files, the session ending) stops the
    /// servers and exits, whatever the X is set to do.
    /// </summary>
    /// <remarks>
    /// Asked here and not in the window's own closing: a window that has never been shown (the launch at
    /// sign-in that stays in the tray) is not asked, and the app ended with its servers running. Only on
    /// Windows: on macOS this same event is the user's Quit, which the window answers.
    /// </remarks>
    internal static void ExitWhenWindowsAsks(IClassicDesktopStyleApplicationLifetime desktop, MainWindow window)
    {
        if (!OperatingSystem.IsWindows()) return;

        desktop.ShutdownRequested += (_, e) =>
        {
            // The shutdown ends the process itself, once the servers have saved.
            e.Cancel = true;
            WindowsCloseGuard.Hold();
            window.ExitNow();
        };
    }

    /// <summary>Whether this launch is the system's at sign-in, with the setting to stay out of sight.</summary>
    private static bool StartsHidden(string[]? args) =>
        LoginStartupService.IsLoginLaunch(args) && new AppSettingsService().Load().OpenAtLoginHidden;

    /// <summary>
    /// True once the tray icon exists. MainWindow only hides itself on minimize when this holds:
    /// without a tray there would be no way to bring the window back.
    /// </summary>
    public static bool TrayAvailable { get; private set; }

    /// <summary>
    /// System tray icon: lets the app live in the background while minimized to the tray (see
    /// MainWindow) and offers Show/Exit. Clicking the icon restores the window.
    /// </summary>
    private void SetupTrayIcon(IClassicDesktopStyleApplicationLifetime desktop)
    {
        try
        {
            var tray = new TrayIcon
            {
                Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://McServerLauncher/Resources/app.ico"))),
                ToolTipText = "MC Server Launcher",
                IsVisible = true
            };
            tray.Clicked += (_, _) => RestoreMainWindow(desktop);

            var menu = new NativeMenu();
            var show = new NativeMenuItem(Localizer.Get("Tray_Show"));
            show.Click += (_, _) => RestoreMainWindow(desktop);
            var exit = new NativeMenuItem(Localizer.Get("Tray_Exit"));
            exit.Click += (_, _) =>
            {
                // Same clean-shutdown path the window's X button uses.
                if (desktop.MainWindow is MainWindow mw)
                    mw.RequestExit();
                else
                    desktop.MainWindow?.Close();
            };
            menu.Items.Add(show);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(exit);
            tray.Menu = menu;

            TrayIcon.SetIcons(this, new TrayIcons { tray });
            TrayAvailable = true;
        }
        catch
        {
            // Some Linux desktops have no tray support; the app works fine without it.
        }
    }

    /// <summary>Brings the main window back from the tray (or from behind other windows).</summary>
    /// <remarks>
    /// The Topmost flick is not decoration. Windows refuses SetForegroundWindow to a process that
    /// isn't already in front, so when the request comes from a second launch of the app (see
    /// <see cref="Services.SingleInstance"/>) a plain Activate() only flashes the taskbar button.
    /// Briefly making the window topmost puts it in front for real; it is put back immediately so
    /// the window doesn't end up permanently hovering over everything else.
    /// </remarks>
    public static void RestoreMainWindow(IClassicDesktopStyleApplicationLifetime? desktop = null)
    {
        desktop ??= Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        if (desktop?.MainWindow is not { } w) return;

        // Normal first, then Show — not the other way round. Mapping a window that is still flagged
        // minimized is the same mistake that broke minimize-to-tray on Linux (see MainWindow): the
        // frame comes back but its contents are never redrawn.
        w.WindowState = WindowState.Normal;
        w.Show();

        var wasTopmost = w.Topmost;
        w.Topmost = true;
        w.Activate();

        // Long enough for the window manager to have acted on it. Posting the revert at Background
        // priority instead ran it inside the same frame, which put the window back down before
        // anything had a chance to raise it.
        DispatcherTimer.RunOnce(() => w.Topmost = wasTopmost, TimeSpan.FromMilliseconds(400));
    }
}
