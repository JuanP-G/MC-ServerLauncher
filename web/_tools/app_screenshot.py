#!/usr/bin/env python3
"""
Copies the README's main screenshot to the website, in the sizes the landing asks for:

    python web/_tools/app_screenshot.py

web/assets/app-screenshot.jpg goes in the pictures of a shared link (og_images.py, to be run afterwards), and
app-screenshot-<width>.webp is what the landing shows until its simulation loads.
"""
import pathlib

from PIL import Image

WEB = pathlib.Path(__file__).resolve().parent.parent
SOURCE = WEB.parent / "docs" / "screenshots" / "main.png"
ASSETS = WEB / "assets"
WIDTHS = (640, 960, 1600)

picture = Image.open(SOURCE).convert("RGB")
picture.save(ASSETS / "app-screenshot.jpg", quality=88, optimize=True, progressive=True)
for width in WIDTHS:
    size = (width, round(picture.height * width / picture.width))
    picture.resize(size, Image.LANCZOS).save(ASSETS / f"app-screenshot-{width}.webp", quality=84, method=6)
    print(f"app-screenshot-{width}.webp")
