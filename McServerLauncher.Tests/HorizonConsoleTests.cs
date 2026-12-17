using McServerLauncher.Models;
using McServerLauncher.Services;
using Xunit;

namespace McServerLauncher.Tests;

/// <summary>Which of Horizon's standard error lines stay out of the red.</summary>
public class HorizonConsoleTests
{
    // Copied from a real start of nightly-2026-12-06.
    [Theory]
    [InlineData("[horizon] force-stop-v1")]
    [InlineData("Horizon Nightly 2026-12-06 · 11cd443")]
    [InlineData("Horizon: ignoring minecraft:ambient_entity_effect: no such vanilla particle in this version")]
    [InlineData("load core tables: 1.25s")]
    [InlineData("load items: 10.84s")]
    [InlineData("Horizon: resources loaded in 24.2s; 35723 block states, 1658 items, 67 biomes; 11 worker threads")]
    [InlineData(@"Horizon: control socket C:\Servers\horizon\.horizon\engine.json")]
    [InlineData("Horizon: worldgen data loaded in 689.3301ms")]
    [InlineData("Horizon: live features ready in 749.7355ms")]
    [InlineData("[lan] listening on IPv6 and IPv4, port 25565")]
    public void AStartNoticeIsNotAnError(string line) => Assert.True(HorizonConsole.IsNotice(line));

    // The answer a real server gave to "tick query".
    [Fact]
    public void TheSpeedIsReadFromTickQuery()
    {
        var probe = new PerformanceProbe(PerformanceProbe.Candidates(ServerType.Horizon, "26.3", sparkInstalled: false));
        var now = DateTime.UtcNow;
        Assert.Equal("tick query", probe.Ask(now));

        string[] answer =
        [
            "[17:12:36] [Server thread/INFO]: System chat: The game is running normally",
            "[17:12:36] [Server thread/INFO]: System chat: Target tick rate: 20.0 per second.",
            "Average time per tick: 2.6ms (Target: 50.0ms)",
            "[17:12:36] [Server thread/INFO]: System chat: Percentiles: P50: 2.5ms P95: 3.3ms P99: 3.6ms. Sample: 100"
        ];
        var readings = new List<TickReading>();
        foreach (var line in answer)
        {
            Assert.True(probe.TryConsume(line, now, out var reading), line);
            if (reading is not null) readings.Add(reading);
        }

        var speed = Assert.Single(readings);
        Assert.Equal(2.6, speed.Mspt);
    }

    [Fact]
    public void NoSettingsChangeIsOfferedForASlowServer()
    {
        var status = new PerformanceStatus(PerformanceLevel.Saturated, PerformanceCause.Ticks, 10, 90, 0);
        var inputs = new AdviceInputs(ServerType.Horizon, 12, 16, 4096, 16384, 8192,
            CanMeasure: true, SparkAvailable: false);

        Assert.Empty(PerformanceAdvice.For(status, inputs));
    }

    [Theory]
    [InlineData("thread 'main' panicked at src/main.rs:10:5:")]
    [InlineData("error: failed to bind 0.0.0.0:25565")]
    [InlineData("Horizon: could not read the world")]
    [InlineData("load core tables: no such file")]
    [InlineData("[lan] could not announce the server")]
    [InlineData("something a newer build says")]
    public void AnythingElseStaysAnError(string line) => Assert.False(HorizonConsole.IsNotice(line));
}
