"""Builds the app's icon images (ui/img) from real Minecraft textures and the Ferrite Hosting website's icons.

- website/assets/mc + logos : copied as-is (the app uses the same icons as the website)
- other items, sprites and potion-effect icons : copied from Mojang's client textures that the app caches
  (data/cache/assets/<version>/textures, extracted from the official client jar)
- blocks : rendered as isometric cubes, like the website's block icons

Usage: python build_icons.py [pillow-path]
"""
import os
import shutil
import sys

if len(sys.argv) > 1:
    sys.path.insert(0, sys.argv[1])
from PIL import Image

SRC = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MAIN = os.path.dirname(SRC)
WEB = os.path.join(MAIN, "website", "assets")
TEX = os.path.join(MAIN, "data", "cache", "assets", "26.3", "textures")
OUT = os.path.join(SRC, "ui", "img")
MC = os.path.join(OUT, "mc")
LOGOS = os.path.join(OUT, "logos")
os.makedirs(MC, exist_ok=True)
os.makedirs(LOGOS, exist_ok=True)

# 1) the website's icons and logos, unchanged
for f in os.listdir(os.path.join(WEB, "mc")):
    shutil.copy(os.path.join(WEB, "mc", f), os.path.join(MC, f))
for f in os.listdir(os.path.join(WEB, "logos")):
    shutil.copy(os.path.join(WEB, "logos", f), os.path.join(LOGOS, f))


def frame(path):
    """First 16x16 frame of a (possibly animated) texture."""
    im = Image.open(path).convert("RGBA")
    if im.height > im.width:
        im = im.crop((0, 0, im.width, im.width))
    return im


def tint(im, rgb):
    r, g, b = rgb
    px = im.load()
    out = im.copy()
    po = out.load()
    for y in range(im.height):
        for x in range(im.width):
            pr, pg, pb, pa = px[x, y]
            po[x, y] = (pr * r // 255, pg * g // 255, pb * b // 255, pa)
    return out


# 2) flat item textures
ITEMS = """diamond wooden_sword netherite_sword nether_star slime_ball golden_helmet bone totem_of_undying water_bucket lava_bucket
milk_bucket powder_snow_bucket gunpowder cow_spawn_egg zombie_spawn_egg creeper_spawn_egg sheep_spawn_egg wandering_trader_spawn_egg
zombified_piglin_spawn_egg phantom_membrane crossbow_standby echo_shard ominous_bottle rotten_flesh oak_boat feather turtle_helmet
compass_00 recovery_compass_00 knowledge_book spyglass flint_and_steel wheat_seeds wheat arrow goat_horn elytra iron_boots
iron_chestplate minecart snowball barrier comparator firework_rocket glow_ink_sac sugar rabbit_foot cooked_beef cod emerald book
brewing_stand bell oak_door oak_sign trident apple iron_ingot gold_ingot""".split()
for n in ITEMS:
    frame(os.path.join(TEX, "item", n + ".png")).save(os.path.join(MC, n + ".png"))

# potion with red liquid, firework star with a color
pot = frame(os.path.join(TEX, "item", "potion.png"))
liquid = tint(frame(os.path.join(TEX, "item", "potion_overlay.png")), (248, 36, 35))
Image.alpha_composite(pot, liquid).save(os.path.join(MC, "potion.png"))
star = frame(os.path.join(TEX, "item", "firework_star.png"))
Image.alpha_composite(star, tint(frame(os.path.join(TEX, "item", "firework_star_overlay.png")), (250, 200, 60))).save(os.path.join(MC, "firework_star.png"))

# 3) flat block sprites (flowers, torches...)
for n, color in [("poppy", None), ("sunflower_front", None), ("redstone_torch_off", None), ("vine", (72, 181, 24))]:
    im = frame(os.path.join(TEX, "block", n + ".png"))
    if color:
        im = tint(im, color)
    im.save(os.path.join(MC, n.replace("_front", "") + ".png"))

# 4) GUI sprites: hearts, air, empty armor slots
SPRITES = {
    "heart_absorbing": "hud/heart/absorbing_full.png",
    "air_bubble": "hud/air.png",
    "armor": "hud/armor_full.png",
    "slot_helmet": "container/slot/helmet.png",
    "slot_chestplate": "container/slot/chestplate.png",
    "slot_leggings": "container/slot/leggings.png",
    "slot_boots": "container/slot/boots.png",
    "slot_shield": "container/slot/shield.png",
}
for n, p in SPRITES.items():
    Image.open(os.path.join(TEX, "gui", "sprites", p)).convert("RGBA").save(os.path.join(MC, n + ".png"))

# 5) every potion-effect icon, as the game shows them
for f in os.listdir(os.path.join(TEX, "mob_effect")):
    Image.open(os.path.join(TEX, "mob_effect", f)).convert("RGBA").save(os.path.join(MC, "effect_" + f))


# 6) blocks as isometric cubes (128px, like the website's)
def face(tex, O, U, V, size):
    """Maps the texture onto the parallelogram O + s*U + t*V (s, t in 0..1)."""
    w, h = tex.size
    det = U[0] * V[1] - U[1] * V[0]
    m00, m01, m10, m11 = V[1] / det, -V[0] / det, -U[1] / det, U[0] / det
    data = (w * m00, w * m01, -w * (m00 * O[0] + m01 * O[1]), h * m10, h * m11, -h * (m10 * O[0] + m11 * O[1]))
    img = tex.transform((size, size), Image.AFFINE, data, resample=Image.NEAREST)
    # keep only the parallelogram
    mask = Image.new("L", (size, size), 0)
    from PIL import ImageDraw
    pts = [O, (O[0] + U[0], O[1] + U[1]), (O[0] + U[0] + V[0], O[1] + U[1] + V[1]), (O[0] + V[0], O[1] + V[1])]
    ImageDraw.Draw(mask).polygon(pts, fill=255)
    a = Image.composite(img.getchannel("A"), Image.new("L", (size, size), 0), mask)
    img.putalpha(a)
    return img


def shade(im, f):
    r, g, b, a = im.split()
    r = r.point(lambda v: int(v * f)); g = g.point(lambda v: int(v * f)); b = b.point(lambda v: int(v * f))
    return Image.merge("RGBA", (r, g, b, a))


def cube(top, left, right, out, S=128, k=4):
    Z = S * k
    m = 4 * k
    hw = (Z - 2 * m) / 2
    L = (m, m + hw / 2); T = (Z / 2, m); B = (Z / 2, m + hw); R = (Z - m, m + hw / 2)
    canvas = Image.new("RGBA", (Z, Z), (0, 0, 0, 0))
    canvas.alpha_composite(face(shade(top, 1.0), L, (T[0] - L[0], T[1] - L[1]), (B[0] - L[0], B[1] - L[1]), Z))
    canvas.alpha_composite(face(shade(left, 0.8), L, (B[0] - L[0], B[1] - L[1]), (0, hw), Z))
    canvas.alpha_composite(face(shade(right, 0.62), B, (R[0] - B[0], R[1] - B[1]), (0, hw), Z))
    canvas.resize((S, S), Image.LANCZOS).save(os.path.join(MC, out + ".png"))


def blk(n):
    return frame(os.path.join(TEX, "block", n + ".png"))


cube(blk("tnt_top"), blk("tnt_side"), blk("tnt_side"), "tnt")
cube(blk("crafting_table_top"), blk("crafting_table_front"), blk("crafting_table_side"), "crafting_table")
cube(blk("chain_command_block_side"), blk("chain_command_block_front"), blk("chain_command_block_side"), "chain_command_block")
cube(blk("repeating_command_block_side"), blk("repeating_command_block_front"), blk("repeating_command_block_side"), "repeating_command_block")
for n in ["spawner", "obsidian", "crying_obsidian", "stone", "cobblestone", "note_block", "oak_planks"]:
    cube(blk(n), blk(n), blk(n), n)

print("icons:", len(os.listdir(MC)), "| logos:", len(os.listdir(LOGOS)))
