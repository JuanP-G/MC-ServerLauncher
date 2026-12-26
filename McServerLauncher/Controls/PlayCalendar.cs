using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.Controls;

/// <summary>
/// The last weeks as a calendar: a square a day, a column a week, lighter the more it was played.
/// </summary>
/// <remarks>
/// A day the history does not reach is an outline and not a dark square, since nothing says that they
/// did not play it. The day and its time are told under the pointer.
/// </remarks>
public sealed class PlayCalendar : Control
{
    public static readonly StyledProperty<IReadOnlyList<PlayedDay>?> DaysProperty =
        AvaloniaProperty.Register<PlayCalendar, IReadOnlyList<PlayedDay>?>(nameof(Days));

    static PlayCalendar() => AffectsMeasure<PlayCalendar>(DaysProperty);

    /// <summary>The days, the first one a Monday.</summary>
    public IReadOnlyList<PlayedDay>? Days
    {
        get => GetValue(DaysProperty);
        set => SetValue(DaysProperty, value);
    }

    /// <summary>From a day without playing to one of more than four hours.</summary>
    public static IReadOnlyList<IBrush> Legend { get; } =
        new[] { "#262626", "#1F3B5C", "#2B629F", "#4189D8", "#8CC2FF" }.Select(c => (IBrush)new SolidColorBrush(Color.Parse(c))).ToArray();
    private static readonly IPen Unknown = new Pen(new SolidColorBrush(Color.Parse("#454545")));
    private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#A8A8A8"));

    private const double Names = 36, Months = 18, MaxStep = 30;

    internal static int LevelOf(TimeSpan played) => played.TotalMinutes switch
    {
        < 1 => 0,
        < 30 => 1,
        < 120 => 2,
        < 240 => 3,
        _ => 4
    };

    private int Weeks => Math.Max(1, ((Days?.Count ?? 0) + 6) / 7);

    private double Step(double width) => Math.Clamp((width - Names) / Weeks, 6, MaxStep);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? Names + Weeks * MaxStep : availableSize.Width;
        return Days is { Count: > 0 } ? new Size(width, Months + 7 * Step(width)) : default;
    }

    public override void Render(DrawingContext context)
    {
        if (Days is not { Count: > 0 } days) return;
        // Something to be under the pointer between the squares too.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));

        var step = Step(Bounds.Width);
        var side = Math.Round(step * 0.8);
        var culture = CultureInfo.CurrentUICulture;
        for (var i = 0; i < 7; i += 2)
            context.DrawText(Text(days[i].Day.ToString("ddd", culture)),
                new Point(0, Months + i * step + side / 2 - 8));

        var lastName = -1.0;
        for (var i = 0; i < days.Count; i++)
        {
            var x = Names + i / 7 * step;
            var square = new Rect(x, Months + i % 7 * step, side, side);
            if (days[i].Played is { } played)
                context.DrawRectangle(Legend[LevelOf(played)], null, square, 3, 3);
            else
                context.DrawRectangle(null, Unknown, square.Deflate(0.5), 3, 3);

            // A month is named over the week it starts in, unless the last name is still there.
            if (days[i].Day.Day > 7 && i > 0 || i % 7 != 0 || x < lastName) continue;
            var name = Text(days[i].Day.ToString("MMM", culture));
            if (x + name.Width > Bounds.Width) continue;
            context.DrawText(name, new Point(x, 0));
            lastName = x + name.Width + 6;
        }
    }

    private static FormattedText Text(string text) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        Typeface.Default, 11, Ink);

    /// <summary>The day under a point, or null between them.</summary>
    internal PlayedDay? DayAt(Point at)
    {
        if (Days is not { } days || at.X < Names || at.Y < Months) return null;
        var step = Step(Bounds.Width);
        var row = (int)((at.Y - Months) / step);
        var index = (int)((at.X - Names) / step) * 7 + row;
        return row < 7 && index < days.Count ? days[index] : null;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var day = DayAt(e.GetPosition(this));
        ToolTip.SetTip(this, day is null ? null : Localizer.Format("PlayerDetails_DayTipFmt",
            day.Day.ToString("D", CultureInfo.CurrentUICulture), day.Played switch
            {
                null => Localizer.Get("PlayerDetails_DayUnknown"),
                { TotalMinutes: < 1 } => Localizer.Get("PlayerDetails_DayNone"),
                { TotalHours: >= 1 } p => Localizer.Format("Time_HoursMinutesFmt", (int)p.TotalHours, p.Minutes),
                { } p => Localizer.Format("Time_MinutesFmt", p.Minutes)
            }));
    }
}
