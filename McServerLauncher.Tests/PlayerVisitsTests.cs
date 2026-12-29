using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>Putting a player's events back together into visits, days and hours.</summary>
public class PlayerVisitsTests
{
    private static DateTime At(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0, DateTimeKind.Utc);

    private static StoredEvent E(DateTime at, PlayerEventKind kind, string? text = null) => new(at, kind, text);

    [Fact]
    public void AVisitGoesFromTheJoinToTheLeave()
    {
        var visits = PlayerVisits.From(
        [
            E(At(2, 20), PlayerEventKind.Leave), E(At(2, 18), PlayerEventKind.Join), E(At(2, 19), PlayerEventKind.Chat, "hi"),
            E(At(1, 10), PlayerEventKind.Join), E(At(1, 11), PlayerEventKind.Leave)
        ], openSince: null, At(3, 0));

        Assert.Equal([At(2, 18), At(1, 10)], visits.Select(v => v.FromUtc));
        Assert.Equal(TimeSpan.FromHours(2), visits[0].Length);
        Assert.Equal(3, visits[0].Events.Count);
    }

    [Fact]
    public void WithoutALeaveItEndsAtTheLastThingKnown()
    {
        // The server crashed at some point after 18:40; nobody knows when.
        var visits = PlayerVisits.From(
        [
            E(At(1, 18), PlayerEventKind.Join), E(At(1, 18, 40), PlayerEventKind.Death, "x"),
            E(At(2, 9), PlayerEventKind.Join), E(At(2, 10), PlayerEventKind.Leave)
        ], openSince: null, At(3, 0));

        Assert.Equal(TimeSpan.FromMinutes(40), visits[1].Length);
        Assert.All(visits, v => Assert.False(v.IsOpen));
    }

    [Fact]
    public void TheOneInProgressReachesNow()
    {
        var visits = PlayerVisits.From([E(At(1, 18), PlayerEventKind.Join)], openSince: At(1, 18), At(1, 18, 42));

        var visit = Assert.Single(visits);
        Assert.True(visit.IsOpen);
        Assert.Equal(TimeSpan.FromMinutes(42), visit.Length);
    }

    [Fact]
    public void AVisitPastMidnightIsSharedByTheTwoDaysOfWhereTheReaderIs()
    {
        // 22:30 to 01:15 in Madrid, which is one hour ahead in winter.
        var madrid = TimeZoneInfo.CreateCustomTimeZone("t", TimeSpan.FromHours(1), "t", "t");
        var visits = PlayerVisits.From(
            [E(At(1, 21, 30), PlayerEventKind.Join), E(At(2, 0, 15), PlayerEventKind.Leave)], null, At(3, 0));

        var days = PlayerVisits.PerDay(visits, madrid);
        Assert.Equal(TimeSpan.FromMinutes(90), days[new DateOnly(2026, 12, 1)]);
        Assert.Equal(TimeSpan.FromMinutes(75), days[new DateOnly(2026, 12, 2)]);

        var hours = PlayerVisits.PerHour(visits, madrid);
        Assert.Equal([30, 60, 60, 15], new[] { 22, 23, 0, 1 }.Select(h => (int)hours[h].TotalMinutes));
        Assert.Equal(visits[0].Length, hours.Aggregate(TimeSpan.Zero, (a, b) => a + b));
    }

    [Fact]
    public void TheHourTheClocksRepeatIsNotLost()
    {
        var spain = TimeZoneInfo.FindSystemTimeZoneById("Europe/Madrid");
        // 25 October 2026: at 03:00 it is 02:00 again. Four hours by any watch.
        var from = new DateTime(2026, 10, 24, 23, 0, 0, DateTimeKind.Utc);
        var visits = PlayerVisits.From([E(from, PlayerEventKind.Join), E(from.AddHours(4), PlayerEventKind.Leave)], null, At(1, 0));

        Assert.Equal(TimeSpan.FromHours(4), PlayerVisits.PerDay(visits, spain)[new DateOnly(2026, 10, 25)]);
        Assert.Equal(TimeSpan.FromHours(2), PlayerVisits.PerHour(visits, spain)[2]);
    }

    [Fact]
    public void BeforeTheOldestEventNothingIsKnown()
    {
        // Friday 25 December 2026; the oldest visit kept is of Tuesday 15.
        var visits = PlayerVisits.From([E(At(15, 10), PlayerEventKind.Join), E(At(15, 12), PlayerEventKind.Leave)], null, At(25, 9));

        var days = PlayerVisits.Calendar(visits, weeks: 3, At(25, 9), TimeZoneInfo.Utc);

        Assert.Equal((new DateOnly(2026, 12, 7), DayOfWeek.Monday), (days[0].Day, days[0].Day.DayOfWeek));
        Assert.Equal(new DateOnly(2026, 12, 25), days[^1].Day);
        Assert.All(days.Take(8), d => Assert.Null(d.Played));
        Assert.Equal(TimeSpan.FromHours(2), days[8].Played);
        Assert.All(days.Skip(9), d => Assert.Equal(TimeSpan.Zero, d.Played));
        Assert.Empty(PlayerVisits.Calendar([], 3, At(25, 9), TimeZoneInfo.Utc));
    }

    [Fact]
    public void TheUsualHoursCanGoPastMidnight()
    {
        var hours = new TimeSpan[24];
        hours[22] = hours[23] = hours[0] = hours[1] = TimeSpan.FromHours(2);
        hours[12] = TimeSpan.FromHours(1);

        Assert.Equal((22, 4), PlayerVisits.UsualHours(hours));
        Assert.Null(PlayerVisits.UsualHours(new TimeSpan[24]));
    }
}
