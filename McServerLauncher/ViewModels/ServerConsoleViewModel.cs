using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>What a console needs from the server it belongs to.</summary>
/// <param name="Name">The server's name: which log on disk the lines go to.</param>
/// <param name="IsRunning">Whether a command typed now has anywhere to go.</param>
/// <param name="CanBeAsked">Whether the server can be asked for its own command list.</param>
/// <param name="Submit">Sends a command the user typed.</param>
/// <param name="Ask">Sends a line the console asks on its own account.</param>
/// <param name="Players">Who the command box can offer by name.</param>
internal sealed record ConsoleHost(
    Func<string> Name,
    Func<bool> IsRunning,
    Func<bool> CanBeAsked,
    Action<string> Submit,
    Action<string> Ask,
    Func<CompletionContext> Players);

/// <summary>
/// A server's console: its lines and filters, the command box, its help and what completes it.
/// </summary>
public sealed partial class ServerConsoleViewModel : ObservableObject
{
    private readonly ConsoleHost _host;

    internal ServerConsoleViewModel(ConsoleHost host)
    {
        _host = host;
        _console.Rebuilt += () => OnPropertyChanged(nameof(IsConsoleFiltered));
    }

    /// <summary>The lines that just went on screen, for whoever reacts to what they say.</summary>
    internal event Action<IReadOnlyList<ConsoleLine>>? Flushed
    {
        add => _console.Flushed += value;
        remove => _console.Flushed -= value;
    }

    /// <summary>A line for the console and for the log on disk. Safe from any thread.</summary>
    internal void Add(string text, ConsoleLineKind kind)
    {
        // Off the UI thread on purpose (this is often called from a background thread): file I/O
        // shouldn't block UiThread's dispatch of the in-memory console update. The file keeps the
        // plain text — the kind is a way of looking at the console, not part of the record.
        ConsoleLogService.Shared.Log(_host.Name(), text);

        _console.Enqueue(new ConsoleLine(text, kind));
    }

    /// <summary>The lines of the console, what is shown after the filters, and how they arrive.</summary>
    private readonly ConsoleBuffer _console = new();

    /// <summary>Lines of the embedded console (server stdout/stderr + the launcher's own).</summary>
    public BulkObservableCollection<ConsoleLine> ConsoleLines => _console.Lines;

    /// <summary>
    /// The lines currently shown in the console UI: all of <see cref="ConsoleLines"/> when nothing
    /// is filtered, or the matching subset (kept in order, updated incrementally as new lines
    /// arrive) while a search is typed or a category is switched off.
    /// </summary>
    public BulkObservableCollection<ConsoleLine> VisibleConsoleLines => _console.Visible;

    [ObservableProperty]
    private string _consoleFilter = string.Empty;

    partial void OnConsoleFilterChanged(string value) => _console.Filter = value;

    /// <summary>One switch per kind of line, in the order they appear along the top of the console.</summary>
    public IReadOnlyList<ConsoleKindFilter> ConsoleKinds => _console.Kinds;

    /// <summary>True while anything at all is being hidden, so the UI can offer to undo it.</summary>
    public bool IsConsoleFiltered => _console.IsFiltered;

    /// <summary>Switches every category back on and clears the search.</summary>
    [RelayCommand]
    private void ShowAllConsoleKinds()
    {
        _console.ShowAllKinds();
        ConsoleFilter = string.Empty;
    }

    /// <summary>Repaints the console and its switches after the colours change in the settings.</summary>
    public void RefreshConsoleColours() => _console.RefreshColours();

    [RelayCommand]
    private void ClearConsole() => _console.Clear();

    [ObservableProperty]
    private string _commandText = string.Empty;

    [ObservableProperty]
    private bool _isCommandHelpOpen;

    /// <summary>Common commands with their explanation (for the console help).</summary>
    public IReadOnlyList<CommandHelp> CommandHelp => SharedCommandHelp;

    /// <summary>Builds a localized help entry from a resx key pair (Cmd_X_Title / Cmd_X_Desc).</summary>
    private static CommandHelp Cmd(string insert, string key) =>
        new(insert, Localizer.Get(key + "_Title"), Localizer.Get(key + "_Desc"));

    private static readonly IReadOnlyList<CommandHelp> SharedCommandHelp = new List<CommandHelp>
    {
        Cmd("say ", "Cmd_Say"),
        Cmd("list", "Cmd_List"),
        Cmd("op ", "Cmd_Op"),
        Cmd("deop ", "Cmd_Deop"),
        Cmd("kick ", "Cmd_Kick"),
        Cmd("ban ", "Cmd_Ban"),
        Cmd("pardon ", "Cmd_Pardon"),
        Cmd("whitelist add ", "Cmd_WlAdd"),
        Cmd("whitelist remove ", "Cmd_WlRemove"),
        Cmd("gamemode ", "Cmd_Gamemode"),
        Cmd("tp ", "Cmd_Tp"),
        Cmd("give ", "Cmd_Give"),
        Cmd("time set ", "Cmd_TimeSet"),
        Cmd("weather ", "Cmd_Weather"),
        Cmd("difficulty ", "Cmd_Difficulty"),
        Cmd("gamerule ", "Cmd_Gamerule"),
        Cmd("seed", "Cmd_Seed"),
        Cmd("save-all", "Cmd_SaveAll"),
        Cmd("stop", "Cmd_Stop"),
    };

    private bool CanSend => _host.IsRunning() && !string.IsNullOrWhiteSpace(CommandText);

    [RelayCommand(CanExecute = nameof(CanSend))]
    private void SendCommand()
    {
        var cmd = ServerCommandPipe.OneLine(CommandText).Trim();   // what the console shows is what is sent
        if (cmd.Length == 0) return;
        _host.Submit(cmd);
        CommandText = string.Empty;
    }

    partial void OnCommandTextChanged(string value)
    {
        SendCommandCommand.NotifyCanExecuteChanged();
        UpdateCompletion();
    }

    /// <summary>Puts the chosen help command into the box (ready to complete and send).</summary>
    [RelayCommand]
    private void UseCommand(CommandHelp? item)
    {
        if (item is null) return;
        CommandText = item.Insert;
        IsCommandHelpOpen = false;
    }
}
