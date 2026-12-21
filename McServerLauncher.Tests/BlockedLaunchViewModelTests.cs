using McServerLauncher.ViewModels;

namespace McServerLauncher.Tests;

/// <summary>
/// The window a launch shows when the copy already running holds the claim and does not answer.
/// </summary>
/// <remarks>
/// The finding (#160): such a launch ended without a window or a word, so clicking the icon seemed
/// to do nothing. These drive the window's decisions with every answer the other copy can give.
/// </remarks>
public class BlockedLaunchViewModelTests
{
    [Theory]
    [InlineData(BlockedLaunchOutcome.Answered)]
    [InlineData(BlockedLaunchOutcome.Freed)]
    public async Task AnAnswerEndsTheWaitOnceAndStopsAsking(BlockedLaunchOutcome answer)
    {
        var asked = 0;
        var vm = new BlockedLaunchViewModel(() => { asked++; return answer; });
        var finished = new List<BlockedLaunchOutcome>();
        vm.Finished += finished.Add;

        await vm.AskOnceAsync();
        await vm.AskOnceAsync();   // the timer's next tick, after the answer

        Assert.Equal([answer], finished);
        Assert.Equal(1, asked);
        Assert.False(vm.RetryCommand.CanExecute(null));
    }

    [Fact]
    public async Task ItKeepsWaitingAndOnlyCallsItStuckAfterAWhile()
    {
        var now = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
        var vm = new BlockedLaunchViewModel(() => BlockedLaunchOutcome.StillBlocked, () => now);
        var finished = false;
        vm.Finished += _ => finished = true;

        now += TimeSpan.FromSeconds(6);
        await vm.AskOnceAsync();
        Assert.False(vm.LooksStuck);
        Assert.Contains("0:06", vm.ElapsedText);

        now += BlockedLaunchViewModel.StuckAfter;
        await vm.AskOnceAsync();
        Assert.True(vm.LooksStuck);
        Assert.Contains("0:36", vm.ElapsedText);
        Assert.False(finished);
        Assert.True(vm.RetryCommand.CanExecute(null));
    }

    [Fact]
    public async Task AnAttemptThatThrowsIsNotAnAnswer()
    {
        var vm = new BlockedLaunchViewModel(() => throw new IOException("pipe broken"));
        var finished = false;
        vm.Finished += _ => finished = true;

        await vm.AskOnceAsync();

        Assert.False(finished);
        Assert.False(vm.IsAsking);
        Assert.True(vm.RetryCommand.CanExecute(null));
    }

    [Fact]
    public async Task ASecondAttemptWhileOneIsUnderWayDoesNothing()
    {
        var release = new ManualResetEventSlim();
        var asked = 0;
        var vm = new BlockedLaunchViewModel(() =>
        {
            Interlocked.Increment(ref asked);
            release.Wait(TimeSpan.FromSeconds(10));
            return BlockedLaunchOutcome.StillBlocked;
        });

        var first = vm.AskOnceAsync();
        Assert.True(vm.IsAsking);
        Assert.False(vm.RetryCommand.CanExecute(null));
        await vm.AskOnceAsync();
        release.Set();
        await first;

        Assert.Equal(1, asked);
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(42, "0:42")]
    [InlineData(65, "1:05")]
    [InlineData(3725, "62:05")]
    public void ElapsedTimeReadsTheSameInEveryLanguage(int seconds, string expected) =>
        Assert.Equal(expected, BlockedLaunchViewModel.FormatElapsed(TimeSpan.FromSeconds(seconds)));
}
