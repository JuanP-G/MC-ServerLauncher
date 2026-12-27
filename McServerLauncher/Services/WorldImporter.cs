using System.Globalization;
using McServerLauncher.Localization;

namespace McServerLauncher.Services;

/// <summary>
/// Copies a single-player world into a new server's folder, ready for the server to open it.
/// </summary>
/// <remarks>
/// In two steps, as a modpack is (<see cref="MrpackInstaller"/>): <see cref="StageAsync"/> copies it to a
/// folder of its own inside the server's and gets the copy ready, and <see cref="Staged.Commit"/> moves it
/// into place in one go. Until then the server has no world, and if anything fails it never had half of one.
/// </remarks>
public sealed class WorldImporter
{
    internal const string StagingFolder = ".world-staging";
    private const string DefaultWorldFolder = "world";

    /// <summary>Left free on the disk besides the world, for the server that goes with it.</summary>
    private const long SpareBytes = 512L * 1024 * 1024;

    private readonly Func<string, long?> _freeSpace;

    /// <param name="freeSpace">The free bytes where a folder is, or null when unknown. For the tests.</param>
    public WorldImporter(Func<string, long?>? freeSpace = null) => _freeSpace = freeSpace ?? FreeSpaceAt;

    /// <summary>A copy of a world, waiting to be moved into place.</summary>
    public sealed class Staged : IDisposable
    {
        private readonly string _staging;

        internal Staged(string staging, SinglePlayerWorld world)
        {
            _staging = staging;
            World = world;
        }

        /// <summary>What the world is.</summary>
        public SinglePlayerWorld World { get; }

        /// <summary>Moves the copy to <paramref name="target"/>, which has to be free.</summary>
        internal void Commit(string target)
        {
            // An empty folder in the way holds nothing, and a move does not go over it.
            if (Directory.Exists(target)) Directory.Delete(target);
            MoveWithPatience(_staging, target);
        }

        /// <summary>Removes the copy if it was not moved.</summary>
        public void Dispose() => DeleteStaging(_staging);
    }

    /// <summary>Where the world of a server in <paramref name="serverFolder"/> has to go.</summary>
    /// <exception cref="UserFacingException">There is one already.</exception>
    public static string TargetIn(string serverFolder)
    {
        var target = Path.Combine(serverFolder, DefaultWorldFolder);
        var taken = WorldLayout.HoldsAWorld(serverFolder)
                    || (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any());
        return taken ? throw new UserFacingException(Localizer.Get("Msg_WorldFolderHasOne")) : target;
    }

    /// <summary>Copies the world beside the server's files and leaves the copy ready for a server.</summary>
    /// <param name="source">The world's folder, or a <c>.zip</c> with it.</param>
    /// <param name="serverFolder">The new server's folder, which exists.</param>
    /// <param name="log">Told how far the copy is.</param>
    /// <param name="ct">Cancels it.</param>
    /// <exception cref="UserFacingException">
    /// It is open in the game, does not fit, changed while it was copied, or is not a world a server can open.
    /// </exception>
    public Task<Staged> StageAsync(string source, string serverFolder, IProgress<string>? log,
        CancellationToken ct = default) =>
        // Off the caller's thread: a world can be thousands of files and gigabytes.
        Task.Run(() => Stage(source, serverFolder, log, ct), ct);

    private Staged Stage(string source, string serverFolder, IProgress<string>? log, CancellationToken ct)
    {
        using var files = WorldFiles.Open(source);
        RequireOutside(files.Folder, serverFolder);

        // Taken before anything is read, so whatever changes afterwards shows.
        var before = StampOf(files.Folder);
        var world = SinglePlayerWorldReader.Read(files, files.Folder ?? source);
        if (world.ProblemText is { } problem) throw new UserFacingException(problem);
        RequireSpace(files.Size, serverFolder);

        var staging = Path.Combine(serverFolder, StagingFolder);
        DeleteStaging(staging);
        try
        {
            Copy(files, staging, log, ct);
            if (files.Folder is { } folder && (SinglePlayerWorldReader.IsOpen(folder) || StampOf(folder) != before))
                throw new UserFacingException(Localizer.Get("Msg_WorldChanged"));
            WorldOwnerFile.Write(staging, world);
            return new Staged(staging, world);
        }
        catch (InvalidDataException ex)
        {
            DeleteStaging(staging);
            throw new UserFacingException(Localizer.Get("Msg_WorldZipUnreadable"), ex);
        }
        catch
        {
            DeleteStaging(staging);
            throw;
        }
    }

    private static void Copy(WorldFiles files, string staging, IProgress<string>? log, CancellationToken ct)
    {
        Directory.CreateDirectory(staging);
        var total = Math.Max(files.Size, 1);
        long done = 0, reported = 0;
        var buffer = new byte[1 << 20];
        Report(0);

        foreach (var file in files.Files)
        {
            var destination = Path.Combine(staging, file.Name);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            using var from = file.Open();
            using var to = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);

            long written = 0;
            var crc = Crc32.Start;
            int read;
            while ((read = from.Read(buffer)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                written += read;
                // The space was checked with what the zip declares, so more than that is not written.
                if (file.Crc is not null && written > file.Length)
                    throw new InvalidDataException($"{file.Name} is longer than the zip says");
                to.Write(buffer, 0, read);
                if (file.Crc is not null) crc = Crc32.Add(crc, buffer.AsSpan(0, read));

                done += read;
                var percent = Math.Min(100, done * 100 / total);
                if (percent < reported + 25) continue;
                reported = percent / 25 * 25;
                Report(reported);
            }

            // .NET gives a damaged or shortened file as if it were whole. In a world that is a piece of
            // it missing, which nobody would notice until they walked there.
            if (file.Crc is { } expected && Crc32.End(crc) != expected)
                throw new InvalidDataException($"{file.Name} is damaged");
        }

        void Report(long percent) => log?.Report(Localizer.Format("Msg_WorldCopyingFmt", percent));
    }

    /// <summary>Refuses to copy a world into itself, which would write inside the original and never end.</summary>
    private static void RequireOutside(string? world, string serverFolder)
    {
        if (world is null) return;
        var server = Path.TrimEndingDirectorySeparator(Path.GetFullPath(serverFolder));
        if (FilePaths.Same(world, server) || server.StartsWith(world + Path.DirectorySeparatorChar, FilePaths.Comparison))
            throw new UserFacingException(Localizer.Get("Msg_WorldIntoItself"));
    }

    private void RequireSpace(long needed, string serverFolder)
    {
        if (_freeSpace(serverFolder) is not { } free || free - SpareBytes >= needed) return;
        throw new UserFacingException(Localizer.Format("Msg_WorldNoSpaceFmt", Gigabytes(needed + SpareBytes), Gigabytes(free)));
    }

    private static string Gigabytes(long bytes) =>
        (bytes / (1024d * 1024 * 1024)).ToString("0.0", CultureInfo.CurrentCulture) + " GB";

    /// <summary>
    /// What moves when the game opens or saves the world: it writes <c>session.lock</c> on the way in
    /// and <c>level.dat</c> every time it saves.
    /// </summary>
    private static (DateTime, long, DateTime) StampOf(string? folder)
    {
        if (folder is null) return default;
        var level = new FileInfo(Path.Combine(folder, "level.dat"));
        return (level.LastWriteTimeUtc, level.Length, File.GetLastWriteTimeUtc(Path.Combine(folder, "session.lock")));
    }

    private static long? FreeSpaceAt(string folder)
    {
        try
        {
            var full = Path.GetFullPath(folder);
            return new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(full)! : full).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;   // a network folder has no drive to ask; the copy itself will say if it fills up
        }
    }

    /// <summary>
    /// Moves a folder just written, waiting a little for an antivirus that is still reading what is in it.
    /// </summary>
    private static void MoveWithPatience(string from, string to)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(from, to);
                return;
            }
            catch (Exception ex) when (attempt < 10 && (ex is IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(200);
            }
        }
    }

    private static void DeleteStaging(string staging)
    {
        try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // In the way of nothing: the next import clears it.
        }
    }
}
