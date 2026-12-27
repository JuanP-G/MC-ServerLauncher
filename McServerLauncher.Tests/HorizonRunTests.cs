using System.Diagnostics;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// Horizon's programs are waited for until they end, not until everything they started does.
/// </summary>
/// <remarks>
/// A stream ends when the last process that has it open closes it. A child left behind by a program that
/// had already ended held the settings page, or the preparation of a server, for as long as it lived.
/// </remarks>
public class HorizonRunTests
{
    private static readonly TimeSpan TooLong = TimeSpan.FromSeconds(20);

    private static (string File, string[] Args) Shell(string windows, string unix) =>
        OperatingSystem.IsWindows()
            ? ("cmd.exe", new[] { "/c", windows })
            : ("/bin/sh", new[] { "-c", unix });

    /// <summary>Says something and ends at once; what it started keeps standard error open for longer.</summary>
    private static (string File, string[] Args) LeavesAChild(int seconds = 30) =>
        Shell($"echo hola& start /b ping -n {seconds} 127.0.0.1 >nul", $"echo hola; sleep {seconds} &");

    [Fact]
    public void AChildLeftBehindDoesNotHoldTheSettings()
    {
        var (file, args) = LeavesAChild();
        var clock = Stopwatch.StartNew();

        var answer = HorizonConfig.Run(file, args, TimeSpan.FromSeconds(5));

        Assert.True(clock.Elapsed < TooLong, $"took {clock.Elapsed}");
        Assert.Equal((0, "hola"), answer);
    }

    [Fact]
    public void ARefusalIsKeptWhenAChildIsLeftBehind()
    {
        var (file, args) = Shell("echo no vale>&2& start /b ping -n 30 127.0.0.1 >nul& exit 3",
            "echo no vale >&2; sleep 30 & exit 3");
        var clock = Stopwatch.StartNew();

        var answer = HorizonConfig.Run(file, args, TimeSpan.FromSeconds(5));

        Assert.True(clock.Elapsed < TooLong, $"took {clock.Elapsed}");
        Assert.Equal((3, "no vale"), answer);
    }

    [Fact]
    public void OneThatHangsAndOneThatCannotStartAreToldApart()
    {
        var (file, args) = Shell("ping -n 30 127.0.0.1 >nul", "sleep 30");
        var late = Localizer.Get("Msg_HorizonConfigTimeout");

        var hung = Assert.Throws<UserFacingException>(() =>
            HorizonConfig.Run(file, args, TimeSpan.FromSeconds(1)));
        var missing = Assert.Throws<UserFacingException>(() =>
            HorizonConfig.Run("no-such-command-mcsl", [], TimeSpan.FromSeconds(1)));

        Assert.Contains(late, hung.Message);
        Assert.DoesNotContain(late, missing.Message);
    }

    /// <remarks>
    /// Its lines come through the thread pool, which a full run keeps busy: hence the longer times.
    /// </remarks>
    [Fact]
    public async Task AChildLeftBehindDoesNotHoldThePreparation()
    {
        var (file, args) = LeavesAChild(seconds: 45);
        var lines = new List<string>();
        var clock = Stopwatch.StartNew();

        var code = await HorizonSetup.RunAsync(file, args, null, lines.Add, TimeSpan.FromSeconds(12),
            CancellationToken.None);

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(32), $"took {clock.Elapsed}");
        Assert.Equal(0, code);
        Assert.Equal(["hola"], lines);
    }

    /// <summary>The wait for late output is not a deadline for the program: preparing takes minutes.</summary>
    [Fact]
    public async Task AProgramThatTakesLongerThanTheLateOutputIsLeftToFinish()
    {
        var (file, args) = Shell("ping -n 4 127.0.0.1 >nul& exit 7", "sleep 3; exit 7");

        var code = await HorizonSetup.RunAsync(file, args, null, null, TimeSpan.FromSeconds(1),
            CancellationToken.None);

        Assert.Equal(7, code);   // its own, which one stopped halfway would not give
    }

    [Fact]
    public async Task CancellingStillStopsTheProgram()
    {
        var (file, args) = Shell("ping -n 30 127.0.0.1 >nul", "sleep 30");
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var clock = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            HorizonSetup.RunAsync(file, args, null, null, cancel.Token));

        Assert.True(clock.Elapsed < TooLong, $"took {clock.Elapsed}");
    }
}
