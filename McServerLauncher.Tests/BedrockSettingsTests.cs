using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views;
using McServerLauncher.Views.ServerSettings;

namespace McServerLauncher.Tests;

/// <summary>A Bedrock server's settings pages and its new-server form, with real controls.</summary>
[Collection("avalonia")]
public sealed class BedrockSettingsTests(AvaloniaFixture ui) : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-bds-set-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* temporary folder */ }
    }

    private ServerSettingsDraft Draft(string properties = "server-port=19132\n")
    {
        File.WriteAllText(Path.Combine(_folder, BedrockServer.ExecutableName), "program");
        File.WriteAllText(Path.Combine(_folder, "server.properties"), properties);
        return new ServerSettingsDraft(new ServerConfig { FolderPath = _folder, Type = ServerType.Bedrock });
    }

    private static T Of<T>(Control page, string titleKey) where T : Control =>
        page.GetLogicalDescendants().OfType<T>()
            .First(c => AutomationProperties.GetName(c) == Localizer.Get(titleKey));

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().First(c => c.Name == name);

    [Theory]
    [InlineData("", true)]
    [InlineData("203.0.113.7", true)]
    [InlineData("2001:db8::1", true)]
    [InlineData("casa.example.com", false)]
    [InlineData("203.0.113", false)]
    [InlineData("203.0.113.7:19132", false)]
    public void APublicAddressIsNumbersOnly(string address, bool fine) =>
        Assert.Equal(fine, BedrockServer.IsPublicAddress(address));

    [Theory]
    [InlineData("19132", true)]
    [InlineData("29489:19132", true)]
    [InlineData("21200-21300:19400-19500", true)]
    [InlineData("21200-21300:19400-19401", false)]
    [InlineData("19500-19400", false)]
    [InlineData("0", false)]
    [InlineData("70000", false)]
    [InlineData("1:2:3", false)]
    [InlineData("", false)]
    public void UdpPortsAreAPortARangeOrAPairOfThem(string ports, bool fine) =>
        Assert.Equal(fine, BedrockServer.IsUdpPorts(ports));

    [Fact]
    public void OpeningTheRouterIsWrittenAsTheServerReadsIt() => ui.Run(() =>
    {
        var draft = Draft("server-port=19140\nserver-udp-ports=29489:19140\n");
        var page = new NetworkSection(draft);
        Assert.Contains("19140", Named<TextBlock>(page, "RouterSteps").Text);
        Assert.False(draft.IsDirty);

        Named<TextBox>(page, "PublicAddressBox").Text = "casa";
        var problem = Assert.Single(draft.Validate());
        page.ShowError(problem.Message, problem.Field);
        Assert.True(Named<TextBlock>(page, "PublicAddressWarning").IsVisible);
        Assert.False(Named<TextBlock>(page, "PortWarning").IsVisible);

        Named<TextBox>(page, "PublicAddressBox").Text = " 203.0.113.7 ";
        Named<TextBox>(page, "UdpPortsBox").Text = "";
        Assert.Empty(draft.Validate());
        Assert.Equal("203.0.113.7", draft.Get("server-public-ip"));
        draft.Apply();
        Assert.Equal("19140", draft.FileValue("server-udp-ports"));   // the same as saying nothing
    });

    [Theory]
    [InlineData("19140", "19150")]               // the same number: it goes along
    [InlineData("29489:19140", "29489:19140")]   // somebody's own
    [InlineData("", "19150")]                    // emptied in the same save
    public void TheGamesPortFollowsTheServersWhenItWasTheSame(string udp, string saved) => ui.Run(() =>
    {
        var draft = Draft($"server-port=19140\nserver-udp-ports={(udp.Length > 0 ? udp : "29489:19140")}\n");
        var page = new NetworkSection(draft);
        if (udp.Length == 0) Named<TextBox>(page, "UdpPortsBox").Text = "";
        Named<NumericUpDown>(page, "PortBox").Value = 19150;
        draft.Apply();
        Assert.Equal("19150", draft.FileValue("server-port"));
        Assert.Equal(saved, draft.FileValue("server-udp-ports"));
    });

    [Fact]
    public void APortChangedSaysNothingOfTheGamesOwnWhenTheFileDoesNot() => ui.Run(() =>
    {
        var draft = Draft("server-port=19140\n");
        Named<NumericUpDown>(new NetworkSection(draft), "PortBox").Value = 19150;
        draft.Apply();
        Assert.Null(draft.FileValue("server-udp-ports"));
    });

    [Fact]
    public void OnlyThePagesWithSomethingForBedrockAreOffered()
    {
        ServerSettingsPage[] left = [ServerSettingsPage.Performance, ServerSettingsPage.Crossplay];
        foreach (var page in Enum.GetValues<ServerSettingsPage>())
            Assert.Equal(!left.Contains(page), ServerSettingsPages.IsOffered(page, ServerType.Bedrock));
    }

    [Fact]
    public void EverySettingIsSavedByThePageItIsOnOrOneThatSharesIt()
    {
        foreach (var setting in BedrockSettings.All)
        {
            Assert.Contains(ServerSettingsPages.All.Single(r => r.Page == setting.Page).Keys, k => k == setting.Key);
            foreach (var key in new[] { setting.Title, setting.Desc }) Assert.NotEqual(key, Localizer.Get(key));
            foreach (var (_, name) in setting.Choices ?? []) Assert.NotEqual(name, Localizer.Get(name));
            if (setting.Choices is { } choices) Assert.Contains(choices, c => c.Value == setting.Fallback);
        }
    }

    [Theory]
    [InlineData(ServerSettingsPage.Game)]
    [InlineData(ServerSettingsPage.World)]
    [InlineData(ServerSettingsPage.Protection)]
    [InlineData(ServerSettingsPage.Advanced)]
    public void OpeningAPageChangesNothing(ServerSettingsPage page) => ui.Run(() =>
    {
        var draft = Draft();
        var cards = new BedrockSection(draft, page);
        Assert.NotEmpty(cards.GetLogicalDescendants().OfType<DockPanel>());
        Assert.False(draft.IsDirty);
    });

    [Fact]
    public void NumbersAreWrittenTheWayTheServerReadsThem() => ui.Run(() =>
    {
        var draft = Draft("persistent-ticking-area-max-count=unlimited\n");
        var world = new BedrockSection(draft, ServerSettingsPage.World);
        var protection = new BedrockSection(draft, ServerSettingsPage.Protection);

        Assert.Equal(0, Of<NumericUpDown>(world, "Bds_TickAreas").Value);
        Of<NumericUpDown>(world, "Bds_TickAreaSize").Value = 0;
        Of<NumericUpDown>(protection, "Bds_AttackMargin").Value = 1.25m;

        Assert.Equal("unlimited", draft.Get("persistent-ticking-area-max-count"));
        Assert.Equal("unlimited", draft.Get("persistent-ticking-area-max-chunks"));
        Assert.Equal("1.25", draft.Get("server-authoritative-entity-attack-range-tolerance"));
    });

    [Fact]
    public void AGuestListWithoutAccountsIsRefusedBecauseTheServerWouldNotStart() => ui.Run(() =>
    {
        var draft = Draft();
        var page = new NetworkSection(draft);
        Assert.False(draft.IsDirty);
        Named<ToggleSwitch>(page, "OnlineModeToggle").IsChecked = false;

        Assert.Contains(draft.Validate(), p => p.Field == BedrockServer.GuestListKey);

        Named<ToggleSwitch>(page, "GuestListToggle").IsChecked = false;
        Assert.DoesNotContain(draft.Validate(), p => p.Field == BedrockServer.GuestListKey);
    });

    [Fact]
    public void TheFormAsksWhoCanJoinInPlaceOfWhatIsOnlyJavas() => ui.Run(() =>
    {
        var view = new NewServerView { VersionList = () => Task.FromResult((string.Empty, new List<MinecraftVersion>())) };
        view.ChooseCreate();
        var picker = Named<ServerTypePicker>(view, "TypePicker");
        Named<CheckBox>(view, "EulaCheck").IsChecked = true;
        Assert.False(Named<StackPanel>(view, "GuestsPanel").IsVisible);

        picker.GetLogicalDescendants().OfType<RadioButton>().First(c => Equals(c.Tag, ServerType.Bedrock)).IsChecked = true;

        Assert.True(Named<StackPanel>(view, "GuestsPanel").IsVisible);
        Assert.True(Named<RadioButton>(view, "InviteOnlyRadio").IsChecked);
        Assert.False(Named<StackPanel>(view, "JavaPlayersPanel").IsVisible);
        Assert.False(Named<StackPanel>(view, "TunnelPanel").IsVisible);
        Assert.False(Named<StackPanel>(view, "MemoryPanel").IsVisible);
        Assert.False(Named<CheckBox>(view, "EulaCheck").IsChecked);   // other terms: not accepted yet
        Assert.InRange(Named<NumericUpDown>(view, "PortBox").Value!.Value, 19132, 19232);
    });
}
