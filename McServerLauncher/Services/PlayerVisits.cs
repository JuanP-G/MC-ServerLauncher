namespace McServerLauncher.Services;

/// <summary>One stay of a player on the server, with what they did in it, oldest first.</summary>
/// <param name="FromUtc">When they joined, or the first thing known of it.</param>
/// <param name="ToUtc">When they left, or the last thing known of it.</param>
/// <param name="IsOpen">Whether they are still there.</param>
/// <param name="Events">What happened in between, the join and the leave included.</param>
public sealed record PlayerVisit(DateTime FromUtc, DateTime ToUtc, bool IsOpen, IReadOnlyList<StoredEvent> Events)
{
    public TimeSpan Length => ToUtc - FromUtc;
}

/// <summary>How long somebody played one day; null when the history does not reach that far.</summary>
public sealed record PlayedDay(DateOnly Day, TimeSpan? Played);

/// <summary>Puts a player's events back together into the visits they were part of.</summary>
/// <remarks>
/// The history keeps single events, and not always all of a visit's: the server may have stopped
/// without saying who left, and the oldest events are dropped. So a visit ends at the leave, or at the
/// last thing known before the next join. Nothing is made up to fill a gap: it comes out shorter.
/// </remarks>
public static class PlayerVisits
{
    /// <summary>The visits in some events, newest first.</summary>
    /// <param name="events">The events, in any order.</param>
    /// <param name="openSince">When the visit in progress began, if there is one.</param>
    /// <param name="nowUtc">The time, which is where a visit in progress has got to.</param>
    public static IReadOnlyList<PlayerVisit> From(IEnumerable<StoredEvent> events, DateTime? openSince,
        DateTime nowUtc)
    {
        var visits = new List<PlayerVisit>();
        var current = new List<StoredEvent>();

        void Close()
        {
            if (current.Count > 0)
                visits.Add(new PlayerVisit(current[0].At, current[^1].At, false, current.ToArray()));
            current.Clear();
        }

        foreach (var e in events.OrderBy(e => e.At))
        {
            if (e.Kind == PlayerEventKind.Join) Close();
            current.Add(e);
            if (e.Kind == PlayerEventKind.Leave) Close();
        }

        if (openSince is { } since && nowUtc >= since)
        {
            var from = current.Count > 0 && current[0].At < since ? current[0].At : since;
            visits.Add(new PlayerVisit(from, nowUtc, true, current.ToArray()));
        }
        else Close();

        visits.Reverse();
        return visits;
    }

    /// <summary>How long they played each day of the calendar in <paramref name="zone"/>.</summary>
    /// <remarks>A visit past midnight counts for each day what fell in it.</remarks>
    public static IReadOnlyDictionary<DateOnly, TimeSpan> PerDay(IEnumerable<PlayerVisit> visits, TimeZoneInfo zone)
    {
        var days = new Dictionary<DateOnly, TimeSpan>();
        foreach (var (start, length) in Hours(visits, zone))
        {
            var day = DateOnly.FromDateTime(start);
            days[day] = days.GetValueOrDefault(day) + length;
        }
        return days;
    }

    /// <summary>
    /// The last weeks day by day, from a Monday until today, to be drawn as a calendar.
    /// </summary>
    /// <param name="visits">The visits kept.</param>
    /// <param name="weeks">How many weeks, this one included.</param>
    /// <param name="nowUtc">The time.</param>
    /// <param name="zone">Whose days they are.</param>
    /// <remarks>
    /// Before the first event kept nothing is known: the history drops the oldest ones, so an empty day
    /// there does not mean that they did not play.
    /// </remarks>
    public static IReadOnlyList<PlayedDay> Calendar(IReadOnlyCollection<PlayerVisit> visits, int weeks,
        DateTime nowUtc, TimeZoneInfo zone)
    {
        if (visits.Count == 0) return [];

        DateOnly DayOf(DateTime utc) =>
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone));

        var perDay = PerDay(visits, zone);
        var known = DayOf(visits.Min(v => v.FromUtc));
        var today = DayOf(nowUtc);
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7) - 7 * (weeks - 1));
        return Enumerable.Range(0, today.DayNumber - monday.DayNumber + 1).Select(monday.AddDays)
            .Select(day => new PlayedDay(day, day < known ? null : perDay.GetValueOrDefault(day))).ToList();
    }

    /// <summary>
    /// The shortest stretch of the day that holds most of what they played (seven tenths), as the hour
    /// it starts and how many it lasts. Null when they have not played.
    /// </summary>
    public static (int From, int Hours)? UsualHours(IReadOnlyList<TimeSpan> perHour)
    {
        var total = perHour.Sum(h => h.TotalMinutes);
        if (total <= 0) return null;
        for (var length = 1; length <= perHour.Count; length++)
        {
            var best = Enumerable.Range(0, perHour.Count).Select(from => (From: from, Minutes:
                Enumerable.Range(from, length).Sum(h => perHour[h % perHour.Count].TotalMinutes))).MaxBy(w => w.Minutes);
            if (best.Minutes >= total * 0.7) return (best.From, length);
        }
        return null;
    }

    /// <summary>How long they played at each hour of the day, all days together: 24 of them.</summary>
    public static IReadOnlyList<TimeSpan> PerHour(IEnumerable<PlayerVisit> visits, TimeZoneInfo zone)
    {
        var hours = new TimeSpan[24];
        foreach (var (start, length) in Hours(visits, zone)) hours[start.Hour] += length;
        return hours;
    }

    /// <summary>Every visit cut at each hour of the clock on the wall.</summary>
    private static IEnumerable<(DateTime Start, TimeSpan Length)> Hours(IEnumerable<PlayerVisit> visits,
        TimeZoneInfo zone)
    {
        foreach (var visit in visits)
        {
            var at = visit.FromUtc;
            while (at < visit.ToUtc)
            {
                // Forward in UTC, so an hour the clocks repeat or skip is neither lost nor counted twice.
                var wall = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(at, DateTimeKind.Utc), zone);
                var next = at + (TimeSpan.FromHours(1) - TimeSpan.FromTicks(wall.TimeOfDay.Ticks % TimeSpan.TicksPerHour));
                if (next > visit.ToUtc) next = visit.ToUtc;
                yield return (wall, next - at);
                at = next;
            }
        }
    }
}
