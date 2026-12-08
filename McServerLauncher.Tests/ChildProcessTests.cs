using System.Diagnostics;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>A server that runs as two processes has both counted.</summary>
public class ChildProcessTests
{
    [Fact]
    public void AChildIsFoundByNameAndOnlyUnderItsOwnParent()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return;
        var (program, count) = OperatingSystem.IsWindows() ? ("ping", "-n") : ("sleep", "");
        var psi = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        if (count.Length > 0) { psi.ArgumentList.Add(count); psi.ArgumentList.Add("20"); psi.ArgumentList.Add("127.0.0.1"); }
        else psi.ArgumentList.Add("20");

        using var child = Process.Start(psi)!;
        try
        {
            using var found = ChildProcess.Find(Environment.ProcessId, child.ProcessName);
            Assert.Equal(child.Id, found?.Id);
            Assert.Null(ChildProcess.Find(child.Id, child.ProcessName));
        }
        finally
        {
            child.Kill();
        }
    }
}
