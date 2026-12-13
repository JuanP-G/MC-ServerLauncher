# Horizon as a server type: specification and plan

Status: 2026-12-11. Phases 1 to 3, with the README and architecture part of phase 6, are in the app (#264, one
pull request rather than one per phase), and phase 4, the settings editor, follows: the usual settings pages save
into `server.toml` through `config set`. Of phase 5, backups are the app's own and updating and going back are
in Type and version. The web is not done, and a 26.3 the official launcher does not have is downloaded from Mojang. Spanish version: [horizon.es.md](horizon.es.md) (keep both
in step).

## 1. What Horizon is and why it fits

Horizon is a rewrite of Minecraft Java 26.3 in Rust. Its server, `horizon-server`, needs no Java to run, has one
settings file (`server.toml`), and vanilla 26.3 clients join it. The reason to add it: hosting on very low-end
computers.

- Source: https://gitlab.com/horizon-rust/horizon (LGPL-3.0 or later; older code also MIT).
- Website: https://playhorizon.dev
- Unofficial, not affiliated with Mojang or Microsoft. No Java plugins or mods. Minecraft 26.3 only.

**History.** GitHub stopped serving `horizon-rust` around 24 November 2026. The project moved to GitLab and to its
own download host, `dl.playhorizon.dev`. The first version of this sheet was on hold until then.

## 2. Distribution

- Only **Nightly** builds, tagged `nightly-<date>-<commit>`. There is no stable channel.
- `https://dl.playhorizon.dev/dist/releases.json` is an envelope: a base64 `payload` and base64 Ed25519
  `signatures`, each over `horizon dist v2 releases\n` followed by the payload bytes.
- Release key (from `packaging/server/releases-list-keys.txt`): `m++JJAsVOqwwVfOArWR4yvwctB7mxJbeapvFs2ZcUfw=`.
- The payload has `format` 2, `role` `releases`, `epoch`, `seq` (only rises), `issued_at`, `bases`
  (`https://dl.playhorizon.dev/{tag}/{file}`) and `tags`, each with `files` (`name`, `sha256`, `size`).
- On 7 December the list offered two nightlies (3 and 6 December). The 22 November one was already gone, so a build
  pinned inside the app would stop installing.
- The project says the scheme is still being built: a root key signs "roles" files that name the release keys.
  The app pins the release key; if Horizon rotates it, the app needs an update and must say so.

| App platform | Archive | State |
|---|---|---|
| Windows x64 | `horizon-windows-x64.zip` (84 MB) | **Tested** |
| Linux x86-64 | `horizon-server-linux-x86_64.tar.gz` | In the signed list, not tested |
| macOS Apple silicon | `horizon-macos-arm64.zip` | **Not in the signed list** of 7 December: not offered |
| macOS Intel | `horizon-macos-x64.zip` | **Not in the signed list** of 7 December: not offered |

The Windows archive holds `horizon-server.exe`, `horizon-prepare.exe` and `horizon-client.exe`. The server is a
supervisor that starts `horizon-client.exe` as the engine, so the whole archive is needed (about 220 MB unpacked).
Check which platforms the signed list really offers before showing the type on them.

## 3. Phase 0 results (7 December 2026, `nightly-2026-12-06-11cd443`, Windows x64)

Isolated folder, 127.0.0.1 only, every download hash-checked, list signature verified.

| Question | Result |
|---|---|
| Preparation | About **30 s** with Java 25. 280 MB of prepared files plus 404 MB of working files in `.local`. |
| What it needs | The 26.3 `server.jar`, the client jar, version JSON, libraries and assets (read from the official launcher). |
| Version JSON | **Failed first.** Mojang republished 26.3 that day and the build did not know the launcher's copy. It works when the JSON pinned by `research-lock.json` is downloaded from Mojang and passed with `--version-json`. |
| Progress | `--progress json`: `{"fraction": 0..1}`, `{"message": ...}`, `{"error": ...}`. |
| Start | **About 4 s**, first and second start. The November build took 119 s; we do not know why it differs. |
| Ready line | Vanilla's: `Done (3.688s)! For help, type "help"`. Command replies start with `System chat: `. |
| Memory | 340 to 358 MB (engine process), **with no player and no chunk loaded**. A floor, not a figure under load. |
| Idle | The server pauses itself when empty. |
| Status | `status --json`: `phase`, `pid`, `engine_pid`, `sample.rss_bytes`, `sample.cpu_percent`, `sample.game.tps`, `mspt`, `paused`, `players`. |
| Commands | `cmd list`, `players --json`, `backup`, `backups --json` work. A backup took under 1 s. |
| Stop | `stop` on stdin saves and exits 0 in under 1 s. |
| Capabilities | `horizon-prepare --launch-api` prints the supported options, Minecraft and Java versions as JSON. |

Still open: a real client joining, a modest machine, load with players, platforms other than Windows x64.

## 4. Decisions

| Topic | Decision |
|---|---|
| Game files | The app automates preparation; the user sees progress. |
| Download channel | **Signed release list** (7 December; replaces "nightly pinned by hash"). Verify the signature, then the SHA-256 and size of each file. Refuse a list with a lower `seq` than the last one accepted. |
| Ed25519 | .NET has no built-in verifier: add `BouncyCastle.Cryptography`. |
| v1 scope | Full: `server.toml` editor, backups and restore, update and rollback, TPS and RAM. |
| Mojang client | Use a complete 26.3 from the official launcher; otherwise download from Mojang with its SHA-1. The version JSON is always the pinned one, fetched by SHA-1. |
| Type | `Native`, `Experimental` with a warning, family `None`, crossplay `None`. |

## 5. Risks

1. **Moving fast.** Any nightly can change behaviour, and the app installs builds nobody here tested. Keep the
   previous build for rollback and back up before updating.
2. **One project-run host.** If `dl.playhorizon.dev` is down there is nowhere else to download from. Installed
   servers must keep working offline.
3. **Key rotation** stops new installs until the app is updated.
4. **Mojang republishing** the version JSON: handled by fetching the pinned one.
5. **"Very low-end" is unproven** until measured on a modest machine with players.
6. **Disk:** about 900 MB per Horizon version (binaries, resources, working files). Share it between servers, one
   copy per version, never one per server.
7. **Licence:** LGPL-3.0 or later. The app downloads from the project's host and redistributes nothing.
8. **Mojang files** are never published or redistributed; the EULA is accepted by the user before anything runs.

## 6. Design in the app

- `Services/HorizonReleases.cs`: fetch the list, verify the signature, reject rollbacks, choose the newest
  nightly with an archive for this platform. `Services/HorizonInstall.cs`: download with size and hash checks,
  safe extraction, one folder per version.
- `Services/HorizonPrepareService.cs`: pinned version JSON from `research-lock.json`, server jar, launcher files
  or downloads, Java 25, `horizon-prepare --progress json`.
- `Services/HorizonConfig.cs`, `HorizonControl.cs`, `HorizonConsole.cs`: `server.toml`, the CLI, console parsing.
- `ServerType.Horizon` appended at the end of the enum (it is a file format).

Defaults the app writes in `server.toml`:

- `panel.bind = ""`: the fixed port 8130 collides with a second server.
- `backups.every = "0"` while the app schedules its own backups. Decide in phase 5 whether to use Horizon's
  `backup` and `restore` instead.
- Anticheat and chat filter are on by default and are not vanilla: show them in the editor. Done as a Protection page of its own (switches, each check's mode and ban, mutes and the
  records); `config set` does not take these keys, so the app writes their lines and checks the file with `config`.
- Never edit `server.properties`; the server rewrites it from `server.toml`.
- Do not call `horizon-server update` or `rollback`: the app owns the versions.
- Stop with `stop` on stdin or `horizon-server stop`, never by killing only the supervisor. Count the memory of
  both processes.

## 7. Plan (one PR per phase)

The type does not appear in the app until phase 3 is merged, so no user can create a server that cannot start.

| Phase | Content | Done when |
|---|---|---|
| 0 | Spike | Done (section 3). |
| 1 | Release list, signature, download and install. No UI. | Unit tests pass: signature, rollback, platform choice, hash, size, unsafe paths. |
| 2 | Preparation. No UI. | From zero a resources folder is prepared; a failure leaves it clean. |
| 3 | Type, picker, texts in five languages, start, console, status | Create, start, join with a real 26.3 client, stop. |
| 4 | Configuration editor in the server detail | Changes are saved and applied after restart. |
| 5 | Backups, update and rollback | Restore and rollback tested. |
| 6 | README, architecture, web, in both languages | Docs match the app. |

## 8. Out of scope

Horizon's native mods, its web panel, proxies, Discord integration, Bedrock, 26.2 clients, Linux ARM, and its
client and launcher.

## 9. Sources

- https://gitlab.com/horizon-rust/horizon (`docs/hosting.md`, `docs/server.md`, `docs/security.md`,
  `packaging/server/install.ps1`)
- https://playhorizon.dev/docs/hosting
- https://dl.playhorizon.dev/dist/releases.json
