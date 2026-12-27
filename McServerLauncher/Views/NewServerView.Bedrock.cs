using Avalonia.Interactivity;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Views;

/// <summary>What the form asks for a Bedrock server, and what it stops asking.</summary>
public partial class NewServerView
{
    /// <summary>The port last put in the box by the panel itself; any other is the person's choice.</summary>
    private int _suggestedPort;

    private bool _bedrockShown;

    private bool IsBedrock => ServerTypeCatalog.IsBedrock(SelectedServerType());

    /// <summary>Whether a Bedrock server is being made that only lets its guests in.</summary>
    private bool InviteOnly => IsBedrock && AnyoneRadio.IsChecked != true;

    /// <summary>Groups of their own and clearing each other by hand, for the reasons the memory ones are.</summary>
    private void SetUpBedrock()
    {
        StableRadio.GroupName = PreviewRadio.GroupName = "BedrockChannel-" + Guid.NewGuid().ToString("N");
        InviteOnlyRadio.GroupName = AnyoneRadio.GroupName = "BedrockGuests-" + Guid.NewGuid().ToString("N");
        StableRadio.IsCheckedChanged += (_, _) =>
        {
            if (StableRadio.IsChecked == true) PreviewRadio.IsChecked = false;
        };
        PreviewRadio.IsCheckedChanged += (_, _) =>
        {
            if (PreviewRadio.IsChecked == true) StableRadio.IsChecked = false;
            PreviewNote.IsVisible = PreviewRadio.IsChecked == true;
        };
        InviteOnlyRadio.IsCheckedChanged += (_, _) =>
        {
            if (InviteOnlyRadio.IsChecked == true) AnyoneRadio.IsChecked = false;
        };
        AnyoneRadio.IsCheckedChanged += (_, _) =>
        {
            if (AnyoneRadio.IsChecked == true) InviteOnlyRadio.IsChecked = false;
            GuestListPanel.IsVisible = AnyoneRadio.IsChecked != true;
        };
    }

    /// <summary>Shows the questions of the picked edition in place of the other one's.</summary>
    private void UpdateBedrockOptions()
    {
        var bedrock = IsBedrock;
        BedrockMemoryNote.IsVisible = PrivacyLink.IsVisible = bedrock;
        // A folder that is taken over keeps the build and the guests it has.
        BedrockChannelPanel.IsVisible = GuestsPanel.IsVisible = bedrock && !IsExistingMode;
        JavaPlayersPanel.IsVisible = TunnelPanel.IsVisible = !bedrock;
        ResourcesTitle.Text = Localizer.Get(bedrock ? "New_GroupVersionPort" : "New_GroupResources");
        if (bedrock == _bedrockShown) return;
        _bedrockShown = bedrock;

        // What is accepted is not the same text any more, so it is not accepted yet.
        EulaCheck.Content = Localizer.Get(bedrock ? "Eula_AcceptBedrock" : "Eula_Accept");
        EulaCheck.IsChecked = false;

        // Each edition has its own usual port, and the one a phone tries first is 19132.
        if (PortBox.Value != _suggestedPort) return;
        _suggestedPort = bedrock
            ? new CrossplayService(ports: _ports).PickNativeBedrockPort(_usedBedrockPorts.Union(_usedPorts))
            : SuggestFreePort();
        PortBox.Value = _suggestedPort;
    }

    private void PrivacyLink_Click(object? sender, RoutedEventArgs e) =>
        BrowserLauncher.Open(AppLinks.MicrosoftPrivacy);
}
