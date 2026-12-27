using System.IO.Compression;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>One file of a world, by its name inside it (with <c>/</c>).</summary>
/// <param name="Name">Where it goes in the copy.</param>
/// <param name="Length">What it says it takes. A zip can lie; the copy checks.</param>
/// <param name="Open">Opens it for reading, and only for reading.</param>
/// <param name="Crc">The checksum a zip keeps of it; null for a file on disk, which has none.</param>
internal sealed record WorldFile(string Name, long Length, Func<Stream> Open, uint? Crc = null);

/// <summary>
/// The files of a world somebody wants on a server, the same way whether it is a folder or a zip.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Nothing here can write.</strong> The world is somebody's save and stays as it was: files are
/// opened for reading, sharing them with whoever else has them open.
/// </para>
/// <para>
/// A server keeps the Nether and the End beside the world where a player keeps them inside
/// (<c>world_nether/DIM-1</c> against <c>DIM-1</c>), and this app's backups put them in a folder of
/// their own. All of them come out here as the player's layout, which every server type can open: Paper
/// moves them out again by itself.
/// </para>
/// </remarks>
internal sealed class WorldFiles : IDisposable
{
    /// <summary>Which folder inside the world each sibling folder of a Bukkit server stands for.</summary>
    private static readonly (string Suffix, string Inside)[] Dimensions = { ("_nether", "DIM-1"), ("_the_end", "DIM1") };

    private const int MaxZipEntries = 1_000_000;

    /// <summary>A zip that says it holds more than this has to be believable; below it, it cannot hurt.</summary>
    private const long SmallZip = 1L << 30;

    /// <summary>
    /// How much a zip may claim to grow. Region files are compressed already, so a real world grows a few
    /// times at most.
    /// </summary>
    private const int MaxZipRatio = 100;

    private readonly ZipArchive? _zip;

    private WorldFiles(string name, string? folder, IReadOnlyList<WorldFile> files, bool besideAServer, ZipArchive? zip = null)
    {
        Name = name;
        Folder = folder;
        Files = files;
        BesideAServer = besideAServer;
        _zip = zip;
    }

    /// <summary>The world's folder name, or the zip's when the world is at its root.</summary>
    public string Name { get; }

    /// <summary>The world's own folder on disk; null for a zip.</summary>
    public string? Folder { get; }

    public IReadOnlyList<WorldFile> Files { get; }

    /// <summary>Whether a <c>server.properties</c> sits next to it: a server's world, not a player's.</summary>
    public bool BesideAServer { get; }

    /// <summary>The bytes of every file together, as declared.</summary>
    public long Size => Files.Sum(f => f.Length);

    public WorldFile? Get(string name) =>
        Files.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    public void Dispose() => _zip?.Dispose();

    /// <summary>Opens the world in a folder or a <c>.zip</c> the user picked.</summary>
    /// <exception cref="UserFacingException">There is no world there, there are several, or it is not safe to unpack.</exception>
    public static WorldFiles Open(string path) => Directory.Exists(path) ? OpenPicked(path) : OpenZip(path);

    // --- Folders ---

    /// <summary>The folder itself when it is a world, or the only world directly inside it.</summary>
    private static WorldFiles OpenPicked(string path)
    {
        if (IsWorld(path)) return OpenFolder(path);

        var inside = Directory.EnumerateDirectories(path).Where(IsWorld).ToList();
        // A server's folder has the Nether and the End beside the world, each with a level.dat.
        inside.RemoveAll(d => Dimensions.Any(s => d.EndsWith(s.Suffix, StringComparison.Ordinal)
                                                  && inside.Contains(d[..^s.Suffix.Length]) && IsDimensionFolder(d, s.Inside)));
        return inside.Count switch
        {
            1 => OpenFolder(inside[0]),
            0 => throw new UserFacingException(Localizer.Get("Msg_WorldNotFound")),
            _ => throw new UserFacingException(Localizer.Format("Msg_WorldSeveralFmt", NamesOf(inside.Select(d => Path.GetFileName(d)!))))
        };
    }

    private static bool IsWorld(string folder) => File.Exists(Path.Combine(folder, "level.dat"));

    /// <summary>Opens a folder already known to be a world.</summary>
    public static WorldFiles OpenFolder(string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var files = FilesOf(folder, "").ToList();
        foreach (var (suffix, inside) in Dimensions)
            if (IsDimensionFolder(folder + suffix, inside))
                BringIn(files, inside, FilesOf(Path.Combine(folder + suffix, inside), inside + "/"));

        var parent = Path.GetDirectoryName(folder);
        return new WorldFiles(Path.GetFileName(folder), folder, files,
            parent is not null && File.Exists(Path.Combine(parent, "server.properties")));
    }

    /// <summary>
    /// Whether the folder beside a world is its dimension and not another world: <c>Survival</c> and
    /// <c>Survival_nether</c> can be two worlds of the same player, and those have a <c>region</c> of
    /// their own.
    /// </summary>
    private static bool IsDimensionFolder(string folder, string inside) =>
        Directory.Exists(Path.Combine(folder, inside)) && !Directory.Exists(Path.Combine(folder, "region"));

    private static IEnumerable<WorldFile> FilesOf(string folder, string prefix) =>
        from entry in WorldLayout.WorldEntries(folder)
        where entry.Entry is FileInfo
        let file = (FileInfo)entry.Entry
        select new WorldFile(prefix + entry.Name, file.Length, () => OpenShared(file.FullName));

    /// <summary>Reading, and letting everybody else read, write and delete: the game may be running.</summary>
    internal static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    // --- Zips ---

    private static WorldFiles OpenZip(string path)
    {
        ZipArchive? zip = null;
        try
        {
            zip = new ZipArchive(OpenShared(path), ZipArchiveMode.Read);
            var world = FromZip(zip, Path.GetFileNameWithoutExtension(path));
            zip = null;
            return world;
        }
        catch (InvalidDataException ex)
        {
            throw new UserFacingException(Localizer.Get("Msg_WorldZipUnreadable"), ex);
        }
        finally
        {
            zip?.Dispose();
        }
    }

    private static WorldFiles FromZip(ZipArchive zip, string zipName)
    {
        if (zip.Entries.Count > MaxZipEntries) throw new UserFacingException(Localizer.Get("Msg_WorldZipTooBig"));

        var entries = zip.Entries
            .Select(e => (Name: e.FullName.Replace('\\', '/'), Entry: e))
            .Where(e => !e.Name.EndsWith('/') && !e.Name.StartsWith("__MACOSX/", StringComparison.Ordinal))
            .ToList();
        var root = RootOf(entries.Select(e => e.Name).ToList());

        var files = Below(root).Where(f => !f.Name.StartsWith(WorldLayout.DimensionsRoot + "/", StringComparison.Ordinal)
                                           && !f.Name.Equals("session.lock", StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var (suffix, inside) in Dimensions)
        {
            BringIn(files, inside, Below($"{root}{WorldLayout.DimensionsRoot}/{suffix}/{inside}/", inside + "/"));
            if (root.Length > 0 && !entries.Any(e => e.Name.StartsWith($"{root[..^1]}{suffix}/region/", StringComparison.Ordinal)))
                BringIn(files, inside, Below($"{root[..^1]}{suffix}/{inside}/", inside + "/"));
        }

        CheckSafe(files);
        var parent = root.Length == 0 ? "" : root[..(root[..^1].LastIndexOf('/') + 1)];
        return new WorldFiles(root.Length == 0 ? zipName : root[parent.Length..^1], folder: null, files,
            root.Length > 0 && entries.Any(e => e.Name == parent + "server.properties"), zip);

        IEnumerable<WorldFile> Below(string start, string prefix = "") =>
            from e in entries
            where e.Name.StartsWith(start, StringComparison.Ordinal)
            select new WorldFile(prefix + e.Name[start.Length..], e.Entry.Length, e.Entry.Open, e.Entry.Crc32);

        void CheckSafe(List<WorldFile> world)
        {
            // Two names one disk takes for the same file would write one over the other.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in world)
            {
                if (!file.Name.Split('/').All(AtomicDownload.IsSafeFileName) || !seen.Add(file.Name))
                    throw new UserFacingException(Localizer.Format("Msg_WorldUnsafePathFmt", file.Name));
            }

            var packed = zip.Entries.Sum(e => e.CompressedLength);
            decimal claimed = world.Sum(f => (decimal)f.Length);
            if (claimed > SmallZip && claimed > (decimal)packed * MaxZipRatio)
                throw new UserFacingException(Localizer.Get("Msg_WorldZipTooBig"));
        }
    }

    /// <summary>The folder of the zip the world is in, ending in <c>/</c>; empty when it is the root.</summary>
    private static string RootOf(List<string> names)
    {
        var roots = names
            .Where(n => n == "level.dat" || n.EndsWith("/level.dat", StringComparison.Ordinal))
            .Select(n => n[..^"level.dat".Length])
            .Where(r => !r.Contains(WorldLayout.DimensionsRoot + "/", StringComparison.Ordinal))
            .ToList();

        // One inside another is part of it (a data pack's, a mod's), and a server's Nether and End are
        // part of the world beside them.
        var worlds = roots.Where(r =>
            !roots.Any(o => o != r && r.StartsWith(o, StringComparison.Ordinal))
            && !Dimensions.Any(d => r.EndsWith(d.Suffix + "/", StringComparison.Ordinal)
                                    && roots.Contains(r[..^(d.Suffix.Length + 1)] + "/")
                                    && !names.Any(n => n.StartsWith(r + "region/", StringComparison.Ordinal)))).ToList();

        return worlds.Count switch
        {
            1 => worlds[0],
            0 => throw new UserFacingException(Localizer.Get("Msg_WorldZipEmpty")),
            _ => throw new UserFacingException(Localizer.Format("Msg_WorldZipSeveralFmt", NamesOf(worlds.Select(w => w.TrimEnd('/')))))
        };
    }

    /// <summary>
    /// Puts a dimension found outside the world into it, unless the world already has one of its own.
    /// </summary>
    private static void BringIn(List<WorldFile> world, string inside, IEnumerable<WorldFile> dimension)
    {
        if (world.Any(f => f.Name.StartsWith(inside + "/region/", StringComparison.Ordinal))) return;
        var found = dimension.ToList();
        if (found.Count == 0) return;
        world.RemoveAll(f => f.Name.StartsWith(inside + "/", StringComparison.Ordinal));
        world.AddRange(found);
    }

    private static string NamesOf(IEnumerable<string> names)
    {
        var all = names.Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        return string.Join(", ", all.Take(5)) + (all.Count > 5 ? "…" : "");
    }
}
