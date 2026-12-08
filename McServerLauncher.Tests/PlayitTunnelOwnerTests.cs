using McServerLauncher.Models;
using McServerLauncher.Services;
using Owner = McServerLauncher.Services.PlayitApiService.TunnelOwner;

namespace McServerLauncher.Tests;

/// <summary>A tunnel is up only if it is enabled and the agent that owns it is running.</summary>
public class PlayitTunnelOwnerTests
{
    [Theory]
    // owner, disabled, app agent, installed service -> state, problem
    [InlineData(Owner.App, false, AgentRunState.Running, PlayitState.Stopped, PlayitState.Running, null)]
    [InlineData(Owner.App, false, AgentRunState.Stopped, PlayitState.Running, PlayitState.Stopped, "Tunnel_StateAppAgentOff")]
    [InlineData(Owner.Installed, false, AgentRunState.Stopped, PlayitState.Running, PlayitState.Running, null)]
    [InlineData(Owner.Installed, false, AgentRunState.Running, PlayitState.Stopped, PlayitState.Stopped, "Tunnel_StateInstalledOff")]
    [InlineData(Owner.App, true, AgentRunState.Running, PlayitState.Running, PlayitState.Stopped, "Tunnel_StateDisabled")]
    public void TheOwningAgentDecides(Owner owner, bool disabled, AgentRunState app, PlayitState installed,
        PlayitState state, string? problem)
    {
        Assert.Equal(state, PlayitStatus.Effective(owner, disabled, agentHasSecret: true, app, installed));
        Assert.Equal(problem, PlayitStatus.ProblemKey(owner, disabled, app, installed));
    }

    [Fact]
    public void WithNoKnownOwnerTheOldRuleStays()
    {
        Assert.Equal(PlayitState.Running, PlayitStatus.Effective(Owner.Unknown, false,
            agentHasSecret: false, AgentRunState.Stopped, PlayitState.Running));
    }
}
