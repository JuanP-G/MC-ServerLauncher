# Contributing

> ¿Prefieres español? Lee la versión en [español](contributing.es.md).

Thanks for wanting to help! This guide covers how to build the project and how to make the most
common changes.

## Requirements

- **Windows**, **Linux** or **macOS** (the UI uses Avalonia, which is cross-platform).
- **.NET 10 SDK**.
- *(Only to build the installer)* **Inno Setup 6**.
- *(Only to rebuild the memory agent)* a **JDK 8 or later** (`JAVA_HOME` or `javac` on the `PATH`) and
  **Python 3**: `python agent/build.py`. The tests that start a real JVM use the Java in `JAVA_HOME` or on
  the `PATH` (12 or later); without one they have nothing to run and pass, which the CI runners never hit.

## Build and run

```powershell
git clone https://github.com/JuanP-G/MC-ServerLauncher.git
cd MC-ServerLauncher
dotnet run --project McServerLauncher
```

Run the tests:

```powershell
dotnet test McServerLauncher.Tests/McServerLauncher.Tests.csproj
```

Build the documentation site locally (this page):

```powershell
.\docs\build-docs.ps1          # restores DocFX, builds and serves at http://localhost:8080
```

## Tests

`McServerLauncher.Tests/` is an **xUnit** project that references the app directly — the decision
logic worth testing is `internal` on purpose (it is implementation, not API) and reaches the tests
through `InternalsVisibleTo`, so renaming a member breaks the build instead of failing at run time
the way reflection would.

`.github/workflows/tests.yml` runs them **on every branch**, on **Windows and Linux both**. That is
deliberate: several of them exercise real sockets, named pipes and file locks, and .NET implements
those differently on each platform (a named pipe is a Unix domain socket on Linux). A test that only
makes sense on one platform should skip itself on the other rather than assert something different.

Tests that need real Avalonia controls use `AvaloniaFixture`, a single headless application shared by
the whole run — Avalonia can only be initialized once per process, and its controls must be touched
from the thread that initialized it. It exists because a bug shipped twice that nothing else could
catch: the type picker reporting the *previous* selection inside its own change event.

A test must not touch the data of whoever runs it: give a class that writes a temporary folder (most take one
in an `internal` constructor). `TestDataFolders` does it once for the crash log, which any code can write
to; do not swap a static folder inside a test, because the others run in parallel and use it too.

A test that needs a free port asks `TestPorts.Next()`, never port 0 of its own: a number the system gives and
takes back can be given again, even to the next call, and the test then fails with nothing wrong in the code.

They come in seven layers, and it is worth knowing which one a new test belongs to:

| Layer | Example | What it can see |
|---|---|---|
| The models on their own | `ServerConfigFormatTests`, `ModelNotificationTests` | What is written to disk; which properties announce |
| The table | `ServerConfigEffectsTests` | That no field of the config was left undeclared |
| View models, built for real | `ServerViewModelRefreshTests`, `MainViewModelFlowTests` | That a change to the config reaches the card, the panels and `servers.json` |
| Real controls | `ServerSettingsViewTests`, `NewServerCreateFormTests`, `NewServerStepsTests` | That it reaches the screen — the half a unit test cannot see |
| Gates on the source | `StartDependencyGateTests`, `StoreHashTests`, `ExportSelectionTests` | That a promise holds in the file itself — no network, one definition |
| The artefact, run | `InstallScriptSmokeTests` | That the script a player gets actually works — run with bash, on Linux in CI |
| A real JVM | `MemoryAgentIntegrationTests` | That the agent does what it says inside a Java the way the app starts one |

`ServerViewModel` and `MainViewModel` take a data folder and start nothing until `Activate()`, so a
test can own one without touching `%APPDATA%`, Playit or the network. Tests never call `Activate()`.
`ServerModsView` cannot be rendered headless (the icon font), so its bindings are checked by reading
the `.axaml` and reflecting against the view model — see `MissingDependencyPanelTests`.

## Code style

The whole repository is written in one style, and most of it is **applied for you**: `.editorconfig`
at the root holds the formatting and naming rules, and Visual Studio, Rider and VS Code read it
without any setup. Before opening a pull request:

```powershell
dotnet format McServerLauncher.sln
```

That leaves nothing to argue about in review. `.gitattributes` settles line endings the same way —
the repository stores LF and hands your working copy whatever your platform wants — so a Windows and
a Linux contributor never produce a diff where every line changed and nothing did.

The pull-request template repeats the checklist, so nothing here has to be remembered at the moment
it matters. The rules below are the ones worth knowing by heart, and the few a tool cannot check.

### Naming

| Kind | Style | Example |
|---|---|---|
| Types, methods, properties, events | `PascalCase` | `ServerProcessManager`, `EnsureJavaAsync` |
| Private instance fields | `_camelCase` | `private readonly ServerConfig _config;` |
| Private **static** fields and `const` | `PascalCase`, no underscore | `private static readonly HttpClient Http` |
| Locals and parameters | `camelCase` | `var levelName = …` |
| Interfaces / type parameters | `IPascalCase` / `TPascalCase` | `IProgress<string>`, `TResult` |

The underscore is the point of the first two rows: it is how you tell per-instance state from
everything else without scrolling, which is also why a `static` field does **not** get one.

**Async methods end in `Async`.** The one exception is a `[RelayCommand]` method, which is named
after the button (`private async Task Start()` → `StartCommand`); the toolkit generates the command
from that name, and `StartAsyncCommand` reads worse everywhere it is bound.

Names describe *what the thing is for*, not what it is made of: `CrossplayService`, not
`GeyserHelper`. A name that needs a comment to be understood is the comment's fault half the time and
the name's fault the other half — prefer fixing the name.

### Declaring state

- A class opens with its collaborators, `private readonly` and initialised inline:
  `private readonly ModrinthService _modrinth = new();`. That block is where the reader finds out
  what the class is made of, which is why **primary constructors are not used** here — they hide it
  behind a parameter list.
- Bindable state is `[ObservableProperty] private string _searchQuery = string.Empty;` and nothing
  else. Never a hand-written `OnPropertyChanged` pair.
- Anything derived is an expression-bodied property: `public bool UpdateAvailable => Update is not null;`
- **A persisted model that is written while it is on screen is observable.** `ServerConfig` and
  `NotificationSettings` derive from `ObservableObject`, and a property added to either goes in as
  `[ObservableProperty] private T _foo;` like anywhere else. It does not change what is written to
  disk, and `ServerConfigFormatTests` is there to prove that stays true. `AppSettings` is the
  exception and stays plain: nothing binds to it, because `SettingsViewModel` wraps the fields it
  shows and raises their changes itself.
- **A new field on `ServerConfig` needs a row in `ServerConfigEffects`** — which view-model
  properties it feeds and what has to be redone, or a line saying why nothing on screen derives from
  it. `ServerConfigEffectsTests` fails until it is there, and the failure says what to write. This
  is not bureaucracy: a field left out shows the right answer until somebody edits that server, and
  the wrong one from then until the app is restarted.
- `var` when the type is already on the line (`var view = new ServerSettingsView(…)`), the type spelled
  out when it is not.
- **A constructor assembles; `Activate()` starts.** Nothing that polls, opens a socket, subscribes to
  a shared singleton or goes to the network belongs in a constructor — it goes in `Activate()`, whose
  mirror is `ShutdownAsync()`, and both must be safe to call twice. `ServerViewModel` and
  `MainViewModel` are split this way, which is the only reason either can be built in a test.

### Layering

- Keep the **MVVM** split: logic in `Services/` (UI-free), bindable state and commands in
  `ViewModels/`, only thin code-behind in `Views/`, plain data in `Models/`.
- **The arrows only point inwards, and `LayerTests` enforces it.** `Views` may use everything,
  `ViewModels` use `Services` and below, `Services` use `Models`, and `Models` use nothing but
  `Localization`. A view model takes no Avalonia control or file picker and makes no window; below the
  view models there is no Avalonia, except the pictures and colours of `Imaging/`. There are no
  exceptions listed: a view model that needs a window asks through an interface in `Shell` (`Dialogs`,
  `Window`, `Popups`), whose real one is in `Views/` and is connected in `AppShell`. A new folder of
  code has to be added to the test with what it may use. A value converter goes in `Converters/`, not in
  `ViewModels/`.
- **One job per class, and a class that grows a second one is split then, not later.** `ServerViewModel`
  reached 2,400 lines one small feature at a time, and none of them looked like the one to stop at. A new
  area of a screen gets a view model of its own, which the big one only makes and exposes as a property
  (`{Binding Tunnel.TunnelAddress}`); a rule goes in a plain class that a test can build alone. Before adding
  a job to `ServerViewModel`, `MainViewModel` or `ServerModsViewModel`, ask whose it is.
- **A piece does not know the class that made it.** What it needs from its owner comes in a small *host*: a
  record of delegates (`ConsoleHost`, `IdleHost`) or an interface when there is a lot of it
  (`IPlayerAdminHost`), with only what it uses. What it tells its owner is an event. Handing it the whole view
  model would split the file and leave the knot as it was, and no test could build one without the other.
- A colour decision is split in two: the hex strings in a UI-free class under `Services/`, the
  Avalonia brushes beside it in `ViewModels/` — `ConsoleColors`/`ConsolePalette`,
  `NotificationPalette`/`NotificationBrushes`, `ServerTypeCatalog`/`ServerTypeBrushes`. A colour that
  ends up in `settings.json` must not need a type that knows Avalonia exists: the ones a setting starts
  from are in `Models/DefaultColors`.
- **The four status colours (fine, info, warning, error) have one source.** In XAML they are the
  `Semantic*` brushes in `App.axaml`; in C# they are `NotificationPalette.Default*`. Do not type the hex
  again — the notices, panels, status dots and console lines are meant to say "something broke" in the
  same red. And **no emoji or tick and warning characters in interface text**: a mark is an icon
  (`FluentIcon`, `FluentIcons.Common.Icon`), a state is a colour and a word. `LocalizationTests` checks it.
- Styles that more than one view needs live in `Styles/Shared.axaml`, not in a view's own
  `<Window.Styles>`. **Give a shared style a name that means one thing:** two views once had a
  `Border.card` each, meaning two different things, and Avalonia kept them apart only because they
  were local — merging them would have silently restyled a view with nothing failing.
- **No absolute machine paths.** Use `Environment.GetFolderPath(...)`; per-user data lives under
  `%APPDATA%\McServerLauncher\`.

### Comments and documentation

- **Comments and identifiers are in English**, everywhere a contributor reads code:
  `McServerLauncher/` (including `.axaml`), `McServerLauncher.Tests/` and `.github/workflows/`.
  User-facing text is **not** hard-coded — it goes through the localization system (see below).
  The maintainer's own release and website scripts (`publish.ps1`, `installer/`, `tools/`,
  `web/_i18n/`) are still written in Spanish, comments and console output alike; they are the one
  documented exception, not a place to copy the habit from.
- Public types get an XML `///` summary, and so does any member whose contract is not obvious from
  its name. That is what powers the API Reference.
- A comment says **why**, not what. The ones worth writing here are the ones that record a decision
  and what happened without it — "Purpur publishes only an MD5, and here is why that is enough" is
  worth a paragraph; "// loop over the mods" is worth deleting.
- Wrap `///` blocks and prose at about **100 columns**, code at about **110**.

### Correctness rules learnt the hard way

Each of these is here because breaking it shipped a bug that no test caught at the time.

- **A failure must never read as good news.** When a lookup cannot be made, return `null` or a
  distinct state — never the empty result that also means "nothing to do". The update check said
  "everything is up to date" with no connection, and Modrinth answered upper-case hashes with an
  empty `200 OK`, so "Check for updates" never found anything for as long as it existed. Nobody
  reports good news. `UpdateCheckTests` pins the return type by reflection for exactly this reason.
- **One question, one definition.** When two places answer the same question, route both through
  one and add a test that fails if a second copy appears. It has drifted three times: tunnel
  matching (`PlayitApiService.Match`), the hashes sent to the store (`ModrinthService.ApiHashes`)
  and the dependencies a jar declares (`ContentManifest`). Each time only one copy learnt what was
  needed.
- **A new `.resx` key is used, and an unused one goes.** Add it to all five files with the code that
  asks for it. `LocalizationTests.EveryKeyIsAskedForSomewhere` fails on a key nothing names; the few that
  are looked up by building their name (`Cmd_`, `Console_Kind`, `MotdColor_`…) are listed in that test,
  each with where its name is put together.
- **Moving a property out of a view model is a change to the views.** They bind by name
  (`x:CompileBindings="False"`), so a property that moved compiles and shows nothing.
  `ViewBindingPathTests` reads every `{Binding}` in the views, follows the data context the way Avalonia
  does and fails on a name its view model no longer has; add a view to its list when you add one.
- **Moving or renaming a view, or a member of a view model, can break the two recorders.**
  `promo/recorder` (the videos) and `tools/media-recorder` (the README's GIFs) open the real views from outside
  the solution, so neither the tests nor CI build them, and the mods scene of the first stayed broken without
  anybody knowing. Build them: `dotnet build promo/recorder -c Release` and
  `dotnet build tools/media-recorder -c Release`.
- **A test for a fix has to fail against the old code.** Check it — put the old file back for a
  moment (`git show HEAD:<path>`, or a second worktree), run the test, watch it go red. Not with
  `git stash`: the stash list is shared by every worktree. A test that passes either way proves
  nothing, and it is easy to write one.
- **Read what the loader reads.** Mods carry other mods inside themselves (`META-INF/jars/`,
  `META-INF/jarjar/`), and the loaders bundle libraries of their own (`mixinextras`). Anything that
  decides what is installed has to see both, or it reports as missing what the server loads fine.
- **Embedded resources with dotted names need `WithCulture=false` and a `LogicalName`.** MSBuild
  infers a culture from the segments of a file name, `sh` is a real one, and
  `install-mods-unix.sh.in` silently went to a satellite assembly while the build stayed green.
- **State that must survive a rebuild cannot live in what gets rebuilt.** The Mods tab rebuilds its
  rows from disk after every update, toggle and delete, and the updates a check found lived on the
  rows — so updating one mod made the buttons on all the others vanish. Keep such state in the view
  model and hand it back to each new row.
- **A JVM option the app adds is gated by the Java version.** An option the JVM does not recognise
  stops it from starting at all, which is worse than any warning it was meant to silence. See
  `JavaServerArguments.ImpliedJvmFlags`, and never override what the user put in their extra arguments.
  The same goes for the memory flags and for `-javaagent`: `MemoryProfile` gives each only to the Java
  that knows it, `GcLogging` only when its folder could be made, and `MemoryAgent` only when its jar is
  in place and this Java has not refused it before.
- **Read a server's console from the start of the message, after removing its colours.** Every detector
  anchors on what follows the log prefix (a player can type anything into the chat), and Paper wraps join
  and leave lines in ANSI escapes even on a pipe, so a name that begins with one is not a name: players
  joined and the app never saw them. `AnsiEscapes.Strip` runs once where the output enters
  (`ServerProcessManager`); nothing downstream should ever see an escape. "The start of the message" is
  what `ConsoleLineClassifier.MessageBody` returns, never a cut of your own at `]: `: Minecraft 26.3 began
  logging system messages as `System chat: Alice joined the game`, and that one method is where the
  prefix is removed. A detector that cut the line itself would have stopped working on 26.3 alone. When
  a new Minecraft version comes out, read a real console of it before trusting the detectors.
- **A side record never takes the app down.** The server's output arrives on its own thread, and an
  exception nobody catches there ends the launcher while the Java process keeps running with the port
  taken. The player history wrote to disk on that thread with nothing around it, so a full disk or a
  file held by an antivirus killed the app. Whatever a console line feeds that is not the console
  itself (history, statistics, notifications) survives its own failures and says so once in the log
  (`PlayerEventLog.TryAppend`, `PlayerHistoryViewModel.OnServerLine`).
- **A name rule has two readers: the log and the keyboard.** What the server prints can contain names the
  owner could never type: Floodgate logs a Bedrock player as `.Steve`, and a rule written for Java names
  dropped them from the player list, so a server with only Bedrock players looked empty and the idle
  timer stopped it. Reading the log goes through `PlayerNames.IsOnServer`; anything that makes a
  profile or a path from typed text stays on `PlayerNames.IsValid`. The dot is only Floodgate's
  default: the owner can change `username-prefix`, so `IsOnServer` takes the server's own prefix
  (`FloodgateConfig.ReadUsernamePrefix`, kept by `ServerPlayersViewModel.FloodgatePrefix`), and every detector
  that reads a name carries it as its last argument — pass it on, never leave the default in code that
  knows which server it is reading. A prefix is accepted only if it is made of
  `PlayerNames.PrefixCharacters`, chosen for what they cannot do in a command, a path or the chat
  detector; anything that keeps names across servers checks the shape with `PlayerNames.IsStorable` and
  names files with `PlayerNames.FileKey`.
- **Fix a format with a line from a real server.** The speed probe's parsers were first written from
  memory of what spark prints, and a real run showed it prints two decimals in some lines and one in
  others, a mangled `[⚡]` on Windows, and the decimal comma of a Spanish machine. Capture the output,
  put the lines in the test, and run the code against a live server before calling it done.
- **Read the network through `AppHttp`, never with `GetStringAsync`, `ReadAsStringAsync` or
  `ReadFromJsonAsync`.** They buffer whatever the server sends and wait for ever if it goes quiet after
  the headers (`HttpClient.Timeout` stops counting then). `AppHttp.GetStringCappedAsync`,
  `ReadCappedStringAsync` and `ReadJsonCappedAsync` cap the size and give up after 30 s of silence, and
  `AtomicDownload.ToFileAsync` does the same for files; send a download with `ResponseHeadersRead`. A
  test fails if one of the three is called anywhere else.
- **A link that comes out of an API response is downloaded only from a host listed in `TrustedHosts`,
  and a file name from one is joined with `AtomicDownload.PathIn`.** Call
  `AppHttp.RequireAllowedUrl(url, TrustedHosts.X)` before the request and `RequireAllowedFinalUrl` on the
  response (a redirect can leave the host); a new source gets its own entry in `TrustedHosts`, not a
  literal at the call site. Ask for the extension you expect, `PathIn(folder, name, ".jar")`: it also
  refuses `NUL.jar`, `x.jar:stream` and a trailing dot, which Windows would not store as written.
- **The memory agent is built with `agent/build.py`, never with the JDK's `jar`.** `jar` writes a
  `Created-By` line with its own version, so two machines give two jars; the script writes a
  deterministic zip, and `agent.yml` plus a test fail if the committed jar and its SHA-256 stop matching
  what the source builds to. After changing `agent/src/`, run it and commit both files.
- **The translated web pages are generated and committed: run `python web/_i18n/build.py` after touching
  `web/index.html`, `web/_i18n/strings.json`, `web/assets/site.js` or `site.css`.** The script writes
  `web/en`, `de`, `fr`, `pt`, the guides and the `?v=` hash of every fingerprinted file; a `web-pages`
  job in `tests.yml` regenerates them on a clean checkout and fails on any difference, so a source
  edited without the generator cannot reach `main`. The simulation of the app on the landing takes its texts from
  the app: at every release, and when a screen it shows changes, run `python web/_tools/demo_assets.py` first
  ([visibility](visibility.md), *The simulation of the app*).
- **The architecture diagrams are generated from `docs/diagrams/diagrams.json`.** It holds both languages
  and, for every step, the file and the text of the code it stands for. When a change moves or renames that
  code, or changes what a flow sends or receives, edit the file, run `python docs/diagrams/build.py` and
  commit `docs/diagrams/img/`. `DiagramReferenceTests` fails when a reference is gone, and the `diagrams`
  job in `tests.yml` when the images differ from a fresh build. The test cannot tell that a flow now does
  something else: that is on whoever changes it. The interactive pages are built on deploy.
- **A fake that tests share must hand out copies.** `FakeBackupHost.Lines` was the live list, and a test
  that enumerated it while a copy was still reporting progress failed now and then with "Collection was
  modified". A property that a test reads while the code under test is still writing returns a snapshot.
- **Whatever reads or replaces the world holds it from beginning to end.** Backups, restores, and
  starting or stopping the JVM all go through `BackupCoordinator`'s one gate, and each holds it for
  the whole operation, not only for "the backup" part. Taking it only around the zip let Stop send
  `stop` into a copy still being read, and let a restore run under a server that woke meanwhile.
- **An exception's own message is never shown.** It is written for developers, in English or the
  system's language, with paths and codes in it, and it used to appear in the middle of Spanish
  sentences in about fifty places. Throw a `UserFacingException` when the message is a sentence from
  the .resx files, and show any failure with `ErrorMessages.Describe(ex)`, which logs the details.
  `ErrorMessagesTests` fails on an `ex.Message` that is not going to the log.
- **What edits a copy follows the original, and saves it last.** The settings page edits a copy of
  the server's config. It used to read the original once — so a switch the app turned back off stayed
  on, and saving it was no change — and copied its fields over the original before writing the files
  they go with, so a file that failed left the server half changed. Take in what changes outside
  unless the user edited it, and change the original only once everything else is on disk.
- **Scripts written for players.** Logic in a `.in` template, every visible line in the .resx files,
  and a placeholder always replaced by a whole finished message — never a format string. Line
  endings are per file (`.sh` LF, `.bat` CRLF), no BOM anywhere, and every `choice` in a `.bat`
  carries `/t` and `/d`, because batch cannot tell whether anyone is there to press a key.

## Commits, pull requests and issues

Everything written about a change follows one shape, so that `git log` reads as a history of
decisions rather than a list of edits. It is **Conventional Commits, in English** (commits made
before this rule are in Spanish and stay as they are):

```
type(scope): what changes, told the way you would tell someone

What happened before, and why it was a real problem. What it does now. Why this
way and not the other, with what was rejected.

Closes #12
```

Run this once and git will open that shape for you, with the rules as comments:

```powershell
git config commit.template .gitmessage
```

### The subject line

In English, lower case, no full stop, about **70 characters** (90 is the ceiling). It describes the
**problem or the result, not the mechanism** — the diff already says which lines moved:

| | |
|---|---|
| **Good** | `fix(bedrock): the port that did not show up, and the tunnels that overwrote each other` |
| **Bad** | `fix(bedrock): change PickBedrockPort to use accountTunnels` |

Two related things join with `, and`. If they will not fit in one sentence, they are two commits.

### Types

| Type | For |
|---|---|
| `feat` | A new thing the user can do |
| `fix` | Behaviour that was wrong |
| `seg` | Security: verifying, sanitising, bounding, encrypting |
| `perf` | Faster or cheaper, same behaviour |
| `refactor` | Same behaviour, better shape |
| `docs` | Documentation — the `.md` files, the `///` comments, the website |
| `test` | Tests, and only tests |
| `ci` | GitHub Actions workflows and packaging |
| `chore` | Dependencies, tooling, tidying |
| `release` | Always `release: X.Y.Z`, no scope |

`seg` is deliberately its own type rather than a flavour of `fix`. This app downloads and executes
code on the user's machine, so "what have we changed about that since the last audit?" is a question
somebody asks periodically — and it has to be answerable from `git log --grep '^seg'` rather than by
reading four hundred commits. How an audit is done, how long it has been since the last one, and
what each one found: [Code audits](auditing.md).

### Scopes

The feature area, in English, optional. Use one that already exists before inventing one, and use
**one spelling per concept** — the history has both `notif` and `notificaciones`, which is exactly
what this list is for:

`console` · `mods` · `store` · `players` · `server` · `types` · `crossplay` · `bedrock` ·
`playit` · `java` · `paper` · `forge` · `fabric` · `ports` · `backups` · `notifications` · `colours` ·
`updates` · `news` · `settings` · `names` · `security` · `data` · `ui` · `web` · `tests` ·
`ci` · `release` · `network` · `memory` · `wake` · `performance` · `discord`

Adding one that will recur? Add it to this list in the same commit.

### The body

In English, wrapped at **80 columns**, and expected on anything that is not trivial. Write what a
`git blame` two years from now needs and cannot get from the diff: what the old behaviour was, why
it was a real problem, and what you rejected on the way. The existing history is the reference —
`git show bf6453a` is a good one to read before writing your first.

Footers are `Closes #12`, `Refs #12`, or `BREAKING CHANGE:` with what breaks and what to do about it.

### Pull requests

- **Title and description are written in English. Always.** Whatever language the issue, the commits
  or the conversation were in — a pull request has to be readable by anyone who follows the project,
  and that includes AI assistants, who have to follow the same rule. Commit messages follow the
  same rule.
- **The title has the shape of a commit subject** — same types and scopes:
  `feat(wake): a Bedrock player now wakes the server too`.
  `.github/pull_request_template.md` fills in the rest, including the checklist.
- The description is the body of the commit you would have written for the whole branch.
- One idea per pull request. The merge commit is `Merge pull request #N from ...`, with the title as
  its body, so the title is the line that stays in `git log`.
- The pull requests opened before this rule were translated afterwards; the merge commits already in
  the history keep their original wording.

### No AI attribution

Using an assistant is fine; signing the work with it is not. No `Co-Authored-By` trailer for an
assistant or a model, no "Generated with ..." footer, session link or model name, in commits, pull
requests, issues, comments, release notes, code or documentation. Claude Code has this switched off in
`.claude/settings.json`; with other tools, turn their attribution off or remove it before pushing.

### Issues

Opening one goes through a form (`.github/ISSUE_TEMPLATE/`), one for a bug and one for a proposal,
each in Spanish and in English. **The title is free**: whoever opens the issue writes a short, plain
one, with no `type(scope):` prefix. Whoever triages it gives it the repository's shape
(`fix(scope): ...`, `feat(scope): ...`) before working on it, so that `git log` and the audits find it.
The forms ask for as little as possible: one required box, and the rest optional.

An idea that is worth keeping but is not planned for now is **parked**: label `parked`, closed as
*not planned*, with a comment that says why and what would make it worth doing. It leaves the open
list without being lost, and reopening it is one click (`label:parked` finds them all).

"Report a bug" in the app's About screen opens the bug form with the version and the operating system
already filled in (`AppLinks.NewBugReport`); nothing else is added, and nothing is sent until the
person presses "Submit new issue". A test checks that the address names a form and fields that exist.

**Write in English or Spanish, whichever you prefer** — both get read. What the project itself
publishes is in English, because the whole community reads it: the issues the maintainer or an
assistant opens, replies, labels and their descriptions, the project board and the saved issue views.
The findings of every [audit](auditing.md#publishing) are published as issues for the same reason.

A **security problem is never a public issue.** [`SECURITY.md`](https://github.com/JuanP-G/MC-ServerLauncher/blob/main/SECURITY.md)
explains the private channel and lists the trade-offs that are already known, so you can tell a
finding from a documented decision.

## Documentation is part of the change

This repository treats the documentation as part of the change, not as follow-up work:

- A new or changed **feature** → both `README.md` and `README.es.md`.
- A new **service, flow or folder** → both `docs/articles/architecture.md` and `architecture.es.md`.
- A new **convention or workflow** → this file and `contributing.es.md`, and
  `.github/copilot-instructions.md` and `CLAUDE.md` so AI assistants suggest the same thing a
  reviewer would ask for.
- A new **user-facing string** → all five `.resx` files (a test enforces this one).
- A change in **how the app looks** → the two places that show the app, in the same pull request:
  1. The **GIFs and screenshots of the README** that show it, recorded again: `docs/media/en` and `docs/media/es`,
     and `docs/screenshots`.
  2. The **simulation on the website**: `web/assets/demo/demo.js` and `demo.css` by hand, then
     `python web/_tools/demo_assets.py` and `python web/_i18n/build.py`
     ([visibility](visibility.md), *The simulation of the app*).

  `python tools/visual-docs/check.py` says which pictures show each view you changed, and the
  `visual-docs.yml` workflow runs it on every pull request and fails when one of the two is missing. It only
  sees that a view (`.axaml`) changed, so when nothing looks different, say why in the description, one line each:
  `No new GIF: <why>` and `No demo change: <why>`. A new view goes in the table of that script. A change of look
  that comes from C# and not from a view is not detected: that one is on whoever makes it.

The English and Spanish pages are the same document twice. Updating one and not the other is how a
reader ends up trusting a page that is quietly a version behind.

**No emoji in documentation.** Not in headings, lists, tables, issue forms or commit messages. Mark
a state with a word in bold (**Works**, **No**), and when a page needs something visual use the
line icons in `docs/media/icons/` (24 px, `#2da44e`), the way the feature grid in `README.md` does.

## How-to recipes

### Add a language
1. Copy `Resources/Strings.resx` to `Resources/Strings.<code>.resx` (e.g. `Strings.it.resx`) and
   translate every `<value>`.
2. Add the code to `<SatelliteResourceLanguages>` in `McServerLauncher.csproj`.
3. Add it to the `Languages` list in `MainViewModel` so it shows in the sidebar selector.

### Add a translatable text
1. Add the same `<data name="MyKey">` entry to **all five** `.resx` files with the translation.
2. Use it from XAML as `{loc:Loc MyKey}`, or from code as `Localizer.Get("MyKey")`
   (use `Localizer.Format("MyKey", arg)` when it has `{0}` placeholders).

### Add a `server.properties` setting to a server's settings
1. Add the control + label/description to the page it belongs to under `Views/ServerSettings`
   (`GameSection`, `WorldSection`, `NetworkSection`…), as a `DockPanel.setting` with the control in
   the `ctl` class.
2. Tie it to its key in the page's constructor with `PropertyBindings` (`Toggle`, `Number`,
   `Choice`) and add the key to that page's row in `ServerSettingsPages.All`. Save writes it through
   `ServerPropertiesService.Update`, which preserves the rest of the file, comments and order.

### Add a server type
1. One row in `Services/ServerTypeCatalog.cs`: display name, family (plugins / mods / neither), badge
   colour and its `CrossplayLevel`. The picker, the badges, the store, the content folder and the
   crossplay rules all read from that table.
2. One branch in `Services/ServerJarInstaller.cs`, which is the single place that knows how each type
   is obtained. The new-server panel and the Type and version page of a server's settings both call it.
3. Add the type's description key to the five `.resx` files (the line under its name in the picker).
4. **Never renumber the `ServerType` enum.** `servers.json` stores it as an integer, so moving a
   member reinterprets every server already saved on every machine. New types go on the end.
5. **A type that is not Java** (Pumpkin is the first) sets `Native` on its row, and what is about Java
   asks `ServerTypeCatalog.IsNative`. Its console goes through a normaliser of its own
   (`PumpkinConsole`) into the shape the detectors already read, written from lines captured from the
   real server; where the format cannot be recognised, `ServerProcessManager.PlayerTrackingReliable`
   must be false, so that the idle shutdown never stops a server it cannot see into. A type whose own
   project calls it unfinished sets `Experimental`.

> Resist adding a `switch` on `ServerType` anywhere else. Six of them is what the catalogue replaced,
> and a type present in five of the six looked right and behaved as something else.

### Adapt the app to a new Playit agent
**Every stable agent Playit publishes is adapted to, and the ones before it keep working.** People update
Playit when they want to, or never: whichever version somebody has installed, the app has to connect to it and
show its tunnels.

1. The `playit-agent-watch` workflow opens an issue for each new version, with the steps to follow. Do not
   leave it for later: Playit's own installer hands that version out from the first day.
2. There are two agents, and both have to work: **the one the app downloads** (`PlayitAgentRunner`, pinned
   to one version and its hashes) and **the one the user installed** (`PlayitInstalledAgent`,
   `PlayitManager`, `PlayitKeys`), which can be any version.
3. Look for what changed in where the key is kept and who can read it, the names of the service, the pipe and
   the socket, and `IPC_VERSION`. The app answers an installed agent **in the version it greets with**, never
   only in the newest one.
4. Add the new version's lines, captured from the real agent, to `PlayitInstalledAgentTests` and
   `PlayitAgentIpcTests`, and **leave the older versions' lines there**: they are what fails when an old agent
   stops being understood.
5. Try it with the new agent and with an older one of each protocol the app speaks (today 1.x, protocol 2,
   and 2.x, protocol 3): its state, its tunnels and their addresses. Write in the pull request which
   versions were tried and on which system.
6. Something an agent does not offer is said on its card; it is never shown as "Playit is not installed" or
   "no tunnel".

The only reason to stop supporting a version is **a serious security hole in it**. Then the app says so and
asks to update Playit, instead of just failing, and the release notes tell it. If the hole can be exploited
in our app today, it goes through `SECURITY.md` first.

### Add a new screen, page or service
- **UI goes inside the window, never in a new `Window`.** A part of a server's settings is a page
  under `Views/ServerSettings` implementing `IServerSettingsSection`, editing the
  `ServerSettingsDraft`; a bigger flow is a panel the detail area hosts, like `NewServerView` and
  `ServerSettingsView`. Ask for confirmation in place (the player-history button in
  `AdvancedSection` turns into the question) rather than with `MessageBox`. Localize every text with
  `{loc:Loc ...}`. A few windows remain from before (`PlayitApiKeyDialog`, `DeleteServerDialog`,
  `MissingDependenciesDialog`, `MessageBox`) and are being moved in; do not add to them.
  `BlockedLaunchWindow` is not one of them: it is shown when there is no main window to put it in.
- **View model:** a new area gets one of its own, with a host for what it needs from its owner (see
  [Layering](#layering)). It asks for a dialog, the clipboard or a pop-up through `Shell`, and takes the
  interface as an optional last argument if its tests need a fake. Add the view to `ViewBindingPathTests`.
- **Service:** add a focused class in `Services/`, keep it UI-free, and make it in the class whose job needs
  it, which is seldom the biggest one.

### Record the README's GIFs
One command records a scene in English and Spanish:

```powershell
python tools/media-recorder/record.py tour
```

It takes several scenes, or `all`, and needs the .NET 10 SDK, Python 3 and Pillow (`pip install Pillow`). It
drives the real window with a simulated mouse and keyboard and shows nothing on screen.

1. Record the scene. The result goes to `tools/media-recorder/out/en` and `out/es`, which git ignores.
2. **Look at it**: beside each GIF there is a `.sheet.png` with its frames. A scene can finish and still show the
   wrong thing.
3. Run `python tools/media-recorder/record.py --publish tour`, which records nothing: it copies what you have just
   looked at over the pictures of the README. Commit those.
   Publish only the scenes whose screen has changed: every GIF adds its weight to the repository for good.

| Scene | What it makes |
|---|---|
| `tour`, `create`, `world`, `internet`, `network`, `mods`, `console`, `chat`, `backups`, `update`, `invite` | The GIF of that name in `docs/media/en` and `docs/media/es` |
| `screenshots` | `main.png`, `players.png`, `player-profile.png`, `player-blocks.png`, `mods-plugins.png`, `new-server.png` and `settings.png` of `docs/screenshots`, which are in English |
| `views` | Every section at rest, to look at them quickly. Not published |

`install.gif` and the `modpack-*.png` have no scene yet: they were captured another way.

The website has a still copy of `main.png`, shown until its simulation loads and in the picture of a shared link. After
publishing a new `main.png`, run `python web/_tools/app_screenshot.py`, `python web/_tools/og_images.py` and
`python web/_i18n/build.py`.

- **It does not touch the data of whoever runs it.** Each recording has a temporary home that is deleted at the
  end, and the recorder refuses to start if the app would use a folder outside it. The servers and the Playit
  account are made up. So are the players: they are called as the game's own skins and take their faces from
  `web/_tools/mc-src/faces.png`, because the real ones would be those of whoever has that name. What a profile
  shows is made up in `Play.cs`, with the pictures of the game that the website's simulation already has.
- **`tour`, `mods`, `create`, `world`, `internet`, `network`, `screenshots` and `views` use the Internet**: the store, the
  list of Minecraft versions and the ping to Playit are the real ones of that moment, measured from that computer.
- The window is loaded without its own code, which would open the real data. What that code does has to be
  repeated in `Program.cs` when a scene needs it, like the greyed rest of a command in the console.
- For something that moves faster than a frame every 100 ms, like a message arriving in the chat, call `rec.Follow()`
  right after starting it.
- A scene is a method in `Program.cs`, its name in the `switch` there and in `GIFS` in `record.py`. When it says
  that a member is no longer in the app, that member was renamed: update the recorder.

### Release a new version
1. Bump `<Version>` in `McServerLauncher/McServerLauncher.csproj` — that's the **single source of
   truth**. `publish.ps1` reads it and passes it to Inno Setup. Keep the `.iss` fallback
   `MyAppVersion` aligned only so a direct/manual Inno Setup build doesn't produce a stale filename.
2. Add a **what's-new** entry so the What's new section has something to show after the update:
   - The notes go in `Resources/Releases/X.Y.Z.json`, written as articles (what changed, who it is
     for, and for each file what, how and why). The format and the checklist are in
     [Release notes](release-notes.md).
   - A new tuple at the top of `Entries` in `Services/Changelog.cs` (newest first), with `null` as
     the key: `(new Version(1, 24, 0), null)`. Every release, the old ones too, has its own file.
3. Run `publish.ps1`. It publishes the self-contained `win-x64` build, builds the Inno Setup installer
   in `dist/`, writes `dist/SHA256SUMS.txt` next to it, **and** signs the installer
   (`dist/…Setup-X.Y.Z.exe.sig2`; it asks for the signing key's password). Without the key it warns
   and skips the signature — see [Signed updates](signing.md).
   If the publish or the installer build fails it stops there, and a previous installer of the same
   version is deleted before building, so what is left in `dist/` is never an old one.
   The user chooses the install folder and it can hold other files, so the installer never clears it:
   do not add an `[InstallDelete]` section to the `.iss`. It records in the registry the files it wrote,
   and the next update removes only those it no longer ships.
4. Create the release with **all three** assets and **bilingual** notes:
   - Title it `MC Server Launcher X.Y.Z — Spanish / English`: the website's version list shows the half of
     its language. Add the German, French and Brazilian Portuguese titles to `web/_i18n/releases.json`,
     run `python web/_i18n/build.py` and commit; until then those pages show the English one.
   ```powershell
   gh release create vX.Y.Z dist/MC-ServerLauncher-Setup-X.Y.Z.exe dist/SHA256SUMS.txt dist/MC-ServerLauncher-Setup-X.Y.Z.exe.sig2
   ```
   - The in-app updater looks for the `.exe` asset (so always attach it), for
     `SHA256SUMS.txt`, which it uses to verify the installer before running it
     (`UpdateService.CheckAsync`), **and** for the `.sig2`, which proves the publisher made it.
     Both checks are **mandatory**: without either file the updater refuses the silent install and
     just opens the release page — so never skip them.
> **Before changing how versions are numbered, check what the installed version can parse.** A
> release whose tag has a shape older clients do not understand is invisible to them, however
> correct the new code is — and the code that understands it ships *inside* that release. It has
> happened twice: pre-releases were invisible before 1.10.1, and four-number tags before 1.10.3.1,
> because in both cases `UpdateService` had to change to see them. The first release of a new shape
> always has to be handed over by hand; say so instead of promising an automatic update.

> **Numbering.** A beta carries a fourth number that extends the stable it follows: after `1.10.3`
> come `1.10.3.1`, `1.10.3.2`, and the finished work ships as the next stable (`1.11.0`). It is that
> way round on purpose — numbering betas after the version they lead *to* would make the stable sort
> below its own betas, stranding everyone who tested them.

5. **For a beta**, publish it as a pre-release from its branch instead:
   ```powershell
   gh release create vX.Y.Z --prerelease --target <branch> dist/MC-ServerLauncher-Setup-X.Y.Z.exe dist/SHA256SUMS.txt
   ```
   GitHub leaves pre-releases out of `/releases/latest`, so people on the stable line are never pushed onto one.
   From 1.10.1 the updater reads the release *list* instead, which is what makes a beta reachable at all — and it
   says it is a beta before the Update button is pressed. Anything older than 1.10.1 cannot see betas at all, so
   a first beta after a stable has to be handed over by hand.
6. Publishing the release automatically triggers the **Linux** (`release-linux.yml`) and **macOS**
   (`release-macos.yml`) workflows, which build and attach the `.AppImage` and the two `.dmg`s. Don't
   upload those by hand — just wait for the workflows to finish.
   Re-running one by hand builds from the tag and will not replace a package that is already signed
   (see [Signed updates](signing.md)).
7. **Then sign them**: `tools\signing\sign-release.ps1 -Tag vX.Y.Z`. The workflows cannot — the key
   must not live on GitHub — so this script waits for the packages, checks each against its
   `.sha256`, signs them with your local key and uploads the `.sig2` files. Until it has run,
   Linux and macOS users who press Update are sent to the release page instead.
8. **Renew the notices file**: run `tools\signing\sign-news.ps1` (raise `seq` first) and publish
   `web/news.json` with its `.sig`, so it never expires (see *Publish an announcement*). Even with nothing to
   announce.
9. **Send the version to winget** (stable releases only). It goes last because winget downloads the installer
   from the release, so the release has to be public:
   - Copy the newest folder of `installer/winget/manifests/j/JuanP-G/MC-ServerLauncher/` to one named `X.Y.Z` and
     change, in its three files, `PackageVersion`, `InstallerUrl`, `InstallerSha256` (the installer's line in
     `SHA256SUMS.txt`), `ReleaseNotesUrl` and `PrivacyUrl`. That last one points at **line numbers** of the README
     of that tag: find where the **Privacy** paragraph starts and ends there, because they move with every edit.
   - Leave `ProductCode` as it is, with its two closing braces: it is the key the installer registers, and
     `InstallerScriptTests` checks it.
   - Check it with `winget validate --manifest <folder>`, and commit the folder here in a pull request.
   - Copy the same folder into a branch of your fork of
     [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs), at the same path, and open a pull request there.
   - Once it is merged and published, `winget show JuanP-G.MC-ServerLauncher` must say `X.Y.Z`.

### Publish an announcement
A notice for every installed app (an outage of Playit, a security matter, a tip) goes in `web/news.json`,
signed. The whole reference is [Announcements](announcements.md); the short version:
1. Edit `web/news.json` and raise `seq`. **LF** line ends and no BOM (`.gitattributes` marks the file
   `-text`, and the script refuses a file with CR: a signature made over a CRLF copy would not verify over
   the LF that is published).
   An incident or a security notice needs `until`; a resolved one needs `resolvedAt`. A tip without `until` ends 60 days after `from`. Write the text in the
   five languages (`es`, `en`, `de`, `fr`, `pt`) or at least in `en`, which is the fallback.
2. Run `.\tools\signing\sign-news.ps1`. It asks for the signing key's password and writes
   `web/news.json.sig`. It also writes `expires` (60 days from now): the file stops vouching that it is the
   latest after that, and the app says the list is out of date, so **sign again before it** (raising `seq`; every
   release is a good moment), even with nothing new to say. Without the key, stop here: a notice cannot be
   published unsigned, the app would reject it.
3. Open a pull request with both files. When it is merged, check that the website and GitHub Pages serve
   the same bytes and that the signature verifies by hand (see [Signed updates](signing.md)).
4. To end an incident, mark it `resolved` (do not delete it) and sign again.

A notice that links outside the app's list of hosts points at a jump page, `web/go/<name>/`, published
before the notice is signed (see *Linking somewhere else* in [Announcements](announcements.md)).

## Documentation site (GitHub Pages)

The API Reference + these articles are published automatically to GitHub Pages by
`.github/workflows/docs.yml` on every push to `main`. The site is generated with **DocFX** from the
`///` comments and the markdown in `docs/`.

> **One-time setup by the repo owner:** enable Pages in **Settings → Pages → Source: “GitHub
> Actions”**. After that, every push updates the site automatically.
