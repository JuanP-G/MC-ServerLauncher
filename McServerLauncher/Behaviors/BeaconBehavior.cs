using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace McServerLauncher.Behaviors;

/// <summary>
/// Every so often, gives a control a short "I'm here" animation: the styles for it are
/// <c>.beacon-a</c> / <c>.beacon-b</c> in <c>Styles/Motion.axaml</c>, and this only decides when.
/// </summary>
/// <remarks>
/// <para>
/// A timer that starts a two-second animation, rather than one long animation that sits still for
/// most of its length. The long one was tried first and does not hold up: Avalonia only advances an
/// animation while the clock is being driven, and with nothing else on screen moving, a 25-second
/// timeline spent 23 seconds frozen on its first frame and never reached the part that moves.
/// </para>
/// <para>
/// It keeps quiet while the pointer is on it (it has been found) and while the control carries the
/// class <c>quiet</c> (what it points to is already open). Either one ending starts the wait again
/// from zero, so it never fires the moment the pointer leaves.
/// </para>
/// </remarks>
public static class BeaconBehavior
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsEnabled", typeof(BeaconBehavior));

    public static bool GetIsEnabled(Control c) => c.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(Control c, bool value) => c.SetValue(IsEnabledProperty, value);

    /// <summary>How long between two reminders.</summary>
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(25);

    private static readonly AttachedProperty<DispatcherTimer?> TimerProperty =
        AvaloniaProperty.RegisterAttached<Control, DispatcherTimer?>("Timer", typeof(BeaconBehavior));

    /// <summary>The control's own handler for its classes, kept so that turning the reminder off removes it.</summary>
    private static readonly AttachedProperty<System.Collections.Specialized.NotifyCollectionChangedEventHandler?> ClassesHandlerProperty =
        AvaloniaProperty.RegisterAttached<Control, System.Collections.Specialized.NotifyCollectionChangedEventHandler?>(
            "ClassesHandler", typeof(BeaconBehavior));

    static BeaconBehavior()
    {
        IsEnabledProperty.Changed.AddClassHandler<Control>((c, e) =>
        {
            if (e.NewValue is true) Attach(c);
            else Detach(c);
        });
    }

    private static void Attach(Control c)
    {
        var timer = new DispatcherTimer { Interval = Interval };
        timer.Tick += (_, _) => Fire(c);
        c.SetValue(TimerProperty, timer);

        c.AttachedToVisualTree += OnAttached;
        c.DetachedFromVisualTree += OnDetached;
        c.PointerEntered += OnPointerEntered;
        c.PointerExited += OnPointerExited;
        System.Collections.Specialized.NotifyCollectionChangedEventHandler onClasses = (_, _) => Restart(c);
        c.Classes.CollectionChanged += onClasses;
        c.SetValue(ClassesHandlerProperty, onClasses);
        if (c.IsInTree()) Restart(c);
    }

    /// <remarks>
    /// Undoes all of <see cref="Attach"/>. The handler for the classes used to stay: it was written
    /// inline and could not be removed, so any change of class afterwards (the "quiet" one, say)
    /// started the timer again and the reminder came back after being turned off.
    /// </remarks>
    private static void Detach(Control c)
    {
        c.GetValue(TimerProperty)?.Stop();
        c.ClearValue(TimerProperty);
        if (c.GetValue(ClassesHandlerProperty) is { } onClasses) c.Classes.CollectionChanged -= onClasses;
        c.ClearValue(ClassesHandlerProperty);
        c.AttachedToVisualTree -= OnAttached;
        c.DetachedFromVisualTree -= OnDetached;
        c.PointerEntered -= OnPointerEntered;
        c.PointerExited -= OnPointerExited;
    }

    private static void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
        => Restart((Control)sender!);
    private static void OnDetached(object? sender, VisualTreeAttachmentEventArgs e) => ((Control)sender!)
        .GetValue(TimerProperty)?.Stop();
    private static void OnPointerEntered(object? sender, PointerEventArgs e) => ((Control)sender!)
        .GetValue(TimerProperty)?.Stop();
    private static void OnPointerExited(object? sender, PointerEventArgs e) => Restart((Control)sender!);

    /// <summary>Starts the wait from zero, unless the control should keep quiet right now.</summary>
    private static void Restart(Control c)
    {
        if (c.GetValue(TimerProperty) is not { } timer) return;
        timer.Stop();
        if (IsQuiet(c) || !c.IsInTree()) return;
        timer.Start();
    }

    /// <summary>Whether a reminder is on its way (for tests).</summary>
    internal static bool IsWaiting(Control c) => c.GetValue(TimerProperty)?.IsEnabled == true;

    private static bool IsQuiet(Control c) => c.IsPointerOver || c.Classes.Contains("quiet");

    /// <summary>Plays the reminder now (the timer's tick; also what tests call).</summary>
    internal static void Fire(Control c)
    {
        if (IsQuiet(c) || !c.IsEffectivelyVisible) return;

        // A style animation runs when its selector starts to match, so the two classes take turns:
        // with only one, the reminder would play the first time and never again.
        var next = c.Classes.Contains("beacon-a") ? "beacon-b" : "beacon-a";
        c.Classes.Remove("beacon-a");
        c.Classes.Remove("beacon-b");
        c.Classes.Add(next);
    }

    private static bool IsInTree(this Control c) => TopLevel.GetTopLevel(c) is not null;
}
