"""Turns a recorded scene (its frames and manifest.tsv) into a GIF with a drawn cursor and click rings."""
from PIL import Image, ImageChops, ImageDraw

WIDTH = 900   # what the README shows
SCALE = 2     # the cursor is drawn larger and shrunk with the frame, so its edges are smooth
ARROW = [(0, 0), (0, 21), (5, 16), (9, 25), (13, 23), (9, 15), (16, 15)]
ACCENT = (88, 166, 255)


def draw_cursor(image, x, y, click):
    """The pointer at a point; click is 0 for none, 1 pressed and 2 released, a wider and fainter ring."""
    draw = ImageDraw.Draw(image, "RGBA")
    if click:
        radius = (14 if click == 1 else 24) * SCALE
        alpha = 200 if click == 1 else 110
        draw.ellipse([x - radius, y - radius, x + radius, y + radius], fill=ACCENT + (60,),
                     outline=ACCENT + (alpha,), width=3 * SCALE)
    points = [(x + px * SCALE * 0.9, y + py * SCALE * 0.9) for px, py in ARROW]
    draw.polygon(points, fill=(255, 255, 255, 255), outline=(0, 0, 0, 255))
    draw.line(points + [points[0]], fill=(0, 0, 0, 255), width=SCALE)


def contact_sheet(pictures, out):
    """Up to twelve of the pictures side by side, to review a scene at a glance."""
    count = min(12, len(pictures))
    pick = [pictures[round(i * (len(pictures) - 1) / max(1, count - 1))] for i in range(count)]   # first and last too
    width, height = 480, max(round(p.height * 480 / p.width) for p in pick)
    sheet = Image.new("RGB", (width * 3, height * ((len(pick) + 2) // 3)), (40, 40, 40))
    for i, picture in enumerate(pick):
        small = picture.convert("RGB").resize((width, round(picture.height * width / picture.width)))
        sheet.paste(small, ((i % 3) * width, (i // 3) * height))
    sheet.save(out)


def make_gif(scene, out):
    """Writes out and, beside it, its contact sheet."""
    frames, durations = [], []
    for row in (scene / "manifest.tsv").read_text().splitlines():
        name, x, y, ms, click = row.split("\t")
        image = Image.open(scene / name).convert("RGB")
        big = image.resize((image.width * SCALE, image.height * SCALE), Image.NEAREST)
        draw_cursor(big, float(x) * SCALE, float(y) * SCALE, int(click))
        small = big.resize((WIDTH, round(image.height * WIDTH / image.width)), Image.LANCZOS)
        if frames and not ImageChops.difference(small, frames[-1]).getbbox():
            durations[-1] += int(ms)
            continue
        frames.append(small)
        durations.append(int(ms))

    # One palette for the whole GIF, so colours do not shimmer from frame to frame.
    sample = frames[:: max(1, len(frames) // 8)]
    mosaic = Image.new("RGB", (WIDTH, sum(f.height for f in sample)))
    for i, frame in enumerate(sample):
        mosaic.paste(frame, (0, i * frame.height))
    palette = mosaic.quantize(colors=255, method=Image.Quantize.MEDIANCUT)
    indexed = [f.quantize(palette=palette, dither=Image.Dither.NONE) for f in frames]
    durations[-1] += 1500   # a pause before it starts again
    indexed[0].save(out, save_all=True, append_images=indexed[1:], duration=durations, loop=0, optimize=True,
                    disposal=1)
    contact_sheet(frames, out.with_suffix(".sheet.png"))
    print(f"{out.parent.name}/{out.name}: {len(frames)} frames, {sum(durations) / 1000:.1f} s, "
          f"{out.stat().st_size / 1e6:.2f} MB", flush=True)
