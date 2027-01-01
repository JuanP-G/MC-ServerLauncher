using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Logging;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;
using McServerLauncher.Views;
using MediaRecorder;
using SkiaSharp;
using L = McServerLauncher.Localization.Localizer;

// Records the README's GIFs and screenshots: the real main window and the real MainViewModel, driven by
// simulated pointer and keyboard input. Nothing is shown on screen. record.py runs it, one process per
// scene and language, because a scene changes the servers it plays with.
// Usage: MediaRecorder <framesDir> <es|en> <scene>
if (args.Length != 3 || args[1] is not ("es" or "en"))
{
    Console.Error.WriteLine("Usage: MediaRecorder <framesDir> <es|en> <scene>. Run it through record.py.");
    return 2;
}
// Before anything of the app is touched: its folders are fixed the first time a class is used.
if (!Isolation.Enter(out var temp)) return 3;

var outRoot = Path.GetFullPath(args[0]);
var lang = args[1];
var scene = args[2];
var es = lang == "es";
var culture = new CultureInfo(es ? "es-ES" : "en-US");
var stills = scene is "views" or "screenshots";
var W = stills ? 1600 : 1280;
var H = stills ? 900 : 720;
var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
var dataDir = Path.Combine(temp, "data");
Directory.CreateDirectory(dataDir);

AppBuilder.Configure<McServerLauncher.App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .LogToTrace(LogEventLevel.Error)
    .SetupWithoutStarting();
CultureInfo.CurrentCulture = culture; CultureInfo.CurrentUICulture = culture;
CultureInfo.DefaultThreadCurrentCulture = culture; CultureInfo.DefaultThreadCurrentUICulture = culture;
_ = typeof(FluentIcons.Avalonia.FluentIcon);
_ = new TunnelsView();
// The players are called as the game's own skins and have their faces: the real ones would come from the
// Internet, and somebody is called Kai.
Hidden.Set(typeof(McServerLauncher.Imaging.PlayerHeads), "Source", (Func<string, Task<Bitmap?>>)(url => Task.FromResult(Face(url.Split('/')[^2]))));
var play = new Play(repo, temp, lang);
var gameArt = play.Art();
Hidden.Set(typeof(McServerLauncher.Imaging.PlayerHeads), "SkinSource", (Func<string, Task<byte[]?>>)(url => Task.FromResult(play.Skin(url.Split('/')[^1]))));
Hidden.Set(typeof(McServerLauncher.Imaging.GameArt), "Source", (Func<string, string, Task<McServerLauncher.Imaging.GameArt?>>)((_, _) => Task.FromResult<McServerLauncher.Imaging.GameArt?>(gameArt)));

// The window's XAML without its class: its own code would make another MainViewModel, over the real data folder.
// What is lost with it is done here by hand (see PlaceGhost and SceneConsole).
var xaml = File.ReadAllText(Path.Combine(repo, "McServerLauncher", "Views", "MainWindow.axaml"));
xaml = System.Text.RegularExpressions.Regex.Replace(xaml, @"\s+x:Class=""[^""]*""", "");
xaml = new System.Text.RegularExpressions.Regex(@"\s+Icon=""/Resources/app.ico""").Replace(xaml, "", 1);
xaml = System.Text.RegularExpressions.Regex.Replace(xaml, @"\s+x:CompileBindings=""False""", "");
xaml = System.Text.RegularExpressions.Regex.Replace(xaml, @"\s+(Click|DoubleTapped|Tapped|KeyDown|SelectionChanged|TextChanged|PointerPressed|Opened|Closed|Loaded|Opening|Closing|Checked|Unchecked|IsCheckedChanged|DropDownClosed)=""[A-Za-z_]\w*""", "");

char S = (char)0xA7;
string T(string esText, string enText) => es ? esText : enText;
var green = Hidden.Get<IBrush>(typeof(ServerViewModel), null, "BrushGreen");

// ---------------------------------------------------------------- demo servers
ServerViewModel Make(string name, ServerType type, string version, int port, int max, string motd, bool icon, bool world = false, bool bigWorld = false)
{
    var folder = Path.Combine(temp, Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(folder);
    File.WriteAllText(Path.Combine(folder, "server.properties"), $"server-port={port}\nmax-players={max}\nmotd=A Minecraft Server\n");
    if (world)
    {
        Directory.CreateDirectory(Path.Combine(folder, "world", "region"));
        File.WriteAllText(Path.Combine(folder, "world", "level.dat"), new string('x', 4096));
        for (var i = 0; i < 6; i++)
        {
            using var f = new FileStream(Path.Combine(folder, "world", "region", $"r.{i}.0.mca"), FileMode.Create);
            f.SetLength(bigWorld ? 230_000_000L + i * 12_000_000L : 300_000 + i * 50_000);
        }
    }
    if (icon)
    {
        File.WriteAllText(Path.Combine(folder, "whitelist.json"), "[{\"uuid\":\"0b3b1d5e-0000-4000-8000-000000000001\",\"name\":\"Steve\"},{\"uuid\":\"0b3b1d5e-0000-4000-8000-000000000002\",\"name\":\"Alex\"},{\"uuid\":\"0b3b1d5e-0000-4000-8000-000000000003\",\"name\":\"Kai\"},{\"uuid\":\"0b3b1d5e-0000-4000-8000-000000000004\",\"name\":\"Sunny\"}]");
        File.WriteAllText(Path.Combine(folder, "ops.json"), "[{\"uuid\":\"0b3b1d5e-0000-4000-8000-000000000001\",\"name\":\"Steve\",\"level\":4,\"bypassesPlayerLimit\":false}]");
        File.WriteAllText(Path.Combine(folder, "banned-players.json"), "[{\"uuid\":\"0b3b1d5e-0000-4000-8000-000000000009\",\"name\":\"Griefer99\",\"created\":\"2026-11-01 18:00:00 +0100\",\"source\":\"Steve\",\"expires\":\"forever\",\"reason\":\"Griefing\"}]");
    }
    if (icon) WriteGrassIcon(Path.Combine(folder, "server-icon.png"));
    var vm = new ServerViewModel(new ServerConfig { Name = name, FolderPath = folder, Type = type, GameVersion = version, PlayitEnabled = true, MemoryMode = MemoryMode.Automatic });
    vm.MotdText = motd;
    if (icon) vm.ServerIcon = new Bitmap(Path.Combine(folder, "server-icon.png"));
    return vm;
}

// The state, with what goes with it: the text, its colour and which buttons can be pressed.
void SetState(ServerViewModel vm, ServerState state)
{
    vm.State = state;
    Hidden.Call(vm, "ShowStatus");
    foreach (var command in new[] { vm.StartCommand, vm.StopCommand, vm.RestartCommand, vm.Console.SendCommandCommand })
        ((CommunityToolkit.Mvvm.Input.IRelayCommand)command).NotifyCanExecuteChanged();
}

void Run(ServerViewModel vm, string players, string cpu, string ram, string uptime, string port)
{
    SetState(vm, ServerState.Running);
    vm.Tunnel.SignalBrush = green;
    vm.PlayerCountText = players;
    vm.Resources.CpuText = cpu; vm.Resources.RamText = ram; vm.Resources.UptimeText = uptime; vm.PortText = port;
    var rnd = new Random(int.Parse(port));
    vm.Resources.CpuSeries = Enumerable.Range(0, 40).Select(i => 9 + 6 * Math.Sin(i / 3.0) + rnd.NextDouble() * 4).ToList();
    vm.Resources.RamSeries = Enumerable.Range(0, 40).Select(i => 2.6 + i * 0.02 + rnd.NextDouble() * 0.1).ToList();
    vm.Tunnel.PlayitState = PlayitState.Running;
    vm.Tunnel.PlayitStatusText = L.Get("Playit_Active");
}

void Console_(ServerViewModel vm, IEnumerable<string> lines, HashSet<string>? online = null)
{
    ConsoleLineKind? prev = null;
    foreach (var raw in lines)
    {
        ConsoleLine line;
        if (raw.StartsWith("L|")) line = new ConsoleLine(raw[2..], ConsoleLineKind.Launcher);
        else if (raw.StartsWith("> ")) line = new ConsoleLine(raw, ConsoleLineKind.Command);
        else { var k = ConsoleLineClassifier.Classify(raw, ConsoleSource.Stdout, prev, online); prev = k; line = new ConsoleLine(raw, k); }
        vm.Console.ConsoleLines.Add(line);
        vm.Console.VisibleConsoleLines.Add(line);
    }
    ConsoleKindFilter.Recount(vm.Console.ConsoleLines, vm.Console.ConsoleKinds);
}

string[] StartLog(string jar, string version, int port) => new[]
{
    $"L|{T("Iniciando", "Starting")}: java -Xms2G -Xmx6G -jar \"{jar}\" nogui",
    "[18:42:03 INFO]: [bootstrap] Running Java 25 (OpenJDK 64-Bit Server VM 25+36-LTS; Eclipse Adoptium Temurin-25+36) on Windows 11 10.0 (amd64)",
    "[18:42:07 INFO]: Loaded 1585 recipes",
    "[18:42:08 INFO]: Loaded 1688 advancements",
    $"[18:42:08 INFO]: Starting minecraft server version {version}",
    "[18:42:08 INFO]: Loading properties",
    "[18:42:09 INFO]: Default game type: SURVIVAL",
    "[18:42:09 INFO]: Generating keypair",
    $"[18:42:09 INFO]: Starting Minecraft server on *:{port}",
    "[18:42:10 INFO]: Preparing level \"world\"",
    "[18:42:12 INFO]: Preparing spawn area: 100%",
    "[18:42:12 INFO]: Done (8.914s)! For help, type \"help\"",
};

var survivalName = T("Supervivencia", "Survival");
var survival = Make(survivalName, ServerType.Paper, "26.2", 25565, 20,
    $"{S}a{T("Supervivencia con amigos", "Survival with friends")} {S}8| {S}e{T("Temporada 3", "Season 3")}\n{S}7{T("¡El nether ya tiene estación!", "The nether hub is open!")}", true, world: true, bigWorld: true);
var creative = Make(T("Construcciones", "Creative builds"), ServerType.Fabric, "26.2", 25566, 10, T("Construcciones", "Creative builds"), false, world: true);
var modded = Make(T("Aventura con mods", "Modded adventure"), ServerType.NeoForge, "26.1", 25567, 8, T("Aventura con mods", "Modded adventure"), false);
var skyblock = Make("Skyblock", ServerType.Purpur, "26.2", 25568, 16, "Skyblock", false);

Run(survival, "3/20", "14 %", "3.4 GB", "1h 16m", "25565");
foreach (var p in new[] { "Steve", "Alex", "Kai" }) survival.Players.ConnectedPlayers.Add(p);
survival.PlayerCountText = "3/20";
survival.Tunnel.TunnelAddress = "survival-friends.gl.joinmc.link";
survival.Tunnel.TunnelState = TunnelAddressState.Ready;
survival.Disk.DiskUsage = new ServerDiskUsage(2_420_000_000, 1_380_000_000, 640_000_000, 120_000_000, 18_000_000, 5);
var online = new HashSet<string> { "Steve", "Alex", "Kai" };
Console_(survival, StartLog("paper-26.2.jar", "26.2", 25565).Concat(new[]
{
    "[18:44:31 INFO]: Steve joined the game",
    $"[18:44:35 INFO]: <Steve> {T("¡buenas! ¿alguien se apunta al nether?", "evening! anyone up for the nether?")}",
    "[18:45:02 INFO]: Alex joined the game",
    $"[18:45:10 INFO]: <Alex> {T("dame 5 minutos, que acabo la granja", "give me 5 min, finishing the farm")}",
    "[18:51:20 INFO]: Kai joined the game",
    "[18:52:03 INFO]: Steve has made the advancement [We Need to Go Deeper]",
    "[18:53:47 INFO]: Alex was slain by Zombified Piglin",
    $"[18:53:52 INFO]: <Alex> {T("...otra vez no", "...not again")}",
    $"[18:58:14 INFO]: <Kai> {T("¿quién viene a asaltar un bastión?", "who wants to raid a bastion?")}",
}), online);
SeedHistory(survival);
// What the chat reads back: the same conversation, as the player history kept it. After the evenings before it.
{
    var history = PlayerHistoryStore.For(survival.Config.Id);
    var began = DateTime.UtcNow.AddMinutes(-24);
    void Did(double minute, PlayerEventKind kind, string who, string? text = null) => history.Record(new PlayerEvent(kind, who, text), began.AddMinutes(minute));
    Did(0, PlayerEventKind.Join, "Steve");
    Did(0.1, PlayerEventKind.Chat, "Steve", T("¡buenas! ¿alguien se apunta al nether?", "evening! anyone up for the nether?"));
    Did(1, PlayerEventKind.Join, "Alex");
    Did(1.2, PlayerEventKind.Chat, "Alex", T("dame 5 minutos, que acabo la granja", "give me 5 min, finishing the farm"));
    history.RecordServerMessage(T("sin prisa, os espero en el portal", "no rush, I'll wait at the portal"), began.AddMinutes(1.6));
    Did(7, PlayerEventKind.Join, "Kai");
    Did(9.8, PlayerEventKind.Chat, "Alex", T("...otra vez no", "...not again"));
    Did(9.9, PlayerEventKind.Chat, "Alex", T("un piglin me ha tirado a la lava", "a piglin knocked me into the lava"));
    Did(14, PlayerEventKind.Chat, "Kai", T("¿quién viene a asaltar un bastión?", "who wants to raid a bastion?"));
}
Run(creative, "1/10", "6 %", "2.1 GB", "3h 02m", "25566");
creative.Tunnel.TunnelAddress = "builds-castle.gl.joinmc.link"; creative.Tunnel.TunnelState = TunnelAddressState.Ready;
creative.Disk.DiskUsage = new ServerDiskUsage(910_000_000, 520_000_000, 240_000_000, 60_000_000, 9_000_000, 5);
Console_(creative, StartLog("fabric-server-launch.jar", "26.2", 25566).Concat(new[]
{
    "[19:02:11 INFO]: Sunny joined the game",
    $"[19:03:40 INFO]: <Sunny> {T("el castillo ya tiene tejado :)", "the castle has a roof now :)")}",
}), new HashSet<string> { "Sunny" });
creative.Players.ConnectedPlayers.Add("Sunny");
modded.Disk.DiskUsage = new ServerDiskUsage(1_100_000_000, 300_000_000, 0, 700_000_000, 4_000_000, 0);
skyblock.Disk.DiskUsage = new ServerDiskUsage(380_000_000, 150_000_000, 120_000_000, 40_000_000, 2_000_000, 3);

// A real MainViewModel over the temporary folder. Activate() is never called: that is what starts the agent,
// looks for updates and connects to Discord.
var main = new MainViewModel(dataDir);
var panels = Hidden.New("McServerLauncher.Views.ServerPanels");
// Made-up worlds: without this the panel looks nowhere, and it must never be at the real ones.
Hidden.Set(panels, "SavesFolder", DemoWorlds.Write(Path.Combine(temp, ".minecraft"), T));
Hidden.Set(main, "Panels", panels);
Hidden.Get<AppSettings>(typeof(MainViewModel), main, "_appSettings").PlayitAgentSecretKey = "demo-agent-key";
Hidden.Set(main.Settings, "_openAtLogin", false);   // or the page asks this computer
Hidden.Set(PlayitAgentRunner.Shared, "State", AgentRunState.Running);
foreach (var server in new[] { survival, creative, modded, skyblock }) main.Servers.Add(server);
main.SelectedServer = survival;
Hidden.Call(main.News, "AnswerMoveNotice");
// Tunnels reads the account when it opens; here it is told it already did, so nothing is asked of Playit.
Hidden.Set(main.Tunnels, "_busy", true);
Hidden.Set(main.Tunnels, "_hasReading", true);
Hidden.Set(main.Tunnels, "_workingKeys", new List<string> { "demo-agent-key" });
Hidden.Get<Dictionary<string, bool>>(typeof(TunnelsViewModel), main.Tunnels, "_writable")["demo-agent-key"] = true;
PlayitTunnel Tun(string id, string name, int port, string addr, string proto = "tcp") => new(id, name, port, addr, null, proto, port,
    Owner: TunnelOwner.App, AgentName: "MC Server Launcher");
main.Tunnels.ShowReport(TunnelInventory.Build(new[]
{
    Tun("t1", T("Construcciones", "Creative builds"), 25566, "creative-builds.gl.joinmc.link"),
    Tun("t2", T("Construcciones 2", "Creative builds 2"), 25566, "creative-builds-2.gl.joinmc.link"),
    Tun("t3", "old-test", 25590, "old-test.gl.joinmc.link"),
    Tun("t4", "Skyblock", 25568, "skyblock-island.gl.joinmc.link"),
    Tun("t5", survivalName, 25565, "survival-friends.gl.joinmc.link"),
}, main.Servers.Select(s => new ServerPorts(s.Config.Id, s.Name, int.Parse(s.PortText is { Length: > 0 } and not "—" ? s.PortText : "0") is var pp && pp > 0 ? pp : (s == modded ? 25567 : 25568), null, s.Config.PlayitEnabled)).ToList()));

// ---------------------------------------------------------------- the window and the recorder
var w = Avalonia.Markup.Xaml.AvaloniaRuntimeXamlLoader.Parse<Window>(xaml, typeof(ServerCardView).Assembly);
w.DataContext = main;
w.Width = W; w.Height = H;
w.Show();
var rec = new Rec(w);
rec.BeforeSnap = PlaceGhost;
rec.Settle(700);

// MainWindow.Completion.PlaceGhost, which the runtime-loaded window does not have: lines the greyed rest of a
// command up with the box.
void PlaceGhost()
{
    var ghost = w.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "CommandGhostText");
    var box = w.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "CommandBox" && t.IsEffectivelyVisible);
    if (ghost is null || box is null) return;
    var presenter = box.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault();
    var scroller = box.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
    if (presenter is null) return;
    var origin = presenter.TranslatePoint(new Point(0, 0), ghost.Parent as Visual ?? box);
    if (origin is { } at) ghost.Margin = new Thickness(at.X, 0, 0, 0);
    var atEnd = box.CaretIndex >= (box.Text?.Length ?? 0);
    var scrolled = scroller is { Offset.X: > 0.5 };
    ghost.Opacity = atEnd && !scrolled ? 1 : 0;
}

// The tabs of a server, in the order of MainWindow.axaml.
const int ConsoleTab = 0, ChatTab = 1, PlayersTab = 2, ContentTab = 3, BackupsTab = 4;
TabItem Tab(int i) => (TabItem)rec.Find<TabControl>(t => t.Name == "ServerTabs").ContainerFromIndex(i)!;
Button Rail(int i) => rec.Find<Grid>(g => g.Name == "RailItems").GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("rail")).ElementAt(i);
void Reset(ServerViewModel sel, int tab = 0)
{
    main.ShowServersCommand.Execute(null);
    main.SelectedServer = sel;
    rec.Settle(300);
    rec.Find<TabControl>(t => t.Name == "ServerTabs").SelectedIndex = tab;
    rec.Settle(400);
}
void Wait(Func<bool> done, int maxMs = 60000)
{
    var sw = System.Diagnostics.Stopwatch.StartNew();
    while (sw.ElapsedMilliseconds < maxMs && !done()) rec.Hold(250);
}

// ---------------------------------------------------------------- scenes
switch (scene)
{
    case "tour": SceneTour(); break;
    case "create": SceneCreate(); break;
    case "world": SceneWorld(); break;
    case "internet": SceneInternet(); break;
    case "backups": SceneBackups(); break;
    case "update": SceneUpdate(); break;
    case "mods": SceneMods(); break;
    case "console": SceneConsole(); break;
    case "chat": SceneChat(); break;
    case "network": SceneNetwork(); break;
    case "screenshots": SceneScreenshots(); break;
    case "views": SceneViews(); break;
    case "invite": SceneInvite(); break;
    default: Console.Error.WriteLine($"No such scene: {scene}"); Environment.Exit(2); break;
}
// Not a return: timers and sockets of the app would keep the process alive.
Environment.Exit(0);
return 0;

// Who played and when, for the list to have people who are not on. Steve, Alex and Kai are.
void SeedHistory(ServerViewModel vm)
{
    var store = PlayerHistoryStore.For(vm.Config.Id);
    var now = DateTime.UtcNow;
    // Three months of evenings for whoever has their profile opened, the same in every recording.
    var chance = new Random(7);
    for (var day = 88; day > 0; day--)
    {
        if (chance.NextDouble() > 0.5) continue;
        var from = now.Date.AddDays(-day).AddHours(15 + chance.NextDouble() * 5);
        store.Record(new PlayerEvent(PlayerEventKind.Join, "Steve", null), from);
        store.Record(new PlayerEvent(PlayerEventKind.Leave, "Steve", null), from.AddHours(0.3 + 4 * Math.Pow(chance.NextDouble(), 2)));
    }
    Play.World(vm.Config.FolderPath, [("Steve", "0b3b1d5e-0000-4000-8000-000000000001"), ("Alex", "0b3b1d5e-0000-4000-8000-000000000002"),
        ("Kai", "0b3b1d5e-0000-4000-8000-000000000003"), ("Sunny", "0b3b1d5e-0000-4000-8000-000000000004")]);
    foreach (var (name, hours) in new[] { ("Alex", 0.3), ("Kai", 0.2), ("Steve", 0.4), ("Noor", 2.5), ("Sunny", 5.5), ("Zuri", 26), ("Efe", 30), ("Makena", 50), ("Ari", 75) })
    {
        store.Record(new PlayerEvent(PlayerEventKind.Join, name, null), now.AddHours(-hours - 1));
        if (hours > 1) store.Record(new PlayerEvent(PlayerEventKind.Leave, name, null), now.AddHours(-hours));
    }
    store.Flush();
    vm.Players.History.Start();   // the app opens it when it activates the server, which is never done here
    vm.Players.List.Refresh();
}

// A face of the strip that web/_tools/mc_assets.py takes from the game, in the order it has there.
Bitmap? Face(string name)
{
    var at = Array.IndexOf(["Alex", "Ari", "Efe", "Kai", "Makena", "Noor", "Steve", "Sunny", "Zuri"], name);
    if (at < 0) return null;
    using var strip = SKBitmap.Decode(Path.Combine(repo, "web", "_tools", "mc-src", "faces.png"));
    using var face = new SKBitmap(64, 64);
    for (var y = 0; y < 64; y++) for (var x = 0; x < 64; x++) face.SetPixel(x, y, strip.GetPixel(at * 8 + x / 8, y / 8));
    using var png = SKImage.FromBitmap(face).Encode(SKEncodedImageFormat.Png, 100);
    return new Bitmap(png.AsStream());
}

void Shot(string name)
{
    rec.Begin(Path.Combine(outRoot, name), new Point(700, 300));
    rec.Hold(200);
    rec.End();
}

// Every section at rest, to look at them quickly; the README does not use these.
void SceneViews()
{
    Reset(survival); Shot("console");
    Reset(survival, ChatTab); rec.Settle(1500); Shot("chat");
    Reset(survival, PlayersTab); Shot("players");
    survival.Players.History.OpenCommand.Execute(survival.Players.List.Rows.Single(r => r.Name == "Steve")); rec.Settle(1500);
    foreach (var page in Enumerable.Range(0, 5))
    {
        w.GetVisualDescendants().OfType<TabControl>().Single(t => t.Name == "Pages").SelectedIndex = page; rec.Settle(800);
        Shot($"players-profile-{page + 1}");
    }
    survival.Players.History.Details!.BackCommand.Execute(null);
    Reset(survival, ContentTab); rec.Settle(2500); Shot("plugins");
    Reset(creative, BackupsTab); Shot("backups");
    main.ShowTunnelsCommand.Execute(null); rec.Settle(800); Shot("tunnels");
    main.ShowNewsCommand.Execute(null); rec.Settle(500); Shot("news");
    main.ShowSettingsCommand.Execute(null); rec.Settle(500); Shot("settings");
    main.ShowAboutCommand.Execute(null); rec.Settle(500); Shot("about");
    w.Width = 900; w.Height = 560; rec.Settle(500); Shot("about-900");
    main.ShowNewsCommand.Execute(null); rec.Settle(500); Shot("news-900");
    w.Width = W; w.Height = H; rec.Settle(200);
    main.ShowServersCommand.Execute(null);

    // The invitation and the notice of who could not get in, also at the size the window starts with and
    // at the smallest it allows.
    PrepareInvite();
    foreach (var (width, height) in new[] { (1600, 900), (1150, 720), (900, 560) })
    {
        w.Width = width; w.Height = height;
        Reset(creative); Shot($"server-{width}");
        // With the Playit the user installed, whose state is a sentence that takes the address's room.
        var status = creative.Tunnel.PlayitStatusText;
        creative.Tunnel.PlayitStatusText = L.Get("Playit_ActiveBg"); rec.Settle(300); Shot($"server-long-{width}");
        creative.Tunnel.PlayitStatusText = status;
        creative.Config.OwnAddress = "play.example.net"; rec.Settle(300); Shot($"server-own-{width}");
        Hidden.Call(main.Detail, "OpenSettings", creative, ServerSettingsPage.Network); rec.Settle(800);
        w.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "OwnAddressBox").BringIntoView();
        rec.Settle(400); Shot($"settings-own-{width}");
        Hidden.Call(main.Detail, "CloseSettings"); rec.Settle(300);   // the tabs are not there under the settings
        Reset(creative); creative.Config.OwnAddress = null; rec.Settle(300);
        // By hand, because these servers were not added the way the app adds its own.
        creative.PcShutdown.IsArmed = true; Hidden.Call(main.PcShutdown, "ArmedChanged");
        rec.Settle(300); Shot($"server-pc-{width}");
        creative.PcShutdown.IsArmed = false; Hidden.Call(main.PcShutdown, "ArmedChanged");
        main.PcShutdown.LastCallText = L.Format("Pc_LastCallFmt", "1:47");
        main.PcShutdown.LastCallDetail = L.Format("Pc_LastCallDetailFmt", creative.Name);
        main.PcShutdown.IsLastCall = true; rec.Settle(300); Shot($"pc-last-call-{width}");
        main.PcShutdown.IsLastCall = false; rec.Settle(300);
        TurnedAway(creative, "lost connection: You are not white-listed on this server!");
        rec.Settle(300); Shot($"notice-{width}");
        creative.Invite.OpenCommand.Execute(null);
        Wait(() => creative.Invite.IsPackReady, 20000);
        Shot($"invite-{width}");
        creative.Invite.SendCommand.Execute(InviteChannel.WhatsApp); rec.Settle(500); Shot($"invite-sent-{width}");
        creative.Invite.CloseCommand.Execute(null);
        creative.JoinNotice.DismissCommand.Execute(null);
    }
    w.Width = W; w.Height = H; rec.Settle(200);

    main.ShowServersCommand.Execute(null); main.Detail.ShowNewServerCommand.Execute(null); rec.Settle(1500); Shot("new");
    var panel = (NewServerView)main.Detail.NewServerPanel!;
    var worlds = panel.FindControl<WorldPickerView>("WorldPicker")!;
    Hidden.Set(worlds, "AsCards", true); rec.Settle(400); Shot("new-cards");
    panel.FindControl<TextBox>("ParentFolderBox")!.Text = es ? @"D:\Servidores de Minecraft" : @"D:\Minecraft servers";
    Hidden.Call(panel, "OnWorldChosen", worlds.FindControl<Panel>("Cards")!.Children[1].Tag!); rec.Settle(2500); Shot("new-world");
}

// A server with mods and both ways in, for the invitation. The mods are made up: small jars that only say
// what they are.
void PrepareInvite()
{
    var folder = Path.Combine(creative.Config.FolderPath, "mods");
    Directory.CreateDirectory(folder);
    foreach (var name in new[] { "farmers-delight", "waystones", "comforts", "lithium", "sophisticated-backpacks", "just-hammers" })
    {
        using var jar = System.IO.Compression.ZipFile.Open(Path.Combine(folder, name + "-26.2.jar"), System.IO.Compression.ZipArchiveMode.Create);
        using (var json = new StreamWriter(jar.CreateEntry("fabric.mod.json").Open()))
            json.Write($"{{\"schemaVersion\":1,\"id\":\"{name}\",\"version\":\"1.0\",\"environment\":\"*\"}}");
        using var assets = jar.CreateEntry("assets", System.IO.Compression.CompressionLevel.NoCompression).Open();
        var filler = new byte[1_300_000 + name.Length * 90_000];
        new Random(name.Length).NextBytes(filler);
        assets.Write(filler);
    }
    creative.Crossplay.BedrockHost = "builds-castle-bedrock.at.ply.gg";
    creative.Crossplay.BedrockPortText = "41234";
    Shell.Window = new StageWindow();
    var sender = new InviteSender();
    Hidden.Set(sender, "HasApp", (Func<string, bool>)(_ => true));
    Hidden.Set(sender, "Launch", (Func<string, bool>)(_ => true));   // nothing is opened on this computer
    Hidden.Set(creative.Invite, "Sender", sender);
}

// A line as the server writes it, for the player who tries to get in.
void TurnedAway(ServerViewModel vm, string said) =>
    Hidden.Call(vm.JoinNotice, "Read", $"[19:06:12] [Server thread/INFO]: Leo (69b675e2-b8fb-345d-9058-de8b3cb93282) {said}");

// A friend without the mods is turned away: the notice says so and its button opens the invitation.
void SceneInvite()
{
    PrepareInvite();
    Reset(creative);
    rec.Begin(Path.Combine(outRoot, "invite"), new Point(760, 470));
    rec.Hold(900);
    TurnedAway(creative, "lost connection: This server requires Fabric Loader and Fabric API installed on your client!");
    rec.Hold(1900);
    rec.ClickOn(rec.Find<Button>(b => b.Command == creative.JoinNotice.FixCommand));
    Wait(() => creative.Invite.IsPackReady, 20000);
    rec.Hold(1300);
    foreach (var audience in new[] { InviteAudience.Bedrock, InviteAudience.Java })
    {
        rec.ClickOn(rec.Find<Button>(b => Equals(b.CommandParameter, audience)));
        rec.Hold(1300);
    }
    rec.ClickOn(rec.Find<Button>(b => Equals(b.CommandParameter, InviteChannel.WhatsApp)));
    rec.Hold(3000);
    rec.End();
}

void SceneTour()
{
    Reset(survival);
    rec.Begin(Path.Combine(outRoot, "tour"), new Point(800, 560));
    rec.Hold(1100);
    rec.ClickOn(Tab(ChatTab));
    rec.Hold(1500);
    rec.ClickOn(Tab(PlayersTab));
    rec.Hold(1300);
    rec.ClickOn(rec.Find<Button>(b => b.Command == survival.Players.List.ShowAsGridCommand));
    rec.Hold(1500);
    rec.ClickOn(Tab(ContentTab));
    Wait(() => survival.Mods.Search.SearchResults.Count > 0, 20000);
    rec.Hold(1300);
    rec.ClickOn(Rail(1));
    rec.Hold(1700);
    rec.ClickOn(Rail(2));
    rec.Hold(1500);
    rec.ClickOn(Rail(3));
    rec.Hold(1500);
    rec.ClickOn(Rail(0));
    rec.Hold(300);
    rec.ClickOn(Tab(ConsoleTab));
    rec.Hold(900);
    rec.End();
}

void SceneInternet()
{
    Reset(survival);
    survival.Tunnel.TunnelAddress = null;
    survival.Tunnel.TunnelState = TunnelAddressState.Waiting;
    rec.Begin(Path.Combine(outRoot, "internet"), new Point(900, 520));
    rec.Hold(1600);
    survival.Tunnel.TunnelAddress = "survival-friends.gl.joinmc.link";
    survival.Tunnel.TunnelState = TunnelAddressState.Ready;
    rec.Hold(900);
    var copy = rec.Find<Button>(b => b.Command == survival.Tunnel.CopyPublicAddressCommand);
    rec.ClickOn(copy);
    rec.Hold(700);
    var copyAt = rec.Center(copy);
    var toTunnels = rec.All<Button>(b => b != copy && Math.Abs(rec.Center(b).Y - copyAt.Y) < 4 && rec.Center(b).X > copyAt.X).First();
    rec.ClickOn(toTunnels);
    rec.Hold(1400);
    rec.MoveTo(rec.Center(rec.Find<Button>(b => b.DataContext is TunnelSuggestionViewModel)), 700);
    rec.Hold(2000);
    rec.End();
}

void SceneNetwork()
{
    main.ShowServersCommand.Execute(null);
    rec.Settle(300);
    rec.Begin(Path.Combine(outRoot, "network"), new Point(640, 360));
    rec.Hold(500);
    rec.ClickOn(Rail(1));
    rec.Hold(1500);
    var see = rec.Find<Button>(b => b.FindAncestorOfType<TunnelsView>() is not null && b.Command == main.Tunnels.OpenNetworkCommand);
    rec.ClickOn(see);
    Wait(() => !main.Tunnels.Network.IsMeasuring, 40000);
    rec.Hold(2500);
    rec.End();
}

void SceneConsole()
{
    Reset(survival);
    var box = rec.Find<TextBox>(t => t.Name == "CommandBox");
    void Accept() { survival.Console.AcceptSuggestion(); rec.Settle(80); box.CaretIndex = box.Text?.Length ?? 0; }
    rec.Begin(Path.Combine(outRoot, "console"), new Point(900, 300));
    rec.Hold(900);
    rec.ClickOn(box);
    rec.Type("ti");
    rec.Hold(1300);
    Accept(); rec.Hold(1200);
    rec.Type("se");
    rec.Hold(1300);
    Accept(); rec.Hold(2200);
    rec.End();
}

void SceneChat()
{
    Reset(survival);
    var chat = survival.Chat;
    void Says(string body)
    {
        rec.Settle(20);   // an animation counts from the clock's last step, and writing the last frame took a while
        Hidden.Call(chat, "Take", new ConsoleLine("[19:05:00 INFO]: " + body, ConsoleLineKind.Chat));
        rec.Follow();
    }
    rec.Begin(Path.Combine(outRoot, "chat"), new Point(900, 520));
    rec.Hold(700);
    Says($"<Kai> {T("¿a qué hora se reinicia hoy el servidor?", "what time does the server restart today?")}");   // the count on the tab
    rec.Hold(1300);
    rec.ClickOn(Tab(ChatTab));
    rec.Hold(1500);
    rec.ClickOn(rec.Find<TextBox>(t => t.Name == "DraftBox"));
    var reply = T("a las once, cinco minutos", "at eleven, five minutes");
    rec.Type(reply);
    rec.Hold(400);
    chat.SendCommand.Execute(null);
    Says("[Server] " + reply);   // there is no server here to repeat it
    rec.Hold(1300);
    Says($"<Kai> {T("genial, me da tiempo", "great, plenty of time")}");
    rec.Hold(700);
    Says($"<Alex> {T("¡gracias por avisar!", "thanks for the heads-up!")}");
    rec.Hold(2200);
    rec.End();
}

void SceneMods()
{
    Reset(creative);
    var folder = Path.Combine(creative.Config.FolderPath, "mods");
    Directory.CreateDirectory(folder);
    rec.Begin(Path.Combine(outRoot, "mods"), new Point(700, 300));
    rec.Hold(600);
    rec.ClickOn(Tab(ContentTab));
    rec.Hold(900);
    var search = rec.Find<TextBox>(tb => tb.PlaceholderText is not null && tb.PlaceholderText.Contains("Modrinth"));
    rec.ClickOn(search);
    rec.Type("lithium");
    rec.Hold(300);
    rec.ClickOn(rec.Find<Button>(b => b.Command == creative.Mods.Search.SearchCommand));
    Wait(() => creative.Mods.Search.SearchResults.Count > 0 && !creative.Mods.Search.IsSearching);
    var settled = Hidden.Get<Task>(typeof(ServerModsViewModel), creative.Mods, "InstallStatesSettled");
    Wait(() => settled.IsCompleted, 20000);
    rec.Hold(1000);
    var card = rec.All<InstallStateButton>(b => b.DataContext is ModrinthProjectViewModel p && p.Title.Equals("Lithium", StringComparison.OrdinalIgnoreCase)).First();
    var inner = card.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible);
    rec.ClickOn(inner);
    Wait(() => Directory.EnumerateFiles(folder, "*.jar").Any(), 90000);
    rec.Hold(2600);
    rec.End();
}

void SceneBackups()
{
    SetState(creative, ServerState.Stopped);
    creative.Resources.CpuText = "—"; creative.Resources.RamText = "—"; creative.Resources.UptimeText = "—"; creative.PlayerCountText = "0/10";
    creative.Players.ConnectedPlayers.Clear();
    Reset(creative, BackupsTab);
    var backupNow = creative.Backups.BackupNowCommand;
    backupNow.Execute(null);
    for (var k = 0; k < 100 && !Directory.Exists(Path.Combine(creative.Config.FolderPath, "backups")); k++) rec.Settle(100);
    rec.Settle(1500);
    rec.Begin(Path.Combine(outRoot, "backups"), new Point(800, 500));
    rec.Hold(900);
    rec.ClickOn(rec.Find<Button>(b => b.Command == backupNow));
    rec.Hold(2200);
    var restore = rec.All<Button>(b => b.Command == creative.Backups.RestoreCommand).FirstOrDefault();
    if (restore is not null) { rec.MoveTo(rec.Center(restore), 700); rec.Hold(1400); }
    rec.End();
}

void SceneUpdate()
{
    Reset(survival);
    rec.Begin(Path.Combine(outRoot, "update"), new Point(760, 420));
    rec.Hold(700);
    main.Updates.UpdateText = L.Format("Msg_UpdateAvailableFmt", main.VersionText);
    main.Updates.UpdateAvailable = true;
    rec.Hold(1300);
    rec.MoveTo(rec.Center(rec.Find<Button>(b => b.Content as string == L.Get("Update_Now"))), 600);
    main.Updates.UpdateText = L.Get("Update_Downloading");
    main.Updates.IsUpdating = true; main.Updates.CanCancelUpdate = true;
    rec.Click();
    rec.Hold(1400);
    main.Updates.UpdateText = L.Get("Msg_VerifyingChecksum");
    rec.Hold(900);
    main.Updates.CanCancelUpdate = false;
    main.Updates.UpdateText = L.Get("Update_Installing");
    rec.Hold(1100);
    // The installer runs and the app comes back, opening on what's new.
    main.Updates.UpdateAvailable = false; main.Updates.IsUpdating = false;
    main.ShowNewsCommand.Execute(null);
    rec.Hold(3500);
    rec.End();
}

void SceneCreate()
{
    Reset(survival);
    rec.Begin(Path.Combine(outRoot, "create"), new Point(700, 420));
    rec.Hold(700);
    rec.ClickOn(rec.Find<Button>(b => b.Command == main.Detail.ShowNewServerCommand));
    rec.Hold(700);
    var panel = (NewServerView)main.Detail.NewServerPanel!;
    // Before the form is seen: the folder it starts with is the user's own.
    panel.FindControl<TextBox>("ParentFolderBox")!.Text = es ? @"D:\Servidores de Minecraft" : @"D:\Minecraft servers";
    rec.ClickOn(panel.FindControl<Button>("CreateCard")!);
    rec.Hold(800);
    rec.ClickOn(panel.FindControl<TextBox>("NameBox")!);
    rec.Type(T("Eventos", "Events"));
    rec.Hold(400);
    var paper = panel.FindControl<ServerTypePicker>("TypePicker")!.GetVisualDescendants().OfType<RadioButton>().ElementAt(1);
    rec.ClickOn(paper);
    rec.Hold(900);
    rec.ClickOn(panel.FindControl<CheckBox>("EulaCheck")!);
    rec.Hold(700);
    // Create: pressed, but released off the button so nothing is really downloaded.
    var version = (panel.FindControl<ComboBox>("VersionCombo")!.SelectedItem as MinecraftVersion)?.Id ?? "26.3";
    var create = panel.FindControl<Button>("CreateButton")!;
    rec.MoveTo(rec.Center(create));
    rec.Press();
    Hidden.Call(panel, "SetBusy", true);
    var log = panel.FindControl<TextBox>("ProgressLog")!;
    string[] steps =
    {
        L.Format("Msg_Resolving", version),
        L.Format("Msg_CheckingJava", version, 25),
        L.Format("Msg_JavaCompatibleFound", 25),
        L.Get("Msg_PaperResolving"),
        L.Format("Msg_DownloadingJarSize", 52),
        L.Get("Msg_VerifyingChecksum"),
        L.Get("Msg_WritingEula"),
        L.Get("Msg_ServerCreated"),
    };
    foreach (var line in steps) { log.Text = log.Text + line + "\n"; log.CaretIndex = log.Text.Length; rec.Hold(450); }
    var events = Make(T("Eventos", "Events"), ServerType.Paper, version, 25569, 20, T("Eventos", "Events"), false, world: true);
    events.Tunnel.TunnelState = TunnelAddressState.Waiting;
    main.Detail.NewServerPanel = null; main.Detail.IsNewServerOpen = false;
    main.Servers.Add(events);
    main.SelectedServer = events;
    SetState(events, ServerState.Starting);
    rec.Hold(500);
    var startLines = StartLog($"paper-{version}.jar", version, 25569);
    for (var i = 0; i < startLines.Length; i += 3)
    {
        Console_(events, startLines.Skip(i).Take(3));
        rec.Hold(300);
    }
    Run(events, "0/20", "9 %", "1.8 GB", "0m 12s", "25569");
    events.Tunnel.TunnelAddress = "events-season.gl.joinmc.link";
    events.Tunnel.TunnelState = TunnelAddressState.Ready;
    rec.Hold(1800);
    rec.End();
}

void SceneWorld()
{
    Reset(survival);
    main.Detail.ShowNewServerCommand.Execute(null); rec.Settle(1500);
    var panel = (NewServerView)main.Detail.NewServerPanel!;
    // Before the form is seen: the folder it starts with is the user's own.
    panel.FindControl<TextBox>("ParentFolderBox")!.Text = es ? @"D:\Servidores de Minecraft" : @"D:\Minecraft servers";
    var picker = panel.FindControl<WorldPickerView>("WorldPicker")!;
    rec.Begin(Path.Combine(outRoot, "world"), new Point(900, 420));
    rec.Hold(1500);
    rec.ClickOn(picker.FindControl<Avalonia.Controls.Primitives.ToggleButton>("CardsButton")!);
    rec.Hold(1300);
    rec.ClickOn((Control)picker.FindControl<Panel>("Cards")!.Children[0]);
    rec.Hold(2600);
    rec.ClickOn(panel.FindControl<RadioButton>("SameWorldRadio")!);
    rec.Hold(2600);
    rec.ClickOn(panel.FindControl<RadioButton>("CopyWorldRadio")!);
    rec.Hold(900);
    rec.ClickOn(panel.FindControl<CheckBox>("EulaCheck")!);
    rec.Hold(500);
    // Create: pressed, but released off the button so nothing is really downloaded.
    var name = panel.FindControl<TextBox>("NameBox")!.Text!;
    var version = (panel.FindControl<ComboBox>("VersionCombo")!.SelectedItem as MinecraftVersion)?.Id ?? "1.21.11";
    rec.MoveTo(rec.Center(panel.FindControl<Button>("CreateButton")!));
    rec.Press();
    Hidden.Call(panel, "SetBusy", true);
    var log = panel.FindControl<TextBox>("ProgressLog")!;
    string[] steps =
    {
        L.Format("Msg_WorldCopyingFmt", 40), L.Format("Msg_WorldCopyingFmt", 90), L.Get("Msg_WorldCopied"),
        L.Format("Msg_Resolving", version), L.Get("Msg_WritingEula"), L.Get("Msg_ServerCreated"),
    };
    foreach (var line in steps) { log.Text = log.Text + line + "\n"; log.CaretIndex = log.Text.Length; rec.Hold(450); }
    var made = Make(name, ServerType.Vanilla, version, 25569, 20, name, false, world: true);
    main.Detail.NewServerPanel = null; main.Detail.IsNewServerOpen = false;
    main.Servers.Add(made);
    main.SelectedServer = made;
    SetState(made, ServerState.Starting);
    Run(made, "0/20", "9 %", "1.6 GB", "0m 12s", "25569");
    rec.Hold(1600);
    rec.End();
}

// The pictures of docs/screenshots. The last frame of each folder is the picture.
// The store with a card in each state: installed, switched off, waiting for an update, for the pack, and not here.
void ShotOfTheStore()
{
    w.Height = 1500;
    Reset(creative, ContentTab);
    var mods = creative.Mods;
    void Install(string project, bool pack = false, McServerLauncher.Models.Modrinth.VersionResult? version = null)
    {
        var done = mods.InstallModAsync(project, version, pack);
        Wait(() => done.IsCompleted, 90000);
        if (!done.IsCompletedSuccessfully || !done.Result) throw new InvalidOperationException($"{project} could not be installed");
    }
    Install("fabric-api");
    Install("appleskin");   // it needs the Fabric API, or the app would offer to remove that
    Install("lithium");
    Install("ferrite-core");
    Install("sodium", pack: true);
    var builds = new ModrinthService().GetProjectVersionsAsync("entityculling", ServerType.Fabric);
    Wait(() => builds.IsCompleted, 20000);
    var newest = builds.Result!.First(v => v.GameVersions.Contains("26.2"));
    Install("entityculling", pack: true, version: builds.Result!.SkipWhile(v => v != newest).Skip(1).First());
    mods.ToggleModCommand.Execute(mods.InstalledMods.Single(m => m.FilePath.Contains("ferrite", StringComparison.OrdinalIgnoreCase)));
    Wait(() => mods.Search.SearchResults.Count > 0 && !mods.Search.IsSearching);
    mods.RefreshInstalledModsCommand.Execute(null);
    var settled = Hidden.Get<Task>(typeof(ServerModsViewModel), mods, "InstallStatesSettled");
    Wait(() => settled.IsCompleted, 20000);
    mods.Notice.DismissInstallNoticeCommand.Execute(null);
    rec.Settle(2500);   // the icons arrive
    rec.Begin(Path.Combine(outRoot, "mods-plugins"), new Point(1500, 1480)); rec.Hold(300); rec.End();
}

void SceneScreenshots()
{
    Reset(survival);
    rec.Begin(Path.Combine(outRoot, "main"), new Point(1500, 880)); rec.Hold(300); rec.End();
    w.Height = 1100;   // taller, for the lists to fit; record.py cuts the top
    Reset(survival, PlayersTab); rec.Settle(1500);
    rec.Begin(Path.Combine(outRoot, "players"), new Point(1500, 1080)); rec.Hold(300); rec.End();
    survival.Players.History.OpenCommand.Execute(survival.Players.List.Rows.Single(r => r.Name == "Steve")); rec.Settle(1500);
    rec.Begin(Path.Combine(outRoot, "player-profile"), new Point(1500, 1080)); rec.Hold(300); rec.End();
    w.GetVisualDescendants().OfType<TabControl>().Single(t => t.Name == "Pages").SelectedIndex = 1; rec.Settle(800);
    survival.Players.History.Details!.Mined.ToggleCommand.Execute(null); rec.Settle(500);
    rec.Begin(Path.Combine(outRoot, "player-blocks"), new Point(1500, 1080)); rec.Hold(300); rec.End();
    survival.Players.History.Details!.BackCommand.Execute(null);
    ShotOfTheStore();
    w.Height = H;
    Reset(survival);
    main.Detail.ShowNewServerCommand.Execute(null); rec.Settle(500);
    var panel = (NewServerView)main.Detail.NewServerPanel!;
    // Before the form is seen: the folder it starts with is the user's own.
    panel.FindControl<TextBox>("ParentFolderBox")!.Text = es ? @"D:\Servidores de Minecraft" : @"D:\Minecraft servers";
    rec.Begin(Path.Combine(outRoot, "new-server"), new Point(1500, 880));
    rec.ClickOn(panel.FindControl<Button>("CreateCard")!);
    rec.Hold(600);
    rec.ClickOn(panel.FindControl<TextBox>("NameBox")!);
    rec.Type(T("Eventos", "Events"));
    rec.ClickOn(panel.FindControl<ServerTypePicker>("TypePicker")!.GetVisualDescendants().OfType<RadioButton>().ElementAt(1));
    rec.Hold(2500);
    panel.FindControl<CheckBox>("EulaCheck")!.IsChecked = true;
    rec.Hold(600);
    rec.End();
    main.SelectedServer = survival; rec.Settle(500);
    main.Detail.ConfigureServerCommand.Execute(null); rec.Settle(1500);
    rec.Begin(Path.Combine(outRoot, "settings"), new Point(1500, 880)); rec.Hold(300); rec.End();
}

static void WriteGrassIcon(string path)
{
    var rnd = new Random(3);
    using var bmp = new SKBitmap(64, 64);
    using var c = new SKCanvas(bmp);
    var greens = new[] { "#5DA83A", "#4E9A2E", "#6DBB45", "#448A28" };
    var dirts = new[] { "#8B5E3C", "#7A5133", "#966A45", "#6B462B" };
    for (var y = 0; y < 16; y++)
        for (var x = 0; x < 16; x++)
        {
            var edge = 3 + ((x * 7 + 3) % 3 == 0 ? 1 : 0) + (x % 5 == 0 ? 1 : 0);
            var pal = y < edge ? greens : dirts;
            using var paint = new SKPaint { Color = SKColor.Parse(pal[rnd.Next(pal.Length)]) };
            c.DrawRect(x * 4, y * 4, 4, 4, paint);
        }
    using var data = SKImage.FromBitmap(bmp).Encode(SKEncodedImageFormat.Png, 100);
    File.WriteAllBytes(path, data.ToArray());
}
