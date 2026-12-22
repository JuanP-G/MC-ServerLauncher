using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>What the account card says when the agent never came up: the app's words, not its log.</summary>
public class PlayitAgentFailureTests
{
    [Fact]
    public async Task DisconnectingDuringTheDownloadLaunchesNothing()
    {
        // A folder of its own, never created: nothing is launched.
        using var runner = new PlayitAgentRunner(
            Path.Combine(Path.GetTempPath(), "mcsl-agent-" + Guid.NewGuid().ToString("N")));
        if (!runner.PlatformSupported) return;
        var download = new TaskCompletionSource<string>();
        runner.BinaryProvider = () => download.Task;

        var start = runner.StartAsync("secret");
        runner.Stop();                                    // the user disconnects while it downloads
        download.SetResult(Path.Combine(Path.GetTempPath(), "no-such-playitd.exe"));
        await start.WaitAsync(TimeSpan.FromSeconds(30));

        // Launching would have failed on the missing file and left the state at Failed.
        Assert.Equal(AgentRunState.Stopped, runner.State);
        Assert.False(runner.HasSecret);
    }

    [Fact]
    public async Task AnAgentThatDiesAtOnceKeepsItsExitCodeAsTheReason()
    {
        // Something that exits straight away, with an error, at the agent's arguments.
        var exe = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.SystemDirectory, "whoami.exe")
            : "/bin/false";
        if (!File.Exists(exe)) return;
        var dir = Path.Combine(Path.GetTempPath(), "mcsl-agent-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using var runner = new PlayitAgentRunner(dir)
            {
                BinaryProvider = () => Task.FromResult(exe),
                HelloWait = TimeSpan.FromMilliseconds(300),
            };
            if (!runner.PlatformSupported) return;

            await runner.StartAsync("secret");
            await Task.Delay(1500);                        // well past the wait for its hello

            Assert.Equal(AgentRunState.Failed, runner.State);
            // "It closed while starting (code N)", not "it did not answer": the wait for the hello of an
            // agent already gone used to overwrite the reason.
            var code = Assert.Single(Enumerable.Range(1, 255), c => PlayitAgentRunner.FailureReason(c) == runner.LastError);
            Assert.NotEqual(Localizer.Get("Pk_Agent_NoAnswer"), runner.LastError);
            Assert.True(code > 0);
            Assert.False(File.Exists(Path.Combine(dir, "agent-secret")));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); }
            catch { /* best-effort */ }
        }
    }

    [Fact]
    public void TheExitCodeIsToldInTheAppsLanguage()
    {
        Assert.Equal(Localizer.Format("Pk_Agent_ExitedFmt", 3), PlayitAgentRunner.FailureReason(3));
        Assert.Contains("3", PlayitAgentRunner.FailureReason(3));
    }

    [Fact]
    public void WithNoExitCodeItStillSaysWhatHappened()
    {
        Assert.Equal(Localizer.Get("Pk_Agent_Exited"), PlayitAgentRunner.FailureReason(null));
        Assert.NotEqual("Pk_Agent_Exited", PlayitAgentRunner.FailureReason(null));
    }
}
