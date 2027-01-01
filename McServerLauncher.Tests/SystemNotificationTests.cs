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

    /// <summary>The one about the PC switching off, which nobody can afford to miss.</summary>
    [Fact]
    public void TheCountdownIsShownOnASilencedSystemAndNewerToastsDoNotPushItOut() => ui.Run(() =>
    {
        var toasts = ToastService.Shared;
        var allows = toasts.SystemAllowsPopups;
        var shown = new List<Avalonia.Controls.Window>();
        var show = toasts.ShowWindow;

        // One that was there already, as the other tests leave on a system that takes pop-ups.
        toasts.SystemAllowsPopups = () => true;
        toasts.Notify("heading", "server", "older", FluentIcons.Common.Icon.Alert, NotificationLevel.Info);
        AvaloniaFixture.Pump();
        Assert.NotEqual(0, toasts.VisibleCount);
        toasts.SystemAllowsPopups = () => false;
        toasts.ShowWindow = window => { shown.Add(window); window.Show(); };
        try
        {
            var cancelled = 0;
            using (var card = toasts.ShowCountdown("heading", "server", "Cancel", FluentIcons.Common.Icon.Power,
                       () => cancelled++, new NotificationSettings()))
            {
                var window = Assert.Single(shown);
                card.Update("The PC will shut down in 1:47.", 0.5);

                toasts.SystemAllowsPopups = () => true;
                for (var i = 0; i < 6; i++)
                    toasts.Notify("heading", "server", "message", FluentIcons.Common.Icon.Alert, NotificationLevel.Info);
                AvaloniaFixture.Pump();
                Assert.True(window.IsVisible);

                var button = Assert.Single(Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(window)
                    .OfType<Avalonia.Controls.Button>());
                button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                Assert.Equal(1, cancelled);
            }
            Assert.False(shown[0].IsVisible);
        }
        finally
        {
            foreach (var window in shown) window.Close();
            toasts.SystemAllowsPopups = allows;
            toasts.ShowWindow = show;
        }
        Assert.Equal(0, toasts.VisibleCount);   // the newer ones did push out what was there before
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
