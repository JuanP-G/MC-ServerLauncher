# MC Server Launcher

**English · [Español](README.es.md)**

[![Release](https://img.shields.io/github/v/release/JuanP-G/MC-ServerLauncher?label=release&color=2da44e)](https://github.com/JuanP-G/MC-ServerLauncher/releases/latest)
[![License](https://img.shields.io/badge/license-MIT-8b949e)](LICENSE)
[![Tests](https://img.shields.io/github/actions/workflow/status/JuanP-G/MC-ServerLauncher/tests.yml?label=tests)](https://github.com/JuanP-G/MC-ServerLauncher/actions/workflows/tests.yml)
[![Discord](https://img.shields.io/badge/Discord-join%20the%20community-5865F2?logo=discord&logoColor=white)](https://discord.gg/zS6u7CPxh8)
<a href="https://deepwiki.com/JuanP-G/MC-ServerLauncher"><img src="docs/media/buttons/badge-ask-en.svg" alt="Ask the code on DeepWiki"></a>
<a href="https://gitdiagram.com/juanp-g/mc-serverlauncher"><img src="docs/media/buttons/badge-map-en.svg" alt="Architecture map on GitDiagram"></a>

<!-- DeepWiki promises a weekly refresh to wikis featured in the README; its badge may be what it looks for. It is in a
comment because GitHub cannot load the image (deepwiki.com answers 429 to its proxy) and would show it broken.
[![Ask DeepWiki](https://deepwiki.com/badge.svg)](https://deepwiki.com/JuanP-G/MC-ServerLauncher)
-->

Create, configure and share **Minecraft servers** on **Windows, Linux and macOS** from one app — **no `.bat`
files, black console windows or editing config files by hand**.

<p align="center">
  <img src="docs/media/en/tour.gif" width="900" alt="A tour of the app: a running server's console, its chat, its players, the plugin store, Tunnels, What's new and Settings">
</p>

<p align="center">
  <a href="https://github.com/JuanP-G/MC-ServerLauncher/releases/latest"><img src="docs/media/buttons/download-en.svg" width="250" alt="Download for Windows, Linux and macOS"></a>
  <a href="https://mc-server-launcher.vercel.app/en/"><img src="docs/media/buttons/website-en.svg" width="250" alt="Website"></a>
  <a href="https://juanp-g.github.io/MC-ServerLauncher/docs/"><img src="docs/media/buttons/docs-en.svg" width="250" alt="Documentation: guide and API reference"></a>
</p>

<p align="center">Finding it useful? <b>A star on this repository</b> (top right) is free and helps other people discover it.</p>

## What you can do

<table>
<tr><td width="33%"><img src="docs/media/icons/server.svg" width="28" height="28" alt=""><br><b>A server in 2 minutes</b><br>Vanilla, Paper, Purpur, Fabric, NeoForge, Forge, Pumpkin or Horizon. The app even brings Java.</td><td width="33%"><img src="docs/media/icons/puzzle.svg" width="28" height="28" alt=""><br><b>Mods and plugins from Modrinth</b><br>Already filtered by your version, each with what it needs.</td><td width="33%"><img src="docs/media/icons/globe.svg" width="28" height="28" alt=""><br><b>Play with friends online</b><br>A Playit.gg tunnel: one address, no port forwarding.</td></tr>
<tr><td width="33%"><img src="docs/media/icons/smartphone.svg" width="28" height="28" alt=""><br><b>From Bedrock too</b><br>Phone, console and Windows 10/11, with one checkbox.</td><td width="33%"><img src="docs/media/icons/users.svg" width="28" height="28" alt=""><br><b>Players with a profile</b><br>Ops, bans, whitelist and every player's history.</td><td width="33%"><img src="docs/media/icons/hard-drive.svg" width="28" height="28" alt=""><br><b>World backups</b><br>On start, on stop and every hour while people play.</td></tr>
<tr><td width="33%"><img src="docs/media/icons/moon.svg" width="28" height="28" alt=""><br><b>Sleeps and wakes</b><br>Stops with nobody on and starts when someone joins.</td><td width="33%"><img src="docs/media/icons/terminal.svg" width="28" height="28" alt=""><br><b>A console you can read</b><br>Coloured by kind of line, with counted filters and search.</td><td width="33%"><img src="docs/media/icons/refresh.svg" width="28" height="28" alt=""><br><b>Updates itself</b><br>Every download checked against its SHA-256.</td></tr>
</table>

All in **one window**, in English, Spanish, Portuguese, French and German.

**Step-by-step guides on the website:**
[a server with mods](https://mc-server-launcher.vercel.app/en/guides/make-minecraft-server-with-mods/) ·
[host it free without port forwarding](https://mc-server-launcher.vercel.app/en/guides/host-free-minecraft-server-no-port-forwarding/) ·
[a server that stops when empty](https://mc-server-launcher.vercel.app/en/guides/minecraft-server-stops-itself-when-empty/) ·
[download the official server jar](https://mc-server-launcher.vercel.app/en/guides/download-minecraft-server-jar-official/) ·
[best server manager for Windows](https://mc-server-launcher.vercel.app/en/guides/best-minecraft-server-manager-windows/) ·
[join a friend's server](https://mc-server-launcher.vercel.app/en/guides/join-minecraft-server-errors/)

## How to

Open each one to see it in action.

<details>
<summary><img src="docs/media/icons/download.svg" width="20" height="20" alt="" align="absmiddle"> <b>Install the app</b></summary>

<br>

1. Download **`MC-ServerLauncher-Setup-x.y.z.exe`** from the **[latest release](https://github.com/JuanP-G/MC-ServerLauncher/releases/latest)**.
2. Run it and click **Next** until **Finish**. It creates a Desktop and a Start-menu shortcut.
3. Open the app. **You don't need to install .NET or Java** — the app handles it.

<img src="docs/media/en/install.gif" width="612" alt="The installer: destination folder, shortcut, ready to install and done">

**Prefer the terminal?** On Windows, [winget](https://learn.microsoft.com/windows/package-manager/winget/) installs it too:

```powershell
winget install JuanP-G.MC-ServerLauncher
```

To update it that way, `winget upgrade JuanP-G.MC-ServerLauncher`. Coming from 1.24.2 or older, stop your servers first:
those versions may not stop them cleanly when winget closes the app.

> The first time, Windows SmartScreen may warn (new app, no Windows code-signing certificate yet): click *More info → Run anyway*.
>
> **Linux:** grab the `.AppImage` from the same release. **macOS:** the `.dmg`; it isn't Apple-signed yet, so
> the first time **right-click the app → Open**.

</details>

<details>
<summary><img src="docs/media/icons/server.svg" width="20" height="20" alt="" align="absmiddle"> <b>Create a server</b></summary>

<br>

**"+ New"** → **Create a new one** → a name, the type and the version → tick **I accept the Minecraft EULA** →
**Create server**. The app downloads the official server, checks its checksum, sets up the port and starts it.

<img src="docs/media/en/create.gif" width="900" alt="Creating a Paper server from the new-server panel">

Already have one? **Add one I already have** reads the folder (type, version, port and memory) and changes
nothing in it.

**From a single-player world** — the same panel lists the worlds of your Minecraft, as a list or as cards, or
opens another folder or a `.zip`. By default the server gets a **copy**, and yours is not touched; you keep your
inventory and position. You can also pick **The same world**: the server opens your own folder, never at the same
time as the game, and if you open that world in Minecraft with the app running and turn on **LAN** in **World
Options** (**Open to LAN** in older versions), your friends join through the server's address.

<img src="docs/media/en/world.gif" width="900" alt="Turning a single-player world into a server">

</details>

<details>
<summary><img src="docs/media/icons/puzzle.svg" width="20" height="20" alt="" align="absmiddle"> <b>Install a modpack</b></summary>

<br>

Two ways, for Modrinth modpacks (`.mrpack`) on **Fabric, Forge and NeoForge**:

- **A new server from a modpack** — **"+ New"** → **From a modpack** → search or open a `.mrpack` → **Choose**.
  The type, the Minecraft version and the loader come from the pack; you set the name, port and memory.
- **Into a server you already have** — on its **Mods** tab, switch **Mods | Modpacks**. Only packs that fit your
  loader and version are listed. Turn the server off, press **Add to the server**, and your own mods and world
  stay: if the pack would replace a mod or a setting of yours, you are told first, and what it replaces is kept in
  `.before-modpack/`, never deleted.

<img src="docs/media/en/modpack-tab.png" width="900" alt="The Modpacks switch on a server's Mods tab, listing modpacks that fit the server">

- **If the pack cannot ship a mod** (CurseForge-only mods), the app opens that file's page, you press download, and
  it picks the file up from your Downloads folder and puts it in `mods`. You can leave it for later.
- **Nothing the pack carries is ever run** — every download is checked against the pack's SHA-512, every path is
  checked, and the app only opens `curseforge.com` pages.

The full guide, with the limits and troubleshooting: [Installing modpacks](docs/articles/modpacks.md).

</details>

<details>
<summary><img src="docs/media/icons/puzzle.svg" width="20" height="20" alt="" align="absmiddle"> <b>Install mods or plugins</b></summary>

<br>

In the **Mods** (or **Plugins**) tab, search, click **Install** and that's it: the build that fits your server
is downloaded, together with any libraries it needs. The button then turns into **Installed**, so you always see what
is already on the server.

<img src="docs/media/en/mods.gif" width="900" alt="Searching Modrinth for Lithium, installing it, and the button turning into Installed">

</details>

<details>
<summary><img src="docs/media/icons/terminal.svg" width="20" height="20" alt="" align="absmiddle"> <b>Type commands in the console</b></summary>

<br>

Start typing in the command box and it **completes as you type**, like the game's chat: a list of what fits, with
what each option is. **Tab** takes the one on top, the arrows pick another, and the command's usage stays
underneath. Mod and plugin commands are there too, because they come from the server's own `help`.

<img src="docs/media/en/console.gif" width="900" alt="Typing time set in the command box: the list of what fits, Tab to take each word and the usage underneath">

</details>

<details>
<summary><img src="docs/media/icons/chat.svg" width="20" height="20" alt="" align="absmiddle"> <b>Talk with your players</b></summary>

<br>

The **Chat** tab shows only the conversation: what your players write, who comes in and who leaves. Write in the box
and everyone who is on reads it in the game, signed by the server. In the conversation your messages carry the server's
icon, and pressing a player's face opens their profile. A number on the tab says how many messages you have not read yet.

<img src="docs/media/en/chat.gif" width="900" alt="The Chat tab shows one unread message; it is opened, a player's question is answered and two players reply">

</details>

<details>
<summary><img src="docs/media/icons/globe.svg" width="20" height="20" alt="" align="absmiddle"> <b>Play with friends over the Internet</b></summary>

<br>

With Playit.gg on, the public address **appears on its own** within seconds; click **Copy** and send it to your
friends. **Tunnels** shows every tunnel on your account and fixes the ones that don't belong.

<img src="docs/media/en/internet.gif" width="900" alt="The Playit address appears and is copied, then the Tunnels section with its fixes">

</details>

<details>
<summary><img src="docs/media/icons/users.svg" width="20" height="20" alt="" align="absmiddle"> <b>Invite a friend</b></summary>

<br>

**Invite**, next to the address, prepares the message: the address, the version, the server type and whether mods are
needed. If you play with Bedrock too, say what your friend plays on and the message carries only their part. Then pick
**WhatsApp, Discord, Telegram, email** or just copying, and **you send it**: the app never sends anything. If the server
has mods, it also prepares the zip with them and its installer, which you paste in the chat with Ctrl+V. In Discord you
paste both, first the message and then the zip; the app tells you the steps.

And when somebody cannot get in, the app says **who and why** (not on the whitelist, banned, the server is full
or missing mods), with the button that fixes it when there is one. When it is the Minecraft version, the server does not
say so: that is why the message tells them which one they need.

<img src="docs/media/en/invite.gif" width="900" alt="A player without the mods cannot join, the notice says so, and Invite sends them the message and the zip">

The message links to [a help page](https://mc-server-launcher.vercel.app/en/guides/join-minecraft-server-errors/) with the steps to join and what each
error means. That page never receives your server's address.

</details>

<details>
<summary><img src="docs/media/icons/globe.svg" width="20" height="20" alt="" align="absmiddle"> <b>Check Playit's network</b></summary>

<br>

If friends can't connect or lag, look at **Tunnels**: a line says whether Playit's network is healthy and where you
connect through. **View Playit network** measures all of its regions from your computer, with your ping to each
one, and marks the ones that are rerouted or not answering. No account needed.

<img src="docs/media/en/network.gif" width="900" alt="From Tunnels to the Playit network page: every region with the ping measured from this computer">

</details>

<details>
<summary><img src="docs/media/icons/hard-drive.svg" width="20" height="20" alt="" align="absmiddle"> <b>Back up and restore</b></summary>

<br>

Automatic backups happen by themselves. For one by hand, **Back up now** in the **Backups** tab; **Restore**
takes the world back to that moment (with the server stopped, after asking you to confirm; the current world is
saved first, in case you change your mind).

<img src="docs/media/en/backups.gif" width="900" alt="Making a backup by hand: the count goes up and the new copy joins the list, each with its Restore button">

</details>

<details>
<summary><img src="docs/media/icons/refresh.svg" width="20" height="20" alt="" align="absmiddle"> <b>Update the app</b></summary>

<br>

When there's a new version, a banner appears at the top: **Update** downloads it, checks it and installs it
(**Cancel** is there while it downloads). When it opens again, the **What's new** section tells you what changed. It works the same on Windows, Linux and macOS.

On Windows, from 1.23.5, updating only touches what the app itself put there: anything else in its install folder
stays where it is, also when you come from an earlier version (installers up to 1.23.4 did clear that folder).

<img src="docs/media/en/update.gif" width="900" alt="The update banner, the download with its Cancel button and, once installed, the What's new section">

</details>

## Every feature

<details>
<summary><b>Servers</b> — create, add, types, start, appearance, seeds, sleep</summary>

<br>

- **Everything in one window** — a side rail with **Servers**, **Tunnels**, **What's new**, **Settings** and **About**. Making
  or adding a server happens next to the list, and can be left half-done and picked up again; a server's
  settings open in the same place, never in a dialog.
- **Multiple servers** at once, each with its own config and a **type badge** (Vanilla / Paper / Purpur /
  Fabric / NeoForge / Forge / Pumpkin / Horizon).
- **Create a server** automatically: pick the **type** (each card with its project's logo), **version** (official Mojang list) and **port**,
  and accept the Minecraft EULA; the app downloads the right server, prepares `run.bat` / `server.properties`, and
  installs the correct **Java** (Temurin) if needed. Fabric, Forge and NeoForge use **mods**; Paper and Purpur
  use **plugins**. The same panel can **use a folder that already exists**: it recognises the type, the
  Minecraft and loader versions, the port and the memory, and changes nothing in the folder.
- **Turn one of your worlds into a server** — from your Minecraft's worlds, another folder or a `.zip`. The server gets a
  copy, with your inventory, your position and the world's rules, and never an older version than the world's. Or it
  opens **the same world** you play in the game: the app never starts it while the game has it open, and when you
  press **Open to LAN** your friends join through the server's own address. That needs Vanilla, Fabric, Forge or NeoForge in
  the world's own version, and is not available on macOS; Bedrock players cannot join a world open in the game.
- **Change a server's type** — to Paper/Purpur/Fabric/Forge/NeoForge or back to Vanilla, **keeping the world**,
  with colour-coded warnings about what each change can affect.
- **Pumpkin (experimental)** — [Pumpkin](https://github.com/Pumpkin-MC/Pumpkin) is a Minecraft server written
  in Rust: one executable, no Java, and Java and Bedrock players on the same server without Geyser. The app
  downloads its latest stable release (verified against the release's own checksums), starts it, stops it,
  follows who is playing, wakes it and stops it when empty, and backs up its world. It is marked
  **Experimental** because its own project says so: parts of the game are still missing, and neither Paper
  plugins nor mods run on it. What is different from the other types:
  - There is **no Minecraft version to pick**: each Pumpkin release serves one (0.2.2 is Java 26.3).
  - It has **no `server.properties`**. The port, the MOTD, the player limit and the game rules are in
    `pumpkin.toml`, which the app reads and opens for you but does not rewrite. The Game, World, Type and
    version, Performance and Crossplay pages are not shown, and neither are memory, Java or the mod store.
  - The `pumpkin.toml` the app writes turns **Pumpkin's anonymous telemetry off**; turn it on in the file if
    you want it.
  - **Its Bedrock port is chosen for you.** Pumpkin binds one port (UDP and TCP) for Bedrock players, and
    by default it is 19132, the same one Geyser servers start from. A new Pumpkin server is written with a
    port no other server of the app holds, new Geyser servers keep away from it, and a start that would
    collide is refused with a line in the console that names the other server and suggests a free port, instead
    of Pumpkin closing and restarting again and again. If you change `address` under
    `[networking.bedrock.nethernet]` in `pumpkin.toml`, the app follows.
  - A folder that already holds a Pumpkin server cannot be added yet, and a Bedrock player cannot wake a
    sleeping Pumpkin server (a Java one can).
  - If you change `[logging]` in `pumpkin.toml`, the app can no longer tell who joins, says so in the
    console, and **does not stop that server for being idle**.
- **Horizon (experimental)** — [Horizon](https://gitlab.com/horizon-rust/horizon) is a Minecraft server written
  in Rust that needs very little memory: about **400 MB empty and 580 MB when a player joins**, measured on one
  Windows PC with the Nightly of 2026-12-06. The app downloads the latest Nightly from the project's signed list,
  creates the server, starts and stops it, backs up its world and measures its TPS. It is a very young project, so
  expect missing parts of the game. What is different from the other types:
  - Horizon prepares its game files from **your official launcher's copy of Minecraft 26.3**, without changing it. If
    the launcher does not have it, the app downloads what is needed from Mojang (about 130 MB). The first server takes a while and about 1 GB of disk; later ones reuse those files.
  - Its settings are kept in **`server.toml`**. The Game, World, Network and MOTD settings are the same pages as
    on any server, and Performance has two of Horizon's own switches; the app saves them through Horizon's own
    `config set`, which checks every value. With the server running, Horizon applies some at once and the rest after a restart. A **Protection** page holds Horizon's anticheat and chat filter: what each check does (act, only
    log or off), bans, mutes and the latest lines of both records. The rest of the file
    is changed by hand: Advanced opens it. The Java page and the mod store are not shown.
  - A new one starts **without a whitelist**. It stays on the build it was created with until you update it: in
    Type and version, **Update** prepares the newest build, copies the world and moves the server to it, and you can go
    back to the one before.
  - A folder that already holds a Horizon server can be added: the app prepares its newest build and points the
    folder’s `server.toml` at it, leaving the world and the other settings alone. An existing server cannot be changed to
    Horizon. Only Windows has been tried.
- **Automatic memory** — the app decides how much memory each server may use and gives Java the flags
  that make it hand back what it does not need: an empty server measured at about **1 GB instead of
  3.5-4.7 GB**, with the same tick time. All the servers together use at most half the PC, or all but
  2 GB if it is only for servers. **Manual** keeps the minimum and maximum you type, and your own Java
  arguments always win. In Automatic the ceiling **learns**: it goes down slowly as the server shows it needs
  less (never more than 1 GB per start, and only after three real sessions) and up at once when it falls
  short, and the band says how much memory it will have after a restart. If the PC itself runs short of free
  memory, a tiny agent inside the server (embedded in the app, no download) makes it hand memory back sooner,
  empty servers first, and lets go once the PC has room again; it is a switch in Settings.
- **Start / Stop / Restart** with a clean stop that saves the world; detects and frees a **busy port**; live
  **CPU, RAM, uptime and port**. The RAM figure is the memory the server really holds on your PC (not Task
  Manager's shared total), with what Java has in use under it.
- **Performance** — a fifth card says how the server is coping (TPS when they can be measured, or Good / Tight /
  Overloaded), measured from the first seconds and then every 30 s with spark, `tick query` or Paper's `tps`
  without cluttering the console. For the first 2 minutes the figure is grey and not judged. A
  one-line band appears only when something is wrong for a while, and *See solutions* offers one-click fixes:
  lower the distances, give it more memory when that is the cause and the PC can spare it, and mods that speed
  it up without changing the game.
- **Minecraft-style card** — icon, coloured MOTD, `players/max` and a reachability signal. Its pencil opens
  **Appearance**: the image, the name and both lines of the MOTD — the 16 colours by name, recent ones,
  **gradients**, bold, italics, underline and strikethrough, and **any hex colour** on Paper and Purpur — with
  the card itself as the preview. The format bar shows what the text under the cursor already has.
- **All of a server's settings on one page** — **Configure** opens them inside the window, sorted into
  Appearance · Game (gameplay, world) · Server (type and version, performance, network, crossplay) ·
  Automatic (power, backups, notifications) · Advanced, every `server.properties` setting explained in plain
  words. Changes wait in a save bar that only appears when there is something to save, and leaving with
  unsaved changes is stopped right there. On a narrow window the index becomes a strip of chips.
- **Seeds** — choose one when creating a server, see the real one in its configuration, and open it on
  Chunkbase's seed map for that server's version in one click.
- **Sleeps and wakes on its own** — a server can **stop itself after N minutes with nobody on** and **start
  again when somebody tries to join**. While it sleeps the list shows *"Off · join to start it"* and whoever
  presses Join gets a message while it boots. There's a **countdown** to the shutdown and a grace period after
  waking. **Before stopping, the app asks the server itself how many players it has**, so a server with people
  on it is not stopped even if their joining never showed in the console. If the server has a whitelist, only names on it (or ops) wake it, so internet scanners don't — the
  name isn't verified until the server is up, which then turns away anyone borrowing one. **PlayitProbe**, the
  player Playit sends to look for malware, neither wakes the server nor keeps it up. With crossplay, a
  Bedrock player trying to join wakes it too, whitelist or not (their name can't be read at that point),
  whether their client connects the new way (NetherNet) or the old one (RakNet, which only gets in if you keep
  it in Geyser's config; neither is expected to work through the NetherNet tunnel); the first attempt is refused and they join a few seconds later. Per server and
  **off by default**.
- **Shuts down the PC when everybody has left** — for the night your friends are in another time zone. Press
  **Shut down the PC when empty** beside the server's state: once somebody has played and the server has been
  empty for its own idle minutes (10 if it has none), the server stops, its world is saved and the PC goes off.
  Two minutes before, a **countdown with Cancel** shows in the app and in the corner of the screen, even with
  notifications silenced. It waits while another server is on or a backup is being made, and a friend who wakes
  the server in those two minutes calls it off until they leave. It is **for one time**: it is never remembered.
  On Windows, programs with unsaved work are not forced to close, so one of them can keep the PC on; on Linux
  the system does not ask them, so save your work first. macOS behaves like Windows, and asks for a permission
  when you switch it on: allow the app to control **System Events**. While the PC is off, nobody can wake a server.
- **Starts with the app, and the app with the computer** — mark a server **Start when the app opens** and it
  comes up every time the launcher does; turn on **Open with Windows** in Settings (sign-in on Linux and
  macOS) and the launcher opens by itself, hidden in the tray if you like, so after a restart those servers
  are back and the sleeping ones listen again. Both **off by default**.
- **Nothing missing before it starts** — if a mod or plugin is waiting on a dependency, you're told **when
  you press Start**, with the option to install it and start. It's read from the jars themselves, so it works
  **offline**. Covers Fabric and Forge/NeoForge mods, and Paper and Purpur plugins.

</details>

<details>
<summary><b>Mods and plugins</b> — store, dependencies, updates, a modpack for your friends</summary>

<br>

- **Mods & plugins store** — search **Modrinth** inside the app, already **filtered by your server's type and
  version**. Every result carries a **plain-language summary in your language** and a warning when it also has
  to be installed on the client. The **details page** (gallery, versions, dependencies, links and related mods)
  opens without leaving the app, and the **Filters panel** combines several categories. One-click **Install**,
  and **enable/disable** or delete installed items; the installed list has its own search box.
- **Every result shows what you already have** — the button says **Install**, **Installed** (green, nothing to
  do), **Update** (a newer build fits your server; one click installs exactly that one) or, for something you
  switched off, a dim **Installed** with a power icon that turns it back on. It works even for a jar you copied
  in by hand, because it is recognised by its hash. A mod that only runs on the client says **To pack**: it goes
  to your players' pack, not to the server.
- **Installing a mod brings what it needs** — the libraries it depends on (Fabric API and the rest) are
  installed with it, transitively. Only *required* ones, and never a second copy.
- **Updates** — **check for updates** says what's new and which libraries are missing; update them one by one
  or with **Update all**. **No junk left behind**: the old version and any other copy of the same mod (a
  duplicate under another name, a disabled copy) are removed, offline too. Optionally (**off** by default,
  per server, under Power) the **libraries** (Fabric API and the like) are brought up to date every time you
  start the server by hand; ordinary mods are never touched without you, and a start after a crash or with
  the app never updates anything.
- **Suggested clean-up** — the app points out what is no longer needed: **libraries no mod uses** (with the
  reason, e.g. "only Litematica used it, and it's gone") and **mods switched off for over a month**. It only
  suggests: you tick, press, and they go; "Not now" hides it for 30 days.
- **Install a modpack** — a new server made from a Modrinth modpack, or a modpack added to a server you already
  have, listing only the ones that fit your loader and version. Your mods and world stay, what is replaced is kept
  aside, and files a pack cannot ship are fetched one by one with the app watching your Downloads folder. See
  [Installing modpacks](docs/articles/modpacks.md).
- **Send your friends a ready-made modpack** — one button zips the mods with instructions in their language.
  Mods that only do anything on the server (Geyser, Floodgate, a backup mod) are **left out automatically**, and
  the app tells you which. The pack carries a **script for Windows, Linux and macOS** that finds the mods
  folders — including each Prism, MultiMC, CurseForge or Modrinth App instance — copies everything in and moves
  aside what was there, **never deleting a thing**. If Fabric, Forge or NeoForge is missing it **offers to
  install it**, checking the download against the loader's own published hash.

</details>

<details>
<summary><b>Internet, Bedrock and other versions</b> — Playit.gg, Tunnels, Geyser, ViaVersion</summary>

<br>

- **Share to the Internet with Playit.gg** — connect your account from **Tunnels** by pasting a one-time
  **setup code**. The app **creates the tunnel and runs the Playit agent for you** — **you install nothing** —
  and the address **appears on its own** within seconds. The app ships no secret of its own (the credential
  lives in a small proxy). The server's panel follows the agent that owns its tunnel, and says when that one
  is stopped or the tunnel is disabled. The tunnels table shows the same for each one.
- **Tunnels** — every tunnel on your account in one table: it flags the ones that lead nowhere, the duplicates
  and the shared ports, with a button to fix each one, and lets you rename, delete, disable or enable them. Each row names the
  agent that carries it, says why it has no address and warns when Playit announces it will disable or remove it.
  The account card says what Playit reports as wrong with the account or an agent (email not verified, agent disabled…) and shows
  Playit's own messages, with a button to settle them on playit.gg. It shows how many ports your account is using, does not
  create a tunnel that would not fit, links to Playit Premium (with the price Playit gives) when none are left,
  and refreshes itself while open. If you already have Playit installed on the PC, the account card says
  whether it is running as a service, switched off, or opened by you by hand (shown as active and left alone). Recent
  Playit versions keep their key to themselves: the app then asks Playit's own service for its tunnels and shows them, and
  changing them is done on playit.gg. That service does not tell their names: **Show names** reads them with
  administrator permission, only if you want. On Linux your user has to be in the `playit` group; the card gives the command if it is not.
- **Your own address** — if you opened the port on your router, write your IP or domain on the server's *Network and
  access* page: the app shows it, copies it, puts it in the invitations and tests it instead of Playit's. It does not
  open the port for you, and it is for Java players.
- **Playit network** — a line in **Tunnels** says whether Playit's network is healthy and where you
  connect through; **View Playit network** opens all 22 regions with your ping to each, the datacenter that
  answers, and which ones are rerouted (served from another datacenter) or not answering. Your region is
  marked, and **Copy ping test** gives you a link to send a friend who lags. No account needed.
- **Connection test** — **Test connection** on the Playit card measures each stretch on its own — your
  server, your internet (latency, download and upload, via Cloudflare), the Java tunnel (or your own address) and, with crossplay,
  whether Geyser is taking Bedrock connections on this PC — and says in one sentence whether lag comes from your PC,
  your line or the tunnel. The technical details
  (min/avg/max, jitter, loss, peak throughput, samples) are one click away, with a report to copy. The speed
  part uses up to about 35 MB of data, worth knowing on a metered connection.
- **Play from Bedrock too** — one checkbox installs Geyser and Floodgate, picks a free UDP port and
  configures Geyser. The Bedrock port is changed in each
  server's settings, and two servers are never given the same one. Bedrock players show up in the player
  list and the history under the name Floodgate gives them, whatever prefix you set in its config (`.` by
  default, `*` and the like too). It depends on the server type:

  | Type | From Bedrock | Why |
  |---|---|---|
  | **Paper**, **Purpur** | **Works** | Plugins run on the server alone, so a Bedrock client needs nothing. |
  | **Fabric** | **Works** | With the mod-content checkbox: Hydraulic converts what the mods add. |
  | **NeoForge** | **Sometimes** | It connects, but any mod the client is required to have shuts Bedrock out, and Hydraulic no longer publishes for NeoForge. |
  | **Vanilla**, **Forge** | **No** | Geyser publishes no build for them. |
  | **Pumpkin** | **By itself** | It speaks Bedrock natively, so no Geyser is installed. Its Bedrock support is still in development. |
  | **Horizon** | **No** | The app does not set up Bedrock for it. |

- **Bedrock without touching Geyser or Windows** — the app writes Geyser's `transport` as `nethernet`, which
  Bedrock 26.60 and later need, and puts it back if a reinstall resets it (`both` is kept if you gave NetherNet
  a `webrtc-port` of its own). **For players outside your network**, switch on the **NetherNet
  tunnel** on the server's Crossplay page (needs Playit; off by default): the app creates the tunnel and sets
  Geyser up by itself, and players type the tunnel's address with port 19132. Playit calls it experimental, it
  takes one UDP port of your account, and with it a Bedrock player cannot wake a sleeping server. Not yet
  tried from another network. Players on your network, over a VPN or with the port forwarded need none of that. On Windows, the server's
  **Crossplay** page has a **Windows Firewall** card that opens Bedrock's port for TCP and UDP on every network
  with one button (Windows asks you to confirm as administrator): the prompt Windows shows for `java.exe`
  usually covers only the private network, and Radmin or Hamachi count as public. A one-line notice on the
  server's page appears only when the firewall would really turn Bedrock players away on a network you are on:
  it names the network and offers the same button, or opens Windows' firewall console when a rule blocks the
  port. A network with no real address is ignored, and with a Playit NetherNet tunnel only public networks
  are mentioned. **Not needed** hides it for that problem.
- **Bedrock players seeing modded content** — on **Fabric**, one more checkbox installs Hydraulic (GeyserMC's
  own) and Fabric API. Its authors call it very early development, and the app says so.
- **Play from other Minecraft versions** — one checkbox installs ViaVersion and ViaBackwards (plugin servers
  only).

</details>

<details>
<summary><b>Players, console and notifications</b> — history, a coloured console, alerts</summary>

<br>

- **Players** — everyone the server knows in one list, with their face, as rows or as cards: filter by
  connected, operators or banned, and give or remove OP, kick, ban (with a reason they will read, and
  that stays in sight) and unban without opening their profile. Banning an operator, a checkbox decides whether
  they lose OP too. OP and bans also work with the server stopped. The
  whitelist has its own switch: off lets anyone in and keeps the names; adding someone turns it on. New servers
  start with it off (Minecraft 26.3 turned it on by default).
- **A profile for each player** — their skin, level, health, hunger and where they were when the world was last
  saved, and five pages: a **summary** (time played, their place among everybody on the server, which days and at
  what time they play), **blocks and items** (what they mine, place, craft, break, pick up and drop, and the ores
  they found), **combat** (what they kill and what kills them), **travel and advancements**, and their
  **activity**, visit by visit, with the chat. Every list opens whole, with its own scroll. Blocks, items and
  mobs have the game's own pictures and names in your language, and a mod's come from its jar.
- **Player history** — everyone who has ever joined, with their last connection. Filled from the old logs the first
  time, kept small (500 events and 90 days per player by default, and at most about 2,000 players per server) and on your computer only. **IP addresses are
  never kept.**
- **Chat** — what your players write in the game as a conversation, with their faces, who comes in and who leaves,
  and a box to answer them all as the server. The last 100 messages from earlier days are there when you open it,
  with the same limits as the player history. If a plugin changes how the chat is written in the console, the app may not
  recognise its messages: they are still in the console.
- **A console you can read** — every line coloured for what it is (errors, warnings, chat, joins and leaves,
  commands, and what the app says told apart from what the server says), **a filter per category with its own
  count**, and what you search for **marked inside the line**. The app **answers the start-up warnings that
  are its to answer**: it enables native access on Java 22+ and asks once whether to accept BlueMap's download.
  With a command box that **completes as you type**, like the game's chat: what fits in a list with what
  each option is, the likeliest one greyed in the box, **Tab** to take it, the arrows to pick another and
  the command's usage underneath. Commands, mod and plugin commands included, come from the server's own
  `help` (asked quietly the first time you type, so its answer stays out of the console; it is still in the
  server's own log), players from who is online and who has played, and a **command-help** panel.
- **Notifications** — when a player joins or leaves, someone dies (PvP), the server crashes, auto-restart
  gives up, a server stops or starts by itself, or you open in the game a world a
  server shares. Per kind, globally and **per server**. On Windows they keep
  quiet when the system does: Do not disturb, notifications switched off, a full-screen game or a presentation.
  Only the countdown to shutting down the PC shows regardless.
- **Every notification tells itself apart at a glance** — a muted colour and an icon per kind, with what
  happened in the heading and the server in small print beside the time. A bar along the bottom shows how long
  is left; resting the pointer on the card pauses it. Colours are changed in Settings, from a palette made for
  the dark background or with the full picker, which warns you when one would be hard to read.

</details>

<details>
<summary><b>Backups, settings and comfort</b></summary>

<br>

- **Automatic world backups** — before every start, on every stop and, if you leave it on, every hour while
  people are playing — on Paper and Purpur, with the Nether and the End they keep beside the world. A backup
  of a running server asks Minecraft to flush the world to disk first, so it is never half-written, stopping
  the server waits for a backup still reading the world, and one nobody played since is skipped — the start's and the stop's too, so a server
  that sleeps and wakes with nobody coming in does not pile up copies of the same world. Backups you take by
  hand are counted separately, so the clock never deletes them. The **Backups** tab shows each pile against
  its limit, the space they take and when the next one is due, lists them by day and marks the one the next backup will replace.
  **Back up now** and one-click **Restore**. Folders you linked into the world (a junction or a symbolic link) are included, and become ordinary folders if you restore.
- **How much room it takes** — under the server's status, what its folder takes on disk; in
  **Configure → Storage**, how much of it is the world, the backups, the mods or plugins and the logs, with a
  button to open the folder. Measured in the background, while it runs too.
- **Settings, part of the window** — language, tray behaviour, **Add to desktop**, notifications, announcements,
  colours and the player history, each on its own page. Saved as you go.
- **What's new, in the window too** — every version as an article with pictures, filters and a mark on what
  concerns your servers, the one just installed already open, and a mark on the rail while something is unread. Above them, **notices** the project can publish,
  signed with the same key as the updates: an outage of Playit, a security matter, a tip. An incident that is
  still going on also gets a strip under the title bar and a notification, and a notice can be limited to
  whoever uses tunnels. You choose how the mark looks, where the strip shows and what you want to hear about
  (or turn announcements off, which stops the requests too) in **Settings → Announcements**.
- **Stays out of the way** — minimize or close **to the system tray** and your servers keep running; launching
  the app again brings that window back instead of opening a second copy (if that copy is busy closing or
  stuck, a small window says so and waits for it). It can also open at sign-in,
  straight into the tray.
- **Discord presence** — if Discord is running, your profile shows what you are hosting: one server with its
  name, type, version and players; several with only how many there are. Never the address or the players'
  names, and nothing while no server is up. Others also get two buttons, **Get the app** and **View on GitHub**.
  The whole card is in your app's language (Discord may not show you your own buttons). It switches itself on, says so the first time, and can be turned
  off in **Settings → General**.
- **Updates itself on all three platforms** — the download is **checked against its published SHA-256** before
  it is installed, and the **What's new** section then tells you what changed.
- **Multi-language** — English, Spanish, Portuguese, French and German.

</details>

## Screenshots

<details>
<summary><b>See the screenshots</b></summary>

<br>

**The window: side rail, server list and a running server**

![Main view](docs/screenshots/main.png)

**New server, inside the window**

![New server panel](docs/screenshots/new-server.png)

**Mods & plugins browser**

![Mods and plugins browser, with each result's state: Installed, To pack, Update, Install and switched off](docs/screenshots/mods-plugins.png)

**Player management**

![Player management](docs/screenshots/players.png)

**A player's profile**

![A player's profile: their skin, level, health and position, their figures, and the days and hours they play](docs/screenshots/player-profile.png)

![The blocks and items of a player, with one of the lists opened whole](docs/screenshots/player-blocks.png)

**Server settings**

![A server's settings, inside the window](docs/screenshots/settings.png)

</details>

## Platform support

| Windows x64 | Windows ARM64 | Linux x64 | macOS (Apple Silicon & Intel) |
|---|---|---|---|
| `.exe` installer | Via x64 emulation | AppImage | DMG |

## For developers

<details>
<summary><b>Build, documentation, data and contributing</b></summary>

<br>

```powershell
git clone https://github.com/JuanP-G/MC-ServerLauncher.git
cd MC-ServerLauncher
dotnet run --project McServerLauncher

# Self-contained build (users install nothing):
dotnet publish McServerLauncher -c Release -r win-x64 --self-contained
```

Built with **Avalonia / .NET 10**. The small Java agent that helps servers give memory back (`agent/`) is
embedded as a jar and rebuilt byte for byte with `python agent/build.py`; publishing the app needs no JDK. The Windows installer is **x64 only** (Inno Setup
`ArchitecturesAllowed=x64compatible`); there's no separate x86 or native ARM64 build.

**Documentation:** architecture, contributing guide and a full **API reference**, published with DocFX at
**https://juanp-g.github.io/MC-ServerLauncher/docs/**.

**Explore the code:** to get your bearings before opening the first file, the
[architecture article](https://juanp-g.github.io/MC-ServerLauncher/docs/articles/architecture.html) opens with
two maps (how the pieces fit, and what happens when a server starts), and two sites draw the repository
by themselves: [**DeepWiki**](https://deepwiki.com/JuanP-G/MC-ServerLauncher), a wiki by topic whose pages
list the files they come from and where you can ask the code questions, and
[**GitDiagram**](https://gitdiagram.com/juanp-g/mc-serverlauncher), one clickable diagram of the whole app.
Both are written by an AI: they can be wrong and DeepWiki's diagrams do not always render, so when they
disagree with the architecture article, the article wins.

> **Tip: wondering how something works?** [DeepWiki](https://deepwiki.com/JuanP-G/MC-ServerLauncher) has a chat with an
> AI that knows the whole repository and answers by citing the files each thing comes from. For example:
>
> - “How is a backup restored without losing the world?”
> - “Where is it decided when a server goes to sleep?”
> - “What do I have to touch to add a server type?”

**Data:** under `%APPDATA%\McServerLauncher\` (`~/.config/McServerLauncher/` on Linux and macOS):
`servers.json`, `settings.json`, what you have read in What's new in `news-state.json`, the installed `java\`, the console `logs\` (kept 14 days, at most 50 MB a day), the store's, the announcements' and the players'
`cache\` (in `cache\game\`, the game's pictures and names), what the clean-up panel remembers in `content\`, what the app has learned about each server's memory in `memory\` (its last 30 sessions, and the Java versions that refused the memory agent in `memory-agent-failures.json`), the `playit-agent\` binary, the `instance.lock` that keeps the app to one running copy, and, on
Linux/macOS, `.secret.key` with its `.secret.key.lock`. Each server keeps its backups in its own `backups\` folder, and a hidden `.mcserverlauncher-memory\` folder
beside its world with the GC log (two rotating files, 16 MB at most) and the memory agent's jar and two small files; the world backup
never reads it.

**Privacy:** nothing is sent anywhere to be collected — there is no telemetry. What stays on this computer:
the player history (joins, leaves, deaths, advancements and, unless you turn it off in Settings → Players,
chat, with what you write as the server; 90 days by default, never IP addresses) and the console logs above, which keep **every** line —
chat and the IPs in login lines included — whatever the history settings say. What the app asks other
services for, and what they see besides your IP: Mojang, Paper, Purpur, Fabric, Forge, NeoForge, Pumpkin and Horizon (server
downloads; Mojang also a player's name when you add them to the whitelist, give them OP or ban them and the server has never seen them, and, the first time you open a
profile on each version of Minecraft, that version's file and its names in your language, for the pictures of blocks and items), Modrinth and GeyserMC (mods and
plugins), Adoptium (Java), GitHub (updates, and the store's catalogue of topics and summaries, a public file
downloaded at most once a day), Playit (tunnels; when linking an account the one-time setup code and the key Playit returns pass through the
project's own proxy, a Cloudflare Worker that adds the partner key and stores neither, see `playit-proxy/`), **mc-heads.net** (the face of each player shown in the Players tab, and in the chat while you have it open, and the skin of the profile you open, asked for by their name) and the project's own
website (`mc-server-launcher.vercel.app`, with `juanp-g.github.io` as a fallback), which serves the signed
file of [announcements](https://juanp-g.github.io/MC-ServerLauncher/docs/articles/announcements.html):
a request without your version, language or any identifier, once after start and every 5 minutes (a few hundred bytes when nothing changed), and none at all
if you turn **Show announcements** off in Settings. Which notices apply to you is decided on your computer. **Cloudflare** is only asked when you run the
connection test: for the speed, and for the port behind the name of your tunnel or of your own domain.

**Extra Java flags:** there is no field for them in the app, but each server in `servers.json` has an
`ExtraJvmArgs` entry (empty by default) that is added to the Java command line after the memory flags, for
flags such as Aikar's. If they set the memory (`-Xmx`, a collector other than G1, how memory is returned) the
server runs in **Manual** memory mode and the app leaves its memory alone, and if they configure `-Xlog` the app
does not ask for its own GC log. Edit it with the app closed, since the app rewrites the file as it runs.

**Contributing:** pull requests are welcome. Start with **[CONTRIBUTING.md](CONTRIBUTING.md)** — the short
version of the [full guide](https://juanp-g.github.io/MC-ServerLauncher/docs/articles/contributing.html): how to
build and test, the code style, and the rule that documentation moves with the code, in both languages.

</details>

## License

**[MIT](LICENSE)** — free to use, modify and redistribute, including commercially, as long as the copyright
notice stays. Provided as is, without warranty. Third-party software is listed in [NOTICE](NOTICE).

*Minecraft* is a trademark of Mojang Studios / Microsoft; this project is not affiliated with or endorsed by
them. The Minecraft server files, Java runtimes, mods and the Playit.gg agent the app downloads belong to their
respective owners and keep their own licences.
