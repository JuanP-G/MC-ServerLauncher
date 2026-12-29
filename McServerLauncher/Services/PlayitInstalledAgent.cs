using System.Globalization;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text;
using McServerLauncher.Models;
using static McServerLauncher.Services.PlayitAgentIpc;

namespace McServerLauncher.Services;

/// <summary>What asking the installed Playit for its tunnels came to.</summary>
public enum InstalledAnswer
{
    /// <summary>Nothing to ask: its key can be read, or there is no Playit service.</summary>
    NotNeeded,

    /// <summary>It runs and said which tunnels it serves.</summary>
    Running,

    /// <summary>It runs and has no account yet, so it has no tunnels either.</summary>
    NotSetUp,

    /// <summary>It is switched off.</summary>
    Stopped,

    /// <summary>It is starting, or has no way to Playit right now and keeps trying.</summary>
    Connecting,

    /// <summary>The account has more agents than it allows, and this one is left out.</summary>
    OverLimit,

    /// <summary>On Linux it only answers the users of its group, and this one is not in it.</summary>
    NoAccess,

    /// <summary>It is there and did not say, or is not one that can be asked.</summary>
    Silent,
}

/// <summary>What the installed Playit said about itself.</summary>
/// <param name="Answer">What asking it came to.</param>
/// <param name="Tunnels">
/// The tunnels it serves, all marked <see cref="PlayitTunnel.FromService"/>. For one switched off, those it
/// had when it last answered.
/// </param>
/// <param name="Pending">It has tunnels Playit has not set up yet, and does not say on which port.</param>
/// <param name="AccountStatus">Its word for the account, in the API's spelling.</param>
public sealed record InstalledReading(InstalledAnswer Answer, IReadOnlyList<PlayitTunnel> Tunnels,
    bool Pending = false, string AccountStatus = "")
{
    /// <summary>The agent it says it is, or "" when it did not say.</summary>
    public string AgentId { get; init; } = "";

    /// <summary>Nothing to ask.</summary>
    public static readonly InstalledReading NotNeeded = new(InstalledAnswer.NotNeeded, []);

    /// <summary>There is one, and what it holds is not known.</summary>
    public static InstalledReading Unknown(InstalledAnswer why) => new(why, []);

    /// <summary>It may hold a tunnel that is not in <see cref="Tunnels"/>.</summary>
    public bool IsPartial => Pending
        || Answer is not (InstalledAnswer.NotNeeded or InstalledAnswer.Running or InstalledAnswer.NotSetUp);
}

/// <summary>
/// Asks the Playit the user installed for its tunnels, when its key cannot be read.
/// </summary>
/// <remarks>
/// <para>
/// Since agent 1.1.0 the Windows service keeps <c>playit.toml</c> for administrators, and on Linux the
/// file has always been its own user's, so the way the app had into that agent is closed to a normal
/// user. The service itself still answers, in the language of <see cref="PlayitAgentIpc"/>: on Windows any
/// signed-in user on its named pipe, on Linux those of the <c>playit</c> group on its socket. Its
/// installer puts whoever installs it in that group from 2.x on.
/// </para>
/// <para>
/// Only <c>subscribe</c> is ever sent: the same pipe takes orders to stop the agent and to replace its
/// key, and those are the user's to give. What comes back has no name and no protocol for a tunnel
/// (see <see cref="PlayitTunnel.KnowsProtocol"/>), and none of it can be changed from here.
/// </para>
/// </remarks>
public static class PlayitInstalledAgent
{
    private const string PipeName = "playitd-system";
    private const string LinuxSocket = "/run/playit/playitd.sock";

    // An answer is a few kilobytes; whatever holds the pipe does not get to fill the memory.
    private const int LongestLine = 1024 * 1024;

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(3);

    /// <summary>Where the answer comes from. Set once for all the tests, which must not ask this PC's Playit.</summary>
    internal static Func<Task<InstalledReading>> Source { get; set; } = AskThisMachineAsync;

    /// <summary>What the installed Playit holds, as far as it can be known without its key. Never throws.</summary>
    public static async Task<InstalledReading> ReadAsync() => Remember(await Source(), ref LastSeen);

    // The tunnels of the last answer, for when it is switched off: its server then says that its agent is
    // off, as it does with a key that can be read, and not that no tunnel can be seen.
    private static IReadOnlyList<PlayitTunnel> LastSeen = [];

    /// <summary>Keeps the tunnels of an answer, and gives them back while Playit is off.</summary>
    internal static InstalledReading Remember(InstalledReading reading, ref IReadOnlyList<PlayitTunnel> lastSeen)
    {
        if (reading.Answer == InstalledAnswer.Stopped) return reading with { Tunnels = lastSeen };
        // Any other silence passes, or says nothing about the tunnels it had.
        if (!reading.IsPartial || reading.Answer == InstalledAnswer.Running) lastSeen = reading.Tunnels;
        return reading;
    }

    private static async Task<InstalledReading> AskThisMachineAsync()
    {
        // The service's own key and no other: Playit 0.17 left one in the user's folder, which the
        // service copied and which stops being its key as soon as Playit is linked again.
        if (PlayitKeys.CanReadServiceKey()) return InstalledReading.NotNeeded;

        // Forced: an unforced one can come back without having looked, and "not looked yet" reads as
        // "not installed".
        var playit = PlayitManager.Shared;
        await playit.RefreshStateAsync(force: true);
        if (!playit.HasService || playit.RunningByHand)
            return playit.RunningByHand && string.IsNullOrWhiteSpace(PlayitKeys.ReadSecretKey())
                ? InstalledReading.Unknown(InstalledAnswer.Silent)
                : InstalledReading.NotNeeded;
        if (playit.State != PlayitState.Running)
            return InstalledReading.Unknown(playit.State == PlayitState.Starting
                ? InstalledAnswer.Connecting
                : InstalledAnswer.Stopped);

        using var deadline = new CancellationTokenSource(Deadline);
        try
        {
            await using var service = await ConnectAsync(deadline.Token);
            return await AskAsync(service, deadline.Token);
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AccessDenied)
        {
            return InstalledReading.Unknown(InstalledAnswer.NoAccess);   // 1.x: the socket itself is the group's
        }
        catch (Exception ex) when (ex is IOException or SocketException or UnauthorizedAccessException
                                       or TimeoutException or OperationCanceledException)
        {
            return InstalledReading.Unknown(InstalledAnswer.Silent);
        }
    }

    private static async Task<Stream> ConnectAsync(CancellationToken ct)
    {
        if (OperatingSystem.IsWindows())
        {
            // Identification: the service may see who asks, and not act as them.
            var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            try { await pipe.ConnectAsync(ct); }
            catch { await pipe.DisposeAsync(); throw; }
            return pipe;
        }
        return await ConnectToSocketAsync(LinuxSocket, ct);
    }

    /// <summary>Opens the socket the service listens on in Linux.</summary>
    internal static async Task<Stream> ConnectToSocketAsync(string path, CancellationToken ct)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try { await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), ct); }
        catch { socket.Dispose(); throw; }
        return new NetworkStream(socket, ownsSocket: true);
    }

    /// <summary>The whole conversation: its greeting, the one request, and the answer to it.</summary>
    internal static async Task<InstalledReading> AskAsync(Stream pipe, CancellationToken ct)
    {
        var lines = new LineReader(pipe);
        if (await lines.NextAsync(ct) is not { } first) return InstalledReading.Unknown(InstalledAnswer.Silent);
        var greeting = Read(first);
        // 2.x lets anyone connect and turns them away in place of greeting them.
        if (greeting is Response refusal && ProblemOf(refusal) is { Code: "access_denied" })
            return InstalledReading.Unknown(InstalledAnswer.NoAccess);
        if (greeting is not Hello { IpcVersion: > 0 } hello)
            return InstalledReading.Unknown(InstalledAnswer.Silent);

        // In its own version: agents 1.x speak 2 and refuse 3, and the answer reads the same in both.
        await pipe.WriteAsync(Encoding.UTF8.GetBytes(Request(1, "subscribe", hello.IpcVersion) + "\n"), ct);
        await pipe.FlushAsync(ct);

        while (await lines.NextAsync(ct) is { } line)
            if (Read(line) is Response { RequestId: 1 } response)
                return SnapshotOf(response) is { } snapshot
                    ? ReadingOf(snapshot.Lifecycle)
                    : InstalledReading.Unknown(InstalledAnswer.Silent);
        return InstalledReading.Unknown(InstalledAnswer.Silent);
    }

    /// <summary>What the agent's state says about its tunnels.</summary>
    internal static InstalledReading ReadingOf(AgentLifecycle lifecycle) => lifecycle switch
    {
        { Phase: AgentPhase.Running, Report: { } report } => new InstalledReading(InstalledAnswer.Running,
            report.Tunnels.Select(t => TunnelOf(t, report.AgentId)).OfType<PlayitTunnel>().ToList(),
            report.Pending.Count > 0, report.AccountStatus.Replace('_', '-'))
        { AgentId = report.AgentId },
        { Phase: AgentPhase.WaitingForSecret or AgentPhase.InvalidSecret } =>
            new InstalledReading(InstalledAnswer.NotSetUp, []),
        { Phase: AgentPhase.Starting or AgentPhase.Error } => InstalledReading.Unknown(InstalledAnswer.Connecting),
        { Phase: AgentPhase.OverLimit } => InstalledReading.Unknown(InstalledAnswer.OverLimit),
        _ => InstalledReading.Unknown(InstalledAnswer.Silent),
    };

    /// <summary>One of its tunnels, or null for one that is not on a single local port (a web page's).</summary>
    private static PlayitTunnel? TunnelOf(AgentTunnel tunnel, string agentId)
    {
        var colon = tunnel.Destination.LastIndexOf(':');
        if (colon < 0 || !int.TryParse(tunnel.Destination.AsSpan(colon + 1), NumberStyles.None,
                CultureInfo.InvariantCulture, out var port))
            return null;

        // The address whole, port included when it has one: it is what players type.
        return new PlayitTunnel(tunnel.Id, "", port, tunnel.Address, null, Proto: PlayitTunnel.UnknownProtocol,
            AgentId: agentId, Disabled: tunnel.Disabled, Owner: TunnelOwner.Installed,
            Blocked: tunnel.Disabled ? tunnel.DisabledReason : null)
        { FromService = true };
    }

    /// <summary>Lines off a pipe, each with a limit.</summary>
    private sealed class LineReader(Stream stream)
    {
        private readonly byte[] _buffer = new byte[8192];
        private int _at, _count;

        /// <summary>The next line, or null when there are no more or it is too long to be an answer.</summary>
        public async Task<string?> NextAsync(CancellationToken ct)
        {
            using var line = new MemoryStream();
            while (true)
            {
                if (_at == _count)
                {
                    _at = 0;
                    _count = await stream.ReadAsync(_buffer, ct);
                    if (_count == 0) return null;
                }
                var end = Array.IndexOf(_buffer, (byte)'\n', _at, _count - _at);
                var stop = end < 0 ? _count : end;
                line.Write(_buffer, _at, stop - _at);
                _at = end < 0 ? _count : end + 1;
                if (line.Length > LongestLine) return null;
                if (end >= 0) return Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length);
            }
        }
    }
}
