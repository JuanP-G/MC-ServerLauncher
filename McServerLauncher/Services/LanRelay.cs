using System.Net;
using System.Net.Sockets;

namespace McServerLauncher.Services;

/// <summary>
/// Takes the players who come to a stopped server's port to the world its owner has open to LAN in
/// their own game.
/// </summary>
/// <remarks>
/// <para>
/// The game opens to LAN on another port each time, while the server's is the one friends know and the
/// one the tunnel leads to. Everything goes through as it comes: the game itself checks the accounts.
/// </para>
/// <para>
/// What the game does not have is the server's whitelist and its bans, so those are asked here, from the
/// name in the login. A false one gets no further than the game, which then asks for the account behind it.
/// </para>
/// <para>
/// The port is reachable from the internet through a tunnel, so the first two packets, the only ones read
/// here, are bounded and have a deadline. From then on the limit is the game's: it drops whoever stops
/// answering.
/// </para>
/// </remarks>
internal sealed class LanRelay : IDisposable
{
    /// <summary>A handshake and a login are tens of bytes, or some hundreds with a key.</summary>
    private const int MaxOpeningBytes = 8 * 1024;

    private static readonly TimeSpan OpeningDeadline = TimeSpan.FromSeconds(5);

    /// <summary>How long the last words of one side may take to arrive once the other has left.</summary>
    private static readonly TimeSpan FarewellDeadline = TimeSpan.FromSeconds(2);

    private readonly object _gate = new();
    private readonly Dictionary<TcpClient, IPAddress> _open = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    /// <summary>Whether it holds a port.</summary>
    public bool IsListening => _listener is not null;

    /// <summary>Starts taking players from <paramref name="port"/> to <paramref name="gamePort"/> on this computer.</summary>
    /// <param name="port">The server's own port.</param>
    /// <param name="gamePort">The one the game announced.</param>
    /// <param name="refusal">Asked with each player's name: what to tell somebody who may not come in, or null.</param>
    /// <returns>False when the port could not be taken.</returns>
    public bool Start(int port, int gamePort, Func<string?, string?> refusal)
    {
        Stop();
        try
        {
            var listener = new TcpListener(IPAddress.Any, port);
            listener.Start();
            _listener = listener;
            _cts = new CancellationTokenSource();
            _ = AcceptAsync(listener, gamePort, refusal, _cts.Token);
            return true;
        }
        catch (SocketException)
        {
            Stop();
            return false;
        }
    }

    /// <summary>Lets go of the port. Whoever is already playing goes on until they or the game leave.</summary>
    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _listener?.Dispose();
        _listener = null;
    }

    /// <summary>Lets go of the port and of everybody.</summary>
    public void Dispose()
    {
        Stop();
        lock (_gate)
            foreach (var client in _open.Keys) client.Dispose();
    }

    private async Task AcceptAsync(TcpListener listener, int gamePort, Func<string?, string?> refusal, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct);
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (SocketException)
            {
                await Task.Delay(1000, CancellationToken.None);   // somebody left while being let in
                continue;
            }

            if (Enter(client)) _ = ServeAsync(client, gamePort, refusal);
            else client.Dispose();
        }
    }

    private bool Enter(TcpClient client)
    {
        try
        {
            if (client.Client.RemoteEndPoint is not IPEndPoint { Address: var from }) return false;
            lock (_gate)
            {
                if (!BoundedTcpListener.Admits(from, _open.Count, _open.Values.Count(from.Equals))) return false;
                _open.Add(client, from);
                return true;
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            return false;
        }
    }

    private async Task ServeAsync(TcpClient client, int gamePort, Func<string?, string?> refusal)
    {
        try
        {
            using var game = new TcpClient(AddressFamily.InterNetwork);
            client.NoDelay = game.NoDelay = true;
            var friend = client.GetStream();

            byte[] opening;
            using (var deadline = new CancellationTokenSource(OpeningDeadline))
            {
                if (await OpenAsync(friend, refusal, deadline.Token) is not { } read) return;
                opening = read;
                await game.ConnectAsync(IPAddress.Loopback, gamePort, deadline.Token);
            }

            var world = game.GetStream();
            await world.WriteAsync(opening);
            var toGame = PassAsync(friend, world, game);
            var toFriend = PassAsync(world, friend, client);
            await Task.WhenAny(toGame, toFriend);
            // The other way may still carry the reason somebody was thrown out.
            await Task.WhenAny(Task.WhenAll(toGame, toFriend), Task.Delay(FarewellDeadline));
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // Gone, or never a Minecraft: there is nobody to tell.
        }
        finally
        {
            lock (_gate) _open.Remove(client);
            client.Dispose();
        }
    }

    private static async Task PassAsync(NetworkStream from, NetworkStream to, TcpClient receiver)
    {
        try
        {
            await from.CopyToAsync(to);
            receiver.Client.Shutdown(SocketShutdown.Send);
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            // Either side left without saying so.
        }
    }

    /// <summary>
    /// Reads what a client opens with, up to its name when it wants to play, and returns it to be passed
    /// on; null when it was turned away or is not a Minecraft.
    /// </summary>
    private static async Task<byte[]?> OpenAsync(NetworkStream friend, Func<string?, string?> refusal, CancellationToken ct)
    {
        if (await ReadPacketAsync(friend, ct) is not { } handshake) return null;
        // 1 asks what the list shows; 2 and 3, a transfer, come in to play. Anything else is no Minecraft.
        var wants = WakeOnDemandListener.NextStateIn(handshake);
        if (wants == 1) return handshake;
        if (wants is not (2 or 3) || await ReadPacketAsync(friend, ct) is not { } login) return null;

        if (refusal(WakeOnDemandListener.ReadLoginName(new MemoryStream(login))) is { } reason)
        {
            WakeOnDemandListener.SendDisconnect(friend, reason);
            return null;
        }
        return [.. handshake, .. login];
    }

    /// <summary>One packet as it came, with its length in front; null when that is absurd.</summary>
    private static async Task<byte[]?> ReadPacketAsync(NetworkStream stream, CancellationToken ct)
    {
        var bytes = new List<byte>(64);
        var one = new byte[1];
        var length = 0;
        for (var shift = 0; ; shift += 7)
        {
            if (shift >= 21) return null;   // three bytes are what the protocol allows
            await stream.ReadExactlyAsync(one, ct);
            bytes.Add(one[0]);
            length |= (one[0] & 0x7F) << shift;
            if ((one[0] & 0x80) == 0) break;
        }
        if (length is <= 0 or > MaxOpeningBytes) return null;

        var body = new byte[length];
        await stream.ReadExactlyAsync(body, ct);
        bytes.AddRange(body);
        return [.. bytes];
    }
}
