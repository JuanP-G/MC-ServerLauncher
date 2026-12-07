using System.Collections.Specialized;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace McServerLauncher.Behaviors;

/// <summary>
/// Attached property that makes a ListBox auto-scroll to the end when items are
/// added (useful for the real-time console), for as long as the reader is at the end.
/// </summary>
/// <remarks>
/// <para>
/// Scrolling up stops the following and going back to the bottom resumes it. A new list (another
/// server) or a rebuilt one (a filter, a clear) starts at the end again. While the reader is higher
/// up, lines falling off the top of the console do not move the one being read.
/// </para>
/// <para>
/// Every scroll is deferred and folded together (see <see cref="ScrollCoalescer"/>). That matters
/// most when the bound collection is swapped, which is what selecting another server does: scrolling
/// a freshly bound list of two thousand wrapped lines forces the virtualizer to measure its way to
/// the bottom, and doing it inline made switching to a running server visibly slower than switching
/// to a stopped one. Queued at <see cref="DispatcherPriority.Background"/>, the new server's console
/// is on screen first and the scroll happens once the frame is done.
/// </para>
/// </remarks>
public static class AutoScrollBehavior
{
    public static readonly AttachedProperty<bool> AutoScrollProperty =
        AvaloniaProperty.RegisterAttached<ListBox, bool>("AutoScroll", typeof(AutoScrollBehavior));

    public static bool GetAutoScroll(ListBox o) => o.GetValue(AutoScrollProperty);
    public static void SetAutoScroll(ListBox o, bool value) => o.SetValue(AutoScrollProperty, value);

    static AutoScrollBehavior()
    {
        AutoScrollProperty.Changed.AddClassHandler<ListBox>((lb, e) => OnChanged(lb, e));
    }

    private static void OnChanged(ListBox listBox, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true) return;

        // Re-hook whenever the bound collection (ItemsSource) changes (e.g. switching server).
        listBox.PropertyChanged += (_, args) =>
        {
            if (args.Property == ItemsControl.ItemsSourceProperty)
                Hook(listBox, args.OldValue as INotifyCollectionChanged,
                    args.NewValue as INotifyCollectionChanged);
        };
        listBox.AddHandler(ScrollViewer.ScrollChangedEvent, (_, args) => OnScrolled(listBox, args));
        Hook(listBox, null, listBox.ItemsSource as INotifyCollectionChanged);
    }

    /// <summary>How far from the very bottom still counts as being there: the list's own padding.</summary>
    private const double EndTolerance = 8;

    /// <summary>Whether each list is being followed. A list not in here is.</summary>
    private static readonly ConditionalWeakTable<ListBox, Following> Followed = new();

    private sealed class Following
    {
        public bool IsOn = true;

        /// <summary>A line to put back where it was is already on its way.</summary>
        public bool IsRestoring;
    }

    /// <summary>
    /// Notes the line at the top before the list lays itself out without the ones that left, and
    /// puts it back there afterwards.
    /// </summary>
    /// <remarks>
    /// The offset stays when rows leave from above it, so what it shows jumps forward by as many
    /// rows: on a console at its limit, every couple of hundred lines.
    /// </remarks>
    private static void KeepPlace(ListBox listBox, Following follow)
    {
        if (follow.IsRestoring || listBox.Scroll is not ScrollViewer view) return;

        var offset = view.Offset.Y;
        var top = listBox.GetRealizedContainers()
            .Where(c => c.Bounds.Bottom > offset)
            .OrderBy(c => c.Bounds.Top)
            .FirstOrDefault();
        if (top?.DataContext is not { } line) return;

        var into = offset - top.Bounds.Top;
        follow.IsRestoring = true;
        Dispatcher.UIThread.Post(() =>
        {
            try { PutBack(listBox, view, follow, line, into); }
            finally { follow.IsRestoring = false; }
        }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Reads where the reader is from how the list moved: at the end, follow; moved up, stop.
    /// </summary>
    /// <remarks>
    /// Moved up while the content did not shrink and the view kept its size: lines falling off the
    /// top, and a window being resized, move the offset too and say nothing about the reader.
    /// </remarks>
    private static void OnScrolled(ListBox listBox, ScrollChangedEventArgs e)
    {
        if (e.Source is not ScrollViewer view || !ReferenceEquals(view, listBox.Scroll)) return;

        var follow = Followed.GetOrCreateValue(listBox);
        if (follow.IsRestoring) return;   // the layout after a trim, not the reader

        if (view.Extent.Height - view.Viewport.Height - view.Offset.Y <= EndTolerance)
            follow.IsOn = true;
        else if (e.OffsetDelta.Y < 0 && e.ExtentDelta.Y >= 0 && e.ViewportDelta.Y == 0)
            follow.IsOn = false;
    }

    private static void Hook(ListBox listBox, INotifyCollectionChanged? old, INotifyCollectionChanged? @new)
    {
        if (old is not null) old.CollectionChanged -= OnCollectionChanged;
        if (@new is not null)
        {
            @new.CollectionChanged += OnCollectionChanged;
            ListBoxes.AddOrUpdate(@new, listBox);
        }
        Followed.GetOrCreateValue(listBox).IsOn = true;
        RequestScroll(listBox);
    }

    // Maps a watched collection to its ListBox so the static handler can find it.
    private static readonly ConditionalWeakTable<INotifyCollectionChanged, ListBox> ListBoxes = new();

    // One coalescer per list: two consoles on screen must not swallow each other's scrolls.
    private static readonly ConditionalWeakTable<ListBox, ScrollCoalescer> Coalescers = new();

    private static void PutBack(ListBox listBox, ScrollViewer view, Following follow, object line, double into)
    {
        listBox.UpdateLayout();
        if (follow.IsOn) return;   // another list, or a rebuilt one, in the meantime

        // By reference: two console lines with the same text are equal.
        var index = 0;
        while (index < listBox.ItemCount && !ReferenceEquals(listBox.Items[index], line)) index++;
        if (index == listBox.ItemCount)
        {
            view.Offset = view.Offset.WithY(0);   // it fell off too: the oldest there is
            listBox.UpdateLayout();
            return;
        }

        listBox.ScrollIntoView(index);
        listBox.UpdateLayout();
        if (listBox.ContainerFromIndex(index) is { } row)
        {
            view.Offset = view.Offset.WithY(row.Bounds.Top + into);
            listBox.UpdateLayout();
        }
    }

    private static void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (sender is not INotifyCollectionChanged c || !ListBoxes.TryGetValue(c, out var lb)) return;

        var follow = Followed.GetOrCreateValue(lb);
        if (e.Action == NotifyCollectionChangedAction.Remove && e.OldStartingIndex == 0 && !follow.IsOn)
            KeepPlace(lb, follow);
        if (e.Action is not (NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Reset)) return;

        if (e.Action == NotifyCollectionChangedAction.Reset) follow.IsOn = true;
        if (follow.IsOn) RequestScroll(lb);
    }

    private static void RequestScroll(ListBox listBox)
    {
        // An empty list has no end to scroll to, which is the common case for a server that has
        // never been started — and the reason those switch instantly today.
        if (listBox.ItemCount == 0) return;

        var coalescer = Coalescers.GetValue(listBox,
            lb => new ScrollCoalescer(
                action => Dispatcher.UIThread.Post(action, DispatcherPriority.Background),
                () => ScrollToEnd(lb)));
        coalescer.Request();
    }

    private static void ScrollToEnd(ListBox listBox)
    {
        // Asked again: the reader may have scrolled up while this was waiting its turn.
        if (!Followed.GetOrCreateValue(listBox).IsOn) return;

        var count = listBox.ItemCount;
        if (count > 0)
            listBox.ScrollIntoView(count - 1);
    }
}
