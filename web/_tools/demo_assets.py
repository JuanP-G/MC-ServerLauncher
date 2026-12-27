#!/usr/bin/env python3
"""
Writes what the landing's interactive demo (web/assets/demo/demo.js) needs from the app:

    python web/_tools/demo_assets.py [folder of @fluentui/svg-icons/icons]

- data.<lang>.js: the app's own texts, taken from McServerLauncher/Resources/Strings*.resx. Only the
  keys demo.js names in quotes are copied, plus the store's descriptions and the last release notes.
- types/*.webp: the logos of the server types.
- icons.js: the outlines of the Fluent icons (MIT) that demo.js names. Only with the folder.

The texts the app does not have live in web/_i18n/demo.json; a language without them is skipped.
"""
import json
import pathlib
import re
import sys
import xml.etree.ElementTree as ET

from PIL import Image, ImageSequence

WEB = pathlib.Path(__file__).resolve().parent.parent
RES = WEB.parent / "McServerLauncher" / "Resources"
OUT = WEB / "assets" / "demo"
LANGS = {"es": ("Español", "es-ES", ""), "en": ("English", "en-US", ".en"), "de": ("Deutsch", "de-DE", ".de"),
         "fr": ("Français", "fr-FR", ".fr"), "pt": ("Português (BR)", "pt-BR", ".pt")}
NEWS = 7


def resx(suffix):
    root = ET.parse(RES / ("Strings%s.resx" % suffix)).getroot()
    return {d.get("name"): d.findtext("value") for d in root.findall("data")}


def picture(version, name, code):
    """The picture of a release note as WebP, in the language of the page or, like the app, in English."""
    folder = RES / "Releases" / "Media" / version
    source = next(f for f in (folder / code / name, folder / "en" / name, folder / "es" / name) if f.exists())
    target = OUT / "news" / ("%s-%s-%s.webp" % (version, source.parent.name, source.stem))
    im = Image.open(source)
    if not target.exists():
        target.parent.mkdir(exist_ok=True)
        frames = [f.convert("RGB") for f in ImageSequence.Iterator(im)]
        wait = [f.info.get("duration", 100) for f in ImageSequence.Iterator(im)]
        frames[0].save(target, quality=82, method=6, **({"save_all": True, "append_images": frames[1:], "duration": wait, "loop": 0} if len(frames) > 1 else {}))
    return [target.name, im.width, im.height]


def say(texts, code):
    """A text of the release notes in a language or, like the app, in English when it is not translated."""
    return texts.get(code) or texts["en"]


def note(version, n, code):
    """A note with everything its two tabs show in the app; what it does not have is left out."""
    out = {"kind": n["kind"], "title": say(n["title"], code), "text": say(n["summary"], code), "areas": ["News_Area_" + a for a in n["areas"]],
           "body": [[say(x["heading"], code), say(x["body"], code)] for x in n.get("sections", [])],
           "media": [{"src": picture(version, m["file"], code), "text": say(m["caption"], code), **({"after": picture(version, m["after"], code)} if "after" in m else {})} for m in n.get("media", [])],
           "code": [[c["file"], c["status"] == "new", c.get("pr"), say(c["what"], code), say(c["how"], code), say(c["why"], code)] for c in n.get("changes", [])],
           "prs": n.get("prs") or sorted({c["pr"] for c in n.get("changes", []) if c.get("pr")})}
    if n.get("steps"):
        out["steps"] = [say(n["steps"]["title"], code), [say(x, code) for x in n["steps"]["items"]]]
    if n.get("callout"):
        out["call"] = [n["callout"]["kind"], say(n["callout"]["text"], code)]
    return {k: v for k, v in out.items() if v}


def main():
    js = (OUT / "demo.js").read_text(encoding="utf-8")
    quoted = set(re.findall(r"'([A-Za-z]\w*)'", js))
    # The areas of the release notes are named in the notes, not in demo.js.
    areas = lambda n: ["News_Area_" + a for a in n["areas"]]
    neutral = resx("")
    keys = quoted & set(neutral)
    missing = sorted(k for k in quoted if re.match(r"^[A-Z][A-Za-z]+_\w+$", k) and k not in neutral)
    if missing:
        sys.exit("ERROR: demo.js names texts the app does not have: " + ", ".join(missing))

    slugs = set(re.findall(r"slug: '([\w-]+)'", js))
    store = {v["slug"]: v for v in json.loads((RES / "store-summaries.json").read_text(encoding="utf-8"))["summaries"].values()}
    lost = sorted(slugs - set(store))
    if lost:
        sys.exit("ERROR: without a description in store-summaries.json: " + ", ".join(lost))

    releases = [json.loads(p.read_text(encoding="utf-8")) for p in (RES / "Releases").glob("*.json")]
    # As in the app: a release without a headline is called by its only note.
    for r in releases:
        if not r.get("headline") and len(r["notes"]) == 1:
            r["headline"] = r["notes"][0]["title"]
    releases = sorted((r for r in releases if r.get("headline")), key=lambda r: [int(x) for x in r["version"].split(".")], reverse=True)[:NEWS]
    keys = sorted(keys | {a for r in releases for n in r["notes"] for a in areas(n)})
    used = set(re.findall(r"tag: '(\w+)'", js))
    tags = {t["id"]: t for t in json.loads((RES / "store-tags.json").read_text(encoding="utf-8"))["tags"] if t["id"] in used}
    own = json.loads((WEB / "_i18n" / "demo.json").read_text(encoding="utf-8"))

    for code, (_, locale, suffix) in LANGS.items():
        if code not in own:
            print("%s: skipped, no texts in web/_i18n/demo.json" % code)
            continue
        texts = resx(suffix)
        up = "" if code == "es" else "../"
        data = {
            "lang": code, "locale": locale, "langs": [[c, l[0]] for c, l in LANGS.items()],
            "langUrls": {c: (up + ("" if c == "es" else c + "/")) or "./" for c in LANGS},
            "app": {k: texts.get(k) or neutral[k] for k in keys}, "own": own[code],
            "store": {s: {"title": store[s]["title"], "text": store[s][code], **({} if code == "en" else {"en": store[s]["en"]})} for s in sorted(slugs)},
            "tags": {i: [t["name"][code] if "name" in t else t["labels"][code], t["color"]] for i, t in sorted(tags.items())},
            "news": [{"version": r["version"], "date": r["date"], "title": say(r["headline"], code),
                      "notes": [note(r["version"], n, code) for n in r["notes"]]} for r in releases],
        }
        target = OUT / ("data.%s.js" % code)
        target.write_text("window.MCSL_DEMO = " + json.dumps(data, ensure_ascii=False, separators=(",", ":")) + ";\n", encoding="utf-8", newline="\n")
        print("%s -> %s (%d texts, %d KB)" % (code, target.name, len(keys), target.stat().st_size // 1024))

    (OUT / "types").mkdir(exist_ok=True)
    for png in (RES / "TypeLogos").glob("*.png"):
        im = Image.open(png).convert("RGBA")
        im.thumbnail((72, 72), Image.LANCZOS)
        im.save(OUT / "types" / (png.stem + ".webp"), quality=90, method=6)

    if len(sys.argv) > 1:
        folder, icons = pathlib.Path(sys.argv[1]), {}
        for name in sorted(quoted):
            # "beaker" is the outline and "beaker_filled" the solid one.
            source = folder / (name.replace("_filled", "_20_filled.svg") if name.endswith("_filled") else name + "_20_regular.svg")
            if not source.exists():
                continue
            svg = source.read_text(encoding="utf-8")
            icons[name] = " ".join(re.findall(r' d="([^"]+)"', svg))
        (OUT / "icons.js").write_text("/* Fluent UI System Icons, MIT licence: https://github.com/microsoft/fluentui-system-icons */\n"
                                      "window.MCSL_ICONS = " + json.dumps(icons, separators=(",", ":")) + ";\n", encoding="utf-8", newline="\n")
        print("icons.js: %d icons" % len(icons))


if __name__ == "__main__":
    main()
