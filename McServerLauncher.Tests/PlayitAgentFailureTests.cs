using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>What the account card says when the agent never came up: the app's words, not its log.</summary>
public class PlayitAgentFailureTests
{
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
