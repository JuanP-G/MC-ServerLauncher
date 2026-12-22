using System.IO;

namespace McServerLauncher.Services;

/// <summary>
/// Reads and writes the server.properties file (key=value format, one per line).
/// Used to read values (e.g. the port) and to update them from the visual configuration screen.
/// </summary>
public class ServerPropertiesService
{
    /// <summary>The MOTD a server shows when <c>server.properties</c> sets none: Minecraft's own.</summary>
    public const string DefaultMotd = "A Minecraft Server";

    /// <summary>The player limit when <c>server.properties</c> sets none: Minecraft's own.</summary>
    public const int DefaultMaxPlayers = 20;

    /// <summary>The <c>view-distance</c> when <c>server.properties</c> sets none: Minecraft's own.</summary>
    public const int DefaultViewDistance = 10;

    /// <summary>The <c>simulation-distance</c> when <c>server.properties</c> sets none: Minecraft's own.</summary>
    public const int DefaultSimulationDistance = 10;

    /// <summary>
    /// Reads server.properties and returns a key→value dictionary.
    /// Returns empty if the file does not exist.
    /// </summary>
    /// <remarks>
    /// A Pumpkin server has no such file, and answers from its <c>pumpkin.toml</c> under the same
    /// key names: see <see cref="PumpkinConfig.ReadAsProperties"/>. That is what gives it a port
    /// everywhere one is asked for.
    /// </remarks>
    public Dictionary<string, string> Read(string propertiesPath)
    {
        // Before the file itself: Horizon rewrites it from server.toml at every start.
        if (HorizonConfig.StandsInFor(propertiesPath))
            return HorizonConfig.ReadAsProperties(Path.GetDirectoryName(propertiesPath)!);

        if (!File.Exists(propertiesPath) && PumpkinConfig.StandsInFor(propertiesPath))
            return PumpkinConfig.ReadAsProperties(Path.GetDirectoryName(propertiesPath)!);

        return ReadFile(propertiesPath);
    }

    /// <summary>The file's own <c>key=value</c> lines, whatever server it belongs to. Empty when it does not exist.</summary>
    internal static Dictionary<string, string> ReadFile(string propertiesPath)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(propertiesPath)) return result;

        foreach (var raw in File.ReadAllLines(propertiesPath))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            var idx = line.IndexOf('=');
            if (idx <= 0)
                continue;

            var key = line[..idx].Trim();
            var value = line[(idx + 1)..].Trim();
            result[key] = value;
        }

        return result;
    }

    /// <summary>A true/false value as the server reads it: only "true" is true, in any case.</summary>
    /// <param name="raw">What the file says, or null when the key is not there.</param>
    /// <param name="fallback">What an absent key means.</param>
    /// <remarks>
    /// Java's <c>Boolean.parseBoolean</c>, which is what the server calls: "yes" or "1" are false, so
    /// <c>online-mode=yes</c> is an offline server. The reads that each compared the text themselves
    /// had two readings — some took anything but "false" as true.
    /// </remarks>
    public static bool ParseBool(string? raw, bool fallback) =>
        raw is null ? fallback : raw.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);

    /// <summary>One true/false key of <paramref name="props"/>, see <see cref="ParseBool"/>.</summary>
    public static bool GetBool(IReadOnlyDictionary<string, string> props, string key, bool fallback) =>
        ParseBool(props.TryGetValue(key, out var raw) ? raw : null, fallback);

    /// <summary>One whole number of <paramref name="props"/>, or <paramref name="fallback"/> when the key is absent or is not one.</summary>
    public static int GetInt(IReadOnlyDictionary<string, string> props, string key, int fallback) =>
        props.TryGetValue(key, out var raw) && int.TryParse(raw, out var number) ? number : fallback;

    /// <summary>The key the world folder's name is kept under.</summary>
    public const string LevelNameKey = "level-name";

    /// <summary>The world folder name when <c>server.properties</c> sets no <c>level-name</c>.</summary>
    public const string DefaultLevelName = "world";

    /// <summary>The world folder's name, <c>level-name</c>, or <see cref="DefaultLevelName"/>.</summary>
    /// <remarks>
    /// The one place that says what the world is called: the backups, the seed, the player statistics
    /// and the "is there a world yet" check each had their own copy of this line. A blank value is
    /// the default, as it is for the server. It is only a name: a caller that deletes or replaces what it
    /// points at must still resolve it with <c>WorldBackupService.WorldFolderFor</c>.
    /// <para>
    /// Decoded as the server decodes it: some versions save a name such as a Russian one as
    /// <c>\uXXXX</c> escapes, and the folder on disk carries the real letters.
    /// </para>
    /// </remarks>
    public static string GetLevelName(IReadOnlyDictionary<string, string> props) =>
        props.TryGetValue(LevelNameKey, out var name) && !string.IsNullOrWhiteSpace(name)
            ? WorldSeed.Unescape(name.Trim())
            : DefaultLevelName;

    /// <summary>Returns the server port (server-port) or null if not found.</summary>
    public int? GetServerPort(string propertiesPath)
    {
        var props = Read(propertiesPath);
        if (props.TryGetValue("server-port", out var value) && int.TryParse(value, out var port))
            return port;
        return null;
    }

    /// <summary>
    /// Strips CR/LF from a value (or key) before it's embedded in the line-oriented
    /// server.properties format. Without this, a value containing "\n" (e.g. pasted into the MOTD
    /// or the server name) would inject arbitrary extra keys — say "enable-rcon=true" — into the
    /// file. Same idea as the player-name sanitization for stdin commands.
    /// </summary>
    public static string SanitizeValue(string value) => value.Replace("\r", "").Replace("\n", "");

    /// <summary>
    /// Updates the given keys in server.properties, preserving the rest of the lines,
    /// comments and order. New keys are appended at the end. Creates the file if it doesn't exist.
    /// Keys and values are sanitized (no CR/LF) so no input can inject extra lines.
    /// </summary>
    /// <remarks>
    /// A Horizon server's changes go to its <c>server.toml</c> instead, through Horizon's own
    /// <c>config set</c> (<see cref="HorizonConfig.Write(string, IDictionary{string, string})"/>): that is the file it starts from.
    /// </remarks>
    /// <exception cref="UserFacingException">
    /// The folder is a Pumpkin server's. Writing a <c>server.properties</c> there would create a
    /// file Pumpkin never reads, and from then on <see cref="Read"/> would answer from it instead
    /// of from the real configuration.
    /// </exception>
    public void Update(string propertiesPath, IDictionary<string, string> changes)
    {
        if (PumpkinConfig.StandsInFor(propertiesPath))
            throw new UserFacingException(Localization.Localizer.Get("Msg_PumpkinEditToml"));
        if (HorizonConfig.StandsInFor(propertiesPath))
        {
            HorizonConfig.Write(Path.GetDirectoryName(propertiesPath)!, changes);
            return;
        }

        var lines = File.Exists(propertiesPath)
            ? File.ReadAllLines(propertiesPath).ToList()
            : new List<string>();

        var remaining = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in changes)
            remaining[SanitizeValue(kv.Key)] = SanitizeValue(kv.Value);

        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].TrimStart();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                continue;

            var idx = lines[i].IndexOf('=');
            if (idx <= 0)
                continue;

            var key = lines[i][..idx].Trim();
            if (remaining.TryGetValue(key, out var value))
            {
                lines[i] = $"{key}={value}";
                remaining.Remove(key);
            }
        }

        foreach (var kv in remaining)
            lines.Add($"{kv.Key}={kv.Value}");

        // Through a temporary file, like every other file the app writes: cut the power halfway
        // through a direct write and the server is left with a truncated server.properties.
        AtomicTextFile.WriteIfChanged(propertiesPath,
            string.Concat(lines.Select(line => line + Environment.NewLine)));
    }
}
