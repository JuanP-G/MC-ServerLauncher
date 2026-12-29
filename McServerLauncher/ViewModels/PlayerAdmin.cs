using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>What <see cref="PlayerAdmin"/> needs to know about, and to be able to do to, its server.</summary>
internal interface IPlayerAdminHost
{
    /// <summary>The server's configuration.</summary>
    ServerConfig Config { get; }

    /// <summary>Whether the server process is up, i.e. commands can be sent to it.</summary>
    bool IsProcessRunning { get; }

    /// <summary>What this server's Floodgate puts in front of a Bedrock player's name.</summary>
    string FloodgatePrefix => PlayerNames.DefaultFloodgatePrefix;

    /// <summary>Whether the whitelist switch is shown as on.</summary>
    bool WhitelistEnabled { get; }

    /// <summary>Types a command into the server's console.</summary>
    void SendToConsole(string command);

    /// <summary>Echoes a command the user caused into the console, as the user's own.</summary>
    void Echo(string command);

    /// <summary>Writes a line of the launcher's own in the console.</summary>
    void Say(string line);

    /// <summary>Re-reads the whitelist and its switch from disk into what is on screen.</summary>
    void RefreshWhitelist();

    /// <summary>Re-reads the player lists (ops, bans, known players, whitelist) from disk.</summary>
    void RefreshPlayers();

    /// <summary>Something is about to be done, so what went wrong with the last thing no longer matters.</summary>
    void Starting() { }

    /// <summary>The UUID this player was last seen with, when the app has it; null otherwise.</summary>
    string? KnownUuid(string name) => null;

    /// <summary>Shows the whitelist switch as on or off without reading the file.</summary>
    void ShowWhitelistEnabled(bool on);

    /// <summary>Puts the whitelist switch back on the real state after it flipped itself.</summary>
    void ResyncWhitelistSwitch();
}

/// <summary>
/// What an owner can do to a server's players — op, ban, kick, whitelist — through the server's
/// console while it runs and straight into its files while it does not.
/// </summary>
/// <remarks>
/// <para>
/// The two paths are the point: with the server up, the change must go through its own command or the
/// server overwrites it from memory on the next save; with it down, the file is edited directly.
/// Every method here takes the name as typed and validates it first (see
/// <see cref="ValidNameOrWarn"/>), because the name ends up inside a command sent over stdin.
/// </para>
/// <para>
/// The lists on screen belong to the view model, which hands this class a host to refresh them
/// through. This class only knows how to change the truth underneath.
/// </para>
/// </remarks>
internal sealed class PlayerAdmin
{
    private readonly IPlayerAdminHost _host;
    private readonly ServerPropertiesService _properties;
    private readonly WhitelistService _whitelist;
    private readonly PlayersService _players;
    private readonly PlayerUuids _uuids;

    /// <summary>What the settings page saved into server.properties while the server ran.</summary>
    private readonly PropertiesSavedWhileRunning _savedWhileRunning = new();

    public PlayerAdmin(IPlayerAdminHost host, ServerPropertiesService properties,
        WhitelistService whitelist, PlayersService players, PlayerUuids? uuids = null)
    {
        _host = host;
        _properties = properties;
        _whitelist = whitelist;
        _players = players;
        _uuids = uuids ?? new PlayerUuids();
    }

    private ServerConfig Config => _host.Config;

    /// <summary>Forgets what was saved while running: the next start reads the file as it is.</summary>
    public void ServerStopped() => _savedWhileRunning.Clear();

    // ---------------------------------------------------------------- names

    /// <summary>
    /// Validates a player name before it's embedded in a console command sent over stdin or
    /// written to the whitelist/ban files. Only real Minecraft names pass
    /// (letters/digits/underscore, 1-16 chars — the same rule <see cref="PlayerNames"/>
    /// holds for join/leave detection): this both blocks command injection (a "\n" would add a
    /// second console command) and confusing extra arguments (a name with spaces would turn
    /// "ban a b" into banning "a" with reason "b"). Returns the trimmed name, or null after
    /// logging a clear message when the input isn't a valid name.
    /// </summary>
    /// <param name="name">What the owner typed.</param>
    /// <param name="bedrockToo">Also accept a Bedrock player's name, with the prefix this server's Floodgate gives it.
    /// Only for commands on a player the server has seen; never for a name that is new to it.</param>
    public string? ValidNameOrWarn(string? name, bool bedrockToo = false)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return null;
        _host.Starting();
        if (bedrockToo ? PlayerNames.IsOnServer(name, _host.FloodgatePrefix) : PlayerNames.IsValid(name))
            return name;

        // Show what was rejected, defanged for display (no line breaks, capped length).
        var shown = name.Replace("\r", "").Replace("\n", " ");
        if (shown.Length > 32) shown = shown[..32] + "…";
        _host.Say(Localizer.Format("Msg_InvalidPlayerNameFmt", shown));
        return null;
    }

    // ---------------------------------------------------------------- whitelist

    /// <summary>Adds a player to the whitelist and switches the whitelist on if it was off.</summary>
    /// <returns>Whether the name was valid and went in.</returns>
    public async Task<bool> AddToWhitelistAsync(string? typed)
    {
        var name = ValidNameOrWarn(typed);
        if (name is null) return false;

        try
        {
            if (GoesByOfflineUuid())
            {
                await _whitelist.AddAsync(Config.FolderPath, name, onlineMode: false);
                await CommandAndWaitAsync("whitelist reload");
            }
            else if (_host.IsProcessRunning)
            {
                _host.Echo($"whitelist add {name}");
                _host.SendToConsole($"whitelist add {name}");
                await Task.Delay(500);
            }
            else
            {
                var props = _properties.Read(Config.PropertiesPath);
                var online = ServerPropertiesService.GetBool(props, "online-mode", fallback: true);
                await _whitelist.AddAsync(Config.FolderPath, name, online);
            }
            _host.RefreshWhitelist();

            // Somebody adding a name means they want a list that counts. Before, the name went in
            // and nothing changed until they also found the switch in Configurar.
            if (!_host.WhitelistEnabled) await SetWhitelistAsync(true);
            return true;
        }
        catch (Exception ex)
        {
            _host.Say(Localizer.Format("Msg_WhitelistError", ErrorMessages.Describe(ex)));
            return false;
        }
    }

    /// <summary>Takes a player off the whitelist.</summary>
    public async Task RemoveFromWhitelistAsync(string? typed)
    {
        if (ValidNameOrWarn(typed) is not { } name) return;

        try
        {
            if (GoesByOfflineUuid())
            {
                _whitelist.Remove(Config.FolderPath, name);
                await CommandAndWaitAsync("whitelist reload");
            }
            else if (_host.IsProcessRunning)
            {
                _host.Echo($"whitelist remove {name}");
                _host.SendToConsole($"whitelist remove {name}");
                await Task.Delay(500);
            }
            else
            {
                _whitelist.Remove(Config.FolderPath, name);
            }
            _host.RefreshWhitelist();
        }
        catch (Exception ex)
        {
            _host.Say(Localizer.Format("Msg_WhitelistError", ErrorMessages.Describe(ex)));
        }
    }

    /// <summary>
    /// Whether this is a running Java server that does not check accounts, where the whitelist
    /// commands get the wrong person.
    /// </summary>
    /// <remarks>
    /// Such a server lets a player in by a UUID made out of their name, but its own command asks Mojang
    /// about a name it has never seen: "whitelist add Ana" answered "Added ANA to the whitelist", with
    /// the UUID of a stranger's account, and Ana was still turned away (Vanilla and Fabric 26.2). So
    /// the file is written here and the server told to read it again. The native servers keep the
    /// command: theirs is another program and this has not been seen in it.
    /// </remarks>
    private bool GoesByOfflineUuid() =>
        _host.IsProcessRunning && !ServerTypeCatalog.IsNative(Config.Type)
        && !ServerPropertiesService.GetBool(_properties.Read(Config.PropertiesPath), "online-mode", fallback: true);

    private async Task CommandAndWaitAsync(string command)
    {
        _host.Echo(command);
        _host.SendToConsole(command);
        await Task.Delay(500);
    }

    /// <summary>
    /// The settings page wrote <paramref name="changes"/> into server.properties. With the server
    /// running they are remembered, and a whitelist switch among them goes to the server as a command.
    /// </summary>
    /// <remarks>
    /// Written to the file, a whitelist switch only took effect on the next start, while the Players
    /// tab's switch takes effect at once: the same setting behaved two ways. And the command makes the
    /// server rewrite the whole file from what it loaded, which is why the rest is remembered — see
    /// <see cref="PropertiesSavedWhileRunning"/>.
    /// </remarks>
    public async Task FollowSavedPropertiesAsync(IReadOnlyDictionary<string, string> changes)
    {
        if (!_host.IsProcessRunning || changes.Count == 0) return;

        _savedWhileRunning.Note(changes);
        if (changes.ContainsKey("white-list"))
            await SetWhitelistAsync(ServerPropertiesService.GetBool(changes, "white-list", fallback: false));
    }

    /// <summary>Switches the whitelist on or off, keeping whoever is on it.</summary>
    /// <remarks>
    /// While the server runs, through its own command, which applies it at once and writes
    /// server.properties itself — from the values it loaded at start, so whatever was saved since is
    /// written again after it. While it is stopped, straight into the file. whitelist.json is never
    /// touched, so switching it off and on again gives back the same list.
    /// </remarks>
    public async Task SetWhitelistAsync(bool on)
    {
        _host.Starting();
        try
        {
            if (_host.IsProcessRunning)
            {
                var command = on ? "whitelist on" : "whitelist off";
                _host.Echo(command);
                _host.SendToConsole(command);
                await Task.Delay(500);

                var owed = _savedWhileRunning.ToRestore();
                // Horizon starts from server.toml, not from the server.properties the command writes:
                // the switch is kept there as well, or the next start would put it back.
                if (HorizonConfig.StandsInFor(Config.PropertiesPath)) owed["white-list"] = on ? "true" : "false";
                if (owed.Count > 0) await _properties.UpdateAsync(Config.PropertiesPath, owed);
            }
            else
            {
                await _properties.UpdateAsync(Config.PropertiesPath,
                    new Dictionary<string, string> { ["white-list"] = on ? "true" : "false" });
            }
            _host.RefreshWhitelist();

            // The server writes the file when it gets to it; what was asked is what it will be.
            if (_host.IsProcessRunning) _host.ShowWhitelistEnabled(on);
        }
        catch (Exception ex)
        {
            _host.Say(Localizer.Format("Msg_WhitelistError", ErrorMessages.Describe(ex)));
        }
        finally
        {
            // The switch flips itself when clicked; this puts it back on the real state if that failed.
            _host.ResyncWhitelistSwitch();
        }
    }

    // ---------------------------------------------------------------- commands on a player

    /// <summary>The longest reason kept for a ban: a line on the screen of whoever is turned away.</summary>
    internal const int MaxReasonLength = 200;

    /// <summary>Makes a player an operator.</summary>
    public Task OpAsync(string? typed) => ChangeAsync(typed, name => $"op {name}",
        (name, uuid) => _players.Op(Config.FolderPath, name, uuid, OpLevel()));

    /// <summary>Takes operator rights from a player.</summary>
    public Task DeopAsync(string? typed) => ChangeAsync(typed, name => $"deop {name}",
        name => _players.Deop(Config.FolderPath, name));

    /// <summary>Bans a player.</summary>
    /// <param name="typed">Who.</param>
    /// <param name="reason">What they will read when they try to join; optional.</param>
    /// <param name="takeOpAway">Whether they stop being an operator too, which a ban by itself does not do.</param>
    public async Task BanAsync(string? typed, string? reason = null, bool takeOpAway = false)
    {
        var why = CleanReason(reason);
        var isDone = await ChangeAsync(typed, name => why.Length == 0 ? $"ban {name}" : $"ban {name} {why}",
            (name, uuid) => _players.Ban(Config.FolderPath, name, uuid, why, DateTime.UtcNow));
        // After it, and not when the ban could not be written: they would lose what they had and still get in.
        if (isDone && takeOpAway) await DeopAsync(typed);
    }

    /// <summary>Lifts a ban.</summary>
    /// <returns>
    /// Whether the player is off the list now. A server that does not check accounts answers "the player
    /// isn't banned" about somebody it does turn away, so the file is what tells.
    /// </returns>
    public async Task<bool> PardonAsync(string? typed) =>
        await ChangeAsync(typed, name => $"pardon {name}", name => _players.Unban(Config.FolderPath, name))
        && !_players.ReadBanned(Config.FolderPath).Contains(typed!.Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Kicks a player. Needs the server running: there is nobody to kick otherwise.</summary>
    public async Task KickAsync(string? typed)
    {
        if (ValidNameOrWarn(typed, bedrockToo: true) is not { } name) return;
        if (_host.IsProcessRunning) await CommandAsync($"kick {name}");
        else _host.Say(Localizer.Format("Msg_NeedRunningFor", Localizer.Get("Action_Kick")));
    }

    /// <summary>
    /// A reason as one line of plain text. It travels in the same line as the command, so a line break
    /// in it would be a second command.
    /// </summary>
    internal static string CleanReason(string? reason)
    {
        var line = string.Join(' ', new string((reason ?? "").Select(c =>
                char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c).ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= MaxReasonLength ? line : line[..MaxReasonLength].TrimEnd();
    }

    /// <summary>What this server gives a new operator: <c>op-permission-level</c>, or Minecraft's own 4.</summary>
    private int OpLevel() => Math.Clamp(
        ServerPropertiesService.GetInt(_properties.Read(Config.PropertiesPath), "op-permission-level", 4), 1, 4);

    /// <summary>The change for which the name is enough.</summary>
    private Task<bool> ChangeAsync(string? typed, Func<string, string> command, Action<string> inFile) =>
        ChangeAsync(typed, command, name => { inFile(name); return Task.CompletedTask; });

    /// <summary>The change that writes a new entry, which needs to know who the name is.</summary>
    private Task<bool> ChangeAsync(string? typed, Func<string, string> command, Action<string, string> inFile) =>
        ChangeAsync(typed, command, async name =>
        {
            var props = _properties.Read(Config.PropertiesPath);
            var uuid = await _uuids.ResolveAsync(name,
                ServerPropertiesService.GetBool(props, "online-mode", fallback: true),
                [_players.UuidOf(Config.FolderPath, name), _host.KnownUuid(name)]);
            if (uuid is null) throw new UserFacingException(Localizer.Format("Msg_PlayerNotFoundMojang", name));

            // Mojang takes its time, and the server may have been started meanwhile: it has read its
            // lists by then, and would write over this change without ever seeing it.
            if (_host.IsProcessRunning) await CommandAsync(command(name));
            else inFile(name, uuid);
        });

    /// <summary>
    /// Asks a running server for the change, or makes it in its file while it is stopped.
    /// </summary>
    /// <remarks>
    /// A Bedrock player's name (".Steve") is accepted: these act on somebody the server has seen, and
    /// "ban .Steve" is how an owner deals with them. The whitelist stays strict.
    /// </remarks>
    /// <returns>Whether the server was asked or the file is written.</returns>
    private async Task<bool> ChangeAsync(string? typed, Func<string, string> command, Func<string, Task> inFile)
    {
        if (ValidNameOrWarn(typed, bedrockToo: true) is not { } name) return false;
        if (_host.IsProcessRunning)
        {
            await CommandAsync(command(name));
            return true;
        }

        var isDone = false;
        try
        {
            await inFile(name);
            isDone = true;
        }
        catch (Exception ex)
        {
            _host.Say(Localizer.Format("Msg_PlayersError", ErrorMessages.Describe(ex)));
        }
        _host.RefreshPlayers();
        return isDone;
    }

    private async Task CommandAsync(string command)
    {
        _host.Echo(command);
        _host.SendToConsole(command);
        await Task.Delay(450);
        _host.RefreshPlayers();
    }
}
