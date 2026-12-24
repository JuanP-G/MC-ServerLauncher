using System.Diagnostics;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>What the account card says when the agent never came up: the app's words, not its log.</summary>
public class PlayitAgentFailureTests
{
    /// <summary>Something that exits straight away, with an error, at the agent's arguments.</summary>
    private static string DiesAtOnce => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.SystemDirectory, "whoami.exe")
        : "/bin/false";

    /// <summary>A path for an agent folder, not created: never the app's, whose key file is real.</summary>
    private static string NewFolder => Path.Combine(Path.GetTempPath(), "mcsl-agent-" + Guid.NewGuid().ToString("N"));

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
        if (!File.Exists(DiesAtOnce)) return;
        var dir = NewFolder;
        Directory.CreateDirectory(dir);
        try
        {
            using var runner = new PlayitAgentRunner(dir)
            {
                BinaryProvider = () => Task.FromResult(DiesAtOnce),
            };
            if (!runner.PlatformSupported) return;
            var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            runner.StateChanged += state => { if (state == AgentRunState.Failed) failed.TrySetResult(); };

            await runner.StartAsync("secret");
            // However long a busy machine takes to run it and to say it has exited.
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(60));

            Assert.Equal(AgentRunState.Failed, runner.State);
            // "It closed while starting (code N)", not "it did not answer".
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
    public void AnAgentGoneBeforeItsHelloIsDueIsNotCalledSilent()
    {
        if (!File.Exists(DiesAtOnce)) return;
        using var runner = new PlayitAgentRunner(NewFolder);   // ending an agent deletes its key file
        // Nobody listens to this process's exit, as when the system has not got round to telling it.
        var agent = new Process { StartInfo = PlayitAgentRunner.BuildStartInfo(DiesAtOnce, "no-such-key") };
        int exitCode = 0;
        runner.StartProcess(agent, "secret", () => { }, started =>
        {
            started.WaitForExit();
            exitCode = started.ExitCode;
        });
        const int generation = 0;   // StartProcess on its own begins no new one

        runner.GiveUpIfSilent(generation);

        Assert.Equal(AgentRunState.Failed, runner.State);
        Assert.Equal(PlayitAgentRunner.FailureReason(exitCode), runner.LastError);

        // Nor does a wait that ends after the exit was told overwrite the reason.
        runner.GiveUpIfSilent(generation);
        Assert.Equal(PlayitAgentRunner.FailureReason(exitCode), runner.LastError);
    }

    [Fact]
    public async Task AnAgentThatDiesWhileItIsLaunchedIsHeardOnlyOnceTheLaunchIsDone()
    {
        if (!File.Exists(DiesAtOnce)) return;
        using var runner = new PlayitAgentRunner(NewFolder);   // ending an agent deletes its key file
        var agent = new Process { StartInfo = PlayitAgentRunner.BuildStartInfo(DiesAtOnce, "no-such-key") };
        var wired = false;
        var heard = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.Exited += (_, _) => heard.TrySetResult(wired);

        runner.StartProcess(agent, "secret", () => { }, started =>
        {
            started.WaitForExit();   // raises Exited here if it is already being listened for
            wired = true;
        });

        Assert.True(await heard.Task.WaitAsync(TimeSpan.FromSeconds(60)));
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
