using System.IO.Compression;
using System.Text;
using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>One world of a Bedrock server.</summary>
/// <param name="Folder">Its folder inside <c>worlds/</c>, which is what <c>level-name</c> says.</param>
/// <param name="Name">What players call it, from the world's own file; the folder when it does not say.</param>
/// <param name="Seed">Its seed, or null when it cannot be read.</param>
/// <param name="Bytes">What it takes on disk.</param>
/// <param name="Exists">False for the one chosen and not made yet: the server makes it when it starts.</param>
internal sealed record BedrockWorld(string Folder, string Name, long? Seed, long Bytes, bool Exists);

/// <summary>
/// The worlds of a Bedrock server: which there are, which is played, and bringing and taking them as
/// <c>.mcworld</c> files.
/// </summary>
/// <remarks>
/// A server keeps any number of them in <c>worlds/</c> and plays the one <c>level-name</c> names. An
/// <c>.mcworld</c> is a zip with the world's files at its root, which is also how the app's backups are
/// written. Nothing here deletes a world.
/// </remarks>
internal static class BedrockWorlds
{
    /// <summary>The key with the seed a new world is made with.</summary>
    internal const string SeedKey = "level-seed";

    /// <summary>What a world file is called, on a phone and here.</summary>
    internal const string Extension = ".mcworld";

    private const string LevelFile = "level.dat";
    private const string NameFile = "levelname.txt";
    private const string StagingFolder = ".bedrock-import";
    private const int MaxNameLength = 60;

    /// <summary>Not a character a folder can have on every system, or one that would end the value in the file.</summary>
    private const string Forbidden = "<>:\"/\\|?*;,#";

    private static readonly string[] Reserved =
        ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(n => new[] { "COM" + n, "LPT" + n })];

    /// <summary>The name of the world played now.</summary>
    internal static string Current(IReadOnlyDictionary<string, string> properties) =>
        properties.TryGetValue(ServerPropertiesService.LevelNameKey, out var name) && !string.IsNullOrWhiteSpace(name)
            ? name.Trim()
            : BedrockServer.DefaultLevelName;

    /// <summary>
    /// Whether the server may have a world in play: there is a folder for it, or the file names one the
    /// app cannot follow. For whoever has no copy of it and is about to change what opens it.
    /// </summary>
    internal static bool MayHaveOne(ServerConfig config)
    {
        var name = WorldLayout.WorldNameIn(config.FolderPath, new ServerPropertiesService().Read(config.PropertiesPath));
        return WorldLayout.WorldFolderFor(config.FolderPath, name) is not { } folder || Directory.Exists(folder);
    }

    /// <summary>Every world there is, by name, and the one being played even if it is not made yet.</summary>
    internal static IReadOnlyList<BedrockWorld> List(string serverFolder)
    {
        var current = Current(new ServerPropertiesService().Read(
            Path.Combine(serverFolder, "server.properties")));
        var worlds = new List<BedrockWorld>();
        var root = new DirectoryInfo(Path.Combine(serverFolder, BedrockServer.WorldsFolder));
        if (root.Exists)
            worlds.AddRange(root.EnumerateDirectories()
                .Where(d => File.Exists(Path.Combine(d.FullName, LevelFile)))
                .Select(d => new BedrockWorld(d.Name, NameIn(d.FullName) ?? d.Name,
                    BedrockLevel.ReadSeed(Path.Combine(d.FullName, LevelFile)), SizeOf(d), Exists: true)));

        if (!worlds.Any(w => SameFolder(w.Folder, current)))
            worlds.Add(new BedrockWorld(current, current, null, 0, Exists: false));
        return worlds.OrderByDescending(w => SameFolder(w.Folder, current))
            .ThenBy(w => w.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Whether two names are the same folder on this system.</summary>
    internal static bool SameFolder(string a, string b) =>
        string.Equals(a, b, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>
    /// A name as a world's folder can have it, or null when nothing of it is left.
    /// </summary>
    internal static string? CleanName(string? typed)
    {
        var name = new string((typed ?? string.Empty)
            .Select(c => char.IsControl(c) || Forbidden.Contains(c) ? ' ' : c).ToArray());
        name = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length > MaxNameLength) name = name[..MaxNameLength];
        name = name.Trim(' ', '.');   // Windows drops a dot or a space at the end, and "." is no folder
        if (name.Length == 0) return null;
        return Reserved.Contains(name.Split('.')[0], StringComparer.OrdinalIgnoreCase) ? "_" + name : name;
    }

    /// <summary>
    /// Has the server play <paramref name="world"/> from its next start: one there is, or a new one made
    /// with <paramref name="seed"/>.
    /// </summary>
    /// <remarks>Only while it is stopped. It reads this once, when it starts.</remarks>
    internal static void Choose(ServerConfig config, string world, string? seed = null)
    {
        new ServerPropertiesService().Update(config.PropertiesPath, new Dictionary<string, string>
        {
            [ServerPropertiesService.LevelNameKey] = world,
            // Always written: the seed of the last world made would otherwise make the next one too.
            [SeedKey] = ServerPropertiesService.SanitizeValue(seed ?? string.Empty).Trim(),
        });
        // It was the other world's.
        config.LastKnownSeed = null;
    }

    /// <summary>Whether <c>worlds/</c> has something under this name already.</summary>
    internal static bool IsTaken(string serverFolder, string world) =>
        Path.Exists(Path.Combine(serverFolder, BedrockServer.WorldsFolder, world));

    /// <summary>Brings a world from an <c>.mcworld</c> or a zip, beside the ones there are.</summary>
    /// <returns>The folder it ended up in, which is what <see cref="Choose"/> takes.</returns>
    /// <exception cref="UserFacingException">The file holds no Bedrock world.</exception>
    internal static string Import(string serverFolder, string file, CancellationToken ct = default)
    {
        var staging = Path.Combine(serverFolder, StagingFolder);
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);
        try
        {
            try
            {
                BoundedZip.Unpack(file, staging, NotAWorld, ct);
            }
            catch (InvalidDataException)
            {
                throw NotAWorld();   // not a zip at all
            }

            var world = WorldInside(staging) ?? throw NotAWorld();
            var name = CleanName(NameIn(world)) ?? CleanName(Path.GetFileNameWithoutExtension(file)) ?? "World";
            var target = FreeName(serverFolder, name);
            Directory.CreateDirectory(Path.Combine(serverFolder, BedrockServer.WorldsFolder));
            Patiently.Do(() => Directory.Move(world, Path.Combine(serverFolder, BedrockServer.WorldsFolder, target)));
            return target;
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Safe.Note("Bedrock", "the folder of an import could not be deleted", ex);
            }
        }
    }

    /// <summary>Writes a world as an <c>.mcworld</c> file that a phone, a console or another server opens.</summary>
    /// <remarks>Not of a world a server is writing: that one goes through a backup, which holds it still.</remarks>
    internal static void Export(string serverFolder, string world, string file, CancellationToken ct = default)
    {
        var folder = Path.Combine(serverFolder, BedrockServer.WorldsFolder, world);
        var partial = file + ".part";
        try
        {
            if (File.Exists(partial)) File.Delete(partial);
            using (var zip = ZipFile.Open(partial, ZipArchiveMode.Create))
                foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                {
                    ct.ThrowIfCancellationRequested();
                    zip.CreateEntryFromFile(path, Path.GetRelativePath(folder, path).Replace('\\', '/'),
                        CompressionLevel.Fastest);
                }
            File.Move(partial, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(partial)) File.Delete(partial);
        }
    }

    /// <summary>The folder with the world's files: the zip's root, or the one folder some tools put it in.</summary>
    private static string? WorldInside(string staging)
    {
        if (File.Exists(Path.Combine(staging, LevelFile))) return staging;
        var inside = Directory.GetDirectories(staging);
        return inside.Length == 1 && File.Exists(Path.Combine(inside[0], LevelFile)) ? inside[0] : null;
    }

    private static string FreeName(string serverFolder, string name)
    {
        var free = name;
        for (var n = 2; IsTaken(serverFolder, free); n++) free = $"{name} ({n})";
        return free;
    }

    private static string? NameIn(string worldFolder)
    {
        try
        {
            var file = new FileInfo(Path.Combine(worldFolder, NameFile));
            if (!file.Exists || file.Length > 4096) return null;
            var name = File.ReadAllText(file.FullName, Encoding.UTF8).Trim();
            return name.Length > 0 && !name.Any(char.IsControl) ? name : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static long SizeOf(DirectoryInfo folder)
    {
        try
        {
            return folder.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;   // a running server renames its files; the next look has it
        }
    }

    private static UserFacingException NotAWorld() => new(Localizer.Get("Msg_BedrockNotAWorld"));
}
