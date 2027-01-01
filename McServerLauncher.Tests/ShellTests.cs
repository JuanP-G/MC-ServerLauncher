using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views;

namespace McServerLauncher.Tests;

/// <summary>What joins the view models to the windows, and what they do with what it answers.</summary>
[Collection("avalonia")]   // others in it swap what the shell holds
public sealed class ShellTests(AvaloniaFixture ui) : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-shell").FullName;
    private readonly IAppWindow _window = Shell.Window;
    private readonly IPopups _popups = Shell.Popups;

    public void Dispose()
    {
        Shell.Window = _window;
        Shell.Popups = _popups;
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { /* best-effort */ }
    }

    private sealed class FakeWindow : IAppWindow
    {
        public bool ClipboardBusy { get; init; }
        public List<string> Copied { get; } = [];
        public bool Exists => true;
        public bool IsHidden => false;
        public bool IsInactive { get; init; }

        public Task<bool> CopyAsync(string text)
        {
            if (!ClipboardBusy) Copied.Add(text);
            return Task.FromResult(!ClipboardBusy);
        }

        public Task<bool> CopyFileAsync(string path) => CopyAsync(path);
    }

    /// <summary>Safe from any thread: servers of the tests running in parallel may notify it too.</summary>
    private sealed class FakePopups : IPopups
    {
        public System.Collections.Concurrent.ConcurrentQueue<(string Source, NotificationLevel Level, bool Preview)>
            Shown
        { get; } = new();
        public bool Allowed => true;

        public void Notify(string heading, string source, string message, FluentIcons.Common.Icon icon,
            NotificationLevel level, NotificationSettings colours, bool preview = false) =>
            Shown.Enqueue((source, level, preview));

        public ICountdownPopup Countdown(string heading, string source, string cancelText,
            FluentIcons.Common.Icon icon, Action cancel, NotificationSettings colours) => throw new NotSupportedException();
    }

    /// <summary>A name no other test's server has, to tell its notices from theirs.</summary>
    private const string ServerName = "shell-tests";

    private ServerViewModel Server() => new(new ServerConfig { Name = ServerName, FolderPath = _folder });

    [Fact]
    public void TheAppConnectsItAsItStarts() => ui.Run(() =>
    {
        // The tests connect it on their own before anything runs, which would hide an app that forgot.
        Assert.NotNull(TestShell.Before);
        Assert.NotSame(TestShell.Before, Shell.Dialogs);
    });

    [Fact]
    public void WithoutAWindowNobodyIsLookingAndNothingIsCopied() => ui.Run(() =>
    {
        // As it is while the app opens hidden in the tray: notifications go out and the slow pace holds.
        var window = new AppMainWindow();

        Assert.False(window.Exists);
        Assert.True(window.IsHidden);
        Assert.True(window.IsInactive);
        Assert.False(window.CopyAsync("text").Result);
    });

    [Theory]
    [InlineData(false, "Net_Copied")]
    [InlineData(true, "Net_CopyReport")]
    public void TheReportSaysCopiedOnlyWhenItWas(bool busy, string expected) => ui.Run(() =>
    {
        var window = new FakeWindow { ClipboardBusy = busy };
        Shell.Window = window;
        using var server = Server();
        var test = server.ConnectionTest;
        test.WriteReport([], Throughput.None, Throughput.None);
        test.CopyText = Localizer.Get("Net_CopyReport");

        test.CopyReportCommand.Execute(null);

        Assert.Equal(Localizer.Get(expected), test.CopyText);
        Assert.Equal(busy ? [] : [test.Report], window.Copied);
    });

    [Fact]
    public void TheAddressOnTheClipboardIsTheTunnels() => ui.Run(() =>
    {
        var window = new FakeWindow();
        Shell.Window = window;
        using var server = Server();
        server.Tunnel.TunnelAddress = "friends.example.net";

        server.Tunnel.CopyPublicAddressCommand.Execute(null);

        Assert.Equal(["friends.example.net"], window.Copied);
    });

    [Fact]
    public void TheTestButtonShowsEveryLevelEvenWhileTheSystemIsQuiet() => ui.Run(() =>
    {
        var popups = new FakePopups();
        Shell.Popups = popups;
        var settings = new SettingsViewModel(null, new AppSettings(), new AppSettingsService(_folder),
            () => { }, () => { });

        settings.TestNotificationCommand.Execute(null);

        Assert.Equal(Enum.GetValues<NotificationLevel>(), popups.Shown.Where(p => p.Preview).Select(p => p.Level));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APlayerJoiningPopsUpOnlyWhileNobodyIsLooking(bool inactive) => ui.Run(() =>
    {
        var popups = new FakePopups();
        Shell.Popups = popups;
        Shell.Window = new FakeWindow { IsInactive = inactive };
        using var server = Server();

        server.Players.TrackPlayers("[12:00:00] [Server thread/INFO]: Alex joined the game");

        Assert.Equal(inactive ? [false] : [], popups.Shown.Where(p => p.Source == ServerName).Select(p => p.Preview));
    });

    /// <summary>It is not hidden, since anybody may use its name on a server that checks none.</summary>
    [Fact]
    public void PlayitsProbeIsOnTheListAndPopsNothingUp() => ui.Run(() =>
    {
        var popups = new FakePopups();
        Shell.Popups = popups;
        Shell.Window = new FakeWindow { IsInactive = true };
        using var server = Server();

        server.Players.TrackPlayers("[12:00:00] [Server thread/INFO]: PlayitProbe joined the game");
        Assert.Equal([PlayitProbe.Name], server.Players.ConnectedPlayers);
        Assert.Equal(0, server.Players.PeopleOnline);

        server.Players.TrackPlayers("[12:00:05] [Server thread/INFO]: PlayitProbe left the game");
        Assert.Empty(server.Players.ConnectedPlayers);
        Assert.DoesNotContain(popups.Shown, p => p.Source == ServerName);
    });

    [Fact]
    public void NothingRealIsMadeByConnectingIt()
    {
        // It happens before there is a UI thread, and in the tests on whichever thread comes first.
        var held = typeof(AppPopups).Assembly.GetTypes()
            .Where(t => t == typeof(AppPopups) || t == typeof(AppDialogs) || t == typeof(AppMainWindow))
            .SelectMany(t => t.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static
                | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public));

        Assert.Empty(held);
    }
}
