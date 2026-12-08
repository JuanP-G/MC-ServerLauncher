using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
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
///   (<see cref="PlayitPartnerService"/>), set app-wide via <see cref="SetAgentKey"/> and used as
///   <c>agent-key</c> for both reads AND writes.
/// - Fallback (legacy): the agent's secret_key from playit.toml (reads) and a user-pasted write
///   key (writes, sent as Api-Key/Agent-Key). Auth is resolved by trying the schemes in order, so a
///   caller doesn't need to know which kind of key it holds.
/// </summary>
public class PlayitApiService
{
    private const string BaseUrl = "https://api.playit.gg";
    private static readonly HttpClient Http = AppHttp.Create(TimeSpan.FromSeconds(20));

    // Auth schemes tried in order. The per-user agent secret key authenticates as "agent-key"; a
    // legacy account write key as "Api-Key" (with "Agent-Key" as a last resort). Only auth errors
    // fall through to the next scheme; any other API error propagates immediately.
    private static readonly string[] AuthSchemes = { "agent-key", "Api-Key", "Agent-Key" };

    // App-wide per-user agent secret key from the partner setup-code flow. When set, it is the
    // credential used for all Playit API calls (reads and writes), superseding playit.toml.
    private static string? AgentKey;

    /// <summary>
    /// Sets (or clears) the per-user agent secret key used for all Playit API auth. Called once at
    /// startup from settings and again after the setup-code flow mints a new key. Drops the shared
    /// tunnel cache so the next refresh uses the new credential.
    /// </summary>
    public static void SetAgentKey(string? agentSecretKey)
    {
        lock (SecretLock) { AgentKey = string.IsNullOrWhiteSpace(agentSecretKey) ? null : agentSecretKey; }
        InvalidateTunnelCache();
    }

    private static readonly string[] TomlPaths =
    {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "playit_gg",
            "playit.toml"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "playit_gg",
            "playit.toml"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "playit_gg",
            "playit.toml"),
    };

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
    }

    /// <summary>The tunnel type the app creates for Bedrock.</summary>
    public const string NetherNetType = "nethernet";

    /// <summary>The port Bedrock players type with a NetherNet tunnel, whatever port the tunnel shows.</summary>
    public const int NetherNetPlayerPort = 19132;

    /// <summary>
    /// The token Geyser needs for a NetherNet tunnel, or null. A secret: it goes into Geyser's config and
    /// nowhere else.
    /// </summary>
    public async Task<string?> TryGetNetherNetTokenAsync(string tunnelId, CancellationToken ct = default)
    {
        foreach (var key in KnownKeys())
        {
            try
            {
                var data = await PostWithAuthFallbackAsync("/tunnels/list", key, "{}", ct);
                if (ParseNetherNetToken(data, tunnelId) is { } token) return token;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // The other key may still answer.
            }
        }
        return null;
    }

    /// <summary>One tunnel's token in a <c>/tunnels/list</c> reply. Internal so a test can pin it.</summary>
    internal static string? ParseNetherNetToken(JsonElement data, string tunnelId)
    {
        if (!data.TryGetProperty("tunnels", out var tunnels) || tunnels.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var t in tunnels.EnumerateArray())
            if (t.TryGetProperty("id", out var id) && id.GetString() == tunnelId
                && t.TryGetProperty("nethernet_token", out var token) && token.ValueKind == JsonValueKind.String)
                return token.GetString() is { Length: > 0 } value ? value : null;

        return null;
    }

    /// <summary>Which of the two agents on this machine a tunnel belongs to.</summary>
    public enum TunnelOwner
    {
        Unknown,
        /// <summary>The agent the app runs itself (setup code).</summary>
        App,
        /// <summary>The Playit the user installed.</summary>
        Installed
    }

    /// <summary>A tunnel Playit has accepted but not allocated yet. It has no local port to match on.</summary>
    public record PendingTunnel(string Id, string Name, string Proto, bool Disabled);

    /// <summary>What one agent reports: its id, its tunnels and the ones still being allocated.</summary>
    public record AgentRunData(string AgentId, List<PlayitTunnel> Tunnels, List<PendingTunnel> Pending)
    {
        /// <summary>Playit's word for the state of the account as this agent sees it; "" when unsaid.</summary>
        public string AccountStatus { get; init; } = "";
    }

    /// <summary>Playit's announcement that it will switch a tunnel off and later remove it.</summary>
    public record ExpireNotice(DateTimeOffset DisableAt, DateTimeOffset RemoveAt, string Reason);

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

    /// <summary>The reason given to a tunnel Playit has not allocated and has said nothing about.</summary>
    public const string PendingReason = "pending";

    /// <summary>Reads the <c>data</c> of a <c>/tunnels/list</c> reply. Internal so a test can pin it.</summary>
    internal static AccountPorts ParsePorts(JsonElement data)
    {
        static PortUsage Usage(JsonElement data, string name) =>
            data.TryGetProperty(name, out var u) && u.ValueKind == JsonValueKind.Object
                ? new PortUsage(Number(u, "allowed"), Number(u, "claimed"), Number(u, "desired"))
                : new PortUsage(0, 0, 0);
        static int Number(JsonElement o, string name) =>
            o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)
                ? n : 0;
        static string? Text(JsonElement o, string name) =>
            o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v)
                && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        static JsonElement Child(JsonElement o, string name) =>
            o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) ? v : default;

        var tcp = Usage(data, "tcp_alloc");
        var udp = Usage(data, "udp_alloc");
        var blocked = new List<PlayitTunnel>();
        var names = new Dictionary<string, string>();
        var expiries = new Dictionary<string, ExpireNotice>();
        var active = new Dictionary<string, bool>();
        List<PlayitTunnel>? listed = null;
        if (data.TryGetProperty("tunnels", out var tunnels) && tunnels.ValueKind == JsonValueKind.Array)
        {
            listed = new List<PlayitTunnel>();
            foreach (var t in tunnels.EnumerateArray())
            {
                var agentName = Text(Child(Child(t, "origin"), "data"), "agent_name") ?? "";
                if (Text(t, "id") is { Length: > 0 } id && agentName.Length > 0) names[id] = agentName;

                if (Text(t, "id") is { Length: > 0 } switchedId
                    && Child(t, "active").ValueKind is JsonValueKind.True or JsonValueKind.False)
                    active[switchedId] = Child(t, "active").GetBoolean();

                var notice = Child(t, "expire_notice");
                if (Text(t, "id") is { Length: > 0 } expiringId
                    && DateTimeOffset.TryParse(Text(notice, "disable_at"), CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out var disableAt)
                    && DateTimeOffset.TryParse(Text(notice, "remove_at"), CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out var removeAt))
                    expiries[expiringId] = new ExpireNotice(disableAt, removeAt, Text(notice, "reason") ?? "");

                var alloc = Child(t, "alloc");
                var status = Text(alloc, "status");

                var from = Child(Child(t, "origin"), "data");
                if (Text(t, "id") is { Length: > 0 } listedId && from.ValueKind == JsonValueKind.Object)
                {
                    var given = Child(alloc, "data");
                    var served = status == "allocated" && given.ValueKind == JsonValueKind.Object;
                    listed.Add(new PlayitTunnel(
                        listedId, Text(t, "name") ?? "", Number(from, "local_port"),
                        served ? Text(given, "assigned_domain") : null, null, Text(t, "port_type") ?? "tcp",
                        served ? Number(given, "port_start") : 0, Text(from, "agent_id") ?? "",
                        AgentName: agentName, Type: Text(t, "tunnel_type") ?? ""));
                }
                var reason = Text(Child(alloc, "data"), "reason") ?? Text(t, "disabled_reason");
                if (reason is null && status is "pending" or "disabled") reason = PendingReason;
                if (reason is null && Child(t, "agent_over_limit").ValueKind == JsonValueKind.True)
                    reason = "over-port-limit";
                if (reason is null) continue;

                var origin = Child(Child(t, "origin"), "data");
                if (origin.ValueKind != JsonValueKind.Object) continue;
                // Waiting while the account asks for more than it has is not going to end by itself.
                var asking = string.Equals(Text(t, "port_type"), "udp", StringComparison.OrdinalIgnoreCase)
                    ? udp : tcp;
                if (reason == PendingReason && asking.Allowed > 0 && asking.Desired > asking.Allowed)
                    reason = "over-port-limit";

                blocked.Add(new PlayitTunnel(
                    Text(t, "id") ?? "", Text(t, "name") ?? "", Number(origin, "local_port"), null, null,
                    Text(t, "port_type") ?? "tcp", AgentId: Text(origin, "agent_id") ?? "", Blocked: reason, AgentName: agentName,
                    Type: Text(t, "tunnel_type") ?? ""));
            }
        }
        return new AccountPorts(tcp, udp, blocked)
        {
            Active = active,
            AgentNames = names,
            Expiries = expiries,
            Listed = listed,
        };
    }

    /// <summary>
    /// The run data's tunnels with what the list knows: why one is not being served, and the ones the
    /// run data leaves out altogether.
    /// </summary>
    internal static List<PlayitTunnel> WithBlocked(IReadOnlyList<PlayitTunnel> tunnels, AccountPorts? ports,
        string agentId = "")
    {
        var merged = tunnels.Select(t => ports is not null && ports.AgentNames.TryGetValue(t.Id, out var name)
            ? t with { AgentName = name } : t).ToList();
        if (ports?.Listed is { } listed)
            merged = Current(merged, listed, agentId);
        foreach (var blocked in ports?.Blocked ?? [])
        {
            var at = merged.FindIndex(t => t.Id == blocked.Id);
            if (at >= 0) merged[at] = merged[at] with { Blocked = blocked.Blocked };
            else merged.Add(blocked);
        }
        if (ports is not null)
            merged = merged.Select(t => t with
            {
                // The list is newer than the run data, so it decides both ways.
                Disabled = ports.Active.TryGetValue(t.Id, out var on) ? !on : t.Disabled,
                Expiry = ports.Expiries.GetValueOrDefault(t.Id),
            }).ToList();
        return merged;
    }

    /// <summary>
    /// The list decides which tunnels exist, their name and their address; the run data keeps what
    /// only it says (switched off, own domain). A tunnel deleted a moment ago is still in the run
    /// data, and one just created is not there yet.
    /// </summary>
    private static List<PlayitTunnel> Current(List<PlayitTunnel> running, List<PlayitTunnel> listed,
        string agentId)
    {
        var current = new List<PlayitTunnel>();
        foreach (var tunnel in running)
        {
            if (listed.FirstOrDefault(l => l.Id == tunnel.Id) is not { } now) continue;
            current.Add(tunnel with
            {
                Name = now.Name.Length > 0 ? now.Name : tunnel.Name,
                LocalPort = now.LocalPort > 0 ? now.LocalPort : tunnel.LocalPort,
                AssignedDomain = now.AssignedDomain ?? tunnel.AssignedDomain,
                PublicPort = now.PublicPort > 0 ? now.PublicPort : tunnel.PublicPort,
                Type = now.Type.Length > 0 ? now.Type : tunnel.Type,
            });
        }

        // Only this agent's: another one's tunnel would be put down to the wrong key.
        current.AddRange(listed.Where(l => running.All(t => t.Id != l.Id)
            && l.LocalPort > 0 && (agentId.Length == 0 || l.AgentId == agentId)));
        return current;
    }

    /// <summary>
    /// The account's port limits as this key sees them, or null when Playit will not say. Never a
    /// reason to fail: everything else works without it.
    /// </summary>
    public async Task<AccountPorts?> TryGetPortsAsync(string key, CancellationToken ct = default)
    {
        try { return ParsePorts(await PostWithAuthFallbackAsync("/tunnels/list", key, "{}", ct)); }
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
        return (WithBlocked(data.Tunnels, ports, data.AgentId), ports, data.AccountStatus);
    }

    // --- secret_key cache (EFI-1) ---
    // Every ServerViewModel used to re-read playit.toml from disk on each tunnel refresh; the key
    // almost never changes (only when the user re-installs the agent), so a short TTL removes the
    // repeated file I/O while still picking up a new install quickly.
    private static readonly object SecretLock = new();
    private static string? CachedSecret;
    private static DateTime SecretReadAtUtc = DateTime.MinValue;
    private static readonly TimeSpan SecretTtl = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Reads the (read-only) secret_key from playit.toml (cached ~30 s). Null if not found.
    /// </summary>
    public string? ReadSecretKey()
    {
        lock (SecretLock)
        {
            if (DateTime.UtcNow - SecretReadAtUtc < SecretTtl)
                return CachedSecret;
        }

        var value = ReadSecretKeyUncached();
        lock (SecretLock)
        {
            CachedSecret = value;
            SecretReadAtUtc = DateTime.UtcNow;
        }
        return value;
    }

    private static string? ReadSecretKeyUncached()
    {
        foreach (var path in TomlPaths)
        {
            try
            {
                if (!File.Exists(path)) continue;
                foreach (var line in File.ReadAllLines(path))
                {
                    var t = line.Trim();
                    if (!t.StartsWith("secret_key", StringComparison.OrdinalIgnoreCase)) continue;
                    var idx = t.IndexOf('=');
                    if (idx > 0) return t[(idx + 1)..].Trim().Trim('"');
                }
            }
            catch { /* try the next path */ }
        }
        return null;
    }

    private async Task<JsonElement> PostAsync(string path, string authValue, string body,
        CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, BaseUrl + path);
        req.Headers.TryAddWithoutValidation("Authorization", authValue);
        req.Content = new StringContent(body, Encoding.UTF8, "application/json");

        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        var json = await AppHttp.ReadCappedStringAsync(resp.Content, AppHttp.MaxApiBytes, ct);

        if (ErrorFrom(json) is { } error) throw error;

        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("data").Clone();
    }

    /// <summary>The error a reply stands for, or null when it is a success.</summary>
    /// <remarks>
    /// Playit fails in two shapes. An <c>"error"</c> carries an object, <c>{"type":"auth","message":…}</c>.
    /// A <c>"fail"</c> carries the endpoint's own error as a bare string — <c>"TunnelNotFound"</c>,
    /// <c>"NameTooLong"</c>. Only the first was handled: asking a string for its properties threw, and
    /// the person saw a .NET message about JSON element types instead of what Playit said.
    /// </remarks>
    internal static PlayitApiException? ErrorFrom(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var status = root.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String
            ? s.GetString() : null;
        if (status == "success") return null;

        string? type = status, msg = json;
        if (root.TryGetProperty("data", out var d))
        {
            switch (d.ValueKind)
            {
                case JsonValueKind.Object:
                    type = d.TryGetProperty("type", out var ty) && ty.ValueKind == JsonValueKind.String
                        ? ty.GetString() : status;
                    msg = d.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
                        ? m.GetString() ?? d.ToString()
                        : d.ToString();
                    break;
                case JsonValueKind.String:
                    msg = d.GetString() ?? json;
                    break;
                default:
                    msg = d.ToString();
                    break;
            }
        }
        return new PlayitApiException(type, $"Playit API: {msg}");
    }

    /// <summary>
    /// POSTs trying each auth scheme in <see cref="AuthSchemes"/> until one is not rejected for auth
    /// reasons. Works for both the agent secret key (agent-key) and a legacy write key (Api-Key).
    /// </summary>
    private async Task<JsonElement> PostWithAuthFallbackAsync(string path, string key, string body,
        CancellationToken ct)
    {
        PlayitApiException? firstAuthError = null;
        foreach (var scheme in AuthSchemes)
        {
            // A read-only refusal means the key was understood and is simply not allowed to change
            // anything: presenting it another way cannot help. Every other refusal tries the next.
            try { return await PostAsync(path, $"{scheme} {key}", body, ct); }
            catch (PlayitApiException ex) when (ex.IsAuthError
                && !ex.IsReadOnlyRefusal)
            { firstAuthError ??= ex; }
        }
        // The first refusal, not the last: the later schemes are fallbacks for other kinds of key, and
        // what they say ("InvalidHeader") is about how the key was sent, not about the key.
        throw firstAuthError ?? new PlayitApiException("auth", Localizer.Get("Msg_PlayitAuthFail"));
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
        ParseRunData(await PostWithAuthFallbackAsync("/agents/rundata", key, "", ct));

    /// <summary>
    /// Reads the <c>data</c> of an <c>/agents/rundata</c> reply, following the structures in Playit's
    /// agent source (<c>AgentRunData</c>). Internal so it can be pinned by a test.
    /// </summary>
    internal static AgentRunData ParseRunData(JsonElement data)
    {
        var agentId = data.TryGetProperty("agent_id", out var a) ? a.GetString() ?? "" : "";

        var list = new List<PlayitTunnel>();
        if (data.TryGetProperty("tunnels", out var tunnels) && tunnels.ValueKind == JsonValueKind.Array)
        {
            foreach (var t in tunnels.EnumerateArray())
            {
                var id = t.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
                var name = t.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var localPort = t.TryGetProperty("local_port", out var lp) && lp.TryGetInt32(out var p) ? p
                    : 0;
                var assigned = t.TryGetProperty("assigned_domain", out var ad) ? ad.GetString() : null;
                var custom = t.TryGetProperty("custom_domain", out var cd) ? cd.GetString() : null;
                var proto = t.TryGetProperty("proto", out var pr) ? pr.GetString() ?? "tcp" : "tcp";

                // "port" is a range; a Minecraft tunnel is one port, so its start is the one.
                var publicPort = 0;
                if (t.TryGetProperty("port", out var range) && range.ValueKind == JsonValueKind.Object &&
                    range.TryGetProperty("from", out var from) && from.TryGetInt32(out var fp))
                    publicPort = fp;

                // "disabled" is absent or null for a working tunnel, and says who switched it off otherwise.
                var disabled = t.TryGetProperty("disabled", out var off)
                    && off.ValueKind is not (JsonValueKind.Null or JsonValueKind.False);

                var type = t.TryGetProperty("tunnel_type", out var tt) && tt.ValueKind == JsonValueKind.String
                    ? tt.GetString() ?? "" : "";

                list.Add(new PlayitTunnel(id, name, localPort, assigned, custom, proto, publicPort,
                    agentId, disabled, Type: type));
            }
        }

        var pending = new List<PendingTunnel>();
        if (data.TryGetProperty("pending", out var waiting) && waiting.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in waiting.EnumerateArray())
            {
                pending.Add(new PendingTunnel(
                    p.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "",
                    p.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                    p.TryGetProperty("proto", out var pr) ? pr.GetString() ?? "tcp" : "tcp",
                    p.TryGetProperty("is_disabled", out var off) && off.ValueKind == JsonValueKind.True));
            }
        }
        var status = data.TryGetProperty("account_status", out var st) && st.ValueKind == JsonValueKind.String
            ? st.GetString() ?? "" : "";
        return new AgentRunData(agentId, list, pending) { AccountStatus = status };
    }

    /// <summary>
    /// Whether a tunnel with this name and protocol is still being allocated. A pending tunnel has no
    /// local port yet, so the name the app would give it is all there is to recognise it by.
    /// </summary>
    internal static bool IsPending(IEnumerable<PendingTunnel> pending, string name, string portType) =>
        pending.Any(p => string.Equals(p.Name, name, StringComparison.Ordinal)
            && string.Equals(p.Proto, portType, StringComparison.OrdinalIgnoreCase));

    // --- Shared tunnel-list cache (EFI-1) ---
    // Every ServerViewModel refreshes its tunnel address every ~30 s; with N servers that used to
    // mean N identical HTTP calls to api.playit.gg returning the same data. One shared, throttled
    // fetch serves them all: the first caller inside the TTL window pays the request, the rest
    // await the same task and just filter by their port.
    private static readonly object TunnelCacheLock = new();
    private static Task<List<PlayitTunnel>>? TunnelFetch;
    private static DateTime TunnelFetchAtUtc = DateTime.MinValue;
    internal static readonly TimeSpan TunnelCacheTtl = TimeSpan.FromSeconds(25);

    /// <summary>
    /// The account's tunnels from the shared cache, or null when the account could not be asked.
    /// An empty list is an answer: "there are none". <paramref name="fresh"/> skips the cache.
    /// </summary>
    public Task<List<PlayitTunnel>?> TryGetTunnelsAsync(bool fresh = false, CancellationToken ct = default) =>
        GetTunnelsSharedAsync(ct, fresh);

    /// <summary>
    /// Whether a caller has to ask the API, or can be served the list the last one fetched.
    /// </summary>
    /// <remarks>
    /// Pulled out of <see cref="GetTunnelsSharedAsync"/> so the arithmetic can be tested against
    /// the retry delays the app actually uses: with a 25-second window and a burst at +2, +5, +10,
    /// +18 and +31 seconds, three of those five attempts used to be answered out of the cache — and
    /// what the cache was holding was the empty list the first attempt got back, before playit had
    /// published anything. That is why an address the API had been serving for twenty seconds could
    /// still be missing from the panel.
    /// </remarks>
    /// <param name="fresh">The caller wants the API asked whatever the window says.</param>
    /// <param name="lastFetchUtc">When the cached list was fetched. <c>MinValue</c> if never.</param>
    /// <param name="nowUtc">Now, passed in so the arithmetic can be tested without waiting.</param>
    internal static bool ShouldFetchTunnels(bool fresh, DateTime lastFetchUtc, DateTime nowUtc) =>
        fresh || nowUtc - lastFetchUtc >= TunnelCacheTtl;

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
    /// <param name="fresh">Skips the shared cache. See <see cref="GetTunnelsSharedAsync"/>.</param>
    /// <param name="ct">Cancels the wait, not the shared fetch itself.</param>
    public async Task<PlayitTunnel?> GetTunnelAsync(
        int localPort, bool udp, bool fresh = false, CancellationToken ct = default)
    {
        var tunnels = await GetTunnelsSharedAsync(ct, fresh);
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
        var tunnels = await GetTunnelsSharedAsync(ct);
        return tunnels?.Where(t => t.IsUdp).Select(t => t.LocalPort).ToHashSet();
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
    /// lets both sit on the same local port.
    /// </remarks>
    internal static PlayitTunnel? Match(IEnumerable<PlayitTunnel> tunnels, int localPort, bool udp,
        bool legacy = false) =>
        tunnels.Where(t => t.LocalPort == localPort && t.IsUdp == udp && t.IsLegacyBedrock == legacy)
            .OrderByDescending(t => t.IsNetherNet)
            .FirstOrDefault();

    private Task<List<PlayitTunnel>> StartTunnelFetch() => Task.Run(() =>
    {
        string? app;
        lock (SecretLock) { app = AgentKey; }
        return FetchFromEveryKeyAsync(KnownKeys(), async key =>
        {
            // Each key answers for one agent only, so the key says whose tunnels these are.
            var owner = key == app ? TunnelOwner.App : TunnelOwner.Installed;
            var (tunnels, _, _) = await GetAgentTunnelsAsync(key, CancellationToken.None);
            return tunnels.Select(t => t with { Owner = owner }).ToList();
        });
    });

    /// <summary>
    /// Every key this machine can read the account with: the app's own agent and the one the user
    /// installed, without repeats.
    /// </summary>
    /// <remarks>
    /// <c>/agents/rundata</c> answers for one agent only, so a tunnel made on the other agent is not
    /// in it. The tunnels screen has always asked both; the server cards and the tunnel creation asked
    /// only one (the app's agent when it is connected), so a server whose tunnel sat on the other
    /// agent showed "no tunnel" and had a second one made for it on every start.
    /// </remarks>
    private IReadOnlyList<string> KnownKeys()
    {
        string? app;
        lock (SecretLock) { app = AgentKey; }
        return DistinctKeys(app, ReadSecretKey());
    }

    /// <summary>The keys that are not blank, each once, in the order given.</summary>
    internal static IReadOnlyList<string> DistinctKeys(params string?[] keys) =>
        keys.Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k!).Distinct().ToList();

    /// <summary>
    /// Asks the account for its tunnels through every key and puts the answers together, or fails
    /// if there is nothing to ask with or an answer is missing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Fails rather than answering with an empty list, and that difference is the point. Without a
    /// key this used to return no tunnels — which the shared fetch passed on as "the account has
    /// none" — and <see cref="GetUdpTunnelPortsAsync"/> promises precisely that those two are never
    /// confused: picking a Bedrock port on the belief that the account holds no UDP tunnels is how
    /// a new server silently adopts an existing one. A failure here reaches the callers as null,
    /// which is what "could not ask" is supposed to look like.
    /// </para>
    /// <para>
    /// The same goes for a key that cannot be reached: a list put together from some of the agents
    /// would say "no tunnel" about one that lives on the rest. The one exception is a key Playit
    /// refuses (an agent the user removed, a stale <c>playit.toml</c>): it cannot be holding anything
    /// this app could read, so it is left out as long as another key answered.
    /// </para>
    /// </remarks>
    internal static async Task<List<PlayitTunnel>> FetchFromEveryKeyAsync(
        IReadOnlyList<string> keys, Func<string, Task<List<PlayitTunnel>>> fetch)
    {
        if (keys.Count == 0)
            throw new InvalidOperationException("No playit key to ask the account with.");

        var answers = await Task.WhenAll(keys.Select(async key =>
        {
            try { return (Tunnels: (List<PlayitTunnel>?)await fetch(key), Refused: (Exception?)null); }
            catch (PlayitApiException ex) when (ex.IsAuthError) { return (null, ex); }
        }));

        if (answers.All(a => a.Tunnels is null))
            throw answers[0].Refused!;

        var merged = new List<PlayitTunnel>();
        foreach (var tunnel in answers.Where(a => a.Tunnels is not null).SelectMany(a => a.Tunnels!))
            if (string.IsNullOrEmpty(tunnel.Id) || merged.All(t => t.Id != tunnel.Id))
                merged.Add(tunnel);
        return merged;
    }

    /// <param name="ct">Cancels this caller's wait; the shared fetch outlives it.</param>
    /// <param name="fresh">
    /// Asks the API even inside the cache window. For the handful of lookups that follow the user
    /// creating a tunnel: the cache exists so that N servers polling every 30 seconds do not make N
    /// identical calls, and five calls behind one click is not the traffic it was written to
    /// prevent. Without this the retries were mostly answered by the empty list the first one
    /// cached, so the burst was a burst in name only.
    /// </param>
    private async Task<List<PlayitTunnel>?> GetTunnelsSharedAsync(CancellationToken ct, bool fresh = false)
    {
        Task<List<PlayitTunnel>> fetch;
        lock (TunnelCacheLock)
        {
            // A failed fetch also stays cached until the TTL expires: no point hammering the API
            // when it's down; the next window retries naturally.
            if (TunnelFetch is null ||
                ShouldFetchTunnels(fresh, TunnelFetchAtUtc, DateTime.UtcNow))
            {
                TunnelFetchAtUtc = DateTime.UtcNow;
                TunnelFetch = StartTunnelFetch(); // detached from any single caller's ct
            }
            fetch = TunnelFetch;
        }

        try { return await fetch.WaitAsync(ct); }
        catch { return null; }
    }

    /// <summary>What the keys other than <paramref name="key"/> report; empty if there are none or they fail.</summary>
    private async Task<List<PlayitTunnel>> TunnelsOnOtherAgentsAsync(string key)
    {
        var others = KnownKeys().Where(k => k != key).ToList();
        if (others.Count == 0) return new List<PlayitTunnel>();
        try
        {
            return await FetchFromEveryKeyAsync(others, async k => (await GetAgentTunnelsAsync(k)).Tunnels);
        }
        catch
        {
            return new List<PlayitTunnel>();
        }
    }

    /// <summary>Drops the shared tunnel cache (called after creating/deleting a tunnel).</summary>
    internal static void InvalidateTunnelCache()
    {
        lock (TunnelCacheLock)
        {
            TunnelFetch = null;
            TunnelFetchAtUtc = DateTime.MinValue;
        }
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

    /// <summary>
    /// The pair playit's API expects for an edition. Internal so it can be pinned by a test.
    /// </summary>
    internal static (string Type, string Port) Wire(TunnelEdition edition) => edition switch
    {
        TunnelEdition.Bedrock => (NetherNetType, "udp"),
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
        if (Match(WithBlocked(tunnels, ports, agentId), localPort, udp) is not null)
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

        await PostWithAuthFallbackAsync("/tunnels/create", key, body, ct);
        InvalidateTunnelCache(); // so the next address refresh sees the new tunnel right away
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
            await PostWithAuthFallbackAsync("/tunnels/delete", key, body, ct);
        }
        InvalidateTunnelCache(); // so the next address refresh stops showing the deleted tunnel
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
            await PostWithAuthFallbackAsync("/tunnels/rename", key,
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

        await PostWithAuthFallbackAsync("/tunnels/rename", key, RenameBody(tunnelId, name.Trim()), ct);
        InvalidateTunnelCache();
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

        await PostWithAuthFallbackAsync("/tunnels/delete", key, DeleteBody(tunnelId), ct);
        InvalidateTunnelCache();
    }

    /// <summary>Switches a tunnel on or off. It keeps its address either way.</summary>
    public async Task SetTunnelEnabledAsync(string key, string tunnelId, bool enabled,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new UserFacingException(Localizer.Get("Msg_MissingWriteKey"));
        if (string.IsNullOrWhiteSpace(tunnelId))
            throw new ArgumentException("A tunnel id is needed.");

        await PostWithAuthFallbackAsync("/tunnels/enable", key, EnableBody(tunnelId, enabled), ct);
        InvalidateTunnelCache();
    }

    /// <summary>A message Playit has for the account, with the page that settles it when it gave one.</summary>
    public record PlayitNotice(string Message, string? Link);

    /// <summary>
    /// Playit's messages as this key is told them, or null when it will not say. Only the newer run
    /// data carries them. Never a reason to fail: everything else works without them.
    /// </summary>
    public async Task<List<PlayitNotice>?> TryGetNoticesAsync(string key, CancellationToken ct = default)
    {
        try { return ParseNotices(await PostWithAuthFallbackAsync("/v1/agents/rundata", key, "{}", ct)); }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>Reads the notices of a <c>/v1/agents/rundata</c> reply. Internal so a test can pin it.</summary>
    internal static List<PlayitNotice> ParseNotices(JsonElement data)
    {
        const int longest = 500;
        var notices = new List<PlayitNotice>();
        if (!data.TryGetProperty("notices", out var list) || list.ValueKind != JsonValueKind.Array)
            return notices;

        foreach (var n in list.EnumerateArray())
        {
            if (n.ValueKind != JsonValueKind.Object
                || !n.TryGetProperty("message", out var m) || m.ValueKind != JsonValueKind.String)
                continue;
            var message = m.GetString()!.Trim();
            if (message.Length == 0) continue;
            if (message.Length > longest) message = message[..longest] + "…";
            var link = n.TryGetProperty("resolve_link", out var l) && l.ValueKind == JsonValueKind.String
                ? PlayitLink(l.GetString()) : null;
            notices.Add(new PlayitNotice(message, link));
        }
        return notices;
    }

    /// <summary>
    /// The link when it is a page of Playit's, else null: it comes from a server and ends up opening a
    /// browser, so nothing else is followed.
    /// </summary>
    internal static string? PlayitLink(string? link) =>
        Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            && uri.UserInfo.Length == 0
            && (uri.Host == "playit.gg" || uri.Host.EndsWith(".playit.gg", StringComparison.Ordinal))
            ? uri.AbsoluteUri : null;

    /// <summary>The body of <c>/tunnels/enable</c>. Internal so a test can pin it.</summary>
    internal static string EnableBody(string tunnelId, bool enabled) =>
        new JsonObject { ["tunnel_id"] = tunnelId, ["enabled"] = enabled }.ToJsonString();
}
