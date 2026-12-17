using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;

namespace McServerLauncher.Services;

/// <summary>
/// Brings in the files a modpack could not ship, one page at a time. The app opens nothing but the
/// CurseForge page a pack names; the person downloads the file in their browser; this notices it in
/// the Downloads folder and puts it where the pack wants it.
/// </summary>
/// <remarks>
/// <para>
/// What it will move is narrow on purpose. The list comes from a file somebody else made, so only a
/// file whose name is exactly one the pack asked for is taken, only when it is finished (not a
/// partial download, not still growing) and, for a jar or a zip, only when it really is a zip. It
/// goes into the folder the list names inside the server folder, never over a file already there.
/// Nothing the pack supplies is ever run: there is no downloader and no script in this path.
/// </para>
/// <para>
/// A file is moved, not copied: it was only in Downloads on its way here, and a second copy of
/// dozens of mods would be left behind for the person to find.
/// </para>
/// </remarks>
public sealed class MissingFilesAssistant
{
    private readonly string _serverFolder;
    private readonly string _downloads;
    private readonly List<MissingFile> _remaining;
    private readonly Dictionary<string, long> _seen = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="serverFolder">The server the files are for.</param>
    /// <param name="files">What is still missing.</param>
    /// <param name="downloads">The folder the browser saves into; the person's own by default.</param>
    public MissingFilesAssistant(string serverFolder, IEnumerable<MissingFile> files, string? downloads = null)
    {
        _serverFolder = serverFolder;
        _downloads = downloads ?? DownloadsFolder();
        _remaining = files.ToList();
        Total = _remaining.Count;
    }

    /// <summary>How many files there were when this began.</summary>
    public int Total { get; }

    /// <summary>What is still to be brought, in the pack's order.</summary>
    public IReadOnlyList<MissingFile> Remaining => _remaining;

    /// <summary>How many are already in place.</summary>
    public int Placed => Total - _remaining.Count;

    /// <summary>The next file to ask for, or null when none is left.</summary>
    public MissingFile? Next => _remaining.FirstOrDefault();

    /// <summary>The folder being watched.</summary>
    public string Downloads => _downloads;

    /// <summary>
    /// Looks in the Downloads folder once, and moves in whatever the pack asked for that has finished
    /// downloading. Call it again after a moment: a file is only taken when it has stopped growing
    /// between two calls.
    /// </summary>
    /// <returns>The files placed by this call.</returns>
    public IReadOnlyList<MissingFile> Collect()
    {
        var placed = new List<MissingFile>();
        foreach (var file in _remaining.ToList())
        {
            if (!TryPlace(file)) continue;
            _remaining.Remove(file);
            placed.Add(file);
        }

        if (placed.Count > 0) PendingFiles.Save(_serverFolder, _remaining);
        return placed;
    }

    private bool TryPlace(MissingFile file)
    {
        if (!AtomicDownload.IsSafeFileName(file.FileName) || !AtomicDownload.IsSafeFileName(file.Folder)) return false;

        var source = Path.Combine(_downloads, file.FileName);
        var destination = Path.Combine(_serverFolder, file.Folder, file.FileName);
        try
        {
            if (!File.Exists(source)) return false;
            if (File.Exists(destination))
            {
                // Put there by hand meanwhile: nothing left to ask for, and nothing to overwrite.
                return true;
            }

            var size = new FileInfo(source).Length;
            // Still being written, or only just seen: wait for the next look.
            if (size == 0 || !_seen.TryGetValue(file.FileName, out var before) || before != size)
            {
                _seen[file.FileName] = size;
                return false;
            }

            // A browser keeps its partial file under another name, so a name match is a finished one;
            // the open below also refuses a file something still holds.
            using (new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.None)) { }
            if (IsArchive(file.FileName) && !IsZip(source)) return false;

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Move(source, destination, overwrite: false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsArchive(string name) =>
        name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    private static bool IsZip(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            return zip.Entries.Count > 0;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>
    /// The folder the browser saves into. Windows lets a person move it, so it is asked for rather
    /// than assumed to sit in the profile.
    /// </summary>
    public static string DownloadsFolder()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
                if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var path) == 0 &&
                    Marshal.PtrToStringUni(path) is { Length: > 0 } found)
                {
                    Marshal.FreeCoTaskMem(path);
                    return found;
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                // Falls back to the usual place.
            }
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
}
