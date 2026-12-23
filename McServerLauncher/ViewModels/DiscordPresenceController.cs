using Avalonia.Threading;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.Views;

namespace McServerLauncher.ViewModels;

/// <summary>The Discord presence: what is running, told to Discord every few seconds.</summary>
public sealed class DiscordPresenceController
{
    /// <summary>
    /// Four rounds every twenty seconds, under Discord's limit of five. Not slower: Pumpkin starts in
    /// under a second, and at fifteen seconds a short run could come and go without ever showing.
    /// </summary>
    private static readonly TimeSpan DiscordInterval = TimeSpan.FromSeconds(5);

    private readonly DiscordPresenceService _discord = new();
    private DispatcherTimer? _discordTimer;

    private readonly AppSettings _appSettings;
    private readonly AppSettingsService _settings;
    private readonly Func<IEnumerable<ServerViewModel>> _servers;
    private readonly Action<bool?> _found;

    /// <param name="appSettings">The window's settings: whether to tell Discord, and whether it has said so.</param>
    /// <param name="settings">Where those are written down.</param>
    /// <param name="servers">The servers on the list, read on every round.</param>
    /// <param name="found">Tells the Settings screen whether Discord is there; null with the presence off.</param>
    internal DiscordPresenceController(AppSettings appSettings, AppSettingsService settings,
        Func<IEnumerable<ServerViewModel>> servers, Action<bool?> found)
    {
        _appSettings = appSettings;
        _settings = settings;
        _servers = servers;
        _found = found;
    }

    /// <summary>Begins the rounds. Nothing without a Discord application id, or when already going.</summary>
    internal void Start()
    {
        if (!DiscordPresenceService.IsAvailable || _discordTimer is not null) return;
        _discordTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.UIThread)
        {
            Interval = DiscordInterval,
        };
        _discordTimer.Tick += (_, _) => _ = UpdateAsync();
        _discordTimer.Start();
        _ = UpdateAsync();
    }

    /// <summary>One round: also called when the switch in Settings moves.</summary>
    internal async Task UpdateAsync()
    {
        if (_discordTimer is null) return;
        try
        {
            if (!_appSettings.DiscordPresence)
            {
                await _discord.DisconnectAsync();
                _found(null);
                return;
            }

            var running = _servers().Select(s => s.DiscordSnapshot()).OfType<DiscordServer>().ToList();
            var found = await _discord.UpdateAsync(DiscordActivity.For(running));
            _found(found);

            // Once ever: it switched itself on, so it has to say so and say where to switch it off.
            // Not while the system is silencing pop-ups: it would count as said without being seen.
            if (found && !_appSettings.DiscordNoticeShown && ToastService.Shared.SystemAllowsPopups())
            {
                _appSettings.DiscordNoticeShown = true;
                _settings.Save(_appSettings);
                ToastService.Shared.Notify(Localizer.Get("Discord_Title"), "MC Server Launcher",
                    Localizer.Get("Discord_FirstNotice"), FluentIcons.Common.Icon.Chat,
                    NotificationLevel.Info, NotificationPreferences.Global);
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("DiscordPresence", ex);
        }
    }

    /// <summary>Ends the rounds and takes the presence off.</summary>
    internal async Task StopAsync()
    {
        _discordTimer?.Stop();
        _discordTimer = null;
        await _discord.DisconnectAsync();
    }
}
