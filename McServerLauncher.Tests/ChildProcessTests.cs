using System.Diagnostics;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>A server that runs as two processes has both counted.</summary>
public class ChildProcessTests
{
    /// <summary>
    /// A shell with one child, as a server and its engine. The test host cannot be the parent: tests
    /// running at the same time start a <c>sleep</c> of their own under it, and any of them would do.
    /// </summary>
    private static Process StartParent()
    {
        var psi = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("cmd.exe", "/c ping -n 60 127.0.0.1 >nul")
            // In the background: a shell may turn into its last command instead of starting a child.
            : new ProcessStartInfo("/bin/sh", "-c \"sleep 60 & wait\"");
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        return Process.Start(psi)!;
    }

    /// <summary>The shell's child, which takes a moment to be there.</summary>
    private static async Task<Process?> FindWhenStartedAsync(Process parent, string name)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(20))
        {
            if (ChildProcess.Find(parent.Id, name) is { } found) return found;
            await Task.Delay(20);
        }
        return null;
    }

    [Fact]
    public async Task AChildIsFoundByNameAndOnlyUnderItsOwnParent()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return;
        var name = OperatingSystem.IsWindows() ? "ping" : "sleep";

        using var one = StartParent();
        using var other = StartParent();
        try
        {
            using var childOfOne = await FindWhenStartedAsync(one, name);
            using var childOfOther = await FindWhenStartedAsync(other, name);

            Assert.NotNull(childOfOne);
            Assert.NotNull(childOfOther);
            Assert.NotEqual(childOfOne.Id, childOfOther.Id);
            Assert.Null(ChildProcess.Find(childOfOne.Id, name));
            Assert.Null(ChildProcess.Find(one.Id, "no-such-child"));
        }
        finally
        {
            one.Kill(entireProcessTree: true);
            other.Kill(entireProcessTree: true);
        }
    }
}
