using System.Runtime.InteropServices;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// The hidden window Avalonia wakes its thread with has to outlive the WM_CLOSE an installer sends to
/// every window of the app: without it the shutdown stopped half way, with the servers still running.
/// </summary>
public class WindowsCloseGuardTests
{
    private const uint WmClose = 0x0010;

    [Theory]
    [InlineData(false, false)]   // what Windows does by itself: closing it destroys it
    [InlineData(true, true)]
    public void AHiddenWindowOutlivesBeingClosedOnlyWhenHeld(bool hold, bool survives)
    {
        if (!OperatingSystem.IsWindows()) return;

        bool? alive = null;
        // A thread of its own: the guard takes in every window of the thread that calls it.
        var thread = new Thread(() =>
        {
            var window = CreateWindowEx(0, "STATIC", "", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero,
                IntPtr.Zero, IntPtr.Zero);
            if (window == IntPtr.Zero) return;

            if (hold) WindowsCloseGuard.Hold();
            SendMessage(window, WmClose, IntPtr.Zero, IntPtr.Zero);
            alive = IsWindow(window);
            if (alive == true) DestroyWindow(window);
        });
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));

        Assert.Equal(survives, alive);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW")]
    private static extern IntPtr CreateWindowEx(uint exStyle, string className, string name, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr window);
}
