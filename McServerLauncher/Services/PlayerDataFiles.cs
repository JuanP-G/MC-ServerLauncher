using System.IO;

namespace McServerLauncher.Services;

/// <summary>What Minecraft keeps about a player, one file of each.</summary>
public enum PlayerDataKind { Stats, Advancements, State }

/// <summary>Where a world keeps its files about a player.</summary>
/// <remarks>
/// From 26.1 all of them are under <c>players/</c>; before, each kind had a folder of its own in the
/// world. Both are looked in, the newer first, since a world that was updated can have the two.
/// </remarks>
internal static class PlayerDataFiles
{
    private static (string New, string Old, string Extension) FoldersOf(PlayerDataKind kind) => kind switch
    {
        PlayerDataKind.Stats => ("stats", "stats", ".json"),
        PlayerDataKind.Advancements => ("advancements", "advancements", ".json"),
        _ => ("data", "playerdata", ".dat")
    };

    /// <summary>The files of this kind that exist for a player, the one to believe first.</summary>
    public static IEnumerable<string> Of(string serverFolder, string? uuid, PlayerDataKind kind)
    {
        if (string.IsNullOrWhiteSpace(uuid) || !Guid.TryParse(uuid, out var id)) return [];
        var file = id.ToString("D") + FoldersOf(kind).Extension;
        return Folders(serverFolder, kind).Select(folder => Path.Combine(folder, file)).Where(File.Exists);
    }

    /// <summary>Everybody's file of this kind, once per player.</summary>
    public static IReadOnlyList<string> All(string serverFolder, PlayerDataKind kind)
    {
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in Folders(serverFolder, kind))
        {
            try
            {
                foreach (var path in Directory.EnumerateFiles(folder, "*" + FoldersOf(kind).Extension))
                    if (Guid.TryParse(Path.GetFileNameWithoutExtension(path), out _))
                        byName.TryAdd(Path.GetFileName(path), path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // No such folder in this version, or not ours to read.
            }
        }
        return byName.Values.ToList();
    }

    /// <summary>A file the server may be writing at this moment, or null.</summary>
    public static string? ReadText(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch
        {
            return null;
        }
    }

    private static string[] Folders(string serverFolder, PlayerDataKind kind)
    {
        var props = new ServerPropertiesService().Read(Path.Combine(serverFolder, "server.properties"));
        var world = Path.Combine(serverFolder, WorldLayout.WorldNameIn(serverFolder, props));
        var (now, before, _) = FoldersOf(kind);
        return [Path.Combine(world, "players", now), Path.Combine(world, before)];
    }
}
