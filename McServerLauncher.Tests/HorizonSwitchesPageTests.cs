using Avalonia.Controls;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.Views.ServerSettings;

namespace McServerLauncher.Tests;

/// <summary>Horizon's anticheat and chat filter on the Game page, with real controls.</summary>
[Collection("avalonia")]
public class HorizonSwitchesPageTests(AvaloniaFixture ui) : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mcl-switches-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private ServerSettingsDraft Draft(ServerType type, string toml = "")
    {
        File.WriteAllText(HorizonConfig.PathIn(_folder), "[engine]\nresources = \"x\"\n" + toml);
        return new ServerSettingsDraft(new ServerConfig { FolderPath = _folder, Type = type });
    }

    private static T Named<T>(Control root, string name) where T : Control => root.FindControl<T>(name)!;

    [Fact]
    public void TheyShowWhatTheFileSaysAndOnWhenItSaysNothing() => ui.Run(() =>
    {
        var page = new GameSection(Draft(ServerType.Horizon, "[chat_filter]\nenabled = false\n"));

        Assert.True(Named<Border>(page, "AnticheatCard").IsVisible);
        Assert.True(Named<ToggleSwitch>(page, "AnticheatToggle").IsChecked);
        Assert.False(Named<ToggleSwitch>(page, "ChatFilterToggle").IsChecked);
    });

    [Fact]
    public void TurningOneOffIsAChangeToSave() => ui.Run(() =>
    {
        var draft = Draft(ServerType.Horizon);
        var page = new GameSection(draft);

        Named<ToggleSwitch>(page, "AnticheatToggle").IsChecked = false;

        Assert.Equal("false", draft.Get(HorizonConfig.TomlPrefix + "anticheat.enabled"));
    });

    [Fact]
    public void OtherServersDoNotHaveThem() => ui.Run(() =>
    {
        var page = new GameSection(Draft(ServerType.Paper));

        Assert.False(Named<Border>(page, "AnticheatCard").IsVisible);
        Assert.False(Named<Border>(page, "ChatFilterCard").IsVisible);
    });
}
