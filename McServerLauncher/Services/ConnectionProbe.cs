using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;

namespace McServerLauncher.Services;

/// <summary>Round trips to one place: what came back, out of how many were sent.</summary>
public sealed record LatencyStats(IReadOnlyList<double> Samples, int Sent)
{
    public static readonly LatencyStats None = new(Array.Empty<double>(), 0);

    public int Received => Samples.Count;
    public bool AnyReply => Samples.Count > 0;
    public double Min => AnyReply ? Samples.Min() : 0;
    public double Max => AnyReply ? Samples.Max() : 0;
    public double Average => AnyReply ? Samples.Average() : 0;

    /// <summary>
    /// How much one round trip differs from the next, on average: what players feel as stutter.
    /// </summary>
    public double Jitter =>
        Samples.Count < 2 ? 0 : Samples.Zip(Samples.Skip(1), (a, b) => Math.Abs(a - b)).Average();

    /// <summary>The share that never came back, 0–1.</summary>
    public double Loss => Sent == 0 ? 0 : 1 - Received / (double)Sent;
}

/// <summary>What a Minecraft server said to a status ping.</summary>
/// <param name="LatencyMs">How long the ping's echo took.</param>
/// <param name="Protocol">The protocol number the server speaks.</param>
/// <param name="Version">The version name it shows.</param>
/// <param name="Online">How many players it says are connected.</param>
/// <param name="Max">Its player limit.</param>
/// <param name="PlayersKnown">
/// Whether the reply carried a player count at all. Without one <paramref name="Online"/> is 0, which
/// must not be read as "nobody is on": see <see cref="ConnectionProbe.PlayersOnlineAsync"/>.
/// </param>
public sealed record SlpReply(double LatencyMs, int Protocol, string? Version, int Online, int Max,
    bool PlayersKnown = true);

/// <summary>
/// The Minecraft status ping behind the connection test and the idle shutdown, and the sampling of
/// whatever is measured more than once.
/// </summary>
/// <remarks>
/// <para>
/// The connection test tells apart each stretch of the way a player's packets travel. The status ping
/// to <c>127.0.0.1</c> is the server alone; the TCP round trip to Cloudflare (<see cref="LineProbe"/>)
/// is this machine's internet; the status ping to the tunnel's public address
/// (<see cref="JavaAddress"/> finds its port) goes out to Playit and back in through the agent, which
/// is the path a player's packets take. Comparing them says where the time goes.
/// </para>
/// <para>
/// The status ping is the one the game's server list sends (handshake with next state 1, status
/// request, then a ping whose echo is timed), so any server that shows up in the list answers it,
/// whatever its type. Only the echo is timed — the connection and the status JSON are not, as the
/// game itself does.
/// </para>
/// </remarks>
public static class ConnectionProbe
{
    // ---------------------------------------------------------------- sampling

    /// <summary>Runs <paramref name="probe"/> <paramref name="count"/> times, a little apart.</summary>
    public static async Task<LatencyStats> SampleAsync(
        Func<CancellationToken, Task<double?>> probe, int count, TimeSpan gap,
        IProgress<double>? each = null, CancellationToken ct = default)
    {
        var samples = new List<double>();
        for (var i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var ms = await probe(ct);
            if (ms is { } got)
            {
                samples.Add(got);
                each?.Report(got);
            }
            if (i < count - 1) await Task.Delay(gap, ct);
        }
        return new LatencyStats(samples, count);
    }

    // ---------------------------------------------------------------- Java

    /// <summary>
    /// A protocol number to put in the handshake when the server's own is not known: a real one,
    /// recent (1.21.1). See <see cref="PingJavaAsync"/> for why -1 will not do.
    /// </summary>
    public const int FallbackProtocol = 767;

    /// <summary>A server-list ping. Null when nothing answered in time.</summary>
    /// <param name="host">
    /// Where to connect, and what the handshake says it connected to. A name, not an IP, when going
    /// through Playit: its edge routes by it, and an IP there gets the connection reset.
    /// </param>
    /// <param name="port">The port to connect to, also written into the handshake.</param>
    /// <param name="timeout">For the whole exchange: connecting, the status and the ping.</param>
    /// <param name="ct">Stops it early; a cancellation is not reported as "no answer".</param>
    /// <param name="protocol">
    /// The protocol number in the handshake. Never -1, the "whatever you speak" that status tools
    /// send: Playit's Minecraft edge reads the handshake before passing it on and resets a connection
    /// whose protocol is not a real one (found on 2026-10-10 against a live tunnel: -1 was reset every
    /// time within a few milliseconds, 776 and 767 answered every time), and a server asked with -1
    /// may report -1 as its own protocol, which is no use either. Asked with a real number, a server
    /// answers with its own, so the local ping finds out what the tunnel ping then sends.
    /// </param>
    public static async Task<SlpReply?> PingJavaAsync(string host, int port, TimeSpan timeout,
        int protocol = FallbackProtocol, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            using var client = new TcpClient { NoDelay = true };
            await client.ConnectAsync(host, port, cts.Token);
            var stream = client.GetStream();

            // Handshake: the protocol (see above), the address and port as typed, next state 1
            // (status). Then the status request.
            var handshake = new MemoryStream();
            MinecraftWire.WriteVarInt(handshake, 0x00);
            MinecraftWire.WriteVarInt(handshake, protocol);
            MinecraftWire.WriteString(handshake, host);
            var portBytes = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(portBytes, (ushort)port);
            handshake.Write(portBytes);
            MinecraftWire.WriteVarInt(handshake, 1);
            await MinecraftWire.WritePacketAsync(stream, handshake.ToArray(), cts.Token);
            await MinecraftWire.WritePacketAsync(stream, [0x00], cts.Token);

            var status = await MinecraftWire.ReadPacketAsync(stream, cts.Token);
            var reader = new MemoryStream(status);
            if (MinecraftWire.ReadVarInt(reader) != 0x00) return null;
            var json = MinecraftWire.ReadString(reader);

            var ping = new byte[9];
            ping[0] = 0x01;
            BinaryPrimitives.WriteInt64BigEndian(ping.AsSpan(1), Environment.TickCount64);
            var watch = Stopwatch.StartNew();
            await MinecraftWire.WritePacketAsync(stream, ping, cts.Token);
            await MinecraftWire.ReadPacketAsync(stream, cts.Token);
            var ms = watch.Elapsed.TotalMilliseconds;

            var (spoken, version, online, max, known) = ReadStatus(json);
            return new SlpReply(ms, spoken, version, online, max, known);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>
    /// How many players a running server says it has, or null when it did not say.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The second opinion the idle shutdown asks for before stopping a server the console showed as
    /// empty. It is the count the server itself keeps, the one every client's server list shows, so
    /// it does not depend on the wording of a log line, on a plugin hiding the join message, or on
    /// the app recognising the player's name — and a Bedrock player who came in through Geyser is in
    /// it like any other.
    /// </para>
    /// <para>
    /// Null is "no answer", never "nobody": <c>enable-status=false</c>, a server bound to another
    /// address, a proxy that wants a PROXY header first. The caller then has only the console to go
    /// by, as before this existed.
    /// </para>
    /// </remarks>
    /// <param name="serverIp">The server's <c>server-ip</c>; blank means every address, so loopback.</param>
    /// <param name="port">The server's own port.</param>
    /// <param name="timeout">For the whole exchange.</param>
    /// <param name="ct">Stops it early.</param>
    public static async Task<int?> PlayersOnlineAsync(string? serverIp, int port, TimeSpan timeout,
        CancellationToken ct = default)
    {
        var reply = await PingJavaAsync(LocalAddressFor(serverIp), port, timeout, ct: ct);
        return reply is { PlayersKnown: true } ? reply.Online : null;
    }

    /// <summary>Where on this machine a server with that <c>server-ip</c> answers.</summary>
    /// <remarks>
    /// A server told to listen on one address does not answer on loopback, so that address is the
    /// one to ask. Blank, <c>0.0.0.0</c> and <c>::</c> all mean "every address".
    /// </remarks>
    internal static string LocalAddressFor(string? serverIp)
    {
        var ip = serverIp?.Trim();
        return string.IsNullOrEmpty(ip) || ip is "0.0.0.0" or "::" or "[::]" ? "127.0.0.1" : ip;
    }

    internal static (int Protocol, string? Version, int Online, int Max, bool PlayersKnown) ReadStatus(
        string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            int protocol = 0, online = 0, max = 0;
            var known = false;
            string? version = null;
            if (root.TryGetProperty("version", out var v))
            {
                if (v.TryGetProperty("protocol", out var p) && p.TryGetInt32(out var n)) protocol = n;
                if (v.TryGetProperty("name", out var name)) version = name.GetString();
            }
            if (root.TryGetProperty("players", out var players))
            {
                if (players.TryGetProperty("online", out var o) && o.TryGetInt32(out var on))
                {
                    online = on;
                    known = true;
                }
                if (players.TryGetProperty("max", out var m) && m.TryGetInt32(out var mx)) max = mx;
            }
            return (protocol, version, online, max, known);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return (0, null, 0, 0, false);
        }
    }
}
