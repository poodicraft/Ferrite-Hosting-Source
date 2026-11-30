"""Makes the Android launcher icons and splash screens from the logo renders in assets/logo.

Usage: python android_icons.py [pillow-path]
"""
import os
import sys

if len(sys.argv) > 1:
    sys.path.insert(0, sys.argv[1])
from PIL import Image, ImageDraw

SRC = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LOGO = os.path.join(SRC, "assets", "logo")
RES = os.path.join(SRC, "mobile", "android", "app", "src", "main", "res")

tile = Image.open(os.path.join(LOGO, "tile.png")).convert("RGBA").crop((20, 20, 1004, 1004))
small = Image.open(os.path.join(LOGO, "small.png")).convert("RGBA").crop((20, 20, 1004, 1004))
fg = Image.open(os.path.join(LOGO, "fg.png")).convert("RGBA")
bg = Image.open(os.path.join(LOGO, "bg.png")).convert("RGBA")


def rs(im, n):
    return im.resize((n, n), Image.Resampling.LANCZOS)


def round_icon(n):
    # full-bleed background + art, cut to a circle
    big = Image.alpha_composite(bg.copy(), fg)
    big = rs(big, n * 4)
    mask = Image.new("L", big.size, 0)
    ImageDraw.Draw(mask).ellipse((0, 0, big.size[0] - 1, big.size[1] - 1), fill=255)
    out = Image.new("RGBA", big.size, (0, 0, 0, 0))
    out.paste(big, (0, 0), mask)
    return rs(out, n)


legacy = {"mdpi": 48, "hdpi": 72, "xhdpi": 96, "xxhdpi": 144, "xxxhdpi": 192}
for d, n in legacy.items():
    folder = os.path.join(RES, f"mipmap-{d}")
    os.makedirs(folder, exist_ok=True)
    (rs(small if n <= 72 else tile, n)).save(os.path.join(folder, "ic_launcher.png"))
    round_icon(n).save(os.path.join(folder, "ic_launcher_round.png"))
    a = round(n * 108 / 48)
    rs(fg, a).save(os.path.join(folder, "ic_launcher_foreground.png"))
    rs(bg, a).convert("RGB").save(os.path.join(folder, "ic_launcher_background.png"))

# splash screens: keep each file's size, draw the background and the logo in the middle
for root, _, files in os.walk(RES):
    for f in files:
        if f != "splash.png":
            continue
        p = os.path.join(root, f)
        w, h = Image.open(p).size
        s = max(w, h)
        canvas = rs(bg, s).crop(((s - w) // 2, (s - h) // 2, (s - w) // 2 + w, (s - h) // 2 + h))
        logo = rs(tile, int(min(w, h) * 0.42))
        canvas.alpha_composite(logo, ((w - logo.size[0]) // 2, (h - logo.size[1]) // 2))
        canvas.convert("RGB").save(p)

# remove the template's vector launcher drawables (our PNGs replace them)
for p in [os.path.join(RES, "drawable", "ic_launcher_background.xml"), os.path.join(RES, "drawable-v24", "ic_launcher_foreground.xml")]:
    if os.path.exists(p):
        os.remove(p)
print("android icons done")
