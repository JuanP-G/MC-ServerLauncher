using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// Where a server's world is on disk and what belongs to it: the world folder, the dimension folders a
/// Bukkit server keeps beside it, and the files inside them that a copy takes.
/// </summary>
internal static class WorldLayout
{
    /// <summary>The sibling folders a Bukkit server keeps its other dimensions in.</summary>
    /// <remarks>
    /// Found on disk rather than decided by the server's type: a server converted away from Paper
    /// still has them, and a vanilla one never does, so "it is there" is the answer that is right in
    /// both cases.
    /// </remarks>
    internal static readonly string[] DimensionSuffixes = { "_nether", "_the_end" };

    /// <summary>
    /// Where the sibling dimensions go inside a zip: a folder no Minecraft writes, so the world's own
    /// files stay at the root and every zip made before this still restores the same.
    /// </summary>
    internal const string DimensionsRoot = ".mcserverlauncher-dimensions";

    /// <summary>
    /// Where the world a server's properties name is, relative to the server's folder.
    /// </summary>
    /// <remarks>
    /// The folder called <c>level-name</c> for a Java server, and that folder inside <c>worlds/</c> for
    /// a Bedrock one. Every reader of the world asks here, so that none looks for a Bedrock world
    /// beside the server's own files — or, restoring, puts one there. Still only a name, to be
    /// resolved with <see cref="WorldFolderFor(string, string)"/>: a Bedrock one that leads out of <c>worlds/</c> comes
    /// back as the server's folder itself, which that method refuses.
    /// </remarks>
    internal static string WorldNameIn(string serverFolder, IReadOnlyDictionary<string, string> props)
    {
        if (!BedrockServer.IsServerFolder(serverFolder)) return ServerPropertiesService.GetLevelName(props);

        var name = props.TryGetValue(ServerPropertiesService.LevelNameKey, out var level)
                   && !string.IsNullOrWhiteSpace(level)
            ? level.Trim()
            : BedrockServer.DefaultLevelName;
        return WorldFolderFor(Path.Combine(serverFolder, BedrockServer.WorldsFolder), name) is null
            ? "."
            : BedrockServer.WorldsFolder + "/" + name;
    }

    /// <summary>The sibling dimension folders of <paramref name="levelName"/> on disk.</summary>
    /// <remarks>
    /// None for a Bedrock server, which keeps every dimension inside the world: a folder there called
    /// like the world plus <c>_nether</c> is another world.
    /// </remarks>
    internal static IReadOnlyList<(string Suffix, string Folder)> DimensionsBeside(string serverFolder,
        string levelName)
    {
        var found = new List<(string, string)>();
        if (BedrockServer.IsServerFolder(serverFolder)) return found;
        foreach (var suffix in DimensionSuffixes)
        {
            if (WorldFolderFor(serverFolder, levelName + suffix) is { } folder && Directory.Exists(folder))
                found.Add((suffix, folder));
        }
        return found;
    }

    /// <summary>
    /// The world folder of a server: the player's own when it shares it with their game, which is the only
    /// one outside the server's folder that is accepted, or else what the check below says.
    /// </summary>
    internal static string? WorldFolderFor(ServerConfig config, string levelName) =>
        SharedWorld.FolderOf(config, levelName) ?? WorldFolderFor(config.FolderPath, levelName);

    /// <summary>
    /// The folder <paramref name="levelName"/> points at, or null when it is not a world folder
    /// this app may zip or replace.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>level-name</c> is a value from a file the app did not write — a server added from a folder
    /// someone downloaded, or a typo in the editor — and a restore deletes what it names,
    /// recursively. <c>Path.Combine</c> keeps nothing in: <c>.</c> is the server folder itself, with
    /// <c>backups/</c> and the very zip being restored inside it; <c>..</c> is the folder above; an
    /// absolute path throws the server folder away altogether.
    /// </para>
    /// <para>
    /// So the world has to resolve to a folder strictly inside the server's, and not inside
    /// <c>backups/</c>. Subfolders are fine — <c>worlds/survival</c> is a real layout.
    /// </para>
    /// </remarks>
    internal static string? WorldFolderFor(string serverFolder, string levelName)
    {
        string server, world;
        try
        {
            server = Path.TrimEndingDirectorySeparator(Path.GetFullPath(serverFolder));
            world = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(server, levelName)));
        }
        catch
        {
            return null;   // characters the platform rejects in a path: not a folder at all
        }

        var backups = Path.Combine(server, "backups");
        return IsInside(world, server) && !IsInside(world, backups) && !SamePath(world, backups)
            ? world
            : null;
    }

    /// <summary>Whether some folder of the server, the backups apart, is a generated world.</summary>
    internal static bool HoldsAWorld(string serverFolder)
    {
        try
        {
            if (BedrockServer.IsServerFolder(serverFolder))
                serverFolder = Path.Combine(serverFolder, BedrockServer.WorldsFolder);
            return Directory.Exists(serverFolder) && Directory.EnumerateDirectories(serverFolder).Any(dir =>
                !Path.GetFileName(dir).Equals("backups", StringComparison.OrdinalIgnoreCase)
                && File.Exists(Path.Combine(dir, "level.dat")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsInside(string path, string parent) =>
        path.StartsWith(parent + Path.DirectorySeparatorChar, FilePaths.Comparison);

    private static bool SamePath(string a, string b) => string.Equals(a, b, FilePaths.Comparison);

    /// <summary>The running server's claim on the world folder, never part of a backup.</summary>
    private const string SessionLock = "session.lock";

    /// <summary>
    /// Every file and folder of one world folder that belongs in a backup, by its name relative to
    /// the folder (with <c>/</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Without <c>session.lock</c>, and without a <see cref="DimensionsRoot"/> folder an older version
    /// of the app may have unpacked into the world when it restored a newer zip.
    /// </para>
    /// <para>
    /// Linked folders (junctions, symbolic links) are followed: somebody who moved <c>region</c> or a
    /// dimension to another disk still wants it in the copy. Except one that leads back to a folder
    /// being read, which would go round until the path was too long and fail the whole backup.
    /// </para>
    /// </remarks>
    internal static IEnumerable<(string Name, FileSystemInfo Entry)> WorldEntries(string folder)
    {
        var top = new DirectoryInfo(folder);
        return Walk(top, "", new List<string> { RealPath(top) });
    }

    /// <summary>One level of <see cref="WorldEntries"/> and what is below it.</summary>
    /// <param name="folder">The folder being read.</param>
    /// <param name="prefix">Its path inside the world, put in front of every name.</param>
    /// <param name="open">The real paths of the folders being read, from the top down to this one.</param>
    private static IEnumerable<(string Name, FileSystemInfo Entry)> Walk(DirectoryInfo folder, string prefix,
        List<string> open)
    {
        foreach (var entry in folder.EnumerateFileSystemInfos())
        {
            var name = prefix + entry.Name;
            if (string.Equals(name, SessionLock, StringComparison.OrdinalIgnoreCase)) continue;
            if (name == DimensionsRoot) continue;

            if (entry is not DirectoryInfo dir)
            {
                yield return (name, entry);
                continue;
            }

            var real = dir.LinkTarget is null ? Path.Combine(open[^1], dir.Name) : RealPath(dir);
            if (dir.LinkTarget is not null && open.Any(o => IsSameOrInside(o, real))) continue;

            yield return (name, entry);

            open.Add(real);
            foreach (var below in Walk(dir, name + "/", open)) yield return below;
            open.RemoveAt(open.Count - 1);
        }
    }

    /// <summary>Where a folder really is: the end of the chain when it is a link.</summary>
    private static string RealPath(DirectoryInfo dir) =>
        Path.TrimEndingDirectorySeparator(
            (dir.LinkTarget is null ? null : dir.ResolveLinkTarget(returnFinalTarget: true))?.FullName
            ?? dir.FullName);

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> or somewhere inside it.</summary>
    private static bool IsSameOrInside(string path, string folder)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(path, folder, comparison)
               || path.StartsWith(Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar,
                   comparison);
    }
}
