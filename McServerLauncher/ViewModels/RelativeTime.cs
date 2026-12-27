using System.Globalization;
using McServerLauncher.Localization;

namespace McServerLauncher.ViewModels;

/// <summary>"Hace 3 h", and the other ways of saying how long ago something was.</summary>
public static class RelativeTime
{
    /// <summary>How long ago <paramref name="utc"/> was, in words; a date once it is weeks old.</summary>
    public static string Ago(DateTime utc, DateTime nowUtc)
    {
        var span = nowUtc - utc;
        if (span < TimeSpan.FromMinutes(1)) return Localizer.Get("Time_JustNow");
        if (span < TimeSpan.FromHours(1)) return Localizer.Format("Time_MinutesAgoFmt",
            (int)span.TotalMinutes);
        if (span < TimeSpan.FromDays(1)) return Localizer.Format("Time_HoursAgoFmt",
            (int)span.TotalHours);
        if (span < TimeSpan.FromDays(2)) return Localizer.Get("Time_OneDayAgo");
        if (span < TimeSpan.FromDays(30)) return Localizer.Format("Time_DaysAgoFmt",
            (int)span.TotalDays);
        return utc.ToLocalTime().ToString("d", CultureInfo.CurrentUICulture);
    }

    /// <summary>The day it was: "today", "yesterday", or its date, with the year only when it is another one.</summary>
    public static string Day(DateTime utc, DateTime nowUtc)
    {
        var day = utc.ToLocalTime().Date;
        var today = nowUtc.ToLocalTime().Date;
        if (day == today) return Localizer.Get("Time_Today");
        if (day == today.AddDays(-1)) return Localizer.Get("Time_Yesterday");
        return day.ToString(day.Year == today.Year ? "M" : "d", CultureInfo.CurrentUICulture);
    }

    /// <summary>A date and time in the user's own format.</summary>
    public static string Exact(DateTime utc) => utc.ToLocalTime().ToString("g", CultureInfo.CurrentUICulture);

    /// <summary>A length of time played: "12 h 5 min", or "5 min".</summary>
    public static string Duration(TimeSpan span)
    {
        var hours = (long)span.TotalHours;
        return hours > 0
            ? Localizer.Format("Time_HoursMinutesFmt", hours, span.Minutes)
            : Localizer.Format("Time_MinutesFmt", span.Minutes);
    }
}
