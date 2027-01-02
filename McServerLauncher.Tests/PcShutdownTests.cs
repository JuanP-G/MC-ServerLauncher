using FluentIcons.Common;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// "Shut down the PC when empty" (#352), with servers, a clock and a switch of the tests' own: what it
/// waits for, what calls it off, and that it happens once.
/// </summary>
[Collection("avalonia")]
public class PcShutdownTests : IDisposable
{
    private readonly AvaloniaFixture _ui;
    private readonly IPopups _before = Shell.Popups;
    private readonly FakePopups _popups = new();

    public PcShutdownTests(AvaloniaFixture ui)
    {
        _ui = ui;
        Shell.Popups = _popups;
    }

    public void Dispose() => Shell.Popups = _before;

    private sealed class FakePopups : IPopups
    {
        public readonly List<Card> Cards = [];
        public bool Allowed => false;   // the system is quiet, and the countdown is shown all the same

        public void Notify(string heading, string source, string message, Icon icon, NotificationLevel level,
            NotificationSettings colours, bool preview = false)
        { }

        public ICountdownPopup Countdown(string heading, string source, string cancelText, Icon icon, Action cancel,
            NotificationSettings colours)
        {
            var card = new Card(cancel);
            Cards.Add(card);
            return card;
        }

        public sealed class Card(Action cancel) : ICountdownPopup
        {
            public bool Gone { get; private set; }
            public string Message { get; private set; } = string.Empty;
            public void Update(string message, double left) => Message = message;
            public void Dispose() => Gone = true;
            public void PressCancel() => cancel();
        }
    }

    /// <summary>A server as the option sees it.</summary>
    private sealed class FakeServer
    {
        public FakeServer(string name = "Survival") => Option = new ServerPcShutdownViewModel(new ServerPcShutdownHost(
            Name: () => name, IsRunning: () => Running, IsOn: () => Running || Preparing, WorldInUse: () => WorldInUse,
            People: () => People, CanSeePlayers: () => CanSeePlayers, ConfiguredMinutes: () => Minutes,
            WakesOnDemand: () => Wakes, IdleLeft: () => Left, Say: Said.Add));

        public bool Running = true, Preparing, WorldInUse, CanSeePlayers = true, Wakes;
        public int People, Minutes;
        public TimeSpan? Left;
        public readonly List<string> Said = [];
        public ServerPcShutdownViewModel Option { get; }

        /// <summary>Somebody comes in and leaves.</summary>
        public void Play()
        {
            People = 1;
            Option.Look();
            People = 0;
            Option.Look();
        }

        /// <summary>The empty-server clock runs out.</summary>
        public void StopForBeingEmpty() => Option.StopForBeingEmptyAsync(() =>
        {
            Running = false;
            return Task.CompletedTask;
        }).GetAwaiter().GetResult();
    }

    /// <summary>The computer, with its servers.</summary>
    private sealed class Pc
    {
        private readonly FakeServer[] _servers;
        public DateTime Now = new(2027, 1, 1, 3, 0, 0, DateTimeKind.Utc);
        public int TurnedOff;
        public string? Refusal;

        /// <summary>The system's question, on the computers that have one; null for none.</summary>
        public TaskCompletionSource<string?>? Permission;
        public int Asked;
        public PcShutdownViewModel Shutdown { get; }

        public Pc(params FakeServer[] servers)
        {
            _servers = servers;
            Shutdown = new PcShutdownViewModel(() => _servers.Select(s => s.Option), () =>
            {
                TurnedOff++;
                return Task.FromResult(Refusal);
            }, () => Now, () =>
            {
                if (Permission is null) return null;
                Asked++;
                return Permission.Task;
            });
            foreach (var server in servers) server.Option.ArmedChanged += Shutdown.ArmedChanged;
        }

        public void Pass(int seconds)
        {
            for (var i = 0; i < seconds; i++)
            {
                Now += TimeSpan.FromSeconds(1);
                Shutdown.Look();
            }
        }
    }

    private static string Band(string key, params object[] args) => Localizer.Format(key, args);

    [Fact]
    public void TwoMinutesAfterTheServerEmptiedThePcGoesOffOnce() => _ui.Run(() =>
    {
        var server = new FakeServer();
        var pc = new Pc(server);
        server.Option.IsArmed = true;
        server.Play();
        server.StopForBeingEmpty();

        pc.Shutdown.Look();
        Assert.True(pc.Shutdown.IsLastCall);
        Assert.Equal(Localizer.Format("Pc_LastCallFmt", "2:00"), pc.Shutdown.LastCallText);
        Assert.Empty(server.Option.BandText);   // the window's own strip says it now

        pc.Pass(119);
        Assert.Equal(0, pc.TurnedOff);
        Assert.Equal(Localizer.Format("Pc_LastCallFmt", "0:01"), Assert.Single(_popups.Cards).Message);

        pc.Pass(60);
        Assert.Equal(1, pc.TurnedOff);
        Assert.False(server.Option.IsArmed);   // for that one time
        Assert.True(_popups.Cards[0].Gone);
        Assert.Contains(Localizer.Get("Msg_PcTurningOff"), server.Said);
    });

    [Fact]
    public void NothingCountsUntilSomebodyHasPlayed() => _ui.Run(() =>
    {
        var server = new FakeServer { Minutes = 15 };
        server.Option.IsArmed = true;

        // Kept up, whatever its own limit, or there would be nothing for the first friend to join.
        Assert.Equal(0, server.Option.IdleMinutes());

        // One that wakes on demand may sleep meanwhile, and that is not the end of anything.
        server.Wakes = true;
        Assert.Equal(15, server.Option.IdleMinutes());
        var pc = new Pc(server);
        server.StopForBeingEmpty();
        pc.Pass(300);
        Assert.False(pc.Shutdown.IsLastCall);
        Assert.Equal(Band("Pc_BandWaitingFmt", 15), server.Option.BandText);
    });

    [Theory]
    [InlineData(0, 10)]
    [InlineData(25, 25)]
    public void OnceSomebodyPlayedItWaitsTheServersMinutesOrTen(int configured, int expected) => _ui.Run(() =>
    {
        var server = new FakeServer { Minutes = configured };
        server.Play();
        Assert.Equal(configured, server.Option.IdleMinutes());   // not switched on: as always

        server.Option.IsArmed = true;
        Assert.Equal(expected, server.Option.IdleMinutes());
    });

    [Fact]
    public void TheStripFollowsTheServer() => _ui.Run(() =>
    {
        var server = new FakeServer { Minutes = 25 };
        var pc = new Pc(server);
        Assert.False(server.Option.HasBand);

        server.Option.IsArmed = true;
        Assert.Equal(Band("Pc_BandWaitingFmt", 25), server.Option.BandText);

        server.People = 1;
        server.Option.Look();
        pc.Pass(1);
        Assert.Equal(Band("Pc_BandPlayingFmt", 25), server.Option.BandText);

        server.People = 0;
        server.Left = TimeSpan.FromSeconds(582);
        pc.Pass(1);
        Assert.Equal(Band("Pc_BandCountingFmt", "9:42"), server.Option.BandText);
    });

    [Fact]
    public void WhoPlayedInAnEarlierRunDoesNotCount() => _ui.Run(() =>
    {
        var server = new FakeServer();
        server.Play();
        server.Running = false;
        server.Option.ServerStopped();
        server.Running = true;

        server.Option.IsArmed = true;

        Assert.Equal(0, server.Option.IdleMinutes());
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CancelSwitchesItOffFromTheCardAndFromTheWindow(bool card) => _ui.Run(() =>
    {
        var one = new FakeServer("One");
        var two = new FakeServer("Two");
        var pc = new Pc(one, two);
        foreach (var server in new[] { one, two })
        {
            server.Option.IsArmed = true;
            server.Play();
            server.StopForBeingEmpty();
        }
        pc.Pass(30);
        Assert.True(pc.Shutdown.IsLastCall);

        if (card) _popups.Cards[0].PressCancel();
        else pc.Shutdown.CancelCommand.Execute(null);
        pc.Pass(300);

        Assert.Equal(0, pc.TurnedOff);
        Assert.False(one.Option.IsArmed || two.Option.IsArmed);
        Assert.False(pc.Shutdown.IsLastCall);
        Assert.True(Assert.Single(_popups.Cards).Gone);   // and no second one between server and server
    });

    /// <summary>Called off, that evening is over: switched on again, it waits for somebody like the first time.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SwitchedOnAgainAfterACancelItWaitsForSomebodyAgain(bool startedFirst) => _ui.Run(() =>
    {
        var server = new FakeServer();
        var pc = new Pc(server);
        server.Option.IsArmed = true;
        server.Play();
        server.StopForBeingEmpty();
        server.Option.ServerStopped();
        pc.Pass(30);
        pc.Shutdown.CancelCommand.Execute(null);

        if (startedFirst)
        {
            server.Running = true;
            server.Option.Look();
        }
        server.Option.IsArmed = true;
        pc.Pass(300);

        Assert.Equal(0, server.Option.IdleMinutes());
        Assert.False(pc.Shutdown.IsLastCall);
        Assert.Equal(0, pc.TurnedOff);
        Assert.Equal(Band("Pc_BandWaitingFmt", 10), server.Option.BandText);
    });

    /// <summary>With the server up, switching it off and on again forgets nobody who played in this run.</summary>
    [Fact]
    public void SwitchedOffAndOnWhileItRunsItRemembersWhoPlayed() => _ui.Run(() =>
    {
        var server = new FakeServer();
        server.Option.IsArmed = true;
        server.Play();

        server.Option.IsArmed = false;
        server.Option.IsArmed = true;

        Assert.Equal(10, server.Option.IdleMinutes());
    });

    [Fact]
    public void AnotherServerThatIsOnKeepsThePcOnAndItsStopLetsItGo() => _ui.Run(() =>
    {
        var server = new FakeServer();
        var other = new FakeServer("Creative");
        var pc = new Pc(server, other);
        server.Option.IsArmed = true;
        server.Play();
        server.StopForBeingEmpty();

        pc.Pass(600);
        Assert.False(pc.Shutdown.IsLastCall);
        Assert.Equal(Band("Pc_BandOtherOnFmt", "Creative"), server.Option.BandText);

        other.Running = false;
        pc.Pass(1);
        Assert.True(pc.Shutdown.IsLastCall);

        other.Preparing = true;   // the user starts it in those two minutes
        pc.Pass(1);
        Assert.False(pc.Shutdown.IsLastCall);
    });

    [Fact]
    public void ABackupOfAnyServerIsWaitedFor() => _ui.Run(() =>
    {
        var server = new FakeServer();
        var other = new FakeServer("Creative") { Running = false, WorldInUse = true };
        var pc = new Pc(server, other);
        server.Option.IsArmed = true;
        server.Play();
        server.StopForBeingEmpty();

        pc.Pass(600);
        Assert.Equal(Band("Pc_BandBackupFmt", "Creative"), server.Option.BandText);
        Assert.Equal(0, pc.TurnedOff);

        other.WorldInUse = false;
        pc.Pass(1);
        Assert.True(pc.Shutdown.IsLastCall);
    });

    [Fact]
    public void TheStopsOwnBackupIsPartOfTheStop() => _ui.Run(() =>
    {
        var server = new FakeServer();
        var pc = new Pc(server);
        server.Option.IsArmed = true;
        server.Play();
        var backup = new TaskCompletionSource();

        var stop = server.Option.StopForBeingEmptyAsync(() =>
        {
            server.Running = false;   // stopped already, with the copy still being made
            return backup.Task;
        });
        pc.Pass(300);
        Assert.False(pc.Shutdown.IsLastCall);
        Assert.Equal(Band("Pc_BandStopping"), server.Option.BandText);

        backup.SetResult();
        stop.GetAwaiter().GetResult();
        pc.Pass(1);
        Assert.True(pc.Shutdown.IsLastCall);
    });

    [Fact]
    public void AStopThatDidNotWorkIsNotAnEmptyServer() => _ui.Run(() =>
    {
        var server = new FakeServer();
        var pc = new Pc(server);
        server.Option.IsArmed = true;
        server.Play();

        server.Option.StopForBeingEmptyAsync(() => Task.CompletedTask).GetAwaiter().GetResult();   // still running
        pc.Pass(300);
        server.Option.Look();
        server.Running = false;   // and later it crashes
        pc.Pass(300);

        Assert.False(pc.Shutdown.IsLastCall);
        Assert.Equal(0, pc.TurnedOff);
    });

    [Fact]
    public void AFriendWakingTheServerInTheLastMinutesCallsItOffUntilTheyLeave() => _ui.Run(() =>
    {
        var server = new FakeServer { Wakes = true };
        var pc = new Pc(server);
        server.Option.IsArmed = true;
        server.Play();
        server.StopForBeingEmpty();
        pc.Pass(100);

        server.Running = true;
        server.Option.Look();
        pc.Pass(300);
        Assert.Equal(0, pc.TurnedOff);
        Assert.True(server.Option.IsArmed);
        Assert.True(_popups.Cards[0].Gone);

        // Even if they never get in: it was empty before, and it is again.
        Assert.Equal(10, server.Option.IdleMinutes());
        server.StopForBeingEmpty();
        pc.Pass(119);
        Assert.Equal(0, pc.TurnedOff);   // the two minutes start from the top
        pc.Pass(2);
        Assert.Equal(1, pc.TurnedOff);
    });

    [Fact]
    public void TwoServersWithItOnWaitForBothAndNotForEachOther() => _ui.Run(() =>
    {
        var one = new FakeServer("One");
        var two = new FakeServer("Two");
        var pc = new Pc(one, two);
        foreach (var server in new[] { one, two }) { server.Option.IsArmed = true; server.Play(); }

        Assert.Equal(10, one.Option.IdleMinutes());
        Assert.Equal(10, two.Option.IdleMinutes());
        one.StopForBeingEmpty();
        two.Running = false;   // stopped some other way: its friends may still come
        pc.Pass(300);
        Assert.False(pc.Shutdown.IsLastCall);
        Assert.Equal(Band("Pc_BandOtherWaitingFmt", "Two"), one.Option.BandText);

        two.StopForBeingEmpty();
        pc.Pass(1);
        Assert.True(pc.Shutdown.IsLastCall);
        pc.Pass(200);
        Assert.Equal(1, pc.TurnedOff);
    });

    [Fact]
    public void AComputerThatWasAsleepGetsItsTwoMinutesAgain() => _ui.Run(() =>
    {
        var server = new FakeServer();
        var pc = new Pc(server);
        server.Option.IsArmed = true;
        server.Play();
        server.StopForBeingEmpty();
        pc.Pass(60);

        pc.Now += TimeSpan.FromHours(8);
        pc.Shutdown.Look();

        Assert.Equal(0, pc.TurnedOff);
        Assert.Equal(Localizer.Format("Pc_LastCallFmt", "2:00"), pc.Shutdown.LastCallText);
    });

    [Fact]
    public void ARefusalIsSaidAndNotTriedAgain() => _ui.Run(() =>
    {
        var server = new FakeServer();
        var pc = new Pc(server) { Refusal = "Access denied" };
        server.Option.IsArmed = true;
        server.Play();
        server.StopForBeingEmpty();

        pc.Pass(600);

        Assert.Equal(1, pc.TurnedOff);
        Assert.Equal(Localizer.Format("Msg_PcNotTurnedOffFmt", "Access denied"), pc.Shutdown.Failure.Text);
        Assert.Contains(pc.Shutdown.Failure.Text, server.Said);
    });

    [Fact]
    public void AServerWhosePlayersCannotBeSeenSaysItWillNotDoIt() => _ui.Run(() =>
    {
        var server = new FakeServer { CanSeePlayers = false };
        var pc = new Pc(server);

        server.Option.IsArmed = true;

        Assert.Equal(Localizer.Get("Pc_BandCannotSee"), server.Option.BandText);
        server.Option.DisarmCommand.Execute(null);
        Assert.False(server.Option.HasBand);
        pc.Pass(1);
    });

    [Fact]
    public void WindowsIsAskedWithoutForcingTheOtherPrograms()
    {
        var (file, arguments) = PcPower.Command(windows: true, mac: false, @"C:\Windows\System32");

        Assert.EndsWith("shutdown.exe", file);
        // Any time but zero implies /f, which closes them without letting them save.
        Assert.Equal(["/s", "/t", "0"], arguments);
        Assert.Equal(["poweroff", "--no-ask-password"], PcPower.Command(windows: false, mac: false, "").Arguments);
    }

    [Fact]
    public void TheMacIsAskedThroughTheSameProgramItsPermissionIsFor()
    {
        var (file, arguments) = PcPower.Command(windows: false, mac: true, "");
        var (asks, harmless) = PcPower.PermissionCommand();

        Assert.Equal(["-e", "tell application \"System Events\" to shut down"], arguments);
        Assert.Equal(file, asks);
        Assert.StartsWith("tell application \"System Events\" to ", harmless[1]);
        Assert.DoesNotContain("shut", harmless[1]);
    }

    [Fact]
    public void WhereTheSystemAsksNothingCountsUntilItIsAllowed() => _ui.Run(() =>
    {
        var server = new FakeServer();
        var pc = new Pc(server) { Permission = new TaskCompletionSource<string?>() };

        server.Option.IsArmed = true;
        Assert.Equal(Localizer.Get("Pc_BandAsking"), server.Option.BandText);
        server.Play();
        server.StopForBeingEmpty();
        pc.Pass(1);
        Assert.False(pc.Shutdown.IsLastCall);

        pc.Permission.SetResult(null);
        AvaloniaFixture.Pump();
        Assert.True(pc.Shutdown.IsLastCall);
        Assert.Equal(1, pc.Asked);
        pc.Shutdown.Cancel();
    });

    [Fact]
    public void ARefusedPermissionSwitchesItOffAndTheNextTimeItIsAskedAgain() => _ui.Run(() =>
    {
        var server = new FakeServer();
        var pc = new Pc(server) { Permission = new TaskCompletionSource<string?>() };

        server.Option.IsArmed = true;
        pc.Permission.SetResult("Not authorized to send Apple events to System Events. (-1743)");
        AvaloniaFixture.Pump();

        Assert.False(server.Option.IsArmed);
        Assert.False(server.Option.HasBand);
        Assert.Equal(Localizer.Get("Pc_NotAllowed"), pc.Shutdown.Failure.Text);
        Assert.Contains("-1743", Assert.Single(server.Said));

        pc.Permission = new TaskCompletionSource<string?>();
        server.Option.IsArmed = true;
        Assert.Equal(2, pc.Asked);
        Assert.False(pc.Shutdown.Failure.IsShown);   // the old answer goes as the question comes back
        pc.Permission.SetResult(null);
        AvaloniaFixture.Pump();
        Assert.Equal(Band("Pc_BandWaitingFmt", 10), server.Option.BandText);
        pc.Shutdown.Cancel();
    });

    [Fact]
    public void AnAnswerThatComesAfterItWasCalledOffChangesNothing() => _ui.Run(() =>
    {
        var server = new FakeServer();
        var pc = new Pc(server) { Permission = new TaskCompletionSource<string?>() };

        server.Option.IsArmed = true;
        server.Option.DisarmCommand.Execute(null);
        pc.Permission.SetResult("no");
        AvaloniaFixture.Pump();

        Assert.False(pc.Shutdown.Failure.IsShown);
        Assert.Empty(server.Said);
    });

    [Theory]
    [InlineData(0, "", null)]
    [InlineData(5, "Access is denied.(5)\r\n", "Access is denied.(5)")]
    [InlineData(-1, "", "-1")]
    public void ARefusalSaysWhatTheSystemSaid(int code, string error, string? expected) =>
        Assert.Equal(expected, PcPower.Refusal(new ProcessRunner.Result(code, "", error)));
}

/// <summary>The same, through the real main view model and the real server.</summary>
[Collection("avalonia")]
public class PcShutdownWiringTests(AvaloniaFixture ui) : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mcl-pc-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { /* best-effort */ }
    }

    private MainViewModel Main(List<string> steps)
    {
        File.WriteAllText(Path.Combine(_folder, "servers.json"), System.Text.Json.JsonSerializer.Serialize(
            new[] { new ServerConfig { Name = "pc-tests", FolderPath = _folder, GameVersion = "1.21.1" } }));
        return new MainViewModel(_folder)
        {
            ShutDownServer = _ => { steps.Add("server"); return Task.CompletedTask; },
            StopDiscord = () => Task.CompletedTask,
            ActivateServer = _ => steps.Add("resumed"),
            EndProcess = () => steps.Add("exit"),
        };
    }

    /// <summary>Runs the server dry and lets the two minutes pass, on a clock that is not the real one.</summary>
    private static void EmptyAndWait(MainViewModel main)
    {
        var server = main.Servers.Single();
        server.PcShutdown.IsArmed = true;
        server.Players.TrackPlayers("[12:00:00] [Server thread/INFO]: Alex joined the game");
        server.PcShutdown.Look();
        server.PcShutdown.StopForBeingEmptyAsync(() => Task.CompletedTask).GetAwaiter().GetResult();
        main.PcShutdown.Look();
        Assert.True(main.PcShutdown.IsLastCall);
        main.PcShutdown.RunOut();
    }

    [Fact]
    public void TheAppClosesFirstAndLeavesOnlyIfTheSystemAccepts() => ui.Run(() =>
    {
        var steps = new List<string>();
        var main = Main(steps);
        main.PowerOff = () => { steps.Add("power"); return Task.FromResult<string?>(null); };

        EmptyAndWait(main);

        Assert.Equal(["server", "power", "exit"], steps);
    });

    [Fact]
    public void ARefusalBringsTheServersBack() => ui.Run(() =>
    {
        var steps = new List<string>();
        var main = Main(steps);
        main.PowerOff = () => Task.FromResult<string?>("no");

        EmptyAndWait(main);

        Assert.Equal(["server", "resumed"], steps);
        Assert.True(main.PcShutdown.Failure.IsShown);
    });

    /// <summary>What keeps a test, or a recording, from switching off the computer it runs on.</summary>
    [Fact]
    public void WithoutTheAppThereIsNothingToSwitchItOffWith() => ui.Run(() =>
    {
        var steps = new List<string>();
        var main = Main(steps);
        Assert.Null(main.PowerOff);

        EmptyAndWait(main);

        Assert.Empty(steps);
        Assert.True(main.PcShutdown.Failure.IsShown);
    });

    [Fact]
    public void TheServersOfTheListAreHeard() => ui.Run(() =>
    {
        var option = Main([]).Servers.Single().PcShutdown;

        option.IsArmed = true;
        Assert.Equal(Localizer.Format("Pc_BandWaitingFmt", 10), option.BandText);

        option.IsArmed = false;
        Assert.False(option.HasBand);
    });

    [Fact]
    public void ClosingTheAppForgetsIt() => ui.Run(() =>
    {
        var main = Main([]);
        main.Servers.Single().PcShutdown.IsArmed = true;

        _ = main.ShutdownAllAsync();

        Assert.False(main.Servers.Single().PcShutdown.IsArmed);
    });
}
