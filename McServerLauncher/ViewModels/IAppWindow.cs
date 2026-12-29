namespace McServerLauncher.ViewModels;

/// <summary>What a view model may ask about the app's main window, and of its clipboard.</summary>
/// <remarks>
/// Hidden and inactive are two questions. Work nobody can see slows down only when the window is hidden;
/// a notification is worth raising as soon as nobody is looking, with the window still on screen.
/// </remarks>
public interface IAppWindow
{
    /// <summary>True once there is a window, on screen or not, for a question to be put over.</summary>
    bool Exists { get; }

    /// <summary>
    /// True when the window is not on screen at all: in the tray, or not there yet. Minimized is not hidden.
    /// </summary>
    bool IsHidden { get; }

    /// <summary>
    /// True when nobody is looking at the app: hidden, minimized or just not focused.
    /// </summary>
    bool IsInactive { get; }

    /// <summary>Puts a text on the clipboard.</summary>
    /// <returns>False when it could not: another program holds the clipboard, or there is no window.</returns>
    Task<bool> CopyAsync(string text);

    /// <summary>Puts a file on the clipboard, for another program to paste it as an attachment.</summary>
    /// <returns>False when it could not, or the file is not there.</returns>
    Task<bool> CopyFileAsync(string path);
}
