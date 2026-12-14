# make_shingle.py (v2) - HopelessBiosphere shingle (pebble) beach voxel textures, seamless 2048 x 2048, formats copied from vanilla
# SandWhite_ForAxisXZ (_cm BC7 sRGB, _ng BC7 UNORM, _add BC7 sRGB, 12 mips; _add R = ambient occlusion, B ~134, measured).
# References looked at first (Wikimedia Commons / geograph.org.uk "Shingle beach" 55057, 544594, 626679, 850296, 1280309).
# v1 (make_shingle_v1_mosaic.py) drew flat-coloured stones cut against each other in the plane: owner, 2026-10-31: "I asked for
# realism and you gave me a mosaic". v2 builds a real pile: each stone is a rounded, flattened (discoid, as beach pebbles are) 3D
# body dropped onto the stones already there, so stones overlap in depth with round edges and dark gaps; each stone has its own
# mottled, speckled colour; the normal and the occlusion come from the pile's height. The preview is LIT (sun + the normal map +
# occlusion), as the game shows it, and goes next to the photo.
# usage: python3 make_shingle.py <out dir>
import sys, os, math, struct
import numpy as np
from PIL import Image
sys.argv = [sys.argv[0], sys.argv[1], "x"]; OUT = sys.argv[1]
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K
N = 2048; PX_MM = 0.55                                   # 2048 px = 1.13 m of beach
rng = np.random.default_rng(91)
H = np.zeros((N, N), np.float32)                          # pile height, mm
ALB = np.zeros((N, N, 3), np.float32)
g1 = K._noise((N, N), 2, rng, 2); g2 = K._noise((N, N), 6, rng, 3)
ALB[:] = np.array([0.36, 0.33, 0.29]) * (0.7 + 0.25 * g1 + 0.15 * g2)[..., None]; H[:] = 1.5 * g1     # coarse sand and grit
# rock types in the photos: grey and blue-grey (most), beige/buff, pink-brown sandstone, pale quartz, near-black
TYPES = [((0.52, 0.52, 0.51), 0.30, 0.10), ((0.45, 0.47, 0.50), 0.17, 0.08), ((0.62, 0.57, 0.48), 0.20, 0.12),
         ((0.60, 0.48, 0.42), 0.15, 0.10), ((0.78, 0.76, 0.72), 0.08, 0.05), ((0.27, 0.27, 0.27), 0.06, 0.06), ((0.55, 0.50, 0.44), 0.04, 0.15)]
tw = np.array([t[1] for t in TYPES]); tw /= tw.sum()
mott = [K._noise((N, N), sc, rng, 3) for sc in (7, 18, 45)]; spk = K._noise((N, N), 1.2, rng, 1)
count = 0
def place(dmm):
    global count
    a = dmm / 2 / PX_MM * rng.uniform(0.9, 1.15); b = a * rng.uniform(0.6, 0.92); t = dmm * rng.uniform(0.35, 0.6) / 2
    cx, cy = rng.uniform(0, N), rng.uniform(0, N); th = rng.uniform(0, math.pi); r = int(a) + 2
    ix = np.arange(int(cx) - r, int(cx) + r + 1); iy = np.arange(int(cy) - r, int(cy) + r + 1)
    X, Y = np.meshgrid(ix - cx, iy - cy); u = (X * math.cos(th) + Y * math.sin(th)) / a; v = (-X * math.sin(th) + Y * math.cos(th)) / b
    d2 = u * u + v * v; inside = d2 < 1
    if not inside.any(): return
    prof = t * np.sqrt(np.clip(1 - d2, 0, 1)) ** 0.6              # rounded top and bottom
    tilt = (u * rng.normal(0, 0.12) + v * rng.normal(0, 0.12)) * t
    sub = np.ix_(iy % N, ix % N); under = H[sub]
    rest = np.max((under + prof)[inside]) - t * 0.9                 # dropped onto the pile, settling a little into the gaps
    top = rest + prof + tilt
    win = inside & (top > under)
    if win.sum() < 0.5 * inside.sum(): return                       # mostly hidden: skip (no thin crescents of buried stones)
    k = rng.choice(len(TYPES), p=tw); base = np.array(TYPES[k][0]) * rng.uniform(0.88, 1.1); var = TYPES[k][2]
    m = (mott[0][sub] * 0.5 + mott[1][sub] * 0.35 + mott[2][sub] * 0.15)
    col = base * (1 + var * 2.2 * m)[..., None]
    if k in (0, 1, 6): col = col * (1 + 0.10 * (spk[sub] > 0.9))[..., None] - 0.05 * (spk[sub] < -0.9)[..., None]
    if rng.random() < 0.12:
        q = np.abs(np.sin((u * 3 + v * rng.uniform(-2, 2)) * 2.5 + rng.uniform(0, 6))) < 0.08
        col = np.where(q[..., None], col * 0.4 + np.array([0.85, 0.84, 0.80]) * 0.6, col)
    edge = np.clip((1 - d2) * 3, 0, 1)[..., None]
    col = col * (0.88 + 0.12 * edge)
    A = ALB[sub]; A[win] = np.clip(col[win], 0, 1); ALB[sub] = A
    Hs = H[sub]; Hs[win] = top[win]; H[sub] = Hs; count += 1
sizes = np.sort(np.clip(rng.lognormal(math.log(32), 0.35, 9000), 12, 80))[::-1]   # mostly 2-5 cm, some larger (photos)
for d in sizes: place(d)
print("stones placed", count)
gx = (np.roll(H, -1, 1) - np.roll(H, 1, 1)) / (2 * PX_MM); gy = (np.roll(H, -1, 0) - np.roll(H, 1, 0)) / (2 * PX_MM)
n = np.dstack([-gx, gy, np.ones_like(H)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
occ = np.zeros_like(H)
for ang in np.linspace(0, 2 * math.pi, 8, endpoint=False):
    best = np.zeros_like(H)
    for step in (3, 6, 10, 15, 22):
        dx, dy = int(round(math.cos(ang) * step)), int(round(math.sin(ang) * step))
        best = np.maximum(best, (np.roll(H, (dy, dx), (0, 1)) - H) / (step * PX_MM))
    occ += np.arctan(best) / (math.pi / 2)
ao = np.clip(1 - occ / 8 * 1.15, 0.15, 1.0)
cm = np.dstack([np.clip(ALB * (0.82 + 0.18 * ao[..., None]), 0, 1), np.zeros((N, N), np.float32)])
ng = np.dstack([n[..., 0] * 0.5 + 0.5, n[..., 1] * 0.5 + 0.5, n[..., 2] * 0.5 + 0.5, np.full((N, N), 0.30, np.float32)])
add = np.dstack([ao, np.zeros((N, N), np.float32), np.full((N, N), 134 / 255.0, np.float32), np.zeros((N, N), np.float32)])
L = np.array([0.45, -0.35, 0.82]); L /= np.linalg.norm(L)
lit = ALB * (0.50 * ao[..., None] + 0.75 *   # daylight: sky ambient + sun
       np.clip((n * L).sum(2), 0, 1)[..., None] * (0.55 + 0.45 * ao[..., None]))
Image.fromarray((np.clip(lit, 0, 1) ** (1 / 1.15) * 255).astype(np.uint8)).save(os.path.join(OUT, "Shingle_lit_preview.png"))
def write(path, img, fmt):
    lv = K.mips(img, 12); data = b"".join(K.enc((np.clip(l, 0, 1) * 255 + 0.5).astype(np.uint8), ["-u4"]) for l in lv)
    hdr = struct.pack("<4sIIIIIII44s", b"DDS ", 124, 0xA1007, N, N, (N // 4) * (N // 4) * 16, 0, len(lv), b"\0" * 44)
    hdr += struct.pack("<IIIIIIII", 32, 0x4, struct.unpack("<I", b"DX10")[0], 0, 0, 0, 0, 0) + struct.pack("<IIIII", 0x401008, 0, 0, 0, 0)
    hdr += struct.pack("<IIIII", fmt, 3, 0, 1, 0); open(path, "wb").write(hdr + data)
for nm, img, fmt in (("cm", cm, 99), ("ng", ng, 98), ("add", add, 99)):
    write(os.path.join(OUT, "Shingle_ForAxisXZ_%s.dds" % nm), img, fmt)
print("written")
