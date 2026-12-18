using System.IO;
using System.IO.Compression;

namespace McServerLauncher.Services;

/// <summary>Reading an entry of a jar nobody here wrote, without trusting how big it says it is.</summary>
/// <remarks>
/// A few kilobytes of zip can expand to gigabytes, and the size in the entry's header is whatever
/// the file's author put there, so the bytes are counted as they come out.
/// </remarks>
internal static class ZipEntryReader
{
    /// <summary>Far above any real fabric.mod.json, plugin.yml, mods.toml or manifest.</summary>
    internal const long MaxMetadataBytes = 4L * 1024 * 1024;

    /// <summary>The whole entry in memory.</summary>
    /// <exception cref="InvalidDataException">It expands to more than <paramref name="maxBytes"/>.</exception>
    internal static MemoryStream Open(ZipArchiveEntry entry, long maxBytes = MaxMetadataBytes)
    {
        var copy = new MemoryStream();
        var chunk = new byte[81920];
        using var source = entry.Open();
        int read;
        while ((read = source.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (copy.Length + read > maxBytes)
                throw new InvalidDataException($"{entry.FullName} is larger than {maxBytes} bytes");
            copy.Write(chunk, 0, read);
        }

        copy.Position = 0;
        return copy;
    }
}
