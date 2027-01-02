# Architecture

> ¿Prefieres español? Lee la versión en [español](architecture.es.md).

MC Server Launcher is a **Avalonia / .NET 10** desktop app that follows the **MVVM** pattern
(using [CommunityToolkit.Mvvm](https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/)) with the
[Avalonia](https://avaloniaui.net/) Fluent theme (cross-platform). It manages one or more Minecraft servers without
`.bat` files, console windows or editing config files by hand.

## The big picture

How the pieces fit. An arrow reads *uses*, and each box names the real classes that do that job, so
every name is something you can search for. Blue is the window, green the services, yellow what is
kept on disk and purple the internet. The sections below explain the pieces one by one.

```mermaid
flowchart LR
    win["MainWindow<br/>MainViewModel"]
    svm["ServerViewModel<br/>one per server"]
    store[("The app's data folder<br/>servers.json · settings.json<br/>players/")]
    upd["UpdateService<br/>SelfUpdater"]
    jar["ServerJarInstaller<br/>new server, new type"]
    run["ServerProcessManager<br/>JavaService · PortService<br/>the java process"]
    protect["BackupCoordinator<br/>WorldBackupService<br/>LiveWorldBackup"]
    content["ModrinthService<br/>ModDependencyService<br/>CleanupAdvisor"]
    online["PlayitApiService<br/>PlayitAgentRunner<br/>CrossplayService"]
    wake["WakeOnDemandListener<br/>NetherNetWakeListener<br/>RakNetWakeListener"]
    hist["PlayerHistoryStore"]
    folder[("The server's folder<br/>world · mods · backups")]
    web["Mojang · Paper · Purpur<br/>Fabric · Forge · NeoForge<br/>Pumpkin · Adoptium (Java)"]
    mr["Modrinth · GeyserMC"]
    pl["Playit.gg<br/>through playit-proxy"]
    gh["GitHub releases"]

    win --> svm
    win --> store
    win --> upd --> gh
    win --> jar --> web
    svm --> run --> folder
    run --> web
    svm --> protect --> folder
    svm --> content --> mr
    svm --> online --> pl
    online --> mr
    svm --> wake
    svm --> hist --> store

    classDef ui fill:#dbeafe,stroke:#2563eb,color:#0f172a
    classDef svc fill:#dcfce7,stroke:#16a34a,color:#0f172a
    classDef disk fill:#fef9c3,stroke:#ca8a04,color:#0f172a
    classDef net fill:#f3e8ff,stroke:#9333ea,color:#0f172a
    class win,svm ui
    class upd,jar,run,protect,content,online,wake,hist svc
    class store,folder disk
    class web,mr,pl,gh net
```

The first map started from the one [GitDiagram](https://gitdiagram.com/juanp-g/mc-serverlauncher) generated
by itself; the wiring it left out was filled in and every arrow checked against the code. What happens
when a server is started has its own map under [Starting a server](#starting-a-server).

**The stack**: what each layer is built with and how they talk. In the [interactive version](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.html) every piece opens its files and tests, and the sequence diagrams of the main functions follow.

[![The stack](../diagrams/img/stack.en.svg)](../diagrams/img/stack.en.svg)

## Layers

The project (`McServerLauncher/`) is organized by responsibility:

| Folder | Responsibility |
|---|---|
| `Models/` | Plain data: persisted config (`ServerConfig`), settings (`AppSettings`), enums (`ServerState`, `PlayitState`). Two subfolders hold the shapes that come from elsewhere: `Modrinth/` (what the API returns) and `Store/` (what the store shows, independent of where it came from). |
| `Services/` | All the logic with no UI: processes, files, network, Java, Playit, ports, etc. Each service is a small, focused class. |
| `Imaging/` | What is read into a picture or a colour, with nothing on screen: `ImageCache` (the store's images), `PlayerHeads` (a player's face from mc-heads.net, four at a time and only for names a Java account can have), `PlayerBust` (the head and shoulders of their profile, put together from their skin), `GameArt` (the picture of a block, an item or a mob, over `GameCatalog`), `GifFrames` (an animated GIF as its pictures), `PictureFit` (how large an article's picture may be drawn) and `ColorPalette` (the chooser's swatches and how readable a colour is). |
| `ViewModels/` | The state and commands the UI binds to (`MainViewModel`, `ServerViewModel` and one per area of its page, one per panel: `ServerModsViewModel`, `ServerBackupsViewModel`, `ModDetailsViewModel`, and one per section of the window: `TunnelsViewModel`, `SettingsViewModel`). Bindable state and `RelayCommand`s, not Avalonia controls. |
| `Views/` | The `.axaml` windows, dialogs and sections of the main window (Avalonia XAML) and their thin code-behind. |
| `Localization/` | The translation system (`Localizer` + `{loc:Loc}` markup extension). |
| `Behaviors/` | Attached behaviors: `AutoScrollBehavior` (the console and the chat follow the tail while the reader is at the bottom), `ResetScrollBehavior` (a list goes back to the top when its contents are *replaced*, not appended), both over `ItemsSourceWatcher` (the changes of whichever collection a list shows), MOTD coloring in `MinecraftMotd` and Markdown rendering in `MarkdownBody`. |
| `Controls/` | Custom controls: `Sparkline` for the CPU/RAM mini-charts, `PlayCalendar`, `HourBars` and `ShareBar` (the days somebody played, the hours, and how much of the most one thing is), `CardGridPanel` (cards of one size, as many per row as fit), `MarqueeText` for names that slide when they do not fit, `ButtonBar` (the new-server panel's bar: the box in the middle takes its own row when the texts do not fit), and the sliding menu marks (`SlidingIndicator`, `TabUnderline`, `SelectionMarker`). |
| `Converters/` | What a binding turns a value into: `BoolOpacityConverter`, `ConsoleBrushConverter` and `ConsoleHighlightConverter` (the colour of a console line and the marking of what was searched for), `NoticeBrushConverter` (the install banner's background), `StepStateConverters` (the colour of the connection test's verdict) and `WholeNumberConverter` (an `int` setting to a `NumericUpDown`, whose value is a `decimal?` that is null while the box is empty). Only the views use them. |
| `Styles/` | `Shared.axaml`: the styles more than one view needs (`Border.card`, `Border.tile`, the stat text, the secondary buttons…), and `Motion.axaml`: all of the app's motion. Both included from `App.axaml`. |
| `Resources/` | `Strings*.resx` (translations), `app.ico`, and the store's two data files (`store-tags.json`, `store-summaries.json`). |

> **The smaller view models** hang off those: `PlayerHistoryViewModel` (records what players do from the
> server's console and shows each one's profile; built by `ServerPlayersViewModel` as `History`),
> `PlayerListViewModel` (the Players tab's one list, as `List`: everybody in the history, `usercache.json` or
> any of the server's lists, with filters, search, thirty at a time, as rows or as cards), `PlayerRowViewModel`
> (one player and what can be done to them; the same object in the list, the whitelist and the profile, and
> kept between refreshes so a half-written ban reason survives them), `PlayerDetailsViewModel` (the profile
> that is open: it reads the world's files once, off the UI thread, and hands each page its share),
> `StatListViewModel` (one list of it, which shows a few and opens whole), `PlayerActivityViewModel` (what they
> did, visit by visit), `GameRowViewModel` (a line with a picture of the game), `TunnelRowViewModel` and
> `TunnelSuggestionViewModel` (one line of the Tunnels table and of its "things I can fix" panel),
> `CleanupSuggestionViewModel` (one row of the clean-up panel), `ConnectionStepViewModel` and `ProbeRow`
> (one stretch of the connection test and one row of its technical table), `ConsoleKindFilter` (a
> category of console line as a toggle with a count), `InstalledModFilter` (what the installed list's
> search box matches), `ServerIconImage` (the one place `server-icon.png` is read back as an image, and only up to 1024 px a side),
> `BulkObservableCollection` (the console lists, which raise one `Reset` instead of one event per line),
> `AddressRetry` (how long to wait between the first tunnel-address lookups) and `AppSection`
> (what fills the window next to the rail).
>
> The UI-free half of each colour decision is kept out of `ViewModels/` on purpose, so a setting
> that is serialized to `settings.json` never has to know Avalonia exists: `ConsoleColors` /
> `ConsolePalette`, `NotificationPalette` / `NotificationBrushes` and `ServerTypeCatalog` /
> `ServerTypeBrushes` are three instances of the same split — hex strings in `Services/`, brushes in
> `ViewModels/`. The hex a setting starts from is in `Models/DefaultColors`, the one place it is typed.

> **`ServerConfig` announces its own changes, and the view models share the instance.** It and
> `NotificationSettings` are the two `Models/` types that do — both are written while something else
> is on screen showing them: a loader install, the seed read from the console, a server's settings
> being saved. They were plain objects, on the argument that a
> persisted model should not depend on MVVM; that argument does not survive contact with the fact
> that `Models/` and `ViewModels/` are folders in one assembly, so the dependency was already there,
> and what the rule actually bought was a class of bug. Everything derived from the config simply
> never recomputed: converting a server changed the disk and left the app describing what the folder
> used to be until it was restarted.
>
> **This does not change `servers.json`.** Reflection-based System.Text.Json writes public
> properties; the generated ones keep the exact names the auto-properties had; `ObservableObject`
> contributes only events, which are not serialized. The key *order* is not promised, and nothing
> reads the file positionally. `ServerConfigFormatTests` holds every part of that down — the exact
> key set, `Type` still being the integer that is the file format, the two `[JsonIgnore]` computed
> paths staying out, and a file written by an older version still opening.
>
> Never give either class a `Clone` built on `MemberwiseClone`: it copies the `PropertyChanged`
> delegate, so the copy raises changes at the original's subscribers. `NotificationSettings.Clone`
> is field-by-field, and `AppSettings` — which does use `MemberwiseClone`, to save a copy with the
> secrets encrypted — is deliberately left a plain object: nothing binds to it, because
> `SettingsViewModel` wraps the fields it shows and raises their changes itself.

> **One table says what each field of the config feeds.** `ServerConfigEffects` has a row per
> `ServerConfig` property: which properties of `ServerViewModel` and of its mods, resources and
> crossplay view models to announce,
> and what has to be redone that a notification cannot express — re-read the port, rescan the
> content folder, close the store's details page, search again, reopen the wake listener, reload the
> backups. `ServerViewModel` subscribes to `Config.PropertyChanged` once and applies the row, on the
> UI thread (crossplay writes the Bedrock port from a background continuation). A field nothing
> shows gets a row too, carrying the reason.
>
> **`ServerConfigEffectsTests` is what makes this hold.** Every writable property of `ServerConfig`
> must appear exactly once, and every view-model property a row names must still exist. A field
> added without a row fails on the day it is written, and a rename that misses the table fails
> instead of announcing a name nothing listens for. That is the whole point: the bug was never hard,
> it was just quiet.
>
> Persisting is deliberately not one of the effects; saving stays where it is, once, when the
> server's settings are saved.
>
> Those settings are a page in the window (`ServerSettingsView`, its pages under
> `Views/ServerSettings`), not a dialog, so they cannot edit the live config the way the old edit
> dialog did: nothing modal stops the rest of the app from looking at it half edited. The controls
> edit a copy (`ServerSettingsDraft`), and Save copies back only the fields that changed — the live
> config goes on being written meanwhile by a loader install or the seed read from the console, and
> copying the whole copy back would undo that. Leaving the page with something unsaved is refused by
> the save bar itself, not asked about in a window.
>
> What else holds for that page:
>
> - **One row per page.** `ServerSettingsPages` holds each page's icon, texts and the fields and
>   `server.properties` keys it owns; which fields the page can edit at all comes from the rows
>   (`ServerSettingsPagesTests`).
> - **Files first, live config last.** Save writes `server.properties`, the icon and Geyser's
>   config into the folder the draft names, and only then copies the changed fields into the live
>   config. A file that cannot be written leaves the server as it was; each file counts as saved as
>   soon as it is written (`ServerSettingsDraftTests`). What the window does after a save (writing
>   `servers.json`, moving the wake listener to a new port) is awaited, and a failure is said on the
>   page's bar, whose Save tries again.
> - **Locked while it saves.** A Horizon server's settings are written by another program, away from the
>   UI thread (`ServerPropertiesService.UpdateAsync`), so the window keeps answering. Until it ends the
>   page takes no edit, no second Save, no Discard and no leaving, and its bar says it is saving. The rest
>   of the save goes on in the UI thread, in the same order.
> - **It follows the live config.** A field something else changes while the page is open (a failed
>   install switching multi-version back off, the Bedrock port crossplay picked) is taken in unless
>   the user edited it there (`ServerSettingsDraft.ChangedOutside`); the page stops listening when it
>   is closed (`Detach`).
> - **Ports and problems.** `PortOwners` says which other server has a Java or a Bedrock port, and
>   each `SettingsProblem` names its field, so the Network page shows it under its own box.
> - **A running server** rewrites `server.properties` from what it loaded whenever its whitelist is
>   switched; `PropertiesSavedWhileRunning` writes what was saved meanwhile back after that command.
> - **Number boxes** take whole numbers only, in any language (`WholeNumberBoxes`): with the default
>   parser, Spanish read `1.5` GB as 15.

> **A constructor assembles; `Activate()` starts.** `ServerViewModel` and `MainViewModel` each split
> in two. The constructor reads — the config, the console palette, the server's own files — and
> leaves nothing running behind it. `Activate()` is everything that reaches outside the object: the
> polling timers, the shared `PlayitManager` / `PlayitAgentRunner` subscriptions, the tunnel
> lookups, the wake-on-demand socket, the update check. `MainWindow` calls
> `MainViewModel.Activate()` from `Opened`, and that reaches every server; a server registered later
> is activated by `Register` on the spot.
>
> `ShutdownAsync()` is the exact mirror, and both are safe to call twice — `Opened` fires again
> every time the window comes back from the tray. This is why the two can be built in a test at all:
> before the split, constructing one started three timers, opened a socket and called the network,
> so nothing that touched them could be tested except through its pure pieces.

> **The big view models are facades over small classes.** `ServerViewModel` (2,400 lines at its
> peak) and `ServerModsViewModel` (2,100) used to hold every rule of their screens in one class. The rules
> now live in plain classes that raise events, and the view model keeps what the XAML binds to —
> the properties and commands — as one-line forwarders, because the bindings are by name
> (`CompileBindings=False`) and renaming one breaks the screen without a compiler error.
>
> - **What a running server decides for itself.** `IdleShutdownController` (with `IdlePolicy`, the
>   pure rules: when the countdown runs, when it is long enough, the wake grace),
>   `WakeOnDemandController`, `StartPreflight` (the checks before a start), `PlayerAdmin` (op, ban,
>   whitelist and kick: through the console, or in the server's files while it is stopped), `TunnelAddressTracker` (looking the public address up
>   and keeping it) and `ConsoleBuffer` (the lines, their filters and their counts).
> - **How they talk to the view model.** Each takes a small *host*: a record of delegates
>   (`IdleHost`, `WakeHost`, `PreflightHost`, `TunnelHost`) or, for `PlayerAdmin`,
>   `IPlayerAdminHost`, implemented explicitly by `ServerPlayersViewModel`. None of them knows Avalonia,
>   so each is tested alone with a fake host and, where time matters, an injected clock
>   (`IdleShutdownControllerTests`, `StartPreflightTests`, `PlayerAdminTests`…).
> - **One view model per area of the server's page.** `Disk` (`ServerDiskViewModel`), `Firewall`
> (`FirewallNoticeViewModel`), `Console` (`ServerConsoleViewModel`), `Chat` (`ServerChatViewModel`), `Crossplay`
> (`CrossplayViewModel`), `Players` (`ServerPlayersViewModel`), `Tunnel` (`ServerTunnelViewModel`),
> `Invite` (`InviteViewModel`), `JoinNotice` (`JoinNoticeViewModel`), `PcShutdown` (`ServerPcShutdownViewModel`) and `Resources`
> (`ServerResourcesViewModel`: memory, CPU and speed) are properties of
> `ServerViewModel` that the XAML reaches by path (`{Binding Tunnel.TunnelAddress}`). Each asks its
> server only through its own host record; what stays in `ServerViewModel` is what the server is
> and its life: starting, stopping, restarting and what happens when the state changes.
> - **Mods.** `ServerModsViewModel` keeps what the tab binds to and hands each job to a class of
> its own: `InstalledContentIndex` (what every installed file is, one answer per SHA-1 shared by
> all of them), `ModDependencyInstaller` (find and install what a mod needs), `ModInstaller`
> (install one mod and take the old copies out), `ModUpdater` (check and update), `LibraryUpdater`
> (update the library mods when a start asks for it), `StoreBrowser`
> (the query behind the store page, and which answer is the current one), `CleanupScanner`
> (the facts behind the clean-up panel), `ModpackExporter` (the pack for the players) and
> `PendingUpdateStore` (the newer versions the last check found). They take a token on every
> call and never keep one, because `Shutdown()` replaces the view model's. The store itself is
> `ModrinthService`, whose methods are `virtual` so the tests can put a fake in its place
> (`FakeModrinthStore`): installing and updating, which had no test before, now have
> (`ModInstallerTests`, `ModUpdaterTests`, `StoreBrowserTests`). What the tab binds to is divided
> too: `Search` (`StoreSearchViewModel`), `Notice` (`InstallNoticeViewModel`), `Export`
> (`ModpackExportViewModel`), `PlayerPack` (`PlayerPackViewModel`) and `MissingLibraries`
> (`MissingDependenciesViewModel`) are view models of their own that the XAML reaches by path;
> the installed list, updating, installing and the details page stay in `ServerModsViewModel`.
> - **What is left in the shell views.** `MainViewModel` keeps the sections, the server list,
> adding and removing servers and shutting down. Beside it: `Detail` (`DetailAreaViewModel`: the
> new-server panel, a server's settings and the rules for leaving them), `Updates`
> (`AppUpdateViewModel`, over `AppUpdateCoordinator`), `NewsFeed` (`NewsFeedWatcher`), `Discord`
> (`DiscordPresenceController`) and `NewServerSetup`; what a removed server leaves behind goes to
> `RemovedServerLeftovers`. No view model builds a panel: `Detail` asks `IServerPanels`, which the
> window hands in, and knows each one only through `INewServerPanel` and `IServerSettingsPanel`. The question
> before removing a server is asked the same way. Automatic backups are decided by
> `BackupCoordinator.ClockTick`, and the process sampling is `ProcessStatsService`;
> `ServerViewModel` keeps the timers, and `ServerResourcesViewModel` the figures the screen binds to.
> - **Services used by more than one screen.** `ServerProvisioningService` (create a server or adopt
>   a folder: the new-server panel only reads its form), `LoaderChangeService` (convert a server to
>   another loader; if the install fails, the mods it set aside go back) and `AppUpdateCoordinator` (download, verify and stage an update behind
>   `IUpdateSource`, so the window only reports phases). `PlayitStatus` and `ReachabilitySignal` are
>   the pure answers to "what does the tunnel look like" and "can people reach this".
> - **Small shared helpers.** `AppPaths` (the data folders), `AppHttp` (the one place an
>   `HttpClient` is made), `FileCleanup` (delete without throwing) and `FileModes` (make a file executable).
> - **Dialogs.** A view model that has to ask a question, the save path of a zip or what to do about
>   missing dependencies goes through `IDialogService` (`Shell.Dialogs` unless one is handed to it),
>   whose real windows are in `Views/AppDialogs` and which is a fake in tests. `Shell` is where the view
>   models find what takes a window: the dialogs, `IAppWindow` (is it hidden, is anybody looking, its
>   clipboard) and `IPopups` (the cards in the corner of the screen); `AppShell.Connect` fills it as the
>   app starts. No view model makes a view or a dialog; a test says so.
>
> The longer methods that remained were split the same way — into named steps that each read at one
> level (`ConnectionTestViewModel.RunAsync`, `PlayitAgentRunner.StartAsync`,
> `ServerJarInstaller.InstallAsync`, the Adoptium download, the `mods.toml` reader, the toast and
> message-box builders, the Markdown renderer). Behaviour is unchanged.

Data lives **per user** under `%APPDATA%\McServerLauncher\` (`~/.config/McServerLauncher/` on Linux
and macOS):

- `servers.json` — the server list and each server's config.
- `settings.json` — global settings (language, Playit agent secret key, last-seen version…).
  Both JSON files are written **atomically** (`AtomicJsonFile`): the previous version is kept as
  `.bak`, and a corrupt file is quarantined as `.bad` and recovered from the `.bak` when possible
  (the user is warned at startup instead of silently losing the list). A file that cannot be *opened*
  (an antivirus holding it, no permission) is not a corrupt one: it is retried for half a second, left
  where it is, and nothing is written over it for the rest of the session. While the server list is in
  any of those states, nothing kept per server (player history, ledgers, memory history) is pruned.
  `whitelist.json` and `banned-players.json` in a server folder follow the same rule: written beside
  and moved over (`PlayerFiles.Write`), and never rewritten when they could not be read.
- `java\` — Java runtimes the app installs (Temurin/Adoptium).
- `logs\` — the persistent console log (`launcher-yyyy-MM-dd.log`, pruned after 14 days, at most 50 MB a day), and
  `crash-*.log` from `CrashLog` when an exception escapes every handler (the newest 20 are kept). It is
  hooked to the AppDomain, to unobserved tasks and to the UI dispatcher; on the dispatcher the app
  writes it down and carries on, since closing would leave every server it started running unwatched.
- `cache\images\` and `cache\store\` — the store's disk caches: project icons and gallery
  screenshots (`ImageCache`, pruned after 30 days) and the API responses (`StoreCache`). Both are
  disposable; deleting them costs a few requests and nothing else. Their disk half is one class
  (`DiskCache`): file names from a hash of the key, written whole, pruned by age.
- `content\<serverId>\ledger.json` — what the clean-up panel remembers about each server's mods: when
  each was switched off, who last needed each library, and the "Not now"s (`ContentLedger`). This,
  `memory\` and `players\` keep one folder per server through `PerServerFolders`, the one place that
  deletes the folders of servers that are gone.
- `playit-agent\` — Playit's official `playitd` binary, downloaded once and pinned to the version
  the app registers (`PlayitAgentRunner`).
- `instance.lock` — the exclusive file lock that keeps the app to one running copy per user
  (`SingleInstance`).
- `.secret.key` — the AES-GCM key that encrypts secrets on Linux/macOS (Windows uses DPAPI, so no
  key file there). `.secret.key.lock` stays beside it: whoever creates the key holds it, so that two
  processes cannot end up with different ones.
- *(optional)* `store-tags.json` / `store-summaries.json` — if either exists it replaces the copy
  embedded in the app, so tags and plain-language summaries can be changed without a new build.

Each server's own folder also holds a `backups\` directory with the automatic world backups. There
are no hard-coded machine paths.

## Key services

- **`ProgramOutput`** — reads what a program that stays open prints (each server and the Playit agent), line by
  line, on two background threads of its own. Not with `Process.BeginOutputReadLine`: on Windows it keeps two
  threads of the pool while the program runs, and the pool starts with one per processor. With four processors
  a new job of the app waited 2.5 s for its turn after starting three servers, and 0.5 s each time the pool
  shrank back; now it does not wait (`ProgramOutputTests`). Installers, which end soon and whose output has to
  be waited for, still use the framework's.
- **`ServerProcessManager`** — owns the `java` process lifecycle: starts it (no console window),
  redirects stdin/stdout/stderr, re-emits each output line via an event, and stops it cleanly by
  sending `stop` (with a kill fallback). The kill waits `ServerViewModel.StopTimeout` (60 s), one
  value for the Stop button, Restart and closing or updating the app — closing used to allow fifteen
  seconds, less than a large modpack needs to save. Whatever is typed to the server goes through
  `SendCommand`, which turns any line break inside the command into a space (the server reads its input a
  line at a time, so a break was a second command) and only queues the line: a single reader writes the queue to the process's input in
  order and flushes each line, and `StopAsync` queues its `stop` behind them and waits for that write. A JVM
  that is frozen and not reading used to freeze the window with it, because the write happened on the caller's
  thread. The stop's deadline covers that write too, so a server that no longer reads is still killed.
  A Java server counts as `Running` only on its own `Done (…s)!` message, anchored to the start of the
  line's message (`IsReadyLine`), and the move from `Starting` takes the same lock as a stop. What a Java
  server is started with is `JavaServerArguments`, and its input is a `ServerCommandPipe`; the manager keeps
  the process, its state and its events.
- **Who disposes what.** Shutting down is not the end: after a failed update the app comes back with the same
  view models, so `ShutdownAsync` / `Shutdown()` stop work but release nothing. Disposal happens on the one
  terminal path, `MainViewModel.ForgetServerAsync` → `ServerViewModel.Dispose()`, which lets go of the
  subscription to its config and releases the process
  manager, the backup coordinator, the Mods and Performance-solutions pages, the connection test and the idle
  timer. `PlayitManager` and `PlayitAgentRunner` are shared by every server and live as long as the app, so
  no server disposes them. Failures the app survives on purpose (a corrupt cache entry, a port query that did
  not run) go to the log through `Safe.Note(area, what, error)` instead of an empty `catch`. The agent
  runner checks after its download that the user has not disconnected meanwhile, and `CanManageTunnelsAsync`
  remembers a yes only for Playit's "tunnel not found", not for any failure that is not an auth error.
- **Closing the window.** `CloseDecision` orders the answers: hide to the tray, hold for unsaved
  settings (once for the settings on screen: saving or discarding them clears it, so every new set of
  unsaved changes holds a close again), shut down, or — while a shutdown is already running — stay, because the shutdown ends the process
  itself. `MainViewModel.ShutdownAllAsync` never throws: each step is tried and its failure logged, so one
  server does not leave the list unsaved, and it answers false if a process is still running, which stops an
  update from being installed. After an update that could not be applied, `ResumeServers` activates every
  server again; they stay stopped.
  When Windows itself asks the app to close (`winget upgrade` or the setup run by hand, which close it
  through the Restart Manager), `App.ExitWhenWindowsAsks` takes the same way out whatever the X is set to
  do: no tray, no unsaved settings held. `WindowsCloseGuard` first refuses the `WM_CLOSE` that follows,
  because it also reaches the hidden window Avalonia wakes its thread with, and without that window
  nothing awaited continues. The servers are told to stop before anything else: Windows kills the app after
  about half a minute, and a server that already has its `stop` still saves and exits on its own.
- **`JavaService`** — detects installed Java versions and, if none is compatible, downloads the
  right Temurin (Adoptium) JRE for the architecture. It picks the installed Java closest to what is
  required (the exact one, else the smallest newer), not the first found, and a bare `java` is looked
  up on the PATH so its version is remembered like any other. Used both when creating and when starting a
  server. Each server asks its own `JavaService`, so the download of a given Java (by major version)
  goes through one process-wide gate: two servers starting together used to share one archive path and
  one `.partial` folder and delete what the other was writing. It runs `java -version` and `which`
  through `ProcessRunner`, like everything else that runs a short command. `GetRuntime` remembers each
  Java's version, VM and word size against its file, and `AcceptsFlags` whether it takes a set of flags.
- **`MemoryProfile`**, **`JvmArgs`**, **`MemoryBudget`** — the memory a server starts with: the mode in
  effect, the ceiling and the flags for its Java, which extra arguments take the decision away from the
  app, and the ceilings of the servers running or getting ready to (see *Memory: automatic or manual*).
- **`GcLogging`**, **`GcLogLine`**, **`GcLogTail`**, **`MemorySessionTracker`**, **`MemoryHistoryStore`**,
  **`ProcessMemory`** — what the app measures of a running server (see *Measuring a server's memory*).
- **`PerformanceParsers`**, **`PerformanceProbe`**, **`PerformanceMonitor`**, **`PerformanceAdvice`**,
  **`PerformancePicks`** — how a running server is coping and what to do about it (see *Performance: the
  card, the band and the solutions*).
- **`MinecraftVersionService`** — reads Mojang's version manifest, resolves the `server.jar`
  download URL and the required Java version, and downloads files.
- **State of each tunnel**: `PlayitApiService` keeps the agent that reported it and whether it is switched
  off; pending ones are read apart, and no second tunnel is created while one with the same name and
  protocol is pending. The tunnels table tags each
  tunnel with the agent whose key read it, and `RecentRenames` keeps an accepted name while replies lag.
- **Whose tunnel it is**: the server's panel follows the agent that owns its Java tunnel (the app's or the
  installed one) and says when that one is stopped or the tunnel is disabled (`PlayitStatus`).
- **Switching a tunnel**: `/tunnels/enable` (the app's key is allowed). A tunnel switched off stays
  allocated and without a reason; the list's `active: false` is the signal used, since the run data lags.
- **Playit's messages**: only `/v1/agents/rundata` carries `notices`; Tunnels reads it every five minutes
  and follows a `resolve_link` only to an https page of `playit.gg`.
- **Playit's notices**: the run data's `account_status` becomes the amber lines of the account card
  (`PlayitAccountStatus`; an unknown value says nothing), and the list's `expire_notice` the warning on a
  tunnel's row (`PlayitStatus.ExpiryText`).
- **What the account's list adds**: `/tunnels/list` (both agent keys may read it) gives the port limits, each
  agent's name and why a tunnel is not served. It also decides which tunnels exist and their address, because
  the run data lags behind; if it cannot be read, the run data is used alone. `PlayitPremium` reads the public
  `/shop/prices` (no key). The open table is re-read every few seconds. Public addresses cannot be changed:
  Playit refuses the agent keys on `/domains/assign`.
- **`PlayitApiService`** / **`PlayitPartnerService`** / **`PlayitManager`** — talk to Playit.gg.
  `PlayitPartnerService` runs the third-party **setup-code** flow (`create_agent`) to mint a
  **per-user self-managed agent secret key** from a code the user pastes. The partner **Api-Key is
  never in the app** (it's public + open-source): the call goes through a small proxy (a Cloudflare
  Worker, see `playit-proxy/`) that injects the key server-side. The Worker only accepts the
  create-agent POST shape the desktop app sends (every field checked, and the request to Playit is
  rebuilt from those fields, never the caller's bytes), rejects browser-origin traffic, and
  rate-limits per IP **before reading the body**: without the limiter binding it refuses to work
  rather than run unlimited. It sees the one-time setup code and the key that comes back, and keeps
  neither: no storage, no request data in its logs, and Workers Logs off in `wrangler.toml`
  (`PlayitProxyWorkerTests` checks both); the trade-off is argued in `playit-proxy/README.md` and
  listed in `SECURITY.md`. Its tests (`playit-proxy/worker.test.mjs`) run inside the .NET suite.
  The variant_id/version are public and baked in. `PlayitApiService` then uses the returned
  per-user key (as `agent-key`, set app-wide via `PlayitKeys.SetAgentKey`) to list/create/delete tunnels —
  falling back to a legacy `playit.toml` secret
  or pasted write key otherwise. `PlayitManager` queries/starts/stops the background Windows/systemd
  service and, when there is none, notices a Playit the user started by hand (it never starts or stops
  that one). `PlayitConnection` is the shared connect/disconnect flow used by the tunnel buttons and
  the Tunnels section; whoever calls it hands over the question (`IDialogService.AskPlayitAccountAsync`,
  which shows the setup-code dialog), so it opens no window itself.
  The API client is in pieces: `PlayitApiService` has one method per thing asked of Playit,
  `PlayitReplies` reads the answers, `PlayitTransport` sends a request with a key however it has to be
  presented, `PlayitKeys` holds the keys this machine has, and `PlayitTunnelCache` is the tunnel list
  everyone shares for a few seconds.
- **`PortService`** — checks which TCP ports are in use, finds a free one, and (via P/Invoke) finds
  the PID listening on a port so a stuck server can be freed (on Windows in the IPv4 table and then the
  IPv6 one, since a server on `[::]` is only in the second).
- **`ServerPropertiesService`**, **`PlayersService`**, **`WhitelistService`** — read/write the
  server's files (`server.properties`, `ops.json`, `banned-players.json`, `whitelist.json`). A new server's
  `server.properties` is written with `white-list=false`: Minecraft 26.3 changed its own default to `true`,
  which locked every new server behind an empty list. The Players tab switches it with `whitelist on/off`
  while running and in the file while stopped, never touching `whitelist.json`, and adding a name turns it on.
  A true/false key is read with `ServerPropertiesService.ParseBool`/`GetBool`, the way the server reads
  it (only `true` is true: `online-mode=yes` is an offline server).
  `PlayersService` also gives and takes OP and bans while the server is stopped. It edits the JSON in place, so
  fields the app does not know survive, and a file it cannot read is an error and is left alone. The date of a
  ban is Minecraft's (`+0000`) or Pumpkin's (`+00:00`): Pumpkin discards the whole list over one it cannot read.
  `ReadBans` gives each ban's reason and date; the reason Minecraft writes when nobody gives one counts as none.
  A ban does not take OP away, in Minecraft either: `PlayerAdmin` takes it afterwards when the
  question's checkbox says so: on a running server with the command after the ban's; on a stopped one, only if
  the ban could be written. The last answer is kept in `AppSettings.BanTakesOpAway`, for every
  server.
- **`PlayerUuids`** — which UUID a name stands for, since the lists are kept by it: the one the server or the
  history already has (the only way for a Bedrock player), then Mojang, or the offline one when `online-mode`
  is off. An offline UUID does not count on a server that checks accounts.
- **`PlayerNames`** — what a Minecraft Java name looks like (`IsValid`, and `Pattern` for picking one out
  of a line). One rule for the five places that used to keep a regex of their own; it is also what stops
  a name from carrying a line break into a console command or becoming part of a path.
- **`ServerDiskUsageService`** — what a server's folder takes, and which part is the world (`level-name`
  and its Bukkit siblings), the backups, the mods or plugins and the logs. One walk per top-level folder,
  off the UI thread, by file length (readable while the server holds the files), without following links
  or junctions. `ServerDiskViewModel` measures when the server is selected, when it stops, when a backup
  or restore ends and on request, never on the stats tick, and never for a server nobody has looked at.
- **`CommandCatalog`**, **`CommandUsage`**, **`CommandCompleter`**, **`CommandHelpProbe`** — the console's
  completion. The catalog starts from `Resources/vanilla-commands.txt` (what a 26.2 server prints for
  `help`) and is replaced by the server's own answer, asked the first time something is typed in a run;
  a command's branches (`help time`) are asked when first needed. Game rules alone show why the server is
  the source: 26.x renamed `keepInventory` to `keep_inventory`. `CommandUsage` reads Brigadier's usage
  notation (`<value>`, `(a|b)`, `[optional]`), and the completer offers the literal words of the usage
  plus values for the placeholders it recognises by name (players and selectors, game modes, a rule's
  true/false); anything else (items, positions) suggests nothing and leaves the usage hint to say what goes
  there. The probe follows the speed probe's pattern: it writes `help` and then an unknown command as an
  end marker, keeps back only lines shaped like help until that marker's reply (or a timeout), and lets
  everything else (joins, chat) through. Bukkit's `/name: description` lines are read for the name and
  description. `ServerConsoleViewModel.Completion` holds the list, the selection and the greyed rest;
  `MainWindow.Completion` routes Tab, the arrows and Escape to it on the tunnel phase, before focus
  navigation takes Tab.
- **`ChatEntry`**, **`ServerChatViewModel`** — the Chat tab. It opens no second way into the server: what is said
  comes from the same console lines, read by `ChatEntry` with the console's own detectors, and an answer is a `say`
  typed into the console. The answer is drawn when the server repeats it (`[Server] …`), which proves that it was
  said; the native types may not repeat it (Pumpkin did not until 0.3.0), so for them it is drawn after three
  seconds of silence. What was said before the app opened comes from `PlayerHistoryStore.RecentChat`, which joins every
  player's events with the owner's own messages (`said/server.jsonl`, same limits, deleted with everyone's history).
  The two halves meet at the second the view model was built, so nothing is in both. The list is laid out whole, not
  virtualized: rows differ in height and a virtualizing list guesses the ones it has not measured, which sent whoever was
  reading further up back to the end. That is why it keeps so few (`MaxPast`, `MaxRows`).
  Each row is a small view model of `ChatRows.cs`. The owner's messages show the server's icon, or the logo of its type
  when it has none (`ChatHost.Picture`), and a player's face opens the profile of the Players tab.
- **`ByteSize`** — one way to write a size on disk (powers of 1024; line speeds stay decimal, like the
  Mb/s beside them).
- **`MinecraftIds`** — turns `minecraft:deepslate_diamond_ore` into "Deepslate diamond ore", for when the
  game's own name is not at hand (no connection, a version that cannot be read). A block from a mod
  keeps its namespace, because "Source gem" on its own is a mystery.
- **`GameFiles`**, **`GameCatalog`** — what Minecraft's things look like and are called. A server only knows
  them by their id, and the pictures are not the app's to ship, so they come from the game: the jar the official
  launcher already has or, failing that, Mojang's, downloaded once per version with its hash checked
  (`TrustedHosts.MojangGame` and `MojangAssets`). What is kept is a zip with the textures, models, advancements
  and English names in `cache\game\`; the other languages are a file each among the game's assets. `GameCatalog`
  follows an item's model to its picture as the game does (from 1.21.4, through the file that says which model
  it has), and reads a mod's out of its jar in the server's
  `mods` folder, opening and closing it each time: held open, Windows would not let the mod be updated.
  Without any of it the profile is the same, without pictures.
- **`PlayerEventParser`**, **`PlayerHistoryStore`**, **`PlayerLogImporter`**, **`PlayerStatsReader`** — the
  player history. One parser turns a log line into something a player did, built from the console's own
  detectors (`NameBefore`, `ChatOf`, `DeathMessageDetector`), and serves both the live console and the
  import, so the two cannot disagree. It never reads the login line, which is the one carrying the IP, so the
  history cannot keep one — `AnIpAddressNeverReachesTheDisk` checks the bytes on disk. A server keeps at
  most 2,000 players (`PlayerHistoryStore.DefaultMaxPlayers`, trimmed once a tenth over): those not on the
  server who played least go first, so a swarm of bots cannot grow it without end or push out the regulars. The importer reads each log a
  line at a time instead of loading it whole, skips a file whose name only looks like a log's (it used to
  stop the import and mark it done), and ends a damaged archive where it breaks, keeping what came before. A Bedrock player's
  name carries the server's Floodgate prefix, which is a dot unless the owner changed `username-prefix`:
  **`FloodgateConfig`** reads it from Floodgate's own config (`plugins/floodgate/` for the plugin,
  `config/floodgate/` for the mod) once per start, and the view model hands it to every detector, so a
  server set to `*` sees `*Steve` join, talk and die like anybody else (it used to accept the dot alone,
  and those players were in neither the list nor the history). Only prefixes made of
  `PlayerNames.PrefixCharacters` are accepted — no space, separator, quote, `@` or bracket — and the
  store, which keeps names from every server, checks the shape itself (`IsStorable`) and writes the one
  character Windows refuses in a file name, `*`, as `%2a` (`FileKey`). The store lives in
  `%APPDATA%\McServerLauncher\players\<serverId>\`, outside the server folder so it neither travels with the
  world nor fills its backups: `index.json` with one summary per player, and `events/<name>.jsonl` appended
  to and compacted in one go when it passes the limit by a quarter (`PlayerEventLog`, under the store's lock). Limits are `PlayerHistorySettings`
  (clamped, since settings.json is editable); old events, long-gone players and the history of removed
  servers are pruned at start-up. The store is opened only when something needs it, never by building a
  view model and not even by asking how much it takes on disk (`SizeOf` reads the folder without opening
  anything), so tests cannot write into the user's app data. **A server's history is cleared from that
  server's own configuration**, not from the app's settings: the history belongs to a server, and "forget
  all of it" from a screen with no server on it was a blunt instrument for what people actually want.
  The importer runs once per server, dates each line from its file (a `.log.gz` by its name, `latest.log`
  from its last write minus the midnights it crosses), skips `latest.log` while the server runs, and only
  closes the sessions its own files left open. Statistics are read from `<world>/stats/` or, from 26.1,
  `<world>/players/stats/`, when a profile opens — off the UI thread, because the reader now walks every
  block a player has ever broken. `minecraft:mined` is exact; `minecraft:used` is the closest thing to
  "blocks placed", since Minecraft counts using an item rather than placing it, and it is shown as it is
  with a line saying so rather than filtered against a hand-kept list of block ids that would go stale
  every release. Damage is counted in tenths of a health point, so hearts are the number over twenty.
- **`PlayerDataFiles`**, **`PlayerStateReader`**, **`PlayerAdvancements`**, **`PlayerRanking`**,
  **`PlayerVisits`** — the rest of a profile. The first knows where a world keeps each kind of file, before and
  from 26.1. The state (level, health, hunger, mode and place) is from the last time the world was saved, some
  minutes behind for somebody who is playing, so it is shown with its date. The ranking reads everybody's
  statistics, up to 500 players; past that no place is given. `PlayerVisits` puts the single events of the
  history back together into visits and makes nothing up: a visit nobody saw end finishes at the last thing
  known of it, and the days before the oldest event kept are drawn as unknown, not as empty.
- **`ServerCreationService`** — writes the initial files of a new server: `eula.txt` (only once the user has
  ticked *I accept the Minecraft EULA* beside the Create button, which stays shut until then; the app used to
  accept it on their behalf),
  `run.bat`/`user_jvm_args.txt` and a minimal `server.properties` with the chosen port. (The jar
  download is done by `MinecraftVersionService`/`ModLoaderService`/`PaperService` and the port is
  picked by `PortService`, all orchestrated by `NewServerView`.) The seed typed there, if any, is
  written as `level-seed`, escaped as a Java properties value — a backslash doubled, anything outside ASCII
  as `\uXXXX` — and is asked for **only at creation**: converting the type or changing the version keeps
  the world, so there is no seed left to choose.
- **`WorldSeed`**, **`NbtReader`**, **`SeedMapLink`** — the seed shown on the World page of a server's settings.
  `level-seed` is not it: it is read once, at generation, and empty means random. The world keeps the real
  one, and has kept it in three places — `data/minecraft/world_gen_settings.dat` → `data.seed` from 26.1
  (a real 26.2 world had none in `level.dat`), `level.dat` → `Data.WorldGenSettings.seed` from 1.16, and
  `Data.RandomSeed` before. `NbtReader` reads that one long from the gzipped NBT and never throws: a
  damaged or half-written save answers "not found", with lengths and nesting bounded. Because Minecraft
  has moved it once, the server's own answer to `seed` is remembered in `ServerConfig.LastKnownSeed` as a
  fallback. `SeedMapLink` opens Chunkbase on the version that covers the server's, from a table copied
  from the site; a version newer than the table, or a snapshot, gets no `platform` and the site picks its
  newest.
- **`ServerTypeCatalog`** — one row per server type: display name, family (plugins/mods/neither), badge colour and
  its `CrossplayLevel`. The picker, the badges, the mod store, the content folder and the crossplay rules all
  read from it, so adding a type is a row rather than six `switch` statements found by hand.
  The level is three-valued rather than a yes/no, because "Geyser publishes a build" and "your friend on a phone
  can play" are different claims: `Full` for Paper, Purpur and Fabric, `Partial` for NeoForge — it connects and
  authenticates, and then any mod the client is required to have shuts Bedrock out — and `None` for Vanilla and
  Forge. `CrossplayService.CaveatKey` turns the level into the note the new-server panel and the
  Crossplay page of a server's settings show.
- **A native server (Pumpkin)** — the one type that is not a jar run by Java, flagged `Native` in the
  catalogue (and `Experimental`, which is the badge in the picker and the warning before creating one).
  Everything that is about Java asks `ServerTypeCatalog.IsNative` first; nothing switches on the type.
  - **`PumpkinService`** finds the latest *stable* release on GitHub, picks the file for this system (the
    plain build, never `-v3`, which needs AVX2) and downloads it through `VerifiedJarDownload` against the
    release's own `checksums.sha256`. A release without that file, or without a line for the file wanted, is
    refused. The tag carries the Minecraft version (`0.2.2+26.3-26.60` is Java 26.3), so none is picked.
  - **`PumpkinConfig`** reads the handful of values the app needs from `pumpkin.toml` and writes the first one
    of a new server (port, MOTD, seed, telemetry off). It is not a TOML library and never rewrites an
    existing file. `ServerPropertiesService.Read` answers from it, under the `server.properties` key names,
    for a folder that has a `pumpkin.toml` and no `server.properties` — which is what gives a Pumpkin server
    a port in the dozen places that ask for one. `Update` refuses to write in such a folder.
    Its second port, the one Pumpkin binds for Bedrock (`[networking.bedrock.nethernet] address`, UDP and
    TCP), has no `server.properties` name: `BedrockPortIn` answers it. The question "which port does this
    server bind for Bedrock?" lives in `CrossplayService.BoundBedrockPort` (Geyser's for a Java server,
    Pumpkin's for the native one) and feeds only what tells ports apart — `PortsHeldBy`, which new Geyser
    servers and new native servers choose around, `BedrockPortOwners`, and the settings page's "who has this
    port". It is deliberately **not** `EffectiveBedrockPort`, which is also the "is Geyser set up?" test that
    the wake listener, the firewall notice and the Bedrock card of the settings answer to. A new native
    server is written with a port picked by `PickNativeBedrockPort` (free for TCP and UDP and not held by
    another server), and `StartPreflight.BedrockPortIsFree` refuses a start whose port is held, by another
    server's configuration or by anything bound right now, whether or not the start is an auto-restart.
    The tunnels screen, the delete-server cleanup and the firewall notice do not know a native server's
    Bedrock port yet.
  - **`PumpkinConsole`** rewrites each console line once, in `ServerProcessManager`, into the shape every
    detector already reads: `14:16:23  INFO Alex joined the game` becomes `[14:16:23 INFO]: Alex joined the
    game`, and `<chat> Bob: hi` becomes `<Bob> hi`. `ConsoleLineClassifier` and `PlayerEventParser` are
    untouched. The server is ready at `Started server; took` (there is no `Done (`). Only Pumpkin's default
    log format is recognised: with thread names or module paths switched on a name is no longer the first
    thing in the message, so `ServerProcessManager.PlayerTrackingReliable` is false for that run, the console
    says so, and the idle shutdown does not count it as running.
  - **`PlayerFiles`** says where the player lists are: the root for a Java server, `data/` for Pumpkin, same
    file names and format.
  - `ServerSettingsPages.IsOffered` leaves out the pages that are only about Java or `server.properties`
    (Game, World, Type and version, Performance, Crossplay); Network and Advanced show a `NativeConfigCard`
    that opens `pumpkin.toml` in place of the settings that live there.
  - The lines in `PumpkinConsoleTests` were captured from a real Pumpkin. `PumpkinRealServerTests` starts and
    stops one through `ServerProcessManager` when `MCSL_PUMPKIN_EXE` points at an executable, and creates one
    from the network with `MCSL_PUMPKIN_DOWNLOAD=1`: run them when a new Pumpkin release comes out.
- **Horizon (experimental)** — a Minecraft server written in Rust. It is `Native` in the catalogue, but unlike
  Pumpkin it writes the vanilla console format, so nothing is normalised.
  - **`HorizonReleases`** reads the project's list of releases, signed with Ed25519 (checked with BouncyCastle): it
    refuses a list not signed with the pinned key, or older than one this computer already accepted, and picks the
    newest Nightly with an archive for this system. Downloads come only from `TrustedHosts.Horizon`.
  - **`HorizonInstall`** downloads that archive, checks the size and SHA-256 the list gives, and unpacks it into one
    folder per build in the app's data, shared by servers. A failure leaves no folder.
  - **`HorizonSetup`** prepares the game files with the build's own `horizon-prepare` (the official launcher's copy
    of the game or, where it has none, what `HorizonGameFiles` downloads from Mojang; the server jar and Java) and sets up a new folder with its `init`. A server keeps the build it
    was created with until it is updated. A folder that already holds a Horizon server is recognised by the `engine.resources` key of its
    `server.toml`; `ServerProvisioningService` prepares the newest build and writes only that key (and the port if it
    was changed).
  - **`HorizonUpdate`** moves a server to another build and back. A server points at its build twice
    (`ModLoaderVersion` starts the program, `engine.resources` in `server.toml` names its game files) and both move
    together or neither: the new program must read the settings file, or the file is put back. The build left is
    kept in `PreviousModLoaderVersion`; one that no server uses or can go back to is deleted. The card on the
    loader page downloads and prepares first, then copies the world (`before-update`), then switches.
  - **`HorizonConfig`** is `server.toml`, the real configuration, under `server.properties` names: Horizon rewrites
    `server.properties` from it on every start, so the app never writes that file. It reads three layers (the last
    `server.properties`, the `[properties]` table, the keys `server.toml` names) and saves with Horizon's own
    `config set`, all values in one call, which Horizon checks and writes all or none of. `ServerPropertiesService`
    sends a Horizon server's `Update` there, so the settings pages and the whitelist switch work unchanged. It waits for
    that program, up to 15 seconds a call: code on the UI thread uses `UpdateAsync`, which runs it in the background, one
    write at a time per folder; a start waits for it (`WaitForWritesAsync`). `config set` knows none of the anticheat's or
    the chat filter's settings (the Protection page): the app changes only their lines, has Horizon read the
    file back with `config`, and puts the old file back if Horizon does not accept it. `HorizonLogs` reads the end of their two records.
  - Two processes: `horizon-server` supervises and `horizon-client` plays. **`ChildProcess`** finds the second, so
    the CPU and RAM cards count both.
  - **`HorizonConsole`** is the closed list of notices Horizon writes on standard error; they are shown as ordinary
    output and anything else stays an error.
  - It answers `tick query` as vanilla does, so the Performance card measures it. `PerformanceAdvice` offers no
    settings change for it: its advice is about Java.
- **`ServerJarInstaller`** — the one place that knows how each type is obtained. The new-server panel and the
  Type and version page of a server's settings both call it; the chain used to be written out inline in both, and a type present in one and
  missing from the other silently produced a Vanilla server.
- **`Mrpack`** / **`MrpackInstaller`** — Modrinth's modpack format (`.mrpack`). `Mrpack` reads the index and
  refuses the whole pack for a path that leaves the server folder, a download from a host outside
  `TrustedHosts.ModpackFiles` or a loader the app cannot install (Quilt among them). `MrpackInstaller` downloads and
  unpacks into a staging folder and checks every SHA-512 before anything is moved in, so a failed download changes
  nothing; the move itself needs the server stopped. It never writes `eula.txt`, the operator, whitelist and ban
  lists, the launch files or `libraries/`, takes only gameplay keys from a pack's `server.properties`, and leaves
  out client-only mods, asking both the jar and Modrinth, since real packs mark many of them as needed on the server. `ServerJarInstaller.InstallAsync` takes the exact loader version a pack pins.
  `MrpackInstaller.PreviewAsync` reads only the pack's zip, so the new-server panel can say what a pack lacks, whether
  it brings a world and how many of its bundled mods Modrinth does not know, before anything is created. It also
  leaves out the "Missing Mods Checker" mod, which would open a window and halt a server. `MissingList` reads
  that mod's list of files the pack cannot ship (mods only; the `where` field is normalised to `mods`).
- **`ModpackCatalog`** / **`ModpackPickerView`** / **`ServerProvisioningService.CreateFromPackAsync`** — the *from a modpack* path of the
  new-server panel. The catalogue searches Modrinth for modpacks with a server side, lists the versions that carry a
  `.mrpack` and downloads one (checked against Modrinth's hash); `ModpackPickerView` is the search, the version list
  and the "open a file" button, shared by the new-server panel and the Mods tab, which pass a `PackTarget` to
  filter by loader and game version; what is installed is what the file declares, not
  what Modrinth files it under. `CreateFromPackAsync` stages the pack first, so a mod that cannot be fetched stops
  things before a loader is installed, then installs the pinned loader and commits.
- **`SinglePlayerWorldReader`** / **`WorldPickerView`** / **`ServerProvisioningService.CreateFromWorldAsync`** — the *from one of your
  worlds* path of the new-server panel; see *A server from a single-player world* below. `SinglePlayerWorldReader` finds the
  worlds and says what each one is (`SinglePlayerWorld`), `WorldFiles` gives the files of one the same way for a folder and
  for a zip, and `NbtDocument` reads and writes the few NBT values this needs, leaving the bytes of everything else as they
  were.
- **`MissingFilesAssistant`** / **`PendingFiles`** — the files a pack cannot ship (listed in its
  `config/missing_mods_checker.json`, mods only: a server never loads its resource packs). The app opens one
  CurseForge page at a time (https on `curseforge.com`, nothing else); the person downloads in their browser; the
  assistant moves a file out of the Downloads folder only when its name is exactly one the pack asked for, it has
  stopped growing and a jar or zip really is a zip. Nothing the pack supplies is ever run. What is left is kept in
  `.pending-pack-files.json` in the server folder, and the Mods tab shows a band to resume it.
- **`PackIntoServer`** / **`ModpackInstallView`** — adds a pack to a server that already exists, from the
  "Modpacks" switch over the store in the Mods tab (Fabric, Forge and NeoForge only). Only packs for the server's
  loader and game version are offered (`PackTarget`), and a `.mrpack` of another kind is refused. `PrepareAsync`
  stages the pack and reports what it would change: a mod of the server's under the same name or the same mod id
  (two versions of one mod stop a server), configuration files it would overwrite, and a world it carries, which is
  never copied. If anything changes the person confirms first; `Apply` moves the replaced files to
  `.before-modpack/<date>/` instead of deleting them, and the server must be off.
- **`ModLoaderService`** / **`PaperService`** / **`PurpurService`** — install a mod loader (Fabric/Forge/NeoForge) or a
  Paper/Purpur build. Purpur publishes only an MD5 for its builds, not a SHA-256; HTTPS authenticates the source and
  the hash is there to catch a corrupted download, which is documented in the service itself. Also
  installs a loader onto an existing server, keeping the world. Known limitation: Fabric's meta endpoint publishes no
  checksums, so its server jar can't be hash-verified like the other sources (Mojang SHA-1, Paper
  SHA-256…); instead the downloaded jar is structurally validated (its `install.properties` must
  match the requested game/loader versions) and discarded on mismatch. Forge's trust assumption:
  its maven publishes a `.sha1` next to each artifact but **from the same server** (no independent
  signatures exist in the Forge ecosystem), so the mandatory hash check protects against
  corruption, not a compromised server; since the installer is *executed*, it is additionally
  validated structurally (it must carry `install_profile.json` or an installer manifest) before
  `java -jar` ever sees it. NeoForge is the same shape with a better hash: its maven publishes a
  `.sha256` beside each artifact, so that is what is checked. The trust assumption is unchanged —
  same server as the jar — and a missing hash still means no install, because what follows is
  `java -jar`. Which build belongs to which Minecraft version is decided by `NeoForgeVersions`,
  separately from the download: NeoForge has no promotions feed, so the mapping is derived from the
  build number and is unit-tested on its own.
- **`ModrinthService`** — searches Modrinth and downloads mods/plugins (filtered by the server's type
  and version), and drives the "check for mod updates" flow.
- **`ModDependencyService`** — walks a version's *required* dependencies, transitively, and says which are
  missing. Two facts about Modrinth's data shape it: dependencies carry **no version range** (a dependency
  either pins one version id or names a project), which is why "that project is already installed" is a
  complete answer rather than an approximation; and `embedded` means the dependency is already inside the jar,
  so installing it again produces the loader's *duplicate mod* failure. The walk itself (`WalkAsync`) takes its
  lookup as a delegate, so what it decides is tested against a table rather than against Modrinth on the day
  the test runs.
- **`ContentManifest` / `ContentDependencyCheck`** — read what each jar declares about itself (what it provides
  and what it needs) and report what is missing. Three formats: `fabric.mod.json`, Bukkit's `plugin.yml` and
  Forge/NeoForge's `mods.toml` (one reader each: `FabricManifestReader`, `PluginManifestReader`,
  `ModsTomlReader`), with no YAML or TOML library — only lists of names are needed, and anything not
  understood counts as "declares nothing". **A universal jar is read in its server's
  format**: ViaVersion carries both `plugin.yml` and `fabric.mod.json`, so Paper and Purpur read the first,
  Fabric the second and Forge/NeoForge `mods.toml`, falling back to whatever else the jar has.
  **Jars inside jars count**: both loaders let a mod carry others
  (`META-INF/jars/`, `META-INF/jarjar/`), and `fabric-api` is forty-odd modules shipped that way, so what a
  nested jar provides is added to the outer one — followed a few levels down — while what it requires is not,
  since a gap inside a bundle is the loader's to report. The Mods tab's own dependency reader goes through the
  same code rather than a second copy of it; there used to be two, and only one had learnt this.
  **No network, deliberately**: this is the check that runs when Start
  is pressed, and the Modrinth calls that would answer the same question swallow their errors and return empty,
  so offline they would report nothing missing on the one screen where being wrong stops the server coming up.
  **A library found by name is opened before it is installed.** A jar asks for a mod id and the store is
  asked for the page of that name, which anybody can take: `ModDependencyInstaller` writes the file aside
  and installs it only if it provides that id, and downloads nothing a rejected file asks for. This
  catches a page that only shares the name, not a file that claims the id on purpose.
  A test forbids those two files from mentioning `HttpClient` or `ModrinthService`.
- **`NotificationCatalog` / `NotificationPalette`** — which level and which icon each kind of notification
  gets, and what the default colours are. The same split as `ServerTypeCatalog` and `ServerTypeBrushes`: the
  UI-free data here, the Avalonia brushes in `NotificationBrushes`. The colours the user can change live in
  `NotificationSettings`, which is serialized to `settings.json`. The defaults were once more saturated;
  `NotificationPalette.ModerniseColours` moves a stored colour that still equals an old default to the new
  one when `settings.json` and `servers.json` are loaded, and leaves any other value alone.
- **`ConsoleLineClassifier` / `ConsoleColors`** — what each console line is about and what colour it is drawn
  in. The source outranks the text: the app's own messages are tagged where they are raised, because their text
  is localized — the `[Launcher]`, `[Error]` and `[Players]` prefixes live *inside* the resx values — so a
  classifier keyed on them would work in Spanish and quietly stop working in German. `stderr` arrives tagged
  from `ServerProcessManager`, which used to merge it with standard output in one handler, and is red except
  for the JVM's own `WARNING:` lines, whose format Java fixes. Only `stdout` is read: vanilla's bracket (level
  in the **second** one, not the first) and Paper's. **A line with no log prefix belongs to the entry above
  it** — Fabric's list of mods, the lines under a multi-line warning, the message of an exception — so it
  takes that entry's level rather than being judged alone; the view model passes the previous stdout line's
  kind in. Stack frames are recognised by their shape (`at x.y(File:1)`, `Caused by:`, `... 12 more`), never
  by indentation: the loader indents its mod list with tabs, and a tab used to paint every mod red.
  **Chat is every shape a message takes** (`ChatOf`), not only `<name>`: `[Not Secure] <name>` (unsigned chat),
  `[Server]`/`[Rcon]`/`[@]` (`say` from the console, RCON or a command block), and a player's `/say` and `/me`
  (`[Alice] …`, `* Alice …`). Those last two count only when that player is connected — the view model hands
  in a copy of who is — because on Paper every plugin logs as `[PluginName] …`, and a plugin name is a valid
  player name.
  **Nothing a player types is taken for an event.** Every detector that reads one — a join or a leave, the
  `Saved the game` a live backup waits for, the answer to `seed`, a player's UUID — matches the *whole*
  message from `MessageBody`, the text after the **first** `]: `, which is where the server's own prefix
  ends; everything after it can be typed. Searching the line for the sentence was not enough: chat such as
  `<Bob> x: Bob left the game` or `<Bob> x]: Saved the game` carries a prefix-shaped piece of its own, and
  was taken off the player list (and the idle timer then stopped a server with people on it) or cut a
  backup short. **From Minecraft 26.3 the server's prefix has a second part**: every system message — a
  join, a leave, a death, an advancement, the answer to a console command such as `save-all` or `seed` — is
  logged as `System chat: Alice joined the game` (`MinecraftServer.sendSystemMessage`; up to 26.2 it was the
  bare text). `MessageBody` removes it, once and only from the very start of the message, so every detector
  reads the same text on every version; `DeathMessageDetector` goes through it too instead of cutting the
  line itself. Left in, no name was found in front of ` joined the game`, the player list stayed empty on
  every 26.3 server and the idle timer stopped it with people playing. Chat is logged by another method and
  always starts with its sender, so `<Bob> System chat: Alice joined the game` is still Bob talking
  (`SystemChatPrefixTests`). On top of that, `ServerViewModel` reacts to nothing in a line classified as chat except
  recording it in the history, and only listens for Paper's path refusal before the server is running.
  `ConsoleSpoofingTests` holds each of those lines down.
- **`BlueMapConsent`** and `JavaServerArguments.ImpliedJvmFlags` — the two start-up warnings the app
  answers itself, because they are its to answer. From Java 22 it adds `--enable-native-access=ALL-UNNAMED`
  to the command line it builds: JNA-based mods trigger a warning that says a future Java will *block* the
  call, and an unrecognised option would stop an older JVM from starting, hence the version gate.
  `--sun-misc-unsafe-memory-access` is deliberately not added — its accepted values are changing release by
  release. It also always passes `ConsoleEncodingFlags` (`stdout.encoding` and friends set to UTF-8, for the
  Forge installer too) and writes the server's input as UTF-8: on Windows Java would otherwise use the system
  code page, and Russian or Chinese text arrived broken. `NoWindowFlags` passes `java.awt.headless=true`:
  a mod that opens a window of its own (a "missing mods" notice, say) left the server waiting for an answer
  the app could not see; now it fails, and the console says why. And when BlueMap prints that its download has not been accepted, the app **asks** — it is consent
  to fetch Mojang's client files — and on a yes flips that one value in `core.conf` and sends
  `bluemap reload`. The other warnings a modded start prints (refmaps, mixins aimed at absent mods, a Windows
  registry value, Distant Horizons recommending ZGC for client FPS) are not the app's to change.
- **`ServerDetectionService`** / **`ExistingServer`** — tell what a folder holds and take it over.
  `Detect(folder)` returns a `ServerDetection` without touching anything: the type, the Minecraft and
  loader versions, what to launch (a jar, or the Forge/NeoForge args file), the port from
  `server.properties`, the memory from `user_jvm_args.txt` or the start scripts (skipping comments —
  Forge's file is mostly an example `-Xmx4G` nobody chose), whether there is a world, and the root
  jars for picking one by hand. The new-server panel's *add one I already have* shows it, locks
  what was found and asks only for the rest; this replaced the separate *Add* button, whose dialog
  asked for a jar name by hand and skipped the tunnel, crossplay and start options. `ExistingServer`
  builds the config from the detection and the form (the detection wins) and never writes to the
  folder, except `server-port` when the user changed it and `eula.txt` when the folder had not accepted
  the EULA and the user ticks the box the panel shows for it. `DetectAndFill` is a thin layer over
  `Detect` that fills in servers saved before the type and version were recorded, at startup; it
  fills nothing in a config that already names its version. Purpur is checked before Paper — it used
  to match nothing, even for servers this app created.
- **`ServerIconService`** — generates a server's `server-icon.png`: takes any user image, crops it to
  a centered square and scales it to 64×64 with SkiaSharp. (`ServerViewModel.LoadIcon` is what reads
  it back for the Minecraft-style view.)
- **`WorldBackupService`** — creates and restores zip backups of a server's world folder
  (`<server>/backups/`) — with the Nether and the End a Bukkit server keeps beside it — pruning old
  ones past the retention. It decides when and what; `WorldLayout` knows where the world is,
  `WorldZipWriter` writes the zip, `WorldRestorer` puts one back and `BackupStateFile` remembers what
  the last one was a copy of.
- **`BackupCoordinator`** — the order in which backups, restores and the JVM starting and stopping
  touch the world; see *World backups* below. Talks to its server through `IBackupHost`, so the
  protocol is tested without Avalonia (`BackupCoordinatorTests`).
- **`LiveWorldBackup`** / **`SaveConfirmation`** / **`BackupSchedule`** — backing up a world the
  server is still playing on: pausing saves, recognising the flush, and deciding when it is due
- **`CrashReportService`** — reads `crash-reports/*.txt` to pull out the `Description:` line and show
  a human-readable reason for a crash. (The unexpected-exit detection is `ServerProcessManager`'s
  `UnexpectedExit` event; the auto-restart logic lives in `ServerViewModel`.)
- **`ConsoleLogService`** — mirrors every console line to `%APPDATA%\McServerLauncher\logs\` so the
  history survives restarts (14-day retention, checked each time the day changes and not only at
  start-up, since the app can live in the tray for weeks; and a 50 MB ceiling per day, past which one
  line says so and nothing more is written until the next — `ConsoleLogLimitsTests`). A folder that cannot
  be opened is retried once a minute, not on every line, and a line that arrives after `Dispose` does not
  reopen the file.
- **`ProcessStatsService`** — samples CPU/RAM of the running `java` process for the live stats and the
  `Sparkline` mini-charts.
- **`ToastService`** — shows the app's own pop-up notifications — always-on-top Avalonia windows in
  the bottom-right corner, shown only when the app isn't in focus; they do not depend on OS notification
  support. A card has an icon in a ring, what happened as a coloured heading, the server's name in small print
  beside the time, and a bar along the bottom that empties as the toast runs out. **`ToastLifetime`** is its
  clock, with no window in it: how long it stays (longer for errors), the pause while the pointer is on the
  card, and the fade at each end. A test checks it without a UI. One card is different, `ShowCountdown`: it has a
  button, follows somebody else's clock, stays until it is told to go and is shown on a silenced system too.
- **`SystemNotificationState`** — whether Windows wants to be shown a pop-up now, asked by `ToastService`
  before each one, since the system cannot hold back the app's own windows. It reads the notifications switch
  (`ToastEnabled` in the registry), `SHQueryUserNotificationState` (full screen, presentation, locked) and the
  notification mode of the Windows Runtime, the only one of the three that reports Do not disturb. An answer
  that cannot be had silences nothing; the test button in Settings shows its samples regardless.
- **`NotificationPreferences`** — decides which notifications are shown, combining the global
  settings (master switch + per-kind: join, leave, death/kill, crash, auto-restart-gave-up) with an
  optional per-server override (`ServerConfig.UseCustomNotifications`). Per-server overrides are
  cloned field-by-field from the global defaults so later changes don't share mutable state.
  `DeathMessageDetector` spots death/kill lines in the console for the deaths notification, requiring
  a valid player-name subject followed immediately by a known vanilla death phrase to reduce chat or
  plugin false positives.
- **`SecretProtector`** — encrypts secrets at rest (DPAPI on Windows, AES-GCM + `.secret.key` on
  Linux/macOS), used for the Playit per-user agent secret key (and the legacy write key). If encryption ever fails, the key is **not**
  persisted (plaintext never lands on disk): it keeps working for the session, the failure goes to
  the daily log, and the user is warned once. The AES key file is created with owner-only permissions
  and read with a sharing mode that tolerates the process that is creating it, so two parts of the
  app asking for the key at once get the same one.
- **`DownloadVerifier`** — the shared checksum verifier for downloads (Mojang SHA-1, Adoptium/Paper
  SHA-256, Modrinth SHA-512/SHA-1), deleting the file on mismatch. `VerifyAsync` **refuses a file
  with no hash to compare**; the one way around it is the explicit `VerifyIfProvidedAsync`, used only
  by `VerifiedJarDownload` for server jars, where a source may not publish a checksum.
- **Network limits (`AppHttp`, `AtomicDownload`)** — everything that comes off the network is bounded
  before it is believed. `AppHttp.ReadCappedAsync` reads API and text responses up to a cap (8 MiB
  for APIs, 64 KiB for the small files that hold a checksum or a signature), and `AtomicDownload`
  stops a package at its limit (1 GiB by default; 500 MiB for the installer, 400 MiB for a JRE, 400 MiB
  for a server jar, 300 MiB for a loader installer) and deletes the `.part`. Every read, API or
  download, also has a **deadline for silence** (`AppHttp.ReadIdleTimeout`, 30 s without a byte,
  restarted by every read that returns data, so a slow link is never cut): `HttpClient.Timeout` stops
  counting once the headers arrive, so before this a connection that went quiet halfway left the update
  box on "Downloading" for good and held the news check's lock. API calls are not made with
  `GetStringAsync`, `ReadAsStringAsync` or `ReadFromJsonAsync`, which buffer whatever comes (a test
  enforces it): use `AppHttp.GetStringCappedAsync`, `ReadCappedStringAsync` or `ReadJsonCappedAsync`.
  Every link that arrives inside an API response
  must be `https` on the publisher's own host (`AppHttp.RequireAllowedUrl`), so a hostile response
  can't point the app at another server. The update and the JRE always did; mods (Modrinth), Paper,
  Purpur and vanilla jars, Geyser's artifacts and the store's images now do too, with the lists in one
  file, `TrustedHosts`. The check is made on the address asked for and again on the one that answered
  after redirects (`RequireAllowedFinalUrl`), since a redirect is how a trusted host hands the request
  to another. Paper and vanilla jars are refused when their API gives no checksum (Purpur only
  publishes an MD5 and may omit it, so there it stays optional). The clients drop pooled connections
  after ten minutes, so a long session notices when a host moves.
- **Version names from an API (`RemoteVersion`)** — a loader or game version that arrives from a download
  server is checked before it becomes part of a path or a URL; anything but a version name is refused.
- **Reading a jar's metadata (`ZipEntryReader`)** — entries are read with a size limit counted on the bytes
  that actually come out, not on what the zip's header claims; nested jars share one total budget.
- **File names from an API (`AtomicDownload.PathIn`)** — the only way a remote name becomes a path: it
  keeps the last segment, so it can't leave the folder, and refuses what Windows would not store as
  written (`NUL.jar`, `COM1.jar`, `x.jar:stream`, a trailing dot or space, a name over 200 characters).
  What goes in the mods folder is asked for with `PathIn(folder, name, ".jar")`, so a `.bat` offered
  as a mod is an error rather than a file in the folder. `BrowserLauncher` likewise opens only the
  parsed `https`/`http` address and refuses one with a user name in it.
- **`JavaCommandLine`** — Java is started with an argument **list**, never a string, so a file name
  with a quote or a space in it can't change how many arguments there are. The *Extra JVM arguments*
  box is cut by the same rules the operating system uses (`Split`), and the line shown in the console
  is produced by `Display` so that what is shown is what would be read back.
- **System libraries** — the few Win32 functions the app calls (`PortService`, `SingleInstance`,
  `SystemMemory`) carry `DefaultDllImportSearchPaths(System32)`, so a library planted next to the
  executable or in the working directory is never the one loaded.
- **`Changelog`** — the per-version "what's new" notes listed in the What's new section (see the flow below).
- **`UpdateService`** / **`SelfUpdater`** — `UpdateService` asks GitHub for a newer release and picks
  the asset for *this* platform and architecture (the Windows installer, the Linux AppImage, the
  macOS `.dmg`); `SelfUpdater` is what applies it. It reads the release **list**, not
  `/releases/latest`, because GitHub leaves pre-releases out of the latter and a beta published that
  way would be invisible to the app. Betas are only offered with **Settings → General → Receive beta
  versions** on (`AppSettings.ReceiveBetas`, off by default); with it off, somebody already on a beta
  keeps it until the next stable, which outranks it. Switching it re-checks at once, and a check that
  finds nothing newer takes back an offer already in the banner. Verification against the release's `SHA256SUMS.txt` asset is
  **mandatory**: if the checksum is missing or unreadable, the in-place update is refused and the
  release page opens instead. So is the **signature** (`UpdateSignature`): the checksum comes from
  the same release as the package and only proves the download is whole, while the `<package>.sig2`
  asset is checked against public keys built into the app and made with a private key that does not
  live on GitHub. See [Signed updates](signing.md).
- **`ServerAccessCatalog` / `ServerAccessRules`** — who may do what on a *shared* server, with no network
  and no screen yet (phase 1 of [shared access](shared-access.md)). `ServerGrant` (in `Models/`) is
  what is stored for a person: a role plus the permissions added or removed for them. What they can
  really do is computed by `Effective`, never stored. The catalog is the one table of permissions
  (stable wire ids, a risk level, each role's template) and `Check` answers whether one person may
  change another's access, returning the reason (`GrantDenial`). Mods and free commands are in no
  role but the owner's, because both end in code on the host PC. The cloud will have to reach the same
  answers in its own code, which is why `ServerAccessTests` reads as a specification.

### Supporting services

- **`ConnectionProbe`**, **`LineProbe`** and **`JavaAddress`** — the measurements behind the
  connection test: the Minecraft status ping, the TCP round trip and the timed download and upload,
  and the SRV lookup over DNS over HTTPS. See *Connection test* below. `MinecraftWire` writes the
  packets, for the ping and for wake-on-demand alike.
- **`AppSettingsService`** / **`ServerStorageService`** — the two owners of the app's JSON:
  `settings.json` and `servers.json`. Both go through `AtomicJsonFile` and both report what happened
  on load, so a corrupt file is surfaced at startup instead of showing an empty server list. Both
  take an optional data folder, and `MainViewModel` takes one too and hands it to both: without it a
  test that goes near either file reads and rewrites the real one belonging to whoever ran it.
- **`AppPreferences`** — hands the saved settings to the static holders that code without a view model
  reads, at start-up and when the Settings screen changes one.
- **`AtomicDownload`** / **`AtomicTextFile`** — the same guarantee for the other two kinds of write.
  A download lands in `<dest>.part` and is verified there, so an interrupted one can never replace a
  working file with half of one; a config file the app owns is written only when it actually changed,
  and never half-written.
- **`ErrorMessages`** / **`UserFacingException`** — what a failure says on screen. A
  `UserFacingException` carries a sentence from the .resx files and is shown as it is; any other
  exception becomes a sentence of the app's own (a file in use, no permission, a full disk, no
  connection, an HTTP code, or "something failed unexpectedly"), and the exception itself goes to the
  day's log. `ErrorMessagesTests` fails if code puts `ex.Message` in front of the user again.
- **`SingleInstance`** — one running copy per user, with a second launch bringing the first one to
  the front. A correctness guard, not a nicety: two copies each start their own server processes and
  wake listeners, and two JVMs on one world folder is how worlds get corrupted. A lock file answers
  "is anyone else running?" (the OS releases it even on a hard kill, unlike a PID file) and a named
  pipe carries the "come to the front" nudge.
- **`DiscordPresenceService`** — Discord's Rich Presence over its local IPC (`DiscordIpc`: a named pipe
  on Windows, a Unix socket elsewhere, Flatpak and Snap included), with no package. `DiscordPresenceController` hands
  it a `DiscordActivity` every 5 seconds, which keeps under Discord's rate limit and finds a Discord opened
  later. `DiscordActivity.For` is the only place that decides what leaves the machine: it has no parameter
  for the address or for player names. No Discord is a normal state, never an error.
  The card's two buttons (website and repository, from `AppLinks`) are in the app's language, like the
  rest of it: Discord cannot show each viewer their own.
- **`LoginStartupService`** — opens the app at sign-in: the per-user `Run` key on Windows, an XDG
  autostart entry on Linux, a LaunchAgent on macOS, each launching this copy with `--login`. Whether it
  is on is read back from the system every time, never stored, because the user can switch it off from
  outside (Task Manager marks the entry under `StartupApproved` instead of deleting it; GNOME writes
  `Hidden=true`). A launch repairs the entry only when the copy it opens is gone (a moved AppImage), so a
  second copy opened once does not take it over. A `--login` launch with *start hidden* set gets its
  window built and switched on (`MainWindow.ActivateHidden`) but not shown: the lifetime only shows a
  `MainWindow` it has at start, so the window is handed over a moment later and appears from the tray.
  That launch also switches the lifetime to `OnMainWindowClose`: with the main window never shown, the
  first notification to close would otherwise count as the last window and end the app.
  Servers marked `StartWithApp` start in `MainViewModel.Activate`, one after another, after their wake
  listeners are up.
  The installer deletes the `Run` value on uninstall.
- **`ServerNameRule`** / **`BukkitPathRule`** — a server's folder name, checked before it becomes a
  server that will not start: what Windows forbids outright (illegal characters, reserved device
  names, a trailing dot or space) and, separately, the two characters Paper and Purpur refuse to run
  from — including when they are in a folder *above* the server's own, which is not ours to rename.
- **`LoaderPaths`** — where each loader leaves the files that have to be found again (the version
  directory and the args file Forge/NeoForge are launched through). In one place because the
  installer, the launcher and the detector all need it, and a loader missing from one of them
  installs perfectly and then cannot be started.
- **`VerifiedJarDownload`** — announce the size, download atomically, verify, say it is done. Shared
  by Paper and Purpur, which differ only in the hash algorithm they publish.
- **`FileHashCache`** — a file's SHA-1, remembered while the file is unchanged (the key is path +
  size + write time). The Mods tab hashes every jar twice per click otherwise, once for the update
  check and once to see what is already installed.
- **`ContentMigrationService`** — what happens to installed content when a server changes family:
  the old `mods/` or `plugins/` folder is moved aside rather than left to be loaded by something
  that cannot read it.
- **`MultiVersionService`** — ViaVersion *and* ViaBackwards, which are not interchangeable: the first
  admits clients newer than the server, the second older ones, and installing only one looks like the
  feature is broken for half the people who try it. Plugin servers only, and deliberately independent
  of crossplay.
- **`DesktopShortcutService`** — the "Add to desktop" button. Three different things by platform (a
  `.lnk`, a `.desktop` entry that has to be executable and GNOME-trusted, a symlink to the bundle),
  all pointing at whatever this copy is really running from rather than a guessed install path.
- **`WindowBehavior`** — what minimize and close do, as chosen in Settings. App-wide state applied
  without a restart, the same shape as `NotificationPreferences.Global` and `ConsolePreferences`.
- **`BrowserLauncher`** — the one way a link is opened. Only absolute http(s) URLs get through,
  because in the store the URL comes from a mod author rather than from us.
- **`AppLinks`** — the places the app points people at (the repository, the releases, a new issue, the
  licence, the website, the Playit tunnels page, Mojang's EULA), in one list. The repository address
  used to appear only inside request headers and the update check, so the About screen had nowhere to
  take it from.
- **`MarkdownParser`** / **`MarkdownBody`** — a deliberately partial Markdown reader for the long
  descriptions Modrinth returns, and the behavior that turns its blocks into controls. The parser
  is a line reader with one method per kind of block; the order in which `BlockReader.Read` tries
  them is what decides how a line is read, and `MarkdownParserTests` pins it. `MarkdownBody` parses
  off the UI thread and builds `BlocksPerTurn` blocks at a time, so a long description never freezes
  the window; a link whose text does not name its site gets the site (punycode) after it in grey.
- **`MinecraftRange`** — whether a Minecraft version satisfies the range a mod declares.

## Important flows

### Starting a server

```mermaid
%%{init: {"flowchart": {"wrappingWidth": 500, "nodeSpacing": 24, "rankSpacing": 26}}}%%
flowchart TD
    go(["Start · Restart · a knock on a sleeping server · an auto-restart<br/>Does nothing while a backup is being restored or a start is already under way"])
    free["Let go of the wake listener (it holds the server's port)"]

    subgraph prep["Preparing… · Start and Restore are unavailable"]
        s1["1 · Port — busy? offer to free it"]
        s2["2 · Path — folder names Paper and Purpur refuse"]
        s3["3 · Geyser — repair a config an old version wrote"]
        s4["4 · Dependencies — mods missing something, offline"]
        s5["5 · Java — find or install a compatible runtime"]
        s6["6 · Backup and launch — BackupCoordinator holds the world"]
    end

    up(["Running · the console streams back in batches"])

    go --> free --> s1 --> s2 --> s3 --> s4 --> s5 --> s6 --> up
```

`ServerViewModel.Start` → `StartInternalAsync`, which refuses while a backup is being restored and
otherwise lets go of the wake-on-demand listener first (it holds the server's port), then:

1. **Port** — refresh port/info; if the port is busy, offer to free it (`PortService` +
   `TryFreePortAsync`). An auto-restart does not ask: it gives up and says so in the console. When the
   holder is the launcher itself (another server waiting for players there), nothing is offered.
2. **Path** — `TryFixRejectedPathAsync`: Paper and Purpur refuse to start from a folder whose path
   has a character they cannot handle (`BukkitPathRule`), and the app offers to rename the folder
   rather than let it fail.
3. **Geyser** — with crossplay on, `CrossplayService.RepairConfig` corrects a Geyser config written by
   an older version of the app.
4. **Dependencies** — `CheckContentDependenciesAsync`: mods or plugins missing something they need are
   reported before the server starts, not as a crash afterwards. The jars are read on the thread pool.
5. **Java** — `EnsureCompatibleJavaAsync` (uses `JavaService` to read the required Java from the jar
   and install it if needed).
6. **Memory, backup and launch** — off the UI thread, `PlanMemory` asks the Java what it is and
   decides the memory flags, setting the ceiling aside in `MemoryBudget` in the same step (see
   *Memory: automatic or manual* below), then `BackupCoordinator.StartAsync` takes the world (waiting
   for any copy still reading it), makes the start backup when backups are on and the world is not the
   last backup's, and calls `ServerProcessManager.Start` **while still holding it**, so no copy slips
   in between. A backup that fails is said in the console and the server starts anyway. The command
   line is the memory flags, the flags the app adds itself (`ImpliedJvmFlags`), the server's
   `ExtraJvmArgs` and the jar (or a modern Forge/NeoForge args file); the extra arguments come after
   the app's, so the user's own values win. Every server also starts with `-Djava.awt.headless=true`
   (`JavaServerArguments.NoWindowFlags`) unless the extra arguments already set it, so a mod that wants
   a window fails with a message instead of waiting for an answer nobody can see. A start still getting ready when the app begins closing
   does not launch at all.

All of it can take minutes with a big world to back up, and the state is still Stopped meanwhile, so
`IsPreparing` is on from the first step to the last: the list and the header say *Preparing…* in
amber, Start and Restore are unavailable, and a second
start (another knock while waking on demand, an auto-restart) does nothing (`StartPreparationTests`).
If any step stops the start, the wake-on-demand listener is put back up and the memory set aside is
given back (`finally`). Console output
streams back through the `OutputReceived` event into `ConsoleLines`, **in batches**: lines from the
process's threads are queued and one dispatcher job takes all that arrived before it ran, appending them
with a single `AddRange` (a loading modpack prints thousands, and one job per line made the window
stutter). The app's own lines are written on the UI thread and appear at once (`ConsoleBatchingTests`).

The chart above shows the decisions; the sequence diagram below shows what each layer sends to the next.

**Sequence diagram: starting a server.** What each layer sends and receives, step by step. [Interactive version](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.html#flow-start-server), with the line of code behind every step.

[![Starting a server](../diagrams/img/start-server.en.svg)](../diagrams/img/start-server.en.svg)

### Memory: automatic or manual
Each server has a `MemoryMode`. **Automatic** (the default) lets the app size the heap; **Manual** passes
`-Xms{MinRamGb}G -Xmx{MaxRamGb}G` exactly as the app always did. The decision is
`MemoryProfile.Plan`, a pure function, gathered by `ServerResourcesViewModel.PlanMemory` before each start.

- **Why.** A fixed `-Xms`/`-Xmx` commits whatever the heap ever reached and keeps it: measured with bots
  on 26.2, an empty server sat on 3.5-4.7 GB. With a small initial heap, G1's periodic collection and low
  free-heap margins, the same servers came back to 0.9-1.1 GB with the same tick time.
- **The flags**, each only from the Java where it is final, because a JVM refuses to start over an
  option it does not know:

  | Java | Automatic adds |
  |---|---|
  | unknown, 8-11, OpenJ9 | `-Xms128M -Xmx{C}M` |
  | 12-24 | + `-XX:G1PeriodicGCInterval=15000 -XX:MinHeapFreeRatio=10 -XX:MaxHeapFreeRatio=30` |
  | 25+ | + `-XX:+UseCompactObjectHeaders` |

  `JavaService.GetRuntime` reads the version, the VM (OpenJ9 gets only the heap size) and whether it is
  32-bit (capped at 1 GB, said in the console). `JavaService.AcceptsFlags` runs `java <flags> -version`
  once per Java and set of flags; if it refuses, compact headers go first, then the G1 options, and the
  console says so.
- **The ceiling** (`C`) is a limit, not a reservation: only what is used is committed. It is generous on
  purpose (at 768 MB the test server ran out of memory, at 1 GB its tick suffered): 4 GB for up to 30 mods
  (Vanilla, Paper and Purpur count as none), 6 GB up to 100, 8 GB beyond. A server moved over by the update
  keeps its old `MaxRamGb` when that is larger.
- **The budget.** `MemoryBudget` holds the ceilings of the servers running or getting ready to; together they may use half
  the machine (`SystemMemory.TotalMb`), or all but 2 GB with *This PC is only for servers* in Settings
  (`MemoryPreferences.DedicatedMachine`). A server that does not fit gets what is left, never less than a
  floor (1.5 GB, 2.5 GB with mods), and is never refused. Manual servers reserve their `MaxRamGb`.
  Looking at what is left and taking it are one step, `MemoryBudget.PlanAndReserve`: apart, two servers
  started close together saw the same free memory and were both given all of it. A start that ends
  without a process gives its part back (`MemoryReservationTests`).
- **Migration.** `MemoryMode` is nullable: null is a server saved before the choice existed. It runs
  Automatic and shows a one-line band in its header (`ShowMemoryNotice`) with *Got it* and *Back to manual
  (min–max GB)*; Automatic never writes `MinRamGb`/`MaxRamGb`, so the way back is just the mode. A native
  server (Horizon, Pumpkin) has no Java heap and never shows it.
- **The user's arguments outrank the mode.** `JvmArgs.SetsMemory` finds extra arguments that size the heap,
  pick a collector other than G1 or tune how memory is returned (`-Xmx`, `-XX:+UseZGC`, Aikar's
  `-XX:+AlwaysPreTouch`…); such a server runs Manual whatever it says, and the Performance page says why.
  `-XX:+UseG1GC` alone does not count. `run.bat` and `user_jvm_args.txt` keep the Manual numbers for
  launching outside the app.
- **The ceiling learns.** The estimate is only where a server starts. `MemoryLearner` (pure) reads the
  server's last runs from its memory history and works out the next ceiling: a run counts when it lasted 20
  minutes, had a player on and its live heap stayed under 85 % of its ceiling (one that reached 85 % was held
  back by the ceiling, so it shows the ceiling and not the need, and counts as pressure); the next ceiling is
  1.6 × the p95 of the peak live heap of the last ten that count, rounded up to 512 MB and never below the
  floor. It goes **down** only with at least three counting runs and by at most 1 GB per start; it goes
  **up** at once: ×1.5 after running out of memory, 1 GB or ×1.25 (the larger) after any other pressure,
  including the restart after a crash (the next start waits for the history of the run that just ended to be
  written). Only Automatic runs are learned from, and the budget still has the last word. A one-off raise from
  the Performance page goes on top.
- **Pressure.** `MemoryPressure` (pure, with the time given by the caller) says a server is short of memory
  from the GC log, after 3 minutes of grace: over 75 % of the ceiling alive after every collection for 2
  minutes (at least three), the collector pausing the server for over 10 % of the last 2 minutes, a full
  collection nobody asked for (held for 5 minutes), or running out of memory. A forced `System.gc()` counts
  for nothing. It feeds the Performance card and the band, which says how much memory the server will have
  after a restart (the same plan the start will use), and the run is saved as `Pressured`, which the learner
  reads.
- **The memory agent.** Under 15 % of the PC's memory free, an Automatic server can be asked to give memory
  back sooner. `agent/` holds a dependency-free Java 8 agent (one class, about 10 KB) that the app embeds as
  `Resources/agent/mcsl-agent.jar` and copies into the server's hidden memory folder
  (`MemoryAgent.Install`, which checks its SHA-256) and loads with the relative flag
  `-javaagent:.mcserverlauncher-memory/mcsl-agent.jar=.mcserverlauncher-memory`. **The app decides, the agent
  only carries out:** every 10 s `MemoryAgentPolicy` (pure) compares the machine's free memory with 15 % and
  25 % and writes `control` (at most 1 KB of `key=value`; only `MinHeapFreeRatio`, `MaxHeapFreeRatio` and
  `G1PeriodicGCInterval`, each validated, and a maximum below the minimum drops both). A server with nobody on
  tightens under 15 % free (5/15 % margins, a periodic collection every 5 s); one with players waits until
  10 %; everything goes back to 10/30 % and 15 s above 25 %. The agent reads `control` every 5 s, applies it
  with `HotSpotDiagnosticMXBean.setVMOption` (by reflection, through the exported interface, so it also loads
  where that module is missing) and writes `status.json` (heap held and in use, what was alive after the last
  collections, the options in effect, the last error) by writing a temporary file and renaming it; the RAM
  card prefers that report to the GC log when it is recent. It opens no socket, never calls `System.gc()`,
  and `premain` catches every `Throwable`, because one escaping would stop the server from starting.
  **It can be turned off three ways:** a Manual server (or one whose own arguments size the memory) never
  gets it, nor does a Java that is not HotSpot or is older than 12; the setting *Adjust memory live* in
  Settings; and `MCSL_NO_AGENT=1` in the environment. If the JVM cannot load it (the three messages it prints
  are matched at the start of the line, which a player's chat never is) and the server dies within a minute,
  the pair of that Java and this agent is written to `%APPDATA%\McServerLauncher\memory-agent-failures.json`,
  the console says so, and the server starts again without it, now and at every later start.
- **Building the agent.** `python agent/build.py` (or `agent/build.ps1`, `agent/build.sh`) compiles with
  `--release 8` and writes the jar with a small deterministic zip (stored, fixed dates and permissions,
  entries in a fixed order): the JDK's own `jar` writes a `Created-By` line with its version, so two JDKs gave
  two jars. The class file itself is byte-identical on JDK 21 and 25. The jar and its SHA-256 are committed,
  `.github/workflows/agent.yml` rebuilds it and fails if the bytes differ, and a test compares the copy
  embedded in the app with `agent/mcsl-agent.jar.sha256`; so neither `publish.ps1` nor the release workflows
  need a JDK.

### Measuring a server's memory
A process seen from outside says how much memory it holds, not how much it needs: between collections the
heap is full of garbage. Only the collector knows what survived, so the app asks the JVM for a GC log and
reads it as the run goes. Nothing here changes how a server starts; it is the evidence the later phases
size the ceiling with.

- **The log.** `GcLogging.FlagsFor` adds `-Xlog:gc:file=.mcserverlauncher-memory/gc.log:uptime,level,tags:
  filecount=2,filesize=8M` for a HotSpot from Java 11, in Automatic and Manual alike, unless the extra
  arguments already configure `-Xlog`. The path is relative to the server's folder (`-Xlog` splits its parts
  on colons, so a drive letter would break it), the folder is made first and the last run's files cleared,
  and if it cannot be made the flag is simply not given: a log that cannot be opened stops the JVM from
  starting. The hidden folder is outside the world, so backups never read it.
- **Reading it.** `GcLogLine` is a pure parser for the pauses of G1, Serial and Parallel and ZGC's major
  collections. Only young, mixed, full and major collections say what is alive; Remark and Cleanup only cost
  time, and a `System.gc()` is recorded but never counted as need. `GcLogTail` follows the file as the JVM
  writes it: a line half written waits, a rotation or a shorter file starts again at the top, and one call
  reads 256 KB at most, off the UI thread.
- **The figure.** The RAM card shows the process's private memory (`ProcessMemory`: private bytes on
  Windows, the private pages of `smaps_rollup` on Linux, the working set elsewhere and for ZGC, whose heap
  private bytes do not count), not Task Manager's working set. Under it, *Java: X of Y* is what is in use
  after the latest collection and what Java holds from the system.
- **The history.** `MemorySessionTracker` is pure and takes its times as arguments. It starts when the
  process does, so start-up peaks count, and keeps the peak and the p95 of what stayed alive (a histogram in
  1 MB steps, not a list), the most committed and the most private memory, time in collection, full and
  forced collections, evacuation failures, players, distances, mods, the ceiling and how the run ended. When
  the server stops, `MemoryHistoryStore` keeps the latest 30 runs of each server in
  `%APPDATA%\McServerLauncher\memory\<id>\history.json`, pruned with the servers like the content
  ledger. A run with no collections and no out-of-memory is not kept.

### Performance: the card, the band and the solutions
The fifth status card says how the server is coping; a one-line band appears under the header only while
something is wrong for a while; *See solutions* in the band opens a page that replaces the tabs.

- **Reading the console.** `PerformanceParsers` reads the server's own `Can't keep up!` warning and the
  answers of `spark tps`, vanilla's `tick query` and Paper's `tps`. Everything is anchored on the start of
  the message (`ConsoleLineClassifier.MessageBody`), so a player typing the same words in chat counts for
  nothing. The formats were fixed from real output (Fabric with spark 1.10, Paper 26.2) and three things in
  it are traps: spark's `[⚡]` tag arrives as `?` or as scrambled bytes on Windows, Paper colours its console
  with ANSI escapes inside the line, and decimals follow the machine's locale (`20,0`). Vanilla prints the
  later lines of `tick query` with no log prefix at all, and spark prints TPS with one *or* two decimals.
- **Asking.** `PerformanceProbe.Candidates` picks the commands that can work for the server, best first:
  spark (installed, or bundled in Paper and Purpur from 1.21), `tick query` (1.20.3 and later), Paper's
  `tps`. Every 30 s (one tick in 15 of the 2 s stats timer, counted before the tray throttle) the view model
  types the command, and for five seconds `OnServerLine` offers every line to the probe *first*: the lines
  that are the answer are swallowed, so they reach neither the console, nor the log on disk, nor the player
  history. An unknown command, or three asks with no answer, moves on to the next; something the owner types
  disarms the probe so they see what they asked for. The answers go to the console sender, so operators in
  the game do not see them (checked with an operator connected to Paper).
- **Judging.** `PerformanceMonitor` is pure and takes the time as an argument. It only reports problems that
  last: nothing is judged in the 2 minutes after `Done` (the server is asked from the first seconds and the
  card shows the figure in grey, and silences in that time do not count against the command), nor while a backup runs (`BackupCoordinator.CopyingChanged`)
  and 30 s after. TPS under 18 or MSPT over 50 is Saturated, under 19.5 or over 40 Tight, after two bad
  readings from spark and three from the others; three `Can't keep up!` in 5 minutes is Saturated, one or two
  Tight, and a delay over a minute is a clock jump (the PC waking up) and is ignored; CPU at 90 % for 2
  minutes is Saturated and 75 % for 3 Tight; running out of memory is Saturated at once. Memory is judged
  from the GC log by `MemoryPressure` (see *Memory: automatic or manual*), never from the working set, and
  alone is only Tight.
- **The card and the band.** `ServerResourcesViewModel.Performance.cs` feeds the monitor with the same sample that
  feeds the CPU and RAM cards (sampling twice would break the CPU figure). The card shows TPS when they can
  be measured and a word (Good, Tight, Overloaded) otherwise; the band is one 26 px line with an ellipsis, in
  amber or red, closable until the next start.
- **The solutions page.** `PerformanceSolutionsViewModel` replaces the server's tabs (so it also works on
  Vanilla, which has no Mods tab) and offers, each with one button and a note that it applies on restart:
  `PerformanceAdvice` (a pure function) lowers the simulation distance to 6 (4 when saturated) and the view
  distance to 10 (8), never below the simulation distance; more memory only when memory is the cause and the
  machine can spare it (2 GB more, 2 GB of free memory left, at most three quarters of the machine and 32 GB;
  `SystemMemory.AvailableMb` reads `GlobalMemoryStatusEx` or `/proc/meminfo`). On a Manual server the raise
  becomes its maximum; on an Automatic one it is a one-off for the next start, kept in the memory history
  (`NextStartBoostMb`) and never in the server's settings. If `spigot.yml` fixes a distance on Paper,
  `PaperDistanceOverride` says so instead of offering a change that would do nothing. The mods come from
  `Resources/performance-picks.json` (lithium, ferrite-core, modernfix, krypton, scalablelux, canary, chunky
  and spark; nothing that changes how the game plays, and no C2ME), filtered by loader, by what is installed
  and by conflicts, and kept only if Modrinth has a build for the server's loader and version. Installing goes
  through `ServerModsViewModel.InstallModAsync`, like every other install.

### The window: sections, the new-server panel and motion
The main window is a **rail** of five sections — Servers, Tunnels, What's new, Settings, About — sharing one cell
of `MainWindow` and switched by `IsVisible` (`MainViewModel.Section`), so a section keeps its state
(the console its scroll, a half-typed form its text) while another is on screen.

- **Servers** is the list and the selected server's detail. **"+ New"** opens `NewServerView` in the
  detail area instead of a dialog: one click on a card picks where the server comes from (made here, or
  a folder that already holds one, a modpack, or a single-player world) and goes on to a single form in two columns. It raises
  `Completed(NewServerResult)` or `Cancelled`, and `MainViewModel.FinishNewServerAsync` (and `NewServerSetup`) runs the same
  steps after either origin. What it checks before writing anything, and in which order, is
  `NewServerChecks`; the panel reads its controls, shows what comes back and is split by task
  (`NewServerView.Pack.cs`, `NewServerView.Existing.cs`, `NewServerView.World.cs`). A refusal or a question is not a window: it
  comes up in a strip above the buttons (`NoticeStrip` drawing a `NoticeViewModel`, which the panel
  awaits), with the form shut while a question waits. Picking a server while the panel is open shows that server and keeps the
  panel as a draft (`HasNewServerDraft`); a download already started goes on and the server joins the
  list when it ends. The card at the top of a server (`ServerCardView`) is also the preview on
  the **Appearance** page of its settings (`AppearanceSection`), which edits the image, the name and
  the MOTD as two lines styled character by character (`MotdDocument`); `WakeSign` writes the "join
  to start it" line that both the sleeping listener and that preview show. The card's pencil opens
  that page and the detail's **Configure** opens the settings where they were last left: one page
  for what used to be three dialogs.
  - **The MOTD's colours** (`AppearanceSection.Colors.cs`). The format bar reads back what the text
    at the caret has — its colour by name, its formats pressed — and opens, inside the card, the 16
    codes, the recent ones, a two-colour ramp spread letter by letter (`MotdDocument.SetGradient`)
    and, where `MotdDocument.HexWorksOn` says the server shows it (Paper and Purpur from 1.16), a free
    RGB colour written in the long `§x§R§R§G§G§B§B` form; elsewhere the ramp falls back to the
    nearest of the 16. The bar is updated with `Dispatcher.UIThread.Post`, never from inside the text
    box's own events: while a key is handled the box moves its caret before it reports the new text,
    and reading the document then — caret past its end — threw from inside the keystroke and left
    letters lost or doubled.
- **Tunnels** (`TunnelsViewModel`/`TunnelsView`) reads every Playit key the app can find at once —
  the app's agent, an installed agent's `playit.toml`, a saved key — merges what each sees
  (`TunnelInventory`) and offers the fixes it can make. The account is read once shortly after start
  (`PrefetchAsync`, one second after start) so the screen is filled the first time it opens, and again
  each time it is opened. The account card says whether the account is connected and whether an agent
  is actually carrying traffic, and shows each way in on its own line (the app's agent, the installed
  Playit, an old saved key) with its state and its buttons. A Playit opened by hand, with no service (`playitd.exe` or a
  `playit-windows-…exe`), is found through its process, told apart from the app's own agent by its path
  (`PlayitManager.IsHandStartedAgent`), and shown as active with no stop button.
  An installed Playit whose key cannot be read is still an installed one: since agent 1.1.0 its Windows
  service keeps `%ProgramData%\playit_gg` for SYSTEM and Administrators (and on Linux the key belongs to
  the `playit` user), so the card goes by the service and keeps its buttons; only with no service and
  no key does it say there is no Playit. Playit's window (`playit-gui.exe`) is not an agent.
  The tunnels of that Playit come from the service itself (`PlayitInstalledAgent`): on Windows it
  answers any signed-in user on the named pipe `playitd-system`, on Linux the users of the `playit` group on
  `/run/playit/playitd.sock` (its installer adds whoever installs it from 2.x on), in the language
  `PlayitAgentIpc` reads. It is asked whenever the service's own key cannot be read, even with another in
  the user's folder: 0.17 left one there, which stops being the service's once Playit is linked again.
  Only `subscribe` is sent, in the version the service greets with (2 in agents 1.x, 3 in 2.x), because the
  same pipe takes orders to stop it or replace its key. The answer has no name and no protocol for a
  tunnel (`PlayitTunnel.KnowsProtocol`), so `TunnelInventory` takes the protocol from the server that uses
  the port, and with no key to change them with, those rows are read-only and never called a duplicate.
  The app's own key does not fill the gap: `/tunnels/list` counts the ports of the whole account but lists
  only the tunnels of the agent that asks, even when asked for another's by id. So the row says the agent is
  the one installed on this PC, and a dash with a tooltip stands for the name, and for the protocol when the
  port does not settle it.
  Only if the user presses **Show names** does `PlayitInstalledKey` read that key: the app explains it, the
  system asks for administrator permission, and a program of the system (`cmd`'s `type`, or `pkexec cat`)
  reads the file and hands it over a pipe or its output, never through another file. The app checks with
  Playit that the key is the running agent's and keeps it encrypted (`AppSettings.PlayitInstalledSecretKey`).
  It is forgotten with **Forget key**, when Playit refuses it, or when that Playit was linked to another agent.
  It goes after the service's own file and before an old one in the user's folder (`PlayitKeys.InstalledFrom`).
  Playit's service has those names and does not pass them on; if it does some day, this should go.
  `PlayitTunnelCache.WithInstalledAsync` adds them to what the keys read, for the server cards and
  before a tunnel is created. While it is switched off the tunnels it had last are kept, so its servers
  say that their agent is off. When that Playit is there and cannot say (stopped, no connection, over the
  account's agent limit, no permission, opened by hand), the card says which and the list is a `PartialTunnelList`: what it holds is believed, and a tunnel missing from
  it is not reported as missing, so nobody is told to make a second one. `PlayitAccountStatus` makes those
  decisions as a pure function; `TunnelLaneViewModel` only dresses them for the view. Until Playit has
  answered once, the headline says it is checking.
  Above the table, one line says how **Playit's network** is doing; its button swaps the screen for the
  network page (`IsNetworkPage`, a page of the same view with a way back, not a window). Playit has no
  status page, so `PlayitNetworkService` measures it the way ping.playit.gg does, without an account: each
  region's test host (`https://{code}.rt.playit.gg`) answers with the datacenter that served it
  (`{"dc":"madrid-2","dc_id":37}`), and a few timed `HEAD` requests after it give the median ping and the
  jitter. `POST api.playit.gg/info/pops` lists the datacenters that are offline and `/query/region` says
  which region this machine is routed to, which the page marks. `PlayitNetworkCatalog` holds the 22
  regions and which datacenter ids belong to each (the table ping.playit.gg ships) and judges each answer
  as a pure function: a region served from a datacenter of another region is **rerouted** (on 2026-11-14,
  Poland through Stockholm), one that does not answer or that Playit lists offline is **down**, and an id
  the table does not know is never called a reroute. It measures when the screen opens, at most every
  three minutes, and when asked — never in the background.
- **What's new** (`NewsViewModel`/`NewsView`) lists the version waiting to be installed (with the same
  *Update now* as the banner), the notices of the signed file (see *Announcements* below), and the notes
  of every version this build knows
  (`Changelog.All`). On the left, the list (notices first, three until *See more*, then one row per
  version); on the right, the article of the chosen entry. A version's notes are a structured file,
  `Resources/Releases/X.Y.Z.json` (see [Release notes](release-notes.md)), read by
  `ReleaseNotesParser` through `ReleaseNotesCatalog`; `NewsEntries`, pure, turns notes and notices into
  the rows, the filters and what concerns the user's servers. `GifFrames` reads an article's animations. Each picture is a `NewsMediaCard`, laid out by the note's `mediaLayout` (`GalleryPanel`, `SidePanel` or thumbnails), and `NewsLightbox` enlarges one inside the section.
  `NewsBoard` decides, as a pure function, what is listed and what is unread; `NewsState` remembers what
  has been read in its own file, `news-state.json`, and not in the settings. While something is unread
  the rail wears a mark (`Views/NewsBadge`: a number, a dot, a dot that pulses, or nothing — chosen in
  Settings). Opening the section reads it, but the entries keep their own mark until the visit ends or
  *Mark all as read* is pressed, so there is something to look at in a list that has just been opened.
  With **Show announcements** off the section is only the history, and nothing marks the rail.
- **Settings** (`SettingsViewModel`/`SettingsView`) saves as it changes; there is no dialog. Its pages
  are General, Notifications, Announcements (the master switch, the style the rail uses with a live
  sample, where the strip of an urgent notice shows, whether it also notifies, and which kinds are wanted),
  Colours and Players (the player history). A colour is edited with
  `Views/ColorChooser`: a palette picked to read well on the dark surfaces (`Imaging/ColorPalette`),
  the spectrum and hue bar of `Avalonia.Controls.ColorPicker` on request, and a line saying whether
  the colour will be readable — WCAG contrast against the console's background, 4.5 for console text
  and 3 for the notification colours. The `#RRGGBB` box stays, and a half-typed code never reaches
  the setting: a typed colour is used and saved after half a second without typing, or at once when
  the page is left. A setting that cannot be written (a full disk, the file held by another program)
  puts a warning at the top of the page saying why, until a save works.
- **About** (`AboutView`) shows the version, the update check and the links. `UpdateCheck` keeps
  apart the answers a press of *Check for updates* can get — up to date, a newer version, could not
  ask — which used to read the same. "Could not ask" includes GitHub answering with an error status
  (the rate limit sends 403 or 429, an outage 5xx) or with something that is not the release list:
  `UpdateService.CheckAsync` throws for those and returns null only when it asked and there is
  nothing newer. Otherwise a rate limit read as "up to date" and took back an update on offer.

**Motion** lives in one file, `Styles/Motion.axaml`, and a test keeps views from declaring any of
their own. Menus have a single mark that slides to what was picked instead of one per item:
`Controls/SlidingIndicator` places a `Border` and lets a transition move it, and its two subclasses
say where — `TabUnderline` under the picked tab's title, `SelectionMarker` beside or behind the child
of a panel carrying the class `on` (the rail, the Settings pages). `Behaviors/BeaconBehavior` gives
"+ New" its periodic reminder by toggling two classes that start a short style animation, and the halo
of the pulsing mark on What's new (`Border.newspulse`) is there too. In the chat, a message that arrives while somebody is looking slides in from
its side, the players' from the left and the owner's from the right (`Grid.arriving`), while the rest of the
conversation glides up to make room (`StackPanel.flow`): `ServerChatView` moves it down by as much as the list has
scrolled, and a transition takes it back. What was already there when the tab is opened does not move.

> **Keyframes must not depend on the culture.** Avalonia parses `Cue` and `KeySpline` with the system's
> culture: on a Spanish system `Cue="96.4%"` and `KeySpline="0.45,0,0.25,1"` do not parse and the
> animation silently stays on its first frame. Whole-number cues only, no `KeySpline` (draw the curve
> with more keyframes); `MotionTests` checks it.

### Creating a server

`ServerProvisioningService` resolves the version, gets the Java, installs the server and writes its first files.

**Sequence diagram: creating a server.** What each layer sends and receives, step by step. [Interactive version](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.html#flow-create-server), with the line of code behind every step.

[![Creating a server](../diagrams/img/create-server.en.svg)](../diagrams/img/create-server.en.svg)

### A server from a single-player world
The new-server panel lists the worlds in the player's `saves` folder, and takes any other folder or a `.zip`.
By default the server gets **a copy**, and the original is never written to: `WorldFiles` can only open files for
reading, and shares them with whoever else has them open.

`WorldImporter` copies in two steps, as a modpack is installed: `StageAsync` copies to a folder of its own inside the
server's, and `Commit` moves it into place in one go. A world that is open in the game, one that changed while it was
being copied, a file whose checksum is wrong and a zip that is unsafe or claims an unbelievable size are refused, and
the server never had half a world. What a server does not do by itself is done on the copy:

- **The owner's inventory and position** (`WorldOwnerFile`). Up to 1.21.11 the game keeps its owner inside `level.dat`,
  where a server does not look, so the player is moved to `playerdata/<id>.dat`. The bytes are moved, not rewritten.
- **The rules** (`WorldSettings`). Game mode, difficulty and hardcore are written to `server.properties`, which wins over
  the world: without them a Creative and Peaceful world came up in Survival with monsters.
- **The Nether and the End** are left where the player's game has them (`DIM-1`, `DIM1`, or `dimensions/` from 26.1).
  Paper and Purpur move them out by themselves on the first start.
- **The version** (`WorldVersionOrder`). An older one than the world's is refused, because it damages the world and the
  game does not always say so. Release dates alone get the order wrong, so the jar has the last word once downloaded.

**The same world instead of a copy** (`SharedWorld`, `CreateAroundWorldAsync`) is a choice in the form, off by default.
`level-name` gets the folder's whole path, and `ServerConfig.SharedWorldFolder` records that the app did it; both have
to agree, or the server is treated as one with a world of its own. The app makes a backup when the server is created.
Before every start (`StartPreflight.SharedWorldIsReadyAsync`, and `SharedWorld.HandOver` just before the launch) it asks
whether the game has the world open and whether its version is still the server's. Paper, Purpur and the native types
are left out, since they move the dimensions to where the game no longer finds them; so is macOS, where .NET cannot
ask about the lock Minecraft holds on `session.lock`.

**When the player opens that world in the game**, with the server stopped, `SharedWorldWatch` notices it by the lock,
every two seconds, and `LanAnnouncements` listens for the game's *Open to LAN* message, on `224.0.2.60:4445` and only
from this computer. `WakeOnDemandController` then says so to whoever finds the server in their list, and never starts it
over the open world. Once it is open to LAN, `LanRelay` takes the server's port and passes each player on to the game:
the address and the tunnel friends already have keep working. The game has no whitelist or bans of the server's, so the
relay asks for those with the name in the login, and the game itself then checks the account. Bedrock players cannot come
in this way. `SharedWorldTests` and `SharedWorldInGameTests` hold this down.

### Java auto-install
At **create** time, `NewServerView` asks `MinecraftVersionService` for the required Java major
and calls `JavaService.EnsureJavaAsync`. At **start** time, `ServerViewModel` reads the Java version
embedded in `server.jar` (`version.json`) and installs/uses a compatible runtime, saving the path in
`ServerConfig.JavaPath`.

Two gaps in what Adoptium publishes shape the rules (`JavaCompatibilityTests`, `ArmPlatformTests`).
There is **no Java 16**, which is what Minecraft 1.17 and 1.17.1 declare, so 17 counts as compatible
with 16 and is what gets downloaded. And there is **no ARM JRE** for Java 8, 16 or 17 on Windows, nor
for 8 on macOS: on those two systems an ARM machine asks for `aarch64` first and falls back to `x64`,
which Windows 11 emulates and macOS runs through Rosetta; Linux has no such fallback. The Playit
agent follows the same reasoning on Windows ARM and uses the x64 build.

### Playit tunnel
First time the user connects Playit, `MainViewModel.EnsurePlayitAgentAsync` shows the setup-code
dialog (opens `playit.gg/l/setup-third-party` only on a click), exchanges the pasted code via
`PlayitPartnerService.CreateAgentAsync` for a per-user agent secret key, and stores it encrypted. A key
that could not be encrypted, or an account over its agent limit, is said in a strip at the top of the
window (`NoticeStrip`, the one the new-server panel uses too) that stops nothing, not in a dialog.
When creating a server (or via the "Create tunnel" button), `MainViewModel` calls
`PlayitApiService.EnsureMinecraftTunnelAsync` with that key. The public address is detected
periodically by `ServerTunnelViewModel` via `GetTunnelAsync`, matching by local port **and
protocol**: a crossplay server has two tunnels, so every lookup goes through
`PlayitApiService.Match`, the one definition of "the same tunnel". The tunnel list is shared between
servers behind a 25-second cache so that N servers polling do not make N calls; the short burst of
lookups that follows creating a tunnel passes `fresh: true` to skip it, because playit takes a few
seconds to publish an address and otherwise the empty first answer would be served back to the
retries; creating a tunnel starts the same burst on the Java side, which used to wait for the
30-second timer. `/agents/rundata` answers for one agent only, so the list is put together from every key
this machine has (the app's agent and the one the user installed; `FetchFromEveryKeyAsync`): a tunnel on
either is the server's, creating one looks at both first so it does not make a second on the same port, and
an agent that cannot be reached turns the whole answer into "could not ask" instead of "no tunnel". The address box is read-only — it shows what playit assigned, not a preference —
and the line under it is `TunnelAddressState` (`Waiting` / `NoTunnel` / `Ready` / `Failed` / `NoKey` / `InstalledSilent` / `Off`), the
sibling of `BedrockAddressState`: three different situations used to render as one empty box.
With no key at all to ask with, the line is `NoKey` instead of `Failed`: it does not promise a retry that
cannot work. `InstalledSilent` is the partial list above: the installed Playit may have the tunnel, and the
address on record is kept.
When the account answers and the tunnel is not in it, the address is cleared rather than kept
(`TunnelAddressSync`): a crossplay server whose Bedrock port had moved went on showing the address
of the tunnel it had left, which by then led to another server. Only a request that failed keeps the
last address. With Playit off for the server the state is `Off`, not a wait that would never end.

**The owner's own address.** Whoever opened the port on the router writes `ServerConfig.OwnAddress` on the
settings' network page, and from then on it is `ServerTunnelViewModel.PublicAddress`: what the box shows, Copy
copies, `InviteViewModel` sends and the connection test pings. It goes before Playit's whether or not Playit is
on, and it is a field of its own because the tracker above writes over `TunnelAddress`. The signal bars do not
ask for a tunnel then. The app neither finds the address out nor opens the port, and Bedrock keeps Playit's.

A key read from an installed agent's `playit.toml` can read the account but not change
it — rename and delete answer `NotAllowedWithReadOnly` whatever the authentication scheme — so
`PlayitApiService.CanManageTunnelsAsync` finds out without changing anything (it renames an id that
does not exist), and Tunnels sends those changes to playit.gg instead of failing at them.
Compliance
with Playit's third-party rules: the browser only opens on an explicit click, a disclaimer states
the app is not affiliated with Playit, and the user can always reach their Playit account directly.
A self-managed agent forwards traffic only while the agent process runs, so `PlayitAgentRunner`
downloads Playit's official `playitd` binary (once, pinned to the registered version) and runs it as
a hidden child process while the app is open and connected — the user installs nothing. The key goes
in a file passed as `--secret-path`, never on the command line (where other processes and logging tools
can read it); the file is created readable by its owner only (0600 on Unix, from birth rather than
narrowed afterwards) and deleted as soon as the agent says it has read it (it reads it once, at start),
or when it stops, whichever comes first. The agent runs with `--ipc stdio`: it opens no socket or named
pipe, speaks to the app in JSON lines over its own stdin and stdout (`PlayitAgentChannel`, read by
`PlayitAgentIpc`), and stops when its stdin closes, which is how the app stops it and also what happens
if the app dies. Its state on screen is the state it reports, not a guess: an agent whose key Playit
no longer accepts stays up waiting for a new one, and used to be shown as active because its process
was still running. Now a rejected key is shown as such and the agent is stopped; over the account's
agent limit, or unable to reach Playit, it is left to retry on its own and the card says why. What a
running agent reports — its tunnels, Playit's notices, traffic counters — is kept in
`PlayitAgentRunner.Report` and `Traffic` for whatever needs it next, and `AskAsync` sends it any other
request its protocol offers. Since that native binary is the highest-privilege code the app fetches, it is
**verified against a hard-coded SHA-256** (of the exact pinned version) before it ever runs — on
download and when reusing a cached copy — and deleted/failed on mismatch, just like every other
download (`DownloadVerifier`). One agent serves all the user's tunnels. Not available on macOS
(Playit ships no macOS binary); there the user runs Playit themselves. Because the version is pinned,
nothing moves it forward on its own: `.github/workflows/playit-agent-watch.yml` asks GitHub once a day
for Playit's latest stable release and, when it is newer than the pin, opens an issue assigned to the
owner with the release, the digests of the assets the app uses and the steps to update
(`tools/playit-agent/check-release.sh`). It warns when a `playitd-` asset appears next to one the app
uses, which is how 2.0 turned the Windows asset into the CLI. The update itself stays manual.

**Sequence diagram: connecting Playit.** What each layer sends and receives, step by step. [Interactive version](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.html#flow-connect-playit), with the line of code behind every step.

[![Connecting Playit](../diagrams/img/connect-playit.en.svg)](../diagrams/img/connect-playit.en.svg)

**Sequence diagram: creating the tunnel.** What each layer sends and receives, step by step. [Interactive version](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.html#flow-create-tunnel), with the line of code behind every step.

[![Creating the tunnel](../diagrams/img/create-tunnel.en.svg)](../diagrams/img/create-tunnel.en.svg)

### Connection test
The network page of a server's settings (and **Test connection** on the detail's Playit card, which
opens it and runs it) measures each stretch a player's packets cross on its own, through
`ConnectionProbe`, `LineProbe` and `JavaAddress`, and `ConnectionTestViewModel` turns the numbers into a sentence per step and a
verdict:

- **the server alone** — a server-list ping (SLP) to `127.0.0.1`;
- **this machine's internet** — a bare TCP round trip to Cloudflare, then a download and an upload
  timed against `speed.cloudflare.com` (no account, random bytes up);
- **the Java tunnel** — SLP to the public address, its port taken from the `_minecraft._tcp` SRV
  record asked of Cloudflare's DNS over HTTPS, since .NET has no SRV lookup. The address is split as
  `host`, `host:port`, `[v6]:port` or a bare IPv6 address, a port outside 1–65535 is not a port, an
  address with no name skips the lookup, and a string inside the reply cannot be longer than the packet
  that carries it (`MinecraftWire.ReadString`).
  With an address of the owner's own (`OwnAddress`) the step pings that one instead. No answer is a warning,
  not a failure: many routers do not let a computer reach its own public address from inside, with the port
  open. The time of an answer is not graded either, since it never left the house. That address is shown on
  the page but left out of the report that is copied, because it is usually the IP of a home;
- **Bedrock** — with crossplay on, a TCP connect to Geyser's NetherNet signalling on this machine. Not
  through the tunnel: with a tunnel but built-in signaling, Geyser is not set up for it, so the step warns
  instead of passing. With `signaling.mode: nxs` nothing listens
  locally and the step is skipped; with `hybrid` the warning is left out.

Only the ping's echo is timed, as the game does: the status JSON carries the favicon and through a
tunnel it measures transfer, not latency. **Every handshake carries a real protocol number, never
the `-1` status tools send**: measured against a live tunnel, Playit's Minecraft edge reads the
handshake and resets the connection within milliseconds when the protocol is `-1` or the host is an
IP. A server asked with protocol N may report N back as its own, so the report does not show it.
With the server off only the internet is measured; the test says so and offers to start the server
and run again, and never starts it by itself. That offer waits while the server is getting ready
(`IsPreparing`, when its state still reads Stopped), and a start already under way is waited for, not
repeated. A speed test that measured nothing says so rather than blaming lag. The test stops when the
network page goes away and when the server is shut down, and each step goes back to its own name. The
report it copies is in the app's language.

The test only runs when asked, and the speed part moves real data: up to 25 MB down and 10 MB up (each
direction also stops after 6 seconds), with no check for a metered connection. The SRV record is only looked
up for the server's tunnel address, or the owner's own when it is a domain, and is followed as the game itself would follow it.

### In-app update + what's-new
On startup `AppUpdateViewModel.CheckForUpdatesAsync` asks `UpdateService` for the newest release and the
asset for this platform. The **Update** button (`UpdateNowCommand`) downloads it, verifies it against
the release's `SHA256SUMS.txt` **and** the publisher's signature (`UpdateSignature`, see
[Signed updates](signing.md)), stops the servers and hands it to `SelfUpdater`.

**Every platform updates itself; only the mechanism differs.** Windows runs the silent installer,
Linux swaps the AppImage file the app is running from, and macOS mounts the `.dmg` and replaces the
`.app` bundle. What they share is the shape: nothing is touched until a complete, checksum- and
signature-verified package is on disk, and any failure leaves the current install working. Some installs cannot replace
themselves at all — an AppImage moved into `/opt` by root, a bundle in a read-only location, the app
started from `dotnet run` — and `SelfUpdater.Blocker` says so; those, and a release that ships nothing
for this platform, fall back to opening the release page. Any other failure (a download that broke
off, a full disk, an installer that would not start) first puts the banner back, says why through
`ErrorMessages`, and only then opens the page. The periodic check skips its round while an update is
downloading or installing, so it never writes its offer over the banner's progress.

**An update can be cancelled while it downloads.** The banner swaps *Update* for *Cancel* once the
package starts to download (`AppUpdateViewModel.CanCancelUpdate`); the button cancels the token that goes
into `AppUpdateCoordinator.DownloadAndVerifyAsync`, so the transfer stops, the folder is deleted and the
banner comes back as it was, with no dialog and without opening the release page (that is for failures).
Cancel disappears at the point of no return, right before the servers start closing for the swap.

**The package is checked again at the point of use.** It sits in the temporary folder between the
moment it is verified and the moment it runs, and a program already running as this user could swap
it for one that then runs with the rights the installer asks for. So `AppUpdateCoordinator` hands on a
`VerifiedPackage` (the path *and* the SHA-256 the signature covers), and each platform checks once more:

- **Windows** — no script is written next to the installer any more. `SelfUpdater` starts a second
  copy of the app (`--apply-update <pid> <sha256> <installer>`, handled by `UpdateHelper` at the top of
  `Program.Main`, before the single-instance lock). It lives in the install folder, which only an
  administrator can write; it waits for the app to exit, accepts only a file inside one of the app's own
  `mcsl-…` download folders, opens it so nobody can write to, rename or delete it, hashes it through that
  same handle and starts it **without letting go**, so the bytes that were hashed are the bytes that run.
  If anything is off (another file, the user declining the prompt) it starts the app again.
- **Linux** — the copy that is about to replace the AppImage is hashed, not the original.
- **macOS** — not repeated: the script runs as the user and replaces an app the user can already
  replace, so a swapped file gains no privilege. The script runs once the app has exited, so it always
  leaves an app open: an image that does not mount drops the package and reopens the one there was, and a
  copy that fails puts the old bundle back.

**What the Windows installer does with the folder.** The user chooses it and it can hold things that are not the
app's, so it is never cleared (`installer/MC-ServerLauncher.iss`, no `[InstallDelete]`). Each install records in
`HKLM\SOFTWARE\MC Server Launcher\Installer` the files it wrote; the next one, **after copying**, removes only the
recorded ones it no longer ships, and the folders left empty by that. It deletes nothing outside the folder or behind
a link, ignores a record made for another folder, and a cancelled or failed install removes nothing. Installs up to
1.23.4 have no record, so their first update removes nothing. Uninstalling removes it.

After an update, `MainWindow.Opened` calls `MainViewModel.OpenNewsIfUpdated`, which compares the running
version with `AppSettings.LastVersionSeen` and, if the user updated, opens the **What's new** section with
every version they hadn't seen unfolded and tagged *New* (`NewsBoard`, from `Changelog.All`). It does
nothing on a new install, which has no earlier version to compare with, nor with the announcements off.
The notes used to be a window (`WhatsNewDialog`); a card in the section tells whoever updated from that
time that they moved, and points to Settings (`AppSettings.NewsMoveNoticeSeen` remembers the answer).

**Sequence diagram: updating the app.** What each layer sends and receives, step by step. [Interactive version](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.html#flow-update-app), with the line of code behind every step.

[![Updating the app](../diagrams/img/update-app.en.svg)](../diagrams/img/update-app.en.svg)

### Announcements: the signed notices file
The project can tell every installed app that something is going on (an outage of Playit, a security
matter, a tip) through `web/news.json`, signed. The article [Announcements](announcements.md) has the
format and the publishing recipe; this is how the app is put together.

- **`NewsFeedService`** (`Services/`) downloads `news.json` and `news.json.sig` from two hosts in order
  (the website, then GitHub Pages), with a conditional request and a 64 KiB limit. **Nothing is accepted
  before it is checked**: the signature has to verify over the exact bytes with `UpdateSignature.VerifyNews`
  (the keys of the updates, under another header), the file has to parse, and its `seq` cannot be lower
  than the highest ever accepted, and its signed `expires` cannot have passed. Only then are the file and
  the signature replaced in `cache/`, and the ETag is stored last of all. The saved copy is **verified again
  every time it is read**, and so is its expiry (`IsExpired`, from the clock, so a copy that sat on disk
  past its date is stale with no network involved). It never throws: what it returns is a
  `NewsFeedStatus`: *Ok*, *NotModified*, *NoFeed* (every host said not found, which is a project with
  nothing to say), *Failed*, or *Expired* (a correctly signed file past its date, which also refuses a
  *304* for an expired copy), and a failure is never turned into "no notices". An expired copy is kept and
  its notices stay listed, with its own card (`News_FeedExpired*`, not the "could not check" one).
- **`NewsFeedParser`** is pure. An invalid item is skipped on its own; text goes through
  `UntrustedText.Clean` (one line, no control characters, cut to its limit), links must be `https` on five
  hosts, and an incident or a security notice without `until` is dropped, with the rest capped at 30 days
  from `from`. A tip without `until` ends 60 days after `from`.
  `style` and `brand` only change how a notice looks: a value it does not know gives the plain look and
  keeps the notice, so a later app can add one without older ones dropping it.
- **`NewsBoard`** is pure too, and decides everything the screen shows from the notices, the machine
  (`NewsContext`: system, version, whether it uses tunnels, language), the clock and the user's settings:
  which notices are listed and in what order, what is unread (by key `id:status`, so an incident that
  becomes *Resolved* counts again), which one the strip is for (the newest urgent one going on that was not
  closed) and which ones are owed a notification. **`NewsState`** remembers what was read, closed and
  announced, in `news-state.json`.
- **`NewsFeedWatcher`** is the glue that needs the rest of the window. `Start`, called from
  `MainViewModel.Activate` and never from the constructor, looks at the file once and then every 5 minutes with a
  `DispatcherTimer` (and, with a copy older than 2 minutes, when the section is opened or the window comes
  back to the front through `OnWindowActivated`; the timer itself skips a look right after one); with **Show
  announcements** off there is no timer and no request. Who a notice is for is worked out **here and never
  sent**: whether the machine uses tunnels depends on the account in the settings (`PlayitConnection`),
  so it is computed there and handed to the board as a plain value. The strip
  (`ShowNewsBand`, in `MainWindow.axaml`) stays on `MainViewModel`, which owns the section it depends on;
  the watcher owns the notification (`NotifyNewsOnce`): once per notice and
  status, recorded as handled even when no toast comes of it, so one the user chose not to get or that
  the strip already said does not turn up later.
- **Tests** never touch the network or the data folder: `NewsFeedServiceTests` uses a fake handler and an
  injected clock, `NewsFeedWiringTests` runs a real `MainViewModel` over a temporary folder with
  `NewsFeed.Start()` in place of `Activate()`, and the toast and the check "uses tunnels" are seams.

### World backups
`WorldBackupService` zips a server's world into `<server>/backups/` on demand and automatically:
before every start (the main safety net — it also covers Restart and auto-restart after a crash),
after a manual clean stop, before a restore, and at intervals while the server is running.
`ServerBackupsView` lists them and can restore any backup (taking a safety backup first); restoring
still requires the server to be stopped, because it deletes the world folder and unpacks another one
in its place.

Vanilla and the modded loaders keep every dimension inside the world folder. **Paper and Purpur**, like
every Bukkit server, keep the Nether and the End beside it, in `<world>_nether` and `<world>_the_end`,
and those used to be left out of every backup. `WorldLayout.DimensionsBeside` finds them on disk
(not by server type: a server converted away from Paper still has them), and they go into the zip
under a reserved folder, `.mcserverlauncher-dimensions/_nether|_the_end/`, with the world itself
still at the root — so every older zip restores exactly as before, and leaves the dimensions on disk
alone (`BukkitDimensionBackupTests`).

**Linked folders** (junctions, symbolic links) are followed: somebody who moved `region` or a dimension to
another disk still gets it in the copy, and the console names them each time (`Msg_BackupLinkedFoldersFmt`).
A restore puts ordinary folders in their place, inside the world; what the links pointed to is left as it
was. One that leads back to a folder being read is skipped: it used to go round until the path was too long
and fail the whole backup (`BackupLinkedFoldersTests`).

A zip is written as `<name>.zip.tmp` and only renamed to `.zip` once complete: a copy cut short (the
app closing, a failure the retry does not cover) used to stay in the list as a backup. Any failure
deletes the temporary file, and leftovers of a crashed run are swept by the next copy. File dates
outside what the zip format holds (1980–2107) are clamped, as `ZipFile.CreateFromDirectory` did: one
file dated 1970 used to fail every backup, and with it every start.

Non-Latin names survive the files around the server: `GetLevelName` decodes the `\uXXXX` escapes the
server may save, a new server's MOTD is written escaped, and `run.bat` switches to UTF-8 (`chcp 65001`)
when the Java path or the jar name needs it. A backup skipped because the
`level-name` folder is missing while another world is there says so in the console.

Which folder that is comes from `level-name`, a value in a file the app did not write, so
`WorldLayout.WorldFolderFor` only accepts one that resolves **strictly inside the server's
folder and outside `backups/`** (`worlds/survival` is fine). With `level-name=.` a restore used to
delete the whole server, the zip it was about to read included; `..` or an absolute path reached
outside it. A restore with such a value refuses before touching anything, and a backup says why in
the console and is skipped rather than keeping the server from starting (`BackupLevelNameTests`). The one
exception is the world a server shares with the player's game, when the path is exactly the one the app
recorded (`SharedWorld.FolderOf`).

The swap itself is all or nothing (`WorldRestorer.ReplaceWorld`): the zip is unpacked beside the
world as `<world>.restoring`, and only a complete copy takes its place, by renaming. It used to delete
the world first and unpack into the empty folder, so a damaged zip or a full disk left half a world.
The world and its sibling dimensions are swapped as one unit: if one cannot be put in place, every one
already swapped goes back. Whatever happens, no `.restoring` folder is left behind.

**Who touches the world, and when** is `BackupCoordinator`'s job, with one rule: whatever reads or
replaces the world, or makes the JVM start or stop writing to it, holds the same gate from beginning to
end. Each command used to take the gate only for "the backup" part, and that left holes:

- **Stop, Restart, the idle stop and closing the app** sent `stop` while a backup by the clock was
  still zipping. The server wrote the world on its way down into a copy being read, the stop's own
  backup was refused as "already running", and the torn zip was recorded as matching the world. Now a
  stop takes the gate first (a copy by the clock is cut short, since the stop's own replaces it; one
  made by hand is waited for, with a line in the console), sends `stop`, notes the world and makes its
  backup inside the same hold. A crash while it waits is not restarted.
- **A start** holds it from its backup until the JVM is launched (see *Starting a server*).
- **A restore** asks again, inside the gate, whether the server is still stopped and not getting
  ready: the confirmation can stay open while a knock on a sleeping server, or a restart after a
  crash, starts it. Then it sets `IsRestoring`, which closes the wake listener and keeps every start
  out — the button, a wake, an auto-restart (`RestoreSafetyTests`).
- **Closing the app** cuts only the copy in progress short. A failed update brings the app back with
  the same servers, which must still back up.
- **A stop nobody asked for** (a crash, `stop` typed) notes the world once nothing else is reading it.

Backing up a **running** server goes through `LiveWorldBackup`, because zipping a world the JVM is
writing to gives a torn copy. It asks Minecraft to let go of it first — `save-off`, `save-all flush`,
wait for the server to say `Saved the game` (recognised by `SaveConfirmation`, anchored after the log
prefix so a player cannot fake it in chat), zip, `save-on`. The last step is in a `finally`: a failed
backup is an annoyance, but a server left with saving switched off loses everything played until
somebody restarts it. If the confirmation does not come within 30 s the world is copied anyway, but
that copy is not recorded as the current world, so the next stop or start copies again.

`BackupSchedule` decides when the next automatic one is due, and answers `Skip` when the interval has
run out but nobody has played since the last one — a server left running overnight barely changes, so
copying it every hour would only fill the disk. A backup asked for while another holds the world is
refused, not queued, and the tab says the world is busy (it used to say there was no world yet).

The start's and the stop's backups are skipped too when **nobody has touched the world since the last
one**. A server that sleeps when empty is woken by anybody pressing Join, and each sleep and wake used
to leave a `--stop` and a `--start` copy of the same world even when nobody came back in — a few of
those and the retention had deleted every copy anybody had played in. Comparing files alone cannot
tell: a running server writes its world with nobody on it (`level.dat` keeps `LastPlayed`, spawn
chunks tick), so after any session the files differ. Two signals are used instead:

- **While it runs**, `BackupCoordinator.PlayedSinceBackup` says whether the world may have changed:
  somebody joined, or a command typed into the console that `WorldCommand.Touches` does not know to
  be harmless (`list`, `say`, bans, ops and the whitelist are; anything else, a plugin's included, is
  not). It starts true and goes back to true after every stop; only a start whose backup was made or
  found up to date clears it, and a live backup clears it for everyone not still on.
- **On disk**, every backup writes `backups/last-backup.json`: the zip's name and a fingerprint of the
  world (path, size and write time of every file but `session.lock`, the Bukkit dimensions included,
  plus the folders' own paths), taken **before** the zip, so it describes what the zip holds and not a
  world the running server wrote again meanwhile. `WorldBackupService.IsUpToDate` is true only if
  that zip still exists and the world still matches, so editing the world by hand while it is
  stopped, or pointing `level-name` elsewhere, still gets a copy. After a stop with nobody playing,
  `MarkUnchanged` re-fingerprints the world against the same zip — what the server wrote on its way
  down does not count. It never stands in for a backup that does not exist, and never runs for a
  server with RCON on (`enable-rcon=true`), where a `/fill` can arrive with nobody joining.

What this cannot see: a farm in the spawn chunks, which tick with nobody near, or a plugin on a
timer. Those changes wait for the next time somebody plays. The check and the copy happen inside the
same hold, and the console says *Backup skipped* when it skips (`UnchangedWorldBackupTests`,
`SkipUnchangedBackupTests`, `WorldCommandTests`).

Retention counts the automatic backups (`start`, `stop`, `auto`) and the user's own (`manual`,
`before-restore`) **separately**. One shared count stopped working the day backups started happening
by the clock: overnight the hourly copies would fill the whole allowance, and the backup somebody
took by hand before trying something would be the first to go. Zips the app did not write are never
deleted at all.

The backups tab says so, because a flat list did not: it read as "five of each kind" half missing
when it was the automatic pile, full. `ServerBackupsViewModel` shows each pile against its limit, the
space they take and when the next one is due (`ServerViewModel.NextAutoBackupUtc`, only once the
server is up: the clock starts then), lists them by day in the app's language
under a filter, and marks the oldest of a full pile as the one its next backup will delete. The
retention and timer fields feed it through `ConfigEffect.ReloadBackups`.

**Sequence diagram: backing up a running world.** What each layer sends and receives, step by step. [Interactive version](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.html#flow-live-backup), with the line of code behind every step.

[![Backing up a running world](../diagrams/img/live-backup.en.svg)](../diagrams/img/live-backup.en.svg)

### Auto-restart after a crash
When a server exits unexpectedly, `ServerProcessManager` raises its `UnexpectedExit` event and
`ServerViewModel` restarts it within a budget (a few attempts inside a stability window) to avoid
crash loops. `CrashReportService` reads the server's crash report for a human-readable reason, which
goes to the **console** with the exit code; the notifications (`ToastService`, one for the crash and one
if the budget is exhausted) are generic and only show when the window is not in front. The restart
takes the shutdown count when the crash is handled and checks it after its pause, so closing the app
(or removing the server) during that pause launches nothing.

### System tray
`App` installs a `TrayIcon`. Two settings (Settings → General) decide what the window does, both read
through `WindowBehavior`:

- **Minimize to tray** (`MinimizeToTray`, **on** by default): minimizing hides the window to the tray
  instead of leaving it on the taskbar.
- **Close to tray** (`CloseToTray`, **off** by default): the **X** hides the window instead of
  quitting. Off, the X quits after stopping the servers cleanly.

Next to them, **This PC is only for servers** (`DedicatedServerMachine`, **off** by default) lets the
servers in Automatic memory share all the machine's memory but 2 GB instead of half.

Either way the servers keep running while the window is hidden. Where there is no tray to come back
from (`App.TrayAvailable` is false), both are ignored. The tray menu restores the window (**Show**) or
really quits (**Exit** → `MainWindow.RequestExit`, which runs the clean shutdown).

### Playing from Bedrock (crossplay)
One checkbox, three things that have to line up — which is why doing it by hand goes wrong.
`CrossplayService.InstallAsync` puts **Geyser** on the server (from Modrinth, through the same
verified install path as any other mod or plugin) so it understands Bedrock clients at all, and
**Floodgate** so those players don't each have to own Minecraft: Java. Floodgate is split by source:
Modrinth carries the Fabric and NeoForge builds, and only GeyserMC's own downloads site
(`GeyserDownloadsApi`) carries the Spigot one Paper and Purpur need.

Then, for a server that asked for it
(`BedrockNetherNet`), the **second tunnel**: Java is TCP and Bedrock is UDP, and one cannot carry the other,
so `MainViewModel` creates a `nethernet` tunnel alongside the Java one. `CrossplayService.PickBedrockPort`
chooses the local port (19132 is only a starting point — it is taken as soon as there are two
servers), avoiding both the ports other registered servers hold and the ones the user's Playit
account already has. A crossplay server left on port 0 really uses 19132, and
`CrossplayService.EffectiveBedrockPort` counts it that way: counting it as free is how two servers
ended up behind one Bedrock tunnel. The port can be changed in *Configure*, which refuses one another
server holds and rewrites `servers.json` and Geyser's config together, and Tunnels offers to move a
server off a Bedrock tunnel it shares.

Finally `GeyserConfigService` writes what Geyser cannot work out for itself: `auth-type` (a server
with Floodgate left on `online` turns every Bedrock player away), the local UDP port, and
**`broadcast-port`** — behind a tunnel the port players connect to is the tunnel's public one, and
the launcher is the only component that knows both numbers because it created the tunnel. It also
sets **`transport`** to `nethernet`: Bedrock 26.60 and later connects over nothing else. The launcher used
to write `both` without a `webrtc-port`; RakNet and NetherNet each need their own UDP port, so Geyser
logged "NetherNet will not start!" and ran RakNet alone. Such a `both` is replaced, as is a missing,
commented-out or `raknet` value; `nethernet`, and `both` with a distinct `webrtc-port`, are kept.

Behind a **NetherNet tunnel** there is no `broadcast-port`. `GeyserConfigService.SetPlayitSignaling` writes
`signaling.mode: nxs`, Playit's endpoint, the tunnel's token, `stun-discovery: false` and
`advanced.nxs.assisted-joins: true` (without it nobody outside the network connects). The token is read from
`/tunnels/list` and written only into Geyser's config: it is never on `PlayitTunnel`, in `servers.json` or in
the console. Switching the option off restores `builtin`; `RepairConfig` never touches signaling. The old
`minecraft-bedrock` tunnel can share local port and protocol with the new one, so `PlayitApiService.Match`
ignores it, the Tunnels screen offers to delete it, and removing the server deletes both. Players type port
19132 whatever the tunnel shows. Tried by hand only from the hosting PC.

`RepairConfig`
re-applies all this when a reinstall resets the file, and says in the console which of the two
things it changed.

No config file can open the Windows Firewall, and that is the other thing Bedrock players on a LAN or
a VPN (Radmin, Hamachi) trip over: the "allow java.exe?" prompt Windows shows covers the network
profiles ticked at that moment, usually only the private one, and a VPN is usually classed as public.
The Crossplay page therefore carries a **Windows Firewall** card (Windows only, and only for a server
whose crossplay is saved as on, since it needs the saved Bedrock port). `WindowsFirewallService`
reads the rules through the firewall's COM interface, which needs no administrator rights, and shows
one of three states: the port is closed, the launcher's own rules are in place, or another rule
already covers it. A rule counts as covering the port only if it is an enabled inbound allow for that
port over that protocol on every profile, and is not limited to a program, a service, a Store app, a
user or machine, some remote addresses or ports, or one kind of adapter — the rules Windows keeps for
Store apps name no program at all and made every port on a test machine read as already open until
they were told apart.

The button creates two rules (TCP and UDP, `MC Server Launcher - Bedrock <port> (TCP|UDP)`) by port,
not by program, on every profile, and the same button removes them; nothing is removed when a server
is deleted, so that deleting never raises an administrator prompt. Changing the firewall does need
administrator rights, so the service runs `cmd.exe /c netsh advfirewall firewall ...` with the `runas`
verb and Windows shows its own confirmation, which nothing inside the app can replace; the card says
it is coming. The command line is built only from the port, an `int` checked against 1-65535, `cmd`
is started from `System32` with that as its working directory so `netsh` is never found elsewhere, and
the outcome is judged by reading the rules again rather than by the exit code of a chain of commands.

The width of the rule is a decision, not an oversight: every profile, because Windows usually classes a VPN
such as Radmin or Hamachi as a public network and those are the players the button is for; no program,
because a server may change Java; and no address filter, because the players' addresses are not known in
advance. It is only created when the user presses the button, for one port, and the same button removes it.

The card only offers the button; the launcher also says so when it matters. A one-line **notice** on the
server's page (`FirewallNoticeViewModel`) appears only when the firewall would really turn Bedrock
players away. The launcher cannot see a dropped packet, so `FirewallDiagnosis` deduces: for every network
the computer is connected to (the Network List Manager's connected networks, mapped to their profile), if
that profile has the firewall on and drops unsolicited incoming traffic, the program that owns the port
needs a rule that lets the port in on that profile, over TCP and UDP for Java and over TCP alone for the
launcher's own sleeping-server listener. A port rule or a rule for that program's real path counts (a bare
`java` is resolved through the `PATH`, because comparing file names alone matched whichever `java.exe` on
the machine had a rule); rules for Store apps and rules limited to users, machines, addresses or adapters
do not. A **block** rule is reported apart, because it beats any allow rule and a new permission would
change nothing: then the button opens Windows' firewall console instead of creating anything, and no rule
is deleted from the app. The check runs when the page opens, after a start once Geyser has had time to
listen (a server that runs without listening on the port yet is never blamed on the firewall), and when
crossplay or the port change. It names the networks, can fix the missing-rule case with the same
administrator prompt as the card, and can be dismissed with "Not needed": the dismissal is stored as a
signature of the problem (`ServerConfig.FirewallNoticeDismissed`), so the notice returns for a different
problem and only stays away for that one.

Two kinds of network are left out so that the notice does not nag people with no problem. One whose adapters
only have self-assigned addresses (169.254.x.x, a VPN that is not signed in) is never named. And when
Geyser's config sends players through a Playit NetherNet tunnel (`signaling.mode` `nxs` or `hybrid` with a
`playit.gg` or `ply.gg` endpoint), only public networks are reported, which is where a VPN usually lands. An old RakNet
tunnel does not count, because current clients cannot join through it. A server reached
only in some other way the launcher cannot see is what the dismissal is for.

How well any of it works is a property of the server type, not a promise: `ServerTypeCatalog` carries
a three-valued `CrossplayLevel` and the new-server panel and the Crossplay settings page show the caveat before the
checkbox is ticked. On
Fabric, a further checkbox installs **Hydraulic** (`HydraulicService`) so the blocks and items mods
add are converted for Bedrock clients; it is Fabric-only because Hydraulic stopped publishing
NeoForge builds in February 2026. The one failure that cannot be prevented — a NeoForge server
rejecting Geyser's mod-less connection — is at least recognised in the console and explained in the
user's language by `CrossplayDiagnostics`.

### Sleeping when empty, waking when someone joins
Two halves, both per server and both off by default.

**Sleeping** is `IdleShutdownController.Check` (the rules are `IdlePolicy`), called from the same tick that refreshes the player
list: once a running server has had nobody on it for `ServerConfig.IdleShutdownMinutes` it stops
itself, announcing it in the console and as a notification. The window shows a live countdown
(`IdleCountdownText`), and a server that has just been woken gets a grace period so it can never be
stopped before anyone has had time to get in. That grace runs from the moment the woken server is
ready (`WakeOnDemandController.ServerReady`), not from the knock: a modded server can take longer to
start than the whole grace, and it used to come up, find itself empty and out of time, and stop
before its player had seen it.

**"Nobody on it" is the console's word, and the server has the last one.** The player list is read
from join and leave lines, and that reading has failed more than once — a Floodgate name the app did
not recognise, the `System chat: ` prefix of Minecraft 26.3, and it would fail the same way with a
plugin that hides the join message or a name the app does not accept. Each time the list stayed
empty and a server with people on it was stopped. So when the clock runs out the controller asks the
server itself (`IdleHost.AskServer` → `ConnectionProbe.PlayersOnlineAsync`): the status ping every
client's server list sends, to the server's own port on this machine (or to `server-ip` when it is
bound to one address). It is the count the server keeps, so it does not depend on any log line, it
is the same on every server type, and a Bedrock player who came in through Geyser is in it. If it
says anybody is on, nothing is stopped, the console says so once (`Msg_IdleHeldFmt`) and the clock
starts again. If it says nobody, the server is stopped. **No answer is not an answer**
(`enable-status=false`, a proxy that wants a PROXY header first): then the console's count stands,
as before, and a reply without a player count is "no answer", never zero (`SlpReply.PlayersKnown`).
`IdleShutdownControllerTests` and `IdleAsksTheServerTests` hold this down.

**Shutting down the PC too** ("Shut down the PC when empty", `Pc_*`) is that same clock plus somebody who
looks at every server. `ServerPcShutdownViewModel` is the switch of one server. It lives in memory only, so
it is for one time, and it changes how long the clock waits (`IdleMinutes`): nothing until somebody has
played (`PlayitProbe` does not count; a server that wakes on demand may still sleep), then the server's own
minutes, or 10. The stop is the ordinary one, with its backup. `PcShutdownViewModel`, one for the app, asks
once a second whether every server with the switch on is done and nothing else is going: no server on,
starting or stopping, and no world held by a backup (`BackupCoordinator.IsWorldInUse`). Then it counts two
minutes down in a strip over every section and in a card (`IPopups.Countdown`), and goes back to waiting as
soon as any of that stops being true: a knock that wakes the server is enough. A gap of more than 15 seconds
between two looks is a computer that was asleep, and the two minutes start over.

At the end the app closes first, like for an update (`MainViewModel.TurnOffPcAsync`): `ShutdownAllAsync`, then the
command, then the process ends by itself. Left running it would be asked to close like any other program, and
it answers "not yet" (`App.ExitWhenWindowsAsks`). If the command is refused, the servers are watched again and a
strip says why. The command is `PcPower`: `shutdown /s /t 0` on Windows, where any other time would imply `/f` and
close programs without letting them save, `systemctl poweroff` on Linux, and System Events' `shut down`, through
`osascript`, on macOS. **Only `App.StartApp` connects it** (`MainViewModel.PowerOff` is null otherwise), so no test
or recording can switch off the computer it runs on.
`PcShutdownTests` holds the rules down with a clock and a switch of its own.

macOS only lets an app talk to System Events once the user has allowed it, so the question
(`PcPower.AskPermissionAsync`) goes out as the switch is turned on, with somebody there to answer, and not when the
two minutes are over. Until it is answered nothing counts; if the answer is no, the switch goes off and a strip says
where to change it. `NSAppleEventsUsageDescription` in the bundle's `Info.plist` (`release-macos.yml`) is what lets
macOS ask at all: without it the app is refused in silence. The app is only signed ad hoc, so an update can make
macOS forget the answer and ask again.

**Playit's own visitor is not a person.** An account called `PlayitProbe` joins the servers behind a
tunnel every few hours to look for malware in their resource packs. `PlayitProbe` (the class) tells it
apart by its name: it raises no join or leave notification, no notice when the whitelist turns it away,
does not count for the idle clock (it is taken off the server's own answer too, but only while the
console shows it on), and does not wake a sleeping server, whitelist or not. The player list, the
history and the console still show it, because on a server with `online-mode=false` anybody can use that
name, and it is not kept out, because what Playit does about a server that refuses it is not known.

**Waking** is `WakeOnDemandListener`, which takes over the server's port while the server is stopped
and speaks the small, stable part of the Minecraft protocol needed to be honest about it: the
handshake, the server-list status (so the list shows *"Off · join to start it"* with the real icon
and player cap) and the login disconnect (so whoever presses Join gets a message while it boots).
**Pressing Join is what wakes it**, not being pinged — the client re-pings every few seconds while
the multiplayer screen is open, so waking on a status request would start the server over and over
for people who are not even playing. With a Playit tunnel this socket is reachable from the internet,
so everything it reads is treated as hostile: bounded lengths, a deadline per connection, and a cap
on how many there are at once. That last part is `BoundedTcpListener`, shared by this listener and the
Bedrock one below: the cap (sixteen, and four from one address, so that one machine cannot take them
all; this computer is not counted, because everybody who comes through a Playit tunnel arrives from
it), an accept loop that logs a failure and retries instead of ending, a thread of its own per connection, the stall timeout and the deadline live
in one place, and each listener only says what it speaks on the connection.

**Who may wake it** is `WakePolicy`. The listener reads the name from the client's Login Start and
asks; with the server's whitelist on, only somebody on it or in `ops.json` wakes it, and anybody else
is told the server only starts for its whitelist. Scanners that look for Minecraft servers log in as a
matter of routine, and each of them used to start the server and the backup in front of the start.
The name is the one the client claims: Mojang only verifies it once the real server handles the
login, so somebody who knows a listed name can still wake the server, and is then turned away by it.
The rule stops the scanners, which is what it is for; it is not access control. Without a whitelist
nothing changes, and if the server's settings cannot be read nobody wakes it until they can.
`ServerConfig.WakeOnlyForWhitelist` (on by default, a box
under *Start it when someone tries to join*) lets the owner open it to anyone anyway.

**Bedrock players wake it too**, through `NetherNetWakeListener`, when the server has crossplay. Since
Bedrock 26.60 a client opens with plain HTTP over TCP to the address it was given, and only then
plays over WebRTC on UDP; Geyser answers that request on the same number as its Bedrock port. While
the server sleeps nothing does, the connection is refused, and the client reports a generic error.
So the controller holds that TCP port as well (unless it is the Java port, which is already held),
answers `GET /v1/join` with the server's status, and treats `POST /v1/join/{id}` — the client's
offer — as the join. The offer itself cannot be answered for real, because that is a WebRTC handshake
with a signed identity, so the POST is refused with a 503 and the player tries again a few seconds
later, when Geyser is up. A player coming through a Playit NetherNet tunnel arrives by Playit's signaling instead of
that TCP port, so they are not expected to wake it (not tried). Two choices worth knowing: the GET alone does not wake anything, for the
same reason a Java ping does not; and `WakePolicy` is not asked, because the player's name is inside
that signed identity and is not read here, so a Bedrock join wakes the server even when it only starts
for its whitelist. The Bedrock scanners that exist send a RakNet ping, not this exchange.

**The Bedrock client that speaks RakNet** — an older one, and whichever platforms still use it — is
`RakNetWakeListener`'s, on the UDP side of the same port number. Until it existed that client saw a
sleeping server as offline and could not wake it. It speaks RakNet's two offline messages and nothing
else: an *unconnected ping* (what the client sends to draw its list) gets a pong whose first line is
the server's name and the "asleep" notice, and wakes nothing; an *open connection request* (what it
sends when Join is pressed) wakes the server and is not answered, because nothing at that level can
say "starting, try again" — the client gives up after a few seconds and the player joins once Geyser
is up. Like the TCP accept loop, its receive loop logs a failure and retries a second later until it is
stopped. UDP adds a problem TCP does not have: the sender's address can be forged, so anything that
answers can be aimed at a third party. So the pong is small and rationed (twenty a second), a join
request counts only with RakNet's magic and the padding a real client sends (a forged one-byte packet
has neither), and the wake is rationed too. Not verified with a real RakNet client: the tests speak
the protocol over a real socket, and the version and protocol number in the pong are informational.

All three ports are let go together before the server starts (`WakeOnDemandController.Stop`), or
Geyser would find its own port busy; the UDP one waits for its receive thread, since the port is not
free until that has let go. While it sleeps the launcher is the program listening on the Bedrock
port over TCP *and* UDP, which is what the Windows Firewall check now asks about
(`FirewallNoticeViewModel.FirewallOwners`). Not covered: LAN discovery, and what the client shows for a
refusal — neither protocol defines a message.

A Java player sent here by another server's `/transfer` (1.20.5 onwards) arrives with next state 3
instead of 2 and logs in the same way; the listener treats both as a join.

A server that shares the player's own world does one thing more while it is stopped; see *A server from a
single-player world*.

A sleep and a wake with nobody coming in leave **no backups**: the stop sees nobody played and the
start finds the world still the last backup's (see *World backups*).

**Sequence diagram: waking a sleeping server.** What each layer sends and receives, step by step. [Interactive version](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.html#flow-wake-server), with the line of code behind every step.

[![Waking a sleeping server](../diagrams/img/wake-server.en.svg)](../diagrams/img/wake-server.en.svg)

### The store: search, tags and plain language
`StoreSearchViewModel` (through `StoreBrowser`, which builds the query and knows which answer is the current one) asks `ModrinthService` for results already filtered by the server's loader and
game version — a result the server cannot run is worse than no result, because it installs and then
the server does not come up. Where a project runs is *not* a hidden filter: the store lists the
client-only mods too (Sodium, MaLiLib, a minimap — about a third of Fabric's for 26.2, which an old
`server_side` facet used to drop without a word), badges them, and offers a *Where it runs* choice
(everything, for the server, client only) built on Modrinth's `environment` facet. Excluding the two
client-only words instead of listing the rest keeps the projects that say nothing. Each hit is converted to a `StoreItem`, the source-independent shape the
rest of the store works on, and then two things Modrinth does not provide are added:

- **`StoreTagService`** turns it into the app's own tags. Modrinth's categories are coarse (nearly
  half the top server mods are filed under "utility") and they don't answer the question a server
  owner cares most about — whether players have to install it too — so categories, keyword rules and
  the client/server side are combined through `Resources/store-tags.json`. Every rule adds to a score
  and a tag applies from 2 points: a category is worth 3 (1.5 when the author ticked more than four
  topics, because those authors tick everything), a keyword 3 in the title or 2 in the description.
  Keywords are **whole words** (`optimiz*` takes any ending), never substrings — the substring
  version found "sword" in "password" and "tps" in "https" — and Modrinth's `equipment` is a tag of
  its own, not "combat". A library goes first and leaves room for one more tag, plugin-only tags are
  not given to mods, and a project that scores nothing gets no tags and shows the author's own line
  instead of a guess (`StoreTagServiceTests` holds the real projects that went wrong).
- **`StoreSummaryService`** answers "what does this do to my server?" in the user's language, from a
  hand-written catalogue (`Resources/store-summaries.json`, generated by
  `tools/generate-store-summaries.py`) with a fallback sentence built from what Modrinth does say.
  It is a local lookup: no request, no key, and it works offline.

A client-only mod does nothing on a server (Fabric skips it; Forge and NeoForge can refuse to start
over it), so installing one goes to the **players' pack** instead: `ClientPack` keeps it in
`%APPDATA%\McServerLauncher\content\<serverId>\client`, next to the server's ledger and for the same
reason — the server never reads it, backups never carry it, and `ContentLedgerStore.PruneOrphans`
removes it with the server. The same installer does the download, the checksum and the dependencies
(a library already in `mods/` satisfies a pack mod and is not downloaded twice), and the export adds
the pack's jars to the zip under `mods/`, past the server-only table, which is about the server's
jars and not about what somebody put there for the players.

Rules that read a title and one line of description cannot tell a backpack mod from an armour mod, so
beyond them there is a **catalogue made outside the app**. `tools/store-catalog/build_catalog.py` lists
the most downloaded Modrinth projects for the newest Minecraft versions and, for each new or changed
one, asks a *decision model* (Cloudflare's Clef, or anything speaking the same protocol, Jev included)
one closed question — which of the app's topics is this about? — and a small text model for a short
sentence in English and then, in a second request that carries Minecraft's own names
(`tools/store-catalog/glossary.json`), for its translations into the other four languages. The decision
model checks them (is anything unsupported by the text, is each translation the same sentence), and a
reply that cannot be read leaves the old entry in place. The author's text is hostile input: only its
start is read, the writer is told it is data, and a sentence with a web address or an invite is dropped.
Projects Modrinth no longer has are dropped from the catalogue. It never calls from the app: a daily workflow on the free
Workers AI allowance publishes `store-catalog.json.gz` on the `catalog` branch, and
`StoreCatalogService` downloads it at most once a day, with its ETag, to `cache\store-catalog.json.gz`.
It is the same kind of request as the update check — anonymous, read-only, nothing about the user or
the server in it — and the store works offline on the last copy. What it says never beats a person
(`store-summaries.json` comes first) or the app's own idea of a tag (an unknown or wrong-kind topic is
skipped), and a file that is too big, from a newer format or half broken is ignored whole. After a change
of model or of questions the topics are first measured against 190 hand-labelled projects
(`tools/store-catalog/golden_set.json`) and nothing is published below 80 %; the summaries are not scored.

Both files can be overridden by a copy in the user's data folder, so tags and summaries can change
without a new build. Opening a result shows `ModDetailsViewModel` — gallery, versions, dependencies,
links and related projects — painted in two passes, so what the search result already carried appears
at once and the rest arrives as its requests come back. `StoreCache` (memory, then disk, then the
network) and `ImageCache` are what make going back and opening something again cost nothing, and what
make a project already seen open with no connection. `ImageCache` decodes each image at the size it is
drawn — icons and thumbnails 256 px on their longest side at most, screenshots 1600 — reading the dimensions from the
header first, so an image claiming tens of thousands of pixels a side is refused instead of decoded, and
its memory cache has a 96 MB budget as well as a count (`ImageCacheBudgetTests`). Reading, decoding and writing happen on the thread pool.

**Sequence diagram: installing a mod.** What each layer sends and receives, step by step. [Interactive version](https://juanp-g.github.io/MC-ServerLauncher/docs/diagrams/index.html#flow-install-mod), with the line of code behind every step.

[![Installing a mod](../diagrams/img/install-mod.en.svg)](../diagrams/img/install-mod.en.svg)

### Changing a server's type
The **Type and version** page of a server's settings (`LoaderSection`) converts it in place, **keeping the world**: Vanilla into a
loader or a plugin server, one loader into another, or any of them back to Vanilla. It offers the
same list as the new-server panel (the shared `ServerTypePicker`) and installs through the same
`ServerJarInstaller`, so the two cannot drift apart — they used to, and a type present in one and
missing from the other silently produced a Vanilla server. The warning above the button is keyed on
the *direction* of the change, because the directions are not equally safe: gaining a loader is
additive, while dropping to Vanilla or crossing between families is not. Content that the new family
cannot read is moved aside by `ContentMigrationService` rather than left to fail at load.

The conversion writes into the `ServerConfig` the app is already showing, and **nothing then asks
for a refresh**. The config announces each field it changed, `ServerConfigEffects` says what that
field costs, and the badge, the version, the Mods tab, its filter chips, the installed list — the
old family's folder has just been moved aside — and the store search all follow on their own. The
settings page takes the installed fields as saved (`ServerSettingsDraft.Adopt`), so a later Discard
cannot put the old jar back.

The page is not modal, so the install says so itself: it is unavailable while the server runs or is
getting ready to, the server cannot start while it installs (`ServerViewModel.IsConverting`), and the
settings cannot be saved or left until it is done. The folder and the RAM are read once, when Install
is pressed.

It used to rebuild the whole view model instead, and only when the *type* had changed and the server
was stopped. Converting Fabric 1.21.1 to Fabric 1.21.4 therefore changed nothing on screen, and the
browser went on offering mods picked for a version the server no longer ran — which is what made an
install fail minutes later, far from the conversion that caused it. A blanket refresh on closing the
old edit dialog was the first fix; it is gone too, because leaving it would mean the app never exercised the
mechanism that replaced it.

### Handing the mod list to your players
`ModpackExportViewModel.ExportModpack` is the file picker and nothing else; `ModpackExporter.BuildAsync`
(which `BuildModpackAsync` forwards to) takes a path, so the part worth testing runs without a window. `ModpackWriter` builds the zip entry by entry,
reading each jar where it already sits — it used to assemble a copy of the whole pack under `%TEMP%`
first — and writing each text file with its own line endings. It builds into `<dest>.part` and moves it over the
final file only when whole, so a failed export leaves the previous pack untouched. The pack carries the jars and a
localized instructions file naming the server, its type, its Minecraft version and the steps for that
type. It is the answer to "what do I send my friends so they can join?", which otherwise means
explaining a loader install over chat.

**What the pack leaves out.** A modded server usually carries jars a player has no use for — Geyser
and Floodgate for Bedrock crossplay, a permissions plugin, a world-backup mod — which are megabytes
downloaded and copied into a mods folder for nothing. `ExportSelection` decides, from two sources
that are each insufficient alone: what the jar declares (`ContentManifest.ContentSide`, read from
`fabric.mod.json`'s `environment` or `mods.toml`'s `side`) and Modrinth's `client_side`. The rule is
asymmetric and fits in a sentence: **a jar leaves the pack when either source says it is server-only
and neither says a client needs it.** A jar declaring itself client-side can never be dropped.
Declaring *both* counts for nothing, and finding that out cost a real modpack: the first folder this
was tried on had eleven mods and all eleven wrote `environment: "*"`, Floodgate among them — a
Bedrock authentication plugin with nothing to do on a client. It is what the template writes, so
reading it as an author's claim left the feature unable to exclude anything at all. Three rules sit
above the table — metadata claiming a
project runs on neither side is ignored as broken, anything a kept jar depends on is put back
transitively, and an export is never emptied. The store gets four seconds and then the pack is built
on the jars alone, which excludes strictly less; the notice says so. Nothing in `ExportSelection`
touches the network, and a test checks that against the file.

Afterwards a dismissable notice under the installed list names what was left out, with one button
that rebuilds the same zip including everything. Deliberately after the fact: a dialog beforehand
would charge a click to the normal case in order to serve the rare one, and the instructions inside
the pack carry the same note, because the pack has to explain itself to whoever receives it. The
button is hidden on plugin servers, where a pack is a zip a player can do nothing with.

**The scripts in the pack.** Beside the jars go `install-mods-windows.bat` and
`install-mods-unix.sh`, so receiving a pack is not four manual steps, the third of which is where
somebody's mods get deleted. `InstallScriptBuilder` fills a template held as an `EmbeddedResource`
(`Resources/scripts/*.in`) with messages from the .resx files: the shape is code and the wording is
translated, so each sentence inherits the parity checks and the logic inherits none of them. Every
placeholder becomes a whole finished message — nothing is ever a format string — so no translation
can smuggle in a shell metacharacter, and `ShellSafe`/`BatchSafe` escaping backs that up.

The scripts **move aside and never delete anything of the player's** — the one file they remove is
the loader installer they downloaded themselves, see below. Existing jars go to a `mods-backup-<stamp>` folder
beside the mods folder (a sibling, so the loader does not rescan it), a failed move stops everything
rather than leaving a half-install, and the timestamp is worked out at export time because `%DATE%`
in a .bat comes out in the machine's local format — which in much of Europe puts slashes in a folder
name. They **list the folders that actually exist** and let the player pick one: finding `.minecraft`
proves the official launcher was installed once, never that it is the one about to be used, so every
Prism, MultiMC, CurseForge and Modrinth App instance found is offered by its own name. The `.sh`
draws that list as an arrow-key menu; batch cannot read arrow keys at all — that needs PowerShell,
which mail providers block just as hard and which trips over the execution policy — so the `.bat`
uses `choice.exe`: one keypress, no Enter, every option on screen. Both colour their output, the
`.bat` only on console builds new enough to act on the escape codes rather than print them. Every
`choice` carries a timeout and a default, because batch has no way to ask whether anything is
listening and would otherwise wait for a keypress that cannot come. `MCSL_MODS_DIR` overrides the
whole thing, and the `.sh` never asks without a terminal — which is what keeps it from hanging under
a pipe, and what makes it testable.

**Installing the loader.** When the profile is missing, the script offers to install it rather than
only naming a website. `ClientLoaderInstall` resolves the installer and its published hash at export
time from the loader's own maven, so the script has no version to work out: Fabric through its
`client` CLI, Forge and NeoForge through `--installClient`. It finds Java on the `PATH` or, failing
that, inside Minecraft's own `runtime` folder, which is where the official launcher keeps a JRE that
most players do not know they have. **The download is verified against that hash before it is ever
handed to Java**, and deleted on a mismatch — the one thing these scripts are allowed to delete, and
a test states the rule that precisely. If the installer cannot be resolved when the pack is built,
the plan is simply absent and the script falls back to warning, which is a worse pack rather than a
broken one.
The same happens when the address, the versions or the hash hold anything but plain letters, digits
and a few separators (`CanGoInAScript`): they are written into a script that runs on a player's
computer. The templates are filled in one pass, so no value is read as a placeholder.
`InstallScriptSmokeTests` runs the real script over a planted `old.jar` and checks it still exists
afterwards. The execute bit is set but nothing depends on it: the documented invocation is
`bash install-mods-unix.sh`, which needs no bit and sidesteps macOS quarantine.

### Inviting a friend, and saying who could not get in
**Inviting.** `Invitation` is pure: from the addresses, the version, the type and whether mods are needed, it writes the
message for somebody on Java, on Bedrock or unknown. `InviteViewModel` shows it, prepares the zip with the same
`ModpackExporter` as the Mods tab in a temporary folder of the server, and makes it again only when the mods have
changed. `InviteSender` opens the chosen app through its own link (`whatsapp:`, `tg:`, `discord:`, `mailto:`) and, when
it is not installed, its website. **None of those links accepts a file**, so the zip goes to the clipboard and the steps
say to paste it; Discord does not accept text either, so the message goes to the clipboard first and the zip afterwards.
The app never sends anything: the person presses that button.

The help page is `AppLinks.JoinGuide(language)`, one fixed address per language. The server's own address goes only in
the message, never in that link, and a test checks it.

**Who could not get in.** `JoinRejection.Read` reads the console and says who and why. Its sentences are the ones
captured from real servers, not the ones one would expect. A line it does not recognise is shown with what the server
said, without making up the reason. A client with another Minecraft version leaves no line at all, so nothing can be shown
for it: the invitation carries the version instead. `JoinNoticeViewModel` keeps the last rejection, offers a fix only when there is one
(add to the whitelist, lift the ban, raise the limit, send the mods) and goes away by itself when that person joins or
the server stops. A bare "Disconnected" is not a rejection: it is shown only on a server whose players may need mods, and
as a possibility. A Bedrock name is offered neither the whitelist nor the mods.

The three views (`InviteButton`, `InviteView`, `JoinNoticeView`) are controls of their own: `MainWindow` only places
them. While the invitation is open it takes the place of the figures, the address and the tabs.

### One running copy
`Program.Main` acquires `SingleInstance` before anything else. If another copy already holds the
lock, this one nudges it to the front through the named pipe and exits without ever creating a
window. That is a correctness guard rather than tidiness: a second copy starts its own server
processes, wake listeners and idle timers, shows a server as stopped while the first has it running,
and pressing Start then means two JVMs writing one world folder.

If the other copy holds the lock but does not answer — it is closing, stopping servers, or hung — the
launch retries for two seconds and then, instead of exiting in silence, opens `BlockedLaunchWindow`
in place of the app. Its `BlockedLaunchViewModel` asks again every two seconds through
`Program.RetryBlockedLaunch`: if the other copy answers, its window comes up and this one closes; if
the lock comes free, this launch takes it and `App` builds the main window as usual. After 30 seconds
without an answer it says the copy may be hung and offers to open the system's task manager. A sign-in
launch never shows it: a copy is already running, which is all it was for.

### Checking mods/plugins for updates
`ModUpdater` (with `InstalledContentIndex` for what each file is) asks `ModrinthService` to identify each installed file on Modrinth and flag the
ones with a newer version; the user updates each with one click (checksum-verified download via
`DownloadVerifier`, preserving its enabled/disabled state).

The same scan answers a second question off the same hashes: which **library mods are missing**.
`GetVersionsByHashAsync` says what each jar *is* (project id and declared dependencies, unlike the update
endpoint, which says what could replace it), `ModDependencyService` works out what is required and absent, and
the panel offers to install it. Installing a mod resolves its dependencies the same way, in the same click —
which is the fix for a Fabric loader refusing to start over a `fabric-api` nobody was ever asked to install.

Three details that each hid a bug for a long time, and each has a test now:

- **Hashes go to Modrinth in lower case**, through `ModrinthService.ApiHashes`. The app computes
  them in upper case and Modrinth matches them literally, answering `{}` with a healthy `200 OK`; until
  1.12.3 the update check had never found an update and the missing-library panel had never shown.
- **"Everything is up to date" means the store said so.** `GetLatestVersionsByHashAsync` returns `null`
  when Modrinth could not be asked, and the tab then says it could not check — instead of passing a
  failure off as good news, which is what it used to do.
- **What is already in the folder includes what is inside its jars.** `ModIdsProvidedIn` counts the
  modules nested in `fabric-api` and the libraries other mods carry, and skips disabled jars, so the
  scan and the install never offer a second copy of something already loaded.

**The updates a check finds are kept by the panel, not by the rows.** The list is rebuilt from disk
after every update, toggle and delete, and the newer versions used to live only on the rows being
thrown away — so updating one mod out of five made the other four disappear until the next check.
They are kept keyed by the jar's enabled path (so disabling a mod keeps its update) and stamped with
the size and write time the check saw (so a jar replaced by hand is not offered an update found for
the file it used to be), and dropped if the server's loader or Minecraft version changes, since every
answer was for something else. A check the store could not answer leaves them as they were (it used to
clear them first, which left an **Update all** button with nothing behind it), and a jar that vanishes
while the store is being asked is skipped instead of throwing. Windows refuses to rename a jar the
running server has open, so toggling it says so rather than flipping the switch back with no reason.
**Update all** walks them one after another through the same code the
row's button uses, with the list disabled meanwhile; a jar in use stops the batch, because it means
the server is running and every other one would fail the same way.

**Libraries can update themselves at start** (`ServerConfig.AutoUpdateLibraries`, off by default).
`ServerViewModel.PassPreflightAsync` calls `LibraryUpdater` before the dependency check, only on a start
somebody asked for (never an auto-restart or the app opening) and only for a server with a content
folder, a Minecraft version and a JVM. It picks the enabled jars whose id is in
`CleanupAdvisor.KnownLibraryIds` and sends them through `ModUpdater`, so the download, the checksum and
the swap are the same code as the button's. It owns its `PendingUpdateStore`: a check replaces the whole
set it is given, and sharing the Mods tab's would wipe the updates shown for every other mod. Ordinary
mods are left out on purpose, since a new version can need others updated with it. A store that does not
answer, or a download that fails, leaves the jars that were working and says so in the console; the start
is never refused.

**Updating or reinstalling leaves one copy of the mod: the new one.** `ContentReplacement` decides which other
jars are the same mod: those Modrinth puts in the same project, those that give themselves the same id
(`ContentManifest.Manifest.Id`: Fabric's `id`, the first `modId` in `mods.toml`, a plugin's `name`; not
`provides` aliases or anything nested, because a mod carrying `fabric-api` inside is not `fabric-api`) and the
new name with `.disabled`. The id is read from the file itself, so it works offline and for jars the store does
not know; before, when `GetVersionsByHashAsync` did not answer, the old version silently stayed. They go **all
or none**: each is first renamed to `*.mcsl-removing`, and if one is in use (the server holds it open) the rest
are put back and the new download is withdrawn — unless it overwrote a file of the same name, or one of them
could not be put back, since it is then the only copy in place. Anything left renamed is swept on the next
refresh (`SweepLeftovers`). Paths are compared the way the system does (`FilePaths`): Linux tells `Sodium.jar`
from `sodium.jar`. On Linux and macOS an open file can be renamed, so there the running server itself counts
as "in use".

What the store says each jar is comes from one place, `InstalledContentIndex`: one answer per SHA-1
for the session, "unknown" remembered only when the store did answer, and a jar counts as its project only when
it is that version's main file — a module or a sources jar published beside it would otherwise be deleted by
installing the main one. An update's notice
only says it was updated, since taking the old version out is what updating means, and names any *other* copy
that went with it; an install names everything it removed. The Crossplay, Hydraulic and MultiVersion installers go through the same thing
(`ContentInstall.InstallReplacingAsync`), by id only, because Floodgate for Paper and Hydraulic come from
GeyserMC and Modrinth does not know them; Hydraulic also skips Fabric API when an enabled one is there. They
fetch through one path each — `ContentInstall.InstallFromModrinthAsync`, which takes the version's main file
as the store does, and `InstallFromGeyserAsync`, verified by the SHA-256 GeyserMC publishes — and the Mods tab
reloads whether they succeed or not.
`ContentManifestCache` keeps what was read from each jar by path, size and write time, like `FileHashCache`, so
**Update all** does not reopen the whole folder for every mod.

What each store result's button says (**Install**, **Installed**, **Update**, or a small greyed **Installed** for a
mod that is switched off) comes from `InstallStateResolver`: it hashes the jars in the folder, learns what they
are through `InstalledContentIndex`, and asks the store once for the newest build of the enabled ones
(remembered for ten minutes, and dropped when the server's type or version changes). A jar the store does not
know still shows **Install**. `ServerModsViewModel.InstallState.cs` runs it after every installed-list refresh
and after each search, and the card and the details page share one control, `InstallStateButton`. **Update**
installs exactly the build the check found, and a fresh install is noted in the index at once, so the button
turns without waiting for a second round trip.

### Suggested clean-up
An amber panel above the installed list offers to remove what the server no longer needs. **It only
suggests**: rows come ticked and wait for the button — except "nothing installed needs it", the weakest
reason, which comes unticked — and "Not now" hides it for 30 days. It folds to its title line. A row removes
its file only if it is still the one the scan saw (same size and write time), and nothing is removed while
**Update all** runs.
`CleanupAdvisor` decides (pure, tested without a network); the facts it needs are gathered by `CleanupScanner`, and the panel half
(`ServerModsViewModel.Cleanup.cs`) shows the answer.

- **Libraries nothing uses.** A library is what is on a hand-written list (`KnownLibraryIds`) or what Modrinth
  files *only* under `library`. The category alone will not do: JEI and malilib are both "library, utility",
  and offering to remove JEI because "no mod needs it" is exactly the suggestion that loses people's trust.
  What still needs it is everything that is not a library, **enabled or not** (a disabled mod may be turned
  back on), through any way of naming it — `ContentManifest.Manifest.References`: dependencies,
  `recommends`/`suggests`, `softdepend`, optional ones, the `dependencies:` block of `paper-plugin.yml` — and
  through Modrinth's dependency list, following chains of libraries. A reference is resolved first to the
  library that *is* that id (`OwnProvides`), then to the one it stands for (a `fabric-*-vN` module is
  fabric-api), and only last to one that carries it inside: malilib bundles three Fabric API modules and
  otherwise looked used by every mod using them. Without an answer from Modrinth no library is suggested.
- **Mods switched off for over 30 days.** Disabling renames the jar and keeps its dates, so the day is written down.
- **`ContentLedger`**, in `%APPDATA%\McServerLauncher\content\<id>\ledger.json`, keeps that: when each jar
  was switched off (ones already off count from when first seen, and the panel says "at least since"), who
  used each library last time — which is what lets it say "only Litematica used it" — and the "Not now"s.
  **None of it is read or written until the tab is opened**: the panel is built for every server and in tests,
  and has no business touching the user's data or asking Modrinth. It is written only when something changed,
  and the ledgers of removed servers are deleted at start-up.

## Localization

All user-facing text lives in `Resources/Strings.resx` (Spanish, the neutral/base language) plus
satellite files `Strings.en.resx`, `Strings.pt.resx`, `Strings.fr.resx`, `Strings.de.resx`. Code
reads them with `Localizer.Get("Key")`, or `Localizer.Format("Key", args)` for a text with `{0}` placeholders
(the template is parsed once and kept by its own text, so a language change at run time still gets the right
one; the result is what `string.Format(Localizer.Get("Key"), args)` gives); XAML uses the
`{loc:Loc Key}` markup extension. The active language comes from `AppSettings.Language` and is
applied in `App.OnFrameworkInitializationCompleted` before any window is created, so changing the
language requires a restart. See [Contributing](contributing.md) for how to add a language or a new string.
