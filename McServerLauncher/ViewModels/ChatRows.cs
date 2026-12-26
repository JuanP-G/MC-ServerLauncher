using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using McServerLauncher.Imaging;
using McServerLauncher.Localization;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>Somebody who talks or is on: a name and a face, the same object wherever they are shown.</summary>
public sealed partial class ChatPersonViewModel : ObservableObject
{
    private bool _asked;

    /// <param name="who">As <see cref="ChatEntry.Who"/> has it.</param>
    internal ChatPersonViewModel(string? who)
    {
        IsMe = who is null;
        IsPlayer = who is not (null or ChatEntry.Rcon or ChatEntry.CommandBlock);
        Name = who switch
        {
            null => Localizer.Get("Chat_Me"),
            ChatEntry.Rcon => "RCON",
            ChatEntry.CommandBlock => Localizer.Get("Chat_CommandBlock"),
            _ => who
        };
        Initial = Name.TrimStart(PlayerNames.PrefixCharacters.ToCharArray()) is { Length: > 0 } letters
            ? letters[..1].ToUpperInvariant()
            : "?";
    }

    public string Name { get; }

    /// <summary>What stands where the face goes until it comes, or for good if there is none.</summary>
    public string Initial { get; }

    /// <summary>Whether it is the server's own console, which is whoever is reading this.</summary>
    public bool IsMe { get; }

    /// <summary>Whether there is a profile of them to open.</summary>
    public bool IsPlayer { get; }

    /// <summary>A player's face, or the server's own picture for what is said as the server.</summary>
    [ObservableProperty] private Bitmap? _head;

    /// <summary>Fetches the face, once. Only for somebody about to be drawn: it tells a website the name.</summary>
    internal async Task AskForHeadAsync()
    {
        if (_asked || !IsPlayer) return;
        _asked = true;
        try
        {
            if (await PlayerHeads.GetAsync(Name) is { } head) UiThread.Run(() => Head = head);
        }
        catch (Exception ex)
        {
            Safe.Note("Chat", "a player's face could not be fetched", ex);
        }
    }
}

/// <summary>One line of the chat page. Flat on purpose: a list that grows a line at a time can be followed.</summary>
public abstract partial class ChatRowViewModel : ObservableObject
{
    /// <summary>Whether it came in while the page was being looked at, and so is seen coming in.</summary>
    [ObservableProperty] private bool _isArriving;

    protected ChatRowViewModel(DateTime atUtc) => LocalTime = atUtc.ToLocalTime();

    internal DateTime LocalTime { get; }

    /// <summary>The time of day, in the user's own format.</summary>
    public string TimeText => LocalTime.ToString("t", CultureInfo.CurrentUICulture);
}

/// <summary>Where a day begins.</summary>
public sealed class ChatDayViewModel : ChatRowViewModel
{
    private DateTime _today;

    internal ChatDayViewModel(DateTime atUtc, DateTime today) : base(atUtc) => _today = today;

    public string Text => (_today - LocalTime.Date).Days switch
    {
        0 => Localizer.Get("Chat_Today"),
        1 => Localizer.Get("Chat_Yesterday"),
        _ => LocalTime.ToString("D", CultureInfo.CurrentUICulture)
    };

    /// <summary>Midnight went by: what said "today" is yesterday now.</summary>
    internal void Follow(DateTime today)
    {
        if (_today == today) return;
        _today = today;
        OnPropertyChanged(nameof(Text));
    }
}

/// <summary>Somebody came in or went.</summary>
public sealed class ChatNoticeViewModel : ChatRowViewModel
{
    internal ChatNoticeViewModel(ChatEntry entry) : base(entry.At)
    {
        IsJoin = entry.Kind == ChatEntryKind.Joined;
        Text = Localizer.Format(IsJoin ? "Chat_JoinedFmt" : "Chat_LeftFmt", entry.Who);
    }

    public string Text { get; }
    public bool IsJoin { get; }
}

/// <summary>Something said.</summary>
public sealed class ChatMessageViewModel : ChatRowViewModel
{
    /// <summary>How long after the last one a message still goes under the same name.</summary>
    private static readonly TimeSpan SameBreath = TimeSpan.FromMinutes(5);

    internal ChatMessageViewModel(ChatEntry entry, ChatPersonViewModel person, ChatRowViewModel? before) : base(entry.At)
    {
        Person = person;
        Text = entry.Text;
        IsFirst = before is not ChatMessageViewModel last || last.Person != person
            || LocalTime - last.LocalTime > SameBreath;
    }

    public ChatPersonViewModel Person { get; }
    public string Text { get; }

    /// <summary>Whether it was said as the server, which goes on the other side.</summary>
    public bool IsMine => Person.IsMe;

    /// <summary>Whether it carries the name and the face, or goes on under the one before.</summary>
    public bool IsFirst { get; }

    /// <summary>Whose picture is beside it, or null when it goes on under the one before.</summary>
    public ChatPersonViewModel? Face => IsFirst ? Person : null;

    /// <summary>The line above it, or null when it goes on under the one before.</summary>
    public ChatHeading? Heading => IsFirst ? new ChatHeading(Person.Name, TimeText) : null;
}

/// <summary>What is written above the first of somebody's messages.</summary>
public sealed record ChatHeading(string Name, string Time);
