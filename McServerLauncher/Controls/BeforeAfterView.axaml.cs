using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using McServerLauncher.Localization;

namespace McServerLauncher.Controls;

/// <summary>
/// A before and an after of the same thing, with a bar the reader drags to uncover one or the other.
/// </summary>
/// <remarks>
/// The pictures stay where they are and only the cut of the "before" moves, so what is being compared
/// lines up exactly. The bar answers the pointer, and the arrow keys when the control has focus, so
/// it is not a mouse-only control.
/// </remarks>
public partial class BeforeAfterView : UserControl
{
    /// <summary>The picture on the left of the bar.</summary>
    public static readonly StyledProperty<IImage?> BeforeProperty =
        AvaloniaProperty.Register<BeforeAfterView, IImage?>(nameof(Before));

    /// <summary>The picture on the right of the bar.</summary>
    public static readonly StyledProperty<IImage?> AfterProperty =
        AvaloniaProperty.Register<BeforeAfterView, IImage?>(nameof(After));

    /// <summary>Where the bar is, from 0 (all "after") to 100 (all "before").</summary>
    public static readonly StyledProperty<double> PositionProperty =
        AvaloniaProperty.Register<BeforeAfterView, double>(nameof(Position), 50, defaultBindingMode: Avalonia.Data.BindingMode.TwoWay,
            coerce: (_, value) => Math.Clamp(value, 0, 100));

    private const double KeyStep = 5;

    public BeforeAfterView()
    {
        InitializeComponent();
        Height = 240;
        AutomationProperties.SetName(this, Localizer.Get("News_BeforeAfterHelp"));
    }

    public IImage? Before { get => GetValue(BeforeProperty); set => SetValue(BeforeProperty, value); }
    public IImage? After { get => GetValue(AfterProperty); set => SetValue(AfterProperty, value); }
    public double Position { get => GetValue(PositionProperty); set => SetValue(PositionProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BeforeProperty) BeforeImage.Source = Before;
        else if (change.Property == AfterProperty) AfterImage.Source = After;
        else if (change.Property == PositionProperty || change.Property == BoundsProperty) Place();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        e.Pointer.Capture(this);
        MoveTo(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (ReferenceEquals(e.Pointer.Captured, this)) MoveTo(e.GetPosition(this).X);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (ReferenceEquals(e.Pointer.Captured, this)) e.Pointer.Capture(null);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.Key)
        {
            case Key.Left: Position -= KeyStep; e.Handled = true; break;
            case Key.Right: Position += KeyStep; e.Handled = true; break;
            case Key.Home: Position = 0; e.Handled = true; break;
            case Key.End: Position = 100; e.Handled = true; break;
        }
    }

    private void MoveTo(double x)
    {
        if (Bounds.Width > 0) Position = x / Bounds.Width * 100;
    }

    /// <summary>Cuts the "before" at the bar and puts the bar and its knob there.</summary>
    private void Place()
    {
        var width = Bounds.Width;
        var cut = width * Position / 100;
        BeforeImage.Clip = new RectangleGeometry(new Rect(0, 0, cut, Bounds.Height));
        Bar.Margin = new Thickness(Math.Max(0, cut - 1), 0, 0, 0);
        Knob.Margin = new Thickness(Math.Max(0, cut - 15), 0, 0, 0);
    }
}
