using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>What a chat needs from the server it belongs to.</summary>
/// <param name="State">Whether there is anybody to talk to.</param>
/// <param name="Submit">Types a command into the server's console, as the user's own.</param>
/// <param name="MayNotEcho">Whether this server may leave what it is told to say out of its console.</param>
/// <param name="OnlineNames">Who is connected; read from any thread.</param>
/// <param name="FloodgatePrefix">What this server's Floodgate puts in front of a Bedrock name.</param>
/// <param name="History">Where what was said before is kept. Not opened until somebody looks or says something.</param>
/// <param name="OpenPlayer">Shows a player's profile.</param>
/// <param name="Picture">The server's icon, or what stands for it when it has none.</param>
/// <param name="Start">Starts the server.</param>
internal sealed record ChatHost(
    Func<ServerState> State,
    Action<string> Submit,
    Func<bool> MayNotEcho,
    Func<IReadOnlySet<string>> OnlineNames,
    Func<string> FloodgatePrefix,
    Func<PlayerHistoryStore> History,
    Action<string> OpenPlayer,
    Func<Bitmap?> Picture,
    ICommand Start);

/// <summary>
/// A server's chat: what its players say, who comes and goes, and a box to answer them all.
/// </summary>
/// <remarks>
/// <para>
/// It only shows. What it knows comes from the console, a line at a time, and from the player history for
/// what was said before the app was opened, so it keeps what the history keeps and forgets what it forgets.
/// With the history switched off it is still a chat, only without a past.
/// </para>
/// <para>
/// A message sent from here is not drawn when it is sent but when the server repeats it, like everybody
/// else's: that is the proof that it was said, and it also shows what is typed as <c>say</c> in the console.
/// </para>
/// </remarks>
public sealed partial class ServerChatViewModel : ObservableObject, IDisposable
{
    /// <summary>How much of what was said before is read back.</summary>
    internal const int MaxPast = 100;

    /// <summary>The most rows kept, and how far past it the list may grow before it is cut back.</summary>
    /// <remarks>Every one of them is laid out when the page opens. All that a player said is in their profile.</remarks>
    internal const int MaxRows = 120;
    private const int TrimBlock = 30;

    /// <summary>The longest message a player could write, and so the longest one from here.</summary>
    public const int MaxLength = 256;

    /// <summary>How long a server that may keep quiet about it is given to repeat a message.</summary>
    private static readonly TimeSpan EchoWait = TimeSpan.FromSeconds(3);

    private readonly ChatHost _host;
    private readonly ObservableCollection<string> _connected;
    private readonly Func<DateTime> _utcNow;

    /// <summary>What is before it comes from the history and what is after from the console, so nothing is in both.</summary>
    /// <remarks>To the second, which is what the history keeps.</remarks>
    private readonly DateTime _since;

    /// <summary>What was said since the app opened. Kept whether or not the page is.</summary>
    private readonly List<ChatEntry> _live = new();

    private readonly Dictionary<string, ChatPersonViewModel> _people = new(StringComparer.Ordinal);
    private PlayerHistoryStore? _history;
    private bool _onScreen;
    private bool _opened;
    private bool _pastRead;
    private int _echoes;

    internal ServerChatViewModel(ObservableCollection<string> connected, ChatHost host, Func<DateTime>? utcNow = null)
    {
        _host = host;
        _connected = connected;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        var now = _utcNow();
        _since = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
        _connected.CollectionChanged += (_, _) => ShowOnline();
        ShowOnline();
    }

    /// <summary>The conversation, oldest first.</summary>
    public BulkObservableCollection<ChatRowViewModel> Rows { get; } = new();

    /// <summary>Who is on, for the column beside it.</summary>
    public BulkObservableCollection<ChatPersonViewModel> Online { get; } = new();

    /// <summary>True once it is known that there is nothing to show, and not while it is being read.</summary>
    public bool IsEmpty => _pastRead && Rows.Count == 0;

    // --- Unread ---

    /// <summary>What players have said since the page was last on screen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnread), nameof(UnreadText))]
    private int _unread;

    public bool HasUnread => Unread > 0;
    public string UnreadText => Unread > 9 ? "9+" : Unread.ToString(CultureInfo.CurrentUICulture);

    /// <summary>The page is on screen.</summary>
    internal void Shown()
    {
        _onScreen = true;
        Unread = 0;
        foreach (var day in Rows.OfType<ChatDayViewModel>()) day.Follow(Today);
        foreach (var person in Online.Concat(_people.Values).ToList()) _ = person.AskForHeadAsync();
        if (_opened) return;
        _opened = true;
        Reading = ReadPastAsync();
    }

    /// <summary>It is not any more: another tab, another section, another server, or the tray.</summary>
    internal void Hidden()
    {
        _onScreen = false;
        foreach (var row in Rows) row.IsArriving = false;   // or they would all come in again next time
    }

    // --- What comes in ---

    /// <summary>
    /// Keeps what the server itself said, on the thread the line arrived on, so that writing it down never
    /// holds up the screen. The players' half is the history's own business.
    /// </summary>
    internal void Keep(string line, ConsoleLineKind kind)
    {
        if (kind != ConsoleLineKind.Chat || !PlayerHistoryPreferences.Current.Enabled) return;
        try
        {
            var now = _utcNow();
            if (ChatEntry.Read(new ConsoleLine(line, kind), now, _host.OnlineNames(), _host.FloodgatePrefix())
                is { Who: null } said)
                _host.History().RecordServerMessage(said.Text, now);
        }
        catch (Exception ex)
        {
            Safe.Note("Chat", "what the server said could not be kept", ex);
        }
    }

    /// <summary>A line that has just gone on the console, if it is part of the conversation.</summary>
    internal void Take(ConsoleLine line)
    {
        if (ChatEntry.Read(line, _utcNow(), _host.OnlineNames(), _host.FloodgatePrefix()) is not { } entry) return;
        if (entry is { Kind: ChatEntryKind.Said, Who: null }) _echoes++;
        Add(entry);
    }

    private void Add(ChatEntry entry)
    {
        _live.Add(entry);
        if (_live.Count > MaxRows + TrimBlock) _live.RemoveRange(0, _live.Count - MaxRows);
        if (entry is { Kind: ChatEntryKind.Said, Who: not null } && !_onScreen) Unread++;
        if (!_pastRead) return;   // it goes on screen with what was said before it

        foreach (var row in RowsFor([entry], Rows.LastOrDefault()))
        {
            row.IsArriving = _onScreen;
            Rows.Add(row);
        }
        TrimRows();
        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>Cuts the oldest off, never in the middle of what one person said in a row.</summary>
    private void TrimRows()
    {
        if (Rows.Count <= MaxRows + TrimBlock) return;
        var first = Rows.Count - MaxRows;
        while (first < Rows.Count - 1 && Rows[first] is ChatMessageViewModel { IsFirst: false }) first++;
        Rows.RemoveFromStart(first);
    }

    // --- What was said before ---

    /// <summary>The reading of what was said before, for whoever has to wait for it: the tests.</summary>
    internal Task Reading { get; private set; } = Task.CompletedTask;

    private async Task ReadPastAsync()
    {
        IReadOnlyList<ChatEntry> past = [];
        try
        {
            if (PlayerHistoryPreferences.Current.Enabled)
            {
                var store = await Task.Run(_host.History);
                if (_history is null)
                {
                    _history = store;
                    store.Forgotten += OnForgotten;
                    store.ImportEnded += ReadAgain;
                }
                past = await Task.Run(() => store.RecentChat(MaxPast));
            }
        }
        catch (Exception ex)
        {
            Safe.Note("Chat", "what was said before could not be read", ex);
        }

        UiThread.Run(() =>
        {
            Rows.ReplaceAll(RowsFor(past.Where(e => e.At < _since).Concat(_live), null).ToList());
            _pastRead = true;
            OnPropertyChanged(nameof(IsEmpty));
        });
    }

    private void ReadAgain() => UiThread.Run(() => Reading = ReadPastAsync());

    /// <summary>Somebody was forgotten, or everyone: here too.</summary>
    private void OnForgotten(string? player) => UiThread.Run(() =>
    {
        _live.RemoveAll(e => player is null || string.Equals(e.Who, player, StringComparison.OrdinalIgnoreCase));
        Reading = ReadPastAsync();
    });

    // --- Rows ---

    private DateTime Today => _utcNow().ToLocalTime().Date;

    private IEnumerable<ChatRowViewModel> RowsFor(IEnumerable<ChatEntry> entries, ChatRowViewModel? last)
    {
        foreach (var entry in entries)
        {
            if (last is null || entry.At.ToLocalTime().Date > last.LocalTime.Date)
            {
                foreach (var day in Rows.OfType<ChatDayViewModel>()) day.Follow(Today);
                yield return last = new ChatDayViewModel(entry.At, Today);
            }
            yield return last = entry.Kind == ChatEntryKind.Said
                ? new ChatMessageViewModel(entry, Person(entry.Who), last)
                : new ChatNoticeViewModel(entry);
        }
    }

    private ChatPersonViewModel Person(string? who)
    {
        // Bounded: anybody can fill an open server with made-up names. The rows keep the ones they have.
        if (_people.Count > MaxRows) _people.Clear();
        if (!_people.TryGetValue(who ?? "", out var person))
            _people[who ?? ""] = person = new ChatPersonViewModel(who) { Head = who is null ? _host.Picture() : null };
        if (_onScreen) _ = person.AskForHeadAsync();
        return person;
    }

    /// <summary>The server has another icon.</summary>
    internal void PictureChanged()
    {
        var picture = _host.Picture();
        foreach (var me in Rows.OfType<ChatMessageViewModel>().Select(m => m.Person).Concat(_people.Values).Where(p => p.IsMe))
            me.Head = picture;
    }

    /// <remarks>Touches only what differs: whoever comes in is seen coming in, and the rest stay as they are.</remarks>
    private void ShowOnline()
    {
        var names = _connected.Order(StringComparer.OrdinalIgnoreCase).ToList();
        for (var i = Online.Count - 1; i >= 0; i--)
            if (!names.Contains(Online[i].Name)) Online.RemoveAt(i);
        for (var i = 0; i < names.Count; i++)
            if (i == Online.Count || Online[i].Name != names[i]) Online.Insert(i, Person(names[i]));
    }

    [RelayCommand]
    private void OpenPlayer(ChatPersonViewModel? person)
    {
        if (person is not null) _host.OpenPlayer(person.Name);
    }

    // --- Talking ---

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private string _draft = string.Empty;

    /// <summary>Whether there is a server to say it. Not while it starts: it would be said to nobody.</summary>
    public bool CanTalk => _host.State() == ServerState.Running;

    public bool IsOff => _host.State() == ServerState.Stopped;

    /// <summary>Why the box is not there.</summary>
    public string CannotTalkText => Localizer.Get(IsOff ? "Chat_ServerOff" : "Chat_ServerBusy");

    public ICommand StartCommand => _host.Start;

    /// <summary>The server started, stopped, or is on its way to either.</summary>
    internal void StateChanged()
    {
        OnPropertyChanged(nameof(CanTalk));
        OnPropertyChanged(nameof(IsOff));
        OnPropertyChanged(nameof(CannotTalkText));
        SendCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Something was sent from here: whoever was reading further up wants to see it.</summary>
    internal event Action? Sent;

    private bool CanSend => CanTalk && !string.IsNullOrWhiteSpace(Draft);

    [RelayCommand(CanExecute = nameof(CanSend))]
    private void Send()
    {
        var text = ServerCommandPipe.OneLine(Draft).Trim();
        Draft = string.Empty;
        var echoes = _echoes;
        _host.Submit("say " + text);
        Sent?.Invoke();
        if (_host.MayNotEcho()) Unheard = ShowIfUnheardAsync(text, echoes);
    }

    /// <summary>The wait for a message the server may not repeat; the tests wait for it too.</summary>
    internal Task Unheard { get; private set; } = Task.CompletedTask;

    /// <summary>The pause of <see cref="EchoWait"/>. A seam: a test does not wait it.</summary>
    internal Func<Task> EchoPause { get; set; } = () => Task.Delay(EchoWait);

    /// <summary>
    /// Shows a message the server said to its players but not to its console. Pumpkin did that until 0.3.0,
    /// and somebody who had just written would think it had been lost.
    /// </summary>
    private async Task ShowIfUnheardAsync(string text, int echoes)
    {
        await EchoPause();
        UiThread.Run(() =>
        {
            if (_echoes != echoes || !CanTalk) return;
            var now = _utcNow();
            Add(new ChatEntry(now, ChatEntryKind.Said, null, text));
            if (PlayerHistoryPreferences.Current.Enabled) _host.History().RecordServerMessage(text, now);
        });
    }

    public void Dispose()
    {
        if (_history is null) return;
        _history.Forgotten -= OnForgotten;
        _history.ImportEnded -= ReadAgain;
    }
}
