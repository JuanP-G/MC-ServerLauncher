using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;

namespace McServerLauncher.Controls;

/// <summary>An item of a <see cref="GalleryPanel"/>: its picture's size, and whether it asks for a row.</summary>
public interface IGalleryItem
{
    bool FullRow { get; }

    /// <summary>The size the picture was made at; empty when there is none.</summary>
    Size PictureSize { get; }
}

/// <summary>
/// The pictures of an article: two to a row when there is room, one under another when there is not.
/// The two of a row are drawn at the same height, so a wide one gets more of the width than a tall
/// one, and neither is drawn larger than it was made.
/// </summary>
public sealed class GalleryPanel : Panel
{
    /// <summary>A pair that would leave one of its cards narrower than this is stacked instead.</summary>
    internal const double MinCardWidth = 280;
    internal const double MaxPictureHeight = 420;
    internal const double Spacing = 12;

    /// <summary>What a card adds around its picture: its edge, on both sides.</summary>
    private const double Frame = 2;

    protected override Size MeasureOverride(Size availableSize)
    {
        var height = 0.0;
        var width = 0.0;
        foreach (var row in Rows(availableSize.Width))
        {
            for (var i = 0; i < row.Children.Length; i++)
                row.Children[i].Measure(new Size(row.Widths[i], double.PositiveInfinity));
            height += row.Children.Max(c => c.DesiredSize.Height) + (height > 0 ? Spacing : 0);
            width = Math.Max(width, row.Children.Sum(c => c.DesiredSize.Width) + Spacing * (row.Children.Length - 1));
        }
        return new Size(double.IsInfinity(availableSize.Width) ? width : availableSize.Width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var y = 0.0;
        foreach (var row in Rows(finalSize.Width))
        {
            var height = row.Children.Max(c => c.DesiredSize.Height);
            var x = 0.0;
            for (var i = 0; i < row.Children.Length; i++)
            {
                row.Children[i].Arrange(new Rect(x, y, row.Widths[i], height));
                x += row.Widths[i] + Spacing;
            }
            y += height + Spacing;
        }
        return finalSize;
    }

    // In the app a child is the presenter an ItemsControl made, which has its item as content before
    // it has it as data context: the first pass must not take a comparison for a small picture.
    private static IGalleryItem? ItemOf(Control child) =>
        ((child as ContentPresenter)?.Content ?? child.DataContext) as IGalleryItem;

    private IEnumerable<(Control[] Children, double[] Widths)> Rows(double width)
    {
        var children = Children.Where(c => c.IsVisible).ToArray();
        for (var i = 0; i < children.Length; i++)
        {
            if (i + 1 < children.Length && Pair(width, ItemOf(children[i]), ItemOf(children[i + 1])) is { } widths)
            {
                yield return ([children[i], children[i + 1]], widths);
                i++;
            }
            else yield return ([children[i]], [width]);
        }
    }

    /// <summary>The widths of two cards side by side, or null if they should not be.</summary>
    private static double[]? Pair(double width, IGalleryItem? first, IGalleryItem? second)
    {
        if (double.IsInfinity(width) || first is null || second is null || first.FullRow || second.FullRow)
            return null;
        var (a, b) = (first.PictureSize, second.PictureSize);
        if (a.Width <= 0 || a.Height <= 0 || b.Width <= 0 || b.Height <= 0) return null;

        var (ratioA, ratioB) = (a.Width / a.Height, b.Width / b.Height);
        var height = Math.Min(Math.Min(MaxPictureHeight, Math.Min(a.Height, b.Height)),
            (width - Spacing - 2 * Frame) / (ratioA + ratioB));
        double[] widths = [height * ratioA + Frame, height * ratioB + Frame];
        return widths.Min() >= MinCardWidth ? widths : null;
    }
}

/// <summary>
/// A text and a picture, in that order as children: beside each other when there is room, the text
/// over the picture when there is not.
/// </summary>
public sealed class SidePanel : Panel
{
    internal const double Breakpoint = 640;
    internal const double Spacing = 20;

    public static readonly StyledProperty<bool> PictureLeftProperty =
        AvaloniaProperty.Register<SidePanel, bool>(nameof(PictureLeft));

    static SidePanel() => AffectsArrange<SidePanel>(PictureLeftProperty);

    /// <summary>Whether the picture goes on the left when they are side by side.</summary>
    public bool PictureLeft { get => GetValue(PictureLeftProperty); set => SetValue(PictureLeftProperty, value); }

    private static bool Beside(double width) => !double.IsInfinity(width) && width >= Breakpoint;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count != 2) return base.MeasureOverride(availableSize);
        var beside = Beside(availableSize.Width);
        var each = new Size(beside ? (availableSize.Width - Spacing) / 2 : availableSize.Width, double.PositiveInfinity);
        foreach (var child in Children) child.Measure(each);

        var (text, picture) = (Children[0].DesiredSize, Children[1].DesiredSize);
        var height = beside ? Math.Max(text.Height, picture.Height) : text.Height + Spacing / 2 + picture.Height;
        var width = double.IsInfinity(availableSize.Width) ? Math.Max(text.Width, picture.Width) : availableSize.Width;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count != 2) return base.ArrangeOverride(finalSize);
        var (text, picture) = (Children[0], Children[1]);

        if (!Beside(finalSize.Width))
        {
            text.Arrange(new Rect(0, 0, finalSize.Width, text.DesiredSize.Height));
            picture.Arrange(new Rect(0, text.DesiredSize.Height + Spacing / 2, finalSize.Width, picture.DesiredSize.Height));
            return finalSize;
        }

        var half = (finalSize.Width - Spacing) / 2;
        var right = half + Spacing;
        // Both start at the top, so the text reads from the same line as the picture.
        text.Arrange(new Rect(PictureLeft ? right : 0, 0, half, text.DesiredSize.Height));
        picture.Arrange(new Rect(PictureLeft ? 0 : right, 0, half, picture.DesiredSize.Height));
        return finalSize;
    }
}
