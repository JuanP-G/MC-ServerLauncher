using System.IO;

namespace McServerLauncher.Services;

/// <summary>
/// The little the app needs from <c>server.toml</c>, the file a Horizon server is configured with.
/// </summary>
/// <remarks>
/// Horizon writes <c>server.properties</c> from this file before every start, so a value changed in
/// that one is lost: the app reads here and does not write there. Read-only, with the same plain
/// <c>key = value</c> reader as <see cref="PumpkinConfig"/>; changes go through Horizon's own
/// <c>config set</c> or through the file.
/// </remarks>
public static class HorizonConfig
{
    /// <summary>The file's name, in the server's folder.</summary>
    public const string FileName = "server.toml";

    /// <summary>The path of <c>server.toml</c> in a server folder.</summary>
    public static string PathIn(string folder) => Path.Combine(folder, FileName);

    /// <summary>
    /// Whether <paramref name="folder"/> is a Horizon server's. A <c>server.toml</c> alone is not
    /// enough, the name is too common: it has to say where the game files are, as Horizon's does.
    /// </summary>
    public static bool IsServerFolder(string? folder) =>
        !string.IsNullOrEmpty(folder) && PumpkinConfig.Read(PathIn(folder)).ContainsKey("engine.resources");

    /// <summary>Whether <c>server.toml</c> answers for the <c>server.properties</c> at this path.</summary>
    public static bool StandsInFor(string propertiesPath) =>
        string.Equals(Path.GetFileName(propertiesPath), "server.properties", StringComparison.OrdinalIgnoreCase)
        && IsServerFolder(Path.GetDirectoryName(propertiesPath));

    /// <summary>What <c>server.toml</c> says, under the names <c>server.properties</c> uses.</summary>
    public static Dictionary<string, string> ReadAsProperties(string folder)
    {
        var toml = PumpkinConfig.Read(PathIn(folder));
        string Of(string key, string fallback) =>
            toml.TryGetValue(key, out var value) && value.Length > 0 ? value : fallback;

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["server-port"] = Of("server.port", "25565"),
            ["server-ip"] = Of("server.bind", string.Empty),
            ["motd"] = Of("server.motd", "A Minecraft Server"),
            ["max-players"] = Of("server.max_players", "20"),
            ["white-list"] = Of("server.whitelist", "true"),
            ["online-mode"] = Of("server.online_mode", "true"),
            [ServerPropertiesService.LevelNameKey] = Of("world.name", ServerPropertiesService.DefaultLevelName),
        };
    }
}
