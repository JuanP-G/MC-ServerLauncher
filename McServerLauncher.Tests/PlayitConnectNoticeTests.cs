using System.Text.RegularExpressions;
using McServerLauncher.Localization;
using McServerLauncher.ViewModels;
using McServerLauncher.Views;
using Xunit;

namespace McServerLauncher.Tests;

/// <summary>What connecting Playit has to say: a strip in the window, not a window of its own.</summary>
public class PlayitConnectNoticeTests
{
    [Fact]
    public void AConnectionThatWentWellSaysNothing() =>
        Assert.Empty(PlayitConnection.Notes(keyNotProtected: false, overLimit: false));

    [Fact]
    public void EachThingThatWentLessThanWellIsSaidOnce() =>
        Assert.Equal(
            [Localizer.Get("Msg_PlayitKeyNotProtected"), Localizer.Get("Msg_AgentOverLimit")],
            PlayitConnection.Notes(keyNotProtected: true, overLimit: true));

    [Fact]
    public void TheStripShowsWhileThereIsSomethingToSay()
    {
        var strip = new PlayitNoticeViewModel();
        var changed = new List<string?>();
        strip.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        strip.Show(["one", "two"]);
        Assert.True(strip.IsShown);
        Assert.Equal("one" + Environment.NewLine + "two", strip.Text);
        Assert.Contains(nameof(PlayitNoticeViewModel.IsShown), changed);

        strip.DismissCommand.Execute(null);
        Assert.False(strip.IsShown);

        strip.Show(["again"]);
        strip.Show([]);             // the next attempt went well, or the account was disconnected
        Assert.False(strip.IsShown);
    }

    [Fact]
    public void TheWindowBindsTheStripToNamesItHas()
    {
        var window = File.ReadAllText(Path.Combine(LocalizationTests.RepoRoot(),
            "McServerLauncher", "Views", "MainWindow.axaml"));
        var names = Regex.Matches(window, @"\{Binding PlayitNotice\.(\w+)\}").Select(m => m.Groups[1].Value).ToList();

        Assert.Equal(["IsShown", "Text", "DismissCommand"], names);
        Assert.All(names, name => Assert.NotNull(typeof(PlayitNoticeViewModel).GetProperty(name)));
        Assert.NotNull(typeof(MainViewModel).GetProperty("PlayitNotice"));
    }

    [Fact]
    public void ConnectingOpensNoWindowOfItsOwnForThem()
    {
        var source = File.ReadAllText(Path.Combine(LocalizationTests.RepoRoot(),
            "McServerLauncher", "Views", "PlayitConnection.cs"));

        Assert.DoesNotContain("MessageBox", source);
    }
}
