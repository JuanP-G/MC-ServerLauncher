using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views;
using static McServerLauncher.Services.PlayitApiService;

namespace McServerLauncher.Tests;

/// <summary>What the tunnels table knows about each tunnel: whose it is, and its newest name.</summary>
public class TunnelTableStateTests
{
    private static PlayitTunnel Tunnel(string id, string name = "Survival") =>
        new(id, name, 25565, "a.example", null);

    [Fact]
    public void EachTunnelIsTheAgentsThatReportedIt()
    {
        var owners = TunnelsViewModel.OwnersForTest(
        [
            (new(PlayitConnection.SourceKind.AppAgent, "one"), [Tunnel("a")], null),
            (new(PlayitConnection.SourceKind.InstalledAgent, "two"), [Tunnel("b")], null),
        ]);

        Assert.Equal([TunnelOwner.App, TunnelOwner.Installed], owners);
    }

    [Fact]
    public void AnAcceptedRenameHoldsWhileTheReplyStillSaysTheOldName()
    {
        var renames = new RecentRenames();
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        renames.Add("a", "Old", "New", now);

        Assert.Equal("New", renames.Apply([Tunnel("a", "Old")], now.AddSeconds(5))[0].Name);
        Assert.Equal("Other", renames.Apply([Tunnel("a", "Other")], now.AddSeconds(9))[0].Name);
        // Forgotten once the reply moved on.
        Assert.Equal("Old", renames.Apply([Tunnel("a", "Old")], now.AddSeconds(12))[0].Name);
    }
}
