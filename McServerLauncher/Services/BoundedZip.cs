using System.IO.Compression;

namespace McServerLauncher.Services;

/// <summary>
/// Unpacks a downloaded archive without letting it write outside its folder or fill the disk.
/// </summary>
/// <remarks>
/// The limits are far above any server build and exist for an archive that is not one. Each caller
/// passes its own error, because what to do about a bad archive depends on whose it was.
/// </remarks>
internal static class BoundedZip
{
    /// <summary>The most an archive may hold once unpacked.</summary>
    internal const long MaxUnpackedBytes = 2L << 30;

    /// <summary>The most files and folders an archive may hold.</summary>
    internal const int MaxEntries = 20_000;

    /// <summary>Unpacks <paramref name="archive"/> into <paramref name="destination"/>.</summary>
    internal static void Unpack(string archive, string destination, Func<Exception> badArchive, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(archive);
        if (zip.Entries.Count > MaxEntries) throw badArchive();

        long total = 0;
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            total += entry.Length;
            if (total > MaxUnpackedBytes) throw badArchive();

            var target = Inside(destination, entry.FullName, badArchive);
            if (entry.FullName.EndsWith('/'))
            {
                Directory.CreateDirectory(target);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    /// <summary>Where an entry lands, which must be inside <paramref name="folder"/>.</summary>
    internal static string Inside(string folder, string entryName, Func<Exception> badArchive)
    {
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(Path.Combine(root, entryName));
        return target.StartsWith(root, StringComparison.Ordinal) ? target : throw badArchive();
    }
}
