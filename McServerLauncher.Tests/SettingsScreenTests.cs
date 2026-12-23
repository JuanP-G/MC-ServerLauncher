using Avalonia.Controls;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views;
using McServerLauncher.Views.ServerSettings;

namespace McServerLauncher.Tests;

/// <summary>The settings screen saving as it goes.</summary>
public class SettingsScreenTests
{
    private static (SettingsViewModel Vm, AppSettings Settings, List<AppSettings> Saves) Make()
    {
        var settings = new AppSettings();
        var saves = new List<AppSettings>();
        var vm = new SettingsViewModel(null, settings, new AppSettingsService(), () => { }, () => { })
        {
            SaveOverride = s => saves.Add(s),
        };
        return (vm, settings, saves);
    }

    [Fact]
    public void FlippingASwitchSavesStraightAway()
    {
        var (vm, settings, saves) = Make();

        vm.CloseToTray = !settings.CloseToTray;

        Assert.Single(saves);
        Assert.Equal(vm.CloseToTray, settings.CloseToTray);
    }

    [Fact]
    public void AColourHalfTypedIsNotSaved()
    {
        // "#E0" is what the box holds half way through typing "#E05561".
        var (vm, settings, saves) = Make();
        var before = settings.Notifications.ColorError;

        vm.ColorError = "#E0";

        Assert.Empty(saves);
        Assert.Equal(before, settings.Notifications.ColorError);

        vm.ColorError = "#112233";
        vm.CommitColours();   // typing paused

        Assert.Single(saves);
        Assert.Equal("#112233", settings.Notifications.ColorError);
    }

    [Fact]
    public void ConsoleColoursAreAppliedOnlyWhenValid()
    {
        var settings = new AppSettings();
        var applied = 0;
        var vm = new SettingsViewModel(null, settings, new AppSettingsService(), () => applied++, () => { })
        {
            SaveOverride = _ => { },
        };

        vm.ConsoleChatColor = "nope";
        vm.ConsoleChatColor = "#123456";
        vm.CommitColours();   // typing paused

        Assert.Equal(1, applied);
        Assert.Equal("#123456", settings.ConsoleChatColor);
    }

    [Fact]
    public void ResettingPutsBackTheShippedColours()
    {
        var (vm, settings, _) = Make();
        vm.ColorInfo = "#000000";
        vm.ConsolePlayersColor = "#000000";

        vm.ResetColorsCommand.Execute(null);

        Assert.Equal(NotificationPalette.DefaultInfo, settings.Notifications.ColorInfo);
        Assert.Equal(ConsoleColors.DefaultPlayers, settings.ConsolePlayersColor);
    }

    [Fact]
    public void ThePagesAreExclusive()
    {
        var (vm, _, _) = Make();

        vm.ShowColorsCommand.Execute(null);

        Assert.True(vm.IsColorsPage);
        Assert.False(vm.IsGeneralPage);
        Assert.False(vm.IsNotificationsPage);
        Assert.False(vm.IsNewsPage);
    }

    [Fact]
    public void TheAnnouncementsPageIsOneOfThePages()
    {
        var (vm, _, _) = Make();

        vm.ShowNewsCommand.Execute(null);

        Assert.True(vm.IsNewsPage);
        Assert.False(vm.IsGeneralPage);
        Assert.False(vm.IsNotificationsPage);
        Assert.False(vm.IsColorsPage);
        Assert.False(vm.IsPlayersPage);
    }

    [Fact]
    public void TheAnnouncementsAreOnByDefaultAndTheSwitchSavesStraightAway()
    {
        var (vm, settings, saves) = Make();
        Assert.True(vm.ShowAnnouncements);

        vm.ShowAnnouncements = false;

        Assert.False(settings.ShowAnnouncements);
        Assert.Single(saves);

        vm.ShowAnnouncements = false;   // nothing moved: nothing written
        Assert.Single(saves);
    }

    [Fact]
    public void ThePickerOffersEveryStyleOfMarkWithAWordForEach()
    {
        var (vm, _, _) = Make();

        Assert.Equal(Enum.GetValues<NewsBadgeStyle>().OrderBy(s => s), vm.BadgeOptions.Select(o => o.Style).OrderBy(s => s));
        Assert.All(vm.BadgeOptions, o =>
        {
            Assert.False(string.IsNullOrWhiteSpace(o.Name));
            Assert.DoesNotContain("News_", o.Name);   // a key that was not found comes back as itself
        });
    }

    [Fact]
    public void TheStylePickedIsSavedByThePickerItself()
    {
        // The view only saves the switches it sees flip; a picker has to save in its own setter.
        var (vm, settings, saves) = Make();
        Assert.Equal(NewsBadgeStyle.Number, vm.SelectedBadgeOption.Style);

        vm.SelectedBadgeOption = vm.BadgeOptions.Single(o => o.Style == NewsBadgeStyle.Pulse);

        Assert.Equal(NewsBadgeStyle.Pulse, settings.NewsBadge);
        Assert.Equal(NewsBadgeStyle.Pulse, vm.SelectedBadgeOption.Style);
        Assert.Single(saves);
    }
}

/// <summary>The Bedrock port in a server's configuration.</summary>
[Collection("avalonia")]
public class BedrockPortSettingTests(AvaloniaFixture ui) : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mcl-bport-" + Guid.NewGuid()
        .ToString("N"));

    public void Dispose()
    {
        // Saving a Bedrock port makes the app look at the firewall again, which reads Geyser's
        // config.yml on a background thread: the file may still be open for a moment.
        try
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }
        catch (IOException) { /* best-effort */ }
    }

    private ServerConfig Server(bool crossplay)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "server.properties"), "server-port=25565\n");
        return new ServerConfig
        {
            Name = "Paper",
            FolderPath = _folder,
            Type = ServerType.Paper,
            CrossplayEnabled = crossplay,
            BedrockPort = 19132,
        };
    }

    private static (ServerSettingsView View, Control Section) Open(ServerConfig config, Func<int,
        string?>? owner = null)
    {
        var owners = new PortOwners(Java: _ => null, Bedrock: owner ?? (_ => null));
        var view = new ServerSettingsView(new ServerViewModel(config), ServerSettingsPage.Network, owners);
        return (view, view.Section(ServerSettingsPage.Network));
    }

    [Fact]
    public void WithoutCrossplayThereIsNoBedrockPortToChange() =>
        ui.Run(() =>
        {
            var (_, section) = Open(Server(crossplay: false));
            Assert.False(section.FindControl<Border>("BedrockPortCard")!.IsVisible);
        });

    [Fact]
    public void APortAnotherServerUsesIsRefusedByName() =>
        ui.Run(() =>
        {
            var config = Server(crossplay: true);
            var (view, section) = Open(config, port => port == 19140 ? "Java+Bedrock" : null);
            section.FindControl<NumericUpDown>("BedrockPortBox")!.Value = 19140;

            Assert.False(view.Save());
            Assert.Equal(19132, config.BedrockPort);
            var warning = section.FindControl<TextBlock>("BedrockPortWarning")!;
            Assert.True(warning.IsVisible);
            Assert.Contains("Java+Bedrock", warning.Text);
        });

    [Fact]
    public void AFreePortIsSavedAndWrittenToGeyser() =>
        ui.Run(() =>
        {
            var config = Server(crossplay: true);
            var (view, section) = Open(config, _ => null);
            ServerSettingsSaved? saved = null;
            view.Saved += s => saved = s;
            section.FindControl<NumericUpDown>("BedrockPortBox")!.Value = 19141;

            Assert.True(view.Save());
            Assert.Equal(19141, config.BedrockPort);
            Assert.True(saved!.BedrockPortChanged);

            var geyser = GeyserConfigService.ConfigPath(_folder, ServerType.Paper)!;
            Assert.Contains("19141", File.ReadAllText(geyser));
        });

    [Fact]
    public void LeavingThePortAloneChangesNothing() =>
        ui.Run(() =>
        {
            // Not even going there and back: the config keeps 0 for "the default", and typing the
            // default out must not turn that into a change.
            var config = Server(crossplay: true);
            config.BedrockPort = 0;
            var (view, section) = Open(config, _ => "anyone");
            var box = section.FindControl<NumericUpDown>("BedrockPortBox")!;

            box.Value = 19150;
            box.Value = 19132;

            Assert.False(view.IsDirty);
            Assert.Equal(0, config.BedrockPort);
        });
}
