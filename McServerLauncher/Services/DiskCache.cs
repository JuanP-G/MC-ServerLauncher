using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace McServerLauncher.Services;

/// <summary>
/// The disk half of a cache: one file per key, named by the key's hash, written whole and dropped
/// when it is older than <see cref="MaxAge"/>. <see cref="StoreCache"/> and <see cref="ImageCache"/>
/// keep their own memory halves, which decide what "fresh" and "too much" mean for each.
/// </summary>
internal sealed class DiskCache(string directory, string extension, TimeSpan maxAge)
{
    private int _pruned;

    /// <summary>Entries older than this are deleted the first time something is written.</summary>
    public TimeSpan MaxAge => maxAge;

    /// <summary>Hashes the key, so a remote slug or address can never decide where a file is written.</summary>
    public string PathFor(string key) =>
        Path.Combine(directory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + extension);

    /// <summary>Stores <paramref name="bytes"/> under <paramref name="key"/>. Never throws.</summary>
    public void Write(string key, byte[] bytes)
    {
        try
        {
            PruneOnce();
            Directory.CreateDirectory(directory);
            // Through a temporary file, so a crash mid-write can't leave half an entry, and with its
            // own name, because one key can be written twice at once.
            var path = PathFor(key);
            var temporary = path + "." + Path.GetRandomFileName() + ".tmp";
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            // A cache is an optimisation: a read-only or full disk must never break what reads it.
        }
    }

    private void PruneOnce()
    {
        if (Interlocked.Exchange(ref _pruned, 1) != 0) return;
        try
        {
            if (!Directory.Exists(directory)) return;
            var cutoff = DateTime.UtcNow - maxAge;
            foreach (var file in Directory.EnumerateFiles(directory))
            {
                try { if (File.GetLastWriteTimeUtc(file) < cutoff) File.Delete(file); }
                catch { /* in use or gone: skip */ }
            }
        }
        catch { /* best-effort */ }
    }
}
