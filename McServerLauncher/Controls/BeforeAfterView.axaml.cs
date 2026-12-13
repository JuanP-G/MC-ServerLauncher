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
        BeforeButton.Click += (_, _) => Position = 100;
        CompareButton.Click += (_, _) => Position = 50;
        AfterButton.Click += (_, _) => Position = 0;
        Stage.PointerPressed += OnStagePressed;
        Stage.PointerMoved += OnStageMoved;
        Stage.PointerReleased += OnStageReleased;
        Stage.KeyDown += OnStageKeyDown;
        Stage.SizeChanged += (_, _) => Place();
        AutomationProperties.SetName(Stage, Localizer.Get("News_BeforeAfterHelp"));
    }

    public IImage? Before { get => GetValue(BeforeProperty); set => SetValue(BeforeProperty, value); }
    public IImage? After { get => GetValue(AfterProperty); set => SetValue(AfterProperty, value); }
    public double Position { get => GetValue(PositionProperty); set => SetValue(PositionProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BeforeProperty) BeforeImage.Source = Before;
        else if (change.Property == AfterProperty) AfterImage.Source = After;
        else if (change.Property == PositionProperty) Place();
    }

    private void OnStagePressed(object? sender, PointerPressedEventArgs e)
    {
        Stage.Focus();
        e.Pointer.Capture(Stage);
        MoveTo(e.GetPosition(Stage).X);
        e.Handled = true;
    }

    private void OnStageMoved(object? sender, PointerEventArgs e)
    {
        if (ReferenceEquals(e.Pointer.Captured, Stage)) MoveTo(e.GetPosition(Stage).X);
    }

    private void OnStageReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (ReferenceEquals(e.Pointer.Captured, Stage)) e.Pointer.Capture(null);
    }

    private void OnStageKeyDown(object? sender, KeyEventArgs e)
    {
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
        if (Stage.Bounds.Width > 0) Position = x / Stage.Bounds.Width * 100;
    }

    /// <summary>Cuts the "before" at the bar and puts the bar and its knob there.</summary>
    private void Place()
    {
        var width = Stage.Bounds.Width;
        var cut = width * Position / 100;
        BeforeImage.Clip = new RectangleGeometry(new Rect(0, 0, cut, Stage.Bounds.Height));
        // The bar and its handle stay whole inside the picture at both ends, so "all before" and
        // "all after" look the same, each against its own edge.
        Bar.Margin = new Thickness(Math.Clamp(cut - 1, 0, Math.Max(0, width - Bar.Width)), 0, 0, 0);
        Knob.Margin = new Thickness(Math.Clamp(cut - Knob.Width / 2, 0, Math.Max(0, width - Knob.Width)), 0, 0, 0);

        // The selector says where the bar is: all "before", all "after", or somewhere between.
        Mark(BeforeButton, Position >= 99.5);
        Mark(AfterButton, Position <= 0.5);
        Mark(CompareButton, Position is > 0.5 and < 99.5);
    }

    private static void Mark(Button button, bool on)
    {
        if (on) { if (!button.Classes.Contains("on")) button.Classes.Add("on"); }
        else button.Classes.Remove("on");
    }
}
