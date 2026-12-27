using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// The player opens in their own game the world a stopped server shares with it: noticed, said, and once it
/// is open to LAN, the server's port leads there.
/// </summary>
public sealed class SharedWorldInGameTests : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(8);

    private readonly TestWorld _w = new();
    private readonly string _world;
    private readonly ServerConfig _config;
    private readonly int _port = TestPorts.Next();

    public SharedWorldInGameTests()
    {
        _world = _w.Old("Uno");
        var folder = Directory.CreateDirectory(Path.Combine(_w.Root, "server")).FullName;
        _config = new ServerConfig { Name = "Mine", FolderPath = folder, GameVersion = "1.21.11", SharedWorldFolder = _world, WakeOnDemand = false };
        File.WriteAllText(_config.PropertiesPath, $"level-name={SharedWorld.LevelNameFor(_world)}\nserver-port={_port}\n");
    }

    public void Dispose() => _w.Dispose();

    // --- What the game says ---

    [Theory]
    [InlineData("[MOTD]Steve - Mi mundo ñ[/MOTD][AD]50123[/AD]", "Steve - Mi mundo ñ", 50123)]
    [InlineData("[MOTD]Steve - A[/MOTD][AD]192.168.1.5:50123[/AD]", "Steve - A", 50123)]
    public void AnAnnouncementIsRead(string text, string motd, int port) =>
        Assert.Equal(new LanAnnouncement(motd, port), LanAnnouncement.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("[MOTD]Steve - A[/MOTD]")]
    [InlineData("[AD]50123[/AD]")]
    [InlineData("[MOTD]Steve - A[/MOTD][AD]0[/AD]")]
    [InlineData("[MOTD]Steve - A[/MOTD][AD]70000[/AD]")]
    [InlineData("[MOTD]Steve - A[/MOTD][AD]nada[/AD]")]
    [InlineData("[/MOTD][MOTD][/AD][AD]")]
    public void AnythingElseIsNot(string text) => Assert.Null(LanAnnouncement.Parse(text));

    [Fact]
    public void ItIsOnlyAboutTheWorldWithThatName()
    {
        var heard = new LanAnnouncement("Steve - Mi mundo", 1);
        Assert.True(heard.IsAbout("Mi mundo"));
        Assert.False(heard.IsAbout("mundo"));
        Assert.False(heard.IsAbout("Otro"));
    }

    // --- Noticing it ---

    [Fact]
    public async Task OpeningItOpeningItToLanAndLeavingAreNoticed()
    {
        if (OperatingSystem.IsMacOS()) return;
        var lan = new FakeLan();
        using var game = new Game(_world);
        using var server = new Asleep(_config, lan);

        game.Open();
        await server.SeesAsync(new SharedWorldUse(true, null));
        Assert.Equal([Localizer.Get("Msg_WorldInGame")], server.Said);
        Assert.Equal([NotificationKind.WorldInGame], server.Notified);

        lan.Says("Alex - Otro mundo", 40001);   // a second game, with another world
        lan.Says("Steve - Mi mundo", 40002);
        await server.SeesAsync(new SharedWorldUse(true, 40002));

        lan.Says(null, 0);                       // closed to LAN, still playing
        await server.SeesAsync(new SharedWorldUse(true, null));

        game.Close();
        await server.SeesAsync(SharedWorldUse.Free);
        Assert.Equal([Localizer.Get("Msg_WorldInGame"), Localizer.Get("Msg_WorldOnLan"), Localizer.Get("Msg_WorldNotOnLan"),
            Localizer.Get("Msg_WorldFree")], server.Said);
        Assert.Single(server.Notified);
    }

    [Fact]
    public async Task WhoKnocksMeanwhileIsToldAndDoesNotStartTheServer()
    {
        if (OperatingSystem.IsMacOS()) return;
        _config.WakeOnDemand = true;
        using var game = new Game(_world);
        game.Open();
        using var server = new Asleep(_config, new FakeLan());
        await server.SeesAsync(new SharedWorldUse(true, null));

        var answer = await LoginAsync("Alex");

        // As the game reads it: in the packet, the letters outside ASCII travel escaped.
        using var shown = JsonDocument.Parse(answer[answer.IndexOf('{')..]);
        Assert.Contains(Localizer.Get("Wake_KickInGame"), shown.RootElement.GetProperty("text").GetString());
        Assert.Equal(0, server.Starts);
    }

    [Fact]
    public async Task AServerWithAWorldOfItsOwnIsNotWatched()
    {
        _config.SharedWorldFolder = string.Empty;
        var lan = new FakeLan();
        using var server = new Asleep(_config, lan);
        await Task.Delay(200);
        Assert.Equal(0, lan.Asked);
        Assert.Equal(SharedWorldUse.Free, server.Use);
    }

    // --- Letting people in ---

    [Fact]
    public async Task ThePortLeadsToTheGame()
    {
        if (OperatingSystem.IsMacOS()) return;
        using var game = new Game(_world);
        game.Open();
        var lan = new FakeLan();
        lan.Says("Steve - Mi mundo", game.Port);
        using var server = new Asleep(_config, lan);
        await server.SeesAsync(new SharedWorldUse(true, game.Port));

        // Both ways and whole, the last word included: it is how a player reads why they were thrown out.
        Assert.Equal("welcome Alex", await LoginAsync("Alex"));
    }

    [Theory]
    [InlineData("Alex", true)]      // on the list
    [InlineData("STEVE", true)]     // an operator is let in without being on it
    [InlineData("Intruder", false)]
    [InlineData("Banned", false)]   // on the list, and banned
    public async Task TheServersListsStillDecide(string player, bool comesIn)
    {
        if (OperatingSystem.IsMacOS()) return;
        File.AppendAllText(_config.PropertiesPath, "white-list=true\n");
        void List(string file, params string[] names) => File.WriteAllText(Path.Combine(_config.FolderPath, file),
            "[" + string.Join(",", names.Select(n => $$"""{"uuid":"{{Guid.NewGuid()}}","name":"{{n}}"}""")) + "]");
        List("whitelist.json", "Alex", "Banned");
        List("ops.json", "Steve");
        List("banned-players.json", "Banned");
        using var game = new Game(_world);
        game.Open();
        var lan = new FakeLan();
        lan.Says("Steve - Mi mundo", game.Port);
        using var server = new Asleep(_config, lan);
        await server.SeesAsync(new SharedWorldUse(true, game.Port));

        var answer = await LoginAsync(player);

        Assert.Equal(comesIn, answer == "welcome " + player);
        Assert.Equal(comesIn ? 1 : 0, game.Visits);
    }

    [Fact]
    public async Task ThePortIsFreeAsSoonAsTheServerWantsIt()
    {
        if (OperatingSystem.IsMacOS()) return;
        using var game = new Game(_world);
        game.Open();
        var lan = new FakeLan();
        lan.Says("Steve - Mi mundo", game.Port);
        using var server = new Asleep(_config, lan);
        await server.SeesAsync(new SharedWorldUse(true, game.Port));

        server.Controller.Stop();

        var listener = new TcpListener(IPAddress.Any, _port);
        listener.Start();
        listener.Stop();
        Assert.Equal(SharedWorldUse.Free, server.Use);
    }

    [Fact]
    public async Task WhatIsNotAMinecraftGetsNowhere()
    {
        using var relay = new LanRelay();
        using var game = new Game(_world);
        Assert.True(relay.Start(_port, game.Port, _ => null));

        foreach (var opening in new byte[][] { [0xFF, 0xFF, 0xFF, 0xFF], [0x00], [0x05, 0x07, 1, 2, 3, 4], "GET / HTTP/1.1\r\n\r\n"u8.ToArray() })
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, _port);
            await client.GetStream().WriteAsync(opening);
            try { client.Client.Shutdown(SocketShutdown.Send); }
            catch (SocketException) { /* already hung up on */ }
            Assert.Equal("", await ReadAllAsync(client));
        }
        Assert.Equal(0, game.Visits);
    }

    // --- The two ends ---

    /// <summary>Logs in as the game does, and returns everything it is answered.</summary>
    private async Task<string> LoginAsync(string player)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _port).WaitAsync(Limit);
        using var bytes = new MemoryStream();
        Packet(bytes, w =>
        {
            MinecraftWire.WriteVarInt(w, 774);
            MinecraftWire.WriteString(w, "localhost");
            w.Write([0x63, 0xDD]);
            MinecraftWire.WriteVarInt(w, 2);
        });
        Packet(bytes, w =>
        {
            MinecraftWire.WriteString(w, player);
            w.Write(new byte[16]);
        });
        await client.GetStream().WriteAsync(bytes.ToArray());
        return await ReadAllAsync(client);
    }

    private static void Packet(Stream to, Action<Stream> body)
    {
        using var packet = new MemoryStream();
        MinecraftWire.WriteVarInt(packet, 0);
        body(packet);
        MinecraftWire.WriteVarInt(to, (int)packet.Length);
        packet.WriteTo(to);
    }

    private static async Task<string> ReadAllAsync(TcpClient client)
    {
        using var all = new MemoryStream();
        try { await client.GetStream().CopyToAsync(all).WaitAsync(Limit); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { /* closed on us: whatever came is the answer */ }
        return Encoding.UTF8.GetString(all.ToArray());
    }

    /// <summary>A Minecraft with the world open: it holds the lock, and greets whoever reaches its LAN port.</summary>
    private sealed class Game : IDisposable
    {
        private readonly string _world;
        private readonly TcpListener _lan = new(IPAddress.Loopback, TestPorts.Next());
        private HeldWorld? _lock;
        private int _visits;

        public Game(string world)
        {
            _world = world;
            _lan.Start();
            _ = TakePlayersAsync();
        }

        public int Port => ((IPEndPoint)_lan.LocalEndpoint).Port;
        public int Visits => Volatile.Read(ref _visits);

        public void Open() => _lock = new HeldWorld(_world);

        public void Close()
        {
            _lock?.Dispose();
            _lock = null;
        }

        public void Dispose()
        {
            Close();
            _lan.Dispose();
        }

        private async Task TakePlayersAsync()
        {
            try
            {
                while (true)
                {
                    using var friend = await _lan.AcceptTcpClientAsync();
                    Interlocked.Increment(ref _visits);
                    var stream = friend.GetStream();
                    var handshake = new byte[stream.ReadByte()];
                    await stream.ReadExactlyAsync(handshake);
                    var name = WakeOnDemandListener.ReadLoginName(stream);
                    await stream.WriteAsync(Encoding.UTF8.GetBytes("welcome " + name));
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or IOException)
            {
                // The test is over.
            }
        }
    }

    /// <summary>The network, without one: repeats what it was told last, as the game does.</summary>
    private sealed class FakeLan : LanAnnouncements
    {
        private readonly object _gate = new();
        private readonly Queue<LanAnnouncement> _once = new();
        private LanAnnouncement? _again;
        private int _asked;

        public int Asked => Volatile.Read(ref _asked);

        public void Says(string? motd, int port)
        {
            lock (_gate)
            {
                if (_again is not null) _once.Enqueue(_again);
                _again = motd is null ? null : new LanAnnouncement(motd, port);
                if (motd is null) _once.Clear();
            }
        }

        public override async Task<LanAnnouncement?> HearAsync(TimeSpan wait, CancellationToken ct)
        {
            Interlocked.Increment(ref _asked);
            LanAnnouncement? next;
            lock (_gate) next = _once.TryDequeue(out var first) ? first : _again;
            await Task.Delay(next is null ? wait : TimeSpan.FromMilliseconds(5), ct);
            return next;
        }
    }

    /// <summary>A stopped server, with what the app shows of it.</summary>
    private sealed class Asleep : IDisposable
    {
        private readonly object _gate = new();
        private readonly List<string> _said = [];
        private readonly List<NotificationKind> _notified = [];
        private int _starts;

        public Asleep(ServerConfig config, LanAnnouncements lan)
        {
            Controller = new WakeOnDemandController(config, new WakeHost(() => false, () => "Mine", () => 20, () => true,
                line => { lock (_gate) _said.Add(line); }, (kind, _) => { lock (_gate) _notified.Add(kind); },
                () => Interlocked.Increment(ref _starts), run => { lock (_gate) run(); }),
                new ServerPropertiesService(), new WhitelistService(), new PlayersService(), () => lan, TimeSpan.FromMilliseconds(100));
            Controller.Start();
        }

        public WakeOnDemandController Controller { get; }
        public int Starts => Volatile.Read(ref _starts);
        public SharedWorldUse Use { get { lock (_gate) return Controller.WorldUse; } }
        public List<string> Said { get { lock (_gate) return [.. _said]; } }
        public List<NotificationKind> Notified { get { lock (_gate) return [.. _notified]; } }

        public async Task SeesAsync(SharedWorldUse expected)
        {
            var until = DateTime.UtcNow + Limit;
            while (Use != expected && DateTime.UtcNow < until) await Task.Delay(20);
            Assert.Equal(expected, Use);
        }

        public void Dispose() => Controller.Dispose();
    }
}
