using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;

namespace McServerLauncher.Services;

/// <summary>Runs one command of Windows' own <c>cmd.exe</c> as administrator, after Windows asks the user.</summary>
/// <remarks>
/// Never the app's own executable: a portable copy lives in a folder anyone running as the user can write
/// to, and what is approved in that prompt should not be a file that may have been replaced.
/// </remarks>
[SupportedOSPlatform("windows")]
internal static class WindowsElevation
{
    private const int ErrorCancelled = 1223;   // the user answered "no" to the elevation prompt

    /// <summary>Runs it, waits for it to end and returns its exit code. Blocks while the prompt is up.</summary>
    /// <param name="arguments">What <c>cmd.exe</c> is given, <c>/c</c> included.</param>
    /// <exception cref="OperationCanceledException">The user declined the prompt.</exception>
    public static int RunCmd(string arguments)
    {
        var system = Environment.SystemDirectory;
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(system, "cmd.exe"),
                Arguments = arguments,
                WorkingDirectory = system,
                UseShellExecute = true,      // required by Verb, and what makes Windows show the prompt
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            }) ?? throw new InvalidOperationException("The command did not start.");

            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == ErrorCancelled)
        {
            throw new OperationCanceledException("The administrator prompt was declined.", e);
        }
    }
}
