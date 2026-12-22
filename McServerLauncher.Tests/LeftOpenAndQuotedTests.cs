using System.Diagnostics;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>Small things the 2026-11-09 audit found left open, made twice, or unquoted.</summary>
public class LeftOpenAndQuotedTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mcl-left-" + Guid.NewGuid()
        .ToString("N"));

    public LeftOpenAndQuotedTests() => Directory.CreateDirectory(_dir);

    private static Process Sleeper()
    {
        var start = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("cmd.exe", "/c ping -n 60 127.0.0.1")
            : new ProcessStartInfo("sleep", "60");
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        return new Process { StartInfo = start };
    }

    /// <summary>A disposed Process no longer answers for its id.</summary>
    private static async Task AssertGetsDisposedAsync(Process process)
    {
        for (var i = 0; i < 200; i++)
        {
            try { _ = process.Id; }
            catch (InvalidOperationException) { return; }
            await Task.Delay(50);
        }
        Assert.Fail("the agent's process was never disposed");
    }

    [Fact]
    public async Task StoppingTheAgentLetsGoOfItsProcess()
    {
        using var runner = new PlayitAgentRunner(_dir);
        var agent = Sleeper();
        runner.StartProcess(agent, "key", () => { });

        runner.Stop();

        await AssertGetsDisposedAsync(agent);
    }

    [Fact]
    public async Task ReconnectingWithAnotherKeyLetsGoOfTheOldProcess()
    {
        using var runner = new PlayitAgentRunner(_dir);
        var agent = Sleeper();
        runner.StartProcess(agent, "old key", () => { });

        Assert.False(runner.AlreadyRunningWith("new key"));

        await AssertGetsDisposedAsync(agent);
    }

    [Fact]
    public async Task TwoThreadsAskingForAHistoryOpenOneStore()
    {
        var id = "twice-" + Guid.NewGuid().ToString("N");
        var made = new List<PlayerHistoryStore>();
        PlayerHistoryStore Slow(string _)
        {
            Thread.Sleep(200);   // long enough for the other thread to ask while this one builds
            var store = new PlayerHistoryStore(Path.Combine(_dir, "history"));
            lock (made) made.Add(store);
            return store;
        }

        var both = await Task.WhenAll(
            Task.Run(() => PlayerHistoryStore.For(id, Slow)),
            Task.Run(() => PlayerHistoryStore.For(id, Slow)));

        Assert.Single(made);
        Assert.Same(both[0], both[1]);
        made[0].Dispose();
    }

    [Fact]
    public void RunBatStartsAJavaAndAJarWithAnyLegalName()
    {
        if (!OperatingSystem.IsWindows()) return;

        // "&" splits a command, "%name%" is replaced and "^" escapes, unless quoted or doubled.
        var folder = Path.Combine(_dir, "Tom & Jerry 100%OS% (x)^1");
        Directory.CreateDirectory(folder);
        var java = Path.Combine(folder, "fake&java.cmd");
        File.WriteAllText(java, "@echo %* > \"%~dp0args.txt\"\r\n");

        new ServerCreationService().WriteRunBat(folder, 1, 2, "a&b %TEMP%.jar", java);

        var start = new ProcessStartInfo("cmd.exe", @"/c .\run.bat")
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        };
        using var cmd = Process.Start(start)!;
        cmd.StandardInput.Close();   // the "pause" at the end
        Assert.True(cmd.WaitForExit(30_000));

        var output = File.ReadAllText(Path.Combine(folder, "args.txt"));
        Assert.Contains("-jar \"a&b %TEMP%.jar\" nogui", output);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best-effort */ }
    }
}
