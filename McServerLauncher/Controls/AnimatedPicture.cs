using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using McServerLauncher.Imaging;
using McServerLauncher.Services;

namespace McServerLauncher.Controls;

/// <summary>An image that plays the frames of an animation while it is on screen and stops when it is not.</summary>
public sealed class AnimatedPicture : Image
{
    public static readonly StyledProperty<IReadOnlyList<GifFrame>?> FramesProperty =
        AvaloniaProperty.Register<AnimatedPicture, IReadOnlyList<GifFrame>?>(nameof(Frames));

    private readonly DispatcherTimer _timer = new();
    private int _index;

    public AnimatedPicture()
    {
        _timer.Tick += (_, _) => Next();
    }

    public IReadOnlyList<GifFrame>? Frames { get => GetValue(FramesProperty); set => SetValue(FramesProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FramesProperty) Restart();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Restart();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    private void Restart()
    {
        _timer.Stop();
        _index = 0;
        if (Frames is not { Count: > 0 } frames) { Source = null; return; }

        Source = frames[0].Image;
        if (frames.Count > 1 && TopLevel.GetTopLevel(this) is not null)
        {
            _timer.Interval = frames[0].Duration;
            _timer.Start();
        }
    }

    private void Next()
    {
        if (Frames is not { Count: > 1 } frames) { _timer.Stop(); return; }
        _index = (_index + 1) % frames.Count;
        Source = frames[_index].Image;
        _timer.Interval = frames[_index].Duration;
    }
}
