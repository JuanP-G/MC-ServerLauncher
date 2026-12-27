using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>What <see cref="WakeOnDemandController"/> needs to know about, and to be able to do to, its server.</summary>
/// <param name="IsStarting">Whether the server is already coming up (changes what a client is told).</param>
/// <param name="Motd">The server's own message of the day.</param>
/// <param name="MaxPlayers">The server's player limit.</param>
/// <param name="CanStart">Whether a start would be accepted right now.</param>
/// <param name="Say">Writes a line in the server's console.</param>
/// <param name="Notify">Raises a notification of the given kind.</param>
/// <param name="StartServer">Starts the server, unattended.</param>
/// <param name="RunOnUi">Runs something on the UI thread; the listener calls from its own.</param>
public sealed record WakeHost(
    Func<bool> IsStarting,
    Func<string> Motd,
    Func<int> MaxPlayers,
    Func<bool> CanStart,
    Action<string> Say,
    Action<NotificationKind, string> Notify,
    Action StartServer,
    Action<Action> RunOnUi);

/// <summary>
/// Answers on a stopped server's port and starts the server when somebody tries to join.
/// </summary>
/// <remarks>
/// <para>
/// While the server sleeps, this holds its port, shows the server's own MOTD plus what is going on,
/// and treats a Join as a request to wake it — unless the whitelist says the player may not
/// (<see cref="WakePolicy"/>). The listener itself is <see cref="WakeOnDemandListener"/>; this is
/// what connects it to one server.
/// </para>
/// <para>
/// <see cref="WokeAtUtc"/> is read by <see cref="IdleShutdownController"/>, which leaves a freshly
/// woken server alone for <see cref="IdlePolicy.WakeGrace"/>.
/// </para>
/// </remarks>
public sealed class WakeOnDemandController : IDisposable
{
    private readonly ServerConfig _config;
    private readonly WakeHost _host;
    private readonly ServerPropertiesService _properties;
    private readonly WhitelistService _whitelist;
    private readonly PlayersService _players;
    private readonly WakeOnDemandListener _listener = new();

    /// <summary>
    /// The same for a Bedrock player, on Geyser's port: since Bedrock 26.60 the client opens with an
    /// HTTP request there, and with nothing listening it reports a generic error instead of waking
    /// the server.
    /// </summary>
    private readonly NetherNetWakeListener _bedrock = new();

    /// <summary>
    /// And for the Bedrock client that speaks RakNet instead: the UDP side of the same port number.
    /// Without it that client saw the sleeping server as offline and could not wake it.
    /// </summary>
    private readonly RakNetWakeListener _raknet = new();

    public WakeOnDemandController(ServerConfig config, WakeHost host, ServerPropertiesService properties,
        WhitelistService whitelist, PlayersService players)
    {
        _config = config;
        _host = host;
        _properties = properties;
        _whitelist = whitelist;
        _players = players;
    }

    /// <summary>
    /// When the server last woken by someone trying to join became ready for them — or, while it
    /// is still starting, when they knocked. Null if it was never woken.
    /// </summary>
    public DateTime? WokeAtUtc { get; private set; }

    /// <summary>Set by a knock, until the start it caused has finished.</summary>
    private bool _wakingUp;

    /// <summary>
    /// The server finished starting. If a knock started it, the time the player is given to get in
    /// runs from now.
    /// </summary>
    /// <remarks>
    /// It used to run from the knock. A modded server can take longer to start than the whole grace,
    /// so with a short idle limit it was ready, found itself empty and out of grace, and stopped
    /// before the player who woke it had seen it come up — and the next knock did the same again.
    /// </remarks>
    public void ServerReady()
    {
        if (!_wakingUp) return;

        _wakingUp = false;
        WokeAtUtc = DateTime.UtcNow;
    }

    /// <summary>Answers on the server's port while it is stopped, if the owner asked for it.</summary>
    public void Start()
    {
        if (!_config.WakeOnDemand) { Stop(); return; }

        var port = _properties.GetServerPort(_config.PropertiesPath);
        if (ServerTypeCatalog.IsBedrock(_config.Type))
        {
            // Its own port, over TCP and UDP. No Java listener: whoever knocked there with Java would
            // start a server they cannot join.
            _listener.Stop();
            HoldForBedrock(port);
            return;
        }

        StartJava(port);
        // Same number as the Java port: that one is already ours, and a second bind would only
        // fail and complain about a port the app itself is holding.
        var geyser = CrossplayService.EffectiveBedrockPort(_config);
        HoldForBedrock(geyser == port ? null : geyser);
    }

    private void StartJava(int? port)
    {
        if (port is null) return;

        if (!_listener.Start(port.Value, BuildStatus, OnJoinAttempt))
            _host.Say(Localizer.Format("Msg_WakePortBusyFmt", port.Value));
    }

    /// <summary>
    /// Opens the port Bedrock players use while the server sleeps, Geyser's or a Bedrock server's own:
    /// TCP for the client that opens with HTTP, UDP for the one that speaks RakNet. With none, lets go
    /// of the last one.
    /// </summary>
    private void HoldForBedrock(int? port)
    {
        if (port is null) { _bedrock.Stop(); _raknet.Stop(); return; }

        // Each on its own: TCP and UDP are different ports that happen to share a number, and one
        // being taken is no reason to give up the other. Said once, whichever failed.
        var tcp = _bedrock.Start(port.Value, BuildStatus, OnBedrockJoinAttempt);
        var udp = _raknet.Start(port.Value, BuildStatus, OnBedrockJoinAttempt);
        if (!tcp || !udp)
            _host.Say(Localizer.Format("Msg_WakeBedrockPortBusyFmt", port.Value));
    }

    /// <summary>
    /// Frees the ports: the server is starting, the world is being swapped, or the app is closing.
    /// All of them, or Geyser would find its own port busy.
    /// </summary>
    public void Stop()
    {
        _listener.Stop();
        _bedrock.Stop();
        _raknet.Stop();
    }

    /// <summary>Same as <see cref="Stop"/>; lets the owner treat the controller as disposable.</summary>
    public void Dispose()
    {
        _listener.Dispose();
        _bedrock.Dispose();
        _raknet.Dispose();
    }

    /// <summary>What a client sees while the server sleeps: its own MOTD plus what is going on.</summary>
    private WakeStatus BuildStatus()
    {
        var starting = _host.IsStarting();
        var icon = Path.Combine(_config.FolderPath, ServerIconService.FileName);

        return new WakeStatus(
            Description: WakeSign.Compose(_host.Motd(), WakeSign.Notice(starting)),
            VersionName: string.IsNullOrWhiteSpace(_config.GameVersion) ? "?" : _config.GameVersion,
            MaxPlayers: _host.MaxPlayers(),
            IconPath: File.Exists(icon) ? icon : null,
            DisconnectMessage: WakeSign.KickStyle + Localizer.Get(starting ? "Wake_KickStarting"
                : "Wake_KickWaking"),
            RefusedMessage: WakeSign.KickStyle + Localizer.Get("Wake_KickNotWhitelisted"),
            Protocol: _config.BedrockProtocol > 0 ? _config.BedrockProtocol : NetherNetWakeListener.ProtocolNumber);
    }

    /// <summary>
    /// Somebody pressed Join on a sleeping server. Returns whether it is being woken for them.
    /// </summary>
    /// <remarks>
    /// Runs on the listener's thread, so reading the server's files here never holds up the UI;
    /// only the start itself goes to the UI thread.
    /// </remarks>
    private bool OnJoinAttempt(string? player)
    {
        if (!MayWake(player)) return false;

        Wake();
        return true;
    }

    /// <summary>
    /// A Bedrock client posted its offer to Geyser's port, or sent RakNet's join request to it.
    /// Wakes the server without asking
    /// <see cref="WakePolicy"/>: the name is inside the client's signed identity, which is not
    /// worth decoding here, and a name nobody checked is what the Java check already settles for.
    /// A scanner would have to speak this exact HTTP exchange, or send a full-size RakNet join
    /// request, to get here; the ones that knock on Bedrock servers send a RakNet ping instead,
    /// which is answered and wakes nothing.
    /// </summary>
    private void OnBedrockJoinAttempt() => Wake();

    private void Wake() => _host.RunOnUi(() =>
    {
        if (!_host.CanStart()) return;   // already coming up from an earlier knock, or being restored

        WokeAtUtc = DateTime.UtcNow;
        _wakingUp = true;
        _host.Say(Localizer.Get("Msg_WakeStarting"));
        _host.Notify(NotificationKind.WokeOnDemand, Localizer.Get("Notif_Woke"));

        // Unattended: nobody is sitting in front of the app to answer a dialog, which is
        // exactly what the auto-restart flag already means everywhere else.
        _host.StartServer();
    });

    /// <summary>Whether <paramref name="player"/> may wake this server.</summary>
    /// <remarks>
    /// <para>
    /// Nothing is said in the console about a refusal: the ones worth refusing are scanners, and
    /// they come by the hundred.
    /// </para>
    /// <para>
    /// When the settings cannot be read, nobody is let through: not knowing whether there is a
    /// whitelist is not the same as there being none. It used to wake for anyone. The next Join
    /// reads them again.
    /// </para>
    /// </remarks>
    private bool MayWake(string? player)
    {
        // The owner opened it to anyone: no file can change the answer.
        if (!_config.WakeOnlyForWhitelist) return true;

        try
        {
            // Pumpkin's reader answers an unreadable file with its defaults (no whitelist), so
            // the file is opened here first.
            if (PumpkinConfig.StandsInFor(_config.PropertiesPath))
                File.OpenRead(PumpkinConfig.PathIn(_config.FolderPath)).Dispose();
            else if (HorizonConfig.StandsInFor(_config.PropertiesPath))
                File.OpenRead(HorizonConfig.PathIn(_config.FolderPath)).Dispose();

            var props = _properties.Read(_config.PropertiesPath);
            var whitelistOn = ServerPropertiesService.GetBool(props, "white-list", fallback: false);

            // The two lists are only read when they can change the answer. An unreadable one is
            // read as empty, which lets nobody in through it.
            if (!whitelistOn) return true;

            return WakePolicy.Allows(player, whitelistOn, _config.WakeOnlyForWhitelist,
                _whitelist.ReadNames(_config.FolderPath), _players.ReadOps(_config.FolderPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Safe.Note("Wake", _config.Name + " was not woken: its settings could not be read", ex);
            return false;
        }
    }
}
