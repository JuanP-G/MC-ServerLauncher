using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace McServerLauncher.Services;

/// <summary>
/// Which backup the world on disk is a copy of, as far as anybody playing could tell.
/// </summary>
/// <param name="Zip">The backup's file name in <c>backups/</c>.</param>
/// <param name="Fingerprint">The world folder as it was then; see <see cref="BackupStateFile.Fingerprint"/>.</param>
internal record BackupState(string Zip, string Fingerprint);

/// <summary>Reads and writes that record, and computes the fingerprint it holds.</summary>
internal static class BackupStateFile
{
    /// <summary>
    /// Beside the zips it names, so it travels with them; the list only shows <c>*.zip</c>.
    /// </summary>
    private static string StatePath(string backupsDir) => Path.Combine(backupsDir, "last-backup.json");

    internal static BackupState? Read(string backupsDir)
    {
        var path = StatePath(backupsDir);
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<BackupState>(File.ReadAllText(path)); }
        catch { return null; }
    }

    internal static void Write(string backupsDir, BackupState state)
    {
        try
        {
            var path = StatePath(backupsDir);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(state));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            Safe.Note("Backup", "the backup state file could not be written, one extra copy may be made", ex);
            // Best-effort: without it the next start or stop makes one copy too many, nothing worse.
        }
    }

    /// <summary>Drops the record: nothing on disk counts as copied until the next backup.</summary>
    internal static void Forget(string backupsDir) => FileCleanup.TryDelete(StatePath(backupsDir));

    /// <summary>
    /// A hash of every file in the world: where it is, how big, and when it was last written.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The contents are not read — a world can be gigabytes, and this runs on every start and stop.
    /// Anything that writes a file changes its time, which is enough. <c>session.lock</c> is left
    /// out, as it is from the zip: the server rewrites it on every start. The folders' own paths are
    /// part of it, so pointing <c>level-name</c> at another world is a change too.
    /// </para>
    /// <para>
    /// With no sibling dimensions the text hashed is exactly what it was before they were counted, so
    /// only a Paper or Purpur server makes one extra copy after updating the app.
    /// </para>
    /// </remarks>
    internal static string Fingerprint(string worldDir,
        IReadOnlyList<(string Suffix, string Folder)>? dimensions = null)
    {
        dimensions ??= Array.Empty<(string, string)>();
        var lines = WorldLayout.WorldEntries(worldDir).Select(e => (e.Name, e.Entry))
            .Concat(dimensions.SelectMany(d => WorldLayout.WorldEntries(d.Folder)
                .Select(e => (Name: WorldLayout.DimensionsRoot + "/" + d.Suffix + "/" + e.Name, e.Entry))))
            .Where(e => e.Entry is FileInfo)
            .Select(e => $"{e.Name}|{((FileInfo)e.Entry).Length}|{e.Entry.LastWriteTimeUtc.Ticks}")
            .Order(StringComparer.Ordinal);

        var folders = dimensions.Select(d => d.Folder).Prepend(worldDir).Select(Path.GetFullPath);
        var text = string.Join("\n", folders) + "\n" + string.Join("\n", lines);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
