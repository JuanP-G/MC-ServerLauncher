using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>
/// Novedades. What it shows is in <see cref="NewsViewModel"/>; this moves the block that marks the
/// entry being read, so that it slides from one row to the next, and enlarges a picture of an article.
/// </summary>
public partial class NewsView : UserControl
{
    private NewsViewModel? _model;
    private bool _placed;

    public NewsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Follow();
        // A row that changes size (a title that wraps once the window narrows) moves the block with it.
        ListHost.SizeChanged += (_, _) => Place(animate: false);

        AddHandler(NewsMediaCard.EnlargeEvent, (_, e) =>
        {
            if (e.Source is Control { DataContext: NewsMediaViewModel media } card) Lightbox.Open(media, card);
        });
    }

    private void Follow()
    {
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelChanged;
            _model.Left -= Lightbox.Close;
            _model.NoticeEntries.CollectionChanged -= OnEntriesChanged;
            _model.ReleaseEntries.CollectionChanged -= OnEntriesChanged;
        }

        _model = DataContext as NewsViewModel;
        if (_model is null) return;

        _model.PropertyChanged += OnModelChanged;
        _model.Left += Lightbox.Close;
        _model.NoticeEntries.CollectionChanged += OnEntriesChanged;
        _model.ReleaseEntries.CollectionChanged += OnEntriesChanged;
        Place(animate: false);
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(NewsViewModel.Selected)) return;
        Lightbox.Close();
        Place(animate: _placed);
    }

    // Filtering rebuilds the rows: the block jumps to where the selected one is now.
    private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e) => Place(animate: false);

    /// <summary>Puts the block over the selected row once the layout has been measured.</summary>
    private void Place(bool animate)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_model?.Selected is not { } selected)
            {
                Glide.Opacity = 0;
                _placed = false;
                return;
            }

            var row = ListHost.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(b => b.Classes.Contains("entry") && ReferenceEquals(b.DataContext, selected));
            if (row is null || row.Bounds.Height <= 0 || row.TranslatePoint(default, ListHost) is not { } top)
                return;

            // The first time it appears where it is, so that it does not travel in from the corner.
            if (!animate || !_placed) Glide.Classes.Add("still"); else Glide.Classes.Remove("still");
            Glide.Height = row.Bounds.Height;
            Glide.RenderTransform = TransformOperations.Parse($"translate(0px, {top.Y.ToString(System.Globalization.CultureInfo.InvariantCulture)}px)");
            Glide.Opacity = 1;
            _placed = true;
        }, DispatcherPriority.Loaded);
    }
}
