using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace McServerLauncher.Services;

/// <summary>
/// Protects small secrets (like the Playit API key) at rest, on every platform:
/// - Windows: DPAPI scoped to the current user, stored as "dpapi:" + base64. Only the same
///   Windows user on the same machine can decrypt it.
/// - Linux/macOS: AES-256-GCM with a random per-user key kept in a file only the user can read
///   (0600), stored as "aes:" + base64(nonce | tag | ciphertext).
/// Both protect the settings file against other users and accidental leaks (backups, sharing the
/// file); neither protects against malware already running as the same user — DPAPI can't either.
/// </summary>
public static class SecretProtector
{
    private const string DpapiPrefix = "dpapi:";
    private const string AesPrefix = "aes:";

    private const int KeySize = 32;   // AES-256
    private const int NonceSize = 12; // AES-GCM standard nonce
    private const int TagSize = 16;   // AES-GCM standard tag

    /// <summary>Key file next to settings.json (%APPDATA%/.config equivalent per platform).</summary>
    private static string KeyFilePath => AppPaths.In(".secret.key");

    /// <summary>True if <paramref name="stored"/> is a protected blob written by us.</summary>
    public static bool IsProtected(string? stored) =>
        stored?.StartsWith(DpapiPrefix, StringComparison.Ordinal) == true
        || stored?.StartsWith(AesPrefix, StringComparison.Ordinal) == true;

    /// <summary>
    /// Tries to protect <paramref name="plain"/> (idempotent: empty or already-protected input
    /// succeeds unchanged). Returns false when encryption fails (DPAPI unavailable, key file not
    /// writable…), leaving <paramref name="result"/> as the original plaintext so the CALLER
    /// decides what to do — a secret is never silently downgraded to plaintext on disk anymore:
    /// <see cref="AppSettingsService.Save"/> refuses to persist it and warns instead.
    /// </summary>
    public static bool TryProtect(string? plain, out string? result)
    {
        result = plain;
        if (string.IsNullOrEmpty(plain) || IsProtected(plain)) return true;

        try
        {
            if (OperatingSystem.IsWindows())
            {
                var bytes = ProtectedData.Protect(
                    Encoding.UTF8.GetBytes(plain), optionalEntropy: null, DataProtectionScope.CurrentUser);
                result = DpapiPrefix + Convert.ToBase64String(bytes);
            }
            else
            {
                result = AesPrefix + Convert.ToBase64String(EncryptAesGcm(plain));
            }
            return true;
        }
        catch
        {
            result = plain;
            return false;
        }
    }

    /// <summary>
    /// Returns the plaintext for <paramref name="stored"/>. Unprotected values pass through
    /// unchanged (legacy settings). If the blob can't be decrypted (another user/machine, missing
    /// key file, or a blob from another OS), returns empty so the app simply asks for the key again.
    /// </summary>
    public static string Unprotect(string stored)
    {
        if (!IsProtected(stored)) return stored;

        try
        {
            if (stored.StartsWith(DpapiPrefix, StringComparison.Ordinal))
            {
                if (!OperatingSystem.IsWindows()) return string.Empty;
                var bytes = Convert.FromBase64String(stored[DpapiPrefix.Length..]);
                return Encoding.UTF8.GetString(
                    ProtectedData.Unprotect(bytes, optionalEntropy: null, DataProtectionScope.CurrentUser));
            }
            return DecryptAesGcm(Convert.FromBase64String(stored[AesPrefix.Length..]));
        }
        catch
        {
            return string.Empty;
        }
    }

    private static byte[] EncryptAesGcm(string plain)
    {
        var key = GetOrCreateKey(KeyFilePath);
        var plainBytes = Encoding.UTF8.GetBytes(plain);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var cipher = new byte[plainBytes.Length];

        using var gcm = new AesGcm(key, TagSize);
        gcm.Encrypt(nonce, plainBytes, cipher, tag);

        var payload = new byte[NonceSize + TagSize + cipher.Length];
        nonce.CopyTo(payload, 0);
        tag.CopyTo(payload, NonceSize);
        cipher.CopyTo(payload, NonceSize + TagSize);
        return payload;
    }

    private static string DecryptAesGcm(byte[] payload)
    {
        if (payload.Length < NonceSize + TagSize)
            throw new CryptographicException("Payload too short.");

        var key = ReadKey(KeyFilePath) ?? throw new CryptographicException("Key file not found.");
        var nonce = payload.AsSpan(0, NonceSize);
        var tag = payload.AsSpan(NonceSize, TagSize);
        var cipher = payload.AsSpan(NonceSize + TagSize);
        var plain = new byte[cipher.Length];

        using var gcm = new AesGcm(key, TagSize);
        gcm.Decrypt(nonce, cipher, tag, plain);
        return Encoding.UTF8.GetString(plain);
    }

    /// <summary>The key in the file, or null if there is none, it is the wrong size, or it is being written.</summary>
    /// <remarks>
    /// Opened allowing writers: <c>File.ReadAllBytes</c> refuses a file somebody else has open for
    /// writing, which is exactly the state of a key another process is creating right now, and the
    /// exception it threw there was worse than finding nothing yet.
    /// </remarks>
    private static byte[]? ReadKey(string keyFile)
    {
        try
        {
            using var fs = new FileStream(keyFile, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length != KeySize) return null;

            var key = new byte[KeySize];
            fs.ReadExactly(key);
            return key;
        }
        catch (IOException)   // no such file (a subclass), or one that is still being written
        {
            return null;
        }
    }

    /// <summary>The key in <paramref name="keyFile"/>, created first if there is none. A path for the tests.</summary>
    internal static byte[] GetOrCreateKey(string keyFile)
    {
        if (ReadKey(keyFile) is { } existing) return existing;

        Directory.CreateDirectory(Path.GetDirectoryName(keyFile)!);

        // One creator at a time, and the key looked for again once inside: whoever comes second finds
        // the first one's. Moving a file without overwriting is not enough for that, because on Unix
        // .NET looks for the target and then renames, and two creators can both pass the look.
        using var creating = LockForCreation(keyFile + ".lock");

        // An older version of the app takes no lock and writes the key in place: give it a moment.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (ReadKey(keyFile) is { } created) return created;
            if (!File.Exists(keyFile)) break;
            Thread.Sleep(20);
        }

        // No key, or one that is damaged (nothing it encrypted can be recovered either way). Written
        // aside and then moved into place, so that it is never there half written for whoever reads it
        // without the lock.
        var key = RandomNumberGenerator.GetBytes(KeySize);
        var draft = keyFile + ".tmp";   // only the holder of the lock writes it
        File.Delete(draft);             // left behind by a creation that was cut short
        WriteKey(draft, key);
        File.Move(draft, keyFile, overwrite: true);
        return key;
    }

    /// <summary>Holds <paramref name="lockFile"/> open so that no other creator can, until disposed.</summary>
    /// <remarks>
    /// The file stays afterwards: removing it would let a creator waiting on the old one and a creator
    /// opening a new one both believe they hold it.
    /// </remarks>
    private static FileStream LockForCreation(string lockFile)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(lockFile, PrivateFile(FileMode.OpenOrCreate, FileShare.None));
            }
            catch (IOException) when (waited.Elapsed < TimeSpan.FromSeconds(10))
            {
                Thread.Sleep(20);   // somebody else is creating the key
            }
        }
    }

    /// <summary>Options for a file only the current user can read and write (0600 on Unix).</summary>
    private static FileStreamOptions PrivateFile(FileMode mode, FileShare share)
    {
        var options = new FileStreamOptions { Mode = mode, Access = FileAccess.Write, Share = share };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return options;
    }

    /// <summary>Writes the key readable and writable by the current user only (0600 on Unix).</summary>
    /// <remarks>On Windows this path is normally not reached, because DPAPI is used instead.</remarks>
    private static void WriteKey(string keyFile, byte[] key)
    {
        using var fs = new FileStream(keyFile, PrivateFile(FileMode.CreateNew, FileShare.None));
        fs.Write(key);
    }
}
