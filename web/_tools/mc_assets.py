#!/usr/bin/env python3
"""
Generates web/assets/mc/ (.webp and the font; the working PNGs go to web/_tools/mc-src/) from the installed
Minecraft .jar: the landscape's textures, the cards' icons, the interface sprites and the game's font
as a web font.

    python web/_tools/mc_assets.py "%APPDATA%/.minecraft/versions/26.2/26.2.jar"

Needs Pillow and fontTools. The textures are Mojang's: they are taken from the game instead of
drawing them by hand so that they are identical, and only the ones the site uses are copied.

What it does with each thing:
- The textures the game tints by biome (grass, leaves, water) come in
  grey; here they are tinted with the colours of the plains, as seen in a normal game.
- The animated ones (water) are left as a vertical strip of frames; the site walks through it.
- The blocks used as icons (crafting table, chest...) are rendered in isometric view
  with the same projection as the inventory: turned 225° and 30°, side faces at 80 %
  and 60 % light.
- The font is converted from bitmap to outlines: each lit pixel is a square.
"""
import io
import json
import math
import os
import pathlib
import sys
import zipfile

from PIL import Image, ImageDraw
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools import subset

OUT = pathlib.Path(__file__).resolve().parent.parent / "assets" / "mc"      # what the site serves: .webp and the font
# The uncompressed PNGs are working material (og_images.py and make_404_art.py read them): outside
# assets/, which is published whole, so that neither the site nor search engines see them.
SRC = pathlib.Path(__file__).resolve().parent / "mc-src"
TEX = "assets/minecraft/textures/"

GRASS = (0x91, 0xBD, 0x59)     # colours of the plains
FOLIAGE = (0x77, 0xAB, 0x2F)
WATER = (0x3F, 0x76, 0xE4)


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    jar = zipfile.ZipFile(sys.argv[1])
    OUT.mkdir(parents=True, exist_ok=True)
    SRC.mkdir(parents=True, exist_ok=True)

    def load(path):
        return Image.open(io.BytesIO(jar.read(TEX + path + ".png"))).convert("RGBA")

    def save(im, name):
        im.save(SRC / (name + ".png"), optimize=True)
        if name.startswith("iso_"):   # drawn, not pixel by pixel: twice the 48 px they are shown at is enough
            im = im.resize((96, 96), Image.LANCZOS) if im.width > 96 else im
            im.save(OUT / (name + ".webp"), quality=90, method=6)
            return
        im.save(OUT / (name + ".webp"), lossless=True, method=6)   # the site only serves this one

    def tint(im, rgb):
        out = im.copy()
        px = out.load()
        for y in range(out.height):
            for x in range(out.width):
                r, g, b, a = px[x, y]
                px[x, y] = (r * rgb[0] // 255, g * rgb[1] // 255, b * rgb[2] // 255, a)
        return out

    # ---------- landscape ----------
    side = load("block/grass_block_side")
    side.alpha_composite(tint(load("block/grass_block_side_overlay"), GRASS))
    save(side, "grass_side")
    for name in ("dirt", "stone", "sand", "gravel", "oak_log", "poppy", "dandelion", "cornflower",
                 "oxeye_daisy", "azure_bluet"):
        save(load("block/" + name), name)
    save(tint(load("block/oak_leaves"), FOLIAGE), "oak_leaves")
    for name in ("short_grass", "fern", "tall_grass_bottom", "tall_grass_top", "sugar_cane"):
        save(tint(load("block/" + name), GRASS), name)
    save(tint(load("block/water_still"), WATER), "water")          # 16x512: 32 frames
    save(load("environment/celestial/sun"), "sun")
    save(load("environment/celestial/moon/full_moon"), "moon")
    save(load("environment/clouds"), "clouds")
    # Leaf particles that fall from the oaks: 12 variants in a horizontal strip.
    leaves = [tint(load("particle/leaf_%d" % i), FOLIAGE) for i in range(12)]
    strip = Image.new("RGBA", (sum(l.width for l in leaves), max(l.height for l in leaves)))
    x = 0
    for l in leaves:
        strip.paste(l, (x, 0))
        x += l.width
    save(strip, "leaf_particles")

    # Ores the visitor can mine: the blocks, what they drop and the ten stages of the crack, 16 px each.
    ores = Image.new("RGBA", (160, 48))
    for x, (ore, drop) in enumerate((("coal", "coal"), ("iron", "raw_iron"), ("gold", "raw_gold"),
                                     ("redstone", "redstone"), ("emerald", "emerald"), ("diamond", "diamond"))):
        ores.paste(load("block/%s_ore" % ore), (x * 16, 0))
        ores.paste(load("item/" + drop), (x * 16, 16))
    for x in range(10):
        ores.paste(load("block/destroy_stage_%d" % x), (x * 16, 32))
    save(ores, "ores")

    # The players of the simulation and of the README's pictures are called as the game's own skins.
    save(faces(load), "faces")
    save(busts(load), "busts")
    save(things(load, tint), "things")

    # ---------- interface ----------
    for path, name in (("gui/sprites/widget/button", "button"),
                       ("gui/sprites/widget/button_highlighted", "button_hover"),
                       ("gui/sprites/container/slot", "slot"),
                       ("gui/sprites/hud/experience_bar_background", "xp_bg"),
                       ("gui/sprites/hud/experience_bar_progress", "xp_fg")):
        save(load(path), name)
    # Green button for the download: the same sprite with the original's light and a green tone.
    for src, name in (("button", "button_green"), ("button_hover", "button_green_hover")):
        im = Image.open(SRC / (src + ".png")).convert("RGBA")
        px = im.load()
        for y in range(im.height):
            for x in range(im.width):
                r, g, b, a = px[x, y]
                l = (r + g + b) / 3 / 255
                px[x, y] = (min(255, int(96 * l)), min(255, int(212 * l)), min(255, int(56 * l)), a) if a else (0, 0, 0, 0)
        save(im, name)

    # ---------- icons ----------
    for path, name in (("item/netherite_upgrade_smithing_template", "smithing_template"), ("item/feather", "feather"),
                       ("item/totem_of_undying", "totem"), ("item/bell", "bell"), ("item/chest_minecart", "chest_minecart"),
                       ("item/hopper", "hopper"), ("item/diamond_pickaxe", "diamond_pickaxe"), ("item/spyglass", "spyglass")):
        save(load(path), name)

    first = lambda im: im.crop((0, 0, im.width, im.width))
    save(iso(load("block/crafting_table_top"), load("block/crafting_table_front"),
             load("block/crafting_table_side")), "iso_crafting")
    cb = lambda n: first(load("block/command_block_" + n))
    save(iso(cb("side"), cb("front"), cb("side")), "iso_command")
    save(iso(tint(load("block/grass_block_top"), GRASS), side, side), "iso_grass")
    save(iso(load("block/bedrock"), load("block/bedrock"), load("block/bedrock")), "iso_bedrock")
    save(iso(load("block/smithing_table_top"), load("block/smithing_table_front"),
             load("block/smithing_table_side")), "iso_smithing")
    save(chest(load("entity/chest/ender")), "iso_ender_chest")
    save(head(load("entity/player/wide/steve")), "iso_head")
    bed_part = lambda n: load("block/red_bed_" + n)
    save(bed(bed_part("head_up"), bed_part("foot_up"), bed_part("head_east"), bed_part("foot_east")), "iso_bed")

    # ---------- font ----------
    build_font(jar)
    print("Done:", len(list(OUT.iterdir())), "files in", OUT)


# In this order in the strip: demo.js and tools/media-recorder count on it.
SKINS = ("alex", "ari", "efe", "kai", "makena", "noor", "steve", "sunny", "zuri")


# What a player's profile shows in the simulation, 16 to a row and in the order of THINGS in demo.js, which
# finds each one by its place. Those of a mob are its face, cut out of its texture (x, y, side).
THINGS = """block/stone block/deepslate block/dirt block/netherrack block/sand block/oak_log block/gravel block/andesite
    block/cobblestone block/tuff block/granite block/diorite block/clay block/obsidian block/iron_ore block/coal_ore
    block/redstone_ore block/copper_ore block/lapis_ore block/gold_ore block/diamond_ore block/emerald_ore
    block/nether_quartz_ore block/ancient_debris_side item/diamond_pickaxe block/torch block/oak_planks block/stone_bricks
    item/bread item/cooked_beef item/stone_axe item/water_bucket block/glass block/ladder item/bow item/iron_pickaxe
    item/iron_shovel item/fishing_rod item/stick item/iron_ingot item/raw_iron block/cobbled_deepslate item/rotten_flesh
    item/bone item/string item/arrow item/coal item/wheat_seeds
    zombie/zombie:8,8,8 skeleton/skeleton:8,8,8 creeper/creeper:8,8,8 spider/spider:40,12,8 enderman/enderman:8,8,8
    cow/cow:6,6,8 pig/pig:8,8,8 zombie/drowned:8,8,8 blaze:8,8,8 illager/pillager:8,8,8
    item/clock_00 item/experience_bottle item/golden_apple block/grass_block_side item/ender_eye item/diamond_sword
    item/iron_boots item/elytra item/oak_boat item/saddle item/minecart item/wheat item/emerald item/rabbit_foot
    item/chest_minecart item/enchanted_book block/red_wool block/crafting_table_front item/lava_bucket item/iron_chestplate
    item/diamond item/flint_and_steel item/stone_pickaxe item/iron_sword block/polished_blackstone_bricks
    item/crossbow_standby""".split()


def things(load, tint):
    sheet = Image.new("RGBA", (256, (len(THINGS) + 15) // 16 * 16))
    for i, name in enumerate(THINGS):
        path, _, face = name.partition(":")
        if face:
            x, y, side = map(int, face.split(","))
            im = load("entity/" + path).crop((x, y, x + side, y + side)).resize((16, 16), Image.NEAREST)
        else:
            im = load(path).crop((0, 0, 16, 16))
            if path == "block/grass_block_side":
                im.alpha_composite(tint(load(path + "_overlay"), GRASS))
        sheet.paste(im, (i % 16 * 16, i // 16 * 16))
    return sheet


def busts(load):
    """The same players from the waist up and seen from the front, 16x18 each: both layers of the skin."""
    strip = Image.new("RGBA", (16 * len(SKINS), 18))
    for i, name in enumerate(SKINS):
        arm = 3 if name == "alex" else 4
        skin = load("entity/player/%s/%s" % ("slim" if arm == 3 else "wide", name))
        one = Image.new("RGBA", (16, 20))
        for x, y, w, h, tx, ty in ((20, 20, 8, 12, 4, 8), (44, 20, arm, 12, 4 - arm, 8), (36, 52, arm, 12, 12, 8),
                                   (20, 36, 8, 12, 4, 8), (44, 36, arm, 12, 4 - arm, 8), (52, 52, arm, 12, 12, 8),
                                   (8, 8, 8, 8, 4, 0), (40, 8, 8, 8, 4, 0)):
            one.alpha_composite(skin.crop((x, y, x + w, y + h)), (tx, ty))
        strip.paste(one.crop((0, 0, 16, 18)), (i * 16, 0))
    return strip


def faces(load):
    """The faces of the default skins in a strip, 8 px each, with the outer layer (hair, hats) over them."""
    strip = Image.new("RGBA", (8 * len(SKINS), 8))
    for i, name in enumerate(SKINS):
        skin = load("entity/player/%s/%s" % ("slim" if name == "alex" else "wide", name))
        face = skin.crop((8, 8, 16, 16))
        face.alpha_composite(skin.crop((40, 8, 48, 16)))
        strip.paste(face, (i * 8, 0))
    return strip


# ---------------------------------------------------------------- isometric
S = 8   # output pixels per texel


def proj(x, y, z):
    c = math.cos(math.radians(45))
    return ((x - z) * c, (x + z) * c * math.sin(math.radians(30)) - y * math.cos(math.radians(30)))


def face(draw, tex, origin, u, v, shade, off):
    """Each texel is a parallelogram origin + i*u + j*v."""
    for j in range(tex.height):
        for i in range(tex.width):
            r, g, b, a = tex.getpixel((i, j))
            if a < 10:
                continue
            pts = []
            for di, dj in ((0, 0), (1, 0), (1, 1), (0, 1)):
                p = [origin[k] + (i + di) * u[k] + (j + dj) * v[k] for k in range(3)]
                px, py = proj(*p)
                pts.append(((px - off[0]) * S, (py - off[1]) * S))
            draw.polygon(pts, fill=(int(r * shade), int(g * shade), int(b * shade), 255))


def canvas_for(w, h, d):
    corners = [proj(x, y, z) for x in (0, w) for y in (0, h) for z in (0, d)]
    minx = min(c[0] for c in corners)
    miny = min(c[1] for c in corners)
    W = int(math.ceil((max(c[0] for c in corners) - minx) * S)) + 2
    H = int(math.ceil((max(c[1] for c in corners) - miny) * S)) + 2
    im = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    return im, ImageDraw.Draw(im), (minx, miny)


def fit(im, size=128):
    out = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    k = min(size / im.width, size / im.height)
    r = im.resize((round(im.width * k), round(im.height * k)), Image.LANCZOS)
    out.alpha_composite(r, ((size - r.width) // 2, (size - r.height) // 2))
    return out


def box(w, h, d, top, left, right):
    """A box of w x h x d texels with its three visible faces."""
    im, dr, off = canvas_for(w, h, d)
    face(dr, left, (0, h, d), (1, 0, 0), (0, -1, 0), 0.8, off)
    face(dr, right, (w, h, d), (0, 0, -1), (0, -1, 0), 0.6, off)
    face(dr, top, (0, h, 0), (1, 0, 0), (0, 0, 1), 1.0, off)
    return fit(im)


def iso(top, left, right):
    return box(16, 16, 16, top, left, right)


def head(skin):
    """A player's head: a cube of 8 texels cut out of the skin (top, face and side)."""
    part = lambda x, y: skin.crop((x, y, x + 8, y + 8))
    return box(8, 8, 8, part(8, 0), part(8, 8), part(0, 8))


def bed(head_up, foot_up, head_side, foot_side):
    """The bed takes two blocks in depth and is under one high: head and foot are joined."""
    top = Image.new("RGBA", (16, 32))
    top.paste(head_up, (0, 0))
    top.paste(foot_up, (0, 16))
    trim = lambda im: im.crop((0, im.getbbox()[1], im.width, im.getbbox()[3]))
    head_side, foot_side = trim(head_side), trim(foot_side)
    h = max(head_side.height, foot_side.height)
    long_side = Image.new("RGBA", (32, h))
    long_side.paste(foot_side, (0, h - foot_side.height))
    long_side.paste(head_side, (16, h - head_side.height))
    return box(16, h, 32, top, long_side.crop((0, 0, 16, h)), long_side)


def chest(tex):
    """The chest is an entity: its 64x64 texture brings a box (10 high) and a lid (5 high)."""
    crop = lambda x, y, w, h: tex.crop((x, y, x + w, y + h))
    im, dr, off = canvas_for(14, 15, 14)
    face(dr, crop(42, 33, 14, 10), (0, 10, 14), (1, 0, 0), (0, -1, 0), 0.8, off)
    face(dr, crop(28, 33, 14, 10), (14, 10, 14), (0, 0, -1), (0, -1, 0), 0.6, off)
    face(dr, crop(42, 14, 14, 5), (0, 15, 14), (1, 0, 0), (0, -1, 0), 0.8, off)
    face(dr, crop(28, 14, 14, 5), (14, 15, 14), (0, 0, -1), (0, -1, 0), 0.6, off)
    face(dr, crop(28, 0, 14, 14).transpose(Image.FLIP_TOP_BOTTOM), (0, 15, 0), (1, 0, 0), (0, 0, 1), 1.0, off)
    face(dr, crop(1, 1, 2, 4), (6, 11, 15), (1, 0, 0), (0, -1, 0), 0.8, off)
    return fit(im)


# ---------------------------------------------------------------- font
P = 128          # units per game pixel; the em is 8 pixels


def build_font(jar):
    """The game's font as WOFF. At 16 px each game pixel takes 2 px of screen.

    Only the latin alphabet is kept (the site's five languages) so that it weighs little.
    """
    providers = json.loads(jar.read("assets/minecraft/font/include/default.json"))["providers"]
    space = json.loads(jar.read("assets/minecraft/font/include/space.json"))["providers"][0]["advances"]
    glyphs = {}
    for prov in providers:           # in the game the first provider that has the character wins
        if prov["type"] != "bitmap":
            continue
        im = Image.open(io.BytesIO(jar.read(TEX + prov["file"].split(":")[1]))).convert("RGBA")
        rows = prov["chars"]
        cw, ch = im.width // len(rows[0]), im.height // len(rows)
        scale = prov.get("height", 8) / ch
        for r, line in enumerate(rows):
            for c, char in enumerate(line):
                cp = ord(char)
                if cp == 0 or cp in glyphs:
                    continue
                px = im.crop((c * cw, r * ch, (c + 1) * cw, (r + 1) * ch)).load()
                on = [(x, y) for y in range(ch) for x in range(cw) if px[x, y][3] > 127]
                if on:
                    glyphs[cp] = (on, max(x for x, _ in on) + 1, scale, prov["ascent"])

    order, cmap = [".notdef", "space"], {32: "space"}
    pen = TTGlyphPen(None)
    for x0, x1 in ((0, 5),):
        pen.moveTo((x0 * P, 0)); pen.lineTo((x0 * P, 7 * P)); pen.lineTo((x1 * P, 7 * P)); pen.lineTo((x1 * P, 0)); pen.closePath()
    outlines = {".notdef": pen.glyph(), "space": TTGlyphPen(None).glyph()}
    advance = {".notdef": 6 * P, "space": int(space.get(" ", 4)) * P}
    for cp, (on, width, scale, ascent) in sorted(glyphs.items()):
        if cp == 32:
            continue
        name = "u%04X" % cp
        order.append(name)
        cmap[cp] = name
        pen = TTGlyphPen(None)
        s = P * scale
        rows = {}
        for x, y in on:
            rows.setdefault(y, []).append(x)
        for y, xs in rows.items():
            xs.sort()
            runs, start = [], xs[0]
            for a, b in zip(xs, xs[1:] + [None]):
                if b != a + 1:
                    runs.append((start, a))
                    start = b
            top = (ascent - y) * s
            for a, b in runs:
                pen.moveTo((a * s, top - s)); pen.lineTo((a * s, top)); pen.lineTo(((b + 1) * s, top)); pen.lineTo(((b + 1) * s, top - s)); pen.closePath()
        outlines[name] = pen.glyph()
        advance[name] = int(round((width * scale + 1) * P))

    fb = FontBuilder(8 * P, isTTF=True)
    fb.setupGlyphOrder(order)
    fb.setupCharacterMap(cmap)
    fb.setupGlyf(outlines)
    fb.setupHorizontalMetrics({n: (advance[n], 0) for n in order})
    fb.setupHorizontalHeader(ascent=9 * P, descent=-3 * P)
    fb.setupNameTable({"familyName": "Minecraft Web", "styleName": "Regular"})
    fb.setupOS2(sTypoAscender=9 * P, sTypoDescender=-3 * P, sTypoLineGap=0,
                usWinAscent=10 * P, usWinDescent=3 * P, fsSelection=0x40)
    fb.setupPost()

    opts = subset.Options()
    opts.flavor = "woff"
    sub = subset.Subsetter(opts)
    sub.populate(unicodes=list(range(0x20, 0x250)) + list(range(0x2010, 0x2040)) + [0x20AC, 0x2122, 0x2192])
    sub.subset(fb.font)
    fb.font.flavor = "woff"
    fb.font.save(OUT / "minecraft.woff")


if __name__ == "__main__":
    main()
