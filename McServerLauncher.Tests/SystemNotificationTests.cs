using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.Views;

namespace McServerLauncher.Tests;

/// <summary>The app's toasts keep quiet when the system says so.</summary>
[Collection("avalonia")]
public class SystemNotificationTests(AvaloniaFixture ui)
{
    [Theory]
    [InlineData(1, 5, 0, true)]        // everything open
    [InlineData(null, null, null, true)] // nothing could be asked: as before
    [InlineData(0, 5, 0, false)]       // notifications off in Settings
    [InlineData(1, 3, 0, false)]       // a full-screen game
    [InlineData(1, 4, 0, false)]       // a presentation
    [InlineData(1, 5, 1, false)]       // Do not disturb, which the shell state does not report
    [InlineData(1, 5, 2, false)]       // alarms only
    [InlineData(null, 5, null, true)]  // an older Windows with no notification mode
    public void TheRule(int? toastsSwitch, int? shellState, int? mode, bool shown) =>
        Assert.Equal(shown, SystemNotificationState.Decide(toastsSwitch, shellState, mode));

    [Fact]
    public void ASilencedSystemGetsNoToast() => ui.Run(() =>
    {
        var toasts = ToastService.Shared;
        var before = toasts.VisibleCount;
        var allows = toasts.SystemAllowsPopups;
        toasts.SystemAllowsPopups = () => false;
        try
        {
            toasts.Notify("heading", "server", "message", FluentIcons.Common.Icon.Alert, NotificationLevel.Info);
            AvaloniaFixture.Pump();

            Assert.Equal(before, toasts.VisibleCount);
        }
        finally
        {
            toasts.SystemAllowsPopups = allows;
        }
    });

    [Fact]
    public void AToastThatFailsToShowLeavesNoPlaceBehind() => ui.Run(() =>
    {
        var toasts = ToastService.Shared;
        var before = toasts.VisibleCount;
        var allows = toasts.SystemAllowsPopups;
        var show = toasts.ShowWindow;
        toasts.SystemAllowsPopups = () => true;
        toasts.ShowWindow = _ => throw new InvalidOperationException("no window today");
        try
        {
            toasts.Notify("heading", "server", "message", FluentIcons.Common.Icon.Alert, NotificationLevel.Info);
            AvaloniaFixture.Pump();

            // #160: it stayed in the list, holding a place in the stack it was never drawn in.
            Assert.Equal(before, toasts.VisibleCount);
        }
        finally
        {
            toasts.SystemAllowsPopups = allows;
            toasts.ShowWindow = show;
        }
    });
}
