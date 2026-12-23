using System.Globalization;
using System.Text.Json;

namespace McServerLauncher.Services;

/// <summary>
/// What Playit's replies say: each method reads one of them and asks nothing. Internal so the tests
/// can pin them with the JSON Playit sends.
/// </summary>
internal static class PlayitReplies
{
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
                if (reason is null && status is "pending" or "disabled") reason = PlayitTunnel.PendingReason;
                if (reason is null && Child(t, "agent_over_limit").ValueKind == JsonValueKind.True)
                    reason = "over-port-limit";
                if (reason is null) continue;

                var origin = Child(Child(t, "origin"), "data");
                if (origin.ValueKind != JsonValueKind.Object) continue;
                // Waiting while the account asks for more than it has is not going to end by itself.
                var asking = string.Equals(Text(t, "port_type"), "udp", StringComparison.OrdinalIgnoreCase)
                    ? udp : tcp;
                if (reason == PlayitTunnel.PendingReason && asking.Allowed > 0 && asking.Desired > asking.Allowed)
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
}
