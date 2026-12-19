using McServerLauncher.Localization;
using McServerLauncher.Services;
using static McServerLauncher.Services.PlayitAgentIpc;

namespace McServerLauncher.Tests;

/// <summary>
/// What the app understands of the lines <c>playitd --ipc stdio</c> writes, and what it makes of each
/// state the agent can be in.
/// </summary>
/// <remarks>
/// The lines marked "captured" were written by the real <c>playitd</c> 2.1.1, run with no key and
/// with a key file that is not a key. A running agent needs a real account, so its line is built from
/// Playit's own model (<c>packages/playit-ipc/src/model.rs</c>) instead.
/// </remarks>
public class PlayitAgentIpcTests
{
    // Captured.
    private const string HelloLine =
        """{"message_kind":"hello","data":{"protocol":{"ipc_version":3,"capabilities":["structured_responses","stream_events","lifecycle_state","rich_status","secret_provisioning"]}}}""";

    // Captured.
    private const string SubscribeLine =
        """{"message_kind":"response","data":{"ipc_version":3,"request_id":1,"response":{"type":"subscribe","data":{"protocol":{"ipc_version":3,"capabilities":["structured_responses","stream_events","lifecycle_state","rich_status","secret_provisioning"]},"snapshot":{"status":{"phase":"waiting_for_secret","pid":10936,"uptime_secs":0,"version":"2.1.1","socket_path":"stdio","secret_path":"a/s","has_secret":false,"protocol":{"ipc_version":3,"capabilities":["structured_responses","stream_events","lifecycle_state","rich_status","secret_provisioning"]},"last_error":null},"lifecycle":{"state":"waiting_for_secret"},"stats":{"bytes_in":0,"bytes_out":0,"active_tcp":0,"active_udp":0}}}}}}""";

    // Captured: a key file that is not a key.
    private const string InvalidSecretLine =
        """{"message_kind":"event","data":{"ipc_version":3,"event":{"type":"lifecycle","data":{"state":"has_invalid_secret","data":{"code":"invalid_secret","message":"Invalid secret file at b/s. Remove or replace it with a valid secret.","retryable":true,"details":null}}}}}""";

    // Captured: a well-formed key Playit does not know, after it said so.
    private const string RejectedStatusLine =
        """{"message_kind":"event","data":{"ipc_version":3,"event":{"type":"status","data":{"phase":"waiting_for_secret","pid":35648,"uptime_secs":0,"version":"2.1.1","socket_path":"stdio","secret_path":"c/s","has_secret":false,"protocol":{"ipc_version":3,"capabilities":["structured_responses","stream_events","lifecycle_state","rich_status","secret_provisioning"]},"last_error":{"code":"invalid_secret","message":"The configured playit secret is no longer valid. Run `playit setup` to provision a new secret.","retryable":true,"details":null}}}}}""";

    // Captured: a key read from its file, before Playit has answered.
    private const string StartingStatusLine =
        """{"message_kind":"event","data":{"ipc_version":3,"event":{"type":"status","data":{"phase":"starting","pid":35648,"uptime_secs":0,"version":"2.1.1","socket_path":"stdio","secret_path":"c/s","has_secret":true,"protocol":{"ipc_version":3,"capabilities":["structured_responses","stream_events","lifecycle_state","rich_status","secret_provisioning"]},"last_error":null}}}}""";

    // Captured.
    private const string UnknownRequestLine =
        """{"message_kind":"response","data":{"ipc_version":3,"request_id":3,"response":{"type":"error","data":{"code":"invalid_request_type","message":"unknown IPC request type: bogus_request","retryable":false,"details":{"request_type":"bogus_request"}}}}}""";

    // Captured.
    private const string LogLine =
        """{"message_kind":"event","data":{"ipc_version":3,"event":{"type":"log","data":{"level":"info","target":"playitd::daemon","message":"Waiting for frontend secret provisioning over IPC, secret_path=a/s","timestamp":1797705286846}}}}""";

    // Built from model.rs: AgentLifecycle::Running(AgentState).
    private const string RunningLine =
        """{"message_kind":"event","data":{"ipc_version":3,"event":{"type":"lifecycle","data":{"state":"running","data":{"version":"2.1.1","tunnels":[{"id":"7c1e2a40-0f6b-4d2e-9a61-3b5f8e2d1c01","display_address":"mc.example.gl.joinmc.link","destination":"127.0.0.1:25565","is_disabled":false,"disabled_reason":null},{"id":"0b8e7f1a-2c3d-4e5f-8a9b-0c1d2e3f4a5b","display_address":"site.example.com","destination":"127.0.0.1:8100","is_disabled":true,"disabled_reason":"requires-premium","certificate":{"phase":"failed","message":"unreachable","retry_at":5}}],"pending_tunnels":[{"id":"1a2b3c4d-0000-0000-0000-000000000000","status_msg":"waiting for a port"}],"notices":[{"priority":"high","message":"Your email is not verified.","resolve_link":"https://playit.gg/account/settings"},{"priority":"low","message":"Not ours.","resolve_link":"https://example.com/x"}],"account_status":"email_not_verified","agent_id":"e5c1d3a2-1111-2222-3333-444455556666","login_link":null,"start_time":1797705286846}}}}}""";

    // Built from model.rs: ServiceUpdate::Stats(ConnectionStats).
    private const string StatsLine =
        """{"message_kind":"event","data":{"ipc_version":3,"event":{"type":"stats","data":{"bytes_in":1200,"bytes_out":3400,"active_tcp":2,"active_udp":1}}}}""";

    [Fact]
    public void TheHelloSaysWhichProtocolTheAgentSpeaks()
    {
        var hello = Assert.IsType<Hello>(Read(HelloLine));
        Assert.Equal(3, hello.IpcVersion);
    }

    [Fact]
    public void TheAnswerToSubscribeCarriesTheStateTheAgentIsIn()
    {
        var response = Assert.IsType<Response>(Read(SubscribeLine));
        Assert.Equal(1L, response.RequestId);
        Assert.Equal("subscribe", response.Type);

        var snapshot = SnapshotOf(response);
        Assert.NotNull(snapshot);
        Assert.Equal(AgentPhase.WaitingForSecret, snapshot.Lifecycle.Phase);
        Assert.False(snapshot.Status!.HasSecret);
        Assert.Equal(new AgentTraffic(0, 0, 0, 0), snapshot.Traffic);
    }

    [Fact]
    public void AKeyFileThatIsNotAKeyIsReadAsSuch()
    {
        var lifecycle = Assert.IsType<LifecycleEvent>(Read(InvalidSecretLine)).Lifecycle;
        Assert.Equal(AgentPhase.InvalidSecret, lifecycle.Phase);
        Assert.Equal("invalid_secret", lifecycle.Problem!.Code);
    }

    [Fact]
    public void TheStatusSaysWhetherTheKeyWasRead()
    {
        Assert.True(Assert.IsType<StatusEvent>(Read(StartingStatusLine)).Status.HasSecret);

        var rejected = Assert.IsType<StatusEvent>(Read(RejectedStatusLine)).Status;
        Assert.False(rejected.HasSecret);
        Assert.Equal("invalid_secret", rejected.LastError!.Code);
    }

    [Fact]
    public void ARunningAgentReportsItsTunnelsAndNotices()
    {
        var lifecycle = Assert.IsType<LifecycleEvent>(Read(RunningLine)).Lifecycle;
        Assert.Equal(AgentPhase.Running, lifecycle.Phase);

        var report = lifecycle.Report!;
        Assert.Equal("e5c1d3a2-1111-2222-3333-444455556666", report.AgentId);
        Assert.Equal("email_not_verified", report.AccountStatus);
        Assert.Equal(2, report.Tunnels.Count);
        Assert.Equal("mc.example.gl.joinmc.link", report.Tunnels[0].Address);
        Assert.Equal("127.0.0.1:25565", report.Tunnels[0].Destination);
        Assert.True(report.Tunnels[1].Disabled);
        Assert.Equal("requires-premium", report.Tunnels[1].DisabledReason);
        Assert.Equal("failed", report.Tunnels[1].Certificate);
        Assert.Equal("waiting for a port", Assert.Single(report.Pending).Status);
    }

    [Fact]
    public void ANoticeKeepsItsLinkOnlyWhenItIsPlayits()
    {
        var notices = Assert.IsType<LifecycleEvent>(Read(RunningLine)).Lifecycle.Report!.Notices;

        Assert.Equal(new PlayitApiService.PlayitNotice("Your email is not verified.",
            "https://playit.gg/account/settings"), notices[0]);
        Assert.Null(notices[1].Link);
    }

    [Fact]
    public void TrafficIsReadAsItIs()
    {
        Assert.Equal(new AgentTraffic(1200, 3400, 2, 1), Assert.IsType<TrafficEvent>(Read(StatsLine)).Traffic);
    }

    [Fact]
    public void AnErrorAnswerIsAResponseOfTypeError()
    {
        var response = Assert.IsType<Response>(Read(UnknownRequestLine));
        Assert.Equal(3L, response.RequestId);
        Assert.Equal("error", response.Type);
        Assert.Equal("invalid_request_type", ProblemOf(response)!.Code);
    }

    [Theory]
    [InlineData(LogLine)]                                                    // the log goes to stderr too
    [InlineData("""{"message_kind":"event","data":{"ipc_version":3,"event":{"type":"brand_new","data":1}}}""")]
    [InlineData("""{"message_kind":"brand_new","data":{}}""")]
    [InlineData("not json at all")]
    [InlineData("")]
    [InlineData("[1,2,3]")]
    [InlineData("""{"message_kind":"event","data":{"ipc_version":3,"event":{"type":"lifecycle","data":"oops"}}}""")]
    public void WhatItDoesNotNeedOrCannotReadIsIgnored(string line)
    {
        Assert.Null(Read(line));
    }

    [Fact]
    public void AStateFromANewerAgentIsUnknownButStillRead()
    {
        var line = """{"message_kind":"event","data":{"ipc_version":3,"event":{"type":"lifecycle","data":{"state":"warming_up"}}}}""";
        Assert.Equal(AgentPhase.Unknown, Assert.IsType<LifecycleEvent>(Read(line)).Lifecycle.Phase);
    }

    [Fact]
    public void ARequestIsOneLineOfExactlyTheEnvelopeTheAgentExpects()
    {
        Assert.Equal("""{"ipc_version":3,"request_id":7,"request":{"type":"get_status"}}""",
            Request(7, "get_status"));
    }

    // --- what the app makes of each state ---

    [Fact]
    public void RunningMeansRunning()
    {
        var verdict = Judge(new AgentLifecycle(AgentPhase.Running, null, null));
        Assert.Equal(AgentRunState.Running, verdict.State);
        Assert.Null(verdict.Reason);
        Assert.False(verdict.GiveUp);
    }

    [Fact]
    public void AnErrorIsTheAgentTryingAgainNotAFailure()
    {
        // playitd retries by itself with a growing delay; restarting it would only reset that delay.
        var verdict = Judge(new AgentLifecycle(AgentPhase.Error,
            new AgentProblem("internal", "Could not reach playit. Retrying in 5s.", true), null));
        Assert.Equal(AgentRunState.Starting, verdict.State);
        Assert.Equal(Localizer.Get("Pk_Agent_Retrying"), verdict.Reason);
        Assert.False(verdict.GiveUp);
    }

    [Theory]
    [InlineData(AgentPhase.WaitingForSecret)]
    [InlineData(AgentPhase.InvalidSecret)]
    public void ARefusedKeyIsAFailureTheAgentCannotGetOutOf(AgentPhase phase)
    {
        // It would wait forever for a key typed into it, which the app never does.
        var verdict = Judge(new AgentLifecycle(phase, null, null));
        Assert.Equal(AgentRunState.Failed, verdict.State);
        Assert.Equal(Localizer.Get("Pk_Agent_KeyRejected"), verdict.Reason);
        Assert.True(verdict.GiveUp);
    }

    [Fact]
    public void OverTheAgentLimitIsAFailureThatMayMendItself()
    {
        var verdict = Judge(new AgentLifecycle(AgentPhase.OverLimit, null, null));
        Assert.Equal(AgentRunState.Failed, verdict.State);
        Assert.Equal(Localizer.Get("Pk_Agent_OverLimit"), verdict.Reason);
        Assert.False(verdict.GiveUp);   // it tries again every so often, and recovers once there is room
    }

    [Theory]
    [InlineData(AgentPhase.Stopping)]
    [InlineData(AgentPhase.Unknown)]
    public void AStateThatSaysNothingNewChangesNothing(AgentPhase phase)
    {
        Assert.Null(Judge(new AgentLifecycle(phase, null, null)).State);
    }

    [Theory]
    [InlineData(AgentPhase.Running, false, true)]
    [InlineData(AgentPhase.Error, false, true)]
    [InlineData(AgentPhase.OverLimit, false, true)]
    [InlineData(AgentPhase.InvalidSecret, false, true)]
    [InlineData(AgentPhase.Starting, true, true)]
    [InlineData(AgentPhase.Starting, false, false)]          // what every agent says before it looks
    [InlineData(AgentPhase.WaitingForSecret, false, false)]
    public void TheKeyFileCanGoOnceTheAgentHasReadIt(AgentPhase phase, bool hasSecret, bool read)
    {
        Assert.Equal(read, KeyWasRead(phase, hasSecret));
    }
}
