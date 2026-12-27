using System.Net.Sockets;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>What the player's Minecraft is doing with the world a stopped server shares with it.</summary>
/// <param name="InGame">Whether it is open there.</param>
/// <param name="LanPort">Where the game takes other players, or null while it takes none.</param>
public readonly record struct SharedWorldUse(bool InGame, int? LanPort)
{
    /// <summary>Nobody has it: the server may start.</summary>
    public static readonly SharedWorldUse Free = new(false, null);
}

/// <summary>
/// Notices, while a server that shares the player's world (<see cref="SharedWorld"/>) is stopped, that
/// the world was opened in the game, and that it was opened to LAN.
/// </summary>
/// <remarks>
/// The network is only listened to while the world is open somewhere, which is asked every
/// two seconds. It must not run while the server does, which holds the world just the same.
/// </remarks>
internal sealed class SharedWorldWatch : IDisposable
{
    /// <summary>Longer than the game's second and a half between announcements, so that one always fits.</summary>
    private readonly TimeSpan _poll;

    /// <summary>Several announcements missed in a row: it is no longer open to LAN.</summary>
    private TimeSpan SilenceIsClosed => _poll * 4;

    private readonly ServerConfig _config;
    private readonly Action<SharedWorldUse, CancellationToken> _changed;
    private readonly Func<LanAnnouncements> _lan;
    private CancellationTokenSource? _cts;

    /// <param name="config">The server.</param>
    /// <param name="changed">Told each change, on a thread of the pool. The token says whether it is still
    /// worth anything by the time somebody looks: it was for a watch that has been stopped, or it was not.</param>
    /// <param name="lan">What it hears with; a test gives one that needs no network.</param>
    /// <param name="poll">How often it asks; a test does not wait as long.</param>
    public SharedWorldWatch(ServerConfig config, Action<SharedWorldUse, CancellationToken> changed, Func<LanAnnouncements>? lan = null, TimeSpan? poll = null)
    {
        _poll = poll ?? TimeSpan.FromSeconds(2);
        _config = config;
        _changed = changed;
        _lan = lan ?? (() => new LanAnnouncements());
    }

    /// <summary>Starts watching, from "nobody has it". Nothing happens when it already was.</summary>
    public void Start()
    {
        if (_cts is not null) return;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _ = Task.Run(() => WatchAsync(ct), CancellationToken.None);
    }

    /// <summary>Stops watching.</summary>
    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    public void Dispose() => Stop();

    private async Task WatchAsync(CancellationToken ct)
    {
        using var lan = _lan();   // one for each run: the last one may still be letting go of its own
        var last = SharedWorldUse.Free;
        var noted = false;
        var heardAt = DateTime.MinValue;
        var joinedAt = DateTime.UtcNow;
        int? port = null;
        string? name = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var now = SharedWorldUse.Free;
                if (SharedWorld.FolderOf(_config) is { } folder && SinglePlayerWorldReader.IsOpen(folder))
                {
                    name ??= SinglePlayerWorldReader.LevelNameOf(folder);
                    try
                    {
                        if (await HearAboutAsync(lan, name, ct) is { } heard) (port, heardAt) = (heard, DateTime.UtcNow);
                    }
                    catch (SocketException ex)
                    {
                        if (!noted) Safe.Note("SharedWorld", "Could not listen for worlds opened to LAN", ex);
                        noted = true;
                        lan.Close();
                        await Task.Delay(_poll, ct);
                    }

                    if (DateTime.UtcNow - heardAt > SilenceIsClosed)
                    {
                        port = null;
                        // Joined again now and then: a card that came up since would otherwise never be heard.
                        if (DateTime.UtcNow - joinedAt > SilenceIsClosed * 2)
                        {
                            joinedAt = DateTime.UtcNow;
                            lan.Close();
                        }
                    }
                    // Asked again: the wait above is long enough for the player to have left.
                    if (SinglePlayerWorldReader.IsOpen(folder)) now = new SharedWorldUse(true, port);
                }
                else await Task.Delay(_poll, ct);

                if (!now.InGame)
                {
                    (port, name, heardAt) = (null, null, DateTime.MinValue);
                    lan.Close();
                }
                if (now == last || ct.IsCancellationRequested) continue;
                last = now;
                _changed(now, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // stopped
        }
        catch (Exception ex)
        {
            Safe.Note("SharedWorld", "Stopped watching the shared world of " + _config.Name, ex);
        }
    }

    /// <summary>The port announced for the world called <paramref name="name"/> within one turn.</summary>
    private async Task<int?> HearAboutAsync(LanAnnouncements lan, string? name, CancellationToken ct)
    {
        var until = DateTime.UtcNow + _poll;
        while (until - DateTime.UtcNow is { Ticks: > 0 } left)
        {
            if (await lan.HearAsync(left, ct) is not { } heard) return null;
            if (name is not null && heard.IsAbout(name))
            {
                // Heard at once and not after the whole wait, but the next question still takes its time.
                await Task.Delay(_poll / 2, ct);
                return heard.Port;
            }
        }
        return null;
    }
}
