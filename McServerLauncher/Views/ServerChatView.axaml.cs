using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Transformation;
using Avalonia.VisualTree;
using McServerLauncher.Behaviors;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>
/// A server's chat, bound to <see cref="ServerChatViewModel"/>: the conversation, the box to talk to
/// everyone, and who is on.
/// </summary>
/// <remarks>
/// One control shared by every server, like the other tabs: selecting another swaps the context under it.
/// It tells each chat when it is on screen and when it stops being, which is what "unread" means.
/// </remarks>
public partial class ServerChatView : UserControl
{
    /// <summary>Below this the column of who is on would leave the conversation too narrow to read.</summary>
    internal const double RoomForPeople = 640;

    /// <summary>A player was pressed, and their profile is open: whoever holds this may go to it.</summary>
    public static readonly RoutedEvent<RoutedEventArgs> PlayerOpenedEvent =
        RoutedEvent.Register<ServerChatView, RoutedEventArgs>("PlayerOpened", RoutingStrategies.Bubble);

    private ServerChatViewModel? _chat;

    /// <summary>
    /// This and all it is inside of, while it is in a window. Another section or the tray hides one of them
    /// and leaves the page loaded, and Avalonia does not say when that makes it stop being seen.
    /// </summary>
    private Visual[] _holders = [];

    public ServerChatView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _holders = [this, .. this.GetVisualAncestors()];
            foreach (var holder in _holders) holder.PropertyChanged += OnHolderChanged;
            Update();
        };
        Unloaded += (_, _) =>
        {
            foreach (var holder in _holders) holder.PropertyChanged -= OnHolderChanged;
            _holders = [];
            Update();
        };
        DataContextChanged += (_, _) => Update();
        ChatList.AddHandler(ScrollViewer.ScrollChangedEvent, OnScrolled);
        SizeChanged += (_, e) => People.IsVisible = e.NewSize.Width >= RoomForPeople;
        ChatList.PropertyChanged += (_, e) =>
        {
            if (e.Property == AutoScrollBehavior.IsFollowingProperty)
                ToEnd.IsVisible = !AutoScrollBehavior.GetIsFollowing(ChatList);
        };
    }

    private void OnHolderChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty || e.Property == Window.WindowStateProperty) Update();
    }

    private void Update()
    {
        var seen = _holders.Length > 0
            && _holders.All(h => h.IsVisible && h is not Window { WindowState: WindowState.Minimized });
        Show(seen ? DataContext as ServerChatViewModel : null);
    }

    private void Show(ServerChatViewModel? chat)
    {
        if (ReferenceEquals(chat, _chat)) return;
        if (_chat is { } before)
        {
            before.Sent -= BackToEnd;
            before.Rows.CollectionChanged -= OnRowsChanged;
            before.Hidden();
        }
        _chat = chat;
        if (chat is null) return;
        chat.Sent += BackToEnd;
        chat.Rows.CollectionChanged += OnRowsChanged;
        _arrived = false;
        chat.Shown();
    }

    /// <summary>The furthest the conversation is seen going up at once. More than this is a jump, not a message.</summary>
    private const double MaxGlide = 240;

    /// <summary>Something has just been added below, and the list has not gone to it yet.</summary>
    private bool _arrived;

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        _arrived = e.Action == NotifyCollectionChangedAction.Add && AutoScrollBehavior.GetIsFollowing(ChatList);

    /// <summary>
    /// The list has gone to its new end, in one jump: puts what it holds back where it was and lets it go up
    /// from there, making room for the message (Styles/Motion.axaml says how fast).
    /// </summary>
    private void OnScrolled(object? sender, ScrollChangedEventArgs e)
    {
        if (!_arrived || e.OffsetDelta.Y <= 0 || ChatList.ItemsPanelRoot is not { } flow) return;
        _arrived = false;
        var from = Math.Min(MaxGlide, (flow.RenderTransform?.Value.M32 ?? 0) + e.OffsetDelta.Y);
        flow.Classes.Add("still");
        flow.RenderTransform = Down(from);
        flow.Classes.Remove("still");
        flow.RenderTransform = Down(0);
    }

    private static TransformOperations Down(double y)
    {
        var down = TransformOperations.CreateBuilder(1);
        down.AppendTranslate(0, y);
        return down.Build();
    }

    private void Face_Tapped(object? sender, TappedEventArgs e)
    {
        if (sender is not ContentControl { Content: ChatPersonViewModel { IsPlayer: true } person }) return;
        _chat?.OpenPlayerCommand.Execute(person);
        RaiseEvent(new RoutedEventArgs(PlayerOpenedEvent));
    }

    private void BackToEnd() => AutoScrollBehavior.ReturnToEnd(ChatList);

    private void ToEnd_Click(object? sender, RoutedEventArgs e) => BackToEnd();

    private void Person_Click(object? sender, RoutedEventArgs e) => RaiseEvent(new RoutedEventArgs(PlayerOpenedEvent));
}
