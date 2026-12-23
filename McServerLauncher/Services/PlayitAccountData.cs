namespace McServerLauncher.Services;

/// <summary>What one agent reports: its id, its tunnels and the ones still being allocated.</summary>
public record AgentRunData(string AgentId, List<PlayitTunnel> Tunnels, List<PendingTunnel> Pending)
{
    /// <summary>Playit's word for the state of the account as this agent sees it; "" when unsaid.</summary>
    public string AccountStatus { get; init; } = "";
}

/// <summary>How many public ports of one protocol the account has, uses and is asking for.</summary>
public record PortUsage(int Allowed, int Claimed, int Desired)
{
    /// <summary>The ports in use or asked for: what playit.gg shows against the limit.</summary>
    public int Wanted => Math.Max(Claimed, Desired);

    /// <summary>Whether one more port would not fit. An unknown limit (0) never counts as full.</summary>
    public bool IsFull => Allowed > 0 && Wanted >= Allowed;
}

/// <summary>
/// What <c>/tunnels/list</c> adds to the run data: the account's port limits, and the tunnels of
/// this agent that Playit is not serving, with its reason.
/// </summary>
public record AccountPorts(PortUsage Tcp, PortUsage Udp, List<PlayitTunnel> Blocked)
{
    /// <summary>The name of the agent behind each tunnel the list showed, by tunnel id.</summary>
    public Dictionary<string, string> AgentNames { get; init; } = new();

    /// <summary>
    /// Whether each tunnel of the list is switched on, by id. A tunnel switched off by hand stays
    /// allocated, with no reason, so this is what says it; the run data lags behind.
    /// </summary>
    public Dictionary<string, bool> Active { get; init; } = new();

    /// <summary>The expiry notices the list carried, by tunnel id.</summary>
    public Dictionary<string, ExpireNotice> Expiries { get; init; } = new();

    /// <summary>
    /// Every tunnel of the list, or null when the reply had none to read. It follows creations,
    /// deletions and new addresses sooner than the run data does.
    /// </summary>
    public List<PlayitTunnel>? Listed { get; init; }
}

/// <summary>A message Playit has for the account, with the page that settles it when it gave one.</summary>
public record PlayitNotice(string Message, string? Link);
