# make_ooze.py - HopelessBiosphere deep-sea floor (HS_DeepOoze): soft pale calcareous ooze below 200 m, seamless 2048 x 2048 voxel textures,
# same formats as make_shingle.py (vanilla SandWhite_ForAxisXZ: _cm BC7 sRGB, _ng BC7 UNORM, _add BC7 sRGB, 12 mips).
# Photos looked at first (Wikimedia Commons, browser, 2026-10-31): "Psychropotes longicauda NOAA.jpg" (abyssal sediment under ROV light),
# "Porcupine Abyssal Plain.jpg", "Lithodidae on soft sediment in Northeast Canyons.jpg", Sonne SO268 ROV frames.
# What they show: a flat, very fine pale beige-to-white sediment; small dark specks and lumps; coiled and rope-like worm casts; burrow holes
# with low mounds around them; faint meandering feeding tracks (a pair of shallow grooves); almost no relief.
# Published: the deep ocean begins around 200 m, where light dwindles (NOAA Ocean Exploration, ocean facts); globigerina (calcareous) ooze
# is white and very common on the sea floor above the calcite compensation depth (~4500 m) (Sand Atlas, Globigerina ooze).
# usage: python3 make_ooze.py <out dir>
import sys, os, math, struct
import numpy as np
from PIL import Image, ImageDraw
OUT = sys.argv[1]; sys.argv = [sys.argv[0], OUT, "x"]; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K
N = 2048; PX_MM = 1.5                                       # 2048 px = 3.07 m of sea floor
rng = np.random.default_rng(29)
f2 = np.fft.fftfreq(N)[:, None] ** 2 + np.fft.fftfreq(N)[None, :] ** 2
def pn(scale, oct_=3):
    out = np.zeros((N, N), np.float32); amp = 1.0
    for o in range(oct_):
        sc = max(1.0, scale / 2 ** o); a = np.real(np.fft.ifft2(np.fft.fft2(rng.standard_normal((N, N))) * np.exp(-f2 * (math.pi * sc) ** 2 / 2)))
        out += amp * a / (a.std() + 1e-9); amp *= 0.5
    return out / out.std()
H = 1.2 * pn(400, 3) + 0.6 * pn(25, 2) + 0.25 * pn(6, 2)                                            # mm: nearly flat, fine grain
col = np.array([0.80, 0.76, 0.66])[None, None, :] * (0.95 + 0.03 * pn(300, 3) + 0.03 * pn(3, 1))[..., None]
def wrap_draw(draw_fn):
    im = Image.new("L", (N, N), 0); d = ImageDraw.Draw(im)
    for ox in (-N, 0, N):
        for oy in (-N, 0, N): draw_fn(d, ox, oy)
    return np.asarray(im).astype(np.float32) / 255
# feeding tracks: meandering pairs of shallow grooves ~2 cm apart (sea cucumber trails)
def tracks(d, ox, oy):
    r = np.random.default_rng(5)
    for _ in range(3):
        x, y = r.uniform(0, N), r.uniform(0, N); a = r.uniform(0, 6.28); pts = []
        for k in range(160):
            a += r.normal(0, 0.08); x += math.cos(a) * 6; y += math.sin(a) * 6; pts.append((x, y, a))
        for side in (-1, 1):
            p = [(px + ox + side * 7 * -math.sin(pa), py + oy + side * 7 * math.cos(pa)) for px, py, pa in pts]
            d.line(p, fill=255, width=9)
groove = wrap_draw(tracks)
from scipy.ndimage import gaussian_filter
groove = gaussian_filter(groove, 3.0, mode="wrap")
H -= 2.0 * groove
# burrows with low mounds, and coiled / rope-like worm casts
holes = np.zeros((N, N), np.float32); mounds = np.zeros((N, N), np.float32)
ys, xs = np.mgrid[0:64, 0:64].astype(np.float32) - 32
for _ in range(90):
    cx, cy = rng.integers(0, N, 2); r = rng.uniform(3, 7)
    dd = np.hypot(xs, ys); hole = np.clip(1 - dd / r, 0, 1); mound = np.exp(-((dd - r * 2.2) / (r * 1.4)) ** 2) * rng.uniform(0.5, 1.0)
    sub = np.ix_((np.arange(64) + cy - 32) % N, (np.arange(64) + cx - 32) % N); holes[sub] = np.maximum(holes[sub], hole); mounds[sub] += mound
def casts(d, ox, oy):
    r = np.random.default_rng(9)
    for _ in range(140):                                                      # casts 1-1.5 cm thick: coils, and rope pieces 3-8 cm (photo)
        x, y = r.uniform(0, N), r.uniform(0, N); a = r.uniform(0, 6.28); p = []
        if r.random() < 0.5:
            rad = r.uniform(5, 9); turns = r.uniform(1.2, 2.5)
            for k in range(50):
                t = k / 49 * turns * 2 * math.pi; rr = rad * (0.5 + 0.8 * k / 49); p.append((x + ox + math.cos(t + a) * rr, y + oy + math.sin(t + a) * rr))
        else:
            L = r.uniform(20, 55); bend = r.uniform(-0.04, 0.04)
            for k in range(30): a += bend; x += math.cos(a) * L / 30; y += math.sin(a) * L / 30; p.append((x + ox, y + oy))
        d.line(p, fill=255, width=int(r.uniform(7, 10)))
cast = gaussian_filter(wrap_draw(casts), 2.0, mode="wrap")
H += 3.0 * mounds - 6.0 * holes + 5.0 * cast
specks = np.clip((pn(2.5, 1) - 2.2) * 2, 0, 1); H += 2.0 * specks                   # small dark lumps 2-8 mm (photos)
col = col * (1 - 0.35 * holes[..., None]) * (1 - 0.45 * specks[..., None]) * (1 + 0.04 * cast[..., None])
col = col * (1 - 0.08 * groove[..., None])
gx = (np.roll(H, -1, 1) - np.roll(H, 1, 1)) / (2 * PX_MM); gy = (np.roll(H, -1, 0) - np.roll(H, 1, 0)) / (2 * PX_MM)
n = np.dstack([-gx, gy, np.ones_like(H)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
ao = np.clip(1 - 0.5 * holes - 0.15 * groove, 0.3, 1)
cm = np.dstack([np.clip(col, 0, 1), np.zeros((N, N))]).astype(np.float32)
ng = np.dstack([n * 0.5 + 0.5, np.full((N, N), 0.25)]).astype(np.float32)
add = np.dstack([ao, np.zeros((N, N)), np.full((N, N), 134 / 255.0), np.zeros((N, N))]).astype(np.float32)
L = np.array([0.45, -0.35, 0.82]); L /= np.linalg.norm(L)
lit = col * (0.5 * ao[..., None] + 0.75 * np.clip((n * L).sum(2), 0, 1)[..., None])
Image.fromarray((np.clip(lit, 0, 1) ** (1 / 1.15) * 255).astype(np.uint8)).save(os.path.join(OUT, "DeepOoze_lit_preview.png"))
def write(path, img, fmt):
    lv = K.mips(img, 12); data = b"".join(K.enc((np.clip(l, 0, 1) * 255 + 0.5).astype(np.uint8), ["-u4"]) for l in lv)
    hdr = struct.pack("<4sIIIIIII44s", b"DDS ", 124, 0xA1007, N, N, (N // 4) * (N // 4) * 16, 0, len(lv), b"\0" * 44)
    hdr += struct.pack("<IIIIIIII", 32, 0x4, struct.unpack("<I", b"DX10")[0], 0, 0, 0, 0, 0) + struct.pack("<IIIII", 0x401008, 0, 0, 0, 0)
    hdr += struct.pack("<IIIII", fmt, 3, 0, 1, 0); open(path, "wb").write(hdr + data)
if not os.environ.get("PREVIEW_ONLY"):
    for nm, img, fmt in (("cm", cm, 99), ("ng", ng, 98), ("add", add, 99)): write(os.path.join(OUT, "DeepOoze_ForAxisXZ_%s.dds" % nm), img, fmt)
print("written")
