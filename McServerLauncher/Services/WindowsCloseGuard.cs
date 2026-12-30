using System.Runtime.InteropServices;

namespace McServerLauncher.Services;

/// <summary>
/// Keeps the app's thread working while it shuts down because Windows asked it to close.
/// </summary>
/// <remarks>
/// <para>
/// An installer that replaces the app's files (<c>winget upgrade</c>, the setup run by hand) closes it
/// through the Restart Manager, which sends <c>WM_CLOSE</c> to every top-level window, hidden ones
/// included. One of those is the message window Avalonia wakes its thread with: closing it destroys it,
/// and from then on nothing that was awaited ever continues. The shutdown stopped half way, and what was
/// left after about half a minute was killed, with its servers still running and nobody to stop them.
/// </para>
/// <para>
/// Refusing the message is safe because the app is leaving anyway: the shutdown ends the process.
/// </para>
/// </remarks>
internal static class WindowsCloseGuard
{
    private const uint WmClose = 0x0010;

    // Kept in a field: Windows calls it for as long as the windows live, and holds no reference to it.
    private static readonly SubclassProc Refuse = (window, message, wParam, lParam, _, _) =>
        message == WmClose ? IntPtr.Zero : DefSubclassProc(window, message, wParam, lParam);

    /// <summary>From here on, no window of the calling thread can be closed from outside.</summary>
    /// <remarks>Call it on the UI thread: only the thread that owns a window can do this to it.</remarks>
    public static void Hold()
    {
        if (!OperatingSystem.IsWindows()) return;

        try
        {
            EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
            {
                SetWindowSubclass(window, Refuse, 1, 0);
                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            Safe.Note("Shutdown", "holding the windows open", ex);
        }
    }

    private delegate IntPtr SubclassProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam,
        nuint id, nuint data);

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr lParam);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr window, SubclassProc proc, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint thread, EnumWindowsProc callback, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
