using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// Reading who a server turned away and why. The lines are what Vanilla 26.2 and Fabric 0.19.5 wrote
/// when a client was refused for each reason; the two print the same ones.
/// </summary>
public class JoinRejectionTests
{
    [Theory]
    [InlineData("[22:13:47] [Server thread/INFO]: Ana (/127.0.0.1:63294) lost connection: You are not white-listed on this server!",
        "Ana", JoinRejectionReason.NotWhitelisted)]
    [InlineData("[22:13:49] [Server thread/INFO]: Ana (/127.0.0.1:63297) lost connection: The server is full!",
        "Ana", JoinRejectionReason.ServerFull)]
    [InlineData("[22:14:45] [Server thread/INFO]: Bea (/127.0.0.1:54669) lost connection: You are banned from this server.",
        "Bea", JoinRejectionReason.Banned)]
    [InlineData("[22:14:00] [Server thread/INFO]: Ana (/127.0.0.1:49623) lost connection: Your IP address is banned from this server.",
        "Ana", JoinRejectionReason.AddressBanned)]
    [InlineData("[22:13:49] [Server thread/INFO]: Ana_Capture01 (/127.0.0.1:63300) lost connection: Failed to verify username!",
        "Ana_Capture01", JoinRejectionReason.UnverifiedName)]
    [InlineData("[17:44:59] [Server thread/INFO]: Alex (/127.0.0.1:58902) lost connection: Authentication servers are down. Please try again later. Sorry!",
        "Alex", JoinRejectionReason.AuthenticationDown)]
    [InlineData("[15:14:32] [Server thread/INFO]: Alex (00000000-0000-0000-0000-000000000001) lost connection: This server requires Fabric Loader and Fabric API installed on your client!",
        "Alex", JoinRejectionReason.MissingMods)]
    [InlineData("[22ago2026 12:50:12.650] [Server thread/INFO] [net.minecraft.server.network.ServerConfigurationPacketListenerImpl/]: " +
        ".Steve (00000000-0000-0000-0009-01f255b019aa) lost connection: You are trying to connect to a server that is running NeoForge, but you are not. Please install NeoForge Version: 26.2.0.64 to connect to this server.",
        ".Steve", JoinRejectionReason.MissingMods)]
    public void WhoAndWhyAreReadFromTheLineOfARealServer(string line, string player, JoinRejectionReason reason) =>
        Assert.Equal(new JoinRejection(player, reason), JoinRejectionParser.Parse(line));

    [Theory]
    // The same event, said first in another way: it would count twice.
    [InlineData("[22:13:47] [Server thread/INFO]: Disconnecting Ana (/127.0.0.1:63294): You are not white-listed on this server!")]
    // Somebody who was playing.
    [InlineData("[18:43:22] [Server thread/INFO]: Alex lost connection: Disconnected")]
    [InlineData("[18:43:22] [Server thread/INFO]: Alex lost connection: The server is full!")]
    // A name the server accepts and Minecraft does not, which would end up in a command.
    [InlineData("[22:14:02] [Server thread/INFO]: a!b:c (/127.0.0.1:58099) lost connection: The server is full!")]
    [InlineData("[22:13:47] [Server thread/WARN]: handleDisconnection() called twice")]
    [InlineData("")]
    public void OtherLinesAreNotARejection(string line) => Assert.Null(JoinRejectionParser.Parse(line));

    [Theory]
    // As the two servers wrote them: one client that closed the connection, one that quit while loading.
    [InlineData("[22:14:52] [Server thread/INFO]: Ana (/127.0.0.1:52788) lost connection: Internal Exception: java.net.SocketException: Connection reset")]
    [InlineData("[23:07:45] [Server thread/INFO]: Ana (551dd0fd-f25e-3199-8165-b6cd2cea11b6) lost connection: Disconnected")]
    public void LeavingWhileJoiningIsNotTheServerSayingNo(string line) =>
        Assert.Equal(new JoinRejection("Ana", JoinRejectionReason.Dropped), JoinRejectionParser.Parse(line));

    [Theory]
    // The reason of a ban is typed by a person and comes on its own line, as the server really prints it.
    [InlineData("Reason: griefing]: Ana (/127.0.0.1:1) lost connection: The server is full!")]
    [InlineData("[x] y]: Ana (/127.0.0.1:1) lost connection")]
    [InlineData("[22:14:46] [Server thread/INFO]: <Bob> Ana (/127.0.0.1:1) lost connection: The server is full!")]
    [InlineData("[22:14:46] [Server thread/INFO]: Bob (hello) said ) lost connection: The server is full!")]
    public void QuotingARejectionIsNotOne(string line) => Assert.Null(JoinRejectionParser.Parse(line));

    [Fact]
    public void WhatIsKeptHasNoAddress()
    {
        var found = JoinRejectionParser.Parse(
            "[22:13:49] [Server thread/INFO]: Ana (/203.0.113.7:63297) lost connection: The server is full!");

        Assert.DoesNotContain("203.0.113.7", found!.ToString());
    }
}
