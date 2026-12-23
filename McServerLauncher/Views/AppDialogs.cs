using Avalonia.Platform.Storage;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>The dialogs of the app, over its main window.</summary>
internal sealed class AppDialogs : IDialogService
{
    public Task ShowAsync(string message, string title) => MessageBox.ShowAsync(message, title);

    public Task<bool> ConfirmAsync(string message, string title) => MessageBox.ConfirmAsync(message, title);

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

    public async Task<PlayitAnswer?> AskPlayitAccountAsync()
    {
        if (AppWindows.Main is not { } owner) return null;

        var dialog = new PlayitApiKeyDialog();
        return await dialog.ShowDialog<bool>(owner) ? dialog.Answer : null;
    }
}
