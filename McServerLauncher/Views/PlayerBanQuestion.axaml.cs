using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace McServerLauncher.Views;

/// <summary>"Ban this player?", with room for the reason they will be given.</summary>
/// <remarks>Made when it is asked and gone when it is answered: a list has dozens of players, and one question.</remarks>
public partial class PlayerBanQuestion : UserControl
{
    /// <summary>Below this there is no room on one line for all of it, in any of the languages.</summary>
    private const double NarrowBelow = 600;

    /// <summary>Below this a card has no room for the longer way of asking about operator rights.</summary>
    private const double TightBelow = 280;

    /// <summary>Below this, where there is room underneath, one thing goes under another.</summary>
    private const double StackedBelow = 420;

    public PlayerBanQuestion() => InitializeComponent();

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Classes.Set("narrow", e.NewSize.Width < NarrowBelow);
        Classes.Set("tight", e.NewSize.Width < TightBelow);
        if (Classes.Contains("tall")) Classes.Set("card", e.NewSize.Width < StackedBelow);
    }

    /// <summary>The keyboard goes to the reason as the question opens, or to its answer where no reason is asked.</summary>
    /// <remarks>
    /// Queued, because the box is not laid out yet. The list and the profile over it can both be asking
    /// about the same player, and only the one on screen may take it.
    /// </remarks>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Dispatcher.UIThread.Post(() => { if (IsEffectivelyVisible) (Reason.IsVisible ? (Control)Reason : Confirm).Focus(); });
    }
}
