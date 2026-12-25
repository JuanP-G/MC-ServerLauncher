using System.Globalization;
using System.Text;
using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// A server that has no world of its own: it opens the very folder the player's Minecraft has it in.
/// </summary>
/// <remarks>
/// <para>
/// Asked for, never the default. It works by giving <c>level-name</c> the folder's whole path, which was
/// tried on real servers: Vanilla 1.21.11 and 26.4.1, and Fabric. A link inside the server's folder does
/// not do, since 26.4.1 refuses to start on one.
/// </para>
/// <para>
/// The game and a server cannot have a world open at once, and a server of another version would convert
/// it, so both are asked before every start and not only when the server is made. Paper and Purpur are
/// left out: they move the Nether and the End to where the game no longer finds them.
/// </para>
/// </remarks>
internal static class SharedWorld
{
    // ---------------------------------------------------------------- making one

    /// <summary>Why this world cannot be shared with a server like this one, or null when it can.</summary>
    /// <param name="world">The world, as it was read.</param>
    /// <param name="type">What the server would run.</param>
    /// <param name="version">Its Minecraft version, or null when none is picked yet.</param>
    public static string? WhyNot(SinglePlayerWorld world, ServerType type, string? version)
    {
        // There the app cannot ask whether the game has a world open, and two at once would damage it.
        if (OperatingSystem.IsMacOS()) return Localizer.Get("Shared_NotOnMac");
        if (!Directory.Exists(world.Path)) return Localizer.Get("Shared_NotAZip");
        if (ServerTypeCatalog.IsPluginBased(type) || ServerTypeCatalog.IsNative(type))
            return Localizer.Format("Shared_NotThisTypeFmt", ServerTypeCatalog.For(type).DisplayName);
        if (world.VersionName is not { } own || world.DataVersion is null) return Localizer.Get("Shared_NoVersion");
        return version is not null && !IsVersion(own, version) ? Localizer.Format("Shared_SameVersionFmt", own) : null;
    }

    /// <summary>The folder as <c>server.properties</c> has to say it.</summary>
    /// <remarks>
    /// With <c>/</c>, since a <c>\</c> there escapes the next character. And with every letter outside
    /// ASCII written as <c>\uXXXX</c>: older versions read the file as Latin-1 and newer ones as UTF-8.
    /// </remarks>
    public static string LevelNameFor(string worldFolder)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(worldFolder));
        if (Path.DirectorySeparatorChar == '\\') path = path.Replace('\\', '/');

        var text = new StringBuilder(path.Length);
        foreach (var c in path)
        {
            if (c == '\\') text.Append(@"\\");
            else if (c < 0x20 || c > 0x7E) text.Append(@"\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            else text.Append(c);
        }
        return text.ToString();
    }

    // ---------------------------------------------------------------- having one

    /// <summary>
    /// The player's own world folder this server opens, or null when it has a world of its own.
    /// </summary>
    /// <remarks>
    /// Both have to say so: that the app made it like this, and that <c>level-name</c> still points there.
    /// A server whose file somebody changed since is using another world, and none of this is about it.
    /// </remarks>
    public static string? FolderOf(ServerConfig config, string levelName)
    {
        if (string.IsNullOrEmpty(config.SharedWorldFolder)) return null;
        try
        {
            var shared = Path.TrimEndingDirectorySeparator(Path.GetFullPath(config.SharedWorldFolder));
            var opened = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(config.FolderPath, levelName)));
            return string.Equals(shared, opened, FilePaths.Comparison) ? shared : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;   // characters the platform rejects: not a folder at all
        }
    }

    /// <summary>The same, reading <c>level-name</c> from the server's folder.</summary>
    public static string? FolderOf(ServerConfig config) =>
        string.IsNullOrEmpty(config.SharedWorldFolder) ? null
            : FolderOf(config, ServerPropertiesService.GetLevelName(new ServerPropertiesService().Read(config.PropertiesPath)));

    /// <summary>
    /// Whether something has the world open while the server is stopped: the game, then, or another server.
    /// Never ask it while the server runs, since it holds the same lock.
    /// </summary>
    public static bool IsOpenElsewhere(ServerConfig config) =>
        FolderOf(config) is { } folder && SinglePlayerWorldReader.IsOpen(folder);

    /// <summary>Why the server must not start now, or null when it can, or has a world of its own.</summary>
    public static string? ProblemOf(ServerConfig config)
    {
        if (FolderOf(config) is not { } folder) return null;
        if (!File.Exists(Path.Combine(folder, "level.dat"))) return Localizer.Format("Shared_GoneFmt", folder);
        if (SinglePlayerWorldReader.IsOpen(folder)) return Localizer.Get("Shared_InUse");

        var world = SinglePlayerWorldReader.Read(folder);
        if (world.ProblemText is { } problem) return problem;
        if (WhyNot(world, config.Type, version: null) is { } refused) return refused;
        // Newer, and the server would damage it; older, and it would convert it under the player's feet.
        return IsVersion(world.VersionName!, config.GameVersion) ? null
            : Localizer.Format("Shared_VersionMovedFmt", world.VersionName, config.GameVersion,
                Localizer.Get("Configure"), Localizer.Get("Sset_Loader"));
    }

    /// <summary>
    /// The last thing before the server opens the world: asks again whether it is free, and hands over
    /// what the game left where a server does not look.
    /// </summary>
    /// <remarks>
    /// Asked again because the backup made in between can take minutes. And after that backup on purpose:
    /// up to 1.21.11 this moves the player inside the person's own <c>level.dat</c>.
    /// </remarks>
    /// <exception cref="UserFacingException">Something opened the world meanwhile.</exception>
    public static void HandOver(ServerConfig config)
    {
        if (FolderOf(config) is not { } folder) return;
        if (SinglePlayerWorldReader.IsOpen(folder)) throw new UserFacingException(Localizer.Get("Shared_InUse"));

        var world = SinglePlayerWorldReader.Read(folder);
        // Only the game puts the player there, and this takes them out each time: so when they are there,
        // it is from the last time the world was played in the game, and newer than the player's file.
        WorldOwnerFile.Write(folder, world, newest: true);

        // A server imposes the rules of its server.properties on the world. If the player changed them in
        // the game since it last ran, theirs are the newer ones.
        if (PlayedInTheGameSince(config.FolderPath, folder))
            new ServerPropertiesService().Update(config.PropertiesPath, WorldSettings.ToProperties(world, config.GameVersion));
    }

    /// <summary>Whether the world was saved after the server's log was last written, so not by the server.</summary>
    private static bool PlayedInTheGameSince(string serverFolder, string worldFolder)
    {
        var log = Path.Combine(serverFolder, "logs", "latest.log");
        return !File.Exists(log)
            || File.GetLastWriteTimeUtc(Path.Combine(worldFolder, "level.dat")) > File.GetLastWriteTimeUtc(log);
    }

    /// <summary>Whether a world's version name and the id of one in Mojang's list are the same version.</summary>
    private static bool IsVersion(string worldVersion, string id) =>
        WorldVersionOrder.Find(worldVersion, [new MinecraftVersion { Id = id }]) is not null;
}
