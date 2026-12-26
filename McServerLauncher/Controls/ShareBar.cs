using Avalonia;
using Avalonia.Controls;

namespace McServerLauncher.Controls;

/// <summary>
/// Lays its children in a row over the whole width, each as wide as its share of the total.
/// </summary>
/// <remarks>The share is <see cref="AmountProperty"/>, set on each child. The smallest still gets two pixels.</remarks>
public sealed class ShareBar : Panel
{
    public static readonly AttachedProperty<double> AmountProperty =
        AvaloniaProperty.RegisterAttached<ShareBar, Control, double>("Amount");

    private const double Gap = 2, Least = 2;

    static ShareBar() => AffectsParentArrange<ShareBar>(AmountProperty);

    public static double GetAmount(Control child) => child.GetValue(AmountProperty);
    public static void SetAmount(Control child, double value) => child.SetValue(AmountProperty, value);

    /// <summary>How wide each one is.</summary>
    internal static double[] Widths(IReadOnlyList<double> amounts, double width)
    {
        var total = amounts.Sum();
        var room = width - (Gap + Least) * amounts.Count + Gap;
        return amounts.Select(a => total > 0 && room > 0 ? Least + a / total * room : 0).ToArray();
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var widths = Widths(Children.Select(GetAmount).ToList(), finalSize.Width);
        var x = 0.0;
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Arrange(new Rect(x, 0, widths[i], finalSize.Height));
            x += widths[i] + Gap;
        }
        return finalSize;
    }
}
