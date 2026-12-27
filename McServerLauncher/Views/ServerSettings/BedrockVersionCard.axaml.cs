using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views.ServerSettings;

/// <summary>
/// The version of a Bedrock server: moving to the newest, when to do it, from which channel, and back.
/// </summary>
public partial class BedrockVersionCard : UserControl
{
    private readonly ServerConfig _config;
    private readonly BedrockUpdateViewModel _update;
    private bool _loading;
    private bool _asked;

    // Parameterless constructor for the Avalonia XAML loader / designer only.
    public BedrockVersionCard() : this(new ServerViewModel(new ServerConfig())) { }

    public BedrockVersionCard(ServerViewModel server)
    {
        InitializeComponent();
        _config = server.Config;
        _update = server.BedrockUpdate;

        foreach (var (policy, key) in new[]
                 {
                     (BedrockUpdatePolicy.Notify, "BedrockUpdate_Notify"),
                     (BedrockUpdatePolicy.Automatic, "BedrockUpdate_Automatic"),
                     (BedrockUpdatePolicy.Never, "BedrockUpdate_Never"),
                 })
            PolicyBox.Items.Add(new ComboBoxItem { Content = Localizer.Get(key), Tag = policy });
        ChannelBox.Items.Add(new ComboBoxItem { Content = Localizer.Get("Bedrock_Stable"), Tag = false });
        ChannelBox.Items.Add(new ComboBoxItem { Content = Localizer.Get("Bedrock_Preview"), Tag = true });
        ShowChoices();
        Refresh();
    }

    /// <summary>Raised once the server has another version, or another way of keeping up.</summary>
    public event Action? Changed;

    /// <summary>True while the server's files are being changed.</summary>
    public bool IsBusy => _update.IsBusy;

    private bool LooksAtPreview => ChannelBox.SelectedIndex == 1;

    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _update.PropertyChanged += OnUpdateChanged;
        Refresh();
        // Only the first time it is shown: a page nobody opens should not reach the network.
        if (_asked) return;
        _asked = true;
        if (!_update.IsBusy) await _update.CheckAsync(LooksAtPreview);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _update.PropertyChanged -= OnUpdateChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnUpdateChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The clock looks at the server's own channel, whatever was picked here: the page says which one
        // it is talking about, and the button installs that one.
        if (e.PropertyName == nameof(BedrockUpdateViewModel.Latest) && _update.Latest is { } latest)
            ShowChannel(latest.Preview);
        Refresh();
        if (e.PropertyName != nameof(BedrockUpdateViewModel.IsBusy) || _update.IsBusy) return;
        ShowChoices();
        Changed?.Invoke();
    }

    private void ShowChoices()
    {
        _loading = true;
        PolicyBox.SelectedIndex = (int)_config.BedrockUpdates;
        _loading = false;
        ShowChannel(_config.BedrockPreview);
    }

    private void ShowChannel(bool preview)
    {
        _loading = true;
        ChannelBox.SelectedIndex = preview ? 1 : 0;
        _loading = false;
    }

    /// <summary>Puts what is known on the page.</summary>
    internal void Refresh()
    {
        var latest = _update.Latest;
        var busy = _update.IsBusy;
        var preview = latest?.Preview ?? LooksAtPreview;
        var otherChannel = preview != _config.BedrockPreview;

        HeadText.Text = latest is null || _config.GameVersion.Length == 0 ? Localizer.Get("BedrockUpdate_Title")
            : _update.HasUpdate ? Localizer.Format("BedrockUpdate_AvailableFmt", latest.Version)
            : otherChannel ? Localizer.Format("BedrockUpdate_OlderFmt", latest.Version)
            : Localizer.Get("BedrockUpdate_UpToDate");
        InstalledText.Text = string.IsNullOrWhiteSpace(_config.GameVersion)
            ? Localizer.Get("BedrockUpdate_Unknown")
            : Localizer.Format(_update.HasUpdate && !otherChannel ? "BedrockUpdate_BehindFmt" : "BedrockUpdate_HaveFmt",
                _config.GameVersion);

        UpdateButton.IsVisible = StepsPanel.IsVisible = _update.HasUpdate;
        UpdateButton.IsEnabled = !busy;
        UpdateButton.Content = otherChannel
            ? Localizer.Format("BedrockUpdate_SwitchFmt", Localizer.Get(preview ? "Bedrock_Preview" : "Bedrock_Stable"))
            : Localizer.Get("BedrockUpdate_Now");

        Spinner.IsVisible = busy;
        StatusText.Text = _update.Status;
        StatusText.IsVisible = _update.Status.Length > 0;
        Error.Text = _update.Problem;
        Error.IsVisible = _update.Problem is not null;
        ChannelBox.IsEnabled = PolicyBox.IsEnabled = !busy;

        var previous = _update.Previous;
        PreviousCard.IsVisible = previous is not null;
        BackButton.IsEnabled = !busy;
        if (previous is not null)
        {
            var name = previous.Version.Length > 0 ? previous.Version : Localizer.Get("BedrockUpdate_UnknownVersion");
            PreviousText.Text = Localizer.Format(
                previous.Backup is null ? "BedrockUpdate_BackNoWorldFmt" : "BedrockUpdate_BackFmt", name);
            BackButton.Content = Localizer.Format("BedrockUpdate_BackButtonFmt", name);
        }
        RepairButton.IsEnabled = _update.CanRepair;
    }

    private void Policy_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading || PolicyBox.SelectedItem is not ComboBoxItem { Tag: BedrockUpdatePolicy policy }) return;
        _config.BedrockUpdates = policy;
        _update.PolicyChanged();
        Changed?.Invoke();
    }

    /// <summary>Only looks at the other channel: the server changes with the button.</summary>
    private async void Channel_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_loading) await _update.CheckAsync(LooksAtPreview);
    }

    private async void Update_Click(object? sender, RoutedEventArgs e) => await _update.UpdateCommand.ExecuteAsync(null);

    private async void Back_Click(object? sender, RoutedEventArgs e)
    {
        // Without a copy to put back there is no world to warn about: with one, going back is refused.
        if (_update.Previous?.Backup is null
            || await Shell.Dialogs.ConfirmAsync(Localizer.Get("BedrockUpdate_BackConfirm"), Localizer.Get("BedrockUpdate_Back")))
            await _update.GoBackAsync();
    }

    private async void Repair_Click(object? sender, RoutedEventArgs e) => await _update.RepairAsync();
}
