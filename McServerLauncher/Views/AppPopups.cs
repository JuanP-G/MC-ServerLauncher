using FluentIcons.Common;
using McServerLauncher.Models;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>The pop-ups as the view models see them, drawn by <see cref="ToastService"/>.</summary>
/// <remarks>
/// It holds no reference to it: the service makes brushes as it is created, and this is put in place
/// before there is a UI thread to make them on.
/// </remarks>
internal sealed class AppPopups : IPopups
{
    public bool Allowed => ToastService.Shared.SystemAllowsPopups();

    public void Notify(string heading, string source, string message, Icon icon, NotificationLevel level,
        NotificationSettings colours, bool preview = false) =>
        ToastService.Shared.Notify(heading, source, message, icon, level, colours, preview);

    public ICountdownPopup Countdown(string heading, string source, string cancelText, Icon icon, Action cancel,
        NotificationSettings colours) =>
        ToastService.Shared.ShowCountdown(heading, source, cancelText, icon, cancel, colours);
}
