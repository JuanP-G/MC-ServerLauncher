using System.Net;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Threading;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views;
using McServerLauncher.Views.ServerSettings;

namespace McServerLauncher.Tests;

/// <summary>
/// A Horizon that takes its time to save a setting does not stop the window, and nothing else gets in
/// between while it does.
/// </summary>
/// <remarks>
/// A Horizon server's settings are written by its own program, with up to 15 seconds a call. The settings
/// page, the whitelist switch, the performance advice and taking over a folder ran it on the UI thread.
/// </remarks>
[Collection("avalonia")]
public sealed class HorizonSlowSaveTests(AvaloniaFixture ui) : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("hz-slow").FullName;
    private readonly SlowHorizon _horizon = new();

    public void Dispose()
    {
        _horizon.Answer.Set();
        try { Directory.Delete(_folder, recursive: true); } catch { /* temporary folder */ }
    }

    /// <summary>Stands in for Horizon's program: it does not answer until told to.</summary>
    private sealed class SlowHorizon
    {
        /// <summary>Long enough to notice, short enough for code that waits on it to fail and not hang.</summary>
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

        private int _running;

        public readonly ManualResetEventSlim Answer = new();
        public readonly List<IDictionary<string, string>> Writes = [];
        public bool RanOnTheUiThread;
        public bool Overlapped;
        public string? Refusal;
        public Action? Saves;

        public void Write(string folder, IDictionary<string, string> changes)
        {
            if (Interlocked.Increment(ref _running) > 1) Overlapped = true;
            lock (Writes) Writes.Add(changes);
            RanOnTheUiThread |= Dispatcher.UIThread.CheckAccess();
            Answer.Wait(Patience);
            Saves?.Invoke();
            Interlocked.Decrement(ref _running);
            if (Refusal is not null) throw new UserFacingException(Refusal);
        }

        public int Count { get { lock (Writes) return Writes.Count; } }
    }

    private ServerPropertiesService Service() => new(_horizon.Write);

    private string PropertiesPath => Path.Combine(_folder, "server.properties");

    private ServerConfig Config()
    {
        File.WriteAllText(HorizonConfig.PathIn(_folder),
            "[server]\nport = 25612\n[world]\ndifficulty = \"easy\"\n[engine]\nresources = \"C:/x\"\n");
        return new ServerConfig { Name = "before", FolderPath = _folder, Type = ServerType.Horizon };
    }

    private ServerSettingsView Page(ServerConfig config)
    {
        var view = new ServerSettingsView(new ServerViewModel(config, Service()), ServerSettingsPage.Game);
        AvaloniaFixture.Pump();
        return view;
    }

    private static T Named<T>(ServerSettingsView view, ServerSettingsPage page, string name) where T : Control =>
        view.Section(page).FindControl<T>(name)!;

    /// <summary>A page with a new name and a new difficulty, both unsaved.</summary>
    private ServerSettingsView Edited(ServerConfig config)
    {
        var view = Page(config);
        Named<TextBox>(view, ServerSettingsPage.Appearance, "NameBox").Text = "after";
        Named<ComboBox>(view, ServerSettingsPage.Game, "DifficultyBox").SelectedIndex = 3;   // hard
        AvaloniaFixture.Pump();
        return view;
    }

    /// <summary>Lets the window go on until <paramref name="done"/>, as its loop would.</summary>
    private static void PumpUntil(Func<bool> done)
    {
        var limit = DateTime.UtcNow.AddSeconds(20);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < limit, "it never ended");
            AvaloniaFixture.Pump();
            Thread.Sleep(5);
        }
    }

    [Fact]
    public void TheSettingsPageSavesWithoutStoppingTheWindow() =>
        ui.Run(() =>
        {
            var config = Config();
            var view = Edited(config);
            var followed = 0;
            var changedOnTheUiThread = true;
            view.Saved += _ => followed++;
            config.PropertyChanged += (_, _) => changedOnTheUiThread &= Dispatcher.UIThread.CheckAccess();

            var save = view.SaveAsync();

            Assert.False(save.IsCompleted);                  // the window has its thread back
            PumpUntil(() => _horizon.Count == 1);
            Assert.Equal("before", config.Name);             // files first, the server's config last
            Assert.Equal(0, followed);
            Assert.Equal(Localizer.Get("Sset_Saving"), view.FindControl<TextBlock>("SaveBarText")!.Text);

            _horizon.Answer.Set();
            PumpUntil(() => save.IsCompleted);

            Assert.True(save.GetAwaiter().GetResult());
            Assert.False(_horizon.RanOnTheUiThread);
            Assert.True(changedOnTheUiThread);
            Assert.Equal("hard", Assert.Single(_horizon.Writes)["difficulty"]);
            Assert.Equal("after", config.Name);
            Assert.Equal(1, followed);
            Assert.False(view.IsDirty);
            Assert.True(view.FindControl<Button>("SaveButton")!.IsEnabled);
            Assert.True(view.FindControl<ContentControl>("SectionHost")!.IsEnabled);
        });

    [Fact]
    public void ThePageIsLockedUntilItsSaveEnds() =>
        ui.Run(() =>
        {
            var config = Config();
            var view = Edited(config);
            var save = view.SaveAsync();
            Assert.False(save.IsCompleted);

            var second = view.SaveAsync();
            view.Discard();
            var left = view.TryLeave();
            view.HoldClose();

            Assert.True(second.IsCompleted);
            Assert.False(second.GetAwaiter().GetResult());
            Assert.False(left);
            Assert.False(view.CloseHeld);                    // so a second close is held too
            Assert.True(view.IsDirty);                       // Discard threw nothing away
            Assert.False(view.FindControl<Button>("SaveButton")!.IsEnabled);
            Assert.False(view.FindControl<Button>("DiscardButton")!.IsEnabled);
            Assert.False(view.FindControl<ContentControl>("SectionHost")!.IsEnabled);

            _horizon.Answer.Set();
            PumpUntil(() => save.IsCompleted);

            Assert.Equal(1, _horizon.Count);
            Assert.Equal("after", config.Name);
            Assert.True(view.TryLeave());
        });

    [Fact]
    public void ARefusalLeavesTheServerAsItWasAndSaysTheSame() =>
        ui.Run(() =>
        {
            var config = Config();
            var view = Edited(config);
            var followed = 0;
            view.Saved += _ => followed++;
            _horizon.Refusal = "not today";

            var save = view.SaveAsync();
            Assert.False(save.IsCompleted);
            _horizon.Answer.Set();
            PumpUntil(() => save.IsCompleted);

            Assert.False(save.GetAwaiter().GetResult());
            Assert.Equal("before", config.Name);
            Assert.Equal(0, followed);
            Assert.True(view.IsDirty);
            Assert.Equal(Localizer.Format("Msg_ConfigSaveError", "not today"),
                view.FindControl<TextBlock>("SaveBarHint")!.Text);
            Assert.True(view.FindControl<Button>("SaveButton")!.IsEnabled);   // to try again
        });

    [Fact]
    public void AServerRemovedMeanwhileIsNotFollowedUp() =>
        ui.Run(() =>
        {
            var view = Edited(Config());
            var followed = 0;
            view.Saved += _ => followed++;

            var save = view.SaveAsync();
            Assert.False(save.IsCompleted);
            view.Detach();
            _horizon.Answer.Set();
            PumpUntil(() => save.IsCompleted);

            Assert.Equal(0, followed);
        });

    [Fact]
    public void WhatChangesOnThePageMeanwhileIsStillUnsaved() =>
        ui.Run(() =>
        {
            var draft = new ServerSettingsDraft(Config(), null, Service());
            draft.Track("difficulty", "easy");
            draft.Set("difficulty", "hard");

            var save = draft.ApplyAsync();
            Assert.False(save.IsCompleted);
            draft.Set("difficulty", "normal");
            _horizon.Answer.Set();
            PumpUntil(() => save.IsCompleted);

            Assert.Equal("hard", draft.GetSaved("difficulty"));
            Assert.Equal("normal", draft.Get("difficulty"));
            Assert.True(draft.IsPageDirty(ServerSettingsPage.Game));
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheWhitelistSwitchDoesNotStopTheWindow(bool running) =>
        ui.Run(() =>
        {
            var host = new Host(Config()) { IsProcessRunning = running };
            var admin = new PlayerAdmin(host, Service(), new WhitelistService(), new PlayersService());

            var change = admin.SetWhitelistAsync(true);
            Assert.False(change.IsCompleted);
            PumpUntil(() => _horizon.Count == 1);
            AvaloniaFixture.Pump();
            Assert.False(change.IsCompleted);
            Assert.False(host.WasRefreshed);                 // nothing on screen before it is written

            _horizon.Answer.Set();
            PumpUntil(() => change.IsCompleted);

            Assert.False(_horizon.RanOnTheUiThread);
            Assert.True(host.WasRefreshed);
            Assert.True(host.StayedOnTheUiThread);
            Assert.Equal("true", Assert.Single(_horizon.Writes)["white-list"]);
            Assert.Empty(host.Said);
        });

    [Fact]
    public void ThePerformanceAdviceDoesNotStopTheWindow() =>
        ui.Run(() =>
        {
            var config = Config();
            // Any type is advised about its distances but Horizon; the folder is what says who writes.
            config.Type = ServerType.Vanilla;
            var page = new PerformanceSolutionsViewModel(new ServerViewModel(config, Service()),
                new PerformanceStatus(PerformanceLevel.Saturated, PerformanceCause.Ticks, 12.0, 80, 0));
            var row = page.Settings[0];

            var apply = row.ApplyCommand.ExecuteAsync(null);

            Assert.False(apply.IsCompleted);
            Assert.True(row.IsBusy);
            Assert.False(row.HasState);                      // not said to be done before it is

            _horizon.Answer.Set();
            PumpUntil(() => apply.IsCompleted);

            Assert.False(_horizon.RanOnTheUiThread);
            Assert.Equal(Localizer.Get("Sol_AppliedRestart"), row.State);
        });

    [Fact]
    public async Task TwoSavesOfOneServerTakeTurns()
    {
        Config();
        var first = Service().UpdateAsync(PropertiesPath, new Dictionary<string, string> { ["motd"] = "1" });
        // Horizon is rewriting its file: read now, the folder does not look like one of its servers.
        File.WriteAllText(HorizonConfig.PathIn(_folder), string.Empty);
        var second = Service().UpdateAsync(PropertiesPath, new Dictionary<string, string> { ["motd"] = "2" });

        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);
        _horizon.Answer.Set();
        await Task.WhenAll(first, second);

        Assert.False(_horizon.Overlapped);
        Assert.Equal(["1", "2"], _horizon.Writes.Select(w => w["motd"]));
        Assert.False(File.Exists(PropertiesPath));
    }

    [Fact]
    public async Task ARefusedSaveLetsTheNextOneThrough()
    {
        Config();
        _horizon.Answer.Set();
        _horizon.Refusal = "no";
        var changes = new Dictionary<string, string> { ["motd"] = "1" };
        await Assert.ThrowsAsync<UserFacingException>(() => Service().UpdateAsync(PropertiesPath, changes));

        _horizon.Refusal = null;
        await Service().UpdateAsync(PropertiesPath, changes).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(2, _horizon.Count);
    }

    /// <remarks>
    /// Both ports are taken, so the start is given up either way and says which one it read.
    /// </remarks>
    [Fact]
    public void AStartWaitsForTheSettingsBeingSaved() =>
        ui.Run(() =>
        {
            var config = Config();
            using var before = new TcpListener(IPAddress.Any, TestPorts.Next());
            using var after = new TcpListener(IPAddress.Any, TestPorts.Next());
            before.Start();
            after.Start();
            var (oldPort, newPort) = (PortOf(before), PortOf(after));
            WritePort(oldPort);
            _horizon.Saves = () => WritePort(newPort);
            var server = new ServerViewModel(config, Service());

            var save = server.WritePropertiesAsync(new Dictionary<string, string> { ["server-port"] = $"{newPort}" });
            var start = server.StartInternalAsync(isAutoRestart: true);
            AvaloniaFixture.Pump();
            Assert.False(start.IsCompleted);

            _horizon.Answer.Set();
            PumpUntil(() => save.IsCompleted && start.IsCompleted);

            var said = string.Join("\n", server.Console.ConsoleLines.Select(l => l.Text));
            Assert.Contains(Localizer.Format("Msg_AutoRestartPortBusyFmt", newPort), said);
            Assert.DoesNotContain(Localizer.Format("Msg_AutoRestartPortBusyFmt", oldPort), said);
        });

    private static int PortOf(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;

    private void WritePort(int port) => File.WriteAllText(HorizonConfig.PathIn(_folder),
        $"[server]\nport = {port}\n[engine]\nresources = \"C:/x\"\n");

    private sealed class Host(ServerConfig config) : IPlayerAdminHost
    {
        public readonly List<string> Said = [];
        public bool WasRefreshed;
        public bool StayedOnTheUiThread = true;

        public ServerConfig Config { get; } = config;
        public bool IsProcessRunning { get; init; }
        public bool WhitelistEnabled { get; private set; }

        public void SendToConsole(string command) { }
        public void Echo(string command) { }
        public void Say(string line) => Said.Add(line);
        public void RefreshPlayers() { }
        public void ShowWhitelistEnabled(bool on) => WhitelistEnabled = on;
        public void ResyncWhitelistSwitch() => StayedOnTheUiThread &= Dispatcher.UIThread.CheckAccess();

        public void RefreshWhitelist()
        {
            WasRefreshed = true;
            StayedOnTheUiThread &= Dispatcher.UIThread.CheckAccess();
        }
    }
}
