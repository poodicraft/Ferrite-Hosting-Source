"""Builds the app logo (SVG): a grass block that is also a glowing server rack, with an orbit ring and satellite.

Usage: python make_logo.py <out.svg> [variant]
  variant = tile (default: rounded app tile), small (tile, simplified for 16-48 px),
            fg (art only, scaled into the Android adaptive-icon safe zone), bg (full-bleed background only),
            art (art only, transparent, no tile)
"""
import math
import random
import sys

random.seed(11)
W = 1024
variant = sys.argv[2] if len(sys.argv) > 2 else "tile"
small = variant == "small"
cx, top, s, h = 512, 292, 250, 290          # cube center x, top y, half width, side height
T, R, B, L = (cx, top), (cx + s, top + s * 0.58), (cx, top + s * 1.16), (cx - s, top + s * 0.58)
Ld, Bd, Rd = (L[0], L[1] + h), (B[0], B[1] + h), (R[0], R[1] + h)
RING = dict(x=512, y=716, rx=432, ry=108, rot=-11)


def pt(p):
    return f"{p[0]:.1f},{p[1]:.1f}"


def quad(o, e1, e2, u0, u1, v0, v1):
    """Parallelogram inside a face: origin o, edge vectors e1 (u) and e2 (v)."""
    def P(u, v):
        return (o[0] + e1[0] * u + e2[0] * v, o[1] + e1[1] * u + e2[1] * v)
    return " ".join(pt(P(u, v)) for u, v in ((u0, v0), (u1, v0), (u1, v1), (u0, v1)))


def ring_point(deg):
    a = math.radians(deg)
    lx, ly = RING["rx"] * math.cos(a), RING["ry"] * math.sin(a)
    r = math.radians(RING["rot"])
    return (RING["x"] + lx * math.cos(r) - ly * math.sin(r), RING["y"] + lx * math.sin(r) + ly * math.cos(r))


parts = []
add = parts.append
add(f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {W} {W}" width="{W}" height="{W}">')
add("""<defs>
<linearGradient id="tile" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#43209a"/><stop offset=".55" stop-color="#1e1b60"/><stop offset="1" stop-color="#0a1736"/></linearGradient>
<radialGradient id="glow" cx=".5" cy=".55" r=".5"><stop offset="0" stop-color="#3dffc0" stop-opacity=".5"/><stop offset=".6" stop-color="#3dffc0" stop-opacity=".07"/><stop offset="1" stop-color="#3dffc0" stop-opacity="0"/></radialGradient>
<linearGradient id="left" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#3c3f60"/><stop offset="1" stop-color="#25273f"/></linearGradient>
<linearGradient id="right" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#2b2d48"/><stop offset="1" stop-color="#17182b"/></linearGradient>
<linearGradient id="ring" gradientUnits="userSpaceOnUse" x1="-440" y1="0" x2="440" y2="0"><stop offset="0" stop-color="#45f0ff"/><stop offset=".5" stop-color="#9b7bff"/><stop offset="1" stop-color="#ff7ad9"/></linearGradient>
<filter id="soft" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="18"/></filter>
<filter id="bloom" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="6" result="b"/><feMerge><feMergeNode in="b"/><feMergeNode in="SourceGraphic"/></feMerge></filter>
<clipPath id="ringBack"><rect x="-600" y="-400" width="1200" height="400"/></clipPath>
<clipPath id="ringFront"><rect x="-600" y="0" width="1200" height="400"/></clipPath>
<clipPath id="tileClip"><rect x="24" y="24" width="976" height="976" rx="230"/></clipPath>
</defs>""")

if variant in ("tile", "small", "bg"):
    full = variant == "bg"
    if full:
        add(f'<rect width="{W}" height="{W}" fill="url(#tile)"/>')
    else:
        add('<rect x="24" y="24" width="976" height="976" rx="230" fill="url(#tile)"/>')
        add('<g clip-path="url(#tileClip)">')
    if not small:
        for (x, y, r) in [(170, 190, 9), (840, 160, 12), (880, 330, 7), (130, 420, 7), (790, 890, 9), (150, 610, 6), (600, 120, 7)]:
            add(f'<path d="M{x} {y-r*2.2} L{x+r*.55} {y-r*.55} L{x+r*2.2} {y} L{x+r*.55} {y+r*.55} L{x} {y+r*2.2} L{x-r*.55} {y+r*.55} L{x-r*2.2} {y} L{x-r*.55} {y-r*.55}Z" fill="#fff" opacity=".85"/>')
    add('<circle cx="512" cy="580" r="440" fill="url(#glow)"/>')
    if not full:
        add('</g>')
    if variant == "bg":
        add("</svg>")
        open(sys.argv[1], "w", encoding="utf-8").write("\n".join(parts))
        print("logo written", sys.argv[1])
        sys.exit(0)

if variant == "fg":
    add('<g transform="translate(512 512) scale(.64) translate(-512 -586)">')

ring_w = 40 if small else 24
ring_el = f'<ellipse rx="{RING["rx"]}" ry="{RING["ry"]}" fill="none" stroke="url(#ring)" stroke-width="{ring_w}"'
ring_g = f'<g transform="translate({RING["x"]} {RING["y"]}) rotate({RING["rot"]})">'

# back half of the orbit ring (behind the block) + ground shadow
add(f'{ring_g}{ring_el} clip-path="url(#ringBack)" opacity=".7"/></g>')
add(f'<ellipse cx="512" cy="{Bd[1] + 30}" rx="270" ry="48" fill="#000" opacity=".45" filter="url(#soft)"/>')

# --- top face: grass with pixel texture (5x5 grid)
greens = ["#7be35a", "#6fd650", "#86ee64", "#63c948", "#74de55", "#8ff56c"]
n = 5
e1 = (R[0] - T[0], R[1] - T[1])
e2 = (L[0] - T[0], L[1] - T[1])
for i in range(n):
    for j in range(n):
        add(f'<polygon points="{quad(T, e1, e2, i / n, (i + 1) / n, j / n, (j + 1) / n)}" fill="{random.choice(greens)}"/>')
add(f'<polygon points="{pt(T)} {pt(R)} {pt(B)} {pt(L)}" fill="none" stroke="#b6ff96" stroke-opacity=".55" stroke-width="5"/>')

# --- left face: server panel with grass fringe and drive bays
add(f'<polygon points="{pt(L)} {pt(B)} {pt(Bd)} {pt(Ld)}" fill="url(#left)"/>')
fe1 = (B[0] - L[0], B[1] - L[1])
fe2 = (Ld[0] - L[0], Ld[1] - L[1])
cols = 8
for c in range(cols):
    depth = random.choice([0.07, 0.09, 0.11, 0.13])
    add(f'<polygon points="{quad(L, fe1, fe2, c / cols, (c + 1) / cols, 0, depth)}" fill="{random.choice(greens[:4])}"/>')
leds = [("#59ff8a", "#59ff8a"), ("#45e6ff", "#45e6ff"), ("#ffcc33", "#59ff8a")]
for k, (c1, c2) in enumerate(leds):
    v0 = 0.2 + k * 0.2
    add(f'<polygon points="{quad(L, fe1, fe2, 0.1, 0.9, v0, v0 + 0.15)}" fill="#12131f" stroke="#4b4f78" stroke-width="3"/>')
    if not small:
        for q in range(5):
            u = 0.16 + q * 0.07
            add(f'<polygon points="{quad(L, fe1, fe2, u, u + 0.035, v0 + 0.035, v0 + 0.115)}" fill="#2c2f4a"/>')
    for q, col in enumerate((c1, c2)):
        u = 0.68 + q * 0.1
        cxp = L[0] + fe1[0] * u + fe2[0] * (v0 + 0.075)
        cyp = L[1] + fe1[1] * u + fe2[1] * (v0 + 0.075)
        add(f'<circle cx="{cxp:.1f}" cy="{cyp:.1f}" r="{14 if small else 11}" fill="{col}" filter="url(#bloom)"/>')

# --- right face: darker panel, grass fringe, vents, glowing power symbol
add(f'<polygon points="{pt(B)} {pt(R)} {pt(Rd)} {pt(Bd)}" fill="url(#right)"/>')
re1 = (R[0] - B[0], R[1] - B[1])
re2 = (Bd[0] - B[0], Bd[1] - B[1])
for c in range(cols):
    depth = random.choice([0.07, 0.09, 0.11, 0.13])
    add(f'<polygon points="{quad(B, re1, re2, c / cols, (c + 1) / cols, 0, depth)}" fill="{random.choice(["#4fae3a", "#5bbd44", "#469c33"])}"/>')
if not small:
    for q in range(6):
        u = 0.14 + q * 0.11
        add(f'<polygon points="{quad(B, re1, re2, u, u + 0.05, 0.2, 0.38)}" fill="#13142a"/>')
pcx = B[0] + re1[0] * 0.5 + re2[0] * 0.56
pcy = B[1] + re1[1] * 0.5 + re2[1] * 0.56
add(f'<g filter="url(#bloom)" transform="translate({pcx:.1f} {pcy:.1f}) skewY(-30)"><circle r="44" fill="none" stroke="#45f0ff" stroke-width="13" stroke-linecap="round" stroke-dasharray="200 77" transform="rotate(-50)"/><rect x="-6.5" y="-54" width="13" height="48" rx="6.5" fill="#45f0ff"/></g>')

# edges
add(f'<polyline points="{pt(L)} {pt(B)} {pt(R)}" fill="none" stroke="#ffffff" stroke-opacity=".18" stroke-width="5"/>')
add(f'<line x1="{B[0]}" y1="{B[1]}" x2="{Bd[0]}" y2="{Bd[1]}" stroke="#000" stroke-opacity=".35" stroke-width="4"/>')

# front half of the orbit ring + satellite
add(f'{ring_g}{ring_el} clip-path="url(#ringFront)"/></g>')
sx, sy = ring_point(-14)
add(f'<g filter="url(#bloom)"><circle cx="{sx:.1f}" cy="{sy:.1f}" r="{34 if small else 27}" fill="#ffffff"/><circle cx="{sx:.1f}" cy="{sy:.1f}" r="{20 if small else 15}" fill="#ff7ad9"/></g>')

if variant == "fg":
    add("</g>")
add("</svg>")
open(sys.argv[1], "w", encoding="utf-8").write("\n".join(parts))
print("logo written", sys.argv[1])
