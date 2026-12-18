using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace McServerLauncher.Services;

/// <summary>
/// Whether the system wants to be shown a pop-up right now.
/// </summary>
/// <remarks>
/// <para>
/// The app's toasts are its own windows, so Windows cannot hold them back the way it holds back its
/// notifications: the app has to ask. Three questions, because none of them answers for the others:
/// </para>
/// <list type="bullet">
/// <item>the notifications switch in Settings (the <c>ToastEnabled</c> registry value);</item>
/// <item>what the screen is doing: a full-screen game, a presentation, a locked session
/// (<c>SHQueryUserNotificationState</c>);</item>
/// <item>Do not disturb, which the previous call does <b>not</b> report: it still says
/// notifications are accepted. Only <c>ToastNotificationManagerForUser.NotificationMode</c> says so,
/// and older builds of Windows do not have it.</item>
/// </list>
/// <para>
/// A question that cannot be answered does not silence anything. On Linux and macOS nothing is asked.
/// </para>
/// </remarks>
internal static class SystemNotificationState
{
    /// <summary><c>QUNS_ACCEPTS_NOTIFICATIONS</c>: every other value is a reason to keep quiet.</summary>
    internal const int ShellAccepts = 5;

    /// <summary><c>ToastNotificationMode.Unrestricted</c>; priority only and alarms only are the others.</summary>
    internal const int ModeUnrestricted = 0;

    private const string PushNotificationsKey = @"Software\Microsoft\Windows\CurrentVersion\PushNotifications";

    /// <summary>True when a pop-up may be shown now. Asked every time: it changes while the app runs.</summary>
    public static bool AllowsPopups() =>
        !OperatingSystem.IsWindows() || Decide(ReadSwitch(), ReadShellState(), ReadMode());

    /// <summary>The rule, apart from the asking. A null answer is one that could not be had.</summary>
    internal static bool Decide(int? toastsSwitch, int? shellState, int? mode) =>
        toastsSwitch is not 0
        && shellState is null or ShellAccepts
        && mode is null or ModeUnrestricted;

    [SupportedOSPlatform("windows")]
    private static int? ReadSwitch()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PushNotificationsKey);
            return key?.GetValue("ToastEnabled") as int?;
        }
        catch (Exception)
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static int? ReadShellState()
    {
        try
        {
            return SHQueryUserNotificationState(out var state) == 0 ? state : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // The Windows Runtime is reached through its COM interfaces: the projection would need a
    // Windows-only target framework, and this one app is built for three systems.
    [SupportedOSPlatform("windows")]
    internal static int? ReadMode()
    {
        const string name = "Windows.UI.Notifications.ToastNotificationManager";
        var className = IntPtr.Zero;
        object? factory = null;
        object? manager = null;
        try
        {
            if (WindowsCreateString(name, name.Length, out className) != 0) return null;

            var iid = typeof(IToastNotificationManagerStatics5).GUID;
            if (RoGetActivationFactory(className, ref iid, out factory) != 0) return null;

            if (((IToastNotificationManagerStatics5)factory).GetDefault(out manager) != 0) return null;
            return ((IToastNotificationManagerForUser3)manager).GetNotificationMode(out var mode) == 0 ? mode : null;
        }
        catch (Exception)
        {
            // A Windows without the interface fails the cast.
            return null;
        }
        finally
        {
            if (manager is not null) Marshal.ReleaseComObject(manager);
            if (factory is not null) Marshal.ReleaseComObject(factory);
            if (className != IntPtr.Zero) _ = WindowsDeleteString(className);
        }
    }

    // Both interfaces are IInspectable, which the runtime no longer marshals: its three methods are
    // declared as placeholders so that the one that is called lands in the right slot.
    [ComImport, Guid("d6f5f569-d40d-407c-8989-88cab42cfd14"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotificationManagerStatics5
    {
        void GetIids();
        void GetRuntimeClassName();
        void GetTrustLevel();

        [PreserveSig]
        int GetDefault([MarshalAs(UnmanagedType.IUnknown)] out object manager);
    }

    [ComImport, Guid("3efcb176-6cc1-56dc-973b-251f7aacb1c5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotificationManagerForUser3
    {
        void GetIids();
        void GetRuntimeClassName();
        void GetTrustLevel();

        [PreserveSig]
        int GetNotificationMode(out int mode);
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, int length, out IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(
        IntPtr className, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object factory);
}
