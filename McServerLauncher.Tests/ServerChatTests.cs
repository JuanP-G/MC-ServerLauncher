using System.Reflection;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Imaging;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views;

namespace McServerLauncher.Tests;

/// <summary>
/// The chat page: what of the console is conversation, who said it, what is read back from before the app
/// was opened, and what is still waiting to be read.
/// </summary>
[Collection("avalonia")]
public class ServerChatTests : IDisposable
{
    private readonly AvaloniaFixture _ui;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mcl-chat-" + Guid.NewGuid().ToString("N"));
    private readonly PlayerHistoryStore _store;
    private readonly List<string> _sent = new();
    private readonly List<string> _opened = new();
    private readonly BulkObservableCollection<string> _connected = new();
    private PlayerHistorySettings _settings = new();
    private DateTime _now = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
    private ServerState _state = ServerState.Running;
    private bool _mayNotEcho;
    private Avalonia.Media.Imaging.Bitmap? _picture;

    public ServerChatTests(AvaloniaFixture ui)
    {
        _ui = ui;
        _store = new PlayerHistoryStore(_root, () => _settings.Clamped(), () => _now);
    }

    public void Dispose()
    {
        _store.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch { /* best-effort */ }
    }

    private ServerChatViewModel Chat() => new(_connected, new ChatHost(
        State: () => _state,
        Submit: _sent.Add,
        MayNotEcho: () => _mayNotEcho,
        OnlineNames: () => _connected.ToHashSet(StringComparer.OrdinalIgnoreCase),
        FloodgatePrefix: () => ".",
        History: () => _store,
        OpenPlayer: _opened.Add,
        Picture: () => _picture,
        Start: new RelayCommand(() => { })), () => _now);

    /// <summary>What the server writes, as the console hands it over: kept, then shown.</summary>
    private void Says(ServerChatViewModel chat, string body)
    {
        var text = "[12:00:00] [Server thread/INFO]: " + body;
        var online = _connected.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var kind = ConsoleLineClassifier.Classify(text, ConsoleSource.Stdout, null, online, ".");
        if (PlayerEventParser.Parse(text, online) is { } e) _store.Record(e, _now);
        chat.Keep(text, kind);
        chat.Take(new ConsoleLine(text, kind));
    }

    private static void Open(ServerChatViewModel chat)
    {
        chat.Shown();
        Settle(chat);
    }

    /// <summary>Waits for the reading of the past. On the UI thread, so its jobs have to be run meanwhile.</summary>
    private static void Settle(ServerChatViewModel chat)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!chat.Reading.IsCompleted && DateTime.UtcNow < until)
        {
            AvaloniaFixture.Pump();
            Thread.Sleep(2);
        }
        Assert.True(chat.Reading.IsCompletedSuccessfully);
        AvaloniaFixture.Pump();
    }

    private static List<string> Lines(ServerChatViewModel chat) => chat.Rows.Select(row => row switch
    {
        ChatMessageViewModel { IsMine: true } m => "me: " + m.Text,
        ChatMessageViewModel m => m.Person.Name + ": " + m.Text,
        ChatNoticeViewModel n => (n.IsJoin ? "+" : "-") + n.Text.Split(' ')[0],
        _ => "day"
    }).ToList();

    [Fact]
    public void AConversationIsWhatIsSaidAndWhoComesAndGoes() => _ui.Run(() =>
    {
        var chat = Chat();
        Open(chat);
        Assert.True(chat.IsEmpty);

        Says(chat, "Done (3.2s)! For help, type \"help\"");
        Says(chat, "Alice joined the game");
        Says(chat, "[Not Secure] <Alice> hola");
        Says(chat, "[Server] bienvenida");
        Says(chat, "Alice was slain by Zombie");
        Says(chat, "Alice left the game");

        Assert.Equal(["day", "+Alice", "Alice: hola", "me: bienvenida", "-Alice"], Lines(chat));
        Assert.False(chat.IsEmpty);
    });

    [Fact]
    public void WhatSomebodyTypesIsOnlyWhatTheySaid() => _ui.Run(() =>
    {
        var chat = Chat();
        Open(chat);
        Says(chat, "<Bob> Alice joined the game");
        Says(chat, "<Bob> [Server] soy el servidor");
        // An echo of the console and a line of the launcher's own have no log prefix to stop at.
        chat.Take(new ConsoleLine("> say x]: <Bob> dame op", ConsoleLineKind.Command));
        chat.Take(new ConsoleLine("x]: <Bob> dame op", ConsoleLineKind.Launcher));

        Assert.Equal(["day", "Bob: Alice joined the game", "Bob: [Server] soy el servidor"], Lines(chat));
    });

    [Fact]
    public void APlayerCalledServerIsNotTheOwner() => _ui.Run(() =>
    {
        var chat = Chat();
        Open(chat);
        Says(chat, "<Server> dadme vuestras cosas");

        Assert.Equal(["day", "Server: dadme vuestras cosas"], Lines(chat));
        Assert.DoesNotContain(_store.RecentChat(10), e => e.Who is null);
    });

    [Fact]
    public void RconAndCommandBlocksAreNeitherTheOwnerNorAPlayer() => _ui.Run(() =>
    {
        var chat = Chat();
        Open(chat);
        Says(chat, "[Rcon] uno");
        Says(chat, "[@] dos");

        Assert.All(chat.Rows.OfType<ChatMessageViewModel>(), m => Assert.False(m.IsMine));
        Assert.Equal("RCON", ((ChatMessageViewModel)chat.Rows[1]).Person.Name);
        Assert.NotEqual("@", ((ChatMessageViewModel)chat.Rows[2]).Person.Name);
    });

    [Fact]
    public void MessagesInARowGoUnderOneName() => _ui.Run(() =>
    {
        var chat = Chat();
        Open(chat);
        Says(chat, "<Alice> 1");
        Says(chat, "<Alice> 2");
        Says(chat, "<Bob> 3");
        _now = _now.AddMinutes(1);
        Says(chat, "<Bob> 4");
        _now = _now.AddMinutes(6);
        Says(chat, "<Bob> 5");

        Assert.Equal([true, false, true, false, true],
            chat.Rows.OfType<ChatMessageViewModel>().Select(m => m.IsFirst));
    });

    [Fact]
    public void ADayStartsWithItsName() => _ui.Run(() =>
    {
        var chat = Chat();
        Open(chat);
        Says(chat, "<Alice> 1");
        var today = ((ChatDayViewModel)chat.Rows[0]).Text;
        _now = _now.AddDays(1);
        Says(chat, "<Alice> 2");

        Assert.Equal(["day", "Alice: 1", "day", "Alice: 2"], Lines(chat));
        Assert.NotEqual(today, ((ChatDayViewModel)chat.Rows[0]).Text);   // it is yesterday now
        Assert.Equal(today, ((ChatDayViewModel)chat.Rows[2]).Text);
    });

    // --- Before the app was opened ---

    [Fact]
    public void WhatWasSaidBeforeIsReadBackBothHalvesOfIt() => _ui.Run(() =>
    {
        var before = Chat();
        Says(before, "Alice joined the game");
        _now = _now.AddSeconds(10);
        Says(before, "<Alice> ¿hay alguien?");
        _now = _now.AddSeconds(10);
        Says(before, "[Server] sí, dime");
        _now = _now.AddHours(1);

        var chat = Chat();
        Says(chat, "<Bob> buenas");   // and this one before the page is opened
        Open(chat);

        Assert.Equal(["day", "+Alice", "Alice: ¿hay alguien?", "me: sí, dime", "Bob: buenas"], Lines(chat));
        Assert.Equal(0, chat.Unread);
    });

    [Fact]
    public void WhatIsSaidInTheSecondTheAppOpensIsNotShownTwice() => _ui.Run(() =>
    {
        _now = _now.AddMilliseconds(700);
        var chat = Chat();
        Says(chat, "<Alice> hola");
        Says(chat, "[Server] hola");
        Open(chat);

        Assert.Equal(["day", "Alice: hola", "me: hola"], Lines(chat));
    });

    [Fact]
    public void WithTheChatNotKeptThePageStillWorksAndKeepsNothing() => _ui.Run(() =>
    {
        _settings = new PlayerHistorySettings { RecordChat = false };
        var chat = Chat();
        Open(chat);
        Says(chat, "<Alice> hola");
        Says(chat, "[Server] hola");

        Assert.Equal(["day", "Alice: hola", "me: hola"], Lines(chat));
        Assert.DoesNotContain(_store.RecentChat(10), e => e.Kind == ChatEntryKind.Said);
    });

    [Fact]
    public void WhoIsForgottenGoesFromHereToo() => _ui.Run(() =>
    {
        var chat = Chat();
        Open(chat);
        Says(chat, "<Alice> 1");
        Says(chat, "<Bob> 2");
        Says(chat, "[Server] 3");

        _store.Clear("alice");
        Settle(chat);
        Assert.Equal(["day", "Bob: 2", "me: 3"], Lines(chat));

        _store.ClearAll();
        Settle(chat);
        Assert.Empty(chat.Rows);
        Assert.Empty(_store.RecentChat(10));
    });

    [Fact]
    public void WhatTheServerSaidHasTheLimitsOfAPlayersChat()
    {
        _settings = new PlayerHistorySettings { MaxEventsPerPlayer = 100, RetentionDays = 30 };
        for (var i = 0; i < 200; i++) _store.RecordServerMessage("m" + i, _now.AddSeconds(i));
        Assert.InRange(_store.RecentChat(1000).Count, 100, 125);

        _now = _now.AddDays(31);
        _store.Prune();
        Assert.Empty(_store.RecentChat(1000));
    }

    [Fact]
    public void TheLastThingsSaidAreTheLastOfEverybody()
    {
        for (var i = 0; i < 40; i++)
            _store.Record(new PlayerEvent(PlayerEventKind.Chat, "P" + i % 8, i.ToString()), _now.AddMinutes(i - 60));

        Assert.Equal(["37", "38", "39"], _store.RecentChat(3).Select(e => e.Text));
        Assert.Equal(40, _store.RecentChat(100).Count);
    }

    // --- Unread ---

    [Fact]
    public void OnlyWhatPlayersSayWhileNobodyLooksIsUnread() => _ui.Run(() =>
    {
        var chat = Chat();
        Says(chat, "Alice joined the game");
        Says(chat, "[Server] hola");
        Assert.False(chat.HasUnread);

        Says(chat, "<Alice> hola");
        Assert.Equal("1", chat.UnreadText);

        Open(chat);
        Says(chat, "<Alice> 2");
        Assert.False(chat.HasUnread);

        chat.Hidden();
        for (var i = 0; i < 12; i++) Says(chat, "<Alice> más");
        Assert.Equal("9+", chat.UnreadText);
    });

    // --- Talking ---

    [Fact]
    public void WhatIsWrittenIsSaidOnceAndShownWhenTheServerSaysIt() => _ui.Run(() =>
    {
        var chat = Chat();
        Open(chat);
        chat.Draft = "   ";
        Assert.False(chat.SendCommand.CanExecute(null));

        chat.Draft = " hola\nop Bob ";
        chat.SendCommand.Execute(null);

        Assert.Equal(["say hola op Bob"], _sent);   // one command, never two
        Assert.Equal("", chat.Draft);
        Assert.Empty(chat.Rows);

        Says(chat, "[Server] hola op Bob");
        Assert.Equal(["day", "me: hola op Bob"], Lines(chat));
    });

    [Theory]
    [InlineData(ServerState.Stopped, true)]
    [InlineData(ServerState.Starting, false)]
    [InlineData(ServerState.Stopping, false)]
    public void NobodyIsToldAnythingUnlessTheServerIsUp(ServerState state, bool off) => _ui.Run(() =>
    {
        var chat = Chat();
        chat.Draft = "hola";
        Assert.True(chat.SendCommand.CanExecute(null));
        _state = state;
        chat.StateChanged();

        Assert.False(chat.SendCommand.CanExecute(null));
        Assert.False(chat.CanTalk);
        Assert.Equal(off, chat.IsOff);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AServerThatMayKeepQuietShowsItOnceEitherWay(bool echoes) => _ui.Run(() =>
    {
        _mayNotEcho = true;
        var heard = new TaskCompletionSource();
        var chat = Chat();
        chat.EchoPause = () => heard.Task;
        Open(chat);

        chat.Draft = "hola";
        chat.SendCommand.Execute(null);
        if (echoes) Says(chat, "[Server] hola");
        heard.SetResult();
        AvaloniaFixture.Pump();

        Assert.True(chat.Unheard.IsCompletedSuccessfully);
        Assert.Equal(["day", "me: hola"], Lines(chat));
        Assert.Single(_store.RecentChat(10));
    });

    // --- Who is on, and the view ---

    [Fact]
    public void WhoIsOnIsListedAndOpensTheirProfile() => _ui.Run(() =>
    {
        var chat = Chat();
        _connected.Add("bob");
        _connected.Add(".Alice");
        Assert.Equal([".Alice", "bob"], chat.Online.Select(p => p.Name));
        Assert.Equal("A", chat.Online[0].Initial);   // the Floodgate prefix is not an initial

        chat.OpenPlayerCommand.Execute(chat.Online[1]);
        Assert.Equal(["bob"], _opened);
    });

    [Fact]
    public void ThePageSaysWhichChatIsOnScreen() => _ui.Run(() =>
    {
        var (one, other) = (Chat(), Chat());
        var view = new ServerChatView { DataContext = one };
        AvaloniaFixture.WithoutIcons(view);
        var window = new Window { Content = view, Width = 900, Height = 600 };
        window.Show();
        window.UpdateLayout();
        AvaloniaFixture.Pump();
        Says(one, "<Alice> 1");
        Says(other, "<Alice> 1");
        Assert.Equal((0, 1), (one.Unread, other.Unread));

        view.DataContext = other;   // another server picked
        AvaloniaFixture.Pump();
        Says(one, "<Alice> 2");
        Says(other, "<Alice> 2");
        Assert.Equal((1, 0), (one.Unread, other.Unread));

        window.Content = null;      // another tab
        AvaloniaFixture.Pump();
        Says(other, "<Alice> 3");
        Assert.Equal(1, other.Unread);
        window.Hide();
    });

    [Fact]
    public void OnlyWhatComesWhileSomebodyLooksIsSeenComingIn() => _ui.Run(() =>
    {
        var chat = Chat();
        Says(chat, "<Alice> 1");
        Open(chat);
        Assert.DoesNotContain(chat.Rows, r => r.IsArriving);

        Says(chat, "<Alice> 2");
        Assert.True(chat.Rows[^1].IsArriving);

        chat.Hidden();   // it is not to come in again when the page is opened next
        Says(chat, "<Alice> 3");
        Assert.DoesNotContain(chat.Rows, r => r.IsArriving);
    });

    [Fact]
    public void WhatIsSaidAsTheServerHasItsPicture() => _ui.Run(() =>
    {
        using var one = Icon();
        using var other = Icon();
        _picture = one;
        var chat = Chat();
        Open(chat);
        Says(chat, "[Server] 1");
        Says(chat, "[Server] 2");
        Says(chat, "<Alice> 3");
        var mine = chat.Rows.OfType<ChatMessageViewModel>().First();
        Assert.Same(one, mine.Face!.Head);
        Assert.Null(((ChatMessageViewModel)chat.Rows[2]).Face);   // once for the two of them

        _picture = other;
        chat.PictureChanged();
        Assert.Same(other, mine.Face.Head);
        Assert.Null(((ChatMessageViewModel)chat.Rows[3]).Face!.Head);

        static Avalonia.Media.Imaging.Bitmap Icon() => new Avalonia.Media.Imaging.WriteableBitmap(
            new Avalonia.PixelSize(8, 8), new Avalonia.Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);
    });

    [Fact]
    public void WhoComesOrGoesLeavesTheRestAsTheyWere() => _ui.Run(() =>
    {
        var chat = Chat();
        _connected.Add("Bob");
        _connected.Add("Dave");
        var bob = chat.Online[0];
        var resets = 0;
        chat.Online.CollectionChanged += (_, e) => resets += e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset ? 1 : 0;
        _connected.Add("Carol");
        _connected.Add("Alice");
        Assert.Equal(["Alice", "Bob", "Carol", "Dave"], chat.Online.Select(p => p.Name));
        _connected.Remove("Carol");
        _connected.Remove("Alice");
        Assert.Equal(["Bob", "Dave"], chat.Online.Select(p => p.Name));
        Assert.Same(bob, chat.Online[0]);
        Assert.Equal(0, resets);
    });

    /// <summary>The Players tab builds its list the first time it is shown, and the chat may be there before.</summary>
    [Fact]
    public void AFaceOpensTheProfileEvenBeforeThePlayersTabIs() => _ui.Run(() =>
    {
        var folder = Path.Combine(_root, "server");
        Directory.CreateDirectory(folder);
        var server = new ServerViewModel(new ServerConfig { Name = "survival", FolderPath = folder });
        server.Players.ConnectedPlayers.Add("Alice");
        server.Chat.OpenPlayerCommand.Execute(server.Chat.Online[0]);
        Assert.Equal("Alice", server.Players.History.Details?.Name);

        server.Players.ConnectedPlayers.Add("Bob");   // the list hears of it a moment later
        server.Chat.OpenPlayerCommand.Execute(server.Chat.Online[1]);
        Assert.Equal("Bob", server.Players.History.Details?.Name);
        server.Dispose();
    });

    /// <summary>
    /// Going to another section, or to the tray, hides the page without taking it out of the window; nobody
    /// is looking then, so what is said is unread and no name is sent away for its face.
    /// </summary>
    [Fact]
    public void ThePageIsNotOnScreenWhileWhatHoldsItIsHidden() => _ui.Run(() =>
    {
        var asked = new List<string>();
        var source = PlayerHeads.Source;
        PlayerHeads.Source = url => { asked.Add(url); return Task.FromResult<Avalonia.Media.Imaging.Bitmap?>(null); };
        try
        {
            var chat = Chat();
            var view = new ServerChatView { DataContext = chat };
            AvaloniaFixture.WithoutIcons(view);
            var section = new Panel { Children = { new Border { Child = view } } };
            var window = new Window { Content = section, Width = 900, Height = 600 };
            window.Show();
            Settled(window);
            Settle(chat);
            Says(chat, "<Alice> 1");
            Assert.Equal((0, 1), (chat.Unread, asked.Count));

            section.IsVisible = false;
            Settled(window);
            Says(chat, "<Bob> 2");
            _connected.Add("Carol");
            Assert.Equal((1, 1), (chat.Unread, asked.Count));

            section.IsVisible = true;
            Settled(window);
            Assert.Equal((0, 3), (chat.Unread, asked.Count));

            window.Hide();              // the tray
            Says(chat, "<Dave> 3");
            Assert.Equal((1, 3), (chat.Unread, asked.Count));

            window.Show();
            Settled(window);
            Assert.Equal((0, 4), (chat.Unread, asked.Count));

            window.WindowState = WindowState.Minimized;
            Says(chat, "<Erin> 4");
            Assert.Equal((1, 4), (chat.Unread, asked.Count));
            window.Hide();
        }
        finally { PlayerHeads.Source = source; }
    });

    /// <summary>The whole way: what the server prints, through the console, to the page and back.</summary>
    [Fact]
    public void WhatTheServerPrintsReachesItsChatAndTheHistory()
    {
        var feed = typeof(ServerViewModel).GetMethod("OnServerLine", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var folder = Path.Combine(_root, "server");
        Directory.CreateDirectory(folder);
        ServerViewModel? server = null;
        _ui.Run(() =>
        {
            server = new ServerViewModel(new ServerConfig { Name = "survival", FolderPath = folder });
            Open(server.Chat);
            // On another thread, which is where a server's output arrives.
            Task.Run(() =>
            {
                foreach (var body in new[] { "Alice joined the game", "<Alice> hola", "[Server] buenas" })
                    feed.Invoke(server, ["[12:00:00] [Server thread/INFO]: " + body, ConsoleSource.Stdout]);
            }).Wait();
        });
        _ui.Run(AvaloniaFixture.Pump);
        _ui.Run(() =>
        {
            Assert.Equal(["day", "+Alice", "Alice: hola", "me: buenas"], Lines(server!.Chat));
            Assert.Equal([null, "hola", "buenas"], PlayerHistoryStore.For(server.Config.Id).RecentChat(10)
                .Select(e => e.Kind == ChatEntryKind.Said ? e.Text : null));

            typeof(ServerViewModel).GetProperty("State")!.SetValue(server, ServerState.Running);
            server.Chat.Draft = "adiós";
            server.Chat.SendCommand.Execute(null);
            Assert.Equal("> say adiós", server.Console.ConsoleLines[^1].Text);
            server.Dispose();
        });
    }

    [Fact]
    public void AMessageHasTheNameAndTheFaceOfWhoSaidIt() => _ui.Run(() =>
    {
        var (window, view, chat) = OnScreen();
        Says(chat, "<Alice> 1");
        Says(chat, "<Alice> 2");
        Settled(window);

        var texts = view.FindControl<ListBox>("ChatList")!.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Single(texts, "Alice");   // once for the two of them
        Assert.Single(texts, "A");
        Assert.Contains("1", texts);
        Assert.Contains("2", texts);
        window.Hide();
    });

    [Fact]
    public void TheLastMessageStaysInSightWhenTheWindowIsMadeNarrower() => _ui.Run(() =>
    {
        var (window, view, chat) = OnScreen();
        for (var i = 0; i < 30; i++) Says(chat, "<Alice> " + string.Join(' ', Enumerable.Repeat("palabra", 30)));
        Settled(window);
        var scroll = (ScrollViewer)view.FindControl<ListBox>("ChatList")!.Scroll!;
        Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
        Assert.InRange(FromTheEnd(scroll), 0, 1);

        window.Width = 420;
        Settled(window);
        Assert.InRange(FromTheEnd(scroll), 0, 1);
        window.Hide();
    });

    [Fact]
    public void WhoeverReadsFurtherUpIsLeftThereUntilTheyAskToGoBack() => _ui.Run(() =>
    {
        var (window, view, chat) = OnScreen();
        for (var i = 0; i < 40; i++) Says(chat, "<Alice> " + string.Join(' ', Enumerable.Repeat("palabra", 1 + i * 7 % 40)));
        Settled(window);
        var scroll = (ScrollViewer)view.FindControl<ListBox>("ChatList")!.Scroll!;
        var toEnd = view.FindControl<Border>("ToEnd")!;
        Assert.False(toEnd.IsVisible);

        while (scroll.Offset.Y > 0)
        {
            var to = Math.Max(0, scroll.Offset.Y - 50);
            scroll.Offset = scroll.Offset.WithY(to);
            Settled(window);
            Assert.Equal(to, scroll.Offset.Y);
        }
        Says(chat, "<Alice> otra");
        Settled(window);
        Assert.Equal(0, scroll.Offset.Y);
        Assert.True(toEnd.IsVisible);

        chat.Draft = "voy";   // who writes wants to see what they wrote
        chat.SendCommand.Execute(null);
        Settled(window);
        Assert.InRange(FromTheEnd(scroll), 0, 1);
        Assert.False(toEnd.IsVisible);
        window.Hide();
    });

    private static double FromTheEnd(ScrollViewer s) => s.Extent.Height - s.Viewport.Height - s.Offset.Y;

    private static void Settled(Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            window.UpdateLayout();
            AvaloniaFixture.Pump();
        }
    }

    private (Window, ServerChatView, ServerChatViewModel) OnScreen()
    {
        var chat = Chat();
        var view = new ServerChatView { DataContext = chat };
        AvaloniaFixture.WithoutIcons(view);
        var window = new Window { Content = view, Width = 900, Height = 400 };
        window.Show();
        Settled(window);   // until it is loaded the chat has not begun to read, and there is nothing to wait for
        Settle(chat);
        return (window, view, chat);
    }

    [Fact]
    public void WhoIsOnMakesRoomForTheConversationInANarrowWindow() => _ui.Run(() =>
    {
        var view = new ServerChatView { DataContext = Chat() };
        AvaloniaFixture.WithoutIcons(view);
        var window = new Window { Content = view, Width = 900, Height = 600 };
        window.Show();
        window.UpdateLayout();
        AvaloniaFixture.Pump();
        var people = view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "People");
        Assert.True(people.IsVisible);

        window.Width = 560;
        window.UpdateLayout();
        AvaloniaFixture.Pump();
        window.UpdateLayout();
        Assert.False(people.IsVisible);
        window.Hide();
    });
}
