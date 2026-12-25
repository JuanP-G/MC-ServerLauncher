using System.Text.Json;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// Finds the worlds this computer's Minecraft has saved and says what each one is, only by reading.
/// </summary>
/// <remarks>
/// What is looked up, and in which version it moved, was read from the game's code and checked on real
/// worlds. The one that matters most is the owner: up to 1.21.11 their inventory and position are inside
/// <c>level.dat</c> (<c>Data.Player</c>), and from 26.1 there is only their id
/// (<c>singleplayer_uuid</c>), with the rest in <c>players/data</c>.
/// </remarks>
public static class SinglePlayerWorldReader
{
    /// <summary>The world format of 1.2, the oldest a server opens without converting it by hand.</summary>
    private const int AnvilFormat = 19133;

    private const int MaxPictureBytes = 1024 * 1024;

    /// <summary>Where Minecraft's own launcher keeps the worlds on this system.</summary>
    public static string DefaultSavesFolder()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var game = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft")
            : OperatingSystem.IsMacOS()
                ? Path.Combine(home, "Library", "Application Support", "minecraft")
                : Path.Combine(home, ".minecraft");
        return Path.Combine(game, "saves");
    }

    /// <summary>The worlds in <paramref name="savesFolder"/>, the last one played first.</summary>
    /// <remarks>A folder without a <c>level.dat</c> is not a world, and the game does not list it either.</remarks>
    public static IReadOnlyList<SinglePlayerWorld> List(string savesFolder)
    {
        if (!Directory.Exists(savesFolder)) return Array.Empty<SinglePlayerWorld>();

        var worlds = new List<SinglePlayerWorld>();
        foreach (var folder in Directory.EnumerateDirectories(savesFolder))
        {
            if (!File.Exists(Path.Combine(folder, "level.dat"))) continue;
            try
            {
                using var files = WorldFiles.OpenFolder(folder);
                worlds.Add(Read(files, folder));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // One world that cannot be read does not hide the others.
                worlds.Add(Unreadable(folder, Path.GetFileName(folder), WorldProblem.Unreadable));
            }
        }
        return worlds.OrderByDescending(w => w.LastPlayed ?? DateTimeOffset.MinValue)
            .ThenBy(w => w.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>What the world in a folder or a <c>.zip</c> is.</summary>
    /// <exception cref="UserFacingException">There is no world there, or it is not one that can be opened.</exception>
    public static SinglePlayerWorld Read(string path)
    {
        using var files = WorldFiles.Open(path);
        return Read(files, files.Folder ?? path);
    }

    internal static SinglePlayerWorld Read(WorldFiles files, string path)
    {
        NbtDocument? level;
        using (var stream = files.Get("level.dat")!.Open())
            level = NbtDocument.Read(stream);

        if (level?.Find("Data") is null)
            return Unreadable(path, files.Name, IsBedrock(files) ? WorldProblem.Bedrock : WorldProblem.Unreadable, files.Size);

        // Missing in worlds from before it existed, which are from before Anvil too.
        var format = level.Find("Data", "version")?.Number ?? 0;
        var (owner, ownerData) = OwnerOf(level, files);
        return new SinglePlayerWorld
        {
            Path = path,
            FolderName = files.Name,
            Name = level.Find("Data", "LevelName")?.Text is { } name && !string.IsNullOrWhiteSpace(name) ? name.Trim() : files.Name,
            Problem = format < AnvilFormat ? WorldProblem.TooOld
                : files.Folder is { } folder && IsOpen(folder) ? WorldProblem.InUse
                : WorldProblem.None,
            VersionName = level.Find("Data", "Version", "Name")?.Text,
            DataVersion = (int?)level.Find("Data", "DataVersion")?.Number,
            GameMode = (int)(level.Find("Data", "GameType")?.Number ?? 0),
            Difficulty = DifficultyOf(level),
            Hardcore = (level.Find("Data", "difficulty_settings", "hardcore") ?? level.Find("Data", "hardcore"))?.Number == 1,
            Cheats = level.Find("Data", "allowCommands")?.Number == 1,
            LastPlayed = LastPlayedOf(level),
            Loader = LoaderOf(level),
            Owner = owner,
            OwnerData = ownerData,
            OwnerName = owner is { } id ? NameOf(id, path) : null,
            PlayedOnAServer = files.BesideAServer || level.Find("Data", "Bukkit.Version") is not null,
            Size = files.Size,
            Picture = PictureOf(files)
        };
    }

    /// <summary>
    /// Whether Minecraft has the world open: it holds <c>session.lock</c> locked while it does.
    /// </summary>
    /// <remarks>
    /// On Windows the lock stops everybody from reading the file, so reading a byte is the question. On
    /// Linux it is only seen by who asks for one, and asking for a shared one leaves nothing behind. On
    /// macOS .NET cannot ask, so the answer is "no": what a copy taken there has is the check that the
    /// world did not change meanwhile.
    /// </remarks>
    internal static bool IsOpen(string worldFolder)
    {
        var path = Path.Combine(worldFolder, "session.lock");
        try
        {
            if (!File.Exists(path)) return false;
            using var file = WorldFiles.OpenShared(path);
            if (OperatingSystem.IsWindows()) file.ReadByte();
            else if (OperatingSystem.IsLinux())
            {
                file.Lock(0, 0);
                file.Unlock(0, 0);
            }
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;   // not readable is a different problem, and the copy will say so
        }
    }

    /// <summary>The name the player gave the world, without looking at the rest of it; null when it cannot be read.</summary>
    internal static string? LevelNameOf(string worldFolder)
    {
        try
        {
            using var stream = WorldFiles.OpenShared(Path.Combine(worldFolder, "level.dat"));
            return NbtDocument.Read(stream)?.Find("Data", "LevelName")?.Text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The path of a player's file inside a world, in the layout it has.</summary>
    internal static string PlayerFile(Guid player, bool newLayout) =>
        (newLayout ? "players/data/" : "playerdata/") + player.ToString("D") + ".dat";

    private static (Guid?, OwnerData) OwnerOf(NbtDocument level, WorldFiles files)
    {
        if (level.Find("Data", "singleplayer_uuid")?.Uuid is { } id && id != Guid.Empty)
            return (id, files.Get(PlayerFile(id, newLayout: true)) is null ? OwnerData.Missing : OwnerData.InPlayerFile);

        if (level.Find("Data", "Player") is null) return (null, OwnerData.None);

        // Two longs before 1.16. A player without either cannot be told apart from any other.
        var owner = level.Find("Data", "Player", "UUID")?.Uuid ?? FromLongs(
            level.Find("Data", "Player", "UUIDMost")?.Number, level.Find("Data", "Player", "UUIDLeast")?.Number);
        return owner is null ? (null, OwnerData.Missing) : (owner, OwnerData.InWorldFile);
    }

    private static Guid? FromLongs(long? most, long? least)
    {
        if (most is not { } m || least is not { } l || (m == 0 && l == 0)) return null;
        Span<byte> bytes = stackalloc byte[16];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(bytes, m);
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(bytes[8..], l);
        return new Guid(bytes, bigEndian: true);
    }

    private static int? DifficultyOf(NbtDocument level) =>
        level.Find("Data", "difficulty_settings", "difficulty")?.Text is { } text
            ? Array.IndexOf(WorldSettings.Difficulties, text) is var i and >= 0 ? i : null
            : (int?)level.Find("Data", "Difficulty")?.Number;

    private static DateTimeOffset? LastPlayedOf(NbtDocument level)
    {
        var played = level.Find("Data", "LastPlayed")?.Number;
        // Outside this range the number is not a date, and the conversion throws.
        return played is > 0 and < 253402300800000 ? DateTimeOffset.FromUnixTimeMilliseconds(played.Value) : null;
    }

    /// <summary>The last loader among the brands the world has been opened with.</summary>
    private static ServerType? LoaderOf(NbtDocument level)
    {
        ServerType? found = null;
        foreach (var brand in level.Find("Data", "ServerBrands")?.Texts ?? Array.Empty<string>())
            found = brand.ToLowerInvariant() switch
            {
                "fabric" or "quilt" => ServerType.Fabric,
                "neoforge" => ServerType.NeoForge,
                "forge" => ServerType.Forge,
                _ => found
            };
        return found;
    }

    private static bool IsBedrock(WorldFiles files) =>
        files.Get("levelname.txt") is not null || files.Files.Any(f => f.Name.StartsWith("db/", StringComparison.Ordinal));

    private static byte[]? PictureOf(WorldFiles files)
    {
        if (files.Get("icon.png") is not { Length: > 0 and <= MaxPictureBytes } icon) return null;
        try
        {
            using var stream = icon.Open();
            var bytes = new byte[icon.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;   // the list shows its own picture instead
        }
    }

    /// <summary>
    /// The account's name in the <c>usercache.json</c> of the Minecraft the world is saved in.
    /// </summary>
    /// <remarks>Never asked over the network: whose world it is stays on this computer.</remarks>
    private static string? NameOf(Guid player, string worldFolder)
    {
        try
        {
            if (Path.GetDirectoryName(Path.GetDirectoryName(worldFolder)) is not { } game) return null;
            var path = Path.Combine(game, "usercache.json");
            if (!File.Exists(path)) return null;

            using var stream = WorldFiles.OpenShared(path);
            using var doc = JsonDocument.Parse(stream);
            foreach (var entry in doc.RootElement.EnumerateArray())
                if (Guid.TryParse(entry.GetProperty("uuid").GetString(), out var id) && id == player)
                    return entry.GetProperty("name").GetString();
            return null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException
                                       or KeyNotFoundException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static SinglePlayerWorld Unreadable(string path, string name, WorldProblem problem, long size = 0) =>
        new() { Path = path, FolderName = name, Name = name, Problem = problem, Size = size };
}
