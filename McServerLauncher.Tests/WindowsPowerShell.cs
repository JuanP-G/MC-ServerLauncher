using System.Diagnostics;

namespace McServerLauncher.Tests;

/// <summary>Runs a command in Windows PowerShell 5.1, the one the maintainer's scripts are run with.</summary>
internal static class WindowsPowerShell
{
    /// <summary>Everything it wrote, both streams together.</summary>
    public static string Run(string command)
    {
        var info = new ProcessStartInfo("powershell.exe")
        {
            // Non-interactive: a script that asks for something fails instead of waiting for ever.
            ArgumentList = { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", command },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        // Tests started from PowerShell 7 inherit its module path, and 5.1 then fails to load its own
        // modules ("Get-FileHash is not recognized"). Without the variable it builds the right one.
        info.Environment.Remove("PSModulePath");

        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(90_000))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("PowerShell did not finish: " + command);
        }
        return output.Result + errors.Result;
    }
}
