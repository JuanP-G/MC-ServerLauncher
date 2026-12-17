using System.IO;
using System.Linq;
using System.Text.Json;

namespace McServerLauncher.Services;

/// <summary>
/// The files a modpack needs and the app could not bring, kept in the server's own folder so the
/// list survives closing the app and so it goes wherever the folder goes.
/// </summary>
public static class PendingFiles
{
    /// <summary>The file name, inside the server folder.</summary>
    public const string FileName = ".pending-pack-files.json";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Writes the list; an empty one removes the file.</summary>
    public static void Save(string serverFolder, IReadOnlyCollection<MissingFile> files)
    {
        var path = Path.Combine(serverFolder, FileName);
        if (files.Count == 0)
        {
            if (File.Exists(path)) File.Delete(path);
            return;
        }

        File.WriteAllText(path, JsonSerializer.Serialize(files, Options));
    }

    /// <summary>
    /// What is still missing: the saved list minus whatever has since been put in place by hand.
    /// An unreadable file is the same as no file.
    /// </summary>
    public static IReadOnlyList<MissingFile> Load(string serverFolder)
    {
        var path = Path.Combine(serverFolder, FileName);
        if (!File.Exists(path) || new FileInfo(path).Length > MissingList.MaxBytes) return [];

        try
        {
            var saved = JsonSerializer.Deserialize<List<MissingFile>>(File.ReadAllText(path)) ?? [];
            // The file is data from disk, so it gets the checks a pack's list gets.
            return saved
                .Where(f => AtomicDownload.IsSafeFileName(f.FileName) && AtomicDownload.IsSafeFileName(f.Folder) &&
                            !File.Exists(Path.Combine(serverFolder, f.Folder, f.FileName)))
                .Select(f => f with { Url = MissingList.WebPage(f.Url) })
                .ToList();
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            CrashLog.Write("modpack", ex);
            return [];
        }
    }
}
