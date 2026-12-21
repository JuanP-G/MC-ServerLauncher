using System.IO.Pipes;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// One running copy per user, and a second launch that brings the first one's window back.
/// </summary>
/// <remarks>
/// These drive the real lock file and the real named pipe — mocking them would test the mock, and
/// the whole mechanism <em>is</em> the operating system's behaviour. <see cref="SingleInstance.Scope"/>
/// keeps them in their own namespace so they never touch the copy of the app the developer has open,
/// and each test gets a fresh one so they cannot inherit each other's leftovers either.
/// </remarks>
public class SingleInstanceTests : IDisposable
{
    // A scope of its own per test, not one shared by the class. xUnit builds a fresh instance for
    // each test, and on Linux a named pipe is a socket file in /tmp: a listener from the previous
    // test still letting go of that path made the next one unable to bind, which failed on CI and
    // not on Windows.
    public SingleInstanceTests() =>
        SingleInstance.Scope = "tests-" + Guid.NewGuid().ToString("N")[..8];

    public void Dispose() => SingleInstance.Scope = null;

    [Fact]
    public void ATestsLockIsNeverInTheRealDataFolderAndGoesAwayAfterwards()
    {
        // A scope used to change only the lock file's name, not its folder: every run of these
        // tests left its own instance-tests-*.lock in the data folder of whoever ran them — more
        // than eight hundred on one machine. Here, in this class, because Scope is static and a
        // second class setting it in parallel would pull the other onto the real lock.
        var name = $"instance-{SingleInstance.Scope}.lock";
        var real = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "McServerLauncher");
        var tests = Path.Combine(Path.GetTempPath(), "mcsl-instance-tests");

        using (var instance = SingleInstance.TryAcquire(out _))
        {
            Assert.NotNull(instance);
            Assert.False(File.Exists(Path.Combine(real, name)));
            Assert.True(File.Exists(Path.Combine(tests, name)));
        }

        Assert.False(File.Exists(Path.Combine(tests, name)));
    }

    [Fact]
    public void SecondClaimIsRefusedWhileTheFirstHoldsIt()
    {
        using var first = SingleInstance.TryAcquire(out var alreadyRunning);
        Assert.NotNull(first);
        Assert.False(alreadyRunning);

        var second = SingleInstance.TryAcquire(out var seesTheFirst);

        Assert.Null(second);

        // "Someone else is running" and "the mechanism failed" are handled in opposite ways, so
        // this flag carries the whole decision: yield, or carry on and open anyway.
        Assert.True(seesTheFirst);
    }

    [Fact]
    public void LockIsReleasedWhenTheHolderGoesAway()
    {
        var first = SingleInstance.TryAcquire(out _);
        Assert.NotNull(first);
        first!.Dispose();

        using var second = SingleInstance.TryAcquire(out var alreadyRunning);

        Assert.NotNull(second);
        Assert.False(alreadyRunning);
    }

    [Fact]
    public async Task SecondLaunchAsksTheFirstToShowItself()
    {
        using var running = SingleInstance.TryAcquire(out _);
        Assert.NotNull(running);

        var asked = new TaskCompletionSource();
        running!.ActivationRequested += () => asked.TrySetResult();

        // Signal until it lands, rather than assuming the listener is already up. TryAcquire
        // starts it asynchronously, so signalling straight away raced it and the test failed about
        // once in five. Probing first with a throwaway connection was worse: on Linux, where these
        // pipes are Unix sockets, the probe consumed the pending connection and the real signal
        // then arrived before the listener had re-armed. Retrying is also what a person does — they
        // launch the app again.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!asked.Task.IsCompleted && DateTime.UtcNow < deadline)
        {
            SingleInstance.SignalExistingInstance();
            await Task.WhenAny(asked.Task, Task.Delay(200));
        }

        Assert.True(asked.Task.IsCompleted, "la activación no llegó en 20 s");
    }

    [Fact]
    public async Task AConnectionThatNeverSpeaksDoesNotKillActivation()
    {
        // The finding. A second launch that dies between Connect and Write used to leave the
        // listener blocked in a synchronous read for good: from then on, launching the app again
        // silently stopped bringing the window back, with nothing anywhere to say why.
        using var running = SingleInstance.TryAcquire(out _);
        Assert.NotNull(running);

        var asked = new TaskCompletionSource();
        running!.ActivationRequested += () => asked.TrySetResult();

        // Connect, say nothing, and — this is the part that matters — stay connected. Closing the
        // pipe would end the read by itself and prove nothing; the bug is a peer that holds the
        // connection open in silence.
        using var mute = await ConnectWhenListening();
        await Task.Delay(200);

        // The listener has to recover on its own and answer the next launch. Generous, because it
        // must outlast the abandoned connection's own deadline.
        var recovered = false;
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (DateTime.UtcNow < limit && !recovered)
        {
            if (SingleInstance.SignalExistingInstance() &&
                await Task.WhenAny(asked.Task, Task.Delay(1000)) == asked.Task)
            {
                recovered = true;
            }
        }

        Assert.True(recovered, "la activación quedó colgada tras una conexión que no escribió nada");
    }

    // A launch that found the claim held and unanswered (#160) asks again from its window. These
    // drive Program.RetryBlockedLaunch against the real lock and pipe: each of its three answers.

    [Fact]
    public async Task ABlockedLaunchIsAnsweredWhenTheRunningCopyListens()
    {
        using var running = SingleInstance.TryAcquire(out _);
        Assert.NotNull(running);

        var outcome = ViewModels.BlockedLaunchOutcome.StillBlocked;
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (outcome != ViewModels.BlockedLaunchOutcome.Answered && DateTime.UtcNow < limit)
        {
            outcome = Program.RetryBlockedLaunch();
            if (outcome != ViewModels.BlockedLaunchOutcome.Answered) await Task.Delay(100);
        }

        Assert.Equal(ViewModels.BlockedLaunchOutcome.Answered, outcome);
        Assert.Null(Program.Instance);   // it did not take anything over
    }

    [Fact]
    public void ABlockedLaunchTakesOverOnceTheOtherCopyHasGone()
    {
        try
        {
            Assert.Equal(ViewModels.BlockedLaunchOutcome.Freed, Program.RetryBlockedLaunch());
            Assert.NotNull(Program.Instance);
            Assert.False(Program.LaunchBlocked);
        }
        finally
        {
            Program.ReleaseInstance();
        }
    }

    [Fact]
    public void ABlockedLaunchKeepsWaitingWhileTheClaimIsHeldInSilence()
    {
        // Held the way a wedged copy holds it: the lock taken, nobody on the pipe.
        var dir = Path.Combine(Path.GetTempPath(), "mcsl-instance-tests");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"instance-{SingleInstance.Scope}.lock");
        try
        {
            using (new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Equal(ViewModels.BlockedLaunchOutcome.StillBlocked, Program.RetryBlockedLaunch());
                Assert.Null(Program.Instance);
            }
        }
        finally
        {
            Program.ReleaseInstance();
            File.Delete(path);
        }
    }

    /// <summary>
    /// Connects once the listener is actually up, rather than assuming it already is.
    /// </summary>
    /// <remarks>
    /// The listener is started on a background task, and on Unix the socket only exists from the
    /// first WaitForConnection onwards, so a connect issued immediately after acquiring can arrive
    /// before there is anything to connect to.
    /// </remarks>
    private static async Task<NamedPipeClientStream> ConnectWhenListening()
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (true)
        {
            var pipe = new NamedPipeClientStream(".", PipeNameForTests(), PipeDirection.Out);
            try
            {
                pipe.Connect(500);
                return pipe;
            }
            catch (TimeoutException)
            {
                pipe.Dispose();
                if (DateTime.UtcNow > limit) throw;
                await Task.Delay(100);
            }
        }
    }

    /// <summary>
    /// The same name the service builds, so the test connects where it is really listening.
    /// </summary>
    private static string PipeNameForTests()
    {
        var field = typeof(SingleInstance).GetProperty("PipeName",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        return (string)field!.GetValue(null)!;
    }
}
