# Installing modpacks

> ¿Prefieres español? Lee la versión en [español](modpacks.es.md).

A **modpack** is a ready-made set of mods, settings and sometimes a world, built by somebody else so that
everything works together. MC Server Launcher installs the Modrinth kind, the **`.mrpack`** file. There are two
ways to use one:

- **[Make a new server from a modpack](#make-a-new-server-from-a-modpack)**: the app sets up the whole server.
- **[Add a modpack to a server you already have](#add-a-modpack-to-a-server-you-already-have)**: your mods and
  your world stay, and the pack is added on top.

It works for **Fabric, Forge and NeoForge** packs. Quilt packs are refused because the app does not make Quilt
servers.

## Make a new server from a modpack

1. Press **+ New** and pick the third card, **From a modpack**.

   ![The three ways to start a server](../media/en/modpack-origin.png)

2. Search Modrinth, or press **Open a .mrpack** if you already have the file. Press **Choose** on the one you
   want. The app downloads the pack file and reads it.

   ![Searching for modpacks](../media/en/modpack-search.png)

3. The details screen is already filled in: the **type**, the **Minecraft version** and the **loader version**
   come from the pack, so those choices are not offered. You can change the pack's version (the newest finished
   release is picked), the name, the port and the memory, and you must accept the Minecraft EULA as always.

   ![The details of a modpack](../media/en/modpack-details.png)

4. Press **Create server**. The app installs the right Java and loader, downloads every file the pack lists,
   checks each one against the hash the pack declares, and puts everything in place.

Two things can show up on the details screen:

- **A warning about mods Modrinth does not know.** Those mods come packed inside the file, so the app cannot
  trace them to an author's page. They are installed as they come. Use only packs from people you trust.
- **A note that the pack brings its own world.** On a new server that is intended: it becomes the server's world.

### When the modpack is not complete

Some packs cannot carry every mod. A mod that is only distributed through CurseForge cannot be bundled, so the
pack lists it and expects the player to download it. If that happens you see this before anything is created:

![A modpack that lacks files](../media/en/modpack-incomplete.png)

- **Create anyway** creates the server, then asks for the missing files one at a time (see
  [Bringing the missing files](#bringing-the-missing-files)). The server will not start until they are in.
- **Choose another modpack** goes back to the list.

## Add a modpack to a server you already have

On a **Fabric, Forge or NeoForge** server, the **Mods** tab has a switch over the store: **Mods | Modpacks**.
Plugin servers (Paper, Purpur), Vanilla, Pumpkin and Horizon do not show it, since there is nothing for a modpack
to fill.

![The Modpacks switch on a server's Mods tab](../media/en/modpack-tab.png)

1. Switch to **Modpacks**. The list only shows packs made for **your server's loader and Minecraft version**.
   If you open a `.mrpack` of another kind, the app says what it is for and what your server runs, and stops.
2. Press **Choose** (or **Open a .mrpack**). You get a summary of the pack.

   ![Reviewing the pack before adding it](../media/en/modpack-review.png)

3. **The server has to be off.** If it is on, the app asks you to turn it off first, because a running server
   holds its files open.
4. Press **Add to the server**. The pack is downloaded next to the server, checked, and compared with what you
   have.

Your own mods and your world stay where they are. If the pack would change something of yours, you are told
before anything is written:

![What the pack would change](../media/en/modpack-conflicts.png)

- **Mods of yours that would be replaced.** A mod counts as the same one if the pack carries a file with the same
  name, or the same mod under another name (an older version of it). Two copies of one mod stop a server from
  starting, so the pack's version wins.
- **Configuration files that would be overwritten**, for example a file in `config/` that both have.
- **A world.** If the pack brings one, it is **not copied**. Your server keeps its own.

Press **Continue** to go ahead or **Cancel** to leave everything as it was. When nothing of yours would change,
the pack is added straight away.

![The pack has been added](../media/en/modpack-done.png)

### Undoing it

Whatever a pack replaced is **moved, not deleted**, into `.before-modpack/<date and time>/` inside the server
folder, with its original folder layout. To go back, turn the server off, delete what the pack added and copy
the files from that folder back to where they were.

## Bringing the missing files

When a pack lists files it cannot ship, the app helps you fetch them, one at a time:

1. It shows **File N of M** with the file's name.
2. **Open the page** opens that file's CurseForge page in your browser. You press the download button there.
3. The app watches your **Downloads** folder. When the file has finished downloading it **moves** it to the
   server's `mods` folder and goes on to the next one.

**Leave it for later** keeps the list. The server's **Mods** tab then shows a band saying how many files are
still missing, with **Bring them now** to pick it up where you left off. The list is kept in the server's folder
(`.pending-pack-files.json`), so it survives closing the app.

Only **mods** are asked for. Packs also list resource packs and shader packs for players; a server never loads
those, so the app does not ask for them.

The app is strict about what it takes from Downloads. It only moves a file whose name is **exactly** one the pack
asked for, that has stopped growing, and that really is a valid `.jar` or `.zip`. A half-finished download, a
file with a similar name, or anything else in that folder is left alone.

## What gets installed and what does not

| Part of the pack | What the app does |
|---|---|
| Mods listed with a download | Downloaded, checked against the pack's SHA-512 and installed |
| `overrides/` and `server-overrides/` folders | Copied in (the second one wins over the first) |
| `client-overrides/` folder | Ignored: it is for players |
| Mods that only run on a player's game | **Left out**, because one is enough to stop a server |
| The *Missing Mods Checker* mod | **Left out**: it opens a window and halts the server, and the app asks for those files itself |
| The pack's `server.properties` | Only **game settings** are taken (difficulty, game mode, PvP, view distance and the like). The port, the name, who may join, online mode and RCON are always yours |
| `eula.txt`, operators, whitelist, bans | Never written by a pack |
| Any `.jar`, `.bat`, `.sh` or `.exe` at the root of the server, and the `libraries` folder | Never written by a pack: they are what the app launches |
| A world | Kept on a new server; **never copied** over an existing one |

## Safety

A modpack is a file made by a stranger, so the app treats it that way:

- **Nothing that comes with a pack is ever run.** The app does its own limited actions: downloading, checking
  and moving files, and opening a CurseForge page in your browser. If the pack ships a script or a helper
  program, it is not executed.
- Every download is checked against the hash the pack declares, and only from the hosts a modpack legitimately
  uses. A file with the wrong hash is rejected and the pack is refused as a whole.
- Every path inside a pack is checked before anything is written. A pack that tries to write outside the server
  folder, or over a protected file, is refused whole.
- The pages the app opens are only `https` pages on `curseforge.com`.
- Servers start with Java's **headless mode** on, so a mod cannot open a window on your computer. This applies to
  every server the app launches, not only those from a modpack.
- Mods inside a pack that Modrinth does not know are counted and flagged, as described above.

A mod is still code that runs on your server with the server's permissions. The app cannot tell whether a mod
is harmful. Choose packs from authors you trust.

## Limits

- Only **Modrinth `.mrpack`** packs. CurseForge packs are not supported.
- Fabric, Forge and NeoForge only.
- It **installs**; it does not update. The server remembers the pack's name and version, but there is no
  "update this modpack" yet. To move to a newer version, add the newer pack again and read the conflict screen.
- Large packs need more memory. The automatic memory mode picks a sensible amount; if a big pack runs out, raise
  it in the server's settings.

## Troubleshooting

**The list is empty or short.** It only shows packs for your server's exact loader and Minecraft version, and
only those that have a server side. Try the search box, or open a `.mrpack` you downloaded yourself.

**"This modpack is for Minecraft X with Y, and this server runs..."** The file was made for another version or
loader. Packs cannot be moved between versions: create a new server from it instead.

**The server will not start after adding a pack.** Look at the Mods tab for the band about missing files; the
server will not start until they are in. If it is not that, read the server's console: the loader names the mod
that failed. You can undo the change from `.before-modpack`.

**"A file of the modpack could not be written."** A file is in use, almost always because the server is on. Turn it
off and try again.

**Where did my old mod go?** If a pack replaced it, it is in `.before-modpack/`.
