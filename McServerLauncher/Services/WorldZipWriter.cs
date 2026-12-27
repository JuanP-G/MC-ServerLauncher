using System.IO.Compression;

namespace McServerLauncher.Services;

/// <summary>
/// Writes a world into a zip while the server may still have it open. The zip only gets its name once
/// it is whole.
/// </summary>
internal static class WorldZipWriter
{
    /// <summary>What a backup is called while it is being written.</summary>
    /// <remarks>
    /// The zip used to be written under its final name, so a copy cut short — the app closed or
    /// updated halfway, a failure the retry below did not catch — stayed in the list as a backup:
    /// one that counted towards the retention, could push a good one out, and failed when restored.
    /// Now it only gets its <c>.zip</c> name once it is complete.
    /// </remarks>
    internal const string PartialSuffix = ".tmp";

    /// <summary>Deletes copies an earlier run left half-written.</summary>
    /// <remarks>
    /// Safe because only one copy of a server's world is ever made at a time (the server's backup
    /// gate) and only one instance of the app runs.
    /// </remarks>
    internal static void SweepPartials(string backupsDir)
    {
        foreach (var partial in Directory.EnumerateFiles(backupsDir, "*.zip" + PartialSuffix))
            FileCleanup.TryDelete(partial);
    }

    /// <summary>
    /// Zips <paramref name="worldDir"/> into <paramref name="zipPath"/>, retrying once after a short
    /// pause if a file inside it is still transiently locked (e.g. antivirus scanning a region file
    /// the server process just closed).
    /// </summary>
    /// <remarks>
    /// Whatever goes wrong — a lock that outlasts the retry, a cancellation, anything else — the
    /// half-written file is deleted, and <paramref name="zipPath"/> never exists until the copy is
    /// whole.
    /// </remarks>
    internal static void Write(string worldDir, IReadOnlyList<(string Suffix, string Folder)> dimensions,
        string zipPath, ISet<string> linked, Func<string, Stream> openForCopy, CancellationToken ct) =>
        WriteWhole(zipPath, partial => ZipWorld(worldDir, dimensions, partial, linked, openForCopy, ct), ct);

    /// <summary>Makes a zip under a temporary name and gives it its own once it is whole.</summary>
    private static void WriteWhole(string zipPath, Action<string> zip, CancellationToken ct)
    {
        var partial = zipPath + PartialSuffix;
        try
        {
            try
            {
                zip(partial);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Antivirus-style transient locks surface as either exception type depending on how
                // the scanner holds the file, so both take the retry path.
                FileCleanup.TryDelete(partial);
                Thread.Sleep(1000);
                zip(partial);
            }

            ct.ThrowIfCancellationRequested();   // cancelled during the last file: still not a backup
            File.Move(partial, zipPath);
        }
        catch
        {
            FileCleanup.TryDelete(partial);
            throw;
        }
    }

    /// <summary>The folder of a Bedrock world that holds its database.</summary>
    private const string BedrockDatabase = "db/";

    /// <summary>
    /// Zips a Bedrock world its server is holding still: the files it listed, each cut at the length
    /// it gave, and what the world has beside its database.
    /// </summary>
    /// <remarks>
    /// The server keeps appending to its database while it holds the save, so a file is longer than
    /// what belongs to the copy, and a database file it did not list is newer than the copy
    /// altogether. Outside the database it lists only what it writes itself: the packs a world uses
    /// and its picture are the owner's, change only by hand, and are taken as they are.
    /// </remarks>
    internal static void WriteHeld(string worldDir, IReadOnlyList<BedrockSavedFile> held, string zipPath,
        Func<string, Stream> openForCopy, CancellationToken ct)
    {
        var world = Path.GetFileName(worldDir) + "/";
        var lengths = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var file in held)
        {
            // Another world's list, or a path that leaves this one: not a copy to be made in part.
            if (!file.Path.StartsWith(world, StringComparison.Ordinal) || file.Path.Split('/').Contains(".."))
                throw new InvalidDataException($"The server listed a file outside its world: {file.Path}");
            lengths[file.Path[world.Length..]] = file.Length;
        }

        WriteWhole(zipPath, partial =>
        {
            using var zip = ZipFile.Open(partial, ZipArchiveMode.Create);
            foreach (var (name, length) in lengths)
                AddFile(zip, name, new FileInfo(Path.Combine(worldDir, name)), length, openForCopy, ct);

            foreach (var (name, entry) in WorldLayout.WorldEntries(worldDir))
                if (entry is FileInfo file && !lengths.ContainsKey(name)
                    && !name.StartsWith(BedrockDatabase, StringComparison.Ordinal))
                    AddFile(zip, name, file, file.Length, openForCopy, ct);
        }, ct);
    }

    /// <summary>Adds the first <paramref name="length"/> bytes of a file, which must have that many.</summary>
    private static void AddFile(ZipArchive zip, string name, FileInfo file, long length,
        Func<string, Stream> openForCopy, CancellationToken ct)
    {
        var zipped = zip.CreateEntry(name, CompressionLevel.Fastest);
        zipped.LastWriteTime = ZipTime(file.LastWriteTime);
        using var source = openForCopy(file.FullName);
        using var target = zipped.Open();

        var buffer = new byte[81920];
        while (length > 0)
        {
            ct.ThrowIfCancellationRequested();
            var read = source.Read(buffer, 0, (int)Math.Min(buffer.Length, length));
            if (read == 0) throw new EndOfStreamException($"{name} is shorter than its server said.");
            target.Write(buffer, 0, read);
            length -= read;
        }
    }

    /// <summary>
    /// Zips the world folder the way <see cref="ZipFile.CreateFromDirectory(string, string)"/> would,
    /// but readable while the server still has it open.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The backups by the clock run with the server up. <c>save-off</c> stops it writing, but it
    /// keeps files open for writing all the same — <c>session.lock</c> for as long as it runs, and
    /// the region files it has touched. <c>CreateFromDirectory</c> opens each file letting others
    /// only read, which Windows refuses while another process can write to it, so the very first
    /// file it met failed the whole backup.
    /// </para>
    /// <para>
    /// Each file is opened letting others read, write and delete instead: nothing is written while
    /// saving is off, so what is read is what was saved. <c>session.lock</c> is skipped altogether —
    /// the server also locks its bytes, so even that would not read it, and it is not the world:
    /// the server writes a new one every time it starts, including after a restore.
    /// </para>
    /// </remarks>
    private static void ZipWorld(string worldDir, IReadOnlyList<(string Suffix, string Folder)> dimensions,
        string zipPath, ISet<string> linked, Func<string, Stream> openForCopy, CancellationToken ct)
    {
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        ZipFolder(zip, worldDir, "", "", linked, openForCopy, ct);
        foreach (var (suffix, folder) in dimensions)
            ZipFolder(zip, folder, WorldLayout.DimensionsRoot + "/" + suffix + "/", Path.GetFileName(folder) + "/", linked,
                openForCopy, ct);
    }

    /// <summary>Adds one folder of the world to the zip, under <paramref name="prefix"/>.</summary>
    private static void ZipFolder(ZipArchive zip, string folder, string prefix, string shownPrefix,
        ISet<string> linked, Func<string, Stream> openForCopy, CancellationToken ct)
    {
        foreach (var (name, entry) in WorldLayout.WorldEntries(folder))
        {
            ct.ThrowIfCancellationRequested();

            if (entry is DirectoryInfo dir)
            {
                if (dir.LinkTarget is not null) linked.Add(shownPrefix + name);

                // Kept only when empty, as CreateFromDirectory does: a folder with files in it comes
                // back with them.
                if (!dir.EnumerateFileSystemInfos().Any())
                    zip.CreateEntry(prefix + name + "/");
                continue;
            }

            // Region files (.mca) are already internally compressed, so re-deflating them at the
            // "Optimal" level burns CPU for little gain; "Fastest" keeps backups quick without
            // giving up much size.
            var zipped = zip.CreateEntry(prefix + name, CompressionLevel.Fastest);
            zipped.LastWriteTime = ZipTime(entry.LastWriteTime);
            using var source = openForCopy(entry.FullName);
            using var target = zipped.Open();
            source.CopyTo(target);
        }
    }

    /// <summary>A file's time as a zip can hold it: between 1980 and 2107.</summary>
    /// <remarks>
    /// The zip format stores dates from 1980 to 2107, and setting one outside that throws.
    /// <see cref="ZipFile.CreateFromDirectory(string, string)"/>, which this replaced, quietly used
    /// 1980 instead; the hand-written copy did not, so a single file dated 1970 — copied out of a
    /// tar, a container or a Nix store — failed every backup of the world, and with it every start.
    /// </remarks>
    internal static DateTime ZipTime(DateTime local) =>
        local.Year < 1980 ? new DateTime(1980, 1, 1)
        : local.Year > 2107 ? new DateTime(2107, 12, 31, 23, 59, 58)
        : local;
}
