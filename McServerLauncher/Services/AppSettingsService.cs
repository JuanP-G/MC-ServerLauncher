using System.IO;
using System.Text.Json;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>Loads and saves the global settings in %APPDATA%\McServerLauncher\settings.json.</summary>
public class AppSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _dataDir;
    private readonly string _filePath;

    /// <summary>Default constructor uses %APPDATA%; <paramref name="dataDir"/> is for tests.</summary>
    public AppSettingsService(string? dataDir = null)
    {
        _dataDir = dataDir ?? AppPaths.DataDir;
        _filePath = Path.Combine(_dataDir, "settings.json");
    }

    /// <summary>
    /// True when the last <see cref="Save"/> could not encrypt the Playit key: the key was NOT
    /// written to disk (a secret is never persisted in plaintext) and keeps working only for this
    /// session. The failure is also recorded in the daily log; the UI shows a one-time warning.
    /// </summary>
    public bool LastSaveCouldNotProtectKey { get; private set; }

    /// <summary>What happened with settings.json on the last <see cref="Load"/>.</summary>
    public AtomicJsonFile.LoadOutcome LastLoadOutcome { get; private set; } = AtomicJsonFile.LoadOutcome.Ok;

    /// <summary>Where the settings are kept.</summary>
    public string FilePath => _filePath;

    public AppSettings Load()
    {
        try
        {
            // Corrupt file → the last good ".bak" copy is restored automatically; if there is none,
            // falling back to defaults is fine for settings (nothing irreplaceable lives here).
            var (loaded, outcome) = AtomicJsonFile.Load<AppSettings>(_filePath, JsonOptions);
            LastLoadOutcome = outcome;
            var settings = loaded ?? new AppSettings();

            // A file from before the notices were toned down still holds the old default colours.
            NotificationPalette.ModerniseColours(settings.Notifications);

            // Playit secrets are stored encrypted (DPAPI on Windows, AES elsewhere); callers always
            // see the plaintext. A plaintext secret written by an older version is migrated
            // (re-saved encrypted) right away — but only if encryption actually works right now:
            // re-saving while it's broken would drop the secret from a file that already contained
            // it in plaintext, i.e. destroy data without making anything safer.
            var needsMigration = false;
            settings.PlayitApiKey = DecryptTracking(settings.PlayitApiKey, ref needsMigration);
            settings.PlayitAgentSecretKey = DecryptTracking(settings.PlayitAgentSecretKey,
                ref needsMigration);
            settings.PlayitInstalledSecretKey = DecryptTracking(settings.PlayitInstalledSecretKey,
                ref needsMigration);

            if (needsMigration)
            {
                if (SecretProtector.TryProtect(settings.PlayitApiKey, out _) &&
                    SecretProtector.TryProtect(settings.PlayitAgentSecretKey, out _) &&
                    SecretProtector.TryProtect(settings.PlayitInstalledSecretKey, out _))
                    Save(settings);
                else
                    ConsoleLogService.Shared.Log("Launcher",
                        "Could not encrypt a legacy plaintext Playit secret (protection unavailable); leaving settings.json unchanged.");
            }
            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    /// <summary>The saved language and nothing else, for before any window exists.</summary>
    /// <remarks>
    /// <see cref="App"/> needs only this, and used to call <see cref="Load"/> for it — decrypting the
    /// Playit keys and, for an older file, migrating and saving it — just before the main view model
    /// did all of that again.
    /// </remarks>
    public string? LoadLanguage()
    {
        try
        {
            var (loaded, _) = AtomicJsonFile.Load<AppSettings>(_filePath, JsonOptions);
            return loaded?.Language;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Writes the settings.</summary>
    /// <remarks>
    /// Does nothing after a load that could not read the file: the caller then holds the defaults,
    /// and writing them would drop the Playit key and every preference the file still has.
    /// </remarks>
    /// <returns>
    /// False when the file was left alone because it could not be read when the app started.
    /// </returns>
    /// <exception cref="IOException">The file could not be written.</exception>
    public bool Save(AppSettings settings)
    {
        if (LastLoadOutcome == AtomicJsonFile.LoadOutcome.Unreadable)
        {
            ConsoleLogService.Shared.Log("Launcher",
                "settings.json could not be read; not overwriting it.");
            return false;
        }

        Directory.CreateDirectory(_dataDir);

        // Write a copy with the secrets protected, so the caller's instance keeps the usable
        // plaintext. If encryption fails (DPAPI unavailable, key file not writable…), REFUSE to
        // persist that secret rather than silently downgrading it to plaintext on disk (SEG-4): the
        // in-memory session keeps working and the app will simply ask for it again next time.
        var legacyOk = SecretProtector.TryProtect(settings.PlayitApiKey, out var protectedKey);
        var agentOk = SecretProtector.TryProtect(settings.PlayitAgentSecretKey, out var protectedAgent);
        var installedOk = SecretProtector.TryProtect(settings.PlayitInstalledSecretKey, out var protectedInstalled);
        LastSaveCouldNotProtectKey = !legacyOk || !agentOk || !installedOk;
        if (!legacyOk) protectedKey = string.Empty;
        if (!agentOk) protectedAgent = string.Empty;
        if (!installedOk) protectedInstalled = string.Empty;
        if (LastSaveCouldNotProtectKey)
            ConsoleLogService.Shared.Log("Launcher",
                "Could not encrypt a Playit secret (DPAPI/key-file failure); it was NOT saved to disk and will be asked for again.");

        // Copy everything, then replace only the secrets. This used to name each property it
        // wanted to keep, so the tray preferences — added later — were never written at all: they
        // worked for the session and reverted on restart.
        var toWrite = settings.ShallowCopy();
        toWrite.PlayitApiKey = protectedKey;
        toWrite.PlayitAgentSecretKey = protectedAgent;
        toWrite.PlayitInstalledSecretKey = protectedInstalled;
        AtomicJsonFile.Write(_filePath, toWrite, JsonOptions);
        return true;
    }

    /// <summary>
    /// Decrypts a stored secret; flags <paramref name="needsMigration"/> if it was plaintext.
    /// </summary>
    private static string? DecryptTracking(string? stored, ref bool needsMigration)
    {
        if (string.IsNullOrEmpty(stored)) return stored;
        if (!SecretProtector.IsProtected(stored)) needsMigration = true;
        return SecretProtector.Unprotect(stored);
    }
}
