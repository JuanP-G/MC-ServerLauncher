using System;
using System.Collections.Concurrent;
using System.IO;

namespace McServerLauncher.Services;

/// <summary>
/// Writing a config file the app owns: only when it actually changed, and never half-written.
/// </summary>
/// <remarks>
/// <para>
/// Both halves earn their place. Geyser's <c>config.yml</c> is rewritten by the address refresh
/// every thirty seconds for as long as the server runs, and an unconditional
/// <see cref="File.WriteAllText(string,string)"/> there means the file is destroyed and recreated a
/// hundred and twenty times an hour to end up byte-for-byte identical — which also turns any bug in
/// what is written into something that reaches disk on its own, with nobody touching anything.
/// </para>
/// <para>
/// And the write goes through a temporary file for the same reason
/// <see cref="AtomicJsonFile"/> does: cut the power in the middle of the direct version and the
/// server is left with a truncated config that Geyser cannot parse.
/// </para>
/// </remarks>
public static class AtomicTextFile
{
    /// <summary>One write at a time per file: two File.Replace on one target can refuse each other.</summary>
    private static readonly ConcurrentDictionary<string, object> Writing = new(FilePaths.Comparer);

    /// <summary>
    /// Writes <paramref name="text"/> to <paramref name="path"/> unless it is already there.
    /// </summary>
    /// <returns>True when the file was written, false when it already said exactly this.</returns>
    public static bool WriteIfChanged(string path, string text)
    {
        // The comparison reads the file, and an open read refuses another writer's replace.
        lock (GateOf(path)) return Compare(path, text);
    }

    /// <summary>
    /// Reads a file the app may be writing at that moment, without getting in the way of the write.
    /// </summary>
    /// <remarks>
    /// <see cref="File.ReadAllText(string)"/> does not share the file for deletion, so on Windows a
    /// check reading it in the background makes the replace of a save fail as "in use", and the
    /// folder impossible to delete, for as long as it reads.
    /// </remarks>
    public static string Read(string path)
    {
        using var reader = OpenShared(path);
        return reader.ReadToEnd();
    }

    /// <summary>The open file behind <see cref="Read"/>, for a test to hold it half way.</summary>
    internal static StreamReader OpenShared(string path) =>
        new(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

    private static object GateOf(string path) => Writing.GetOrAdd(Path.GetFullPath(path), _ => new object());

    private static bool Compare(string path, string text)
    {
        if (File.Exists(path))
        {
            try
            {
                if (File.ReadAllText(path) == text) return false;
            }
            catch
            {
                // Unreadable: fall through and write. Refusing to write because the comparison
                // failed would leave a file that may be the corrupt one exactly as it is.
            }
        }

        Swap(path, tmp => File.WriteAllText(tmp, text));
        return true;
    }

    /// <summary>Writes <paramref name="bytes"/> to <paramref name="path"/>, never half-written.</summary>
    /// <remarks>For the one binary file the app writes into a server's folder, its icon.</remarks>
    public static void Write(string path, byte[] bytes) => Swap(path, tmp => File.WriteAllBytes(tmp, bytes));

    /// <summary>Writes beside the file under a name of this write's own, then moves it into place.</summary>
    private static void Swap(string path, Action<string> write)
    {
        // A shared name let two writers of one config truncate each other's half-written copy.
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        lock (GateOf(path))
        {
            try
            {
                write(tmp);

                if (File.Exists(path))
                    File.Replace(tmp, path, null);
                else
                    File.Move(tmp, path);
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }
    }
}
