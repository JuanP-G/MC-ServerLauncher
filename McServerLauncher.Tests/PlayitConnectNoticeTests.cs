using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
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
    public async Task TheAnswerIsKeptAndTheStripIsToldOnce()
    {
        // A write key: with an agent's key it would start the agent for real.
        var folder = Directory.CreateTempSubdirectory("mcsl-connect").FullName;
        try
        {
            var settings = new AppSettings();
            var told = new List<IReadOnlyList<string>>();

            var key = await PlayitConnection.ConnectAsync(settings, new AppSettingsService(folder),
                () => Task.FromResult<PlayitAnswer?>(new(null, null, AgentOverLimit: false, WriteKey: "typed")),
                told.Add);

            Assert.Equal("typed", key);
            Assert.Equal("typed", settings.PlayitApiKey);
            Assert.Single(told);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task GivingUpChangesNothingAndSaysNothing()
    {
        var folder = Directory.CreateTempSubdirectory("mcsl-connect").FullName;
        try
        {
            var settings = new AppSettings();

            Assert.Null(await PlayitConnection.ConnectAsync(settings, new AppSettingsService(folder),
                () => Task.FromResult<PlayitAnswer?>(null), _ => Assert.Fail("nothing to say")));

            Assert.False(PlayitConnection.IsConnected(settings));
            Assert.Empty(Directory.GetFiles(folder));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task AConnectedAccountIsNotAskedForAgain() =>
        Assert.Equal("saved", await PlayitConnection.EnsureAsync(
            new AppSettings { PlayitApiKey = "saved" }, new AppSettingsService(Path.GetTempPath()),
            () => throw new InvalidOperationException("asked"), _ => { }));
}
