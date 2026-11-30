using System.IO;
using System.Text.Json;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// Loads and saves the list of registered servers in
/// %APPDATA%\McServerLauncher\servers.json.
/// </summary>
public class ServerStorageService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _dataDir;
    private readonly string _filePath;

    /// <summary>Default constructor uses %APPDATA%; <paramref name="dataDir"/> is for tests.</summary>
    /// <remarks>
    /// Same shape as <see cref="AppSettingsService"/>, and for the same reason: without it a test
    /// that goes anywhere near the server list reads and writes the real one on the machine running
    /// it. The two files live together, so whoever supplies a folder supplies it to both.
    /// </remarks>
    public ServerStorageService(string? dataDir = null)
    {
        _dataDir = dataDir ?? AppPaths.DataDir;
        _filePath = Path.Combine(_dataDir, "servers.json");
    }

    /// <summary>
    /// What happened with servers.json on the last <see cref="Load"/>. Anything other than
    /// <see cref="AtomicJsonFile.LoadOutcome.Ok"/> should be surfaced to the user (the UI does it
    /// on startup) instead of silently showing an empty server list.
    /// </summary>
    public AtomicJsonFile.LoadOutcome LastLoadOutcome { get; private set; } = AtomicJsonFile.LoadOutcome.Ok;

    /// <summary>Where a corrupt servers.json is preserved (the ".bad" quarantine file).</summary>
    public string QuarantinedFilePath => _filePath + ".bad";

    /// <summary>
    /// Loads the list of servers. Returns an empty list if there is no file. If the file is
    /// corrupt, the last good ".bak" copy is restored when possible (see <see cref="AtomicJsonFile"/>);
    /// check <see cref="LastLoadOutcome"/> for what happened.
    /// </summary>
    public List<ServerConfig> Load()
    {
        var (list, outcome) = AtomicJsonFile.Load<List<ServerConfig>>(_filePath, JsonOptions);
        LastLoadOutcome = outcome;

        // A server with its own notification settings holds a frozen copy of the colours the app had
        // when it was opened, so it carries the old defaults too.
        foreach (var server in list ?? new List<ServerConfig>())
            NotificationPalette.ModerniseColours(server.Notifications);

        return list ?? new List<ServerConfig>();
    }

    /// <summary>Where the list of servers is kept.</summary>
    public string FilePath => _filePath;

    /// <summary>Saves the list of servers (atomically; the previous version is kept as ".bak").</summary>
    /// <remarks>
    /// Does nothing after a load that could not read the file: the list in memory is then not the
    /// one on disk, and writing it would replace every server with what was added since.
    /// </remarks>
    public void Save(IEnumerable<ServerConfig> servers)
    {
        if (LastLoadOutcome == AtomicJsonFile.LoadOutcome.Unreadable)
        {
            ConsoleLogService.Shared.Log("Launcher",
                "servers.json could not be read at startup; not overwriting it.");
            return;
        }

        Directory.CreateDirectory(_dataDir);
        AtomicJsonFile.Write(_filePath, servers.ToList(), JsonOptions);
    }
}
