using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>
/// The questions and notices a view model puts to the user, behind an interface so what it does
/// with the answer can be run without a window.
/// </summary>
/// <remarks>
/// The real one is in <c>Views/AppDialogs</c>, and a view model reaches it through
/// <see cref="Shell.Dialogs"/>. Nobody says which window owns a dialog: it is always the main one.
/// </remarks>
public interface IDialogService
{
    /// <summary>Tells the user something and waits for it to be dismissed.</summary>
    Task ShowAsync(string message, string title);

    /// <summary>Asks a yes/no question. True when the user accepts.</summary>
    Task<bool> ConfirmAsync(string message, string title);

    /// <summary>Asks where to save a zip file. Null when the user gives up.</summary>
    Task<string?> PickZipDestinationAsync(string title, string suggestedName);

    /// <summary>Asks what to do about a server whose mods or plugins lack something they need.</summary>
    Task<MissingDependenciesChoice> AskMissingDependenciesAsync(string serverName,
        IReadOnlyList<ContentDependencyCheck.Missing> missing);

    /// <summary>Asks for the Playit account to connect. Null when the user gives up.</summary>
    Task<PlayitAnswer?> AskPlayitAccountAsync();
}

/// <summary>What the user decided about a server whose content is missing something.</summary>
public enum MissingDependenciesChoice
{
    /// <summary>Do not start. The default for anything unexpected, including closing the window.</summary>
    Cancel,

    /// <summary>Fetch what is missing, then start.</summary>
    InstallAndStart,

    /// <summary>Start as things are.</summary>
    StartAnyway
}
