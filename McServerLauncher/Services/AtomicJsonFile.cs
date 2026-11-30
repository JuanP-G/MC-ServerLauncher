using System.IO;
using System.Text.Json;

namespace McServerLauncher.Services;

/// <summary>
/// Atomic load/save for the app's JSON files (servers.json, settings.json), so a crash or power
/// loss mid-write can never truncate them. Writes go to a ".tmp" file that atomically replaces the
/// target, keeping the previous version as ".bak". A corrupt file is quarantined as ".bad" and the
/// ".bak" copy is restored when possible, instead of silently starting from scratch. A file that
/// cannot be opened is not a corrupt one: it is left alone and reported as unreadable.
/// </summary>
public static class AtomicJsonFile
{
    /// <summary>What happened when loading a JSON file.</summary>
    public enum LoadOutcome
    {
        /// <summary>The file was read normally (or didn't exist yet).</summary>
        Ok,

        /// <summary>The file was corrupt; the last good ".bak" copy was restored.</summary>
        RecoveredFromBackup,

        /// <summary>The file was corrupt and there was no usable ".bak"; starting from defaults.</summary>
        CorruptNoBackup,

        /// <summary>
        /// The file is there but could not be opened (held by another program, no permission).
        /// Nothing was moved. Whoever loaded it must not write it: its content is still unknown.
        /// </summary>
        Unreadable
    }

    /// <summary>How often a file that cannot be opened is tried, and the pause between tries.</summary>
    private const int ReadAttempts = 5;
    private const int ReadRetryDelayMs = 100;

    /// <summary>
    /// Serializes <paramref name="value"/> and writes it atomically: the JSON goes to
    /// "&lt;path&gt;.tmp" first and then replaces <paramref name="path"/> in a single filesystem
    /// operation (same volume), keeping the previous content as "&lt;path&gt;.bak". A crash
    /// mid-write leaves at worst a truncated .tmp — never a truncated real file.
    /// </summary>
    public static void Write<T>(string path, T value, JsonSerializerOptions? options = null)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, options));
        if (File.Exists(path))
            File.Replace(tmp, path, path + ".bak");
        else
            File.Move(tmp, path);
    }

    /// <summary>
    /// Reads and deserializes <paramref name="path"/>. If the JSON is corrupt, quarantines it as
    /// "&lt;path&gt;.bad" and tries the last good "&lt;path&gt;.bak" copy (re-writing it as the
    /// real file so the next start is normal). A file that cannot be opened is tried a few times
    /// (an antivirus lets go within moments) and then reported as <see cref="LoadOutcome.Unreadable"/>.
    /// Returns the value (null when the file is missing, unreadable or unrecoverable) plus what
    /// happened, so callers can tell the user instead of failing silently.
    /// </summary>
    public static (T? Value, LoadOutcome Outcome) Load<T>(string path, JsonSerializerOptions? options = null)
        where T : class
    {
        if (!File.Exists(path))
            return (null, LoadOutcome.Ok);

        try
        {
            return (JsonSerializer.Deserialize<T>(ReadText(path), options), LoadOutcome.Ok);
        }
        catch (Exception ex) when (IsAccessError(ex))
        {
            return (null, LoadOutcome.Unreadable);
        }
        catch
        {
            return Recover<T>(path, options);
        }
    }

    /// <summary>What to do with a file whose content is broken.</summary>
    private static (T? Value, LoadOutcome Outcome) Recover<T>(string path, JsonSerializerOptions? options)
        where T : class
    {
        // The backup is read before anything is moved: if it is only locked, both files stay where
        // they are and the next start can still recover.
        T? recovered = null;
        try
        {
            var bak = path + ".bak";
            if (File.Exists(bak))
                recovered = JsonSerializer.Deserialize<T>(ReadText(bak), options);
        }
        catch (Exception ex) when (IsAccessError(ex))
        {
            return (null, LoadOutcome.Unreadable);
        }
        catch { /* the backup is broken too */ }

        // Keep the evidence: move the corrupt file aside instead of overwriting it later.
        try { File.Move(path, path + ".bad", overwrite: true); }
        catch { /* locked/permissions: leave it in place */ }

        if (recovered is null)
            return (null, LoadOutcome.CorruptNoBackup);

        try { Write(path, recovered, options); } // self-heal
        catch { /* not healed now; the value is good and the next save writes it */ }
        return (recovered, LoadOutcome.RecoveredFromBackup);
    }

    private static string ReadText(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return File.ReadAllText(path); }
            catch (Exception ex) when (IsAccessError(ex) && attempt < ReadAttempts)
            {
                Thread.Sleep(ReadRetryDelayMs);
            }
        }
    }

    private static bool IsAccessError(Exception ex) => ex is IOException or UnauthorizedAccessException;
}
