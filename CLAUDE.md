# MC Server Launcher — instructions for Claude

Read `.github/copilot-instructions.md` first: it holds this repository's conventions (architecture,
style, commits, documentation, security) and applies to you in full. This file only adds what must
not be missed.

## Pull requests are written in English. Always.

**Every pull request title and description is in English** — and so is every reply on a public
issue or pull request. It does not matter that the issue was in Spanish
or that the person you are talking to writes Spanish. Anyone who follows the project has to
be able to read a pull request, and Spanish is a barrier for many of them.

Before you run `gh pr create`, `gh pr edit` or write any PR text:

1. Title: `type(scope): what changes` — English, lower case, English scope
   (`feat(wake): a Bedrock player now wakes the server too`). The scopes are listed in
   `docs/articles/contributing.md`, section "Pull requests".
2. Description: follow `.github/pull_request_template.md` (its headings are already in English).
3. Commit messages are in **English** too, subject and body, with the same types and scopes.
4. If you notice Spanish in a pull request you are about to open, translate it first. If you notice it
   in an existing one, say so.

The user's own conversation with you can be in Spanish; only what goes to GitHub is English.

## Everything the project publishes is in English

Not only pull requests. **Issues you open, replies, labels and their descriptions, project boards and
saved issue views** are English too: the whole community reads them. People who report a problem may
write in Spanish or English (the forms say so); what the maintainer or an assistant publishes is
English. Commits are English too; the docs keep both languages.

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

## Parked ideas are closed, not left open

An idea worth keeping but not planned for now gets the label `parked` and is closed as *not planned*,
with a comment saying why and what would make it worth doing, so it leaves the open list without being
lost (`label:parked` finds them; reopen to work on one). Details: "Issues" in `docs/articles/contributing.md`.

## Audits are published

Every audit (the `auditoria` skill, `docs/articles/auditing.md`) publishes its findings as issues, so
that everyone can see how the project is doing, help, and know what problems it has: a tracking issue
`Audit YYYY-MM-DD`, one issue per pull request with a checkbox per finding, label `audit`, and what is
already fixed recorded as closed issues that name their pull request. A GitHub project and shared
views keep them organised. **The one exception is security**: a finding that could be exploited today
and is not fixed yet goes through the private channel in `SECURITY.md` and is published once the fix is
out. When unsure, treat it as security and ask. Details: "Publishing" in `docs/articles/auditing.md`.

## Release notes are articles

From 1.23.4 on, a release's notes are `McServerLauncher/Resources/Releases/X.Y.Z.json`, not resx keys: each
change is a note with its summary, who it affects, and per file **what, how and why**, plus links to its
pull requests. Format, checklist and the rules the parser enforces: `docs/articles/release-notes.md`.
The GitHub release is written from the same file, so the app and GitHub say the same thing.

## Everything else

- Docs move with the code, in both languages (`README.md` + `README.es.md`,
  `architecture.md` + `architecture.es.md`, and so on). The checklist is in the pull request template.
- The translated web pages are generated: after touching `web/index.html`, `web/_i18n/strings.json`,
  `web/assets/site.js` or `site.css`, run `python web/_i18n/build.py` and commit what it writes (CI checks).
  At every release, and when a screen the landing's simulation shows changes, run
  `python web/_tools/demo_assets.py` first: its texts come from the app.
- **A change in how the app looks is not finished until both places that show it are**: record again the README's
  GIFs and screenshots that show it (`docs/media/en` **and** `es`, `docs/screenshots`) and update the website's
  simulation (`web/assets/demo/demo.js`, `demo.css`; then `demo_assets.py` and `build.py`). Do both in the same
  pull request, without waiting to be asked. `python tools/visual-docs/check.py` says which ones; CI runs it.
  After a new `main.png`, also `python web/_tools/app_screenshot.py` and `og_images.py`, before `build.py`.
- The architecture diagrams are generated from `docs/diagrams/diagrams.json`: after changing code a flow
  cites or what it sends, edit it, run `python docs/diagrams/build.py` and commit `docs/diagrams/img/`.
- `web/news.json` **expires** (60 days, written by `tools\signing\sign-news.ps1`): renew it, raising `seq`,
  at every release and before its date, even with nothing to announce, or every app shows "the list has
  expired". Only the maintainer can sign it; never edit the file without signing it again (a test checks).
- **Each stable release is also sent to winget**, last, once the release is public: new manifests in
  `installer/winget/` and a pull request in `microsoft/winget-pkgs` (step 9 of "Release a new version" in contributing).
  `PrivacyUrl` points at line numbers of the README of that tag, so look them up again each time.
- A notice's link must be on the hosts built into the app: for any other destination add a jump page
  `web/go/<name>/index.html` and link to it, never a new host and never a page that takes the address
  from its URL (`docs/articles/announcements.md`, *Linking somewhere else*).
- A release is titled `MC Server Launcher X.Y.Z — Spanish / English`, and its German, French and Portuguese
  titles go in `web/_i18n/releases.json` (then `build.py`), or those web pages list it in English.
- A server type that is not Java (Pumpkin, Horizon) is `Native` in `ServerTypeCatalog`: ask `IsNative` instead of
  assuming a JVM or a `server.properties`, and never let the idle shutdown trust a console format it
  does not recognise ("Adding a server type" in `.github/copilot-instructions.md`).
- **Each new Playit agent is adapted to, and the older ones keep working**: try the new one and one of each older
  protocol, and keep their captured lines in the tests. A version is dropped only for a serious security hole, and
  then the app says so ("Adapt the app to a new Playit agent" in contributing).
- Network reads go through `AppHttp` (capped size, 30 s deadline for silence), never `GetStringAsync`,
  `ReadAsStringAsync` or `ReadFromJsonAsync`; a test enforces it.
- A download link from an API response is fetched only from a host in `TrustedHosts`
  (`AppHttp.RequireAllowedUrl` before, `RequireAllowedFinalUrl` after redirects), and a remote file name
  goes through `AtomicDownload.PathIn(folder, name, ".jar")`.
- A test must not touch the data of whoever runs it: give the class a temporary folder, and never swap a
  static folder inside a test, because the others run in parallel (`TestDataFolders`).
- The layers only point inwards (`Views` → `ViewModels` → `Services` → `Models`) and `LayerTests`
  enforces it, with no exceptions listed: a view model that needs a window asks through `Shell`.
- One job per class: a new area of a screen gets its own view model with a small host for what it needs, never
  another job for `ServerViewModel`, `MainViewModel` or `ServerModsViewModel` ("Layering" in contributing).
- New UI goes inside the main window, never in a new `Window` ("Add a new screen, page or service").
- A test that needs a free port asks `TestPorts.Next()`, never port 0 of its own.
- After moving or renaming a view or a view model's member, build the two recorders, which CI does not:
  `dotnet build promo/recorder -c Release` and `dotnet build tools/media-recorder -c Release`.
- The README's GIFs are recorded with `python tools/media-recorder/record.py <scene>`, in both languages and
  without windows: look at the result, then `--publish <scene>` copies it ("Record the README's GIFs" in contributing).
- A new convention or workflow goes into `docs/articles/contributing.md`, `contributing.es.md`,
  `.github/copilot-instructions.md` **and this file**.
