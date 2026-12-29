using System.IO.Pipes;
using System.Net.Sockets;
using System.Text;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using static McServerLauncher.Services.PlayitAgentIpc;

namespace McServerLauncher.Tests;

/// <summary>
/// The tunnels of a Playit whose key only administrators can read (agent 1.1.0 onwards), as its own
/// service tells them.
/// </summary>
/// <remarks>
/// The lines are the ones the installed 1.0.10 (protocol 2) and 2.1.1 (protocol 3) services wrote,
/// with the ids and addresses changed.
/// </remarks>
[Collection("avalonia")]
public class PlayitInstalledAgentTests(AvaloniaFixture ui)
{
    private static string Hello(int version) =>
        """{"message_kind":"hello","data":{"protocol":{"ipc_version":VERSION,"capabilities":["structured_responses"]}}}"""
            .Replace("VERSION", version.ToString());

    private static string Answer(int version, string lifecycle) =>
        """{"message_kind":"response","data":{"ipc_version":VERSION,"request_id":1,"response":{"type":"subscribe","data":{"snapshot":{"status":null,"lifecycle":LIFECYCLE,"stats":null}}}}}"""
            .Replace("VERSION", version.ToString()).Replace("LIFECYCLE", lifecycle);

    private static string Running(string tunnels, string pending = "") =>
        $$$"""{"state":"running","data":{"version":"x","tunnels":[{{{tunnels}}}],"pending_tunnels":[{{{pending}}}],"notices":[],"account_status":"email_not_verified","agent_id":"agent","login_link":null,"start_time":1}}""";

    private const string WithId =
        """{"id":"t1","display_address":"name.tun.ply.gg","destination":"127.0.0.1:20005","is_disabled":false,"disabled_reason":null}""";

    private const string WithoutId =
        """{"display_address":"name.ply.gg:41234","destination":"127.0.0.1:20005","is_disabled":false,"disabled_reason":null}""";

    /// <summary>Plays the service on a pipe of its own and gives back what it was asked.</summary>
    private static async Task<(InstalledReading Reading, string Asked)> Ask(string greeting, params string[] answers)
    {
        var name = "mcl-test-" + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await Task.WhenAll(server.WaitForConnectionAsync(deadline.Token), client.ConnectAsync(deadline.Token));

        var asking = PlayitInstalledAgent.AskAsync(client, deadline.Token);
        await server.WriteAsync(Encoding.UTF8.GetBytes(greeting + "\n"), deadline.Token);
        using var reader = new StreamReader(server, Encoding.UTF8, false, 1024, leaveOpen: true);
        var asked = await reader.ReadLineAsync(deadline.Token) ?? "";
        foreach (var answer in answers)
            await server.WriteAsync(Encoding.UTF8.GetBytes(answer + "\n"), deadline.Token);
        return (await asking, asked);
    }

    [Theory]
    [InlineData(2, WithoutId, "", "name.ply.gg:41234")]
    [InlineData(3, WithId, "t1", "name.tun.ply.gg")]
    public async Task ItIsAskedInItsOwnVersionAndOnlyToSubscribe(int version, string tunnel, string id, string address)
    {
        // An event in between is not the answer.
        var (reading, asked) = await Ask(Hello(version),
            """{"message_kind":"event","data":{"event":{"type":"stats","data":{}}}}""",
            Answer(version, Running(tunnel)));

        Assert.Equal($$$"""{"ipc_version":{{{version}}},"request_id":1,"request":{"type":"subscribe"}}""", asked);
        Assert.Equal(InstalledAnswer.Running, reading.Answer);
        Assert.False(reading.IsPartial);
        Assert.Equal("email-not-verified", reading.AccountStatus);
        var read = Assert.Single(reading.Tunnels);
        Assert.Equal((id, 20005, address), (read.Id, read.LocalPort, read.Address));
        Assert.Equal(TunnelOwner.Installed, read.Owner);
        Assert.True(read.FromService);
        Assert.False(read.KnowsProtocol);
    }

    [Theory]
    [InlineData("""{"state":"waiting_for_secret"}""", InstalledAnswer.NotSetUp, false)]
    [InlineData("""{"state":"has_invalid_secret","data":{"code":"invalid_secret","message":"","retryable":true}}""", InstalledAnswer.NotSetUp, false)]
    [InlineData("""{"state":"starting"}""", InstalledAnswer.Connecting, true)]
    [InlineData("""{"state":"disabled_over_limit","data":{"code":"x","message":"","retryable":true}}""", InstalledAnswer.OverLimit, true)]
    [InlineData("""{"state":"error","data":{"code":"x","message":"","retryable":true}}""", InstalledAnswer.Connecting, true)]
    [InlineData("""{"state":"something_new"}""", InstalledAnswer.Silent, true)]
    public async Task OnlyAStateThatSettlesItCountsAsAnAnswer(string lifecycle, InstalledAnswer expected, bool partial)
    {
        var (reading, _) = await Ask(Hello(3), Answer(3, lifecycle));

        Assert.Equal(expected, reading.Answer);
        Assert.Equal(partial, reading.IsPartial);
        Assert.Empty(reading.Tunnels);
    }

    [Fact]
    public async Task ATunnelNotSetUpYetLeavesTheListOpen()
    {
        // It has no port in the answer, so it could be any server's.
        var (reading, _) = await Ask(Hello(3),
            Answer(3, Running(WithId, """{"id":"p","status_msg":"waiting"}""")));

        Assert.True(reading.IsPartial);
        Assert.Single(reading.Tunnels);
    }

    [Fact]
    public async Task OverTheSocketOfLinuxTheConversationIsTheSame()
    {
        // Windows has these sockets too, so this runs on both.
        var folder = Directory.CreateTempSubdirectory("mcl-");
        try
        {
            var path = Path.Combine(folder.FullName, "s");
            using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(path));
            listener.Listen(1);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));

            var accepting = listener.AcceptAsync(deadline.Token);
            await using var client = await PlayitInstalledAgent.ConnectToSocketAsync(path, deadline.Token);
            await using var server = new NetworkStream(await accepting, ownsSocket: true);
            var asking = PlayitInstalledAgent.AskAsync(client, deadline.Token);
            await server.WriteAsync(Encoding.UTF8.GetBytes(Hello(3) + "\n"), deadline.Token);
            using var reader = new StreamReader(server, Encoding.UTF8, false, 1024, leaveOpen: true);
            await reader.ReadLineAsync(deadline.Token);
            await server.WriteAsync(Encoding.UTF8.GetBytes(Answer(3, Running(WithId)) + "\n"), deadline.Token);

            Assert.Equal(20005, Assert.Single((await asking).Tunnels).LocalPort);
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public async Task AUserOutsideTheGroupIsToldSoAndSendsNothing()
    {
        // What the Linux service writes in place of its greeting.
        using var pipe = new MemoryStream();
        pipe.Write(Encoding.UTF8.GetBytes(
            """{"message_kind":"response","data":{"ipc_version":3,"request_id":0,"response":{"type":"error","data":{"code":"access_denied","message":"alice is not in the playit group","retryable":false,"details":null}}}}""" + "\n"));
        var length = pipe.Position;
        pipe.Position = 0;

        var reading = await PlayitInstalledAgent.AskAsync(pipe, CancellationToken.None);

        Assert.Equal(InstalledAnswer.NoAccess, reading.Answer);
        Assert.Equal(length, pipe.Length);
    }

    [Fact]
    public async Task ARefusalIsNotAnAnswer()
    {
        var (reading, _) = await Ask(Hello(3),
            """{"message_kind":"response","data":{"request_id":1,"response":{"type":"error","data":{"code":"x","message":"","retryable":false}}}}""");

        Assert.Equal(InstalledAnswer.Silent, reading.Answer);
    }

    [Fact]
    public void ATunnelThatIsNotOnOnePortIsLeftOut()
    {
        var web = new AgentTunnel("w", "site.example", "127.0.0.1 (http: 80, https: 443)", false, null, null);
        var reading = PlayitInstalledAgent.ReadingOf(new AgentLifecycle(AgentPhase.Running, null,
            new AgentReport("x", "agent", "verified", null, [web], [], [])));

        Assert.Empty(reading.Tunnels);
    }

    // --- put together with the keys ---

    private static PlayitTunnel FromService(int port, string id = "s", string address = "s.ply.gg:41234") =>
        new(id, "", port, address, null, Proto: PlayitTunnel.UnknownProtocol, Owner: TunnelOwner.Installed)
        { FromService = true };

    private static PlayitTunnel FromKey(int port, string proto = "tcp") => new("k", "k", port, "k.ply.gg", null, proto);

    private static InstalledReading Says(params PlayitTunnel[] tunnels) => new(InstalledAnswer.Running, tunnels);

    private static Task<List<PlayitTunnel>> Together(InstalledReading installed, params PlayitTunnel[] fromKey) =>
        PlayitTunnelCache.WithInstalledAsync(() => Task.FromResult(installed), fromKey.Length == 0 ? [] : ["app"],
            _ => Task.FromResult(fromKey.ToList()));

    [Fact]
    public async Task WithNoKeyAtAllTheServiceIsEnough()
    {
        var tunnels = await Together(Says(FromService(20005)));

        Assert.Equal(("s.ply.gg:41234", TunnelAddressState.Ready), TunnelAddressSync.Java(tunnels, 20005));
    }

    [Fact]
    public async Task TheServerOfTheOtherAgentIsNoLongerToldToMakeATunnel()
    {
        // The app's account connected as well: its key only lists its own tunnel.
        var tunnels = await Together(Says(FromService(20005)), FromKey(25566));

        Assert.Equal(TunnelAddressState.Ready, TunnelAddressSync.Java(tunnels, 20005)!.Value.State);
        Assert.Equal(TunnelAddressState.Ready, TunnelAddressSync.Java(tunnels, 25566)!.Value.State);
        Assert.Equal(TunnelAddressState.NoTunnel, TunnelAddressSync.Java(tunnels, 25999)!.Value.State);
    }

    [Fact]
    public async Task WhenTheServiceDoesNotSayAMissingTunnelIsNotReportedAsMissing()
    {
        var tunnels = await Together(InstalledReading.Unknown(InstalledAnswer.Silent), FromKey(25566));

        Assert.Equal(TunnelAddressState.Ready, TunnelAddressSync.Java(tunnels, 25566)!.Value.State);
        // Null keeps the address the server remembers.
        Assert.Null(TunnelAddressSync.Java(tunnels, 20005));
        Assert.Null(TunnelAddressSync.Bedrock(tunnels, 19132));
        Assert.Equal(TunnelAddressState.InstalledSilent, TunnelAddressSync.JavaUnanswered(tunnels, 1));
        Assert.Equal(BedrockAddressState.InstalledSilent, TunnelAddressSync.BedrockUnanswered(tunnels, 1));
    }

    [Fact]
    public async Task WithNothingToAskItIsStillAFailure()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => Together(InstalledReading.NotNeeded));
    }

    [Theory]
    [InlineData(InstalledAnswer.Stopped)]
    [InlineData(InstalledAnswer.Connecting)]
    [InlineData(InstalledAnswer.OverLimit)]
    [InlineData(InstalledAnswer.NoAccess)]
    [InlineData(InstalledAnswer.Silent)]
    public async Task WithNoKeyAPlayitThatDoesNotSayIsNotATunnelThatIsMissing(InstalledAnswer answer)
    {
        var tunnels = await Together(InstalledReading.Unknown(answer));

        Assert.Null(TunnelAddressSync.Java(tunnels, 20005));
        Assert.Equal(TunnelAddressState.InstalledSilent, TunnelAddressSync.JavaUnanswered(tunnels, 0));
    }

    [Fact]
    public async Task ATunnelAlsoReadWithAKeyIsOneEvenFromAnAgentThatGivesNoId()
    {
        // The key 0.17 left in the user's folder, which the service copied: same agent, seen twice.
        var told = Says(FromService(25566, "", "K.ply.gg:41234"), FromService(25567, "", "k.ply.gg:41235"));

        var tunnels = await Together(told, FromKey(25566));

        Assert.Equal([(25566, false), (25567, true)], tunnels.Select(t => (t.LocalPort, t.FromService)));
    }

    // --- switched off ---

    [Fact]
    public void SwitchedOffItStillHasTheTunnelsItHad()
    {
        IReadOnlyList<PlayitTunnel> seen = [];
        PlayitInstalledAgent.Remember(Says(FromService(20005)), ref seen);
        PlayitInstalledAgent.Remember(InstalledReading.Unknown(InstalledAnswer.Connecting), ref seen);

        var off = PlayitInstalledAgent.Remember(InstalledReading.Unknown(InstalledAnswer.Stopped), ref seen);

        Assert.True(off.IsPartial);
        Assert.Equal(20005, Assert.Single(off.Tunnels).LocalPort);
        // With its owner known, the server's card says its agent is off.
        Assert.Equal("Tunnel_StateInstalledOff", PlayitStatus.ProblemKey(off.Tunnels[0].Owner, false,
            AgentRunState.Stopped, PlayitState.Stopped));
    }

    [Theory]
    [InlineData(InstalledAnswer.NotNeeded)]
    [InlineData(InstalledAnswer.NotSetUp)]
    public void OneThatIsGoneOrUnlinkedLeavesNothingBehind(InstalledAnswer now)
    {
        IReadOnlyList<PlayitTunnel> seen = [];
        PlayitInstalledAgent.Remember(Says(FromService(20005)), ref seen);
        PlayitInstalledAgent.Remember(new InstalledReading(now, []), ref seen);

        Assert.Empty(PlayitInstalledAgent.Remember(InstalledReading.Unknown(InstalledAnswer.Stopped), ref seen).Tunnels);
    }

    [Fact]
    public async Task AKeyPlayitRefusesDoesNotHideWhatTheServiceSays()
    {
        Task<List<PlayitTunnel>> Read(Exception failure) => PlayitTunnelCache.WithInstalledAsync(
            () => Task.FromResult(Says(FromService(20005))), ["app"], _ => throw failure);

        Assert.Single(await Read(new PlayitApiException("auth", "InvalidAgentKey")));
        // One that could not be reached might hold more.
        await Assert.ThrowsAsync<HttpRequestException>(() => Read(new HttpRequestException()));
    }

    [Fact]
    public void ATunnelKnownToBeTheOneWinsOverOneThatMayBe()
    {
        List<PlayitTunnel> tunnels = [FromService(25565), FromKey(25565, "udp")];

        Assert.Equal("k", PlayitApiService.Match(tunnels, 25565, udp: true)!.Id);
        Assert.Equal("s", PlayitApiService.Match(tunnels, 25565, udp: false)!.Id);
    }

    [Fact]
    public void ABedrockAddressIsNotGivenForATunnelOfUnknownKind()
    {
        Assert.Equal(("", "", BedrockAddressState.InPlayit), TunnelAddressSync.Bedrock([FromService(19132)], 19132));
    }

    // --- the screen ---

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void TheTableDoesNotDropTheTunnelsOfAKeyThatCouldNotBeAsked(bool refused, bool fails)
    {
        var error = TunnelsViewModel.ErrorWith(new HttpRequestException(), Says(FromService(20005)), refused);

        Assert.Equal(fails, error is not null);
    }

    private static ServerPorts Server(string id, int java, int? bedrock = null) =>
        new(id, id, java, bedrock, PlayitEnabled: true, NetherNet: bedrock is not null);

    [Fact]
    public void TheProtocolIsTheOneOfThePortItPointsAt()
    {
        var report = TunnelInventory.Build([FromService(25565, "a"), FromService(19132, "b"), FromService(8100, "c")],
            [Server("one", 25565, 19132)]);

        Assert.Equal(["tcp", "udp", PlayitTunnel.UnknownProtocol], report.Rows.Select(r => r.Tunnel.Proto));
        Assert.DoesNotContain(report.Suggestions,
            s => s.Kind is TunnelSuggestionKind.CreateJava or TunnelSuggestionKind.CreateBedrock);
    }

    [Fact]
    public void ItIsNeverCalledACopy()
    {
        var report = TunnelInventory.Build([FromKey(25565), FromService(25565)], [Server("one", 25565)]);

        Assert.All(report.Rows, r => Assert.Equal(TunnelHealth.Ok, r.Health));
        Assert.Empty(report.Suggestions);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void NoTunnelIsOfferedWhileTheServiceIsSilent(bool partial, int suggestions)
    {
        var report = TunnelInventory.Build([], [Server("one", 25565)], partial);

        Assert.Equal(suggestions, report.Suggestions.Count);
    }

    [Fact]
    public void ItsRowsCannotBeChangedFromHere()
    {
        ui.Run(() =>
        {
            var folder = Directory.CreateTempSubdirectory("mcl-installed-");
            try
            {
                var screen = new TunnelsViewModel([], new AppSettings(), new AppSettingsService(folder.FullName),
                    _ => Task.CompletedTask, _ => { });

                // No server: the one from a key can be put right here, the service's only on the web.
                screen.ShowReport(TunnelInventory.Build([FromKey(1), FromService(2)], []));

                Assert.Equal([(1, true), (2, false)], screen.Rows.Select(r => (r.LocalPort, r.CanEdit)).Order());
                Assert.Equal("—", screen.Rows.Single(r => r.LocalPort == 2).ProtoText);
                Assert.Equal("s.ply.gg:41234", screen.Rows.Single(r => r.LocalPort == 2).Address);
                Assert.Equal([false, true], screen.Suggestions.Select(s => s.CanFixHere).Order());
            }
            finally { folder.Delete(recursive: true); }
        });
    }

    // --- several kinds at once, with the app's own agent beside it ---

    private static string Told(string id, string address, string destination, string? off = null) =>
        $$"""{"id":"{{id}}","display_address":"{{address}}","destination":"{{destination}}","is_disabled":{{(off is null ? "false" : "true")}},"disabled_reason":{{(off is null ? "null" : $"\"{off}\"")}}}""";

    private static readonly string[] Mixed =
    [
        Told("java", "java.tun.ply.gg", "127.0.0.1:20005"),
        Told("bedrock", "bedrock.at.ply.gg:41000", "127.0.0.1:19140"),
        Told("nobody", "voice.at.ply.gg:41001", "127.0.0.1:24454"),
        Told("either", "either.at.ply.gg:41002", "127.0.0.1:25570"),
        Told("off", "off.tun.ply.gg", "127.0.0.1:20006", "requires-premium"),
        Told("web", "site.example.com", "127.0.0.1 (http: 80, https: 443)"),
    ];

    private static readonly ServerPorts[] Servers =
    [
        Server("Survival", 20005, 19140), Server("Lobby", 20006), Server("Pumpkin", 25566, 19150),
        Server("Left", 25570), Server("Right", 25571, 25570),
    ];

    // The app's agent, read with its key: one of each edition, named.
    private static readonly PlayitTunnel[] OfTheApp =
    [
        new("app-java", "Pumpkin", 25566, "pumpkin.tun.ply.gg", null, "tcp", 33119,
            Owner: TunnelOwner.App, AgentName: "MC Server Launcher", Type: "minecraft-java"),
        new("app-bedrock", "Pumpkin (Bedrock)", 19150, "pumpkin.at.ply.gg", null, "udp", 35465,
            Owner: TunnelOwner.App, AgentName: "MC Server Launcher", Type: PlayitTunnel.NetherNetType),
        new("app-right", "Right", 25571, "right.tun.ply.gg", null, "tcp", 33120,
            Owner: TunnelOwner.App, AgentName: "MC Server Launcher", Type: "minecraft-java"),
    ];

    private sealed record Shown(string Name, string? Address, string Type, string Server, string Agent, bool CanEdit);

    /// <summary>What the table shows, by local port.</summary>
    private Dictionary<int, Shown> Table(IReadOnlyList<PlayitTunnel> tunnels, bool partial,
        Action<TunnelsViewModel>? check = null)
    {
        var shown = new Dictionary<int, Shown>();
        ui.Run(() =>
        {
            var folder = Directory.CreateTempSubdirectory("mcl-installed-");
            try
            {
                var screen = new TunnelsViewModel([], new AppSettings(), new AppSettingsService(folder.FullName),
                    _ => Task.CompletedTask, _ => { });
                screen.ShowReport(TunnelInventory.Build(tunnels, Servers, partial));
                foreach (var r in screen.Rows)
                    shown.Add(r.LocalPort, new Shown(r.Name, r.Address, r.ProtoText, r.ServerText, r.AgentText, r.CanEdit));
                check?.Invoke(screen);
            }
            finally { folder.Delete(recursive: true); }
        });
        return shown;
    }

    [Fact]
    public async Task SeveralKindsAtOnceEachShowWhatIsTheirsOnOffAndOnAgain()
    {
        var here = Localizer.Get("Tun_AgentInstalled");
        var expected = new Dictionary<int, Shown>
        {
            [20005] = new("—", "java.tun.ply.gg", "TCP", "Survival", here, false),
            [19140] = new("—", "bedrock.at.ply.gg:41000", "UDP", "Survival", here, false),
            [24454] = new("—", "voice.at.ply.gg:41001", "—", Localizer.Get("Tun_NoServer"), here, false),
            // Java for one server and Bedrock for another: not guessed.
            [25570] = new("—", "either.at.ply.gg:41002", "—", "Left", here, false),
            [20006] = new("—", "off.tun.ply.gg", "TCP", "Lobby", here, false),
            [25566] = new("Pumpkin", "pumpkin.tun.ply.gg", "TCP", "Pumpkin", "MC Server Launcher", true),
            [19150] = new("Pumpkin (Bedrock)", "pumpkin.at.ply.gg:35465", "UDP", "Pumpkin", "MC Server Launcher", true),
            [25571] = new("Right", "right.tun.ply.gg", "TCP", "Right", "MC Server Launcher", true),
        };
        IReadOnlyList<PlayitTunnel> seen = [];

        async Task Check(InstalledReading reading, bool partial)
        {
            var now = PlayitInstalledAgent.Remember(reading, ref seen);
            var tunnels = await Together(now, OfTheApp);
            Assert.Equal(partial, tunnels is PartialTunnelList);
            Assert.Equal(expected.OrderBy(r => r.Key), Table(tunnels, now.IsPartial, screen =>
                Assert.DoesNotContain(screen.Rows, r => r.SuggestedName is not null && r.ShowSuggestion && !r.CanEdit))
                .OrderBy(r => r.Key));
        }

        async Task<InstalledReading> On() => (await Ask(Hello(3), Answer(3, Running(string.Join(",", Mixed))))).Reading;

        await Check(await On(), partial: false);
        await Check(InstalledReading.Unknown(InstalledAnswer.Stopped), partial: true);
        await Check(await On(), partial: false);
    }

    [Fact]
    public async Task OpenedWithItOffTheAppsOwnAreShownAndNothingIsOfferedForTheRest()
    {
        IReadOnlyList<PlayitTunnel> seen = [];
        var off = PlayitInstalledAgent.Remember(InstalledReading.Unknown(InstalledAnswer.Stopped), ref seen);

        var table = Table(await Together(off, OfTheApp), off.IsPartial, screen => Assert.Empty(screen.Suggestions));

        Assert.Equal([19150, 25566, 25571], table.Keys.Order());
        Assert.All(table.Values, r => Assert.True(r.CanEdit));
    }

    [Fact]
    public async Task ATunnelDeletedWhileItWasOffGoesOnceItIsOnAgain()
    {
        IReadOnlyList<PlayitTunnel> seen = [];
        PlayitInstalledAgent.Remember((await Ask(Hello(3), Answer(3, Running(string.Join(",", Mixed))))).Reading, ref seen);
        PlayitInstalledAgent.Remember(InstalledReading.Unknown(InstalledAnswer.Stopped), ref seen);

        var on = PlayitInstalledAgent.Remember((await Ask(Hello(3), Answer(3, Running(Mixed[0])))).Reading, ref seen);

        Assert.Equal(20005, Assert.Single(on.Tunnels).LocalPort);
        Assert.Equal(20005, Assert.Single(seen).LocalPort);
    }

    [Fact]
    public void WhatIsMissingSaysWhy()
    {
        Table([FromService(25570, "a"), FromService(20005, "b"), OfTheApp[0]], false, screen =>
        {
            TunnelRowViewModel Row(int port) => screen.Rows.Single(r => r.LocalPort == port);

            Assert.Equal((Localizer.Get("Tun_NoNameTip"), Localizer.Get("Tun_NoTypeTip")), (Row(25570).NameTip, Row(25570).ProtoTip));
            Assert.Equal((Localizer.Get("Tun_NoNameTip"), null), (Row(20005).NameTip, Row(20005).ProtoTip));
            Assert.Equal(((string?)null, (string?)null), (Row(25566).NameTip, Row(25566).ProtoTip));
            // Not "its key can only read": the app has no key of its.
            Assert.All([Row(20005).RenameTip, Row(20005).ToggleTip, Row(20005).DeleteTip],
                tip => Assert.Equal(Localizer.Get("Tun_ProtectedTip"), tip));
        });
    }

    [Theory]
    [InlineData(PlayitState.Running, "Pa_Inst_On")]
    [InlineData(PlayitState.Stopped, "Pa_Inst_Off")]
    public void TheCardDoesNotCallAKeyItCannotReadReadOnly(PlayitState state, string key)
    {
        var card = PlayitAccountStatus.Build(new PlayitAccountStatus.Input(HasInstalledKey: true, Found: true,
            ServiceInstalled: true, ServiceState: state, InstalledProtected: true,
            Installed: state == PlayitState.Running ? InstalledAnswer.Running : InstalledAnswer.Stopped));

        Assert.Equal(Localizer.Get(key) + " " + Localizer.Get("Pa_Inst_Protected"), card.Lanes[1].Text);
    }

    [Theory]
    [InlineData(InstalledAnswer.NotSetUp, "Pa_Inst_NotSetUp", AccountLevel.Idle)]
    [InlineData(InstalledAnswer.Connecting, "Pk_Agent_Retrying", AccountLevel.Warn)]
    [InlineData(InstalledAnswer.OverLimit, "Pa_Inst_OverLimit", AccountLevel.Bad)]
    [InlineData(InstalledAnswer.NoAccess, "Pa_Inst_NoAccess", AccountLevel.Warn)]
    [InlineData(InstalledAnswer.Silent, "Pa_Inst_RunningNoKey", AccountLevel.Idle)]
    public void TheCardSaysWhatKeepsARunningOneFromWorking(InstalledAnswer answer, string key, AccountLevel level)
    {
        var card = PlayitAccountStatus.Build(new PlayitAccountStatus.Input(ServiceInstalled: true, Found: true,
            ServiceState: PlayitState.Running, Installed: answer));

        Assert.NotEqual(key, Localizer.Get(key));
        Assert.Equal(Localizer.Get(key), card.Lanes[1].Text);
        Assert.Equal(level, card.Lanes[1].Level);
        Assert.Equal([LaneAction.StopService], card.Lanes[1].Actions);
    }

    [Theory]
    [InlineData(InstalledAnswer.OverLimit, "Pa_Head_Inactive")]
    [InlineData(InstalledAnswer.Connecting, "Pa_Head_Starting")]
    [InlineData(InstalledAnswer.Running, "Pa_Head_Active")]
    public void ThePageIsNotCalledActiveOverOneThatServesNothing(InstalledAnswer answer, string headline)
    {
        // An old key in the user's folder still reads the account.
        var card = PlayitAccountStatus.Build(new PlayitAccountStatus.Input(HasInstalledKey: true, Found: true,
            ServiceInstalled: true, ServiceState: PlayitState.Running, Installed: answer));

        Assert.Equal(Localizer.Get(headline), card.Headline);
    }

    [Fact]
    public void OneWithNoServiceIsFoundAndHasNoButtonThatWouldDoNothing()
    {
        // The portable program of Linux, on the PATH and never run.
        var lane = PlayitAccountStatus.Build(new PlayitAccountStatus.Input(Found: true)).Lanes[1];

        Assert.False(lane.Absent);
        Assert.Equal(Localizer.Get("Pa_Inst_NoService"), lane.Text);
        Assert.Empty(lane.Actions);
    }

    [Fact]
    public void AnUnreadableKeyFileIsSkippedForTheNextOne()
    {
        var folder = Directory.CreateTempSubdirectory("mcl-keys-");
        try
        {
            var own = Path.Combine(folder.FullName, "playit.toml");
            File.WriteAllText(own, "secret_key = \"abc\"\n");

            // A folder where the file should be is refused like one without permission.
            Assert.Equal("abc", PlayitKeys.KeyIn([folder.FullName, own]));
            Assert.Null(PlayitKeys.KeyIn([folder.FullName]));
        }
        finally { folder.Delete(recursive: true); }
    }
}
