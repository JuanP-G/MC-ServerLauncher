using System.Net;
using System.Net.Sockets;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// One address cannot take every connection of a wake listener, and a failed accept or receive does
/// not leave the port taken with nobody behind it.
/// </summary>
public class WakeListenerLowsTests
{
    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    [Theory]
    [InlineData("192.168.1.20", 3, 3, true)]
    [InlineData("192.168.1.20", 4, 4, false)]    // one machine does not get a fifth
    [InlineData("192.168.1.21", 4, 0, true)]     // and the others still get in
    [InlineData("127.0.0.1", 15, 15, true)]      // everybody behind a tunnel arrives from here
    [InlineData("127.0.0.1", 16, 16, false)]     // within the total
    [InlineData("192.168.1.21", 16, 0, false)]
    public void WhoIsLetIn(string address, int open, int fromAddress, bool admitted) =>
        Assert.Equal(admitted, BoundedTcpListener.Admits(IPAddress.Parse(address), open, fromAddress));

    [Fact]
    public async Task AFailedAcceptDoesNotEndTheListener()
    {
        var port = FreePort();
        var failures = 1;
        using var listener = new BoundedTcpListener(stream => stream.Write(new byte[] { 42 }))
        {
            Accept = (tcp, ct) => Interlocked.Decrement(ref failures) >= 0
                ? throw new SocketException((int)SocketError.NoBufferSpaceAvailable)
                : tcp.AcceptTcpClientAsync(ct)
        };
        Assert.True(listener.Start(port));

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        var buffer = new byte[1];
        var read = await client.GetStream().ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, read);
        Assert.Equal(42, buffer[0]);
    }

    [Fact]
    public async Task AFailedReceiveDoesNotEndTheRakNetListener()
    {
        var probe = new UdpClient(0);
        var port = ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
        probe.Dispose();

        var failures = 1;
        using var listener = new RakNetWakeListener();
        listener.ReceiveFrom = (Socket socket, byte[] buffer, ref EndPoint from) =>
            Interlocked.Decrement(ref failures) >= 0
                ? throw new SocketException((int)SocketError.NoBufferSpaceAvailable)
                : socket.ReceiveFrom(buffer, ref from);
        Assert.True(listener.Start(port,
            () => new WakeStatus("Mi servidor", "26.3", 8, null, "kick", "refused"), () => { }));

        var ping = new byte[33];
        ping[0] = RakNetWakeListener.UnconnectedPing;
        RakNetWakeListener.Magic.CopyTo(ping, 9);

        using var client = new UdpClient();
        await client.SendAsync(ping, ping.Length, new IPEndPoint(IPAddress.Loopback, port));
        var pong = await client.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(RakNetWakeListener.UnconnectedPong, pong.Buffer[0]);
    }

    /// <summary>
    /// Not being able to read whether there is a whitelist is not the same as there being none: it
    /// used to wake the server for anyone.
    /// </summary>
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]   // opened to anyone by its owner: nothing to read
    public void ALockedSettingsFileWakesNobodyUnlessTheOwnerOpenedIt(bool onlyWhitelisted, int starts)
    {
        var folder = Directory.CreateTempSubdirectory("mcsl-wakelows-").FullName;
        try
        {
            var properties = Path.Combine(folder, "server.properties");

            var started = 0;
            var said = new List<string>();
            var host = new WakeHost(() => false, () => "motd", () => 8, () => true,
                said.Add, (_, _) => { }, () => started++, action => action());
            var config = new ServerConfig
            {
                FolderPath = folder,
                WakeOnDemand = true,
                WakeOnlyForWhitelist = onlyWhitelisted
            };
            using var controller = new WakeOnDemandController(config, host,
                new ServerPropertiesService(), new WhitelistService(), new PlayersService());

            // A port that was free a moment ago may have gone to another test by now. The controller
            // only says so in the console, and Join would then be talking to a stranger.
            var port = 0;
            for (var attempt = 0; attempt < 5; attempt++)
            {
                port = FreePort();
                File.WriteAllText(properties, $"server-port={port}\nwhite-list=true\n");
                said.Clear();
                controller.Start();
                if (said.Count == 0) break;
            }
            Assert.Empty(said);   // the port is ours

            using (File.Open(properties, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Join(port, "Scanner");

            Assert.Equal(starts, started);
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch { /* temporary folder */ }
        }
    }

    /// <summary>A handshake and a Login Start; returns once the server has answered.</summary>
    private static void Join(int port, string player)
    {
        using var client = new TcpClient();
        client.Connect(IPAddress.Loopback, port);
        client.ReceiveTimeout = client.SendTimeout = 5000;
        var stream = client.GetStream();

        using var handshake = new MemoryStream();
        WakeOnDemandListener.WriteVarInt(handshake, 0x00);
        WakeOnDemandListener.WriteVarInt(handshake, 767);
        WakeOnDemandListener.WriteString(handshake, "localhost");
        handshake.WriteByte((byte)(port >> 8));
        handshake.WriteByte((byte)(port & 0xFF));
        WakeOnDemandListener.WriteVarInt(handshake, 2);   // login

        using var login = new MemoryStream();
        WakeOnDemandListener.WriteVarInt(login, 0x00);
        WakeOnDemandListener.WriteString(login, player);
        login.Write(new byte[16]);

        foreach (var packet in new[] { handshake.ToArray(), login.ToArray() })
        {
            WakeOnDemandListener.WriteVarInt(stream, packet.Length);
            stream.Write(packet);
        }

        stream.ReadByte();   // the disconnect: it is sent after deciding
    }
}
