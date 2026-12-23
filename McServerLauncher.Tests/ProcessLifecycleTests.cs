using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// Starting and stopping the programs the app runs: a stop that always comes back, a server that is
/// not called ready too early, an agent that can be retried, and an app that does not offer to kill
/// itself.
/// </summary>
[Collection("avalonia")]   // it swaps Shell.Dialogs, as BackupLowsTests does
public class ProcessLifecycleTests : IDisposable
{
    /// <summary>Says no to everything, and counts what it was asked.</summary>
    private sealed class RefusingDialogs : IDialogService
    {
        public Task<PlayitAnswer?> AskPlayitAccountAsync() => Task.FromResult<PlayitAnswer?>(null);

        public Task<string?> PickZipDestinationAsync(string title, string suggestedName) =>
            Task.FromResult<string?>(null);

        public Task<MissingDependenciesChoice> AskMissingDependenciesAsync(string serverName,
            IReadOnlyList<ContentDependencyCheck.Missing> missing) =>
            Task.FromResult(MissingDependenciesChoice.Cancel);

        public int Questions { get; private set; }

        public Task ShowAsync(string message, string title) => Task.CompletedTask;

        public Task<bool> ConfirmAsync(string message, string title)
        {
            Questions++;
            return Task.FromResult(false);
        }
    }

    private readonly string _dir = Directory.CreateTempSubdirectory("mcsl-lifecycle-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* a process may still hold it */ }
    }

    /// <summary>A program that runs for a minute and never reads its input.</summary>
    private string DeafServer()
    {
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(Path.Combine(_dir, "deaf.cmd"), "@ping -n 60 127.0.0.1 >nul\r\n");
            return "deaf.cmd";
        }

        var script = Path.Combine(_dir, "deaf.sh");
        File.WriteAllText(script, "#!/bin/sh\nsleep 60\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return "deaf.sh";
    }

    [Fact]
    public async Task StoppingAServerThatNoLongerReadsItsInputStillComesBack()
    {
        using var manager = new ServerProcessManager();
        manager.Start(new ServerConfig { Name = "deaf", FolderPath = _dir, Type = ServerType.Pumpkin, JarFile = DeafServer() });
        var process = manager.CurrentProcess!;
        var pid = process.Id;
        try
        {
            // More than the pipe holds, so the "stop" queued behind it cannot be written.
            manager.SendCommand(new string('x', 4 << 20));

            await manager.StopAsync(TimeSpan.FromSeconds(1)).WaitAsync(TimeSpan.FromSeconds(30));

            Assert.Equal(ServerState.Stopped, manager.State);
        }
        finally
        {
            try { Process.GetProcessById(pid).Kill(entireProcessTree: true); } catch { /* gone */ }
        }
    }

    [Theory]
    [InlineData("[12:00:00] [Server thread/INFO]: Done (3.200s)! For help, type \"help\"")]
    [InlineData("[12:00:00 INFO]: Done (17,042s)! For help, type \"help\"")]
    [InlineData("[12:00:00] [Server thread/INFO] [minecraft/DedicatedServer]: Done (41.5s)! For help, type \"help\"")]
    [InlineData("[12:00:00] [Server thread/INFO] (Minecraft) Done (3.2s)! For help, type \"help\"")]
    [InlineData("[12Jun2026 12:00:00.123] [Server thread/INFO] [net.minecraft.server.dedicated.DedicatedServer/]: Done (9.1s)!")]
    [InlineData("2013-04-01 12:00:00 [INFO] Done (6212544000ns)! For help, type \"help\" or \"?\"")]
    public void TheServersOwnDoneLineMeansReady(string line) => Assert.True(ServerProcessManager.IsReadyLine(line));

    [Theory]
    [InlineData("[12:00:00] [Server thread/INFO]: [SomeMod] Done (12 recipes) loading")]
    [InlineData("[12:00:00] [Worker-Main-1/INFO]: Registry sync Done (0.2s)!")]
    [InlineData("[12:00:00] [Server thread/INFO]: <Alex> Done (3.2s)!")]
    [InlineData("[12:00:00] [Server thread/INFO]: Done (see the log)")]
    [InlineData("Done (")]
    public void AnyOtherLineWithThoseWordsDoesNot(string line) => Assert.False(ServerProcessManager.IsReadyLine(line));

    [Fact]
    public void AnAgentThatCouldNotBeStartedCanBeTriedAgain()
    {
        using var runner = new PlayitAgentRunner(_dir);
        var deleted = false;
        var missing = new Process
        {
            StartInfo = new ProcessStartInfo(Path.Combine(_dir, "no-such-agent"))
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };

        Assert.ThrowsAny<Exception>(() => runner.StartProcess(missing, "key", () => deleted = true));

        Assert.False(runner.AlreadyRunningWith("key"));
        Assert.True(deleted);
    }

    [Theory]
    [InlineData(false)]   // [::], which also takes IPv4 when dual-stack
    [InlineData(true)]    // [::1] only
    public void AnIPv6ListenerIsTracedToItsProcess(bool loopbackOnly)
    {
        if (!OperatingSystem.IsWindows() || !Socket.OSSupportsIPv6) return;   // the table that changed

        var holder = new TcpListener(loopbackOnly ? IPAddress.IPv6Loopback : IPAddress.IPv6Any, 0);
        holder.Start();
        try
        {
            var port = ((IPEndPoint)holder.LocalEndpoint).Port;

            Assert.Equal(Environment.ProcessId, new PortService().GetListeningPid(port));
        }
        finally { holder.Stop(); }
    }

    [Fact]
    public async Task APortTheLauncherItselfHoldsIsNeverOfferedForClosing()
    {
        // Elsewhere the holder's process cannot be told, and nothing is offered for closing anyway.
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return;

        var holder = new TcpListener(IPAddress.Any, 0);
        holder.Start();
        var dialogs = Shell.Dialogs;
        var asked = new RefusingDialogs();
        Shell.Dialogs = asked;
        try
        {
            var port = ((IPEndPoint)holder.LocalEndpoint).Port;
            // The precondition, so a platform that cannot tell the holder fails saying so.
            Assert.Equal(Environment.ProcessId, new PortService().GetListeningPid(port));
            File.WriteAllText(Path.Combine(_dir, "server.properties"), $"server-port={port}\n");
            var said = new List<string>();
            var preflight = new StartPreflight(new ServerConfig { Name = "Test", FolderPath = _dir },
                new PreflightHost(() => "Test", said.Add, () => { }, (_, _) => Task.CompletedTask),
                new JavaService(), new PortService(), new ServerPropertiesService());

            Assert.False(await preflight.PortIsFreeAsync(isAutoRestart: false));

            Assert.Equal(0, asked.Questions);
            Assert.Single(said);
        }
        finally
        {
            Shell.Dialogs = dialogs;
            holder.Stop();
        }
    }
}
