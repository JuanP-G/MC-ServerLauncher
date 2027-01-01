using System.Net;
using System.Net.Sockets;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views.ServerSettings;

namespace McServerLauncher.Tests;

/// <summary>
/// The address of an owner who opened the port and needs no Playit (issue #352): where it goes, and what
/// the app no longer says about a tunnel nobody is waiting for.
/// </summary>
[Collection("avalonia")]
public sealed class OwnAddressTests(AvaloniaFixture ui) : IDisposable
{
    private const string Tunnel = "friends.gl.joinmc.link";
    private const string Own = "play.example.net:25570";

    private readonly string _folder = Directory.CreateTempSubdirectory("mcsl-own").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { /* best-effort */ }
    }

    private ServerViewModel Server(bool playit = false, string? own = null) => new(new ServerConfig
    {
        Name = "own",
        FolderPath = _folder,
        PlayitEnabled = playit,
        TunnelAddress = playit ? Tunnel : null,
        OwnAddress = own
    });

    [Theory]
    [InlineData("203.0.113.5", true)]
    [InlineData("203.0.113.5:25570", true)]
    [InlineData("play.example.net", true)]
    [InlineData("[2001:db8::1]:25565", true)]
    [InlineData("2001:db8::1", true)]
    [InlineData("http://play.example.net", false)]
    [InlineData("play.example.net/join", false)]
    [InlineData("my server", false)]
    [InlineData("play.example.net:port", false)]
    [InlineData("203.0.113.5:99999", false)]
    [InlineData("", false)]
    public void OnlyWhatTheGameTakesIsAnAddress(string text, bool valid) =>
        Assert.Equal(valid, JavaAddress.IsAddress(text));

    [Fact]
    public void ItGoesBeforePlayitsAndGivesItBackWhenErased() => ui.Run(() =>
    {
        using var server = Server(playit: true);
        Assert.Equal(Tunnel, server.Tunnel.PublicAddress);

        server.Config.OwnAddress = Own;
        Assert.Equal(Own, server.Tunnel.PublicAddress);
        Assert.Equal(Localizer.Get("Tunnel_StateOwn"), server.Tunnel.TunnelStateText);
        Assert.Equal(Tunnel, server.Config.TunnelAddress);   // Playit's is kept, not written over

        server.Config.OwnAddress = null;
        Assert.Equal(Tunnel, server.Tunnel.PublicAddress);
    });

    [Fact]
    public void WithoutPlayitItIsEnoughToInviteAndToCopy() => ui.Run(() =>
    {
        using var server = Server();
        Assert.False(server.Invite.CanInvite);
        Assert.False(server.Tunnel.CopyPublicAddressCommand.CanExecute(null));

        server.Config.OwnAddress = Own;

        Assert.True(server.Invite.CanInvite);
        Assert.Contains(Own, server.Invite.Message);
        Assert.True(server.Tunnel.CopyPublicAddressCommand.CanExecute(null));
    });

    /// <summary>It said "waiting for Playit to publish the address" for ever.</summary>
    [Fact]
    public async Task WithPlayitOffNothingIsWaitedFor()
    {
        ServerViewModel? server = null;
        Task? refresh = null;
        ui.Run(() => { server = Server(); refresh = server.Tunnel.RefreshAsync(); });
        await refresh!;

        ui.Run(() =>
        {
            Assert.Equal(TunnelAddressState.Off, server!.Tunnel.TunnelState);
            server.Dispose();
        });
    }

    /// <summary>
    /// Many routers do not let a computer reach its own public address, so silence is not a closed port.
    /// </summary>
    [Fact]
    public void SilenceFromInsideIsNotCalledAFailure() => ui.Run(() =>
    {
        using var server = Server(own: Own);
        var step = server.ConnectionTest.TunnelStep;

        server.ConnectionTest.JudgeOwnAddress(new LatencyStats([], 8));
        Assert.Equal(StepState.Fair, step.State);
        Assert.Equal(Localizer.Get("Net_OwnNoReplyDetail"), step.Detail);

        server.ConnectionTest.JudgeOwnAddress(new LatencyStats([400], 8));   // how long it took says nothing
        Assert.Equal(StepState.Good, step.State);
    });

    /// <summary>
    /// The whole stretch, against a server that answers: the address is shown, but the report, which is
    /// copied to be pasted to whoever helps, does not give away what is usually the IP of a home.
    /// </summary>
    [Fact]
    public async Task AnAnswerIsGoodAndTheReportKeepsTheAddressToItself()
    {
        using var listener = new TcpListener(IPAddress.Loopback, TestPorts.Next());
        listener.Start();
        var own = $"127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
        _ = Task.Run(async () =>
        {
            try { while (true) await ConnectionProbeTests.ServeOneStatusAsync(listener); }
            catch (Exception) { /* the listener is closed when the test ends */ }
        });

        ServerViewModel? server = null;
        Task? ping = null;
        var run = new ConnectionTestViewModel.RunState { ServerRunning = true };
        ui.Run(() =>
        {
            server = Server(own: own);
            ping = server.ConnectionTest.TestOwnAddressAsync(run, own, CancellationToken.None);
        });
        await ping!;

        ui.Run(() =>
        {
            var test = server!.ConnectionTest;
            test.ShowSamples(run);
            test.Conclude();
            test.WriteReport(run.Addresses, Throughput.None, Throughput.None);

            Assert.Equal(StepState.Good, test.TunnelStep.State);
            Assert.Equal(Localizer.Get("Net_VerdictPartial"), test.Verdict);
            Assert.Contains(own, test.AddressesText);
            Assert.DoesNotContain(own, test.Report);
            Assert.Contains(Localizer.Get("Net_OwnGood"), test.Report);
            server.Dispose();
        });
    }

    /// <summary>It tried eight times, three seconds each, with a router that says nothing from inside.</summary>
    [Fact]
    public async Task AnAddressThatDoesNotAnswerIsGivenUpSoon()
    {
        using var listener = new TcpListener(IPAddress.Loopback, TestPorts.Next());
        listener.Start();
        var own = $"127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
        var tries = 0;
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    Interlocked.Increment(ref tries);
                }
            }
            catch (Exception) { /* the listener is closed when the test ends */ }
        });

        ServerViewModel? server = null;
        Task? ping = null;
        ui.Run(() =>
        {
            server = Server(own: own);
            ping = server.ConnectionTest.TestOwnAddressAsync(
                new ConnectionTestViewModel.RunState { ServerRunning = true }, own, CancellationToken.None);
        });
        await ping!;

        ui.Run(() =>
        {
            Assert.Equal(StepState.Fair, server!.ConnectionTest.TunnelStep.State);
            server.Dispose();
        });
        Assert.Equal(2, Volatile.Read(ref tries));
    }

    [Fact]
    public void WhatIsNotAnAddressIsNotSaved() => ui.Run(() =>
    {
        var draft = new ServerSettingsDraft(new ServerConfig { Name = "own", FolderPath = _folder });

        draft.Config.OwnAddress = "http://play.example.net";
        Assert.Contains(draft.Validate(), p => p.Page == ServerSettingsPage.Network
            && p.Field == nameof(ServerConfig.OwnAddress));

        draft.Config.OwnAddress = Own;
        Assert.Empty(draft.Validate());
        Assert.True(draft.IsPageDirty(ServerSettingsPage.Network));
    });
}
