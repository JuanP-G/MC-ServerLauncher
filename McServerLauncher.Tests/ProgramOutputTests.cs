using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// What a program that stays open prints is read on threads of its own.
/// </summary>
/// <remarks>
/// On Windows a read of a program's output keeps its thread until something is printed, so each server
/// held two threads of the pool for as long as it ran. The pool starts with one per processor: with four
/// of them and three programs open, a new job of the app waited three seconds for its turn.
/// </remarks>
public sealed class ProgramOutputTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mcsl-output-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* temporary folder */ }
    }

    /// <summary>A program that says hello on both streams, and ends when it is told anything.</summary>
    private string PoliteServer()
    {
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(Path.Combine(_dir, "polite.cmd"), "@echo hello\r\n@echo trouble 1>&2\r\n@set /p line=\r\n");
            return "polite.cmd";
        }

        var script = Path.Combine(_dir, "polite.sh");
        File.WriteAllText(script, "#!/bin/sh\necho hello\necho trouble 1>&2\nread line\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return "polite.sh";
    }

    [Fact]
    public async Task AServersOutputIsNotReadOnThePool()
    {
        using var manager = new ServerProcessManager();
        var output = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var error = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.OutputReceived += (line, source) =>
        {
            var onThePool = Thread.CurrentThread.IsThreadPoolThread;
            if (source == ConsoleSource.Stdout && line.Trim() == "hello") output.TrySetResult(onThePool);
            if (source == ConsoleSource.Stderr && line.Trim() == "trouble") error.TrySetResult(onThePool);
        };

        manager.Start(new ServerConfig { Name = "polite", FolderPath = _dir, Type = ServerType.Pumpkin, JarFile = PoliteServer() });
        try
        {
            Assert.False(await output.Task.WaitAsync(TimeSpan.FromSeconds(30)));
            Assert.False(await error.Task.WaitAsync(TimeSpan.FromSeconds(30)));
        }
        finally
        {
            await manager.StopAsync(TimeSpan.FromSeconds(30));
        }
        Assert.Equal(ServerState.Stopped, manager.State);
    }

    [Fact]
    public async Task NorIsThePlayitAgents()
    {
        using var runner = new PlayitAgentRunner(Path.Combine(_dir, "agent"));
        var heard = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var agent = new Process
        {
            StartInfo = new ProcessStartInfo(Path.Combine(_dir, PoliteServer()))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };

        runner.StartProcess(agent, "key", () => { }, onOutput: line =>
        {
            if (line.Trim() == "hello") heard.TrySetResult(Thread.CurrentThread.IsThreadPoolThread);
        });

        Assert.False(await heard.Task.WaitAsync(TimeSpan.FromSeconds(30)));
        await agent.StandardInput.WriteLineAsync("bye");
        await agent.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Theory]
    [InlineData("one\ntwo\n", "one|two")]
    [InlineData("one\r\ntwo\r\n", "one|two")]
    [InlineData("10 %\r20 %\r", "10 %|20 %")]             // a progress bar
    [InlineData("one\n\n\r\ntwo", "one|||two")]            // empty lines count, and so does an unfinished one
    [InlineData("\r\n", "")]
    public void TextIsCutIntoLinesHoweverItArrives(string text, string expected)
    {
        for (var piece = 1; piece <= text.Length; piece++)
        {
            var lines = new List<string>();
            var splitter = new ProgramOutput.LineSplitter(lines.Add);
            foreach (var chunk in text.Chunk(piece)) splitter.Add(chunk);
            splitter.End();

            Assert.Equal(expected.Split('|'), lines);
        }
    }

    [Fact]
    public void ALineEndedOnlyByAReturnDoesNotWaitForTheNextOne()
    {
        var lines = new List<string>();
        new ProgramOutput.LineSplitter(lines.Add).Add("10 %\r");

        Assert.Equal(["10 %"], lines);
    }

    [Fact]
    public async Task ALetterThatArrivesInTwoHalvesIsStillOne()
    {
        using var pipe = new AnonymousPipeServerStream(PipeDirection.Out);
        var reader = new StreamReader(new AnonymousPipeClientStream(PipeDirection.In, pipe.ClientSafePipeHandle), Encoding.UTF8);
        var line = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        ProgramOutput.Read(reader, "test", l => line.TrySetResult(l));
        var bytes = Encoding.UTF8.GetBytes("ñandú\n");

        foreach (var b in bytes)
        {
            pipe.WriteByte(b);
            pipe.Flush();
            await Task.Delay(5);
        }

        Assert.Equal("ñandú", await line.Task.WaitAsync(TimeSpan.FromSeconds(30)));
    }
}
