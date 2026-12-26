using Avalonia.Media.Imaging;
using McServerLauncher.Controls;
using McServerLauncher.Imaging;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// The one list of players: who is in it, what the filters leave, and that keeping it up to date does
/// not take anything away from whoever is using it.
/// </summary>
[Collection("avalonia")]
public class PlayerListViewModelTests : IDisposable
{
    private readonly AvaloniaFixture _ui;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mcsl-plist-" + Path.GetRandomFileName());

    public PlayerListViewModelTests(AvaloniaFixture ui)
    {
        _ui = ui;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* temporary folder */ }
    }

    private static string Entries(params string[] names) => "[" + string.Join(",", names.Select((n, i) =>
        $$"""{"name":"{{n}}","uuid":"11111111-2222-4333-8444-{{i:D12}}"}""")) + "]";

    private void Write(string file, params string[] names) => File.WriteAllText(Path.Combine(_dir, file), Entries(names));

    private ServerPlayersViewModel Players() =>
        new ServerViewModel(new ServerConfig { Name = "survival", FolderPath = _dir }).Players;

    private static IEnumerable<string> Names(PlayerListViewModel list) => list.Rows.Select(r => r.Name);

    [Fact]
    public void EverybodyIsThereOnceWhateverListTheyAreOn() => _ui.Run(() =>
    {
        Write("usercache.json", "Alex", "Steve");
        Write("ops.json", "steve", "NeverJoined");
        Write("banned-players.json", "Griefer");
        var players = Players();
        players.ConnectedPlayers.Add("Newcomer");

        players.List.EnsureLoaded();

        Assert.Equal(["Newcomer", "Alex", "Griefer", "NeverJoined", "Steve"], Names(players.List));
        Assert.True(players.List.Find("Steve")!.IsOp);
        Assert.True(players.List.Find("griefer")!.IsBanned);
        Assert.True(players.List.Find("Newcomer")!.IsOnline);
    });

    /// <summary>A plugin writes what it likes: colour codes, line breaks.</summary>
    [Fact]
    public void ABannedPlayerSaysWhy() => _ui.Run(() =>
    {
        File.WriteAllText(Path.Combine(_dir, "banned-players.json"), """
            [{"name":"Alex","created":"2026-12-24 12:05:09 +0000","reason":"\u00a7cStole\nthe \u00a7lbeacon"},
             {"name":"Kai","reason":"Banned by an operator."}]
            """);
        var list = Players().List;

        list.EnsureLoaded();

        var alex = list.Find("Alex")!;
        Assert.EndsWith("Stole the beacon", alex.RowText);
        Assert.StartsWith(alex.LastSeenText, alex.RowText);
        Assert.EndsWith("Stole the beacon", alex.CardText);
        Assert.EndsWith("Stole the beacon", alex.RowTip);
        Assert.Contains("2026", alex.BanStory);
        var kai = list.Find("Kai")!;
        var none = Localizer.Get("Players_BanNoReason");
        Assert.Equal((kai.LastSeenText + " · " + none, none, none, none), (kai.RowText, kai.CardText, kai.RowTip, kai.BanStory));
    });

    [Fact]
    public void WhatWasAnsweredAboutAnOperatorIsWhereTheNextQuestionStarts() => _ui.Run(() =>
    {
        Write("ops.json", "Alex", "Steve");
        Write("usercache.json", "Alex", "Kai", "Steve");
        var list = Players().List;
        var kept = new List<bool>();
        list.BanTakesOpAwayChosen += kept.Add;
        list.EnsureLoaded();
        PlayerRowViewModel Ask(string name, bool? answer)
        {
            var row = list.Find(name)!;
            row.AskBanCommand.Execute(null);
            if (answer is { } a) row.TakesOpAway = a;
            return row;
        }

        Assert.False(Ask("Alex", null).TakesOpAway);          // as Minecraft does, until told otherwise
        Ask("Alex", true).CancelBanCommand.Execute(null);     // not going through with it is no answer
        Ask("Kai", true).ConfirmBanCommand.Execute(null);     // nor is it about somebody with nothing to take
        Assert.Empty(kept);

        Ask("Alex", true).ConfirmBanCommand.Execute(null);
        Assert.Equal([true], kept);
        Assert.True(Ask("Steve", null).TakesOpAway);
    });

    [Fact]
    public void WhoeverIsOnTheWhitelistIsAlsoInTheListWithTheSameRow() => _ui.Run(() =>
    {
        Write("usercache.json", "Alex");
        Write("whitelist.json", "Zoe", "Alex");
        var list = Players().List;

        list.EnsureLoaded();

        Assert.Equal(["Alex", "Zoe"], Names(list));
        Assert.Equal(["Zoe", "Alex"], list.Whitelisted.Select(r => r.Name));
        Assert.Same(list.Find("Zoe"), list.Whitelisted[0]);
    });

    [Fact]
    public void TheFiltersLeaveTheirOwnAndTheNumbersCountEverybody() => _ui.Run(() =>
    {
        Write("usercache.json", "Alex", "Steve", "Kai");
        Write("ops.json", "Steve");
        Write("banned-players.json", "Kai");
        var players = Players();
        players.ConnectedPlayers.Add("Alex");
        var list = players.List;
        list.EnsureLoaded();

        list.ShowOpsCommand.Execute(null);
        Assert.Equal(["Steve"], Names(list));
        list.ShowBannedCommand.Execute(null);
        Assert.Equal(["Kai"], Names(list));
        list.ShowOnlineCommand.Execute(null);
        Assert.Equal(["Alex"], Names(list));

        list.Search = "zzz";
        list.Refresh();
        Assert.True(list.IsEmpty);
        Assert.EndsWith("(3)", list.AllText);
        Assert.EndsWith("(1)", list.OnlineText);

        list.ShowAllCommand.Execute(null);
        list.Search = "ST";
        list.Refresh();
        Assert.Equal(["Steve"], Names(list));
    });

    [Fact]
    public void ALongListIsDrawnAPageAtATime() => _ui.Run(() =>
    {
        Write("usercache.json", Enumerable.Range(0, 150).Select(i => $"player{i:D3}").ToArray());
        var list = Players().List;

        list.EnsureLoaded();
        Assert.Equal(PlayerListViewModel.PageSize, list.Rows.Count);
        Assert.True(list.HasMore);

        for (var i = 0; i < 4; i++) list.ShowMoreCommand.Execute(null);
        Assert.Equal(150, list.Rows.Count);
        Assert.False(list.HasMore);
    });

    /// <summary>Building every row again on each join is what made a busy server's list stutter.</summary>
    [Fact]
    public void SomebodyJoiningMovesOneRowAndLeavesTheOthersAlone() => _ui.Run(() =>
    {
        Write("usercache.json", "Alex", "Kai", "Steve");
        var players = Players();
        var list = players.List;
        list.EnsureLoaded();
        var changes = 0;
        list.Rows.CollectionChanged += (_, _) => changes++;

        players.ConnectedPlayers.Add("Steve");
        list.Refresh();

        Assert.Equal(["Steve", "Alex", "Kai"], Names(list));
        Assert.Equal(1, changes);
    });

    /// <summary>A player joining must not wipe the reason being written, nor the box it is written in.</summary>
    [Fact]
    public void ARefreshWaitsForAnOpenBanQuestion() => _ui.Run(() =>
    {
        Write("usercache.json", "Alex", "Steve");
        var players = Players();
        var list = players.List;
        list.EnsureLoaded();
        var steve = list.Find("Steve")!;
        var replaced = 0;
        list.Rows.CollectionChanged += (_, _) => replaced++;

        steve.AskBanCommand.Execute(null);
        steve.BanReason = "half a rea";
        players.ConnectedPlayers.Add("Newcomer");
        list.Refresh();

        Assert.Equal(0, replaced);
        Assert.True(steve.IsAskingBan);
        Assert.Equal("half a rea", steve.BanReason);

        steve.CancelBanCommand.Execute(null);

        Assert.False(steve.IsAskingBan);
        Assert.Equal("Newcomer", list.Rows[0].Name);
    });

    [Fact]
    public void OnlyOneQuestionIsOpenAtATime() => _ui.Run(() =>
    {
        Write("usercache.json", "Alex", "Steve");
        var list = Players().List;
        list.EnsureLoaded();

        list.Find("Alex")!.AskBanCommand.Execute(null);
        list.Find("Steve")!.AskBanCommand.Execute(null);

        Assert.False(list.Find("Alex")!.IsAskingBan);
        Assert.True(list.Find("Steve")!.IsAskingBan);

        list.ShowOnlineCommand.Execute(null);
        Assert.False(list.Find("Steve")!.IsAskingBan);
    });

    [Fact]
    public void BanningAndPardoningFromARowChangeTheFileAndTheRow() => _ui.Run(() =>
    {
        Write("usercache.json", "Steve");
        var list = Players().List;
        list.EnsureLoaded();
        var steve = list.Find("Steve")!;

        steve.AskBanCommand.Execute(null);
        steve.BanReason = "spam";
        steve.ConfirmBanCommand.Execute(null);   // no wait anywhere: the usercache says who it is
        list.Refresh();

        Assert.True(steve.IsBanned);
        Assert.False(steve.IsAskingBan);
        Assert.False(steve.CanChange);
        Assert.True(steve.CanUnban);
        Assert.Contains("spam", File.ReadAllText(Path.Combine(_dir, "banned-players.json")));

        steve.UnbanCommand.Execute(null);
        list.Refresh();
        Assert.False(steve.IsBanned);
        Assert.Same(steve, Assert.Single(list.Rows));
    });

    /// <summary>A ban leaves the player in ops.json: lifting it to take the rights away would be absurd.</summary>
    [Fact]
    public void SomebodyBannedCanStillLoseOperatorRights() => _ui.Run(() =>
    {
        Write("ops.json", "Rogue");
        Write("banned-players.json", "Rogue", "Griefer");
        var list = Players().List;
        list.EnsureLoaded();
        var rogue = list.Find("Rogue")!;
        Assert.True(rogue.CanToggleOp);
        Assert.False(list.Find("Griefer")!.CanToggleOp);

        rogue.ToggleOpCommand.Execute(null);
        list.Refresh();

        Assert.False(rogue.IsOp);
        Assert.True(rogue.IsBanned);
        Assert.False(rogue.CanToggleOp);
    });

    [Fact]
    public void OperatorRightsAreGivenAndTakenWithTheSameButton() => _ui.Run(() =>
    {
        Write("usercache.json", "Steve");
        var list = Players().List;
        list.EnsureLoaded();
        var steve = list.Find("Steve")!;
        var give = steve.OpText;

        steve.ToggleOpCommand.Execute(null);
        list.Refresh();
        Assert.True(steve.IsOp);
        Assert.NotEqual(give, steve.OpText);

        steve.ToggleOpCommand.Execute(null);
        list.Refresh();
        Assert.False(steve.IsOp);
    });

    [Fact]
    public void WhatGoesWrongIsSaidInTheTabUntilSomethingElseIsDone() => _ui.Run(() =>
    {
        Write("usercache.json", "Steve");
        var players = Players();
        players.List.EnsureLoaded();
        File.WriteAllText(Path.Combine(_dir, "ops.json"), "broken");

        players.List.Find("Steve")!.ToggleOpCommand.Execute(null);
        Assert.Contains("ops.json", players.Problem);
        Assert.DoesNotContain("[", players.Problem);

        File.Delete(Path.Combine(_dir, "ops.json"));
        players.List.Find("Steve")!.ToggleOpCommand.Execute(null);
        Assert.False(players.HasProblem);
    });

    [Fact]
    public void AFaceIsAskedForOncePerPlayerOnScreen() => _ui.Run(() =>
    {
        Write("usercache.json", Enumerable.Range(0, 100).Select(i => $"player{i:D3}").ToArray());
        var asked = new List<string>();
        var list = new PlayerListViewModel(Players(), name =>
        {
            asked.Add(name);
            return Task.FromResult<Bitmap?>(null);
        });

        list.EnsureLoaded();
        list.Refresh();
        list.Refresh();

        Assert.Equal(PlayerListViewModel.PageSize, asked.Count);
        Assert.Equal(asked.Count, asked.Distinct().Count());
    });

    [Theory]
    [InlineData("Steve", true)]
    [InlineData(".Steve", false)]
    [InlineData("a b", false)]
    [InlineData("../x", false)]
    public void OnlyAJavaNameIsSentOutForItsFace(string name, bool sent) =>
        Assert.Equal(sent, PlayerHeads.UrlOf(name) is not null);

    [Fact]
    public void RowsOrCardsIsOneChoiceForEveryServerAndIsRemembered() => _ui.Run(() =>
    {
        var data = Path.Combine(_dir, "app");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "servers.json"),
            System.Text.Json.JsonSerializer.Serialize(new[]
            {
                new ServerConfig { Name = "one", FolderPath = Path.Combine(_dir, "one") },
                new ServerConfig { Name = "two", FolderPath = Path.Combine(_dir, "two") }
            }));

        var vm = new MainViewModel(data);
        Assert.Equal(2, vm.Servers.Count);
        Assert.All(vm.Servers, s => Assert.False(s.Players.List.IsGrid));

        vm.Servers[0].Players.List.ShowAsGridCommand.Execute(null);
        Assert.All(vm.Servers, s => Assert.True(s.Players.List.IsGrid));

        Assert.True(new AppSettingsService(data).Load().PlayersAsGrid);
        Assert.All(new MainViewModel(data).Servers, s => Assert.True(s.Players.List.IsGrid));
    });

    [Theory]
    [InlineData(25, "Time_OneDayAgo")]
    [InlineData(47, "Time_OneDayAgo")]
    public void OneDayIsNotSaidInThePlural(int hours, string key) =>
        Assert.Equal(McServerLauncher.Localization.Localizer.Get(key),
            RelativeTime.Ago(DateTime.UnixEpoch, DateTime.UnixEpoch.AddHours(hours)));

    [Theory]
    [InlineData(100, 1)]
    [InlineData(210, 1)]
    [InlineData(427, 1)]
    [InlineData(428, 2)]
    [InlineData(900, 4)]
    [InlineData(double.PositiveInfinity, 1)]
    public void AsManyCardsToARowAsFit(double width, int columns) =>
        Assert.Equal(columns, CardGridPanel.ColumnsIn(width, 210, 8));
}
