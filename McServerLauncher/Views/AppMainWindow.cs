using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>The main window as the view models see it. Looked up on every call: it can change.</summary>
internal sealed class AppMainWindow : IAppWindow
{
    public bool Exists => AppWindows.Main is not null;

    public bool IsHidden => AppWindows.Main is not { IsVisible: true };

    public bool IsInactive =>
        AppWindows.Main is not { IsVisible: true, IsActive: true } window
        || window.WindowState == WindowState.Minimized;

    public async Task<bool> CopyAsync(string text)
    {
        if (AppWindows.Main?.Clipboard is not { } clipboard) return false;
        try
        {
            await clipboard.SetTextAsync(text);
            return true;
        }
        catch (Exception ex)
        {
            // Windows gives the clipboard to one program at a time, and says no to the rest meanwhile.
            Safe.Note("clipboard", "copy", ex);
            return false;
        }
    }

    public async Task<bool> CopyFileAsync(string path)
    {
        if (AppWindows.Main is not { Clipboard: { } clipboard } window) return false;
        try
        {
            if (await window.StorageProvider.TryGetFileFromPathAsync(path) is not { } file) return false;
            await clipboard.SetFileAsync(file);
            return true;
        }
        catch (Exception ex)
        {
            Safe.Note("clipboard", "copy a file", ex);
            return false;
        }
    }
}
