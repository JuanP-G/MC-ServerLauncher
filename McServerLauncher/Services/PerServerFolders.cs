using System.Collections.Concurrent;
using System.IO;

namespace McServerLauncher.Services;

/// <summary>
/// The <c>&lt;area&gt;\&lt;serverId&gt;\</c> layout the app keeps its own records about a server in,
/// outside the server's folder: one store per server, shared by everything that asks for it, and the
/// folders of servers that are gone deleted.
/// </summary>
internal sealed class PerServerFolders<TStore> where TStore : class
{
    private readonly ConcurrentDictionary<string, TStore> _open = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    /// <param name="area">The folder under the app's data that holds one folder per server.</param>
    public PerServerFolders(string area) => Root = AppPaths.In(area);

    /// <summary>Where every server's folder lives. Settable so tests can point it at a temp folder.</summary>
    public string Root { get; set; }

    /// <summary>The folder of one server, whether or not it exists.</summary>
    public string PathOf(string serverId) => Path.Combine(Root, serverId);

    /// <summary>The store for a server, built by <paramref name="open"/> the first time it is asked for.</summary>
    /// <remarks>
    /// Under a lock: <c>GetOrAdd</c> alone may build two for one server when two threads ask at once,
    /// and a store thrown away can keep a timer running and writing to the same files.
    /// </remarks>
    public TStore For(string serverId, Func<string, TStore> open)
    {
        var folder = PathOf(serverId);
        if (_open.TryGetValue(folder, out var store)) return store;
        lock (_gate)
            return _open.GetOrAdd(folder, open);
    }

    /// <summary>Whether a store has been opened for this server.</summary>
    public bool IsOpen(string serverId) => _open.ContainsKey(PathOf(serverId));

    /// <summary>Every store opened so far.</summary>
    public IEnumerable<TStore> Opened => _open.Values;

    /// <summary>
    /// Deletes the folders of servers that are no longer in the app. A removed server's id is never
    /// reused (adding it back gives it a new one), so what is left would only pile up for ever.
    /// </summary>
    /// <param name="liveServerIds">The servers that are still there.</param>
    /// <param name="mayDelete">For a folder of a server that is gone, whether it goes now.</param>
    public void DeleteOrphans(IEnumerable<string> liveServerIds, Func<string, bool>? mayDelete = null)
    {
        var live = liveServerIds.ToHashSet(StringComparer.Ordinal);
        DeleteWhere(folder => !live.Contains(Path.GetFileName(folder)) && (mayDelete?.Invoke(folder) ?? true));
    }

    /// <summary>Deletes every folder no store is open on: an open one empties itself.</summary>
    public void DeleteNotOpen() => DeleteWhere(folder => !_open.ContainsKey(folder));

    private void DeleteWhere(Func<string, bool> goes)
    {
        try
        {
            if (!Directory.Exists(Root)) return;
            foreach (var folder in Directory.EnumerateDirectories(Root))
            {
                if (!goes(folder)) continue;
                _open.TryRemove(folder, out _);
                Directory.Delete(folder, recursive: true);
            }
        }
        catch { /* best-effort: what is left is cleared next time */ }
    }
}
