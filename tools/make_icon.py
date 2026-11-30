"""Generates the app icon (an isometric grass block) as .ico and .png files.

Pure Python (no Pillow needed). Usage:  python make_icon.py <out_dir>
"""
import os
import random
import struct
import sys
import zlib

SIZE = 256
SS = 3  # supersampling factor for smooth edges

random.seed(7)

GREEN = [(94, 168, 58), (106, 182, 66), (83, 151, 50), (118, 196, 74), (99, 175, 61)]
DIRT = [(134, 96, 67), (121, 85, 58), (150, 108, 74), (110, 78, 52), (140, 101, 70)]


def make_textures():
    top = [[random.choice(GREEN) for _ in range(16)] for _ in range(16)]
    side = [[random.choice(DIRT) for _ in range(16)] for _ in range(16)]
    # grass overhang on the side face with an irregular bottom edge
    for x in range(16):
        depth = random.choice([3, 3, 4, 4, 5])
        for y in range(depth):
            side[y][x] = random.choice(GREEN)
    return top, side


TOP_TEX, SIDE_TEX = make_textures()

# Cube geometry (in the 256 canvas)
T = (128, 18)
R = (238, 73)
B = (128, 128)
L = (18, 73)
H = 110
Ld = (L[0], L[1] + H)
Bd = (B[0], B[1] + H)
Rd = (R[0], R[1] + H)


def solve(p, o, e1, e2):
    """Solve p = o + a*e1 + b*e2 for (a, b)."""
    px, py = p[0] - o[0], p[1] - o[1]
    det = e1[0] * e2[1] - e1[1] * e2[0]
    a = (px * e2[1] - py * e2[0]) / det
    b = (e1[0] * py - e1[1] * px) / det
    return a, b


FACES = [
    # origin, e1, e2, texture, shade
    (L, (T[0] - L[0], T[1] - L[1]), (B[0] - L[0], B[1] - L[1]), "top", 1.0),
    (L, (B[0] - L[0], B[1] - L[1]), (Ld[0] - L[0], Ld[1] - L[1]), "side", 0.82),
    (B, (R[0] - B[0], R[1] - B[1]), (Bd[0] - B[0], Bd[1] - B[1]), "side", 0.62),
]


def sample(x, y):
    for o, e1, e2, tex, shade in FACES:
        a, b = solve((x, y), o, e1, e2)
        if 0 <= a < 1 and 0 <= b < 1:
            if tex == "top":
                c = TOP_TEX[min(15, int(b * 16))][min(15, int(a * 16))]
            else:
                c = SIDE_TEX[min(15, int(b * 16))][min(15, int(a * 16))]
            # subtle edge darkening for a crisp outline
            edge = min(a, b, 1 - a, 1 - b)
            k = shade * (0.78 if edge < 0.012 else 1.0)
            return (int(c[0] * k), int(c[1] * k), int(c[2] * k), 255)
    return (0, 0, 0, 0)


def render():
    img = []
    for y in range(SIZE):
        row = []
        for x in range(SIZE):
            acc = [0, 0, 0, 0]
            for sy in range(SS):
                for sx in range(SS):
                    c = sample(x + (sx + 0.5) / SS, y + (sy + 0.5) / SS)
                    a = c[3]
                    acc[0] += c[0] * a
                    acc[1] += c[1] * a
                    acc[2] += c[2] * a
                    acc[3] += a
            n = SS * SS
            if acc[3] == 0:
                row.append((0, 0, 0, 0))
            else:
                row.append((acc[0] // acc[3], acc[1] // acc[3], acc[2] // acc[3], acc[3] // n))
        img.append(row)
    return img


def resize(img, size):
    src = len(img)
    if size == src:
        return img
    out = []
    scale = src / size
    for y in range(size):
        row = []
        y0, y1 = y * scale, (y + 1) * scale
        for x in range(size):
            x0, x1 = x * scale, (x + 1) * scale
            acc = [0.0, 0.0, 0.0, 0.0]
            wsum = 0.0
            for sy in range(int(y0), min(src, int(y1) + 1)):
                wy = min(y1, sy + 1) - max(y0, sy)
                if wy <= 0:
                    continue
                for sx in range(int(x0), min(src, int(x1) + 1)):
                    wx = min(x1, sx + 1) - max(x0, sx)
                    if wx <= 0:
                        continue
                    w = wx * wy
                    c = img[sy][sx]
                    a = c[3] * w
                    acc[0] += c[0] * a
                    acc[1] += c[1] * a
                    acc[2] += c[2] * a
                    acc[3] += a
                    wsum += w
            if acc[3] <= 0:
                row.append((0, 0, 0, 0))
            else:
                row.append((int(acc[0] / acc[3]), int(acc[1] / acc[3]), int(acc[2] / acc[3]), int(acc[3] / wsum)))
        out.append(row)
    return out


def png_bytes(img):
    h = len(img)
    w = len(img[0])
    raw = bytearray()
    for row in img:
        raw.append(0)
        for c in row:
            raw.extend(bytes(c))

    def chunk(kind, data):
        c = struct.pack(">I", len(data)) + kind + data
        return c + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)

    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + chunk(b"IEND", b""))


def main():
    out_dir = sys.argv[1] if len(sys.argv) > 1 else "."
    os.makedirs(out_dir, exist_ok=True)
    base = render()
    sizes = [256, 128, 64, 48, 32, 24, 16]
    pngs = [(s, png_bytes(resize(base, s))) for s in sizes]
    with open(os.path.join(out_dir, "app.png"), "wb") as f:
        f.write(pngs[0][1])
    header = struct.pack("<HHH", 0, 1, len(pngs))
    entries = b""
    data = b""
    offset = 6 + 16 * len(pngs)
    for s, p in pngs:
        entries += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(p), offset)
        data += p
        offset += len(p)
    with open(os.path.join(out_dir, "app.ico"), "wb") as f:
        f.write(header + entries + data)
    print("icon written to", out_dir)


if __name__ == "__main__":
    main()
