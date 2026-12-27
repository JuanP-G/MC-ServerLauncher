using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// The players of a Bedrock server: who is on, what each may do and how one is kept out, with its own
/// files and commands and never with Java's.
/// </summary>
[Collection("avalonia")]
public sealed class BedrockPlayersTests : IDisposable
{
    private const string Marta = "2535400000000001";
    private readonly AvaloniaFixture _ui;
    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-bedrock-players-").FullName;

    public BedrockPlayersTests(AvaloniaFixture ui)
    {
        _ui = ui;
        File.WriteAllText(Path.Combine(_folder, "server.properties"), "allow-list=true\nonline-mode=true\n");
        File.WriteAllText(Path.Combine(_folder, "allowlist.json"),
            $$"""[{"name":"Marta Craft","xuid":"{{Marta}}"},{"name":"Abuela Rosa"}]""");
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* temporary folder */ }
    }

    private string Text(string file) => File.ReadAllText(Path.Combine(_folder, file));

    // --- names ---

    [Theory]
    [InlineData("Marta Craft", true)]
    [InlineData("Leo2011", true)]
    [InlineData("Peña#1234", true)]
    [InlineData("玩家", true)]
    [InlineData("@a", false)]
    [InlineData("a\"b", false)]
    [InlineData("a\nstop", false)]
    [InlineData("../x", false)]
    [InlineData("a:b", false)]
    [InlineData("a, b", false)]
    [InlineData(" a", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void WhatAnXboxNameIs(string? name, bool valid) => Assert.Equal(valid, XboxNames.IsValid(name));

    [Theory]
    [InlineData("Steve_01", "steve_01")]    // Java's stay where their history already is
    [InlineData(".Steve", ".steve")]
    [InlineData("*Steve", "%2asteve")]
    [InlineData("Marta Craft", "marta%20craft")]
    [InlineData("Peña#1234", "peña#1234")]
    public void ANameIsKeptInAFileOfItsOwn(string name, string key) => Assert.Equal(key, PlayerNames.FileKey(name));

    [Fact]
    public void TheHistoryKeepsAnXboxNameAndNoPath()
    {
        using var store = new PlayerHistoryStore(Path.Combine(_folder, "history"));
        store.Record(new PlayerEvent(PlayerEventKind.Join, "Marta Craft", null), DateTime.UtcNow);
        store.Record(new PlayerEvent(PlayerEventKind.Join, "../x", null), DateTime.UtcNow);
        Assert.Equal("Marta Craft", Assert.Single(store.Players()).Name);
        Assert.Single(store.Events("marta craft"));
    }

    /// <summary>The history takes names with spaces now; a Java server's lines must still not give any.</summary>
    [Theory]
    [InlineData("[16:35:51 INFO]: Some Plugin joined the game")]
    [InlineData("[16:35:51 INFO]: Some Plugin left the game")]
    [InlineData("[16:35:51 INFO]: <Some Plugin> hello")]
    [InlineData("[16:35:51 INFO]: Some Plugin has made the advancement [Stone Age]")]
    [InlineData("[16:35:51 INFO]: Some Plugin was slain by Zombie")]
    public void AJavaLineAboutSomethingWithSpacesIsNobody(string line)
    {
        using var store = new PlayerHistoryStore(Path.Combine(_folder, "java"));
        if (PlayerEventParser.Parse(line, null) is { } said) store.Record(said, DateTime.UtcNow);
        Assert.DoesNotContain(store.Players(), p => p.Name.Contains(' '));
    }

    // --- the console ---

    [Theory]
    [InlineData("[16:35:51 INFO]: Player connected: Marta Craft, xuid: 2535400000000001", "Marta Craft", Marta)]
    [InlineData("[16:35:51 INFO]: Player Spawned: Marta Craft xuid: 2535400000000001, pfid: ab12", "Marta Craft", Marta)]
    [InlineData("[16:35:51 INFO]: Player disconnected: Leo2011, xuid: , pfid: ab12", "Leo2011", null)]
    public void ALineAboutSomebodySaysWhoAndTheirAccount(string line, string name, string? account) =>
        Assert.Equal((name, account), BedrockConsole.ParsePlayer(line));

    [Theory]
    [InlineData("Player connected: Marta, xuid: 1")]
    [InlineData("[16:35:51 INFO]: say Player connected: Marta, xuid: 1")]
    [InlineData("[16:35:51 INFO]: Player connected: @a, xuid: 1")]
    public void AnyOtherLineIsAboutNobody(string line) => Assert.Null(BedrockConsole.ParsePlayer(line));

    [Fact]
    public void TheNamesAreGivenOnlyWhenTheyAreAsManyAsTheServerCounted()
    {
        var count = new BedrockPlayerCount();
        var said = new List<string>();
        count.Named += names => said.Add(string.Join("|", names));

        void Answer(int online, string names)
        {
            _ = count.Asked(DateTime.UtcNow);
            Assert.NotNull(count.Pending);
            Assert.True(count.Swallow($"[16:35:51 INFO]: There are {online}/10 players online:"));
            Assert.Null(count.Pending);
            Assert.True(count.Swallow(names));
        }

        Answer(2, "Marta Craft, Leo2011");
        Answer(2, "Marta Craft and Leo2011");   // not how it was thought to be written: nobody has left
        Answer(0, "");
        Assert.Equal(["Marta Craft|Leo2011", ""], said);
        Assert.Equal(0, count.Online);
    }

    // --- what can be done to them ---

    private sealed class FakeHost(string folder) : IPlayerAdminHost
    {
        public ServerConfig Config { get; } = new() { FolderPath = folder, Type = ServerType.Bedrock };
        public bool IsProcessRunning { get; set; }
        public HashSet<string> On { get; } = [];
        public Dictionary<string, string> Accounts { get; } = [];
        public List<string> Sent { get; } = [];
        public List<string> Said { get; } = [];
        public bool WhitelistEnabled => true;
        public Action<string>? OnCommand { get; set; }
        public void SendToConsole(string command) { Sent.Add(command); OnCommand?.Invoke(command); }
        public void LearnAccount(string name, string account) => Accounts[name] = account;
        public void Echo(string command) { }
        public void Say(string line) => Said.Add(line);
        public void RefreshWhitelist() { }
        public void RefreshPlayers() { }
        public bool IsConnected(string name) => On.Contains(name);
        public string? KnownUuid(string name) => Accounts.GetValueOrDefault(name);
        public void ShowWhitelistEnabled(bool on) { }
        public void ResyncWhitelistSwitch() { }
    }

    private (BedrockPlayerAdmin Admin, FakeHost Host) Admin(bool running, params string[] on)
    {
        var host = new FakeHost(_folder) { IsProcessRunning = running };
        host.Accounts["Marta Craft"] = Marta;
        host.On.UnionWith(on);
        return (new BedrockPlayerAdmin(host, new ServerPropertiesService()), host);
    }

    [Fact]
    public async Task KeepingSomebodyOutTakesThemOffTheListAndThenOffTheServer()
    {
        var (admin, host) = Admin(running: true, "Marta Craft");
        await admin.BanAsync("Marta Craft");
        Assert.Equal(["allowlist remove \"Marta Craft\"", "kick \"Marta Craft\""], host.Sent);
    }

    [Fact]
    public async Task WithTheServerOffItIsDoneInItsFile()
    {
        var (admin, host) = Admin(running: false);
        await admin.BanAsync("Marta Craft", takeOpAway: true);
        Assert.Equal(["Abuela Rosa"], BedrockGuestList.Read(_folder));
        Assert.Equal(BedrockPermission.Member, BedrockPermissions.Read(_folder)[Marta]);
        await admin.PardonAsync("Marta Craft");
        Assert.Contains("Marta Craft", BedrockGuestList.Read(_folder));
        Assert.Empty(host.Sent);
        Assert.Empty(host.Said);
    }

    [Fact]
    public async Task APermissionIsWrittenByAccountAndTheOthersAreLeftAlone()
    {
        File.WriteAllText(Path.Combine(_folder, "permissions.json"), """[{"permission":"visitor","xuid":"77"}]""");
        var (admin, host) = Admin(running: true);
        await admin.OpAsync("Marta Craft");
        Assert.Equal(["permission reload"], host.Sent);
        var given = BedrockPermissions.Read(_folder);
        Assert.Equal((BedrockPermission.Operator, BedrockPermission.Visitor), (given[Marta], given["77"]));
    }

    [Fact]
    public async Task WhoeverIsPlayingIsToldAtOnce()
    {
        var (admin, host) = Admin(running: true, "Marta Craft", "Leo2011");
        await admin.SetPermissionAsync("Marta Craft", BedrockPermission.Visitor);
        await admin.OpAsync("Leo2011");   // whose account is not known, and does not have to be
        Assert.Equal(["permission reload", "permission set \"Marta Craft\" visitor", "op \"Leo2011\""], host.Sent);
        Assert.Empty(host.Said);
    }

    /// <summary>The server writes who it was, which is how it can be taken back later.</summary>
    [Theory]
    [InlineData("""[{"permission":"operator","xuid":"88"}]""", "88")]
    [InlineData("""[{"permission":"operator","xuid":"88"},{"permission":"operator","xuid":"99"}]""", null)]
    [InlineData("[]", null)]
    public async Task TheAccountOfWhoeverIsPlayingIsLearntFromWhatTheServerWrites(string written, string? account)
    {
        var (admin, host) = Admin(running: true, "Leo2011");
        host.OnCommand = _ => File.WriteAllText(Path.Combine(_folder, "permissions.json"), written);
        await admin.OpAsync("Leo2011");
        Assert.Equal(account, host.Accounts.GetValueOrDefault("Leo2011"));
    }

    [Fact]
    public async Task APermissionForAnUnknownAccountIsRefusedAndSaid()
    {
        var (admin, host) = Admin(running: true);
        await admin.OpAsync("Abuela Rosa");
        Assert.Contains("Abuela Rosa", Assert.Single(host.Said));
        Assert.Empty(host.Sent);
        Assert.False(File.Exists(Path.Combine(_folder, "permissions.json")));
    }

    [Fact]
    public async Task APermissionsFileThatCannotBeReadIsNotWrittenOver()
    {
        File.WriteAllText(Path.Combine(_folder, "permissions.json"), "[{ half");
        var (admin, host) = Admin(running: false);
        await admin.OpAsync("Marta Craft");
        Assert.Equal("[{ half", Text("permissions.json"));
        Assert.Single(host.Said);
    }

    [Fact]
    public async Task TheListIsSwitchedInTheFileAndInTheServer()
    {
        var (admin, host) = Admin(running: true);
        await admin.SetWhitelistAsync(false);
        Assert.Equal(["allowlist off"], host.Sent);
        Assert.Contains("allow-list=false", Text("server.properties"));
    }

    [Fact]
    public async Task TheListIsNotSwitchedOnWithoutAccounts()
    {
        File.WriteAllText(Path.Combine(_folder, "server.properties"), "allow-list=false\nonline-mode=false\n");
        var (admin, host) = Admin(running: true);
        await admin.SetWhitelistAsync(true);
        Assert.Empty(host.Sent);
        Assert.Single(host.Said);
        Assert.Contains("allow-list=false", Text("server.properties"));
    }

    /// <summary>A whitelist.json in its folder would be used by the server in place of its own list.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NoneOfJavasListsIsEverWritten(bool running)
    {
        var (admin, _) = Admin(running, "Marta Craft");
        await admin.AddToWhitelistAsync("Leo2011");
        await admin.RemoveFromWhitelistAsync("Leo2011");
        await admin.SetWhitelistAsync(true);
        await admin.OpAsync("Marta Craft");
        await admin.DeopAsync("Marta Craft");
        await admin.KickAsync("Marta Craft");
        await admin.BanAsync("Marta Craft", "why", takeOpAway: true);
        await admin.PardonAsync("Marta Craft");
        foreach (var java in new[] { "whitelist.json", "ops.json", "banned-players.json", "usercache.json" })
            Assert.False(File.Exists(Path.Combine(_folder, java)), java);
    }

    [Theory]
    [InlineData("@a")]
    [InlineData("x\" \"y")]
    public async Task ANameThatIsNotOneReachesNoCommand(string name)
    {
        var (admin, host) = Admin(running: true, name);
        await admin.KickAsync(name);
        await admin.BanAsync(name);
        await admin.OpAsync(name);
        await admin.AddToWhitelistAsync(name);
        Assert.Empty(host.Sent);
    }

    // --- the tab ---

    private ServerViewModel Server() =>
        new(new ServerConfig { Name = "isla", FolderPath = _folder, Type = ServerType.Bedrock, GameVersion = "1.26.71.1" });

    [Fact]
    public void TheListSaysWhatEachOneIsAndWhatCanBeDone() => _ui.Run(() =>
    {
        File.WriteAllText(Path.Combine(_folder, "permissions.json"), $$"""[{"permission":"operator","xuid":"{{Marta}}"}]""");
        var server = Server();
        var players = server.Players;
        players.ConnectedPlayers.Add("Leo2011");
        players.List.EnsureLoaded();

        var marta = players.List.Find("Marta Craft")!;
        Assert.True(marta is { IsOp: true, CanToggleOp: true, CanBan: true, CanUnban: false, CanKick: false });
        var rosa = players.List.Find("Abuela Rosa")!;
        Assert.True(rosa is { IsOp: false, CanToggleOp: false, NeedsAccount: true, CanBan: true });
        Assert.Equal(Localizer.Get("Players_NotYet"), rosa.LastSeenText);
        var leo = players.List.Find("Leo2011")!;
        Assert.True(leo is { CanToggleOp: true, CanKick: true, CanBan: false, CanUnban: true });
        Assert.False(server.HasChatTab);
        Assert.False(players.HasBans);
    });

    [Fact]
    public void WithTheListOffNobodyIsKeptOutNorInvited() => _ui.Run(() =>
    {
        File.WriteAllText(Path.Combine(_folder, "server.properties"),
            "allow-list=false\ndefault-player-permission-level=visitor\n");
        var players = Server().Players;
        players.List.EnsureLoaded();
        Assert.All(players.List.Rows, r => Assert.True(r is { CanBan: false, CanUnban: false, IsVisitor: true }));
        players.List.ShowVisitorsCommand.Execute(null);
        Assert.Equal(2, players.List.Rows.Count);
    });

    /// <summary>"Leo2011" is also a name somebody can have on Java, whose face and skin are not theirs.</summary>
    [Fact]
    public void NothingOfJavasIsAskedAboutAPlayer() => _ui.Run(() =>
    {
        var players = Server().Players;
        players.ConnectedPlayers.Add("Leo2011");
        players.List.EnsureLoaded();
        players.History.OpenCommand.Execute(players.List.Find("Leo2011"));
        var profile = players.History.Details!;
        Assert.False(profile.HasWorldFiles);
        Assert.False(profile.LacksStats);
        Assert.Null(profile.Bust);
        Assert.False(profile.IsFetchingArt);
        // What would fetch the face, since a face that is still coming is null too.
        var fetch = (Delegate)typeof(PlayerListViewModel)
            .GetField("_head", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(players.List)!;
        Assert.NotEqual(typeof(Imaging.PlayerHeads), fetch.Method.DeclaringType);
    });

    [Fact]
    public void AnAnswerThatArrivesOnceItHasStoppedChangesNothing() => _ui.Run(() =>
    {
        var players = Server().Players;
        players.TakeRoster(["Marta Craft"]);
        Assert.Empty(players.ConnectedPlayers);
    });

    private ServerPlayersViewModel Running(List<string> notices)
    {
        var properties = new ServerPropertiesService();
        return new ServerPlayersViewModel(new ServerConfig { FolderPath = _folder, Type = ServerType.Bedrock }, properties,
            new WhitelistService(), new PlayersService(), new PlayersHost(() => true, () => true, _ => { }, _ => { }, _ => { },
                (kind, _) => notices.Add(kind.ToString()), () => { }, () => { }));
    }

    [Fact]
    public void WhoeverIsNewHasJoinedAndWhoeverIsMissingHasLeft() => _ui.Run(() =>
    {
        var notices = new List<string>();
        var players = Running(notices);
        players.TakeRoster(["Marta Craft", "Leo2011"]);
        players.TakeRoster(["Marta Craft", "Leo2011"]);
        players.TakeRoster(["leo2011"]);
        Assert.Equal(["Leo2011"], players.ConnectedPlayers);
        Assert.Equal(["PlayerJoined", "PlayerJoined", "PlayerLeft"], notices);
        players.TakeRoster([]);
        Assert.Empty(players.ConnectedPlayers);
        Assert.Empty(players.OnlineNames);
    });
}
