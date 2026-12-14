# make_shingle.py - HopelessBiosphere shingle (pebble) beach voxel textures, seamless 2048 x 2048, formats copied from vanilla
# SandWhite_ForAxisXZ (_cm BC7 sRGB, _ng BC7 UNORM, _add BC7 sRGB, 12 mips; _add R = ambient occlusion, B ~134, measured).
# References looked at first (Wikimedia Commons, geograph.org.uk "Shingle beach" 55057, 544594, 626679, 850296, 1280309):
# rounded, flattened pebbles packed edge to edge, mostly grey and beige with brown, a few white (quartz) and dark stones,
# sizes mixed, small grit in the gaps; the stones are matte when dry.
# usage: python3 make_shingle.py <out dir>
import sys, os, math, struct
import numpy as np
from PIL import Image
sys.argv = [sys.argv[0], sys.argv[1], "x"]; OUT = sys.argv[1]
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K
N = 2048; rng = np.random.default_rng(77)
H = np.zeros((N, N), np.float32); C = np.zeros((N, N, 3), np.float32); ID = np.full((N, N), -1, np.int32)
# grit between the stones
grit = K._noise((N, N), 3, rng, 2); C[:] = (np.array([0.42, 0.39, 0.34]) * (0.75 + 0.35 * grit[..., None])); H[:] = 0.05 * grit
palette = [((0.56, 0.55, 0.53), 0.30), ((0.60, 0.55, 0.49), 0.25), ((0.55, 0.47, 0.42), 0.15), ((0.42, 0.42, 0.43), 0.12),
           ((0.75, 0.73, 0.70), 0.08), ((0.30, 0.29, 0.28), 0.05), ((0.62, 0.50, 0.44), 0.05)]   # grey, beige, pinkish brown, slate, pale, dark, rose   # grey, beige, brown, slate, quartz, dark, rust
pc = np.array([p[0] for p in palette]); pw = np.array([p[1] for p in palette]); pw /= pw.sum()
# pebbles: largest first, placed where the ground is still low (packed), wrap-around so the texture tiles
speck = [K._noise((N, N), sc, rng, 2) for sc in (1.5, 3.0)]; vein = K._noise((N, N), 40, rng, 3)
placed = 0
for size_px, count in ((48, 900), (38, 1800), (28, 3500), (20, 6000), (13, 9000)):   # ~2-10 cm stones (photos), 1 px ~ 1 mm
    for _ in range(count):
        cx, cy = rng.uniform(0, N), rng.uniform(0, N); a = size_px * rng.uniform(0.8, 1.2); b = a * rng.uniform(0.55, 0.9); th = rng.uniform(0, math.pi)
        r = int(a) + 2; xs = (np.arange(int(cx) - r, int(cx) + r) % N); ys = (np.arange(int(cy) - r, int(cy) + r) % N)
        gx, gy = np.meshgrid(np.arange(int(cx) - r, int(cx) + r) - cx, np.arange(int(cy) - r, int(cy) + r) - cy)
        u = (gx * math.cos(th) + gy * math.sin(th)) / a; v = (-gx * math.sin(th) + gy * math.cos(th)) / b
        d2 = u * u + v * v; inside = d2 < 1
        top = 0.35 + 0.65 * (size_px / 48) ** 0.5
        h = top * np.sqrt(np.clip(1 - d2, 0, 1)) ** 0.8                          # flattened dome
        sub = np.ix_(ys, xs); cur = H[sub]
        if (cur[inside] > top * 0.5).mean() > 0.25: continue                  # mostly covered already: skip (packing)
        win = inside & (h > cur + 0.02)
        k = rng.choice(len(pc), p=pw); base = pc[k] * rng.uniform(0.9, 1.08); base = base * 0.7 + base.mean() * 0.3   # muted (photos)
        kind = rng.random(); sp = speck[0][sub] if kind < 0.6 else speck[1][sub]   # granite-like speckle or finer grain (photos)
        tex = (0.80 + 0.30 * np.clip(sp * (0.6 if kind < 0.6 else 0.35) + 0.5, 0, 1))[..., None]
        if kind > 0.85: tex = tex * (1 + 0.25 * (np.abs(vein[sub] - 0.2) < 0.05))[..., None]     # a pale vein
        shade = base * tex * (0.55 + 0.5 * np.clip(h[..., None] / top, 0, 1) ** 0.6)   # darker rim where the stone meets its neighbours
        Cs = C[sub]; Cs[win] = shade[win]; C[sub] = Cs
        cur[win] = h[win]; H[sub] = cur; placed += 1
print("pebbles placed", placed)
# normals from height (seamless gradient), AO from local height difference
s = 9.0
gx = (np.roll(H, -1, 1) - np.roll(H, 1, 1)) * s; gy = (np.roll(H, -1, 0) - np.roll(H, 1, 0)) * s
n = np.dstack([-gx, gy, np.ones_like(H)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
blur = H.copy()
for rr in (4, 8, 16):
    acc = np.zeros_like(H)
    for dy, dx in ((rr, 0), (-rr, 0), (0, rr), (0, -rr), (rr, rr), (-rr, -rr), (rr, -rr), (-rr, rr)): acc += np.roll(H, (dy, dx), (0, 1))
    blur = np.maximum(blur, acc / 8)
ao = np.clip(1 - (blur - H) * 2.4, 0.25, 1.0)
cm = np.dstack([np.clip(C * (0.75 + 0.25 * ao[..., None]), 0, 1), np.zeros((N, N), np.float32)])     # alpha: metalness 0
ng = np.dstack([n[..., 0] * 0.5 + 0.5, n[..., 1] * 0.5 + 0.5, n[..., 2] * 0.5 + 0.5, np.full((N, N), 0.22, np.float32)])  # matte dry stone
add = np.dstack([ao, np.zeros((N, N), np.float32), np.full((N, N), 134 / 255.0, np.float32), np.zeros((N, N), np.float32)])
def write(path, img, fmt):
    lv = K.mips(img, 12); data = b"".join(K.enc((np.clip(l, 0, 1) * 255 + 0.5).astype(np.uint8), ["-u4"]) for l in lv)
    hdr = struct.pack("<4sIIIIIII44s", b"DDS ", 124, 0xA1007, N, N, (N // 4) * (N // 4) * 16, 0, len(lv), b"\0" * 44)
    hdr += struct.pack("<IIIIIIII", 32, 0x4, struct.unpack("<I", b"DX10")[0], 0, 0, 0, 0, 0) + struct.pack("<IIIII", 0x401008, 0, 0, 0, 0)
    hdr += struct.pack("<IIIII", fmt, 3, 0, 1, 0); open(path, "wb").write(hdr + data)
for nm, img, fmt in (("cm", cm, 99), ("ng", ng, 98), ("add", add, 99)):
    Image.fromarray((np.clip(img[..., :3], 0, 1) * 255).astype(np.uint8), "RGB").resize((512, 512)).save(os.path.join(OUT, "Shingle_%s_preview.png" % nm))
    write(os.path.join(OUT, "Shingle_ForAxisXZ_%s.dds" % nm), img, fmt)
print("written")
