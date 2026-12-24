using Avalonia;
using Avalonia.Controls;

namespace McServerLauncher.Controls;

/// <summary>
/// A bar of three children: one at the left, one at the right, and one between them, against the right
/// one. When the three do not fit side by side, the middle one gets a row of its own above the others.
/// </summary>
/// <remarks>
/// It goes by what the children measure and not by a fixed width: the texts change with the language.
/// </remarks>
public class ButtonBar : Panel
{
    public static readonly StyledProperty<double> RowSpacingProperty =
        AvaloniaProperty.Register<ButtonBar, double>(nameof(RowSpacing));

    static ButtonBar() => AffectsMeasure<ButtonBar>(RowSpacingProperty);

    /// <summary>The gap between the two rows, when there are two.</summary>
    public double RowSpacing
    {
        get => GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(Size.Infinity);
        var (left, middle, right) = Sizes();

        if (Fits(availableSize.Width))
            return new Size(left.Width + middle.Width + right.Width,
                Math.Max(left.Height, Math.Max(middle.Height, right.Height)));

        // In a row of its own it may still have to wrap or be cut: it is told how much there is.
        Children[1].Measure(availableSize.WithHeight(double.PositiveInfinity));
        middle = Children[1].DesiredSize;
        return new Size(Math.Max(middle.Width, left.Width + right.Width),
            middle.Height + RowSpacing + Math.Max(left.Height, right.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (left, middle, right) = Sizes();
        var oneRow = Fits(finalSize.Width);
        var top = oneRow ? 0 : middle.Height + RowSpacing;
        var height = Math.Max(0, finalSize.Height - top);

        Children[0].Arrange(new Rect(0, top, left.Width, height));
        Children[2].Arrange(new Rect(Math.Max(0, finalSize.Width - right.Width), top, right.Width, height));
        Children[1].Arrange(new Rect(
            Math.Max(0, finalSize.Width - middle.Width - (oneRow ? right.Width : 0)), 0,
            Math.Min(middle.Width, finalSize.Width), oneRow ? height : middle.Height));
        return finalSize;
    }

    private bool Fits(double width)
    {
        var (left, middle, right) = Sizes();
        // A hidden middle measures nothing, and has no row to be given.
        return middle.Width <= 0 || left.Width + middle.Width + right.Width <= width;
    }

    private (Size Left, Size Middle, Size Right) Sizes() =>
        (Children[0].DesiredSize, Children[1].DesiredSize, Children[2].DesiredSize);
}
