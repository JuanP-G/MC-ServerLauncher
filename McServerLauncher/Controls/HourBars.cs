using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace McServerLauncher.Controls;

/// <summary>The hours of the day as 24 bars, as tall as the time played at each one; the tallest stands out.</summary>
public sealed class HourBars : Control
{
    public static readonly StyledProperty<IReadOnlyList<TimeSpan>?> HoursProperty =
        AvaloniaProperty.Register<HourBars, IReadOnlyList<TimeSpan>?>(nameof(Hours));

    static HourBars() => AffectsRender<HourBars>(HoursProperty);

    /// <summary>The time played at each hour, from midnight.</summary>
    public IReadOnlyList<TimeSpan>? Hours
    {
        get => GetValue(HoursProperty);
        set => SetValue(HoursProperty, value);
    }

    private static readonly IBrush Bar = new SolidColorBrush(Color.Parse("#2B629F"));
    private static readonly IBrush Top = new SolidColorBrush(Color.Parse("#8CC2FF"));
    private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#A8A8A8"));

    private const double Names = 20;

    public override void Render(DrawingContext context)
    {
        if (Hours is not { Count: 24 } hours || Bounds.Height <= Names) return;

        var most = hours.Max();
        var step = Bounds.Width / 24;
        var room = Bounds.Height - Names;
        for (var i = 0; i < 24; i++)
        {
            // An hour never played is a line on the ground, so that the axis can be read.
            var height = most > TimeSpan.Zero ? Math.Max(1.5, hours[i] / most * room) : 1.5;
            context.DrawRectangle(most > TimeSpan.Zero && hours[i] == most ? Top : Bar, null,
                new Rect(i * step + step * 0.1, room - height, step * 0.8, height), 2, 2);
            if (i % 3 != 0) continue;

            var name = new FormattedText(i.ToString(CultureInfo.CurrentUICulture), CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, Typeface.Default, 11, Ink);
            context.DrawText(name, new Point(i * step + (step - name.Width) / 2, room + 4));
        }
    }
}
