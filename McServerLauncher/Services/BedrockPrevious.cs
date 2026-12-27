using System.Text.Json;

namespace McServerLauncher.Services;

/// <summary>The build a Bedrock server had before its last update.</summary>
/// <param name="Version">Its version; empty when it was not known.</param>
/// <param name="Preview">Whether it was one of the Preview channel's.</param>
/// <param name="Backup">
/// The file name of the copy made of the world before the update, or null when there was no world. A
/// world an update has opened does not open in the build before it, so going back takes both.
/// </param>
internal sealed record BedrockPreviousBuild(string Version, bool Preview, string? Backup);

/// <summary>
/// Puts a new build of the Bedrock server over the one there is, keeping what it replaces so that it
/// can be taken back.
/// </summary>
/// <remarks>
/// <para>
/// Mojang serves only the current build, so the one before cannot be downloaded again: its files are
/// moved aside instead of overwritten. That is also what undoes an update cut short. While one is
/// under way its files are in <c>.bedrock-undo</c>, and finding that folder afterwards means it did not
/// finish, whatever stopped it: <see cref="Recover"/> puts the old build back.
/// </para>
/// <para>
/// What the replaced build had and the new one does not stays where it is, which is how Mojang's own
/// instructions update: one archive over the other.
/// </para>
/// </remarks>
internal static class BedrockPrevious
{
    private const string KeptFolder = ".bedrock-previous";
    private const string UndoFolder = ".bedrock-undo";
    private const string FilesFolder = "files";
    private const string RecordFile = "build.json";
    private const long MaxRecordBytes = 4 << 20;

    /// <summary>
    /// The replaced build as it is written down: with the files the new one brought where there was none,
    /// to be taken away again.
    /// </summary>
    private sealed record Record(string? Version, bool Preview, string? Backup, IReadOnlyList<string>? Added);

    /// <summary>The build kept in <paramref name="serverFolder"/>, or null when there is none to go back to.</summary>
    internal static BedrockPreviousBuild? Read(string serverFolder) =>
        ReadRecord(Path.Combine(serverFolder, KeptFolder)) is { } record
            ? new BedrockPreviousBuild(record.Version ?? string.Empty, record.Preview, SafeName(record.Backup))
            : null;

    /// <summary>
    /// Moves <paramref name="files"/> into the server's folder, keeping what they replace as
    /// <paramref name="replaced"/>. Either all of them, or the folder is left as it was.
    /// </summary>
    /// <param name="serverFolder">The server's folder. The server must be stopped.</param>
    /// <param name="newFiles">The folder with the new build unpacked.</param>
    /// <param name="files">The files of it to move, by their path inside it, in order.</param>
    /// <param name="replaced">What to remember about the build being replaced.</param>
    internal static void Replace(string serverFolder, string newFiles, IReadOnlyList<string> files,
        BedrockPreviousBuild replaced)
    {
        Recover(serverFolder);
        var undo = Path.Combine(serverFolder, UndoFolder);
        var old = Path.Combine(undo, FilesFolder);
        Directory.CreateDirectory(old);
        // Written before the first move: it has to be there however this ends.
        File.WriteAllText(Path.Combine(undo, RecordFile), JsonSerializer.Serialize(new Record(
            replaced.Version, replaced.Preview, replaced.Backup,
            files.Where(f => !File.Exists(Path.Combine(serverFolder, f))).ToList())));
        try
        {
            foreach (var file in files)
            {
                var target = Path.Combine(serverFolder, file);
                if (File.Exists(target)) Move(target, Path.Combine(old, file));
                Move(Path.Combine(newFiles, file), target);
            }

            // Only this makes it final: until the folder has its other name, a start undoes the update.
            var kept = Path.Combine(serverFolder, KeptFolder);
            if (Directory.Exists(kept)) Patiently.Do(() => Directory.Delete(kept, recursive: true));
            Patiently.Do(() => Directory.Move(undo, kept));
        }
        catch
        {
            Recover(serverFolder);
            throw;
        }
    }

    /// <summary>Puts the kept build back in place of the one there is. The server must be stopped.</summary>
    /// <remarks>Not the world: whoever calls this restores <see cref="BedrockPreviousBuild.Backup"/> first.</remarks>
    internal static void GoBack(string serverFolder)
    {
        Recover(serverFolder);
        var kept = Path.Combine(serverFolder, KeptFolder);
        if (!Directory.Exists(kept)) return;
        // The same folder an update cut short leaves, so going back cut short is finished the same way.
        Patiently.Do(() => Directory.Move(kept, Path.Combine(serverFolder, UndoFolder)));
        Recover(serverFolder);
    }

    /// <summary>
    /// Undoes an update that did not finish. Nothing when there is none, so it can be asked before every
    /// start.
    /// </summary>
    internal static void Recover(string serverFolder)
    {
        var undo = Path.Combine(serverFolder, UndoFolder);
        if (!Directory.Exists(undo)) return;

        foreach (var added in ReadRecord(undo)?.Added ?? [])
            if (Inside(serverFolder, added) is { } path && File.Exists(path))
                Patiently.Do(() => File.Delete(path));

        var old = Path.Combine(undo, FilesFolder);
        if (Directory.Exists(old))
            foreach (var file in Directory.EnumerateFiles(old, "*", SearchOption.AllDirectories).ToList())
                Move(file, Path.Combine(serverFolder, Path.GetRelativePath(old, file)));

        Patiently.Do(() => Directory.Delete(undo, recursive: true));
    }

    private static void Move(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        Patiently.Do(() => File.Move(from, to, overwrite: true));
    }

    private static Record? ReadRecord(string folder)
    {
        try
        {
            var file = new FileInfo(Path.Combine(folder, RecordFile));
            return file.Exists && file.Length <= MaxRecordBytes
                ? JsonSerializer.Deserialize<Record>(File.ReadAllText(file.FullName))
                : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Safe.Note("Bedrock", "the record of the previous build could not be read", ex);
            return null;
        }
    }

    /// <summary>
    /// Where <paramref name="name"/> is, or null when it is not inside the server's folder. The record can
    /// have come with a folder from somebody else, and what it lists is deleted.
    /// </summary>
    private static string? Inside(string serverFolder, string name)
    {
        try
        {
            var root = Path.GetFullPath(serverFolder) + Path.DirectorySeparatorChar;
            var path = Path.GetFullPath(Path.Combine(root, name));
            return path.StartsWith(root, StringComparison.Ordinal) ? path : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string? SafeName(string? name) =>
        name is not null && AtomicDownload.IsSafeFileName(name) ? name : null;
}
