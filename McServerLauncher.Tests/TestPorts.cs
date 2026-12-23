using System.Net;
using System.Net.Sockets;

namespace McServerLauncher.Tests;

/// <summary>
/// The one place a test gets a port that nothing holds, to open it itself or to check it was let go.
/// </summary>
/// <remarks>
/// <para>
/// A dozen classes used to ask the system for a port (port 0), close it and use the number. That
/// number is only free until somebody else asks. On Windows the system hands numbers out in order,
/// but moves to another place of its range every few seconds, and inside a full run two calls in a
/// row were seen to get the same one: "the listener moved to the second port and let the first go"
/// is then false with nothing wrong in the listener. Any connection made meanwhile can also be given
/// the number.
/// </para>
/// <para>
/// So these come from outside what a system hands out by itself (49152 and up on Windows, usually
/// 32768 and up on Linux), away from the numbers other tests write down (19132, 25565 and the ones
/// after them, 30000), and never twice in a run. A test that keeps its own socket open on port 0
/// while it uses the number does not need this.
/// </para>
/// </remarks>
internal static class TestPorts
{
    internal const int First = 26000;
    internal const int Last = 29999;
    private const int Count = Last - First + 1;

    /// <summary>Where this run starts, so that two runs at the same time do not walk side by side.</summary>
    private static readonly int Offset = Random.Shared.Next(Count);

    private static int Taken = -1;

    /// <summary>A port free for TCP and UDP on every address, never given before in this run.</summary>
    internal static int Next()
    {
        while (true)
        {
            var step = Interlocked.Increment(ref Taken);
            if (step >= Count)
                throw new InvalidOperationException($"No test port left between {First} and {Last}.");

            var port = First + (Offset + step) % Count;
            if (IsFree(port)) return port;
        }
    }

    /// <summary>Whether <paramref name="port"/> can be opened for TCP and for UDP, on IPv4 and on IPv6.</summary>
    /// <remarks>
    /// Both protocols always: a sleeping server with crossplay opens the same number for the two.
    /// </remarks>
    internal static bool IsFree(int port) =>
        CanBind(IPAddress.Any, ProtocolType.Tcp, port)
        && CanBind(IPAddress.Any, ProtocolType.Udp, port)
        && CanBind(IPAddress.IPv6Any, ProtocolType.Tcp, port)
        && CanBind(IPAddress.IPv6Any, ProtocolType.Udp, port);

    private static bool CanBind(IPAddress address, ProtocolType protocol, int port)
    {
        if (address.AddressFamily == AddressFamily.InterNetworkV6 && !Socket.OSSupportsIPv6) return true;

        try
        {
            using var socket = new Socket(address.AddressFamily,
                protocol == ProtocolType.Tcp ? SocketType.Stream : SocketType.Dgram, protocol);
            // Windows lets every address be opened beside a socket that has only one of them, unless
            // this one asks to be alone. Elsewhere that is already refused.
            if (OperatingSystem.IsWindows()) socket.ExclusiveAddressUse = true;
            socket.Bind(new IPEndPoint(address, port));
            return true;
        }
        catch (SocketException e) when (e.SocketErrorCode
            is SocketError.AddressNotAvailable or SocketError.AddressFamilyNotSupported)
        {
            return true;   // IPv6 is switched off here: nobody can hold the port on it either
        }
        catch (SocketException)
        {
            return false;   // held, or in a block Windows keeps for itself
        }
    }
}
