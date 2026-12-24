using Avalonia.Controls;
using Avalonia.Interactivity;

namespace McServerLauncher.Views;

/// <summary>A picture of an article in its frame. It asks to be enlarged; the screen does it.</summary>
public partial class NewsMediaCard : UserControl
{
    public static readonly RoutedEvent<RoutedEventArgs> EnlargeEvent =
        RoutedEvent.Register<NewsMediaCard, RoutedEventArgs>("Enlarge", RoutingStrategies.Bubble);

    public NewsMediaCard()
    {
        InitializeComponent();
        EnlargeButton.Click += (_, _) => Ask();
        Still.Tapped += (_, _) => Ask();
        Animation.Tapped += (_, _) => Ask();
    }

    private void Ask() => RaiseEvent(new RoutedEventArgs(EnlargeEvent, this));
}
