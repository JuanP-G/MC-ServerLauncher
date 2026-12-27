using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace McServerLauncher.Services;

/// <summary>What Minecraft says on the network while a single-player world is open to LAN.</summary>
/// <param name="Motd">"&lt;player&gt; - &lt;world&gt;".</param>
/// <param name="Port">Where the game takes players, on the computer it runs on.</param>
internal sealed record LanAnnouncement(string Motd, int Port)
{
    /// <summary>
    /// Reads <c>[MOTD]…[/MOTD][AD]…[/AD]</c>, the same in every version; null when it is anything else.
    /// </summary>
    public static LanAnnouncement? Parse(string text)
    {
        if (Between(text, "[MOTD]", "[/MOTD]") is not { } motd || Between(text, "[AD]", "[/AD]") is not { } address)
            return null;
        // Only the port: versions before 1.7 put an address in front, and the one that counts is whose it is.
        return int.TryParse(address[(address.LastIndexOf(':') + 1)..], out var port) && port is > 0 and <= 65535
            ? new LanAnnouncement(motd, port) : null;
    }

    /// <summary>Whether it is about the world called <paramref name="levelName"/>.</summary>
    /// <remarks>Two games can be open at once, and opening the wrong world to people is not a small mistake.</remarks>
    public bool IsAbout(string levelName) => Motd.TrimEnd().EndsWith(" - " + levelName.Trim(), StringComparison.Ordinal);

    private static string? Between(string text, string from, string to)
    {
        var start = text.IndexOf(from, StringComparison.Ordinal);
        if (start < 0) return null;
        start += from.Length;
        var end = text.IndexOf(to, start, StringComparison.Ordinal);
        return end < 0 ? null : text[start..end];
    }
}

/// <summary>Hears the worlds opened to LAN by a Minecraft running on this computer.</summary>
/// <remarks>
/// The game repeats it every second and a half to a multicast group, which is how other computers list
/// it. The group is joined on every network card, since the system picks which one the game's goes out
/// of: on the computer this was tried on, none of the real ones. What comes from another computer is
/// dropped: it is somebody else's world.
/// </remarks>
internal class LanAnnouncements : IDisposable
{
    private static readonly IPAddress Group = IPAddress.Parse("224.0.2.60");
    private const int Port = 4445;

    private readonly byte[] _buffer = new byte[1024];
    private Socket? _socket;

    /// <summary>The next one, or null when none came in <paramref name="wait"/>.</summary>
    /// <exception cref="SocketException">The network would not let it listen.</exception>
    public virtual async Task<LanAnnouncement?> HearAsync(TimeSpan wait, CancellationToken ct)
    {
        _socket ??= Open();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(wait);
        try
        {
            while (true)
            {
                var got = await _socket.ReceiveFromAsync(_buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), limit.Token);
                if (got.RemoteEndPoint is IPEndPoint from && IsThisComputer(from.Address)
                    && LanAnnouncement.Parse(Encoding.UTF8.GetString(_buffer, 0, got.ReceivedBytes)) is { } heard)
                    return heard;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>Lets go of the network. The next <see cref="HearAsync"/> joins again, on the cards there are then.</summary>
    public void Close()
    {
        _socket?.Dispose();
        _socket = null;
    }

    public void Dispose()
    {
        Close();
        GC.SuppressFinalize(this);
    }

    private static Socket Open()
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            // Shared: the game listens on the same number while its multiplayer screen is open.
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.Bind(new IPEndPoint(IPAddress.Any, Port));
            foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (card.OperationalStatus != OperationalStatus.Up || !card.SupportsMulticast) continue;
                try
                {
                    var index = card.GetIPProperties().GetIPv4Properties().Index;
                    socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(Group, index));
                }
                catch (Exception ex) when (ex is NetworkInformationException or SocketException)
                {
                    // One without IPv4, or listed twice under a driver's name: the others are what matters.
                }
            }
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static bool IsThisComputer(IPAddress address) =>
        IPAddress.IsLoopback(address)
        || NetworkInterface.GetAllNetworkInterfaces()
            .Any(card => card.GetIPProperties().UnicastAddresses.Any(own => own.Address.Equals(address)));
}
