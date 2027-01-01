using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using FluentIcons.Avalonia;
using FluentIcons.Common;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>
/// Small toast notifications drawn as borderless always-on-top windows in the bottom-right corner
/// of the screen (pure Avalonia, no external dependencies, works even while the main window is
/// hidden in the tray). Being the app's own windows, they ask before showing: see
/// <see cref="SystemNotificationState"/>. They never steal focus and close by themselves after a few
/// seconds — a bar along the bottom shows how many are left, and the pointer resting on a card stops
/// the clock — and clicking one restores the main window. Used for "player joined" / "server crashed"
/// style events. One kind is different: <see cref="ShowCountdown"/>, which has a button and stays.
/// </summary>
public sealed class ToastService
{
    public static readonly ToastService Shared = new();

    private const int MaxVisible = 4;
    private const double ToastWidth = 360;
    private const double ToastHeight = 88;
    private const double CountdownHeight = 128;
    private const double Spacing = 10;
    private const double BarHeight = 2;
    private const double RingSize = 38;
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(33);

    // The card is the same dark neutral whatever the event; only the ring, the heading and the bar
    // carry the level's colour. These are not the user's to configure.
    private static readonly IBrush CardBackground = new SolidColorBrush(Color.Parse("#F0252526"));
    private static readonly IBrush CardBorder = new SolidColorBrush(Color.Parse("#3A3A3D"));
    private static readonly IBrush MessageText = new SolidColorBrush(Color.Parse("#ECECEE"));
    private static readonly IBrush QuietText = new SolidColorBrush(Color.Parse("#85858C"));

    private readonly List<Window> _visible = new();

    /// <summary>The ones that stay until they are told to go: not pushed out by newer ones.</summary>
    private readonly HashSet<Window> _staying = new();

    private ToastService() { }

    /// <summary>Whether the system takes pop-ups now. A seam: a test cannot switch Windows' settings.</summary>
    internal Func<bool> SystemAllowsPopups { get; set; } = SystemNotificationState.AllowsPopups;

    internal int VisibleCount => _visible.Count;

    /// <summary>Puts a toast's window on screen. A seam: a test cannot make the system refuse one.</summary>
    internal Action<Window> ShowWindow { get; set; } = window => window.Show();

    /// <summary>
    /// Shows a toast (thread-safe; marshals to the UI thread).
    /// </summary>
    /// <param name="heading">What happened, in a few words: the coloured line at the top.</param>
    /// <param name="source">Where it came from — the server's name — kept small beside the time.</param>
    /// <param name="message">The detail.</param>
    /// <param name="icon">The mark inside the ring.</param>
    /// <param name="level">How serious it is, which decides the colour and how long it stays.</param>
    /// <param name="colours">The colours to draw the level with; the defaults when null.</param>
    /// <remarks>
    /// The level and the mark are passed in rather than worked out here, because what a toast means
    /// is not something the window that draws it can know. Every toast used to look identical — the
    /// same panel with the same faint green border whether somebody had joined or the server had
    /// died — so the only way to tell them apart was to stop and read.
    /// </remarks>
    /// <param name="preview">True for the sample the user asks for in Settings, which is shown even when
    /// the system is silencing notifications.</param>
    public void Notify(string heading, string source, string message, Icon icon,
        NotificationLevel level = NotificationLevel.Info,
        NotificationSettings? colours = null,
        bool preview = false) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (preview || SystemAllowsPopups()) Show(heading, source, message, icon, level, colours);
        });

    /// <remarks>
    /// A toast that fails to show is taken out of the list again. It used to stay in it: never on
    /// screen and never closed, it kept a place in the stack, so the next toasts sat above a gap and,
    /// after <see cref="MaxVisible"/> such failures, every new one pushed out a real one.
    /// </remarks>
    private void Show(string heading, string source, string message, Icon icon,
        NotificationLevel level, NotificationSettings? colours)
    {
        Window? shown = null;
        try
        {
            if (_visible.Count >= MaxVisible && _visible.Find(w => !_staying.Contains(w)) is { } oldest)
            {
                _visible.Remove(oldest);
                oldest.Close();
            }

            var life = new ToastLifetime(level);
            var bar = new Border
            {
                Height = BarHeight,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = NotificationBrushes.BrushFor(colours, level)
            };

            var accent = NotificationBrushes.BrushFor(colours, level);
            var toast = BuildWindow(ToastHeight, BuildBody(BuildRing(icon, colours, level, accent),
                BuildText(heading, source, BuildMessage(message), accent)), bar);
            // Clicking a toast opens the app on the server that produced the event's console.
            toast.PointerPressed += (_, _) =>
            {
                App.RestoreMainWindow();
                toast.Close();
            };
            toast.Opacity = 0;
            shown = toast;
            _visible.Add(toast);

            // One clock per toast, ticking until the window goes — whichever way it goes. The timer
            // used to be a one-shot nothing could stop, so a toast closed by a click left it running.
            var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.UIThread) { Interval = Frame };
            var stopwatch = Stopwatch.StartNew();
            var last = TimeSpan.Zero;
            timer.Tick += (_, _) =>
            {
                var now = stopwatch.Elapsed;
                life.Advance(now - last);
                last = now;

                bar.Width = (ToastWidth - 2) * life.Remaining;
                toast.Opacity = life.Opacity;

                if (life.Expired) toast.Close();
            };

            toast.PointerEntered += (_, _) => life.Paused = true;
            toast.PointerExited += (_, _) => life.Paused = false;
            toast.Closed += (_, _) =>
            {
                timer.Stop();
                _visible.Remove(toast);
                Reposition();
            };

            bar.Width = ToastWidth - 2;
            ShowWindow(toast);
            Reposition();
            timer.Start();
        }
        catch (Exception ex)
        {
            // Toasts are best-effort; never let one break the app.
            Safe.Note("toast", "show", ex);
            if (shown is not null && _visible.Remove(shown))
            {
                try { shown.Close(); } catch { /* it never opened */ }
                Reposition();
            }
        }
    }

    /// <summary>
    /// Shows a card that counts down to something and can call it off. See <see cref="IPopups.Countdown"/>.
    /// </summary>
    /// <remarks>
    /// Not on a clock of its own, nor held by the pointer over it: what it shows is somebody else's time,
    /// and a card that stopped while the thing it announces went on would lie. Clicking it outside the
    /// button opens the app and leaves the card where it is.
    /// </remarks>
    internal ICountdownPopup ShowCountdown(string heading, string source, string cancelText, Icon icon,
        Action cancel, NotificationSettings colours)
    {
        const NotificationLevel level = NotificationLevel.Warning;
        var accent = NotificationBrushes.BrushFor(colours, level);
        var bar = new Border
        {
            Height = BarHeight,
            Width = ToastWidth - 2,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = accent
        };
        var message = BuildMessage(string.Empty);
        var text = BuildText(heading, source, message, accent);
        var button = new Button { Content = cancelText, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
        button.Click += (_, _) => cancel();
        text.Children.Add(button);

        var card = BuildWindow(CountdownHeight, BuildBody(BuildRing(icon, colours, level, accent), text), bar);
        card.PointerPressed += (_, _) => App.RestoreMainWindow();   // the button keeps its own clicks
        card.Closed += (_, _) => Forget(card);

        _staying.Add(card);
        _visible.Add(card);
        try
        {
            ShowWindow(card);
            Reposition();
        }
        catch (Exception ex)
        {
            Safe.Note("toast", "show the countdown", ex);
            Forget(card);
        }

        return new CountdownCard(message, bar, () =>
        {
            Forget(card);
            try { card.Close(); } catch (InvalidOperationException) { /* it never opened */ }
        });
    }

    private void Forget(Window toast)
    {
        _staying.Remove(toast);
        if (_visible.Remove(toast)) Reposition();
    }

    private sealed class CountdownCard(TextBlock text, Border bar, Action close) : ICountdownPopup
    {
        public void Update(string message, double left)
        {
            text.Text = message;
            bar.Width = (ToastWidth - 2) * Math.Clamp(left, 0, 1);
        }

        public void Dispose() => close();
    }

    /// <summary>The toast's window: borderless, on top, and never taking focus.</summary>
    private static Window BuildWindow(double height, Control body, Border bar)
    {
        var toast = new Window
        {
            Width = ToastWidth,
            Height = height,
            WindowDecorations = WindowDecorations.None,
            CanResize = false,
            Topmost = true,
            ShowInTaskbar = false,
            ShowActivated = false, // never steal focus from a game or another app
            Background = Brushes.Transparent,
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent }
        };

        toast.Content = new Border
        {
            Background = CardBackground,
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Child = new Grid { Children = { body, bar } }
        };

        return toast;
    }

    /// <summary>
    /// The ring is what the eye lands on: the one shape on the card, and the one place the colour
    /// is drawn round and not as text. It still has to work for somebody who cannot tell this red
    /// from this green, which is what the icon inside it is for — no two kinds share one.
    /// </summary>
    private static Border BuildRing(Icon icon, NotificationSettings? colours, NotificationLevel level,
        IBrush accent) => new()
        {
            Width = RingSize,
            Height = RingSize,
            CornerRadius = new CornerRadius(RingSize / 2),
            BorderThickness = new Thickness(1.5),
            BorderBrush = NotificationBrushes.FadedBrushFor(colours, level, 0x88),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new FluentIcon
            {
                Icon = icon,
                FontSize = 19,
                Foreground = accent,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

    /// <summary>
    /// What happened leads and carries the colour; where it happened is small and grey on the
    /// other side of the line, beside the time. With a handful of servers the name is a detail;
    /// it does not need to out-shout the event.
    /// </summary>
    private static Grid BuildHeader(string heading, string source, IBrush accent)
    {
        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Children =
            {
                new TextBlock
                {
                    Text = heading,
                    FontSize = 12,
                    FontWeight = FontWeight.Medium,
                    Foreground = accent,
                    VerticalAlignment = VerticalAlignment.Center
                },
                // The name gives way, never the time: a long server name is cut with an ellipsis and
                // the hour beside it stays whole.
                new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                    Margin = new Thickness(10, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = source,
                            FontSize = 11,
                            Foreground = QuietText,
                            TextAlignment = TextAlignment.Right,
                            TextTrimming = TextTrimming.CharacterEllipsis
                        },
                        new TextBlock
                        {
                            Text = " · " + DateTime.Now.ToString("t", CultureInfo.CurrentCulture),
                            FontSize = 11,
                            Foreground = QuietText
                        }
                    }
                }
            }
        };
        var when = (Grid)header.Children[1];
        Grid.SetColumn(when, 1);
        Grid.SetColumn(when.Children[1], 1);
        return header;
    }

    /// <summary>What the toast has to say, cut at two lines.</summary>
    private static TextBlock BuildMessage(string message) => new()
    {
        Text = message,
        FontSize = 14,
        Foreground = MessageText,
        TextWrapping = TextWrapping.Wrap,
        MaxLines = 2,
        TextTrimming = TextTrimming.CharacterEllipsis
    };

    /// <summary>The heading line over the message.</summary>
    private static StackPanel BuildText(string heading, string source, TextBlock message, IBrush accent) => new()
    {
        Spacing = 3,
        VerticalAlignment = VerticalAlignment.Center,
        Children =
        {
            BuildHeader(heading, source, accent),
            message
        }
    };

    /// <summary>The ring on the left, the text on the right.</summary>
    private static Grid BuildBody(Border ring, StackPanel text)
    {
        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Margin = new Thickness(14, 12, 14, 14),
            Children = { ring, text }
        };
        text.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(text, 1);
        return body;
    }

    /// <summary>Stacks the visible toasts upwards from the bottom-right corner of the work area.</summary>
    private void Reposition()
    {
        var below = 0;   // what the newer ones take, in this screen's pixels
        // Newest at the bottom; older ones pushed up.
        for (var i = _visible.Count - 1; i >= 0; i--)
        {
            var toast = _visible[i];
            var screen = toast.Screens.ScreenFromWindow(toast) ?? toast.Screens.Primary;
            if (screen is null) continue;

            var area = screen.WorkingArea;
            var scale = screen.Scaling;
            var w = (int)(ToastWidth * scale);
            var h = (int)(toast.Height * scale);
            var m = (int)(12 * scale);
            var s = (int)(Spacing * scale);

            toast.Position = new PixelPoint(
                area.Right - w - m,
                area.Bottom - h - m - below);
            below += h + s;
        }
    }
}
