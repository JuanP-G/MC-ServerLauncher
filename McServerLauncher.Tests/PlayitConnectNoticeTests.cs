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
        var strip = new NoticeViewModel();
        var changed = new List<string?>();
        strip.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        strip.Say("one");
        Assert.True(strip.IsShown);
        Assert.Contains(nameof(NoticeViewModel.IsShown), changed);

        strip.DismissCommand.Execute(null);
        Assert.False(strip.IsShown);

        strip.Say("again");
        strip.Say("");              // the next attempt went well, or the account was disconnected
        Assert.False(strip.IsShown);
    }

    [Fact]
    public void TheWindowBindsTheStripToNamesItHas()
    {
        var window = File.ReadAllText(Path.Combine(LocalizationTests.RepoRoot(),
            "McServerLauncher", "Views", "MainWindow.axaml"));

        Assert.Contains("<controls:NoticeStrip Grid.Row=\"2\"", window);
        Assert.Contains("DataContext=\"{Binding PlayitNotice}\"", window);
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
