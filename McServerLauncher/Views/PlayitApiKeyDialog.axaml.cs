using Avalonia.Controls;
using Avalonia.Interactivity;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Views;

/// <summary>
/// Connects the user's Playit account. Primary path (partner configured): the third-party
/// setup-code flow — the user gets a setup code from playit.gg (opened only on a click), pastes it,
/// and the dialog exchanges it for a per-user self-managed agent (secret key + id) via
/// <see cref="PlayitPartnerService"/>. Fallback (partner NOT configured, e.g. dev builds): the
/// legacy behavior of pasting a Playit write key. <see cref="Answer"/> holds one or the other.
/// </summary>
public partial class PlayitApiKeyDialog : Window
{
    private readonly bool _partnerConfigured = new PlayitPartnerService().IsConfigured;

    /// <summary>What the user gave; valid when the dialog returned true.</summary>
    public PlayitAnswer? Answer { get; private set; }

    public PlayitApiKeyDialog()
    {
        InitializeComponent();
    }

    private void OpenPlayit_Click(object? sender, RoutedEventArgs e)
    {
        // User-initiated open, per Playit's third-party rules (never auto-open the website).
        // Setup-code page when configured; the account page for the legacy write-key fallback.
        var url = _partnerConfigured ? "https://playit.gg/l/setup-third-party" : "https://playit.gg/account";
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore if there's no browser available.
        }
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        var input = KeyBox.Text?.Trim() ?? string.Empty;
        if (input.Length == 0)
        {
            await MessageBox.ShowAsync(Localizer.Get("Msg_PasteSetupCode"), Localizer.Get("Pk_Title"), this);
            return;
        }

        // Legacy fallback: just capture the pasted write key (validated later by the API).
        if (!_partnerConfigured)
        {
            Answer = new PlayitAnswer(null, null, AgentOverLimit: false, WriteKey: input);
            Close(true);
            return;
        }

        // Setup-code flow: exchange the code for a per-user agent.
        SetBusy(true);
        StatusText.IsVisible = false;
        try
        {
            var result = await new PlayitPartnerService().CreateAgentAsync(input);
            Answer = new PlayitAnswer(result.AgentSecretKey, result.AgentId, result.AgentOverLimit, WriteKey: null);
            Close(true);
        }
        catch (Exception ex)
        {
            // Invalid/expired code, network, or not-configured: show it inline and let them retry.
            StatusText.Text = ErrorMessages.Describe(ex);
            StatusText.IsVisible = true;
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        KeyBox.IsEnabled = !busy;
        SaveButton.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
    }

    private void ShowKey_Changed(object? sender, RoutedEventArgs e) =>
        KeyBox.RevealPassword = ShowKeyBox.IsChecked == true;

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
