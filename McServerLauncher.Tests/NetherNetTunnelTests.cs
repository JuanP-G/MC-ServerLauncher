using System.Linq;
using System.Text.Json;
using McServerLauncher.Services;
using Xunit;
using static McServerLauncher.Services.PlayitApiService;

namespace McServerLauncher.Tests;

/// <summary>
/// The NetherNet tunnel Bedrock 26.60 and later need. Playit lets it share local port and protocol
/// with the old RakNet one, so the type is what tells them apart.
/// </summary>
public class NetherNetTunnelTests
{
    private static PlayitTunnel Udp(string id, string type, int publicPort = 40000) =>
        new(id, "Survival (Bedrock)", 19132, id + ".tun.example", null, "udp", publicPort, Type: type);

    private static readonly PlayitTunnel Old = Udp("old", "minecraft-bedrock", 35434);
    private static readonly PlayitTunnel New = Udp("new", "nethernet", 35465);

    [Fact]
    public void TheOldTunnelIsNeverTheServersBedrockTunnel()
    {
        Assert.Equal("new", Match(new[] { Old, New }, 19132, udp: true)!.Id);
        Assert.Null(Match(new[] { Old }, 19132, udp: true));
    }

    [Fact]
    public void PlayersTypeTheUsualPortWhateverTheTunnelShows()
    {
        var found = TunnelAddressSync.Bedrock(new[] { Old, New }, 19132)!.Value;

        Assert.Equal("new.tun.example", found.Host);
        Assert.Equal("19132", found.PublicPort);
    }

    [Fact]
    public void BothTunnelsOfOneServerAreNotCopiesOfEachOther()
    {
        var report = TunnelInventory.Build(new[] { Old, New },
            new[] { new ServerPorts("s", "Survival", null, 19132, true, NetherNet: true) });

        var suggestion = Assert.Single(report.Suggestions);
        Assert.Equal(TunnelSuggestionKind.DeleteLegacyBedrock, suggestion.Kind);
        Assert.Equal("old", suggestion.TunnelId);
    }

    [Fact]
    public void NeitherIsSuggestedForDeletionByAServerThatDidNotAskForNetherNet()
    {
        var report = TunnelInventory.Build(new[] { Old, New },
            new[] { new ServerPorts("s", "Survival", null, 19132, true) });

        Assert.Empty(report.Suggestions);
    }

    [Fact]
    public void DeletingTheServerTakesBoth()
    {
        Assert.Equal(new[] { "new", "old" },
            TunnelsToDelete(new[] { Old, New }, 19132, udp: true).Select(t => t.Id));
    }

    [Fact]
    public void TheListAndTheRunDataBothSayTheType()
    {
        using var list = JsonDocument.Parse("""
            {"tunnels": [{"id": "new", "name": "n", "tunnel_type": "nethernet", "port_type": "udp",
              "alloc": {"status": "allocated", "data": {"assigned_domain": "a.tun.example", "port_start": 35465}},
              "origin": {"type": "agent", "data": {"agent_id": "g", "local_port": 19132}},
              "nethernet_token": "not-a-real-token"}]}
            """);
        using var run = JsonDocument.Parse("""
            {"agent_id": "g", "tunnels": [{"id": "new", "name": "n", "tunnel_type": "nethernet",
              "proto": "udp", "local_port": 19132, "port": {"from": 35465, "to": 35466}}]}
            """);

        Assert.True(PlayitReplies.ParsePorts(list.RootElement).Listed!.Single().IsNetherNet);
        Assert.True(PlayitReplies.ParseRunData(run.RootElement).Tunnels.Single().IsNetherNet);
        Assert.Equal("not-a-real-token", PlayitReplies.ParseNetherNetToken(list.RootElement, "new"));
        Assert.Null(PlayitReplies.ParseNetherNetToken(list.RootElement, "other"));
        Assert.DoesNotContain("not-a-real-token", PlayitReplies.ParsePorts(list.RootElement).Listed!.Single().ToString());
    }

    [Fact]
    public void GeyserIsPointedAtPlayitFromAMinimalConfigAndBack()
    {
        var set = GeyserConfigService.SetPlayitSignaling(
            GeyserConfigService.MinimalConfig(19132, null, floodgate: true), "tok");

        Assert.Contains("  signaling:\n     mode: nxs\n", set.Replace("signaling:\n    mode", "signaling:\n     mode"));
        Assert.Equal("nxs", GeyserConfigService.SignalingMode(set));
        Assert.Contains("token: 'tok'", set);
        Assert.Contains("assisted-joins: true", set);
        Assert.Contains("auth-type: floodgate", set);
        Assert.Equal(set, GeyserConfigService.SetPlayitSignaling(set, "tok"));

        var cleared = GeyserConfigService.ClearPlayitSignaling(set);
        Assert.Equal("builtin", GeyserConfigService.SignalingMode(cleared));
        Assert.DoesNotContain("tok'", cleared);
    }

    [Fact]
    public void AFullConfigKeepsItsCommentsAndOtherKeys()
    {
        const string yaml = "bedrock:\n  port: 19132\n  signaling:\n    # how\n    mode: builtin\n" +
            "    nxs:\n      # secret\n      token: ''\n      endpoint: https://agent.warden.cloud\n\n" +
            "# next section\njava:\n  auth-type: floodgate\nadvanced:\n  cache-images: 0\n";

        var set = GeyserConfigService.SetPlayitSignaling(yaml, "tok");

        Assert.Equal("bedrock:\n  port: 19132\n  signaling:\n    # how\n    mode: nxs\n" +
            "    nxs:\n      # secret\n      token: 'tok'\n      endpoint: https://nethernet.playit.gg\n" +
            "    stun-discovery: false\n  transport: nethernet\n\n" +
            "# next section\njava:\n  auth-type: floodgate\nadvanced:\n  cache-images: 0\n" +
            "  nxs:\n    assisted-joins: true\n", set);
    }
}
