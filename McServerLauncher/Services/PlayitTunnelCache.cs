namespace McServerLauncher.Services;

/// <summary>The one list of the account's tunnels that every caller shares for a few seconds.</summary>
internal static class PlayitTunnelCache
{
    // Every ServerViewModel refreshes its tunnel address every ~30 s; with N servers that used to
    // mean N identical HTTP calls to api.playit.gg returning the same data. One shared, throttled
    // fetch serves them all: the first caller inside the TTL window pays the request, the rest
    // await the same task and just filter by their port.
    private static readonly object TunnelCacheLock = new();
    private static Task<List<PlayitTunnel>>? TunnelFetch;
    private static DateTime TunnelFetchAtUtc = DateTime.MinValue;
    internal static readonly TimeSpan TunnelCacheTtl = TimeSpan.FromSeconds(25);

    /// <summary>
    /// Whether a caller has to ask the API, or can be served the list the last one fetched.
    /// </summary>
    /// <remarks>
    /// Pulled out of <see cref="GetAsync"/> so the arithmetic can be tested against
    /// the retry delays the app actually uses: with a 25-second window and a burst at +2, +5, +10,
    /// +18 and +31 seconds, three of those five attempts used to be answered out of the cache — and
    /// what the cache was holding was the empty list the first attempt got back, before playit had
    /// published anything. That is why an address the API had been serving for twenty seconds could
    /// still be missing from the panel.
    /// </remarks>
    /// <param name="fresh">The caller wants the API asked whatever the window says.</param>
    /// <param name="lastFetchUtc">When the cached list was fetched. <c>MinValue</c> if never.</param>
    /// <param name="nowUtc">Now, passed in so the arithmetic can be tested without waiting.</param>
    internal static bool ShouldFetchTunnels(bool fresh, DateTime lastFetchUtc, DateTime nowUtc) =>
        fresh || nowUtc - lastFetchUtc >= TunnelCacheTtl;

    /// <summary>
    /// Asks the account for its tunnels through every key and puts the answers together, or fails
    /// if there is nothing to ask with or an answer is missing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Fails rather than answering with an empty list, and that difference is the point. Without a
    /// key this used to return no tunnels — which the shared fetch passed on as "the account has
    /// none" — and <see cref="PlayitApiService.GetUdpTunnelPortsAsync"/> promises precisely that those two are never
    /// confused: picking a Bedrock port on the belief that the account holds no UDP tunnels is how
    /// a new server silently adopts an existing one. A failure here reaches the callers as null,
    /// which is what "could not ask" is supposed to look like.
    /// </para>
    /// <para>
    /// The same goes for a key that cannot be reached: a list put together from some of the agents
    /// would say "no tunnel" about one that lives on the rest. The one exception is a key Playit
    /// refuses (an agent the user removed, a stale <c>playit.toml</c>): it cannot be holding anything
    /// this app could read, so it is left out as long as another key answered.
    /// </para>
    /// </remarks>
    internal static async Task<List<PlayitTunnel>> FetchFromEveryKeyAsync(
        IReadOnlyList<string> keys, Func<string, Task<List<PlayitTunnel>>> fetch)
    {
        if (keys.Count == 0)
            throw new InvalidOperationException("No playit key to ask the account with.");

        var answers = await Task.WhenAll(keys.Select(async key =>
        {
            try { return (Tunnels: (List<PlayitTunnel>?)await fetch(key), Refused: (Exception?)null); }
            catch (PlayitApiException ex) when (ex.IsAuthError) { return (null, ex); }
        }));

        if (answers.All(a => a.Tunnels is null))
            throw answers[0].Refused!;

        var merged = new List<PlayitTunnel>();
        foreach (var tunnel in answers.Where(a => a.Tunnels is not null).SelectMany(a => a.Tunnels!))
            if (string.IsNullOrEmpty(tunnel.Id) || merged.All(t => t.Id != tunnel.Id))
                merged.Add(tunnel);
        return merged;
    }

    /// <summary>The list every caller inside the window shares, or null when it could not be had.</summary>
    /// <param name="start">Asks the API; only run when the cached list is too old.</param>
    /// <param name="ct">Cancels this caller's wait; the shared fetch outlives it.</param>
    /// <param name="fresh">
    /// Asks the API even inside the cache window. For the handful of lookups that follow the user
    /// creating a tunnel: the cache exists so that N servers polling every 30 seconds do not make N
    /// identical calls, and five calls behind one click is not the traffic it was written to
    /// prevent. Without this the retries were mostly answered by the empty list the first one
    /// cached, so the burst was a burst in name only.
    /// </param>
    public static async Task<List<PlayitTunnel>?> GetAsync(
        Func<Task<List<PlayitTunnel>>> start, CancellationToken ct, bool fresh = false)
    {
        Task<List<PlayitTunnel>> fetch;
        lock (TunnelCacheLock)
        {
            // A failed fetch also stays cached until the TTL expires: no point hammering the API
            // when it's down; the next window retries naturally.
            if (TunnelFetch is null ||
                ShouldFetchTunnels(fresh, TunnelFetchAtUtc, DateTime.UtcNow))
            {
                TunnelFetchAtUtc = DateTime.UtcNow;
                TunnelFetch = start(); // detached from any single caller's ct
            }
            fetch = TunnelFetch;
        }

        try { return await fetch.WaitAsync(ct); }
        catch { return null; }
    }

    /// <summary>Drops the shared tunnel cache (called after creating/deleting a tunnel).</summary>
    internal static void Invalidate()
    {
        lock (TunnelCacheLock)
        {
            TunnelFetch = null;
            TunnelFetchAtUtc = DateTime.MinValue;
        }
    }
}
