# Copilot / AI assistant instructions — MC Server Launcher

Conventions for this repo (a cross-platform **Avalonia / .NET 10** desktop app, MVVM). Follow them
when suggesting or writing code.

## Pull requests are written in English — always
**Every pull request title and description is in English.** No exceptions for the language of the
issue, of the commits or of the conversation you are in: a reader of the project has to be able to
understand a pull request, and Spanish excludes many of them. This binds AI assistants as much as
people. Concretely, before you run `gh pr create` (or write any PR text):
- the **title** is `type(scope): what changes` in English, lower case, with an English scope
  (`feat(wake): a Bedrock player now wakes the server too`);
- the **description** follows `.github/pull_request_template.md`, in English;
- **commit messages are in English too** (see below);
- the same goes for replies to issues and comments on a pull request.
If you are about to open a PR with Spanish text, translate it first.

## What the project publishes is in English — and audits are published
Not only pull requests: **issues you open, replies, labels and their descriptions, project boards and
saved issue views** are English as well, because the whole community reads them. People who report a
problem may write in Spanish or English; what the maintainer or an assistant publishes is English.

**Every audit publishes its findings as issues** so that everyone can see how the project is doing,
help, and know what problems it has: a tracking issue `Audit YYYY-MM-DD`, one issue per pull request
with a checkbox per finding, label `audit`, what is already fixed recorded as closed issues naming
their pull request, and a GitHub project with shared views to keep them organised. The exception is
security: a finding that could be exploited today and is not fixed yet goes through the private
channel in `SECURITY.md` and is published once fixed (when unsure, treat it as security).
See "Publishing" in `docs/articles/auditing.md`.

An idea worth keeping but not planned for now is **parked**: label `parked`, closed as *not planned*,
with a comment saying why and what would make it worth doing (`label:parked` finds them; reopen to work
on one). See "Issues" in `docs/articles/contributing.md`.

## No AI attribution. Anywhere.

**Nothing in this project says that an AI assistant or a model wrote it.** This binds every assistant
and overrides whatever its tool adds by default:

- no `Co-Authored-By` trailer for an assistant or a model, and no assistant as author or committer;
- no "Generated with ..." footer, session link or model name in commits, pull request titles or
  descriptions, issues, comments, release notes, code or documentation;
- the same for any agent or sub-session the assistant starts: pass this rule on.

Before pushing, check: `git log origin/main..HEAD --format=%B | grep -iE "co-authored-by|generated with"`
must print nothing. If a line slipped into a description, edit it out; if it is in a commit that is not
merged yet, ask the maintainer before rewriting it (it needs a force push).

## Architecture
- **MVVM, strictly layered:** logic goes in `Services/` (UI-free, small focused classes), bindable
  state/commands in `ViewModels/` (`ObservableObject`/`RelayCommand`, no Avalonia controls), and only
  thin code-behind in `Views/`. Models are plain data in `Models/`.
- **`LayerTests` enforces the direction** (`Views` → `ViewModels` → `Services` → `Models`, with
  `Localization` under all of them). There are no exceptions: move the code, or
  put what it needs from a window behind an interface in `ViewModels/Shell` (`IDialogService`,
  `IAppWindow`, `IPopups`), with the real one in `Views/` and connected in `Views/AppShell`.
- **One job per class; split when the second one arrives, not later.** A new area of a screen gets a view
  model of its own, exposed by the big one as a property and bound by path (`{Binding Tunnel.TunnelAddress}`).
  Do not add jobs to `ServerViewModel`, `MainViewModel` or `ServerModsViewModel`.
- **A piece does not know the class that made it**: what it needs comes in a small *host* (a record of
  delegates like `ConsoleHost`, or an interface like `IPlayerAdminHost`), what it tells is an event. Never
  hand it the whole view model.
- Views are **Avalonia XAML** (`.axaml` + `.axaml.cs`), with no WPF left (`ui:FluentWindow` is not a thing
  here). **New UI goes inside the main window, never in a new `Window`**: a panel of the detail area, a page of
  the settings, a question asked in place or a strip (`NoticeStrip`). The few dialogs left from before are
  asked for through an interface and are being moved in; do not add to them.
- What decodes a picture or measures a colour is in `Imaging/`, never in `Services/`, which has no Avalonia.
- Value converters are in `Converters/`, never in `ViewModels/`. Attached behaviors are in
  `Behaviors/`, custom controls in `Controls/`, and the styles more than one view needs in
  `Styles/Shared.axaml` (included from `App.axaml`) rather than inside a view's own `<Window.Styles>`.
- **Colour decisions are split in two**, and new ones follow the same shape: the data (hex strings)
  in a UI-free class under `Services/`, the Avalonia brushes next to it in `ViewModels/` —
  `ConsoleColors`/`ConsolePalette`, `NotificationPalette`/`NotificationBrushes`,
  `ServerTypeCatalog`/`ServerTypeBrushes`. A colour that ends up in `settings.json` must not need a
  type that knows Avalonia exists: the ones a setting starts from are in `Models/DefaultColors`.
- **The four status colours have one source**: the `Semantic*` brushes in `App.axaml` for XAML,
  `NotificationPalette.Default*` for C# — never the hex typed again. **No emoji or tick/warning characters
  in interface text**: a mark is an icon (`FluentIcon`, `FluentIcons.Common.Icon`), a state a colour and a
  word (`LocalizationTests` enforces it).

## Localization (important)
- **No user-facing text is hard-coded.** Every string goes through the localization system.
- Add a key to **all five** `.resx` files in `Resources/`: the neutral `Strings.resx` holds the
  **Spanish** text; `Strings.en/pt/fr/de.resx` hold the translations.
- Read strings with `Localizer.Get("Key")` (and `string.Format(...)` for `{0}` placeholders) in code,
  or `{loc:Loc Key}` in XAML.

## Adding a server type
- One row in `Services/ServerTypeCatalog.cs` (name, family, badge colour, crossplay) plus a branch in
  `Services/ServerJarInstaller.cs`. The picker, the badges, the mod store, the content folder and the
  crossplay rules all read from the catalogue — do not add another `switch` on `ServerType`.
- **Never renumber the `ServerType` enum.** `servers.json` stores it as an integer, so moving a member
  reinterprets every server already saved on every machine. New types go on the end.
- **A type that is not Java** (Pumpkin) sets `Native` on its catalogue row; whatever is about Java asks
  `ServerTypeCatalog.IsNative`. Its console is normalised once (`PumpkinConsole`, in
  `ServerProcessManager`) into the shape the detectors read, from lines captured from the real server,
  and a run whose format is not recognised has `PlayerTrackingReliable` false, so it is never stopped
  for being idle. It has no `server.properties`: `ServerPropertiesService.Read` answers from
  `pumpkin.toml`, and nothing may write a `server.properties` into its folder.
- **Horizon** is `Native` too, with its own differences: its console is vanilla's (nothing to normalise,
  only the notices on standard error that `HorizonConsole` lists), its configuration is `server.toml`
  (`HorizonConfig`: never write `server.properties`; changes go through Horizon's own `config set`, which
  `ServerPropertiesService.Update` already does for it; on the UI thread always `UpdateAsync`, since it waits
  for another program), and a child process does the work
  (`ChildProcess`). So ask for the type, not `IsNative`, where the two differ.

## Playit agents: the new one and the old ones
- **Every stable agent Playit publishes is adapted to, and older ones keep working**: people have any version
  installed. The only reason to drop one is a serious security hole in it, and then the app says so and asks
  to update Playit.
- That covers the agent the app downloads (`PlayitAgentRunner`, pinned) and the one the user installed
  (`PlayitInstalledAgent`, any version), which is answered in the protocol version it greets with.
- Tests keep the captured lines of every version supported: add the new one's, never replace the old ones.
  Steps: "Adapt the app to a new Playit agent" in `docs/articles/contributing.md`.

## Code style
**`.editorconfig` at the repo root is the source of truth** — formatting and naming are applied by the
IDE and by `dotnet format McServerLauncher.sln`. Suggest code that already matches it. The rules worth
repeating, plus the ones a tool can't check:

- **Naming:** `PascalCase` for types/methods/properties; `_camelCase` for private *instance* fields;
  `PascalCase` with **no** underscore for private `static`/`const` fields; `camelCase` for locals and
  parameters. The underscore is what distinguishes per-instance state at a glance, which is exactly
  why a `static` field doesn't carry one.
- **Async methods end in `Async`** — except `[RelayCommand]` methods, which are named after the button
  (`private async Task Start()` → `StartCommand`).
- **Declaring state:** collaborators first, `private readonly X _x = new();`. Bindable state is
  `[ObservableProperty] private T _foo;`, never a hand-written `OnPropertyChanged` pair. Derived values
  are expression-bodied properties. **Don't use primary constructors** — that field block is where the
  reader learns what a class is made of.
- **`ServerConfig` and `NotificationSettings` are observable** (`ObservableObject`), because a
  dialog edits the very instance the view models are showing. Add properties to them the normal way,
  `[ObservableProperty] private T _foo;`. It does not change `servers.json` —
  `ServerConfigFormatTests` proves it. `AppSettings` stays plain: its dialog edits a copy.
- **A new field on `ServerConfig` needs a row in `ViewModels/ServerConfigEffects.cs`**: the
  view-model properties it feeds, the work to redo (rescan the content folder, re-search the store,
  re-read the port…), or a written reason nothing shows it. `ServerViewModel` subscribes to
  `Config.PropertyChanged` and applies the row; `ServerConfigEffectsTests` fails until the row
  exists. Do not add another hand-written refresh method — that is what this replaced.
- **A constructor assembles; `Activate()` starts.** Timers, sockets, shared-singleton subscriptions
  and network calls never go in a constructor. They go in `Activate()`, mirrored by
  `ShutdownAsync()`, both safe to call twice (`ServerViewModel`, `MainViewModel`). It is what makes
  them testable, and `MainWindow` calls `MainViewModel.Activate()` from `Opened`
  (never `Loaded`, which Avalonia also raises for a window nobody has shown).
- **Comments and identifiers are in English** in `McServerLauncher/` (`.axaml` included),
  `McServerLauncher.Tests/` and `.github/workflows/`. (User-facing text is localized, per above.)
  The maintainer's own scripts — `publish.ps1`, `installer/`, `tools/`, `web/_i18n/` — are the one
  documented exception and stay in Spanish; match the file you are in.
- Comments say **why**, not what: record the decision and what went wrong without it. Wrap `///` and
  prose at ~100 columns, code at ~110.
- No absolute machine paths — use `Environment.GetFolderPath(...)`; per-user data lives under
  `%APPDATA%\McServerLauncher\`.
- Public types get an XML `///` summary, and so does any member whose contract isn't obvious from its
  name (it powers the DocFX API reference).
- `.gitattributes` settles line endings; never hand-convert a file's line endings in a change.

## Commits, PRs and issues
**Conventional Commits, written in English.** `type(scope): subject` — lower case, no full stop,
~70 chars. The subject describes the **problem or the result, not the mechanism**: the diff already
says which lines moved.

- Good: `fix(bedrock): the port that did not show up, and the tunnels that overwrote each other`
- Bad: `fix(bedrock): change PickBedrockPort to use accountTunnels`

Types: `feat` · `fix` · `seg` (security — its own type, because "what changed about that since the
last audit?" has to be answerable from `git log --grep '^seg'`) · `perf` · `refactor` · `docs` ·
`test` · `ci` · `chore` · `release` (always `release: X.Y.Z`, no scope).

Scopes are the English feature area, one spelling per concept; the canonical list is in
`docs/articles/contributing.md`. **Reuse one before inventing one.**

Body: English, 80 columns, on anything non-trivial — what happened before and why it was a real
problem, what it does now, why this way and what was rejected. `.gitmessage` is the template
(`git config commit.template .gitmessage`).

A **PR title has the shape of a commit subject** (same types), and its description that of a commit
body — also **in English**. **Issue titles are
free** when a person opens them (the forms in `.github/ISSUE_TEMPLATE/` ask for almost nothing: one
required box, in Spanish or English); whoever triages one gives it the `type(scope):` shape. The app's
"Report a bug" button opens the bug form with the version and the OS filled in (`AppLinks.NewBugReport`).
Security never goes in a public issue — see `SECURITY.md`.

## Documentation is part of the change
Anything that alters behaviour alters the docs in the same commit, and **both languages every time**:
- feature → `README.md` + `README.es.md`
- service / flow / folder → `docs/articles/architecture.md` + `architecture.es.md`
- convention or workflow → `docs/articles/contributing.md` + `contributing.es.md` + this file + `CLAUDE.md`
- user-facing string → all five `.resx` (a test enforces it)
- a change in how the app looks → the README's GIFs and screenshots that show it, recorded again in both languages
  (`docs/media/en` + `es`, `docs/screenshots`), **and** the website's simulation (`web/assets/demo/`), in the same pull
  request. `python tools/visual-docs/check.py` names them and the `visual-docs.yml` workflow fails without them; if
  nothing looks different, the description says `No new GIF: <why>` and `No demo change: <why>`

**No emoji in docs, issue forms or commits.** Mark a state with a bold word (**Works**, **No**); for
something visual use the line icons in `docs/media/icons/`, as the README feature grid does.

## Security / correctness expectations
- **Verify downloads** against official checksums via the shared `DownloadVerifier` (delete the file
  on mismatch); most sources publish SHA-1/256/512. Two documented exceptions, both explained in the
  service that owns them: Fabric's meta endpoint publishes no checksum at all (the jar is validated
  structurally instead), and Purpur publishes only MD5 (HTTPS authenticates the source; the hash is
  there to catch a corrupted download, and nothing relies on it for more).
- The same goes for the **loader installer the modpack's script downloads on a player's machine**:
  `ClientLoaderInstall` resolves its URL and official hash at export time, and the script refuses
  to run anything that does not match.
- **A failure must never read as good news.** A lookup that could not be made returns `null` or a
  distinct state, never the empty result that also means "nothing to do" (see
  `ModrinthService.GetLatestVersionsByHashAsync`).
- **One question, one definition.** If two places answer the same question, route both through
  one (`PlayitApiService.Match`, `ModrinthService.ApiHashes`, `ContentManifest`) and add a test
  that fails when a second copy appears.
- **State that must survive a rebuild lives outside what gets rebuilt** (pending mod updates are kept
  by `ServerModsViewModel`, not only on the rows it throws away after every update).
- **JVM options the app adds are gated by the Java version** (`JavaServerArguments.ImpliedJvmFlags`):
  an unrecognised option stops the JVM from starting. The same for the memory flags (`MemoryProfile`),
  the GC log (`GcLogging`) and `-javaagent` (`MemoryAgent`: only with its jar in place, and never again
  on a Java that refused it).
- **Console detectors read from the start of the message, after `AnsiEscapes.Strip`** (applied once, in
  `ServerProcessManager`): Paper colours join and leave lines even on a pipe. That start is
  `ConsoleLineClassifier.MessageBody`, never your own cut at `]: `: it is the one place that removes the
  `System chat: ` Minecraft 26.3 puts in front of every system message (joins, leaves, deaths, command
  answers). Fix a console or command format with a line captured from a real server, not from memory.
- **Network reads go through `AppHttp`** (`GetStringCappedAsync`, `ReadCappedStringAsync`,
  `ReadJsonCappedAsync`; `AtomicDownload.ToFileAsync` for files), never `GetStringAsync`,
  `ReadAsStringAsync` or `ReadFromJsonAsync`: those have no size cap and no deadline for a server that
  goes quiet after its headers. A test enforces it.
- **A download link that comes from an API response is fetched only from a host in `TrustedHosts`**
  (`AppHttp.RequireAllowedUrl` before the request, `RequireAllowedFinalUrl` on the response, since a
  redirect can leave the host), and **a remote file name is joined with
  `AtomicDownload.PathIn(folder, name, ".jar")`**, which refuses `NUL.jar`, `x.jar:stream` and a trailing
  dot as well as `../`.
- **The memory agent jar is built with `python agent/build.py`, never with `jar`**; commit the jar and
  its `.sha256` together (`agent.yml` and a test compare them with what the source builds to).
- **The translated web pages are generated and committed**: after touching `web/index.html`,
  `web/_i18n/strings.json`, `web/assets/site.js` or `site.css`, run `python web/_i18n/build.py` and commit
  the result; the `web-pages` job in `tests.yml` fails if the committed pages differ from a fresh build.
  The landing's simulation of the app takes its texts from the resx: at every release, and when a screen it
  shows changes, run `python web/_tools/demo_assets.py` before it. After a new `docs/screenshots/main.png`, run
  `python web/_tools/app_screenshot.py` and `python web/_tools/og_images.py` before it too.
- **The architecture diagrams are generated from `docs/diagrams/diagrams.json`**, in both languages. When
  a change moves or renames code a diagram cites, or changes what a flow sends or receives, edit that file,
  run `python docs/diagrams/build.py` and commit `docs/diagrams/img/`. `DiagramReferenceTests` fails when a
  cited file or line of code is gone, and the `diagrams` job in `tests.yml` when the images are stale.
- **A fake shared between tests returns snapshots**, not the live list the code under test is writing.
- **Read what the loader reads**: jars inside jars (`META-INF/jars/`, `META-INF/jarjar/`) and
  libraries the loader bundles (`mixinextras`) count as installed.
- **Never show `ex.Message`**: throw `UserFacingException` for a .resx sentence, and show failures with
  `ErrorMessages.Describe(ex)` (it logs the details). `ErrorMessagesTests` enforces it.
- **A page that edits a copy follows the original** (`ServerSettingsDraft.ChangedOutside`) and writes
  files before the live config. Number boxes are whole numbers only (`WholeNumberBoxes`).
- **Whatever reads or replaces a world holds `BackupCoordinator`'s gate for the whole operation**
  (backup, restore, start until launched, stop until its backup). Never take it only around the zip.
- **Secrets are encrypted at rest** (`SecretProtector`: DPAPI on Windows, AES-GCM elsewhere).
- **Sanitize external input** before it reaches a process or a config file (CR/LF in player names for
  stdin, values written to `server.properties`).

## Tests
- `McServerLauncher.Tests/` is xUnit and references the app directly; the logic worth testing is
  `internal` and reaches it via `InternalsVisibleTo`. Run with
  `dotnet test McServerLauncher.Tests/McServerLauncher.Tests.csproj`.
- CI runs them on **every branch** and on **Windows and Linux both** — several exercise real sockets,
  named pipes and file locks, which .NET implements differently per platform. A test that is only
  meaningful on one platform skips itself on the other.
- Tests needing real Avalonia controls go through the shared headless `AvaloniaFixture`.
- **A test must not touch the data of whoever runs it**: give the class under test a temporary folder.
  `TestDataFolders` does it once for the crash log; never swap a static folder inside a test, since the
  others run in parallel and use it too.
- **A free port comes from `TestPorts.Next()`**, never from port 0 opened and closed: the system can give the
  same number again.
- **`promo/recorder` and `tools/media-recorder` are not in the solution or CI** and open the real views: after
  moving or renaming a view or a view model's member, run `dotnet build promo/recorder -c Release` and
  `dotnet build tools/media-recorder -c Release`. The second records the README's GIFs, in both languages, with
  `python tools/media-recorder/record.py <scene>` ("Record the README's GIFs" in `docs/articles/contributing.md`).
- **A test for a fix must fail against the old code** — run it against the old file (`git show HEAD:<path>`, or a second worktree)
  and check it goes red. Not with `git stash`: the stash list is shared by every worktree.
- Embedded resources with dotted names need `WithCulture=false` and a `LogicalName`: MSBuild reads
  `sh` in `install-mods-unix.sh.in` as a culture and drops the file from the main assembly.

## Audits
When asked to audit or review "the recent code", start from the last `auditoria/*` tag
(`git describe --tags --match 'auditoria/*'`) and follow `docs/articles/auditing.md`: the three areas,
the checklist, the severities, verifying before reporting, and the report's shape. An audit ends with
a new annotated tag on the reviewed commit and a row in that page's log.

## Releases
See `docs/articles/contributing.md` → "Release a new version" for the full checklist (bump the version
in csproj + `.iss`, add the `Changelog` entry (`null` key) + `Resources/Releases/X.Y.Z.json` (see `docs/articles/release-notes.md`; every release has its file), run `publish.ps1`, attach the
`.exe`, `SHA256SUMS.txt` **and** the `.sig2` that `publish.ps1` makes; after the Linux/macOS workflows
finish, run `tools\signing\sign-release.ps1`; and renew `web/news.json` with `tools\signing\sign-news.ps1`, raising
`seq`: the notices file expires after 60 days and the app says the list is out of date).
Last, send a stable version to winget (step 9 there): new manifests in `installer/winget/`, then a pull request in
`microsoft/winget-pkgs`; their `PrivacyUrl` points at line numbers of the README of that tag. Don't skip the changelog, the checksum file or the
signature: the updater refuses to install without them. The Linux/macOS workflows build from the tag and never
replace a signed package: to rebuild one, delete its `.sig2` (and `.sig`, up to 1.24.0) from the release first, then sign again.
Title each release `MC Server Launcher X.Y.Z — Spanish / English` and add its German, French and Portuguese
titles to `web/_i18n/releases.json` (then `python web/_i18n/build.py`): the website lists versions in its language.

A notice's link must be on the hosts built into the app: for any other destination add a jump page
`web/go/<name>/index.html` and link to it, never a new host and never a page that takes the address
from its URL (`docs/articles/announcements.md`, *Linking somewhere else*).
