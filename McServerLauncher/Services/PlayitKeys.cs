namespace McServerLauncher.Services;

/// <summary>
/// The keys this machine can talk to Playit with: the agent the app runs itself (set from the
/// settings) and the one the user installed, read from its <c>playit.toml</c>.
/// </summary>
public static class PlayitKeys
{
    // App-wide per-user agent secret key from the partner setup-code flow. When set, it is the
    // credential used for all Playit API calls (reads and writes), superseding playit.toml.
    private static string? AgentKey;

    /// <summary>
    /// Sets (or clears) the per-user agent secret key used for all Playit API auth. Called once at
    /// startup from settings and again after the setup-code flow mints a new key. Drops the shared
    /// tunnel cache so the next refresh uses the new credential.
    /// </summary>
    public static void SetAgentKey(string? agentSecretKey)
    {
        lock (SecretLock) { AgentKey = string.IsNullOrWhiteSpace(agentSecretKey) ? null : agentSecretKey; }
        PlayitTunnelCache.Invalidate();
    }

    /// <summary>The key of the agent the app runs itself, or null.</summary>
    internal static string? App
    {
        get { lock (SecretLock) { return AgentKey; } }
    }

    // The copy the user let the app keep of the installed Playit's key (see PlayitInstalledKey).
    private static string? InstalledKey;

    /// <summary>Sets (or clears) the copy of the installed Playit's key, for when its file cannot be read.</summary>
    public static void SetInstalledKey(string? key)
    {
        lock (SecretLock)
        {
            InstalledKey = string.IsNullOrWhiteSpace(key) ? null : key;
            SecretReadAtUtc = DateTime.MinValue;
        }
        PlayitTunnelCache.Invalidate();
    }

    /// <summary>The key file of the installed Playit's service.</summary>
    internal static string ServiceFile => TomlPaths[0];

    private static readonly string[] TomlPaths =
    {
        // The service's own comes first (see CanReadServiceKey).
        OperatingSystem.IsLinux()
            ? "/etc/playit/playit.toml"
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "playit_gg",
                "playit.toml"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "playit_gg",
            "playit.toml"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "playit_gg",
            "playit.toml"),
    };

    // Every ServerViewModel used to re-read playit.toml from disk on each tunnel refresh; the key
    // almost never changes (only when the user re-installs the agent), so a short TTL removes the
    // repeated file I/O while still picking up a new install quickly.
    private static readonly object SecretLock = new();
    private static string? CachedSecret;
    private static DateTime SecretReadAtUtc = DateTime.MinValue;
    private static readonly TimeSpan SecretTtl = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Reads the (read-only) secret_key from playit.toml (cached ~30 s). Null if not found.
    /// </summary>
    public static string? ReadSecretKey()
    {
        lock (SecretLock)
        {
            if (DateTime.UtcNow - SecretReadAtUtc < SecretTtl)
                return CachedSecret;
        }

        var value = ReadSecretKeyUncached();
        lock (SecretLock)
        {
            CachedSecret = value;
            SecretReadAtUtc = DateTime.UtcNow;
        }
        return value;
    }

    /// <summary>
    /// Whether this user can read the key of the installed Playit's service, and not just one left in
    /// their own folder, which may be an older agent's.
    /// </summary>
    internal static bool CanReadServiceKey() => !string.IsNullOrWhiteSpace(KeyIn(TomlPaths[..1]));

    private static string? ReadSecretKeyUncached()
    {
        string? copy;
        lock (SecretLock) { copy = InstalledKey; }
        return InstalledFrom(TomlPaths[0], copy, TomlPaths[1..]);
    }

    /// <summary>
    /// The installed agent's key: from its service's file, else the copy the app keeps, else a file in the
    /// user's folder, which may be an older agent's.
    /// </summary>
    internal static string? InstalledFrom(string serviceFile, string? copy, IEnumerable<string> userFiles) =>
        KeyIn([serviceFile]) is { Length: > 0 } own ? own : copy ?? KeyIn(userFiles);

    /// <summary>The first key found in these files, skipping those that are not there or cannot be read.</summary>
    internal static string? KeyIn(IEnumerable<string> files)
    {
        foreach (var path in files)
        {
            try
            {
                if (!File.Exists(path)) continue;
                if (KeyOf(File.ReadAllLines(path)) is { } key) return key;
            }
            catch { /* try the next path */ }
        }
        return null;
    }

    /// <summary>The key in the lines of a <c>playit.toml</c>, or null.</summary>
    internal static string? KeyOf(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            var t = line.Trim();
            if (!t.StartsWith("secret_key", StringComparison.OrdinalIgnoreCase)) continue;
            var idx = t.IndexOf('=');
            if (idx > 0) return t[(idx + 1)..].Trim().Trim('"');
        }
        return null;
    }

    /// <summary>
    /// Every key this machine can read the account with: the app's own agent and the one the user
    /// installed, without repeats.
    /// </summary>
    /// <remarks>
    /// <c>/agents/rundata</c> answers for one agent only, so a tunnel made on the other agent is not
    /// in it. The tunnels screen has always asked both; the server cards and the tunnel creation asked
    /// only one (the app's agent when it is connected), so a server whose tunnel sat on the other
    /// agent showed "no tunnel" and had a second one made for it on every start.
    /// </remarks>
    public static IReadOnlyList<string> Known()
    {
        string? app;
        lock (SecretLock) { app = AgentKey; }
        return Distinct(app, ReadSecretKey());
    }

    /// <summary>The keys that are not blank, each once, in the order given.</summary>
    internal static IReadOnlyList<string> Distinct(params string?[] keys) =>
        keys.Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k!).Distinct().ToList();
}
