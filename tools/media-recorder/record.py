#!/usr/bin/env python3
"""
Records the GIFs and screenshots of the README, in English and Spanish:

    python tools/media-recorder/record.py tour              one scene (several names, or all)
    python tools/media-recorder/record.py --publish tour    copies what was recorded, once looked at, to
                                                            docs/media and docs/screenshots

What it records goes to tools/media-recorder/out/<en|es>, each GIF with a .sheet.png of its frames to look at.
It drives the real window without showing anything on screen, with made-up servers and a temporary home that is
deleted at the end: the servers, settings and Playit account of whoever runs it are not read or written.

Needs the .NET SDK of the app and Pillow (pip install Pillow). All scenes but console, chat, backups, update
and invite use the Internet for real: the store, the list of Minecraft versions and the ping to Playit are those of the moment.
"""
import argparse
import os
import pathlib
import shutil
import subprocess
import sys
import tempfile
from concurrent.futures import ThreadPoolExecutor

from make_gif import contact_sheet, make_gif
from PIL import Image

HERE = pathlib.Path(__file__).resolve().parent
ROOT = HERE.parents[1]
OUT = HERE / "out"
RECORDER = HERE / "bin" / "Release" / "net10.0" / "MediaRecorder.dll"

GIFS = ["tour", "create", "world", "internet", "network", "mods", "console", "chat", "backups", "update", "invite"]
STILLS = ["screenshots", "views"]
SCENES = GIFS + STILLS
LANGUAGES = ["en", "es"]

# The part of the window that docs/screenshots shows, when it is not all of it. It is 1600x900, 1100 for players.
CROPS = {"players": (370, 330, 1600, 1095), "player-profile": (370, 330, 1600, 1095),
         "player-blocks": (370, 330, 1600, 1095), "settings": (370, 0, 1600, 900),
         "mods-plugins": (370, 330, 1600, 1495)}
TIMEOUT = 600


def isolated_environment(home):
    """The environment of the recorder: every folder the app asks the system for is inside home."""
    roaming, local, temp = home / "AppData" / "Roaming", home / "AppData" / "Local", home / "temp"
    mac = home / "Library" / "Application Support"
    for folder in (roaming, local, temp, mac):   # .NET answers "" for one that does not exist
        folder.mkdir(parents=True)
    env = dict(os.environ)
    # Windows works the application data out from USERPROFILE and ignores APPDATA; Linux and macOS use HOME.
    env.update(MEDIA_RECORDER_HOME=str(home), USERPROFILE=str(home), HOME=str(home),
               APPDATA=str(roaming), LOCALAPPDATA=str(local), XDG_CONFIG_HOME=str(roaming),
               XDG_DATA_HOME=str(local), XDG_CACHE_HOME=str(local), TEMP=str(temp), TMP=str(temp),
               TMPDIR=str(temp))
    return env


def record(scene, lang):
    """Records a scene in a process of its own and returns the folder with the folders of its frames."""
    frames = OUT / "frames" / lang / scene
    shutil.rmtree(frames, ignore_errors=True)
    home = pathlib.Path(tempfile.mkdtemp(prefix="mcl-media-")).resolve()
    try:
        subprocess.run(["dotnet", str(RECORDER), str(frames), lang, scene], check=True, timeout=TIMEOUT,
                       env=isolated_environment(home))
    finally:
        shutil.rmtree(home, ignore_errors=True)
    return frames


def finish(scene, lang, frames):
    """Turns the frames into what is published."""
    out = OUT / lang
    out.mkdir(parents=True, exist_ok=True)
    if scene in GIFS:
        make_gif(frames / scene, out / (scene + ".gif"))
        return
    target = out / scene
    shutil.rmtree(target, ignore_errors=True)
    target.mkdir()
    for folder in sorted(p for p in frames.iterdir() if p.is_dir()):
        picture = Image.open(sorted(folder.glob("f*.png"))[-1]).convert("RGB")
        if scene == "screenshots" and folder.name in CROPS:
            picture = picture.crop(CROPS[folder.name])
        picture.save(target / (folder.name + ".png"), optimize=True)
    contact_sheet([Image.open(p) for p in sorted(target.glob("*.png"))], out / (scene + ".sheet.png"))


def publish(scene):
    """Copies a scene over the pictures of the README. The screenshots there are the English ones."""
    if scene in GIFS:
        copies = [(OUT / lang / (scene + ".gif"), ROOT / "docs" / "media" / lang / (scene + ".gif"))
                  for lang in LANGUAGES]
    elif scene == "screenshots":
        copies = [(p, ROOT / "docs" / "screenshots" / p.name) for p in (OUT / "en" / scene).glob("*.png")]
    else:
        copies = []
    missing = [str(source) for source, _ in copies if not source.exists()]
    if missing or not copies:
        sys.exit(f"Nothing to publish for {scene}: record it first. {' '.join(missing)}")
    for source, target in copies:
        shutil.copyfile(source, target)
        print("published", target.relative_to(ROOT).as_posix())


def main():
    parser = argparse.ArgumentParser(description="Records the GIFs and screenshots of the README.")
    parser.add_argument("scenes", nargs="+", choices=SCENES + ["all"], metavar="scene",
                        help="all, or any of: " + ", ".join(SCENES))
    parser.add_argument("--publish", action="store_true", 
                        help="record nothing: copy what is in out/ over the pictures of the README")
    parser.add_argument("--no-build", action="store_true", help="use the recorder as it was last built")
    args = parser.parse_args()
    scenes = SCENES if "all" in args.scenes else list(dict.fromkeys(args.scenes))

    if args.publish:   # apart from recording, so that what is published is what somebody looked at
        for scene in scenes:
            if scene != "views":
                publish(scene)
        return

    if not args.no_build:
        subprocess.run(["dotnet", "build", str(HERE), "-c", "Release", "-v", "quiet", "-nologo"],
                       check=True)
    for scene in scenes:
        print(f"--- {scene}", flush=True)
        with ThreadPoolExecutor(len(LANGUAGES)) as pool:   # both languages at once
            list(pool.map(lambda lang: finish(scene, lang, record(scene, lang)), LANGUAGES))
    print("Look at the .sheet.png files in", OUT, "and then run it again with --publish")


if __name__ == "__main__":
    try:
        main()
    except (subprocess.CalledProcessError, subprocess.TimeoutExpired) as error:
        sys.exit(f"Stopped: {error}")
