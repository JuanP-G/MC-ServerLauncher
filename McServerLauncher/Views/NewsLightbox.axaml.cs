using Avalonia.Controls;
using Avalonia.Input;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>A picture of an article, large, over the News section.</summary>
public partial class NewsLightbox : UserControl
{
    private IInputElement? _openedFrom;

    public NewsLightbox()
    {
        InitializeComponent();
        // Nothing until a picture is opened: otherwise it would inherit the screen's model and look for
        // the picture's names in it.
        DataContext = null;
        CloseButton.Click += (_, _) => Close();
        Shade.PointerPressed += (_, _) => Close();
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            Close();
            e.Handled = true;
        };
    }

    /// <summary>Shows <paramref name="media"/>; the focus goes back to <paramref name="from"/> on closing.</summary>
    public void Open(NewsMediaViewModel media, Control from)
    {
        // Where the keyboard was (the card's button), not the card itself, which takes no focus.
        _openedFrom = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() ?? from;
        DataContext = media;
        Animation.Frames = media.IsGif ? media.Frames : null;
        Compare.Before = media.IsCompare ? media.First : null;
        Compare.After = media.Second;
        IsVisible = true;
        // The first time there is nothing inside it until it is laid out, and what is not there takes no focus.
        UpdateLayout();
        CloseButton.Focus();
    }

    public void Close()
    {
        if (!IsVisible) return;
        IsVisible = false;
        Animation.Frames = null;
        DataContext = null;
        _openedFrom?.Focus();
        _openedFrom = null;
    }
}
