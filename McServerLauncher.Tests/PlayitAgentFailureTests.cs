using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>What the account card says when the agent never came up: the app's words, not its log.</summary>
public class PlayitAgentFailureTests
{
    [Fact]
    public async Task DisconnectingDuringTheDownloadLaunchesNothing()
    {
        using var runner = new PlayitAgentRunner();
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
