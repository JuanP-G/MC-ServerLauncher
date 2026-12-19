using System.Diagnostics;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// The app's runner against the real <c>playitd</c> 2.1.1, only when <c>MCSL_PLAYITD_EXE</c> names one
/// (the verified <c>playitd-windows-x86_64-signed.exe</c>, or <c>playit-linux-amd64</c>). Without it
/// every test returns at once.
/// </summary>
/// <remarks>
/// No real key is ever used: one the agent cannot even read, which it refuses by itself, and one in
/// the right shape that belongs to no account. The agent runs from a folder of its own, never the app's, so the app's key file is
/// never touched.
/// </remarks>
public sealed class PlayitAgentStdioRealTests : IDisposable
{
    private readonly string? _exe = Environment.GetEnvironmentVariable("MCSL_PLAYITD_EXE");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mcsl-playitd-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch { /* best-effort */ }
    }

    private PlayitAgentRunner Runner()
    {
        Directory.CreateDirectory(_dir);
        return new PlayitAgentRunner(_dir) { BinaryProvider = () => Task.FromResult(_exe!) };
    }

    private static async Task<bool> Until(Func<bool> done, TimeSpan within)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            if (watch.Elapsed > within) return false;
            await Task.Delay(50);
        }
        return true;
    }

    private static int AgentsRunningFrom(string dir) =>
        Process.GetProcesses().Count(p =>
        {
            using (p)
            {
                try { return p.MainModule?.FileName?.StartsWith(dir, StringComparison.OrdinalIgnoreCase) == true; }
                catch { return false; }
            }
        });

    [Fact]
    public async Task AKeyTheAgentCannotReadIsShownAsRejectedAndTheAgentIsStopped()
    {
        if (string.IsNullOrEmpty(_exe)) return;
        var exe = Path.Combine(_dir, "playitd" + Path.GetExtension(_exe));
        Directory.CreateDirectory(_dir);
        File.Copy(_exe, exe);
        using var runner = new PlayitAgentRunner(_dir) { BinaryProvider = () => Task.FromResult(exe) };

        await runner.StartAsync("not-a-key");

        Assert.True(await Until(() => runner.State == AgentRunState.Failed, TimeSpan.FromSeconds(15)),
            $"still {runner.State}");
        Assert.Equal(Localizer.Get("Pk_Agent_KeyRejected"), runner.LastError);
        Assert.True(await Until(() => AgentsRunningFrom(_dir) == 0, TimeSpan.FromSeconds(5)), "the agent is still running");
        Assert.False(File.Exists(Path.Combine(_dir, "agent-secret")), "the key file outlived the agent");
        Assert.True(runner.HasSecret);   // Retry and Change code still have it
    }

    [Fact]
    public async Task StoppingEndsTheAgentAtOnce()
    {
        if (string.IsNullOrEmpty(_exe)) return;
        var exe = Path.Combine(_dir, "playitd" + Path.GetExtension(_exe));
        Directory.CreateDirectory(_dir);
        File.Copy(_exe, exe);
        using var runner = new PlayitAgentRunner(_dir) { BinaryProvider = () => Task.FromResult(exe) };
        // A key in the right shape that belongs to no one: the agent takes it and asks Playit, which
        // refuses it. What this test looks at happens before that answer matters.
        await runner.StartAsync(new string('0', 64));
        Assert.Equal(1, AgentsRunningFrom(_dir));

        var watch = Stopwatch.StartNew();
        runner.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"took {watch.Elapsed}");
        Assert.Equal(AgentRunState.Stopped, runner.State);
        Assert.True(await Until(() => AgentsRunningFrom(_dir) == 0, TimeSpan.FromSeconds(3)), "the agent is still running");
        Assert.False(File.Exists(Path.Combine(_dir, "agent-secret")));
    }

    [Fact]
    public async Task TheAgentAnswersAQuestionAboutItself()
    {
        if (string.IsNullOrEmpty(_exe)) return;
        var exe = Path.Combine(_dir, "playitd" + Path.GetExtension(_exe));
        Directory.CreateDirectory(_dir);
        File.Copy(_exe, exe);
        using var runner = new PlayitAgentRunner(_dir) { BinaryProvider = () => Task.FromResult(exe) };
        await runner.StartAsync(new string('0', 64));

        try
        {
            var status = await runner.AskAsync("get_status").WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("2.1.1", status.GetProperty("version").GetString());
        }
        finally
        {
            runner.Stop();
        }
    }
}
