using System.Text.Json;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>
/// The language <c>playitd --ipc stdio</c> speaks: one JSON object per line, requests on its stdin
/// and answers and events on its stdout.
/// </summary>
/// <remarks>
/// <para>
/// Written from Playit's own definitions (<c>packages/playit-ipc/src/ipc.rs</c> and <c>model.rs</c>,
/// protocol version 3) and checked against the lines the 2.1.1 agent really writes. Every value is
/// read defensively: a line this version does not understand is ignored, never an exception, because
/// the agent is pinned but its protocol is Playit's to grow.
/// </para>
/// <para>
/// Only what the app reads is modelled. Log events are left out on purpose: the same lines arrive on
/// stderr, which is where the launcher's log already takes them from.
/// </para>
/// </remarks>
public static class PlayitAgentIpc
{
    /// <summary>The protocol version this app speaks. The agent refuses a request with any other.</summary>
    public const int Version = 3;

    /// <summary>One line from the agent that the app has a use for.</summary>
    public abstract record Message;

    /// <summary>The first line the agent writes, unprompted.</summary>
    public sealed record Hello(int IpcVersion) : Message;

    /// <summary>The answer to one request. <c>Type</c> is <c>error</c> when the agent refused it.</summary>
    public sealed record Response(long RequestId, string Type, JsonElement Data) : Message;

    /// <summary>The agent moved to another state, or repeated the one it is in (it does every 3 s).</summary>
    public sealed record LifecycleEvent(AgentLifecycle Lifecycle) : Message;

    /// <summary>The agent's process status changed.</summary>
    public sealed record StatusEvent(AgentStatus Status) : Message;

    /// <summary>Traffic counters, sent ten times a second while the agent runs.</summary>
    public sealed record TrafficEvent(AgentTraffic Traffic) : Message;

    /// <summary>The states <c>playitd</c> can be in, plus one for a state a newer agent adds.</summary>
    public enum AgentPhase { Unknown, Starting, Running, WaitingForSecret, InvalidSecret, OverLimit, Error, Stopping }

    /// <summary>What the agent says went wrong. <c>Code</c> is Playit's, in snake case.</summary>
    public sealed record AgentProblem(string Code, string Message, bool Retryable);

    /// <summary>The agent's state, with what it knows of the account once it runs.</summary>
    public sealed record AgentLifecycle(AgentPhase Phase, AgentProblem? Problem, AgentReport? Report);

    /// <summary>The process side of the agent: above all, whether it has read its key.</summary>
    public sealed record AgentStatus(AgentPhase Phase, bool HasSecret, AgentProblem? LastError, string Version);

    /// <summary>Bytes through the tunnels and connections open now. Pings count as connections too.</summary>
    public sealed record AgentTraffic(long BytesIn, long BytesOut, int ActiveTcp, int ActiveUdp);

    /// <summary>
    /// What a running agent knows, refreshed by it every 3 seconds without the app asking Playit.
    /// </summary>
    /// <param name="Version">The agent's version, such as <c>2.1.1</c>.</param>
    /// <param name="AgentId">Its id at Playit: the same one the API's run data gives.</param>
    /// <param name="AccountStatus">
    /// The agent's word for the account: <c>guest</c>, <c>email_not_verified</c>, <c>verified</c> or
    /// <c>unknown</c>. Not the same words as the API's account status (<c>agent-over-limit</c>…).
    /// </param>
    /// <param name="LoginLink">Where a guest account can be claimed; null for any other.</param>
    /// <param name="Tunnels">The tunnels it serves.</param>
    /// <param name="Pending">The tunnels Playit has not set up yet.</param>
    /// <param name="Notices">Playit's messages for the account, links checked as the API's are.</param>
    public sealed record AgentReport(string Version, string AgentId, string AccountStatus, string? LoginLink,
        IReadOnlyList<AgentTunnel> Tunnels, IReadOnlyList<AgentPendingTunnel> Pending,
        IReadOnlyList<PlayitNotice> Notices);

    /// <summary>One tunnel this agent serves.</summary>
    /// <param name="Id">Its id at Playit.</param>
    /// <param name="Address">The address players use.</param>
    /// <param name="Destination">Where it forwards to on this machine, such as <c>127.0.0.1:25565</c>.</param>
    /// <param name="Disabled">Playit is not serving it.</param>
    /// <param name="DisabledReason">Playit's word for why, such as <c>requires-premium</c>.</param>
    /// <param name="Certificate">For an HTTPS tunnel Playit secures, the phase of its certificate.</param>
    public sealed record AgentTunnel(string Id, string Address, string Destination, bool Disabled,
        string? DisabledReason, string? Certificate);

    /// <summary>A tunnel Playit has accepted and not set up yet, with what it says about it.</summary>
    public sealed record AgentPendingTunnel(string Id, string Status);

    /// <summary>The state the agent was in when the app subscribed, with its counters.</summary>
    public sealed record Snapshot(AgentStatus? Status, AgentLifecycle Lifecycle, AgentTraffic? Traffic);

    /// <summary>What the app makes of an agent state.</summary>
    /// <param name="State">The state to show; null to leave the one shown as it is.</param>
    /// <param name="Reason">Why, in the app's language, when there is something to say.</param>
    /// <param name="GiveUp">The agent cannot get out of this by itself: stop it.</param>
    public readonly record struct Verdict(AgentRunState? State, string? Reason, bool GiveUp);

    /// <summary>One line from the agent, or null when it is nothing the app uses or cannot be read.</summary>
    public static Message? Read(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var data = Child(root, "data");
            return Text(root, "message_kind") switch
            {
                "hello" => new Hello(Int(Child(data, "protocol"), "ipc_version")),
                "response" => ResponseOf(data),
                "event" => EventOf(Child(data, "event")),
                _ => null,
            };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>A request as the one line the agent expects. Nothing else may be written to its stdin.</summary>
    /// <remarks>
    /// A line it cannot parse makes the agent drop the connection, and in stdio mode that stops it.
    /// The request type is always one of this app's constants, never anything that came from outside.
    /// </remarks>
    /// <param name="requestId">Comes back in the answer.</param>
    /// <param name="type">What is asked.</param>
    /// <param name="version">The version the agent greeted with; the app's own agent speaks <see cref="Version"/>.</param>
    public static string Request(long requestId, string type, int version = Version) =>
        $$$"""{"ipc_version":{{{version}}},"request_id":{{{requestId}}},"request":{"type":"{{{type}}}"}}""";

    /// <summary>The state the agent was in when the app subscribed, or null when the answer has none.</summary>
    public static Snapshot? SnapshotOf(Response response)
    {
        if (response.Type != "subscribe") return null;
        var snapshot = Child(response.Data, "snapshot");
        if (snapshot.ValueKind != JsonValueKind.Object) return null;
        var status = Child(snapshot, "status");
        var stats = Child(snapshot, "stats");
        return new Snapshot(
            status.ValueKind == JsonValueKind.Object ? StatusOf(status) : null,
            LifecycleOf(Child(snapshot, "lifecycle")) ?? new AgentLifecycle(AgentPhase.Unknown, null, null),
            stats.ValueKind == JsonValueKind.Object ? TrafficOf(stats) : null);
    }

    /// <summary>Why the agent refused a request, or null when it did not.</summary>
    public static AgentProblem? ProblemOf(Response response) =>
        response.Type == "error" ? ProblemFrom(response.Data) : null;

    /// <summary>What the app shows for each state of the agent.</summary>
    /// <remarks>
    /// The agent used to count as running once its process had stayed up for three seconds. A key
    /// Playit no longer accepts does not make <c>playitd</c> exit: it waits, forever, for someone to type
    /// a new one in. So a dead agent was shown as active, and its tunnels as working.
    /// </remarks>
    public static Verdict Judge(AgentLifecycle lifecycle) => lifecycle.Phase switch
    {
        AgentPhase.Running => new Verdict(AgentRunState.Running, null, false),
        AgentPhase.Starting => new Verdict(AgentRunState.Starting, null, false),
        // It could not reach Playit and tries again on its own, waiting longer each time.
        AgentPhase.Error => new Verdict(AgentRunState.Starting, Localizer.Get("Pk_Agent_Retrying"), false),
        AgentPhase.WaitingForSecret or AgentPhase.InvalidSecret =>
            new Verdict(AgentRunState.Failed, Localizer.Get("Pk_Agent_KeyRejected"), true),
        // It asks again every so often, and runs as soon as the account has room for it.
        AgentPhase.OverLimit => new Verdict(AgentRunState.Failed, Localizer.Get("Pk_Agent_OverLimit"), false),
        _ => new Verdict(null, null, false),
    };

    /// <summary>
    /// Whether the agent has read its key file, so the file can go: it reads it once, at start.
    /// </summary>
    /// <remarks>
    /// <c>starting</c> alone does not tell: it is also what every agent says before it has looked.
    /// </remarks>
    public static bool KeyWasRead(AgentPhase phase, bool hasSecret) =>
        hasSecret || phase is AgentPhase.Running or AgentPhase.Error or AgentPhase.OverLimit
            or AgentPhase.InvalidSecret;

    private static Response? ResponseOf(JsonElement data)
    {
        var response = Child(data, "response");
        if (data.ValueKind != JsonValueKind.Object || Text(response, "type") is not { } type) return null;
        var id = Child(data, "request_id");
        if (id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out var requestId)) return null;
        return new Response(requestId, type, Child(response, "data").Clone());
    }

    private static Message? EventOf(JsonElement evt)
    {
        var data = Child(evt, "data");
        return Text(evt, "type") switch
        {
            "lifecycle" => LifecycleOf(data) is { } lifecycle ? new LifecycleEvent(lifecycle) : null,
            "status" when data.ValueKind == JsonValueKind.Object => new StatusEvent(StatusOf(data)),
            "stats" when data.ValueKind == JsonValueKind.Object => new TrafficEvent(TrafficOf(data)),
            _ => null,
        };
    }

    private static AgentLifecycle? LifecycleOf(JsonElement lifecycle)
    {
        if (Text(lifecycle, "state") is not { } state) return null;
        var phase = PhaseOf(state);
        var data = Child(lifecycle, "data");
        return new AgentLifecycle(phase,
            phase is AgentPhase.InvalidSecret or AgentPhase.OverLimit or AgentPhase.Error ? ProblemFrom(data) : null,
            phase == AgentPhase.Running && data.ValueKind == JsonValueKind.Object ? ReportOf(data) : null);
    }

    private static AgentPhase PhaseOf(string? state) => state switch
    {
        "starting" => AgentPhase.Starting,
        "running" => AgentPhase.Running,
        "waiting_for_secret" => AgentPhase.WaitingForSecret,
        "has_invalid_secret" => AgentPhase.InvalidSecret,
        "disabled_over_limit" => AgentPhase.OverLimit,
        "error" => AgentPhase.Error,
        "stopping" => AgentPhase.Stopping,
        _ => AgentPhase.Unknown,
    };

    private static AgentStatus StatusOf(JsonElement status) => new(
        PhaseOf(Text(status, "phase")),
        Child(status, "has_secret").ValueKind == JsonValueKind.True,
        ProblemFrom(Child(status, "last_error")),
        Text(status, "version") ?? "");

    private static AgentTraffic TrafficOf(JsonElement stats) =>
        new(Long(stats, "bytes_in"), Long(stats, "bytes_out"), Int(stats, "active_tcp"), Int(stats, "active_udp"));

    private static AgentProblem? ProblemFrom(JsonElement error) =>
        error.ValueKind == JsonValueKind.Object
            ? new AgentProblem(Text(error, "code") ?? "", Text(error, "message") ?? "",
                Child(error, "retryable").ValueKind == JsonValueKind.True)
            : null;

    private static AgentReport ReportOf(JsonElement state) => new(
        Text(state, "version") ?? "",
        Text(state, "agent_id") ?? "",
        Text(state, "account_status") ?? "",
        Text(state, "login_link"),
        Items(Child(state, "tunnels")).Select(t => new AgentTunnel(
            Text(t, "id") ?? "", Text(t, "display_address") ?? "", Text(t, "destination") ?? "",
            Child(t, "is_disabled").ValueKind == JsonValueKind.True, Text(t, "disabled_reason"),
            Text(Child(t, "certificate"), "phase"))).ToList(),
        Items(Child(state, "pending_tunnels"))
            .Select(p => new AgentPendingTunnel(Text(p, "id") ?? "", Text(p, "status_msg") ?? "")).ToList(),
        // The same reading as the notices the API gives, link check included: it opens a browser.
        PlayitReplies.ParseNotices(state));

    private static IEnumerable<JsonElement> Items(JsonElement array) =>
        array.ValueKind == JsonValueKind.Array
            ? array.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object)
            : [];

    private static JsonElement Child(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;

    private static string? Text(JsonElement e, string name) =>
        Child(e, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    private static int Int(JsonElement e, string name) =>
        Child(e, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt32(out var n) ? n : 0;

    private static long Long(JsonElement e, string name) =>
        Child(e, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out var n) ? n : 0;
}
