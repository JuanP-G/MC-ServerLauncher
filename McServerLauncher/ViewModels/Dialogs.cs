using Avalonia.Controls;
using Avalonia.Platform.Storage;
using McServerLauncher.Services;
using McServerLauncher.Views;

namespace McServerLauncher.ViewModels;

/// <summary>
/// The questions and notices a view model puts to the user, behind an interface so what it does
/// with the answer can be run without a window.
/// </summary>
/// <remarks>
/// View models used to call <see cref="MessageBox"/> directly, which tied every "are you sure?" to a
/// real window: the decision that follows it could only be tried by clicking. They now go through
/// <see cref="Dialogs.Current"/>, which shows the real dialog unless a test has put a stand-in there.
/// </remarks>
public interface IDialogService
{
    /// <summary>Tells the user something and waits for it to be dismissed.</summary>
    Task ShowAsync(string message, string title, Window? owner = null);

    /// <summary>Asks a yes/no question. True when the user accepts.</summary>
    Task<bool> ConfirmAsync(string message, string title, Window? owner = null);

    /// <summary>Asks where to save a zip file. Null when the user gives up.</summary>
    Task<string?> PickZipDestinationAsync(string title, string suggestedName);

    /// <summary>Asks what to do about a server whose mods or plugins lack something they need.</summary>
    Task<MissingDependenciesChoice> AskMissingDependenciesAsync(string serverName,
        IReadOnlyList<ContentDependencyCheck.Missing> missing);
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

/// <summary>The dialog service the app uses, replaceable for tests.</summary>
/// <remarks>
/// A single ambient instance rather than a constructor parameter: view models are created in a dozen
/// places with just their config, and the dialog is only ever one — the app's own message box.
/// </remarks>
public static class Dialogs
{
    /// <summary>The service in use. The real message box unless replaced.</summary>
    public static IDialogService Current { get; set; } = new MessageBoxDialogService();

    private sealed class MessageBoxDialogService : IDialogService
    {
        public Task ShowAsync(string message, string title, Window? owner = null) =>
            MessageBox.ShowAsync(message, title, owner);

        public Task<bool> ConfirmAsync(string message, string title, Window? owner = null) =>
            MessageBox.ConfirmAsync(message, title, owner);

        public async Task<string?> PickZipDestinationAsync(string title, string suggestedName)
        {
            if (AppWindows.Main is not { } top) return null;

            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                DefaultExtension = "zip",
                SuggestedFileName = suggestedName,
                FileTypeChoices = new[] { new FilePickerFileType("ZIP Archive") { Patterns = new[] { "*.zip" } } }
            });

            return file?.Path.LocalPath;
        }

        public async Task<MissingDependenciesChoice> AskMissingDependenciesAsync(string serverName,
            IReadOnlyList<ContentDependencyCheck.Missing> missing)
        {
            if (AppWindows.Main is not { } owner)
            {
                // No window to own it means no way to show it. Treated as "start anyway" rather than
                // "cancel": the user pressed Start, and swallowing that because of a missing owner
                // would look exactly like the button not working.
                return MissingDependenciesChoice.StartAnyway;
            }

            var dialog = new MissingDependenciesDialog(serverName, missing);
            await dialog.ShowDialog(owner);
            return dialog.Choice;
        }
    }
}
