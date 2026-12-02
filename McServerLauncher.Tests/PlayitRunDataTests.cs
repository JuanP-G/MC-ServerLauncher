using System.Text.Json;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>What is read from an agent's run data: who owns each tunnel, whether it is off, what is pending.</summary>
public class PlayitRunDataTests
{
    private static PlayitApiService.AgentRunData Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return PlayitApiService.ParseRunData(doc.RootElement);
    }

    [Fact]
    public void EachTunnelKeepsItsAgentAndWhetherItIsOff()
    {
        var data = Parse("""
            {"agent_id":"agent-1","tunnels":[
              {"id":"a","local_port":25565,"disabled":null},
              {"id":"b","local_port":25566},
              {"id":"c","local_port":25567,"disabled":"by-user"}]}
            """);

        Assert.All(data.Tunnels, t => Assert.Equal("agent-1", t.AgentId));
        Assert.Equal(new[] { false, false, true }, data.Tunnels.Select(t => t.Disabled));
        Assert.Empty(data.Pending);
    }

    [Fact]
    public void APendingTunnelIsRecognisedByNameAndProtocol()
    {
        var data = Parse("""
            {"agent_id":"agent-1","tunnels":[],
             "pending":[{"id":"p","name":"Survival","proto":"tcp","is_disabled":false}]}
            """);

        Assert.True(PlayitApiService.IsPending(data.Pending, "Survival", "tcp"));
        Assert.False(PlayitApiService.IsPending(data.Pending, "Survival", "udp"));
        Assert.False(PlayitApiService.IsPending(data.Pending, "Other", "tcp"));
    }
}
