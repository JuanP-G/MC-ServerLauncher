using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;

namespace McServerLauncher.Controls;

/// <summary>
/// The strip a <c>NoticeViewModel</c> is shown in: a warning mark, a title over the text, and either
/// an "x" or the two answers to a question.
/// </summary>
public partial class NoticeStrip : UserControl
{
    /// <summary>The line above the text. Left unset, it is the data context's <c>Title</c>.</summary>
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<NoticeStrip, string?>(nameof(Title));

    public NoticeStrip()
    {
        InitializeComponent();
        Heading.Bind(TextBlock.TextProperty, new Binding(nameof(Title)) { Source = this });
        Bind(TitleProperty, new Binding(nameof(Title)) { Priority = BindingPriority.Style });
    }

    /// <summary>Puts the keyboard on "no".</summary>
    public void FocusNo() => NoButton.Focus();

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }
}
