using System.Text.Json.Nodes;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// Operators and bans on a stopped server: the app writes the server's own files, so what it leaves
/// there has to be what that server would have written, and nothing already in them may be lost.
/// </summary>
public class PlayerListFilesTests : IDisposable
{
    private const string Mojang = "069a79f4-44e9-4726-a5be-fca90e38aaf5";
    private static readonly DateTime Noon = new(2026, 12, 24, 12, 5, 9, DateTimeKind.Utc);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mcsl-lists-" + Path.GetRandomFileName());
    private readonly PlayersService _players = new();
    private int _asked;

    public PlayerListFilesTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* temporary folder */ }
    }

    private sealed class FakeHost(string folder) : IPlayerAdminHost
    {
        public ServerConfig Config { get; } = new() { Name = "T", FolderPath = folder };
        public bool IsProcessRunning { get; set; }
        public bool WhitelistEnabled { get; set; }
        public string? Known { get; init; }
        public readonly List<string> Sent = new();
        public readonly List<string> Said = new();

        public void SendToConsole(string command) => Sent.Add(command);
        public void Echo(string command) { }
        public void Say(string line) => Said.Add(line);
        public void RefreshWhitelist() { }
        public void RefreshPlayers() { }
        public void ShowWhitelistEnabled(bool on) { }
        public void ResyncWhitelistSwitch() { }
        public string? KnownUuid(string name) => Known;
    }

    private PlayerAdmin Admin(FakeHost host, string? account = Mojang, Action? whileAsking = null) =>
        new(host, new ServerPropertiesService(), new WhitelistService(), _players, new PlayerUuids((_, _) =>
        {
            _asked++;
            whileAsking?.Invoke();
            return Task.FromResult(account);
        }));

    private string FileOf(string name) => Path.Combine(_dir, name);
    private JsonNode Only(string file) => Assert.Single(JsonNode.Parse(File.ReadAllText(FileOf(file)))!.AsArray())!;
    private static string Text(JsonNode node, string field) => node[field]!.GetValue<string>();

    [Fact]
    public async Task AnOperatorIsWrittenTheWayTheServerWritesIt()
    {
        var host = new FakeHost(_dir);

        await Admin(host).OpAsync("Steve");

        var op = Only("ops.json");
        Assert.Equal(Mojang, Text(op, "uuid"));
        Assert.Equal("Steve", Text(op, "name"));
        Assert.Equal(4, op["level"]!.GetValue<int>());
        Assert.False(op["bypassesPlayerLimit"]!.GetValue<bool>());
        Assert.Empty(host.Sent);
        Assert.Empty(host.Said);
    }

    [Fact]
    public async Task ANewOperatorGetsTheLevelTheServerIsSetTo()
    {
        File.WriteAllText(FileOf("server.properties"), "op-permission-level=2\n");

        await Admin(new FakeHost(_dir)).OpAsync("Steve");

        Assert.Equal(2, Only("ops.json")["level"]!.GetValue<int>());
    }

    [Fact]
    public async Task SomebodyAlreadyAnOperatorKeepsTheLevelTheyHad()
    {
        File.WriteAllText(FileOf("ops.json"), $$"""[{"uuid":"{{Mojang}}","name":"Steve","level":1}]""");

        await Admin(new FakeHost(_dir)).OpAsync("Steve");

        Assert.Equal(1, Only("ops.json")["level"]!.GetValue<int>());
    }

    [Fact]
    public async Task TakingOperatorRightsLeavesTheOthersAsTheyWere()
    {
        File.WriteAllText(FileOf("ops.json"),
            """[{"uuid":"a","name":"Steve","level":4},{"uuid":"b","name":"Alex","level":3,"note":"kept"}]""");

        await Admin(new FakeHost(_dir)).DeopAsync("steve");

        var left = Only("ops.json");
        Assert.Equal("Alex", Text(left, "name"));
        Assert.Equal("kept", Text(left, "note"));
    }

    [Fact]
    public void ABanCarriesTheReasonAndMinecraftsDate()
    {
        Assert.True(_players.Ban(_dir, "Steve", Mojang, "Rompió la casa de Ana", Noon));

        var ban = Only("banned-players.json");
        Assert.Equal("2026-12-24 12:05:09 +0000", Text(ban, "created"));
        Assert.Equal("forever", Text(ban, "expires"));
        Assert.Equal("Rompió la casa de Ana", Text(ban, "reason"));
        Assert.Equal("Server", Text(ban, "source"));
    }

    [Fact]
    public void ABanWithoutAReasonGetsMinecraftsOwn()
    {
        _players.Ban(_dir, "Steve", Mojang, "  ", Noon);

        Assert.Equal("Banned by an operator.", Text(Only("banned-players.json"), "reason"));
    }

    /// <summary>Pumpkin drops the whole list, and with it every ban, over one date it cannot read.</summary>
    [Fact]
    public void ABanOnPumpkinHasPumpkinsDate()
    {
        File.WriteAllText(FileOf("pumpkin.toml"), "");
        Assert.True(PumpkinConfig.IsServerFolder(_dir));

        _players.Ban(_dir, "Steve", Mojang, null, Noon);

        var ban = Only(Path.Combine("data", "banned-players.json"));
        Assert.Equal("2026-12-24 12:05:09+00:00", Text(ban, "created"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"a":1}""")]
    public async Task AListThatCannotBeReadIsLeftAloneAndSaid(string content)
    {
        File.WriteAllText(FileOf("banned-players.json"), content);
        File.WriteAllText(FileOf("ops.json"), content);
        var host = new FakeHost(_dir);

        await Admin(host).BanAsync("Steve");
        await Admin(host).OpAsync("Steve");
        await Admin(host).DeopAsync("Steve");

        Assert.Equal(content, File.ReadAllText(FileOf("banned-players.json")));
        Assert.Equal(content, File.ReadAllText(FileOf("ops.json")));
        Assert.Equal(3, host.Said.Count);
        Assert.Contains("banned-players.json", host.Said[0]);
    }

    [Fact]
    public async Task ANameNoAccountHasIsNotWritten()
    {
        var host = new FakeHost(_dir);

        await Admin(host, account: null).BanAsync("Steve");

        Assert.False(File.Exists(FileOf("banned-players.json")));
        Assert.Contains("Steve", Assert.Single(host.Said));
    }

    [Fact]
    public async Task WhoTheServerAlreadyKnowsIsNotAskedToMojang()
    {
        const string known = "11111111-2222-4333-8444-555555555555";
        File.WriteAllText(FileOf("usercache.json"), $$"""[{"name":"Steve","uuid":"{{known}}"}]""");

        await Admin(new FakeHost(_dir)).BanAsync("Steve");

        Assert.Equal(known, Text(Only("banned-players.json"), "uuid"));
        Assert.Equal(0, _asked);
    }

    /// <summary>An offline UUID says nothing about who joins with that name once accounts are checked.</summary>
    [Fact]
    public async Task AnOfflineUuidDoesNotCountOnAServerThatChecksAccounts()
    {
        var host = new FakeHost(_dir) { Known = PlayerUuids.Offline("Steve") };

        await Admin(host).BanAsync("Steve");

        Assert.Equal(Mojang, Text(Only("banned-players.json"), "uuid"));
    }

    [Fact]
    public async Task AServerThatDoesNotCheckAccountsGetsTheOfflineUuid()
    {
        File.WriteAllText(FileOf("server.properties"), "online-mode=false\n");

        await Admin(new FakeHost(_dir)).BanAsync("Steve");

        Assert.Equal(PlayerUuids.Offline("Steve"), Text(Only("banned-players.json"), "uuid"));
        Assert.Equal(0, _asked);
    }

    [Fact]
    public async Task ABedrockPlayerCanBeBannedAndPardonedWithTheServerStopped()
    {
        var host = new FakeHost(_dir) { Known = "00000000-0000-0000-0009-01f2a3b4c5d6" };

        await Admin(host).BanAsync(".Steve", "spam");
        Assert.Equal([".Steve"], _players.ReadBanned(_dir));

        await Admin(host).PardonAsync(".Steve");
        Assert.Empty(_players.ReadBanned(_dir));
        Assert.Empty(host.Said);
        Assert.Equal(0, _asked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABannedOperatorStopsBeingOneOnlyWhenAskedTo(bool takeOpAway)
    {
        await Admin(new FakeHost(_dir)).OpAsync("Steve");

        await Admin(new FakeHost(_dir)).BanAsync("Steve", "spam", takeOpAway);

        Assert.Equal(["Steve"], _players.ReadBanned(_dir));
        Assert.Equal(takeOpAway ? [] : ["Steve"], _players.ReadOps(_dir));

        var running = new FakeHost(_dir) { IsProcessRunning = true };
        await Admin(running).BanAsync("Steve", "spam", takeOpAway);
        Assert.Equal(takeOpAway ? ["ban Steve spam", "deop Steve"] : ["ban Steve spam"], running.Sent);
    }

    [Fact]
    public async Task WhoeverCouldNotBeBannedKeepsTheirOp()
    {
        await Admin(new FakeHost(_dir)).OpAsync("Steve");
        File.WriteAllText(FileOf("banned-players.json"), "{ not a list");

        await Admin(new FakeHost(_dir)).BanAsync("Steve", null, takeOpAway: true);

        Assert.Equal(["Steve"], _players.ReadOps(_dir));
    }

    /// <summary>The date as Minecraft writes it and as Pumpkin does; and what no reason looks like.</summary>
    [Fact]
    public void ABanSaysWhyAndSinceWhen()
    {
        File.WriteAllText(FileOf("banned-players.json"), """
            [{"name":"Alex","created":"2026-12-24 13:05:09 +0100","reason":"Griefing"},
             {"name":"Efe","created":"2026-12-24 12:05:09+00:00","reason":"Banned by an operator."},
             {"name":"Kai","created":"(Unknown)","reason":7},
             {"name":"Zuri"}]
            """);

        Assert.Equal([new("Alex", "Griefing", Noon), new("Efe", null, Noon), new("Kai", null, null), new("Zuri", null, null)],
            _players.ReadBans(_dir));
    }

    /// <summary>The server read its files as it started: from there on it must be told, not written behind.</summary>
    [Fact]
    public async Task AServerStartedWhileMojangAnswersGetsTheCommandInstead()
    {
        var host = new FakeHost(_dir);

        await Admin(host, whileAsking: () => host.IsProcessRunning = true).BanAsync("Steve", "spam");

        Assert.Equal(["ban Steve spam"], host.Sent);
        Assert.False(File.Exists(FileOf("banned-players.json")));
    }

    [Theory]
    [InlineData(null, "ban Steve")]
    [InlineData("   ", "ban Steve")]
    [InlineData(" griefing  the spawn ", "ban Steve griefing the spawn")]
    [InlineData("bye\nstop", "ban Steve bye stop")]
    [InlineData("bye\r\nop Eve", "ban Steve bye op Eve")]
    [InlineData("bye\u2028stop\u0085op Eve\u0000", "ban Steve bye stop op Eve")]
    public async Task AReasonNeverBecomesASecondCommand(string? reason, string sent)
    {
        var host = new FakeHost(_dir) { IsProcessRunning = true };

        await Admin(host).BanAsync("Steve", reason);

        Assert.Equal([sent], host.Sent);
    }

    [Fact]
    public void AReasonIsCutWhereItStopsBeingALine() =>
        Assert.Equal(PlayerAdmin.MaxReasonLength, PlayerAdmin.CleanReason(new string('x', 5000)).Length);
}
