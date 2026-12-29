namespace McServerLauncher.Services;

/// <summary>One tunnel as the agent reports it.</summary>
/// <remarks>
/// <c>Proto</c> is "tcp" or "udp": a crossplay server has one of each, because Java is TCP and
/// Bedrock is UDP. <c>PublicPort</c> is the port players actually connect through, which is
/// never the local one — Bedrock clients have to be given it by hand, and Geyser needs it for
/// its <c>broadcast-port</c> setting.
/// </remarks>
public record PlayitTunnel(
    string Id, string Name, int LocalPort, string? AssignedDomain, string? CustomDomain,
    string Proto = "tcp", int PublicPort = 0, string AgentId = "", bool Disabled = false,
    TunnelOwner Owner = TunnelOwner.Unknown, string? Blocked = null, string AgentName = "",
    string Type = "")
{
    /// <summary>What Playit announced it will do to this tunnel, or null.</summary>
    public ExpireNotice? Expiry { get; init; }

    /// <summary>
    /// Told by the installed Playit's service, not read with a key: there is nothing to change it with.
    /// </summary>
    public bool FromService { get; init; }

    /// <summary>
    /// False for a tunnel the service told about: it gives the local port and not the protocol, so
    /// whether it is a server's Java tunnel or its Bedrock one depends on which of the two uses that port.
    /// </summary>
    public bool KnowsProtocol => Proto != UnknownProtocol;

    /// <summary>The <c>Proto</c> of a tunnel nobody gave one for.</summary>
    public const string UnknownProtocol = "";

    /// <summary>A tunnel for Bedrock 26.60 and later. Its token is never kept on this record.</summary>
    public bool IsNetherNet => Type is NetherNetType or "nethernet-with-signaling";

    /// <summary>
    /// The old RakNet Bedrock tunnel. Current clients cannot join through it, so it is never taken
    /// for a server's Bedrock tunnel, although it shares its port and protocol with the new one.
    /// </summary>
    public bool IsLegacyBedrock => Type == "minecraft-bedrock";

    /// <summary>True when Playit refuses to serve it. One still waiting for its address is not.</summary>
    public bool IsRefused => Blocked is not null && Blocked != PendingReason;

    public string? Address => string.IsNullOrEmpty(CustomDomain) ? AssignedDomain : CustomDomain;

    /// <summary>True for the Bedrock half of a crossplay server.</summary>
    public bool IsUdp => string.Equals(Proto, "udp", StringComparison.OrdinalIgnoreCase);

    /// <summary>The tunnel type the app creates for Bedrock.</summary>
    public const string NetherNetType = "nethernet";

    /// <summary>The port Bedrock players type with a NetherNet tunnel, whatever port the tunnel shows.</summary>
    public const int NetherNetPlayerPort = 19132;

    /// <summary>The reason given to a tunnel Playit has not allocated and has said nothing about.</summary>
    public const string PendingReason = "pending";
}

/// <summary>
/// The tunnels that could be read when there may be more: the installed Playit holds some and did not
/// answer. What is in it can be believed; what is missing cannot be taken for "there is none".
/// </summary>
public sealed class PartialTunnelList(IEnumerable<PlayitTunnel> tunnels) : List<PlayitTunnel>(tunnels);

/// <summary>Which of the two agents on this machine a tunnel belongs to.</summary>
public enum TunnelOwner
{
    Unknown,
    /// <summary>The agent the app runs itself (setup code).</summary>
    App,
    /// <summary>The Playit the user installed.</summary>
    Installed
}

/// <summary>Which edition a tunnel carries: they are different protocols, not a preference.</summary>
/// <remarks>
/// Java is TCP and Bedrock is UDP (NetherNet), so a crossplay server genuinely needs two tunnels — a TCP
/// tunnel carries no Bedrock traffic at all. The identifiers below are playit's own, taken from
/// their agent's source rather than guessed; a wrong one creates a tunnel that looks fine in
/// their dashboard and silently carries nothing.
/// </remarks>
public enum TunnelEdition
{
    Java,
    Bedrock
}

/// <summary>A tunnel Playit has accepted but not allocated yet. It has no local port to match on.</summary>
public record PendingTunnel(string Id, string Name, string Proto, bool Disabled);

/// <summary>Playit's announcement that it will switch a tunnel off and later remove it.</summary>
public record ExpireNotice(DateTimeOffset DisableAt, DateTimeOffset RemoveAt, string Reason);
