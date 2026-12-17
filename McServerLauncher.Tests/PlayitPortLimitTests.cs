using System.Text.Json;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>The port limits and unserved tunnels read from <c>/tunnels/list</c>.</summary>
public class PlayitPortLimitTests
{
    private static PlayitApiService.AccountPorts Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return PlayitApiService.ParsePorts(doc.RootElement);
    }

    private const string Reply = """
        {"tcp_alloc":{"allowed":4,"claimed":4,"desired":7},"udp_alloc":{"allowed":4,"claimed":0,"desired":0},
         "tunnels":[
          {"id":"ok","name":"a","port_type":"tcp","alloc":{"status":"allocated","data":{}},
           "origin":{"type":"agent","data":{"agent_id":"x","local_port":25565}},
           "disabled_reason":null,"agent_over_limit":false},
          {"id":"over","name":"b","port_type":"tcp",
           "alloc":{"status":"disabled","data":{"reason":"over-port-limit"}},
           "origin":{"type":"agent","data":{"agent_id":"x","local_port":25566}}},
          {"id":"wait","name":"c","port_type":"udp","alloc":{"status":"pending"},
           "origin":{"type":"agent","data":{"agent_id":"x","local_port":19132}}}]}
        """;

    [Fact]
    public void LimitsAndUnservedTunnelsAreRead()
    {
        var ports = Parse(Reply);

        Assert.True(ports.Tcp.IsFull);
        Assert.False(ports.Udp.IsFull);
        Assert.Equal(["over-port-limit", PlayitApiService.PendingReason], ports.Blocked.Select(t => t.Blocked));
        Assert.Equal([25566, 19132], ports.Blocked.Select(t => t.LocalPort));
    }

    [Fact]
    public void UnservedTunnelsJoinTheRunDataWithoutRepeating()
    {
        PlayitApiService.PlayitTunnel[] running =
            [new("ok", "a", 25565, "a.example", null), new("over", "b", 25566, null, null)];

        var all = PlayitApiService.WithBlocked(running, Parse(Reply));

        Assert.Equal(["ok", "over", "wait"], all.Select(t => t.Id));
        Assert.Equal([null, "over-port-limit", "pending"], all.Select(t => t.Blocked));
    }

    [Theory]
    [InlineData(3, PlayitApiService.PendingReason, false)]
    [InlineData(7, "over-port-limit", true)]
    public void PendingOnlyMeansRefusedWhenTheAccountIsOverItsLimit(int desired, string reason, bool refused)
    {
        var tunnel = Assert.Single(Parse("""
            {"tcp_alloc":{"allowed":4,"claimed":3,"desired":DESIRED},"tunnels":[
              {"id":"p","port_type":"tcp","alloc":{"status":"pending"},
               "origin":{"type":"agent","data":{"local_port":25565}}}]}
            """.Replace("DESIRED", desired.ToString())).Blocked);

        Assert.Equal(reason, tunnel.Blocked);
        Assert.Equal(refused, tunnel.IsRefused);
    }

    [Fact]
    public void EachTunnelGetsTheNameOfItsAgent()
    {
        var ports = Parse("""
            {"tunnels":[{"id":"ok","alloc":{"status":"allocated"},
              "origin":{"type":"agent","data":{"agent_name":"Home PC","local_port":25565}}}]}
            """);

        var all = PlayitApiService.WithBlocked([new("ok", "a", 25565, "a.example", null)], ports);

        Assert.Equal("Home PC", Assert.Single(all).AgentName);
    }

    [Fact]
    public void TheListSaysWhichTunnelsExistAndTheirAddress()
    {
        var ports = Parse("""
            {"tunnels":[
              {"id":"kept","name":"Renamed","port_type":"tcp",
               "alloc":{"status":"allocated","data":{"assigned_domain":"new.example","port_start":5}},
               "origin":{"type":"agent","data":{"agent_id":"me","local_port":25565}}},
              {"id":"made","name":"Fresh","port_type":"tcp","alloc":{"status":"allocated","data":{}},
               "origin":{"type":"agent","data":{"agent_id":"me","local_port":25567}}},
              {"id":"theirs","port_type":"tcp","alloc":{"status":"allocated","data":{}},
               "origin":{"type":"agent","data":{"agent_id":"other","local_port":25568}}}]}
            """);

        var all = PlayitApiService.WithBlocked(
            [new("kept", "Old", 25565, null, null, Disabled: true), new("gone", "x", 25566, "g.example", null)],
            ports, "me");

        Assert.Equal(["kept", "made"], all.Select(t => t.Id));
        Assert.Equal(("Renamed", "new.example", true), (all[0].Name, all[0].AssignedDomain!, all[0].Disabled));
    }

    [Fact]
    public void AReplyWithoutLimitsNeverCountsAsFull() => Assert.False(Parse("{}").Tcp.IsFull);

    [Theory]
    [InlineData(null, null)]
    [InlineData("over-port-limit", "Tun_Block_OverLimit")]
    [InlineData("requires-premium", "Tun_Block_Premium")]
    [InlineData("ip-used-in-gre", "Tun_Block_Other")]
    public void EachReasonHasItsOwnLine(string? reason, string? key) =>
        Assert.Equal(key, PlayitStatus.BlockedKey(reason));
}
