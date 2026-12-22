using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using Avalonia.Controls;

namespace McServerLauncher.Behaviors;

/// <summary>
/// Follows the collection a list shows, whichever one it is at the time, and reports its changes
/// with the list they belong to. Each behaviour that needs it has its own.
/// </summary>
/// <remarks>
/// The handler hung on a collection does not hold the list: a collection can outlive its view (a
/// server's console does), and the table that leads from one to the other keeps neither alive.
/// </remarks>
internal sealed class ItemsSourceWatcher
{
    private readonly ConditionalWeakTable<INotifyCollectionChanged, ListBox> _lists = new();
    private readonly Action<ListBox, NotifyCollectionChangedEventArgs> _itemsChanged;
    private readonly Action<ListBox>? _sourceChanged;

    /// <param name="itemsChanged">Items of the list's collection were added, removed or replaced.</param>
    /// <param name="sourceChanged">
    /// The list was given its collection, or another one (also when that is none).
    /// </param>
    public ItemsSourceWatcher(
        Action<ListBox, NotifyCollectionChangedEventArgs> itemsChanged, Action<ListBox>? sourceChanged = null)
    {
        _itemsChanged = itemsChanged;
        _sourceChanged = sourceChanged;
    }

    public void Watch(ListBox listBox)
    {
        // Re-hooked whenever the bound collection changes (e.g. switching server).
        listBox.PropertyChanged += (_, args) =>
        {
            if (args.Property == ItemsControl.ItemsSourceProperty)
                Hook(listBox, args.OldValue as INotifyCollectionChanged,
                    args.NewValue as INotifyCollectionChanged);
        };
        Hook(listBox, null, listBox.ItemsSource as INotifyCollectionChanged);
    }

    private void Hook(ListBox listBox, INotifyCollectionChanged? old, INotifyCollectionChanged? @new)
    {
        if (old is not null) old.CollectionChanged -= OnCollectionChanged;
        if (@new is not null)
        {
            @new.CollectionChanged += OnCollectionChanged;
            _lists.AddOrUpdate(@new, listBox);
        }

        _sourceChanged?.Invoke(listBox);
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (sender is INotifyCollectionChanged collection && _lists.TryGetValue(collection, out var listBox))
            _itemsChanged(listBox, e);
    }
}
