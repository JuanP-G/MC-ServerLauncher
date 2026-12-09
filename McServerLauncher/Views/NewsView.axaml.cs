using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Styling;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>Novedades. Everything it does is in <see cref="ViewModels.NewsViewModel"/>; this only fades the article in.</summary>
public partial class NewsView : UserControl
{
    /// <summary>
    /// Opacity from nothing to full. Whole-number cues on purpose: a decimal cue is read with the
    /// culture of the machine and fails on one that writes a comma.
    /// </summary>
    private static readonly Animation FadeIn = new()
    {
        Duration = TimeSpan.FromMilliseconds(240),
        Children =
        {
            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0.0) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1.0) } },
        },
    };

    private NewsViewModel? _model;

    public NewsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Follow();
    }

    private void Follow()
    {
        if (_model is not null) _model.PropertyChanged -= OnModelChanged;
        _model = DataContext as NewsViewModel;
        if (_model is not null) _model.PropertyChanged += OnModelChanged;
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Another entry: the article comes in instead of changing under the eye.
        if (e.PropertyName == nameof(NewsViewModel.Selected) && IsVisible && Article.IsEffectivelyVisible)
            _ = FadeIn.RunAsync(Article);
    }
}
