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

    public void Dispose()
    {
        Shell.Window = _window;
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { /* best-effort */ }
    }

    private sealed class FakeWindow : IAppWindow
    {
        public bool ClipboardBusy { get; init; }
        public List<string> Copied { get; } = [];
        public bool Exists => true;
        public bool IsHidden => false;
        public bool IsInactive => false;

        public Task<bool> CopyAsync(string text)
        {
            if (!ClipboardBusy) Copied.Add(text);
            return Task.FromResult(!ClipboardBusy);
        }
    }

    private ServerViewModel Server() => new(new ServerConfig { Name = "t", FolderPath = _folder });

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

        server.Tunnel.CopyTunnelAddressCommand.Execute(null);

        Assert.Equal(["friends.example.net"], window.Copied);
    });
}
