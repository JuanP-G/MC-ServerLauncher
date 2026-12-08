using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace McServerLauncher.Services;

/// <summary>
/// Finds a process by name among the children of another: what a server that runs as two processes
/// needs for its memory and CPU to be counted whole.
/// </summary>
internal static class ChildProcess
{
    /// <summary>
    /// The child of <paramref name="parentId"/> called <paramref name="name"/>, or null. The caller
    /// disposes it. Windows and Linux; elsewhere always null.
    /// </summary>
    public static Process? Find(int parentId, string name)
    {
        Process? found = null;
        foreach (var candidate in Process.GetProcessesByName(name))
        {
            if (found is null && ParentOf(candidate) == parentId) found = candidate;
            else candidate.Dispose();
        }
        return found;
    }

    private static int? ParentOf(Process process)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var info = new BasicInformation();
                return NtQueryInformationProcess(process.Handle, 0, ref info, Marshal.SizeOf<BasicInformation>(), out _) == 0
                    ? (int)info.InheritedFromUniqueProcessId
                    : null;
            }

            if (OperatingSystem.IsLinux())
            {
                // "pid (name) state ppid …"; the name may itself hold spaces and brackets.
                var stat = File.ReadAllText($"/proc/{process.Id}/stat");
                var fields = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
                return int.Parse(fields[1], System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        catch
        {
            // Ended while being asked, or not ours to open.
        }
        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInformation
    {
        public IntPtr ExitStatus;
        public IntPtr PebBaseAddress;
        public IntPtr AffinityMask;
        public IntPtr BasePriority;
        public IntPtr UniqueProcessId;
        public IntPtr InheritedFromUniqueProcessId;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr process, int informationClass,
        ref BasicInformation information, int length, out int returned);
}
