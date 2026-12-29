using System.Text.Json.Nodes;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>Error returned by the Playit API (status != success).</summary>
public class PlayitApiException : Exception
{
    public string? ErrorType { get; }

    /// <summary>
    /// Whether Playit refused the key, as opposed to failing for some other reason.
    /// </summary>
    /// <remarks>
    /// Only the first spelling used to count. Playit answers a rejected key as <c>auth</c> in some
    /// places and as a named error such as <c>InvalidAgentKey</c> in others, and the second kind was
    /// treated as "something else went wrong" — which stopped the client from trying the next way
    /// of presenting the same key, the one that would have worked.
    /// </remarks>
    public bool IsAuthError => ErrorType == "auth" || LooksLikeKeyProblem(ErrorType)
        || LooksLikeKeyProblem(Message);

    private static readonly string[] KeyProblems =
    {
        "InvalidAgentKey", "InvalidApiKey", "InvalidKey", "Unauthorized", "NotAuthorized",
        "AuthRequired", "MissingAuth", "InvalidAuth",
    };

    /// <summary>
    /// The key is valid, but it can only read: Playit's answer to a change made with the key of an
    /// agent the user installed themselves.
    /// </summary>
    /// <remarks>
    /// Measured, not assumed: with the <c>secret_key</c> from <c>playit.toml</c>, <c>/agents/rundata</c>
    /// answers and both <c>/tunnels/rename</c> and <c>/tunnels/delete</c> come back
    /// <c>{"type":"auth","message":"NotAllowedWithReadOnly"}</c> under every way of sending the key.
    /// </remarks>
    public bool IsReadOnlyRefusal => Message.Contains("NotAllowedWithReadOnly",
        StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Playit looked for the tunnel and did not find it, which for a probe with an id nobody has
    /// means the key was allowed to try. Any other failure (a busy server, a rate limit) says nothing
    /// about the key and must not be remembered as a yes.
    /// </summary>
    public bool IsTunnelNotFound => !IsAuthError
        && ((ErrorType?.Contains("NotFound", StringComparison.OrdinalIgnoreCase) ?? false)
            || Message.Contains("TunnelNotFound", StringComparison.OrdinalIgnoreCase));

    /// <summary>True when the text names a rejected or missing key.</summary>
    internal static bool LooksLikeKeyProblem(string? text) =>
        !string.IsNullOrEmpty(text) &&
        KeyProblems.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));

    public PlayitApiException(string? type, string message) : base(message) => ErrorType = type;
}

/// <summary>
/// Playit.gg API client.
/// - Preferred: a per-user self-managed agent secret key from the partner setup-code flow
///   (<see cref="PlayitPartnerService"/>), set app-wide via <see cref="PlayitKeys.SetAgentKey"/> and used as
///   <c>agent-key</c> for both reads AND writes.
/// - Fallback (legacy): the agent's secret_key from playit.toml (reads) and a user-pasted write
///   key (writes, sent as Api-Key/Agent-Key). Auth is resolved by trying the schemes in order, so a
///   caller doesn't need to know which kind of key it holds.
/// </summary>
public class PlayitApiService
{
    /// <summary>
    /// The token Geyser needs for a NetherNet tunnel, or null. A secret: it goes into Geyser's config and
    /// nowhere else.
    /// </summary>
    public async Task<string?> TryGetNetherNetTokenAsync(string tunnelId, CancellationToken ct = default)
    {
        foreach (var key in PlayitKeys.Known())
        {
            try
            {
                var data = await PlayitTransport.PostAsync("/tunnels/list", key, "{}", ct);
                if (PlayitReplies.ParseNetherNetToken(data, tunnelId) is { } token) return token;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // The other key may still answer.
            }
        }
        return null;
    }

    /// <summary>
    /// The account's port limits as this key sees them, or null when Playit will not say. Never a
    /// reason to fail: everything else works without it.
    /// </summary>
    public async Task<AccountPorts?> TryGetPortsAsync(string key, CancellationToken ct = default)
    {
        try { return PlayitReplies.ParsePorts(await PlayitTransport.PostAsync("/tunnels/list", key, "{}", ct)); }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>One agent's tunnels, including those Playit is not serving, and the port limits.</summary>
    public async Task<(List<PlayitTunnel> Tunnels, AccountPorts? Ports, string AccountStatus)>
        GetAgentTunnelsAsync(string key, CancellationToken ct = default)
    {
        var list = TryGetPortsAsync(key, ct);
        var data = await ReadRunDataAsync(key, ct);
        var ports = await list;
        return (PlayitReplies.WithBlocked(data.Tunnels, ports, data.AgentId), ports, data.AccountStatus);
    }

    /// <summary>
    /// Reads agent_id and tunnels using <paramref name="key"/> (agent secret or write key).
    /// </summary>
    public async Task<(string AgentId, List<PlayitTunnel> Tunnels)> GetRunDataAsync(string key,
        CancellationToken ct = default)
    {
        var data = await ReadRunDataAsync(key, ct);
        return (data.AgentId, data.Tunnels);
    }

    private async Task<AgentRunData> ReadRunDataAsync(string key, CancellationToken ct) =>
        PlayitReplies.ParseRunData(await PlayitTransport.PostAsync("/agents/rundata", key, "", ct));

    /// <summary>
    /// Whether a tunnel with this name and protocol is still being allocated. A pending tunnel has no
    /// local port yet, so the name the app would give it is all there is to recognise it by.
    /// </summary>
    internal static bool IsPending(IEnumerable<PendingTunnel> pending, string name, string portType) =>
        pending.Any(p => string.Equals(p.Name, name, StringComparison.Ordinal)
            && string.Equals(p.Proto, portType, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The account's tunnels from the shared cache, or null when the account could not be asked.
    /// An empty list is an answer: "there are none". <paramref name="fresh"/> skips the cache.
    /// </summary>
    public Task<List<PlayitTunnel>?> TryGetTunnelsAsync(bool fresh = false, CancellationToken ct = default) =>
        SharedTunnelsAsync(ct, fresh);

    /// <summary>
    /// The tunnel on a local port for one protocol, or null.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Matched on the protocol as well as the port, because a crossplay server has two tunnels and
    /// the port alone would return whichever came first. There used to be a second lookup beside
    /// this one that returned an address and nothing else, and it did match on the port alone — so
    /// the box labelled Java could show the address players are meant to type into Bedrock, which
    /// is an answer that looks entirely plausible and does not connect.
    /// </para>
    /// <para>
    /// The whole tunnel rather than its address: the callers need to tell a tunnel playit has not
    /// published an address for yet, which resolves itself in seconds, from no tunnel at all, which
    /// needs the user to press a button. A null address cannot say which of the two it is.
    /// </para>
    /// </remarks>
    /// <param name="localPort">The port on this machine the tunnel forwards to.</param>
    /// <param name="udp">True for the Bedrock half of a crossplay server.</param>
    /// <param name="fresh">Skips the shared cache. See <see cref="PlayitTunnelCache"/>.</param>
    /// <param name="ct">Cancels the wait, not the shared fetch itself.</param>
    public async Task<PlayitTunnel?> GetTunnelAsync(
        int localPort, bool udp, bool fresh = false, CancellationToken ct = default)
    {
        var tunnels = await SharedTunnelsAsync(ct, fresh);
        return tunnels is null ? null : Match(tunnels, localPort, udp);
    }

    /// <summary>
    /// Whether deleting a server should also delete its Bedrock tunnel.
    /// </summary>
    /// <remarks>
    /// Deliberately independent of the Java port. Both deletions used to sit behind one condition
    /// that included reading the Java port out of <c>server.properties</c>, so a server whose file
    /// was unreadable or already gone lost its Bedrock tunnel deletion too — for a tunnel this app
    /// can identify perfectly well from <c>Config.BedrockPort</c> in servers.json. What was left
    /// behind was an orphan UDP tunnel on a port the next crossplay server would be offered as free.
    /// </remarks>
    internal static bool ShouldDeleteBedrockTunnel(bool userAskedToDelete, int? bedrockPort) =>
        userAskedToDelete && bedrockPort is > 0;

    /// <summary>
    /// Local ports of every UDP tunnel on the account, or null when the account could not be asked.
    /// </summary>
    /// <remarks>
    /// For picking a Bedrock port. The system's UDP table only knows what is bound right now, and
    /// the app only knows its own servers, so neither sees a tunnel left behind by a deleted
    /// server, one made by hand on playit's site, or one belonging to another machine on the same
    /// account. Creating a tunnel on a port one of those already holds does not fail — it silently
    /// adopts the other tunnel, and two servers end up advertising one address.
    ///
    /// Null rather than an empty set on failure, so "the account has no UDP tunnels" cannot be
    /// confused with "I could not reach playit".
    /// </remarks>
    public async Task<IReadOnlyCollection<int>?> GetUdpTunnelPortsAsync(CancellationToken ct = default)
    {
        var tunnels = await SharedTunnelsAsync(ct);
        if (tunnels is PartialTunnelList) return null;
        return tunnels?.Where(t => t.IsUdp || !t.KnowsProtocol).Select(t => t.LocalPort).ToHashSet();
    }

    /// <summary>
    /// Which tunnel a local port and a protocol identify. The one definition of "the same tunnel".
    /// </summary>
    /// <remarks>
    /// Written once because it had already drifted: the lookup grew the protocol check and the
    /// delete did not, so deleting could pick a tunnel that merely shared the port number. Both go
    /// through this now, and it is small enough to test on its own.
    /// </remarks>
    /// <remarks>
    /// An old RakNet tunnel never matches, and a NetherNet one wins over any other UDP tunnel: Playit
    /// lets both sit on the same local port. One of unknown protocol is taken for the one asked about,
    /// after any that is known to be it.
    /// </remarks>
    internal static PlayitTunnel? Match(IEnumerable<PlayitTunnel> tunnels, int localPort, bool udp,
        bool legacy = false) =>
        tunnels.Where(t => t.LocalPort == localPort && (t.IsUdp == udp || !t.KnowsProtocol)
                && t.IsLegacyBedrock == legacy)
            .OrderByDescending(t => t.KnowsProtocol)
            .ThenByDescending(t => t.IsNetherNet)
            .FirstOrDefault();

    private Task<List<PlayitTunnel>?> SharedTunnelsAsync(CancellationToken ct, bool fresh = false) =>
        PlayitTunnelCache.GetAsync(StartTunnelFetch, ct, fresh);

    private Task<List<PlayitTunnel>> StartTunnelFetch() => Task.Run(() =>
    {
        var app = PlayitKeys.App;
        return PlayitTunnelCache.WithInstalledAsync(PlayitInstalledAgent.ReadAsync, PlayitKeys.Known(), async key =>
        {
            // Each key answers for one agent only, so the key says whose tunnels these are.
            var owner = key == app ? TunnelOwner.App : TunnelOwner.Installed;
            var (tunnels, _, _) = await GetAgentTunnelsAsync(key, CancellationToken.None);
            return tunnels.Select(t => t with { Owner = owner }).ToList();
        });
    });

    /// <summary>
    /// What the agents other than the one of <paramref name="key"/> report; empty if there are none or
    /// they fail.
    /// </summary>
    private async Task<List<PlayitTunnel>> TunnelsOnOtherAgentsAsync(string key)
    {
        var others = PlayitKeys.Known().Where(k => k != key).ToList();
        try
        {
            return await PlayitTunnelCache.WithInstalledAsync(PlayitInstalledAgent.ReadAsync, others,
                async k => (await GetAgentTunnelsAsync(k)).Tunnels);
        }
        catch
        {
            return new List<PlayitTunnel>();
        }
    }

    /// <summary>
    /// The pair playit's API expects for an edition. Internal so it can be pinned by a test.
    /// </summary>
    internal static (string Type, string Port) Wire(TunnelEdition edition) => edition switch
    {
        TunnelEdition.Bedrock => (PlayitTunnel.NetherNetType, "udp"),
        _ => ("minecraft-java", "tcp")
    };

    /// <summary>
    /// Creates a tunnel for the server if one doesn't already exist for that port and edition.
    /// Returns true if it created one, false if it already existed. <paramref name="key"/> is the
    /// per-user agent secret key (preferred) or a legacy write key.
    /// </summary>
    public async Task<bool> EnsureMinecraftTunnelAsync(string key, string name, int localPort,
        TunnelEdition edition = TunnelEdition.Java, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new UserFacingException(Localizer.Get("Msg_MissingWriteKey"));

        var (tunnelType, portType) = Wire(edition);

        var (agentId, tunnels, pending) = await ReadRunDataAsync(key, ct);

        // Matched on protocol too: a crossplay server has two tunnels, and on a machine where the
        // Java and Bedrock local ports happened to coincide, matching on the port alone would see
        // the Java one and decide the Bedrock one already existed. Through Match like every other
        // lookup, so there is one answer to "is this the same tunnel" and not four of them.
        var udp = string.Equals(portType, "udp", StringComparison.OrdinalIgnoreCase);
        var ports = await TryGetPortsAsync(key, ct);
        if (Match(PlayitReplies.WithBlocked(tunnels, ports, agentId), localPort, udp) is not null)
            return false;

        // One that Playit has not allocated yet (the account is over its port limit, say) is not in
        // the list above; creating another one every time the server starts only adds to the queue.
        if (IsPending(pending, name, portType))
            return false;

        // The other agent's tunnels count too: one made there is the server's tunnel as much as one
        // made here, and the server card already looks at both. Not asking meant a second tunnel on
        // the same port every time the server started. If the other agent cannot be asked, creating
        // is still better than leaving the server without one.
        if (Match(await TunnelsOnOtherAgentsAsync(key), localPort, udp) is not null)
            return false;

        // Over the limit Playit still accepts the tunnel and never gives it an address.
        if ((udp ? ports?.Udp : ports?.Tcp) is { IsFull: true } full)
            throw new UserFacingException(PortLimitMessage(portType, full));

        var body = new JsonObject
        {
            ["name"] = name,
            ["tunnel_type"] = tunnelType,
            ["port_type"] = portType,
            ["port_count"] = 1,
            ["enabled"] = true,
            ["origin"] = new JsonObject
            {
                ["type"] = "agent",
                ["data"] = new JsonObject
                {
                    ["agent_id"] = agentId,
                    ["local_ip"] = "127.0.0.1",
                    ["local_port"] = localPort
                }
            }
        }.ToJsonString();

        await PlayitTransport.PostAsync("/tunnels/create", key, body, ct);
        PlayitTunnelCache.Invalidate(); // so the next address refresh sees the new tunnel right away
        return true;
    }

    /// <summary>What to say when the account has no room for one more port of this protocol.</summary>
    internal static string PortLimitMessage(string portType, PortUsage usage) =>
        Localizer.Format("Msg_PlayitPortLimitFmt", portType.ToUpperInvariant(),
            usage.Wanted, usage.Allowed);

    /// <summary>
    /// Deletes the tunnel with this local port <em>and</em> this protocol. True if one was deleted.
    /// <paramref name="key"/> is the per-user agent secret key (preferred) or a legacy write key.
    /// </summary>
    /// <remarks>
    /// The protocol is half the identity, the same as in <see cref="GetTunnelAsync"/> and
    /// <see cref="EnsureMinecraftTunnelAsync"/>: a crossplay server owns two tunnels, Java over TCP
    /// and Bedrock over UDP, and matching on the port alone deletes whichever the account happens to
    /// list first. Deleting a tunnel is not undoable, so this is the one place where guessing is
    /// least acceptable.
    /// </remarks>
    public async Task<bool> DeleteTunnelForPortAsync(string key, int localPort, bool udp,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new UserFacingException(Localizer.Get("Msg_MissingWriteKey"));

        var (tunnels, _, _) = await GetAgentTunnelsAsync(key, ct);
        var matches = TunnelsToDelete(tunnels, localPort, udp);
        if (matches.Count == 0) return false;

        foreach (var match in matches)
        {
            var body = new JsonObject { ["tunnel_id"] = match.Id }.ToJsonString();
            await PlayitTransport.PostAsync("/tunnels/delete", key, body, ct);
        }
        PlayitTunnelCache.Invalidate(); // so the next address refresh stops showing the deleted tunnel
        return true;
    }

    /// <summary>A server's tunnel on this port, and for Bedrock its old RakNet one as well.</summary>
    internal static List<PlayitTunnel> TunnelsToDelete(IReadOnlyList<PlayitTunnel> tunnels, int localPort,
        bool udp)
    {
        var found = new List<PlayitTunnel>();
        if (Match(tunnels, localPort, udp) is { } current) found.Add(current);
        if (udp && Match(tunnels, localPort, udp, legacy: true) is { } old) found.Add(old);
        return found.Where(t => !string.IsNullOrEmpty(t.Id)).ToList();
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Writable = new();

    /// <summary>
    /// Whether this key may change tunnels, found out without changing any: a rename of a tunnel id
    /// that does not exist. Null when Playit could not be asked.
    /// </summary>
    /// <remarks>
    /// A key that can write is told the tunnel does not exist; a read-only one is refused before
    /// Playit looks. Asked once per key and remembered — the answer does not change while the app runs.
    /// </remarks>
    public async Task<bool?> CanManageTunnelsAsync(string key, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        if (Writable.TryGetValue(key, out var known)) return known;

        try
        {
            await PlayitTransport.PostAsync("/tunnels/rename", key,
                RenameBody(Guid.NewGuid().ToString(), "probe"), ct);
            Writable[key] = true;                      // a success would be surprising; it still means yes
        }
        catch (PlayitApiException ex) when (ex.IsReadOnlyRefusal)
        {
            Writable[key] = false;
        }
        catch (PlayitApiException ex) when (ex.IsTunnelNotFound)
        {
            Writable[key] = true;                      // "TunnelNotFound": allowed, and nothing touched
        }
        catch
        {
            return null;                               // offline, or the key is not valid at all
        }
        return Writable[key];
    }

    /// <summary>The body of <c>/tunnels/rename</c>. Internal so a test can pin the field names.</summary>
    internal static string RenameBody(string tunnelId, string name) =>
        new JsonObject { ["tunnel_id"] = tunnelId, ["name"] = name }.ToJsonString();

    /// <summary>The body of <c>/tunnels/delete</c> when the tunnel is named by its id.</summary>
    internal static string DeleteBody(string tunnelId) =>
        new JsonObject { ["tunnel_id"] = tunnelId }.ToJsonString();

    /// <summary>
    /// Gives a tunnel a new name. The name is the only thing about a tunnel that is ours to change.
    /// </summary>
    /// <remarks>
    /// Named by id, not by port: a rename is harmless, but the id is what the account actually
    /// keys a tunnel on, and two tunnels can share a port (that is one of the things the tunnels
    /// screen exists to point out).
    /// </remarks>
    public async Task RenameTunnelAsync(string key, string tunnelId, string name,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new UserFacingException(Localizer.Get("Msg_MissingWriteKey"));
        if (string.IsNullOrWhiteSpace(tunnelId) || string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("A tunnel id and a name are both needed.");

        await PlayitTransport.PostAsync("/tunnels/rename", key, RenameBody(tunnelId, name.Trim()), ct);
        PlayitTunnelCache.Invalidate();
    }

    /// <summary>
    /// Deletes one specific tunnel. For duplicates, where "the tunnel on port 25565" is ambiguous and
    /// <see cref="DeleteTunnelForPortAsync"/> would remove whichever the account lists first.
    /// </summary>
    public async Task DeleteTunnelAsync(string key, string tunnelId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new UserFacingException(Localizer.Get("Msg_MissingWriteKey"));
        if (string.IsNullOrWhiteSpace(tunnelId))
            throw new ArgumentException("A tunnel id is needed.");

        await PlayitTransport.PostAsync("/tunnels/delete", key, DeleteBody(tunnelId), ct);
        PlayitTunnelCache.Invalidate();
    }

    /// <summary>Switches a tunnel on or off. It keeps its address either way.</summary>
    public async Task SetTunnelEnabledAsync(string key, string tunnelId, bool enabled,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new UserFacingException(Localizer.Get("Msg_MissingWriteKey"));
        if (string.IsNullOrWhiteSpace(tunnelId))
            throw new ArgumentException("A tunnel id is needed.");

        await PlayitTransport.PostAsync("/tunnels/enable", key, EnableBody(tunnelId, enabled), ct);
        PlayitTunnelCache.Invalidate();
    }

    /// <summary>
    /// Playit's messages as this key is told them, or null when it will not say. Only the newer run
    /// data carries them. Never a reason to fail: everything else works without them.
    /// </summary>
    public async Task<List<PlayitNotice>?> TryGetNoticesAsync(string key, CancellationToken ct = default)
    {
        try { return PlayitReplies.ParseNotices(await PlayitTransport.PostAsync("/v1/agents/rundata", key, "{}", ct)); }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>The body of <c>/tunnels/enable</c>. Internal so a test can pin it.</summary>
    internal static string EnableBody(string tunnelId, bool enabled) =>
        new JsonObject { ["tunnel_id"] = tunnelId, ["enabled"] = enabled }.ToJsonString();
}
