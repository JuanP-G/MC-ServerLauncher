using System.Collections;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>
/// The main window: the server list, the selected server's console, its stats and its players.
/// </summary>
/// <remarks>
/// Closing it with the X hides it to the tray instead of quitting, so the servers keep running;
/// <see cref="RequestExit"/> is the one path that really shuts down.
/// </remarks>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private bool _shuttingDown;
    private bool _exitRequested;
    private bool _cannotWait;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        _viewModel.Panels = new ServerPanels
        {
            SavesFolder = SinglePlayerWorldReader.DefaultSavesFolder(),
            WorldsAsCards = () => _viewModel.Settings.WorldsAsCards,
            KeepWorldsAsCards = cards => _viewModel.Settings.WorldsAsCards = cards,
        };
        DataContext = _viewModel;
        // Opened and not Loaded, which Avalonia also raises for a window that has never been shown: with
        // the app starting hidden, the warning below failed for want of a visible owner and was lost.
        Opened += async (_, _) =>
        {
            // Switch everything on once there is a window: the Playit agent, the update check and
            // each server's own watching. The constructor only assembled them, so nothing has
            // polled, opened a socket or called GitHub before this point.
            _viewModel.Activate();

            // Warn about a corrupt servers.json first (rare), then open Novedades if the app was
            // just updated.
            await _viewModel.WarnIfServersFileWasCorruptAsync();
            _viewModel.OpenNewsIfUpdated();
        };

        // Back in front (from another app, the taskbar or the tray): look at the notices file if the copy
        // is not recent, so a notice that came while the user was away is there when they are.
        Activated += (_, _) => _viewModel.NewsFeed.OnWindowActivated();

        // When switching servers, go back to the Console tab. Otherwise the previously selected tab
        // (e.g. Mods) could stay shown for a server that doesn't have it (a vanilla server).
        //
        // Before the change and not after it, which is the difference between a switch that feels
        // instant and one that does not. The whole right-hand pane hangs off SelectedServer, so by
        // the time PropertyChanged runs the heavy tab — Players, with its lists, or Mods — has
        // already been rebuilt for the server just selected, only to be thrown away a line later.
        // Switching away first means the work is never done at all.
        _viewModel.PropertyChanging += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedServer))
                ServerTabs.SelectedIndex = 0;
        };

        // A name pressed in the chat: its profile is on the Players tab, which the chat knows nothing about.
        AddHandler(ServerChatView.PlayerOpenedEvent, (_, _) => ServerTabs.SelectedItem = PlayersTab);

        InitCommandCompletion();

    }

    /// <summary>
    /// Switches everything on without showing the window: the launch at sign-in that stays in the
    /// tray. What needs the window on screen (the warning about a damaged servers file, the news
    /// after an update) waits for <c>Opened</c>, when the tray icon brings the window up.
    /// </summary>
    public void ActivateHidden() => _viewModel.Activate();

    /// <summary>
    /// Optional minimize-to-tray (see settings): minimizing hides the window, so it leaves the taskbar
    /// and lives on only as the tray icon while the servers keep running. Also guarded by
    /// <see cref="App.TrayAvailable"/>: on a desktop with no tray there would be no way to bring the
    /// window back, so there minimize always keeps its normal behavior.
    /// </summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property != WindowStateProperty || WindowState != WindowState.Minimized) return;
        if (!WindowBehavior.MinimizeToTray || !App.TrayAvailable) return;

        // Hide FIRST, and only then clear the minimized state — while the window is already gone.
        //
        // The order is the whole point, and getting it backwards is worse than either alternative.
        // Restoring the window before hiding it asks the window manager to map it and unmap it in
        // the same breath; those are asynchronous, so the map can land last and leave a mapped
        // window whose contents were never painted — a bare frame sitting on the desktop. Hiding
        // first issues exactly one operation to the window manager, so there is nothing to race.
        //
        // Clearing the state afterwards still matters: it is only ever read again by the next
        // Show(), and mapping a window that is still flagged minimized is what used to bring it
        // back empty. Setting it here costs nothing because an unmapped window has nothing to draw.
        Hide();
        WindowState = WindowState.Normal;
    }

    /// <summary>
    /// Quits the app (stops servers and exits). Used by the tray's Exit menu, and the only way out
    /// when close-to-tray is enabled and the X no longer quits.
    /// </summary>
    public void RequestExit()
    {
        _exitRequested = true;
        Close();
    }

    /// <summary>
    /// Quits because Windows is closing the app: like <see cref="RequestExit"/>, without stopping to
    /// show settings that have not been saved. It would not wait for an answer.
    /// </summary>
    internal void ExitNow()
    {
        _cannotWait = true;
        RequestExit();
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        // Never let the toolkit close the window: every way out ends in Environment.Exit below.
        e.Cancel = true;

        // A colour typed less than half a second ago is still waiting for typing to pause.
        _viewModel.Settings.CommitColours();

        // Close-to-tray (see settings) hides the window and leaves the tray's Exit menu
        // (RequestExit) as the way out. Same tray guard as minimize. Unsaved server settings put
        // themselves on screen once and a second close goes ahead, until they are saved or thrown
        // away (see DetailAreaViewModel.HoldCloseForUnsavedSettings); not while the window is in the
        // tray, where there is nobody looking to be told.
        switch (CloseDecision.Next(_shuttingDown, _exitRequested,
                    WindowBehavior.CloseToTray && App.TrayAvailable, IsVisible,
                    _cannotWait || _viewModel.Detail.CloseAlreadyHeld,
                    _viewModel.Detail.HoldCloseForUnsavedSettings))
        {
            case CloseStep.HideToTray:
                Hide();
                break;

            case CloseStep.HoldForUnsavedSettings:
                break;

            case CloseStep.ShutDown:
                _shuttingDown = true;
                if (_viewModel.AnyServerRunning)
                    Title = Localizer.Get("Msg_ClosingTitle");

                // We've already saved the config and stopped the servers in here.
                await _viewModel.ShutdownAllAsync();

                // Immediate exit: avoids the time the toolkit takes to release its resources.
                Environment.Exit(0);
                break;
        }
    }

    private void ConsoleCopy_Click(object? sender, RoutedEventArgs e)
        => _ = CopyConsoleAsync(selectedOnly: true);

    private void ConsoleCopyAll_Click(object? sender, RoutedEventArgs e)
        => _ = CopyConsoleAsync(selectedOnly: false);

    private void ConsoleList_KeyDown(object? sender, KeyEventArgs e)
    {
        var copy = Avalonia.VisualTree.VisualExtensions.GetPlatformSettings(this)?.HotkeyConfiguration.Copy;
        if (IsCopy(e, copy))
        {
            _ = CopyConsoleAsync(selectedOnly: true);
            e.Handled = true;
        }
    }

    /// <summary>
    /// Whether a key press is this system's Copy: Cmd+C on macOS, Ctrl+C (or Ctrl+Insert) elsewhere.
    /// </summary>
    /// <remarks>Ctrl+C was written in, so on a Mac the usual Cmd+C copied nothing from the console.</remarks>
    internal static bool IsCopy(KeyEventArgs e, IEnumerable<KeyGesture>? copyGestures) =>
        copyGestures is not null
            ? copyGestures.Any(gesture => gesture.Matches(e))
            : e.Key == Key.C && e.KeyModifiers.HasFlag(KeyModifiers.Control);

    private async Task CopyConsoleAsync(bool selectedOnly)
    {
        IList source = selectedOnly && ConsoleList.SelectedItems is { Count: > 0 }
            ? ConsoleList.SelectedItems
            : ConsoleList.Items;

        // Named explicitly rather than relying on ToString(). A console line is a record now, and a
        // record's generated ToString prints "ConsoleLine { Text = …, Kind = … }" — which would have
        // compiled cleanly and quietly filled the clipboard with that instead of the log. The record
        // overrides ToString for exactly this reason; saying so here means the two can never disagree.
        var lines = source.Cast<object?>()
            .Select(o => o is ConsoleLine line ? line.Text : o?.ToString() ?? string.Empty);
        var text = string.Join(Environment.NewLine, lines);
        if (!string.IsNullOrEmpty(text) && Clipboard is not null)
        {
            try { await Clipboard.SetTextAsync(text); } catch { /* clipboard busy */ }
        }
    }
}
