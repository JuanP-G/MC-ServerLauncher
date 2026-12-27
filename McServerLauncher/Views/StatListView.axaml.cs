using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>A list of the profile, bound to <see cref="StatListViewModel"/>.</summary>
public partial class StatListView : UserControl
{
    public static readonly StyledProperty<object?> AboveProperty =
        AvaloniaProperty.Register<StatListView, object?>(nameof(Above));

    private StatListViewModel? _list;

    /// <summary>What goes between the title and the lines, if anything.</summary>
    public object? Above
    {
        get => GetValue(AboveProperty);
        set => SetValue(AboveProperty, value);
    }

    public StatListView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Follow(DataContext as StatListViewModel);
        // A page of the profile is made again each time it is chosen, and the lists outlive it.
        AttachedToVisualTree += (_, _) => Follow(DataContext as StatListViewModel);
        DetachedFromVisualTree += (_, _) => Follow(null);
    }

    private void Follow(StatListViewModel? list)
    {
        if (_list == list) return;
        if (_list is not null) _list.PropertyChanged -= OnListChanged;
        _list = list;
        if (_list is not null) _list.PropertyChanged += OnListChanged;
        KeepHeight();
    }

    private void OnListChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StatListViewModel.Rows)) KeepHeight();
        if (e.PropertyName is nameof(StatListViewModel.IsExpanded)) Scroll.Offset = default;
    }

    /// <summary>All of them fit in the height of the first few, and scroll.</summary>
    /// <remarks>Said, not measured: out of sight only the first line is made, and the rest a guess.</remarks>
    private void KeepHeight() => Scroll.Height = _list is not { Rows: [var first, ..] rows } ? double.NaN
        : Math.Min(rows.Count, _list.Few) * first switch
        {
            // As tall as each template in the view says.
            StatBarViewModel => 37,
            TravelRowViewModel => 30,
            _ => 42
        };
}
