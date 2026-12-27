namespace McServerLauncher.Services;

/// <summary>
/// What the app has to know about a folder that holds Mojang's Bedrock Dedicated Server.
/// </summary>
/// <remarks>
/// It keeps a <c>server.properties</c> like a Java server, and that is where the likeness ends: the
/// name is <c>server-name</c> and not <c>motd</c>, the guest list is <c>allow-list</c> and
/// <c>allowlist.json</c>, and the world is in <c>worlds/&lt;level-name&gt;</c>. Told by its files
/// rather than by the server's type, because half of the code that needs to know is handed a folder.
/// </remarks>
internal static class BedrockServer
{
    /// <summary>What the server program is called on this system.</summary>
    internal static string ExecutableName =>
        OperatingSystem.IsWindows() ? WindowsExecutable : LinuxExecutable;

    private const string WindowsExecutable = "bedrock_server.exe";
    private const string LinuxExecutable = "bedrock_server";

    /// <summary>A file every build ships and no other server has: it survives a missing program.</summary>
    private const string Guide = "bedrock_server_how_to.html";

    /// <summary>The folder, inside the server's, that holds every world.</summary>
    internal const string WorldsFolder = "worlds";

    /// <summary>The world's name when <c>server.properties</c> sets no <c>level-name</c>.</summary>
    internal const string DefaultLevelName = "Bedrock level";

    /// <summary>The port it listens on unless told otherwise, TCP and UDP alike.</summary>
    internal const int DefaultPort = 19132;

    /// <summary>The player limit of the <c>server.properties</c> it ships with.</summary>
    internal const int DefaultMaxPlayers = 10;

    /// <summary>The key the server's name is kept under: what players see in their list.</summary>
    internal const string NameKey = "server-name";

    /// <summary>The name it shows until it is given one.</summary>
    internal const string DefaultName = "Dedicated Server";

    /// <summary>The key that says only the people on the guest list may join.</summary>
    internal const string GuestListKey = "allow-list";

    /// <summary>The address it tells players outside the network to send the game to.</summary>
    internal const string PublicAddressKey = "server-public-ip";

    /// <summary>The UDP ports the game travels through; the server's port unless it says otherwise.</summary>
    internal const string UdpPortsKey = "server-udp-ports";

    /// <summary>The file the guest list is in.</summary>
    internal const string GuestListFile = "allowlist.json";

    /// <summary>What to type so that it keeps the identity it made up, instead of a new one each start.</summary>
    internal const string SaveIdentityCommand = "serveridentity save";

    /// <summary>The folder with the key of its identity, which is private: never shown, logged or sent.</summary>
    private const string IdentityFolder = "keys";

    private const string IdentityFile = "server_identity_key.pem";

    /// <summary>Whether the server in <paramref name="folder"/> has an identity that outlives a restart.</summary>
    internal static bool HasIdentity(string folder) =>
        File.Exists(Path.Combine(folder, IdentityFolder, IdentityFile));

    /// <summary>What it exits with when it refuses its own configuration.</summary>
    internal const int ConfigurationRefused = 2;

    /// <summary>Whether <paramref name="folder"/> holds a Bedrock server.</summary>
    internal static bool IsServerFolder(string? folder) =>
        !string.IsNullOrWhiteSpace(folder)
        && (File.Exists(Path.Combine(folder, WindowsExecutable))
            || File.Exists(Path.Combine(folder, LinuxExecutable))
            || File.Exists(Path.Combine(folder, Guide)));

    /// <summary>
    /// What to type in the console so that a running server follows <paramref name="changes"/> now.
    /// Only the settings it has a command for.
    /// </summary>
    internal static IEnumerable<string> CommandsFor(IReadOnlyDictionary<string, string> changes)
    {
        if (changes.TryGetValue("difficulty", out var difficulty)) yield return "difficulty " + difficulty;
        if (changes.TryGetValue("allow-cheats", out var cheats)) yield return "changesetting allow-cheats " + cheats;
        if (changes.ContainsKey(GuestListKey))
            yield return ServerPropertiesService.GetBool(changes, GuestListKey, fallback: true)
                ? "allowlist on"
                : "allowlist off";
    }

    /// <summary>
    /// Whether the server understands <paramref name="address"/> as its public one: numbers, not a name.
    /// </summary>
    /// <remarks>Checked here because it says nothing about one it does not, and nobody gets in.</remarks>
    internal static bool IsPublicAddress(string address) =>
        address.Length == 0
        || (System.Net.IPAddress.TryParse(address, out var ip)
            // "1.2" is an address to .NET and not to anybody else.
            && (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || ip.ToString() == address));

    /// <summary>
    /// Whether <paramref name="ports"/> is a port or a range, with the public one before a colon when it is
    /// another: <c>19132</c>, <c>29489:19132</c>, <c>21200-21300:19400-19500</c>.
    /// </summary>
    internal static bool IsUdpPorts(string ports)
    {
        var sides = ports.Split(':');
        var lengths = sides.Select(LengthOf).ToList();
        return sides.Length <= 2 && lengths.All(l => l > 0) && lengths.Distinct().Count() == 1;

        static int LengthOf(string side)
        {
            var ends = side.Split('-');
            if (ends.Length > 2 || !ends.All(e => int.TryParse(e, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 65535)) return 0;
            return int.Parse(ends[^1]) - int.Parse(ends[0]) + 1;
        }
    }

    /// <summary>A name <c>server.properties</c> accepts: no semicolon, which ends the value there.</summary>
    internal static string SafeName(string name) =>
        ServerPropertiesService.SanitizeValue(name).Replace(';', ' ').Trim();
}
