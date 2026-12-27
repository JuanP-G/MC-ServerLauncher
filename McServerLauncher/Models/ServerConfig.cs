using System.IO;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using McServerLauncher.Localization;

namespace McServerLauncher.Models;

/// <summary>What kind of server this is: which loader, if any, runs the mods or plugins.</summary>
/// <remarks>
/// <para>
/// <strong>The numbers are part of the file format.</strong> servers.json is written with the
/// default serializer options, so these persist as integers, not names — a real config reads
/// <c>"Type": 0</c>. Inserting a member anywhere but the end silently renumbers the ones after it,
/// and every existing Forge server on every machine would come back as something else the next
/// time the app opened. Add to the bottom, never in the middle, and never reorder.
/// </para>
/// <para>
/// The values are written out explicitly so that rule is visible at the point where it could be
/// broken, rather than implied.
/// </para>
/// </remarks>
public enum ServerType
{
    Vanilla = 0,
    Fabric = 1,
    Forge = 2,
    Paper = 3,
    NeoForge = 4,
    // Purpur is a Paper fork: same plugins, more configuration. Appended, like every type after
    // it must be — these numbers are the file format, not a display order.
    Purpur = 5,
    // Pumpkin is not a Java server at all: a native executable written in Rust, with its own
    // pumpkin.toml in place of server.properties. See ServerTypeCatalog.IsNative.
    Pumpkin = 6,

    // A program of its own too, written in Rust. It lives in the app's data folder, shared between
    // servers, and server.toml configures it.
    Horizon = 7,

    // Mojang's own server for Bedrock Edition: phones, consoles and Windows. Not Java either, but it
    // does keep a server.properties, with keys of its own. See BedrockServer.
    Bedrock = 8
}

/// <summary>Who sizes a server's memory: the app, or the two numbers its owner typed.</summary>
/// <remarks>
/// Stored as an integer like <see cref="ServerType"/>, with the same rule: add at the end, never
/// renumber. Automatic is zero on purpose, so the value that means "the app decides" is also the one
/// a hand-written file with a bare 0 gets.
/// </remarks>
public enum MemoryMode
{
    Automatic = 0,
    Manual = 1
}

/// <summary>
/// Persisted data of a Minecraft server registered in the application.
/// Stored in %APPDATA%\McServerLauncher\servers.json.
/// </summary>
/// <remarks>
/// <para>
/// <strong>It announces its own changes</strong>, which is the whole reason it is not a plain
/// object. The view models and the edit dialog share one instance: the dialog writes into the very
/// config the cards are showing. While this was a POCO, nothing derived from it ever recomputed, so
/// converting a server or moving it to another Minecraft version changed the disk and left the app
/// describing what the folder used to be until it was restarted. Every attempted fix was a method
/// somebody had to remember to call.
/// </para>
/// <para>
/// Being observable does not change what is written: reflection-based System.Text.Json serializes
/// public instance <em>properties</em>, the generated properties keep the exact names the old
/// auto-properties had, and <see cref="ObservableObject"/> contributes only events. The one thing
/// that is not promised is the <em>order</em> of the keys in the file, which nothing reads
/// positionally. See <c>ServerConfigFormatTests</c>, which holds all of that down.
/// </para>
/// <para>
/// Never give this class a <c>Clone</c> built on <c>MemberwiseClone</c>: it would copy the
/// <c>PropertyChanged</c> delegate too, and the copy would raise changes at the original's
/// subscribers. <see cref="NotificationSettings.Clone"/> is field-by-field for the same reason.
/// </para>
/// </remarks>
public partial class ServerConfig : ObservableObject
{
    /// <summary>Stable identifier (so we don't depend on the name, which may change).</summary>
    [ObservableProperty]
    private string _id = Guid.NewGuid().ToString("N");

    /// <summary>Display name of the server (e.g. "Survival", "Modded").</summary>
    [ObservableProperty]
    private string _name = Localizer.Get("Name_NewServer");

    /// <summary>Server root folder (where the .jar and server.properties live).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(JarFullPath))]
    [NotifyPropertyChangedFor(nameof(PropertiesPath))]
    private string _folderPath = string.Empty;

    /// <summary>Server .jar file name (relative to the folder). Defaults to server.jar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(JarFullPath))]
    private string _jarFile = "server.jar";

    /// <summary>Type of the server (Vanilla, Fabric, Forge, Paper, NeoForge).</summary>
    [ObservableProperty]
    private ServerType _type = ServerType.Vanilla;

    /// <summary>Minecraft game version (e.g. 1.20.1).</summary>
    [ObservableProperty]
    private string _gameVersion = string.Empty;

    /// <summary>
    /// The folder of the player's own world this server opens instead of having one, as a whole path;
    /// empty for every other server. See <c>SharedWorld</c>.
    /// </summary>
    [ObservableProperty]
    private string _sharedWorldFolder = string.Empty;

    /// <summary>Version of the mod loader (e.g. 0.16.2 for Fabric).</summary>
    [ObservableProperty]
    private string _modLoaderVersion = string.Empty;

    /// <summary>The modpack this server was made from; empty for one that was not.</summary>
    [ObservableProperty]
    private string _modpackName = string.Empty;

    /// <summary>The version of that modpack, as its file says.</summary>
    [ObservableProperty]
    private string _modpackVersion = string.Empty;

    /// <summary>The Horizon build this server used before the last update, to go back to; empty if none.</summary>
    [ObservableProperty]
    private string _previousModLoaderVersion = string.Empty;

    /// <summary>Whether a Bedrock server follows Mojang's Preview builds, which only Preview clients can join.</summary>
    [ObservableProperty]
    private bool _bedrockPreview;

    /// <summary>
    /// The protocol number the installed Bedrock server speaks, which it says when it starts; 0 until then.
    /// The app answers with it while the server sleeps.
    /// </summary>
    [ObservableProperty]
    private int _bedrockProtocol;

    /// <summary>What to do when there is a new Bedrock server.</summary>
    [ObservableProperty]
    private BedrockUpdatePolicy _bedrockUpdates;

    /// <summary>
    /// Modern Forge (1.17+) and every NeoForge build have no runnable jar; they are launched via an
    /// args file under <c>libraries/&lt;loader-root&gt;/&lt;id&gt;/{win,unix}_args.txt</c>. When this
    /// holds that id — "1.20.1-47.2.0" for Forge, "21.1.248" for NeoForge — the launcher uses the
    /// args file instead of "-jar". Empty means the classic "-jar JarFile" launch (Vanilla, Fabric,
    /// old Forge ≤1.16.5).
    /// <para>
    /// The name stays <c>ForgeArgs</c> even though it now covers both: it is the key in every
    /// existing servers.json, and renaming it would leave installed Forge servers unable to start.
    /// </para>
    /// </summary>
    [ObservableProperty]
    private string _forgeArgs = string.Empty;

    /// <summary>Path to the Java executable. "java" uses the one on the PATH.</summary>
    [ObservableProperty]
    private string _javaPath = "java";

    /// <summary>
    /// Whether the app sizes the memory (<see cref="Models.MemoryMode.Automatic"/>) or uses
    /// <see cref="MinRamGb"/> and <see cref="MaxRamGb"/> as typed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Null on every server saved before the choice existed, and kept null rather than filled in:
    /// that is how the app tells "never chose" from "chose Automatic". Such a server runs as
    /// Automatic and shows a one-line notice that offers going back to its old numbers, which are
    /// still in <see cref="MinRamGb"/> and <see cref="MaxRamGb"/> because Automatic never writes them.
    /// </para>
    /// <para>
    /// The extra JVM arguments outrank it: a server whose <see cref="ExtraJvmArgs"/> already size the
    /// heap or pick a collector runs as Manual whatever this says (<c>MemoryProfile.Effective</c>).
    /// </para>
    /// </remarks>
    [ObservableProperty]
    private MemoryMode? _memoryMode;

    /// <summary>Minimum memory in GB (-Xms), used in Manual mode. Same default the create dialog suggests.</summary>
    [ObservableProperty]
    private int _minRamGb = 2;

    /// <summary>Maximum memory in GB (-Xmx), used in Manual mode. Same default the create dialog suggests.</summary>
    [ObservableProperty]
    private int _maxRamGb = 4;

    /// <summary>Extra JVM arguments (optional, e.g. GC flags).</summary>
    [ObservableProperty]
    private string _extraJvmArgs = string.Empty;

    // --- Playit.gg ---

    /// <summary>Whether the Playit.gg integration is enabled for this server.</summary>
    [ObservableProperty]
    private bool _playitEnabled;

    /// <summary>
    /// Public tunnel address for this server. It is detected automatically when running
    /// playit, but it can also be typed/pasted by hand and is kept saved.
    /// </summary>
    [ObservableProperty]
    private string? _tunnelAddress;

    // --- World backups ---

    /// <summary>
    /// Whether a zip backup of the world is made before starting and after an explicit stop.
    /// </summary>
    [ObservableProperty]
    private bool _backupsEnabled = true;

    /// <summary>
    /// How many automatic backups to keep — the ones made on starting, on stopping, and by the
    /// clock. Older ones are deleted after each new one.
    /// </summary>
    [ObservableProperty]
    private int _backupRetention = 5;

    /// <summary>Whether backups are also made at intervals while the server is running.</summary>
    [ObservableProperty]
    private bool _autoBackupEnabled = true;

    /// <summary>
    /// Minutes between automatic backups while the server is running. Clamped when it is read
    /// (see <c>BackupSchedule</c>), so a hand-edited zero cannot mean "on every tick".
    /// </summary>
    [ObservableProperty]
    private int _backupIntervalMinutes = 60;

    /// <summary>
    /// How many of the backups the user asked for to keep, counted separately.
    /// </summary>
    /// <remarks>
    /// With a backup every hour, a single shared count would be full of automatic ones by the
    /// morning, and the copy somebody took by hand before trying something would be gone — which is
    /// the one backup they were sure they still had.
    /// </remarks>
    [ObservableProperty]
    private int _manualBackupRetention = 5;

    // --- Sleeping and waking ---

    /// <summary>
    /// Minutes with nobody connected before the server stops itself. <c>0</c> means never.
    /// </summary>
    /// <remarks>
    /// Zero is the default so no existing server changes behaviour on update: a server that used to
    /// stay up forever keeps doing exactly that until its owner asks for something else.
    /// </remarks>
    [ObservableProperty]
    private int _idleShutdownMinutes;

    /// <summary>
    /// While stopped, answer on the server's port so that someone trying to join starts it.
    /// </summary>
    /// <remarks>
    /// Off by default: it opens a listening socket, and nobody should end up with one without
    /// having asked. Pairs with <see cref="IdleShutdownMinutes"/> — sleep when empty, wake on
    /// demand — but each half works on its own.
    /// </remarks>
    [ObservableProperty]
    private bool _wakeOnDemand;

    /// <summary>
    /// When the server's whitelist is on, only somebody on it (or an operator) can wake it.
    /// </summary>
    /// <remarks>
    /// On by default. Behind a Playit tunnel the sleeping port is on the internet, and scanners that
    /// look for Minecraft servers try to log in as a matter of routine: without this, each of them
    /// started the server — and a pre-start backup with it. A server with a whitelist has already
    /// said who it is for, so that is who gets to wake it. Without a whitelist this changes nothing,
    /// and the owner can switch it off to let anyone wake it regardless.
    /// </remarks>
    [ObservableProperty]
    private bool _wakeOnlyForWhitelist = true;

    /// <summary>Starts the server every time the app opens, by hand or at sign-in.</summary>
    /// <remarks>
    /// Off by default: a server that comes up on its own uses memory and opens a port, and nobody
    /// should find one running without having asked for it. With the app set to open at sign-in
    /// this is what keeps a server up across a restart of the computer.
    /// </remarks>
    [ObservableProperty]
    private bool _startWithApp;

    /// <summary>
    /// Brings the library mods (Fabric API and the like) to their newest compatible version each time
    /// the server is started by hand.
    /// </summary>
    /// <remarks>
    /// Off by default, and libraries only: a new version of an ordinary mod can need other mods updated
    /// with it, and an unattended update that leaves the server unable to start is worse than an old
    /// version. A start nobody is watching (after a crash, with the app) never updates anything.
    /// </remarks>
    [ObservableProperty]
    private bool _autoUpdateLibraries;

    // --- Crossplay (Java + Bedrock) ---

    /// <summary>
    /// Whether Bedrock players (phone, console, Windows 10/11) can join this server too.
    /// </summary>
    /// <remarks>
    /// Remembered rather than set up once and forgotten, because it is not a one-off action: it
    /// needs a second tunnel to keep existing, and Geyser has to keep advertising that tunnel's
    /// public port. Both can drift, and only something that knows the server is meant to be
    /// crossplay can put them back.
    /// </remarks>
    [ObservableProperty]
    private bool _crossplayEnabled;

    /// <summary>
    /// Whether Bedrock players outside the network come in through a Playit NetherNet tunnel. Off until
    /// asked for: Playit calls it experimental.
    /// </summary>
    [ObservableProperty]
    private bool _bedrockNetherNet;

    /// <summary>Whether Hydraulic is installed, so Bedrock players see what the mods add.</summary>
    /// <remarks>
    /// Separate from <see cref="CrossplayEnabled"/> because it answers a different question. Geyser
    /// gets Bedrock players <em>in</em>; without this they arrive to a world whose modded blocks and
    /// items they cannot see. Fabric only — see <see cref="Services.HydraulicService"/>.
    /// </remarks>
    [ObservableProperty]
    private bool _bedrockModContentEnabled;

    /// <summary>Whether ViaVersion and ViaBackwards are installed, for joining from other versions.</summary>
    /// <remarks>
    /// Separate from <see cref="CrossplayEnabled"/> on purpose. Geyser does not need these to work,
    /// and a Java-only server benefits from them just as much: they are about which Minecraft
    /// <em>versions</em> may connect, not which edition.
    /// </remarks>
    [ObservableProperty]
    private bool _multiVersionEnabled;

    /// <summary>The local <em>UDP</em> port Geyser listens on. 0 until crossplay is set up.</summary>
    /// <remarks>
    /// UDP, and a different namespace from the Java port: this one can be 19132 while some other
    /// program holds TCP 19132, and vice versa.
    /// </remarks>
    [ObservableProperty]
    private int _bedrockPort;

    /// <summary>
    /// The firewall problem the owner said they do not care about, as the check wrote it down
    /// (<c>FirewallFinding.Signature</c>), or empty.
    /// </summary>
    /// <remarks>
    /// A signature, not a flag: the notice comes back when the problem changes — another network, or
    /// a block rule instead of a missing one — and only stays away for the one that was dismissed.
    /// Someone who hosts through a tunnel alone is not affected by the firewall at all, and the app
    /// cannot see a dropped packet to tell them apart.
    /// </remarks>
    [ObservableProperty]
    private string _firewallNoticeDismissed = "";

    // --- Notifications ---

    /// <summary>
    /// When true, this server uses its own <see cref="Notifications"/> instead of the global
    /// notification settings. When false (default), the global settings apply.
    /// </summary>
    [ObservableProperty]
    private bool _useCustomNotifications;

    /// <summary>
    /// Per-server notification override, used only when <see cref="UseCustomNotifications"/>.
    /// </summary>
    [ObservableProperty]
    private NotificationSettings? _notifications;

    // --- World ---

    /// <summary>
    /// The seed the server last printed when asked with <c>seed</c>. Null until it has been asked.
    /// </summary>
    /// <remarks>
    /// A fallback, not the source: the seed is read from the world's own files. It is kept because
    /// Minecraft has already moved it once (26.1 took it out of level.dat), and the answer the
    /// server gives to <c>seed</c> is the one thing that cannot go stale that way.
    /// </remarks>
    [ObservableProperty]
    private long? _lastKnownSeed;

    /// <summary>Full path to the .jar combining folder + jar name.</summary>
    [JsonIgnore]
    public string JarFullPath => Path.Combine(FolderPath, JarFile);

    /// <summary>Path to server.properties inside the server folder.</summary>
    [JsonIgnore]
    public string PropertiesPath => Path.Combine(FolderPath, "server.properties");
}
