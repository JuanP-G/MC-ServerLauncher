using McServerLauncher.Localization;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>The line that says who could not get in, and what its button does.</summary>
public class JoinNoticeTests
{
    private readonly List<string> _done = [];
    private bool _mods, _works = true;
    private TaskCompletionSource? _hold;

    private JoinNoticeViewModel Notice() => new(new JoinNoticeHost(
        FloodgatePrefix: () => ".",
        HasMods: () => _mods,
        AddToWhitelist: name => Act("add " + name),
        Pardon: name => Act("pardon " + name),
        CanSendMods: () => true,
        SendMods: () => _done.Add("mods"),
        OpenPlayerLimit: () => _done.Add("limit")));

    private async Task<bool> Act(string what)
    {
        _done.Add(what);
        if (_hold is { } hold) await hold.Task;
        return _works;
    }

    private static string Line(string player, string said) =>
        $"[22:13:47] [Server thread/INFO]: {player} (/127.0.0.1:63294) lost connection: {said}";

    private const string NotListed = "You are not white-listed on this server!";
    private const string Banned = "You are banned from this server.";
    private const string NoMods = "This server requires Fabric Loader and Fabric API installed on your client!";

    [Theory]
    [InlineData(NotListed, "Join_NotWhitelisted", "add Ana")]
    [InlineData(Banned, "Join_Banned", "pardon Ana")]
    [InlineData("The server is full!", "Join_Full", "limit")]
    [InlineData(NoMods, "Join_Mods", "mods")]
    public async Task EachReasonIsSaidWithItsWayOut(string said, string text, string fix)
    {
        var notice = Notice();
        notice.Read(Line("Ana", said));

        Assert.Equal("Ana", notice.Player);
        Assert.Equal(Localizer.Get(text), notice.Text);
        await notice.FixCommand.ExecuteAsync(null);
        Assert.Equal([fix], _done);
    }

    [Theory]
    // Never an offer to turn the account check off: it would open the server to anybody's name.
    [InlineData("Failed to verify username!", "Join_Unverified")]
    [InlineData("Your IP address is banned from this server.", "Join_AddressBanned")]
    [InlineData("Authentication servers are down. Please try again later. Sorry!", "Join_AuthDown")]
    public void WhatTheAppCannotPutRightHasNoButton(string said, string text)
    {
        var notice = Notice();
        notice.Read(Line("Ana", said));

        Assert.Equal(Localizer.Get(text), notice.Text);
        Assert.False(notice.HasFix);
    }

    /// <summary>It comes back every few hours, and there is nobody to let in.</summary>
    [Fact]
    public void PlayitsProbeTurnedAwayIsNoNews()
    {
        var notice = Notice();
        notice.Read(Line(PlayitProbe.Name, NotListed));

        Assert.False(notice.IsShown);
    }

    [Fact]
    public async Task ItTurnsIntoGoodNewsAndGoesWhenThePlayerGetsIn()
    {
        var notice = Notice();
        notice.Read(Line("Ana", NotListed));
        await notice.FixCommand.ExecuteAsync(null);

        Assert.True(notice.IsDone);
        Assert.Equal(Localizer.Get("Join_Added"), notice.Text);
        Assert.False(notice.HasFix);

        notice.Joined("Bea");
        Assert.True(notice.IsShown);
        notice.Joined("ana");
        Assert.False(notice.IsShown);
    }

    [Fact]
    public async Task ABanTheServerDidNotLiftIsNotCalledLifted()
    {
        _works = false;
        var notice = Notice();
        notice.Read(Line("Ana", Banned));
        await notice.FixCommand.ExecuteAsync(null);

        Assert.False(notice.IsDone);
        Assert.Equal(Localizer.Get("Join_StillBanned"), notice.Text);
        Assert.True(notice.HasFix);
    }

    [Fact]
    public void TryingAgainIsTheSameNotice()
    {
        var notice = Notice();
        notice.Read(Line("Ana", NotListed));
        var turn = notice.Turn;
        notice.Read(Line("Ana", NotListed));

        Assert.Equal(turn, notice.Turn);
    }

    [Fact]
    public async Task ANewPlayerWaitsWhileTheButtonOfAnotherWorks()
    {
        _hold = new TaskCompletionSource();
        var notice = Notice();
        notice.Read(Line("Ana", NotListed));
        var working = notice.FixCommand.ExecuteAsync(null);
        notice.Read(Line("Bea", Banned));
        Assert.Equal("Ana", notice.Player);

        _hold.SetResult();
        await working;

        Assert.Equal("Bea", notice.Player);
        Assert.Equal(["add Ana"], _done);
    }

    [Theory]
    [InlineData("Disconnected")]
    [InlineData("Timed out")]
    [InlineData("Internal Exception: java.net.SocketException: Connection reset")]
    public void ADropWhileJoiningOnlyMeansSomethingWithMods(string said)
    {
        var notice = Notice();
        notice.Read(Line("Ana", said));
        Assert.False(notice.IsShown);

        _mods = true;
        notice.Read(Line("Ana", said));
        Assert.Equal(Localizer.Get("Join_MaybeMods"), notice.Text);
        Assert.True(notice.HasFix);
    }

    [Fact]
    public void ABedrockPlayerIsNotOfferedModsNorCommandsThatDoNotKnowThem()
    {
        var notice = Notice();
        notice.Read(Line(".Steve", NoMods));
        Assert.Equal(Localizer.Get("Join_ModsBedrock"), notice.Text);
        Assert.False(notice.HasFix);

        notice.Read(Line(".Steve", NotListed));
        Assert.False(notice.HasFix);
    }

    [Fact]
    public void AReasonNobodyKnowsIsToldInTheServersWords()
    {
        var notice = Notice();
        notice.Read(Line("Ana", "Maintenance until 20:00, from 203.0.113.7:25565 " + new string('x', 300)));

        Assert.Contains("Maintenance until 20:00", notice.Text);
        Assert.DoesNotContain("203.0.113.7", notice.Text);
        Assert.True(notice.Text.Length < 220);
        Assert.False(notice.HasFix);
    }

    [Fact]
    public void StoppingTheServerTakesItAway()
    {
        var notice = Notice();
        notice.Read(Line("Ana", NotListed));
        notice.ServerStopped();

        Assert.False(notice.IsShown);
    }
}
