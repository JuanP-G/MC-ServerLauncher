using System.Text.Json.Serialization;

namespace McServerLauncher.Services;

/// <summary>What the history knows about one player, all in one place.</summary>
/// <remarks>Times are UTC. Mutable because it is the index's own storage, not a message.</remarks>
public sealed class PlayerRecord
{
    public string Name { get; set; } = "";
    /// <summary>Who they are to the server: a UUID, or the number of their Xbox account on a Bedrock one.</summary>
    public string? Uuid { get; set; }
    public DateTime? FirstSeen { get; set; }
    public DateTime? LastJoin { get; set; }
    public DateTime? LastLeave { get; set; }

    /// <summary>When the session in progress started; null when the player is not on the server.</summary>
    public DateTime? OpenSince { get; set; }

    /// <summary>The newest event recorded for this player.</summary>
    public DateTime? LastEventAt { get; set; }

    public int Sessions { get; set; }
    public long SecondsPlayed { get; set; }
    public int Messages { get; set; }

    /// <summary>Lines in the events file, so it can be compacted without being counted each time.</summary>
    public int EventCount { get; set; }

    /// <summary>The last time this player was seen: leaving, joining, or doing anything at all.</summary>
    [JsonIgnore]
    public DateTime? LastSeen => Max(Max(LastLeave, LastJoin), LastEventAt);

    internal static DateTime? Max(DateTime? a, DateTime? b) =>
        a is null ? b : b is null ? a : (a > b ? a : b);

    public PlayerRecord Copy() => (PlayerRecord)MemberwiseClone();

    /// <summary>Adds one thing the player did to what is known about them.</summary>
    internal void Apply(PlayerEventKind kind, DateTime at)
    {
        if (FirstSeen is null || at < FirstSeen) FirstSeen = at;

        switch (kind)
        {
            case PlayerEventKind.Join:
                // A join with a session still open means the leave was never seen (a crash, a log cut
                // short). Count it up to the last thing that player did, not up to now.
                if (OpenSince is { } open) AddPlayed(open, LastEventAt ?? open);
                OpenSince = at;
                Sessions++;
                LastJoin = Max(LastJoin, at);
                break;
            case PlayerEventKind.Leave:
                if (OpenSince is { } start) AddPlayed(start, at);
                OpenSince = null;
                LastLeave = Max(LastLeave, at);
                break;
            case PlayerEventKind.Chat:
                Messages++;
                break;
        }

        LastEventAt = Max(LastEventAt, at);
    }

    /// <summary>Ends the session in progress, if there is one.</summary>
    /// <param name="atUtc">When it ended; null means the player's last event.</param>
    internal void CloseSession(DateTime? atUtc)
    {
        if (OpenSince is not { } since) return;
        var end = atUtc ?? LastEventAt ?? since;
        AddPlayed(since, end);
        LastLeave = Max(LastLeave, end);
        OpenSince = null;
    }

    private void AddPlayed(DateTime from, DateTime to)
    {
        if (to > from) SecondsPlayed += (long)(to - from).TotalSeconds;
    }
}

/// <summary>One event as it is stored and shown.</summary>
public sealed record StoredEvent(DateTime At, PlayerEventKind Kind, string? Text);
