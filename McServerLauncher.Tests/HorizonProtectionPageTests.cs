using Avalonia.Controls;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views.ServerSettings;

namespace McServerLauncher.Tests;

/// <summary>Horizon's Protection page, with real controls.</summary>
[Collection("avalonia")]
public class HorizonProtectionPageTests(AvaloniaFixture ui) : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mcl-protection-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private ServerSettingsDraft Draft(string toml = "")
    {
        File.WriteAllText(HorizonConfig.PathIn(_folder), "[engine]\nresources = \"x\"\n" + toml);
        return new ServerSettingsDraft(new ServerConfig { FolderPath = _folder, Type = ServerType.Horizon });
    }

    private static T Named<T>(Control root, string name) where T : Control => root.FindControl<T>(name)!;

    private static string Picked(Control page, string name) =>
        (string)((ComboBoxItem)Named<ComboBox>(page, name).SelectedItem!).Tag!;

    private static void Pick(Control page, string name, string tag)
    {
        var box = Named<ComboBox>(page, name);
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag! == tag);
    }

    private static string Line(ServerSettingsDraft draft, string name) =>
        draft.Get(HorizonConfig.TomlPrefix + name);

    [Fact]
    public void AFileThatSaysNothingShowsHorizonsDefaultsAndNothingToSave() => ui.Run(() =>
    {
        var draft = Draft();
        var page = new ProtectionSection(draft);

        Assert.True(Named<ToggleSwitch>(page, "AnticheatToggle").IsChecked);
        Assert.True(Named<ToggleSwitch>(page, "ChatFilterToggle").IsChecked);
        Assert.Equal("act", Picked(page, "CombatMode"));
        Assert.Equal("act", Picked(page, "GroundMode"));
        Assert.Equal("log", Picked(page, "TimerMode"));
        Assert.Equal("log", Picked(page, "PredictionMode"));
        Assert.Equal(2, Named<NumericUpDown>(page, "MuteAfterBox").Value);
        Assert.False(draft.IsPageDirty(ServerSettingsPage.Protection));
    });

    [Fact]
    public void ItShowsWhatTheFileSays() => ui.Run(() =>
    {
        var page = new ProtectionSection(Draft(
            "[anticheat.combat]\nsetback = 0\nalert = 0\nkick = 0\n[anticheat.ground]\nenabled = false\n" +
            "[anticheat.timer]\nkick = 20\nban_after = 3\n[chat_filter]\nenabled = false\n"));

        Assert.Equal("log", Picked(page, "CombatMode"));
        Assert.Equal("off", Picked(page, "GroundMode"));
        Assert.Equal("act", Picked(page, "TimerMode"));
        Assert.Equal("3", Picked(page, "TimerBan"));
        Assert.False(Named<ToggleSwitch>(page, "ChatFilterToggle").IsChecked);
        Assert.False(Named<Border>(page, "ChatFilterDetails").IsEnabled);
    });

    [Fact]
    public void TrustingACheckWritesItsLevels() => ui.Run(() =>
    {
        var draft = Draft();
        var page = new ProtectionSection(draft);

        Pick(page, "TimerMode", "act");

        Assert.Equal("2", Line(draft, "anticheat.timer.setback"));
        Assert.Equal("5", Line(draft, "anticheat.timer.alert"));
        Assert.Equal("20", Line(draft, "anticheat.timer.kick"));
        Assert.True(draft.IsPageDirty(ServerSettingsPage.Protection));
    });

    [Fact]
    public void GoingBackToWhatIsSavedLeavesNothingToSave() => ui.Run(() =>
    {
        var draft = Draft("[anticheat.combat]\nkick = 40\n");
        var page = new ProtectionSection(draft);

        Pick(page, "CombatMode", "off");
        Assert.True(draft.IsDirty);
        Pick(page, "CombatMode", "log");
        Pick(page, "CombatMode", "act");

        Assert.Equal("40", Line(draft, "anticheat.combat.kick"));
        Assert.False(draft.IsDirty);
    });

    [Fact]
    public void TurningACheckOffLeavesItsLevelsAlone() => ui.Run(() =>
    {
        var draft = Draft();
        var page = new ProtectionSection(draft);

        Pick(page, "TimerMode", "act");
        Pick(page, "TimerMode", "off");

        Assert.Equal("false", Line(draft, "anticheat.timer.enabled"));
        Assert.Equal(string.Empty, Line(draft, "anticheat.timer.kick"));
    });

    [Fact]
    public void TheRecordShowsItsLastLines() => ui.Run(() =>
    {
        Directory.CreateDirectory(Path.Combine(_folder, "logs"));
        File.WriteAllLines(Path.Combine(_folder, "logs", "anticheat.log"), ["one", "two"]);

        var page = new ProtectionSection(Draft());

        Assert.Equal("one" + Environment.NewLine + "two", Named<TextBox>(page, "LogText").Text);
    });

    [Theory]
    [InlineData(ServerType.Horizon, true)]
    [InlineData(ServerType.Paper, false)]
    [InlineData(ServerType.Pumpkin, false)]
    public void OnlyHorizonHasThePage(ServerType type, bool offered) =>
        Assert.Equal(offered, ServerSettingsPages.IsOffered(ServerSettingsPage.Protection, type));
}
