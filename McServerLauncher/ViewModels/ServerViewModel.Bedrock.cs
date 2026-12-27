using Avalonia.Threading;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>
/// What only a Bedrock server has: its guest list, its world's rules, settings it takes while it runs,
/// and the questions the app asks it because its console does not say.
/// </summary>
public sealed partial class ServerViewModel
{
    /// <summary>How long the answer about the rules is kept out of the console.</summary>
    private static readonly TimeSpan RulesPatience = TimeSpan.FromSeconds(5);

    private readonly BedrockPlayerCount _bedrockCount = new();

    /// <summary>When the app asked for the rules, so that its own answer is not shown.</summary>
    private DateTime? _rulesAskedAt;

    /// <summary>How often it is looked whether there is something to do about a new version.</summary>
    private static readonly TimeSpan UpdateTick = TimeSpan.FromMinutes(10);

    private DispatcherTimer? _bedrockUpdateTimer;
    private BedrockUpdateViewModel? _bedrockUpdate;

    /// <summary>Keeps a Bedrock server up to date. Does nothing on any other.</summary>
    public BedrockUpdateViewModel BedrockUpdate => _bedrockUpdate ??= new BedrockUpdateViewModel(Config,
        new BedrockUpdateHost(
            IsRunning: () => _process.IsRunning,
            CanStart: () => CanStart,
            AskOnline: AskBedrockCountAsync,
            SetConverting: on => IsConverting = on,
            TellPlayers: text => SendAndEcho("say " + text),
            StopAsync: () => BackupCoordinator.StopAsync(() => _process.StopAsync(StopTimeout), backupAfter: false),
            StartAsync: () => StartInternalAsync(isAutoRestart: true),
            BackUpAsync: () => BackUpBedrockAsync(HorizonUpdate.BeforeUpdate),
            RestoreAsync: RestoreBedrockAsync,
            Say: OnConsoleLine,
            Save: () => ConfigChanged?.Invoke()));

    private BedrockPacksViewModel? _packs;

    /// <summary>The packs of the world a Bedrock server plays.</summary>
    public BedrockPacksViewModel Packs => _packs ??=
        new BedrockPacksViewModel(Config, () => _process.IsRunning, () => CurrentWorld);

    /// <summary>Whether the Packs tab has anything to say.</summary>
    public bool HasPacksTab => IsBedrock;

    private bool IsBedrock => ServerTypeCatalog.IsBedrock(Config.Type);

    /// <summary>The people on the guest list, as the file has them.</summary>
    internal IReadOnlyList<string> Guests => BedrockGuestList.Read(Config.FolderPath);

    /// <summary>
    /// How many are on, or null when there is no telling. Counted from the console for a Java server;
    /// a Bedrock one is asked.
    /// </summary>
    private int? OnlineCount =>
        IsBedrock ? _bedrockCount.Online
        : _process.PlayerTrackingReliable ? Players.ConnectedPlayers.Count
        : null;

    /// <summary>
    /// Puts <paramref name="name"/> on the guest list, or takes them off: through the console while the
    /// server runs, since the file is the server's then, and straight into the file while it is stopped.
    /// </summary>
    internal void SetGuest(string name, bool invited)
    {
        if (_process.IsRunning)
        {
            SendAndEcho(invited ? BedrockGuestList.AddCommand(name) : BedrockGuestList.RemoveCommand(name));
            _ = RefreshPlayersSoonAsync();
            return;
        }
        if (invited) BedrockGuestList.Add(Config.FolderPath, name);
        else BedrockGuestList.Remove(Config.FolderPath, name);
        Players.RefreshPlayers();
    }

    /// <summary>Shows the guest list again once the server has had time to write it.</summary>
    private async Task RefreshPlayersSoonAsync()
    {
        await Task.Delay(500);
        Players.RefreshPlayers();
    }

    /// <summary>
    /// Gives a running Bedrock server the saved settings it can take without a restart. The rest wait
    /// for the next start, which is what the settings page says.
    /// </summary>
    internal void ApplySavedToBedrock(IReadOnlyDictionary<string, string> changes)
    {
        if (!IsBedrock || !_process.IsRunning) return;
        foreach (var command in BedrockServer.CommandsFor(changes)) SendAndEcho(command);
    }

    // ---------------------------------------------------------------- rules

    /// <summary>Raised on the UI thread when the server says what its world's rules are.</summary>
    internal event Action? WorldRulesChanged;

    /// <summary>The world being played, by its folder.</summary>
    private string CurrentWorld => BedrockWorlds.Current(_properties.Read(Config.PropertiesPath));

    /// <summary>What is known of the rules of the world being played.</summary>
    internal BedrockWorldRules WorldRules => BedrockRules.Read(Config.FolderPath, CurrentWorld);

    /// <summary>
    /// Changes a rule of the world: at once when the server runs, on its next start when it does not.
    /// </summary>
    internal void SetWorldRule(BedrockRule rule, string value)
    {
        if (!BedrockRules.Takes(rule, value)) return;

        var world = CurrentWorld;
        var rules = BedrockRules.Read(Config.FolderPath, world);
        if (State == ServerState.Running)
        {
            SendAndEcho(BedrockRules.SetCommand(rule.Name, value));
            rules.Known[rule.Name] = value;
        }
        else
        {
            rules.Pending[rule.Name] = value;
        }
        BedrockRules.Write(Config.FolderPath, world, rules);
    }

    private void TakeRules(IReadOnlyDictionary<string, string> said)
    {
        try
        {
            var known = new Dictionary<string, string>(said, StringComparer.OrdinalIgnoreCase);
            // What was pending has been typed by now, and this answer came after it.
            BedrockRules.Write(Config.FolderPath, CurrentWorld, new BedrockWorldRules(known, []));
            WorldRulesChanged?.Invoke();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Safe.Note("Bedrock", "the world's rules could not be kept", ex);
        }
    }

    // ---------------------------------------------------------------- worlds

    /// <summary>
    /// Has the server play <paramref name="world"/> from its next start; a new one is made with
    /// <paramref name="seed"/>. The server must be stopped.
    /// </summary>
    internal void PlayWorld(string world, string? seed)
    {
        BedrockWorlds.Choose(Config, world, seed);
        ConfigChanged?.Invoke();
        RefreshFromDisk();
        WorldRulesChanged?.Invoke();
    }

    /// <summary>Writes a world as an <c>.mcworld</c> file.</summary>
    /// <param name="world">Its folder.</param>
    /// <param name="isCurrent">Whether it is the one being played.</param>
    /// <param name="file">Where to.</param>
    internal async Task ExportWorldAsync(string world, bool isCurrent, string file)
    {
        if (!isCurrent || !_process.IsRunning)
        {
            var folder = Config.FolderPath;
            await Task.Run(() => BedrockWorlds.Export(folder, world, file));
            return;
        }

        // The server is writing this one. A backup asks it to hold still, and its zip is laid out as an
        // .mcworld is, so the copy of a running world is a copy of its backup.
        var backup = await BackUpBedrockAsync("manual")
            ?? throw new UserFacingException(Localizer.Get("Worlds_ExportFailed"));
        await Task.Run(() => File.Copy(backup, file, overwrite: true));
    }

    /// <summary>Copies the world and gives the file; null when there is no world yet.</summary>
    private async Task<string?> BackUpBedrockAsync(string trigger)
    {
        var result = await BackupCoordinator.BackupAsync(trigger);
        if (result == BackupResult.Busy) throw new UserFacingException(Localizer.Get("Msg_BackupAlreadyRunning"));
        Backups.RefreshIfLoaded();
        return result == BackupResult.Made
            ? new WorldBackupService().ListBackups(Config).First(b => b.Trigger == trigger).FilePath
            : null;
    }

    private async Task RestoreBedrockAsync(string backup)
    {
        var result = await BackupCoordinator.RestoreAsync(backup, new Progress<string>(OnConsoleLine));
        if (result != RestoreResult.Restored)
            throw new UserFacingException(Localizer.Get(result == RestoreResult.Busy
                ? "Msg_BackupAlreadyRunning"
                : "Backup_RestoreNeedsStopped"));
        Backups.RefreshIfLoaded();
    }

    /// <summary>Begins looking for new versions, once the app shows its servers.</summary>
    private void ActivateBedrock()
    {
        if (!IsBedrock) return;
        _bedrockUpdateTimer ??= NewTimer(UpdateTick, (_, _) => _ = BedrockUpdate.TickAsync(DateTime.UtcNow));
        _bedrockUpdateTimer.Start();
        _ = BedrockUpdate.TickAsync(DateTime.UtcNow);
    }

    // ---------------------------------------------------------------- following the server

    /// <summary>The server accepts players: gives it what was waiting for it, and asks what it does not say.</summary>
    private void BedrockReady()
    {
        if (!IsBedrock) return;

        // Without a saved key it makes up a new identity on every start, and each player would be asked
        // to trust it again.
        if (!BedrockServer.HasIdentity(Config.FolderPath)) SendAndEcho(BedrockServer.SaveIdentityCommand);

        foreach (var (name, value) in WorldRules.Pending) SendAndEcho(BedrockRules.SetCommand(name, value));
        _rulesAskedAt = DateTime.UtcNow;
        _process.SendCommand(BedrockRules.QueryCommand);
        _ = LearnBedrockProtocolAsync();
    }

    /// <summary>Notes the protocol the server speaks, to answer with the same one while it sleeps.</summary>
    private async Task LearnBedrockProtocolAsync()
    {
        if (_properties.GetServerPort(Config.PropertiesPath) is not { } port
            || await BedrockStatus.ProtocolAsync(port) is not { } protocol) return;
        UiThread.Run(() =>
        {
            if (Config.BedrockProtocol == protocol) return;
            Config.BedrockProtocol = protocol;
            ConfigChanged?.Invoke();
        });
    }

    /// <summary>Asks how many are on, when it is time. Called off the stats timer.</summary>
    private void AskBedrockCountIfDue()
    {
        if (!IsBedrock || State != ServerState.Running) return;
        if (_bedrockCount.IsDue(DateTime.UtcNow)) _ = AskBedrockCountAsync();
        UpdatePlayerCount();
    }

    private Task<int?> AskBedrockCountAsync()
    {
        if (_bedrockCount.Pending is { } asked) return asked;
        var answer = _bedrockCount.Asked(DateTime.UtcNow);
        _process.SendCommand(BedrockPlayerCount.Command);
        return answer;
    }

    /// <summary>Somebody seems to have come or gone: asks who is on without waiting for the clock.</summary>
    /// <remarks>Not at once: the line is written when they connect, and they are not on the list until they are in.</remarks>
    private async Task AskWhoIsOnSoonAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(2));
        if (State == ServerState.Running) await AskBedrockCountAsync();
    }

    private void ForgetBedrockRun()
    {
        _bedrockCount.Reset();
        _rulesAskedAt = null;
    }

    /// <summary>
    /// Reads a line of a Bedrock server for what the app asked it. On the output's own thread.
    /// </summary>
    /// <returns>Whether the line was an answer to the app, and so is not for the console.</returns>
    private bool ReadBedrockLine(string line)
    {
        if (!IsBedrock) return false;
        if (_bedrockCount.Swallow(line)) return true;

        if (BedrockConsole.ParsePlayer(line) is { } player)
        {
            UiThread.Run(() =>
            {
                if (player.Account is { } account) Players.LearnAccount(player.Name, account);
                _ = AskWhoIsOnSoonAsync();
            });
            return false;
        }

        if (BedrockConsole.ParseVersion(line) is { } running)
        {
            UiThread.Run(() =>
            {
                // It can have been updated by hand, and an adopted folder does not say which it has.
                if (Config.GameVersion == running.Version) return;
                Config.GameVersion = running.Version;
                Config.BedrockPreview = running.Preview;
                ConfigChanged?.Invoke();
                BedrockUpdate.VersionChanged();
            });
        }

        if (BedrockRules.Parse(line) is not { } rules) return false;
        UiThread.Run(() => TakeRules(rules));
        var mine = _rulesAskedAt is { } asked && DateTime.UtcNow - asked < RulesPatience;
        _rulesAskedAt = null;
        return mine;
    }

    private void SendAndEcho(string command)
    {
        OnConsoleLine("> " + command, ConsoleLineKind.Command);
        _process.SendCommand(command);
    }
}
