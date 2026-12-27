using System.Text.RegularExpressions;
using McServerLauncher.Localization;
using McServerLauncher.Models;

namespace McServerLauncher.Services;

/// <summary>
/// Creates and restores zip backups of a server's world folder — the "level-name" directory from
/// server.properties ("world" by default) — together with the Nether and the End when the server
/// keeps them beside it. Backups live in "&lt;server folder&gt;/backups/"; old ones beyond the
/// configured retention are pruned after each new one.
/// </summary>
/// <remarks>
/// <para>
/// Vanilla and the modded loaders keep every dimension inside the world folder (under
/// <c>DIM-1</c>, <c>DIM1</c> or <c>dimensions/</c>), so that folder alone is the whole world. Paper
/// and Purpur, like every Bukkit server, keep them in sibling folders, <c>world_nether</c> and
/// <c>world_the_end</c>. Those used to be left out: every backup of a Paper server lacked them,
/// and restoring one put an old overworld beside today's Nether and End. See
/// <see cref="WorldLayout.DimensionSuffixes"/>.
/// </para>
/// <para>
/// This class decides when and what; <see cref="WorldLayout"/> knows where the world is,
/// <see cref="WorldZipWriter"/> writes the zip, <see cref="WorldRestorer"/> puts one back and
/// <see cref="BackupStateFile"/> remembers what the last one was a copy of.
/// </para>
/// </remarks>
public partial class WorldBackupService
{
    private readonly ServerPropertiesService _properties = new();

    /// <summary>One backup zip already on disk, as the backups list shows it.</summary>
    /// <param name="FilePath">Full path, which is what a restore reads from.</param>
    /// <param name="FileName">Its name, which is also where the other fields are read from.</param>
    /// <param name="CreatedAt">The file's write time.</param>
    /// <param name="SizeBytes">Size of the zip.</param>
    /// <param name="Trigger">Why it was made ("start", "stop", "manual", "before-restore"), or "?" for a name
    /// this app didn't write.</param>
    public record BackupInfo(string FilePath, string FileName, DateTime CreatedAt, long SizeBytes,
        string Trigger);

    private static string BackupsDir(ServerConfig config) => Path.Combine(config.FolderPath, "backups");

    /// <summary>
    /// The world folder, relative to the server's: level-name, inside <c>worlds/</c> on a Bedrock server.
    /// </summary>
    public string GetLevelName(ServerConfig config) =>
        WorldLayout.WorldNameIn(config.FolderPath, _properties.Read(config.PropertiesPath));

    /// <summary>All backups for this server, newest first.</summary>
    /// <remarks>
    /// Only names ending exactly in <c>.zip</c>: a copy still being written is a <c>.zip.tmp</c>
    /// (see <see cref="WorldZipWriter.PartialSuffix"/>), and Windows' <c>*.zip</c> pattern also matches longer
    /// extensions that merely start with it.
    /// </remarks>
    public IReadOnlyList<BackupInfo> ListBackups(ServerConfig config)
    {
        var dir = BackupsDir(config);
        if (!Directory.Exists(dir)) return Array.Empty<BackupInfo>();

        return Directory.EnumerateFiles(dir, "*.zip")
            .Where(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            .Select(f => new FileInfo(f))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f => new BackupInfo(f.FullName, f.Name, f.LastWriteTime, f.Length, ParseTrigger(f.Name)))
            .ToList();
    }

    /// <summary>
    /// Extracts the trigger from "&lt;level&gt;-&lt;yyyyMMdd-HHmmss&gt;--&lt;trigger&gt;.zip". The double
    /// hyphen right before the trigger is the unambiguous marker: both the level name and the trigger
    /// itself (e.g. "before-restore") may contain single hyphens, so splitting on the last single "-"
    /// would cut in the wrong place.
    /// </summary>
    private static string ParseTrigger(string fileName)
    {
        var noExt = Path.GetFileNameWithoutExtension(fileName);
        var idx = noExt.LastIndexOf("--", StringComparison.Ordinal);
        return idx >= 0 && idx + 2 < noExt.Length ? noExt[(idx + 2)..] : "?";
    }

    /// <summary>
    /// Zips the world folder into backups/. No-op (returns null) if the world doesn't exist yet — a
    /// server that has never been started has nothing to back up. Prunes old backups beyond
    /// <see cref="ServerConfig.BackupRetention"/> afterward; <paramref name="protectFromPruning"/> (if
    /// given) is never deleted by that pruning, even if it would otherwise have aged out — used by
    /// <see cref="RestoreBackupAsync"/> so its own safety-net backup can never delete the very backup
    /// being restored from.
    /// </summary>
    public virtual Task<string?> CreateBackupAsync(ServerConfig config, string trigger,
        IProgress<string>? log = null,
        string? protectFromPruning = null, CancellationToken ct = default) =>
        CreateAsync(config, trigger, log, protectFromPruning, held: null, ct);

    /// <summary>
    /// The same copy of a Bedrock world that is being played on, made from what the server said it
    /// holds still. See <see cref="BedrockLiveBackup"/>.
    /// </summary>
    /// <param name="config">The server, running.</param>
    /// <param name="trigger">Why this backup is being made.</param>
    /// <param name="held">The files the server listed, and how much of each belongs to the copy.</param>
    /// <param name="log">Where the steps are reported.</param>
    /// <param name="ct">Cancels the copy.</param>
    internal virtual Task<string?> CreateHeldBackupAsync(ServerConfig config, string trigger,
        IReadOnlyList<BedrockSavedFile> held, IProgress<string>? log, CancellationToken ct) =>
        CreateAsync(config, trigger, log, protectFromPruning: null, held, ct);

    private async Task<string?> CreateAsync(ServerConfig config, string trigger, IProgress<string>? log,
        string? protectFromPruning, IReadOnlyList<BedrockSavedFile>? held, CancellationToken ct)
    {
        var levelName = GetLevelName(config);
        if (WorldLayout.WorldFolderFor(config, levelName) is not { } worldDir)
        {
            // Said and skipped rather than thrown: this runs before every start, and a backup that
            // cannot be made is not a reason to keep the server down.
            log?.Report(Localizer.Format("Msg_ErrorFmt",
                Localizer.Format("Msg_BackupBadLevelNameFmt", levelName)));
            return null;
        }

        if (!Directory.Exists(worldDir))
        {
            // Quiet for a server that has not generated its world yet; said when there is a world
            // under another name, which would otherwise go without backups with nobody knowing.
            if (WorldLayout.HoldsAWorld(config.FolderPath))
                log?.Report(Localizer.Format("Msg_BackupWorldMissingFmt", levelName));
            return null;
        }

        ct.ThrowIfCancellationRequested();
        var dir = BackupsDir(config);
        Directory.CreateDirectory(dir);
        WorldZipWriter.SweepPartials(dir);
        // The folder's own name, not level-name: "worlds/survival" would otherwise put a slash in
        // the file name and the zip in a folder that does not exist.
        var fileName = FreeName(dir, $"{Path.GetFileName(worldDir)}-{Now():yyyyMMdd-HHmmss}", trigger);
        var zipPath = Path.Combine(dir, fileName);

        log?.Report(Localizer.Format("Msg_BackupCreatingFmt", levelName));

        // Taken before the copy, not after: by then a running server may already have written to
        // the world again, and the record would describe a world this zip does not hold — one the
        // next start would find "up to date" and not copy. Taken first, any change made meanwhile
        // only means the next start makes one copy too many, which is the safe side to be wrong on.
        var dimensions = WorldLayout.DimensionsBeside(config.FolderPath, levelName);
        var fingerprint = await Task.Run(() => BackupStateFile.Fingerprint(worldDir, dimensions), ct);
        var linked = new SortedSet<string>(StringComparer.Ordinal);
        await Task.Run(
            () =>
            {
                if (held is null) WorldZipWriter.Write(worldDir, dimensions, zipPath, linked, OpenForCopy, ct);
                else WorldZipWriter.WriteHeld(worldDir, held, zipPath, OpenForCopy, ct);
            }, ct);

        var sizeMb = new FileInfo(zipPath).Length / (1024.0 * 1024.0);
        log?.Report(Localizer.Format("Msg_BackupCreatedFmt", sizeMb.ToString("0.#")));
        if (linked.Count > 0)
            log?.Report(Localizer.Format("Msg_BackupLinkedFoldersFmt", string.Join(", ", linked)));

        BackupStateFile.Write(dir, new BackupState(fileName, fingerprint));
        PruneOldBackups(config, protectFromPruning);
        return zipPath;
    }

    /// <summary>The clock the file names come from; a test stops it. Production never touches it.</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    /// <summary>
    /// The name for a new backup. The names go down to the second, so a second copy within one gets a
    /// number before the trigger instead of failing because the file is there.
    /// </summary>
    private static string FreeName(string backupsDir, string stem, string trigger)
    {
        var name = $"{stem}--{trigger}.zip";
        for (var n = 2; File.Exists(Path.Combine(backupsDir, name)); n++)
            name = $"{stem}-{n}--{trigger}.zip";
        return name;
    }

    /// <summary>Opens one file of the world for the zip, letting the running server keep it open.</summary>
    /// <remarks>Virtual so a test can make one file fail halfway through a copy.</remarks>
    internal virtual Stream OpenForCopy(string path) =>
        new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    /// <summary>
    /// Whether the world on disk is still the one the last backup copied — so a start or a stop can
    /// skip making another copy of it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A server that sleeps when empty and wakes when somebody presses Join used to leave two backups
    /// per cycle — one on the way down, one on the way up — even when nobody came in. Enough of those
    /// and the retention deleted every copy somebody had actually played in.
    /// </para>
    /// <para>
    /// False whenever there is any doubt: no record, a record naming a zip that is no longer there
    /// (somebody cleared the folder), a world that is missing, or one whose files differ in any way
    /// from what was recorded — including a <c>level-name</c> that now points somewhere else.
    /// </para>
    /// </remarks>
    public virtual bool IsUpToDate(ServerConfig config)
    {
        try
        {
            if (BackupStateFile.Read(BackupsDir(config)) is not { } state) return false;
            if (!File.Exists(Path.Combine(BackupsDir(config), state.Zip))) return false;
            var levelName = GetLevelName(config);
            if (WorldLayout.WorldFolderFor(config, levelName) is not { } worldDir
                || !Directory.Exists(worldDir)) return false;
            return state.Fingerprint == BackupStateFile.Fingerprint(worldDir,
                WorldLayout.DimensionsBeside(config.FolderPath, levelName));
        }
        catch
        {
            return false;   // can't tell: make the copy
        }
    }

    /// <summary>
    /// Records that the world as it is now counts as the last backup, without copying it again.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For a server that ran with nobody playing and nothing typed that changes the world. Minecraft
    /// still writes on the way out — <c>level.dat</c> keeps the time it was last saved — so its files
    /// no longer match the backup, but nothing anybody would want back is in the difference. Does
    /// nothing when there is no backup to point at, so it can never stand in for a missing one.
    /// </para>
    /// <para>
    /// Nor when the server takes commands over RCON (<c>enable-rcon=true</c>): a <c>/fill</c> sent
    /// that way changes the world with nobody joining and nothing typed here, and only the copy can
    /// tell. Other changes nobody joins to make — a farm in the spawn chunks, which tick with nobody
    /// near, or a plugin on a timer — are small enough to wait for the next time somebody plays.
    /// </para>
    /// </remarks>
    public virtual void MarkUnchanged(ServerConfig config)
    {
        try
        {
            if (AcceptsRemoteCommands(config)) return;
            if (BackupStateFile.Read(BackupsDir(config)) is not { } state) return;
            if (!File.Exists(Path.Combine(BackupsDir(config), state.Zip))) return;
            var levelName = GetLevelName(config);
            if (WorldLayout.WorldFolderFor(config, levelName) is not { } worldDir
                || !Directory.Exists(worldDir)) return;
            var fingerprint = BackupStateFile.Fingerprint(worldDir,
                WorldLayout.DimensionsBeside(config.FolderPath, levelName));
            BackupStateFile.Write(BackupsDir(config), state with { Fingerprint = fingerprint });
        }
        catch (Exception ex)
        {
            Safe.Note("Backup", "the world's fingerprint could not be saved, the next start copies again", ex);
            // Best-effort: the next start just makes the copy it would have made anyway.
        }
    }

    /// <summary>
    /// Drops the record of which backup the world is a copy of, so the next start or stop copies it.
    /// </summary>
    internal void ForgetLastBackup(ServerConfig config) => BackupStateFile.Forget(BackupsDir(config));

    private bool AcceptsRemoteCommands(ServerConfig config) =>
        _properties.Read(config.PropertiesPath).TryGetValue("enable-rcon", out var rcon)
        && string.Equals(rcon.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>A backup the app made on its own: before a start, after a stop, or by the clock.</summary>
    internal static bool IsAutomatic(string trigger) => trigger is "start" or "stop" or "auto";

    /// <summary>A backup somebody asked for, directly or by restoring another one.</summary>
    internal static bool IsTheUsers(string trigger) => trigger is "manual" or "before-restore" or "before-update" or "before-rollback";

    /// <summary>
    /// Deletes what is past the retention, counting the automatic backups and the user's own
    /// separately.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One shared count stopped working the day backups started happening by the clock: a server
    /// left running overnight would fill the whole allowance with hourly copies, and the backup
    /// somebody took by hand before trying something — the one they were sure they still had —
    /// would be the first to go.
    /// </para>
    /// <para>
    /// Zips this app did not write (trigger "?") are never deleted at all. They are in the folder
    /// because somebody put them there.
    /// </para>
    /// </remarks>
    private void PruneOldBackups(ServerConfig config, string? protectFromPruning = null)
    {
        var candidates = ListBackups(config);
        if (protectFromPruning is not null)
            candidates = candidates.Where(b => !string.Equals(b.FilePath, protectFromPruning,
                StringComparison.OrdinalIgnoreCase)).ToList();
        if (ServerTypeCatalog.IsBedrock(config.Type))
        {
            // Playing one world must not use up the copies of another, and the one that goes with the
            // previous build is the only way back to it.
            var world = Path.GetFileName(GetLevelName(config));
            var paired = BedrockPrevious.Read(config.FolderPath)?.Backup;
            candidates = candidates.Where(b => b.FileName != paired
                && BedrockWorlds.SameFolder(WorldOf(b.FileName) ?? string.Empty, world)).ToList();
        }

        DeletePast(candidates.Where(b => IsAutomatic(b.Trigger)), config.BackupRetention);
        DeletePast(candidates.Where(b => IsTheUsers(b.Trigger)), config.ManualBackupRetention);
    }

    /// <summary>The world a backup is of, from its name; null when the app did not name it.</summary>
    internal static string? WorldOf(string fileName) =>
        BackupName().Match(fileName) is { Success: true } match ? match.Groups["world"].Value : null;

    /// <summary>
    /// Refuses to put a copy of one world of a Bedrock server where another is.
    /// </summary>
    /// <remarks>
    /// A server of that kind changes world with a click, and its backups are all in one list: restored
    /// blindly, last week's copy of one would replace the other.
    /// </remarks>
    private static void RequireSameWorld(ServerConfig config, string zipPath, string levelName)
    {
        if (!ServerTypeCatalog.IsBedrock(config.Type) || WorldOf(Path.GetFileName(zipPath)) is not { } world
            || BedrockWorlds.SameFolder(world, Path.GetFileName(levelName)))
            return;
        throw new UserFacingException(Localizer.Format("Msg_BedrockBackupOfAnotherWorldFmt", world));
    }

    [GeneratedRegex(@"^(?<world>.+)-\d{8}-\d{6}(?:-\d+)?--[^-]+(?:-[^-]+)*\.zip$", RegexOptions.IgnoreCase)]
    private static partial Regex BackupName();

    private static void DeletePast(IEnumerable<BackupInfo> newestFirst, int keep)
    {
        foreach (var old in newestFirst.Skip(Math.Max(1, keep)))
        {
            try { File.Delete(old.FilePath); }
            catch { /* best-effort */ }
        }
    }

    /// <summary>
    /// Restores a backup, replacing the current world folder entirely. Makes a safety backup of the
    /// CURRENT state first (trigger "before-restore") so the restore itself can be undone. That
    /// safety backup's own retention pruning is not allowed to delete <paramref name="zipPath"/> —
    /// otherwise a tight retention could prune the very backup being restored from before it's read.
    /// </summary>
    public async Task RestoreBackupAsync(ServerConfig config, string zipPath, IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        var levelName = GetLevelName(config);
        RequireSameWorld(config, zipPath, levelName);

        // Checked before anything is touched: what follows deletes this folder recursively, and
        // with level-name set to "." that used to be the whole server, backups — and the zip about
        // to be read — included.
        var worldDir = WorldLayout.WorldFolderFor(config, levelName)
            ?? throw new UserFacingException(
                Localizer.Format("Msg_BackupBadLevelNameFmt", levelName));

        // The server is stopped, so whoever has it open is the game: replacing it would leave the player
        // walking on a world that is no longer there, and saving over the one just restored.
        if (SharedWorld.IsOpenElsewhere(config)) throw new UserFacingException(Localizer.Get("Shared_InUse"));

        if (Directory.Exists(worldDir))
        {
            log?.Report(Localizer.Get("Msg_BackupSafetyNet"));
            await CreateBackupAsync(config, "before-restore", log, protectFromPruning: zipPath, ct: ct);
        }

        log?.Report(Localizer.Get("Msg_BackupRestoring"));
        await Task.Run(() => WorldRestorer.ReplaceWorld(worldDir, zipPath), ct);

        log?.Report(Localizer.Get("Msg_BackupRestored"));
    }
}
