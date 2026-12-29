using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>Which processes count as a Playit the user started themselves.</summary>
public class PlayitHandStartedAgentTests
{
    private const string Own = @"C:\Users\x\AppData\Local\McServerLauncher\playit-agent\playitd.exe";

    [Theory]
    [InlineData("playitd", @"C:\Program Files\playit_gg\bin\playitd.exe")]
    [InlineData("playitd", @"D:\juegos\playit\playitd.exe")]
    [InlineData("playit-windows-x86_64-signed", @"C:\Users\x\Downloads\playit-windows-x86_64-signed.exe")]
    [InlineData("playit", @"C:\Users\x\Desktop\playit.exe")]
    [InlineData("PLAYITD.EXE", @"C:\tools\playitd.exe")]
    public void AnAgentOpenedByHandCounts(string name, string path) =>
        Assert.True(PlayitManager.IsHandStartedAgent(name, path, Own));

    [Fact]
    public void TheAppsOwnAgentDoesNot() =>
        Assert.False(PlayitManager.IsHandStartedAgent("playitd", Own.ToUpperInvariant(), Own));

    [Fact]
    public void AnAgentWhosePathCannotBeReadCounts() =>
        // Ours is always readable, so one that is not belongs to someone else.
        Assert.True(PlayitManager.IsHandStartedAgent("playitd", null, Own));

    [Theory]
    [InlineData("playitd-service")]
    [InlineData("playitd-tray")]
    [InlineData("playit-gui")]
    [InlineData("playitd-windows-setup")]
    [InlineData("notepad")]
    [InlineData("chrome")]
    public void HelpersAndOtherProgramsDoNot(string name) =>
        Assert.False(PlayitManager.IsHandStartedAgent(name, @"C:\x\" + name + ".exe", Own));
}
