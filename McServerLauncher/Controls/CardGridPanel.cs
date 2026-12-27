using Avalonia;
using Avalonia.Controls;

namespace McServerLauncher.Controls;

/// <summary>
/// Cards in as many equal columns as fit, always filling the width: a wrapping panel leaves a ragged
/// gap at the end of each row, and a fixed number of columns is wrong for all windows but one.
/// </summary>
public sealed class CardGridPanel : Panel
{
    /// <summary>The narrowest a card may get before there is one column fewer.</summary>
    public static readonly StyledProperty<double> MinCardWidthProperty =
        AvaloniaProperty.Register<CardGridPanel, double>(nameof(MinCardWidth), 200);

    /// <summary>The gap between cards, both ways.</summary>
    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<CardGridPanel, double>(nameof(Spacing), 8);

    /// <summary>No more columns than this, for cards that are always the same few: they fill the row.</summary>
    public static readonly StyledProperty<int> MaxColumnsProperty =
        AvaloniaProperty.Register<CardGridPanel, int>(nameof(MaxColumns), int.MaxValue);

    static CardGridPanel() => AffectsMeasure<CardGridPanel>(MinCardWidthProperty, SpacingProperty, MaxColumnsProperty);

    public double MinCardWidth
    {
        get => GetValue(MinCardWidthProperty);
        set => SetValue(MinCardWidthProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public int MaxColumns
    {
        get => GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    /// <summary>How many columns fit in <paramref name="width"/>; one at least, however narrow.</summary>
    internal static int ColumnsIn(double width, double minCardWidth, double spacing) =>
        double.IsInfinity(width) ? 1 : Math.Max(1, (int)((width + spacing) / (minCardWidth + spacing)));

    /// <summary>A hidden card leaves no hole.</summary>
    private IEnumerable<Control> Shown => Children.Where(c => c.IsVisible);

    protected override Size MeasureOverride(Size availableSize)
    {
        var (columns, card) = Layout(availableSize.Width);
        foreach (var child in Children) child.Measure(new Size(card, double.PositiveInfinity));

        var rows = Shown.Chunk(columns).Select(row => row.Max(c => c.DesiredSize.Height)).ToList();
        return new Size(double.IsInfinity(availableSize.Width) ? card : availableSize.Width,
            rows.Sum() + Spacing * Math.Max(0, rows.Count - 1));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (columns, card) = Layout(finalSize.Width);
        var y = 0.0;
        foreach (var row in Shown.Chunk(columns))
        {
            var height = row.Max(c => c.DesiredSize.Height);
            for (var i = 0; i < row.Length; i++)
                row[i].Arrange(new Rect(i * (card + Spacing), y, card, height));
            y += height + Spacing;
        }
        return finalSize;
    }

    private (int Columns, double CardWidth) Layout(double width)
    {
        var columns = Math.Min(ColumnsIn(width, MinCardWidth, Spacing), MaxColumns);
        return (columns, double.IsInfinity(width) ? MinCardWidth
            : Math.Max(0, (width - Spacing * (columns - 1)) / columns));
    }
}
