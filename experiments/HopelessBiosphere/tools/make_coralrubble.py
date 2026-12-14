# make_coralrubble.py (from make_iceshore.py) - HopelessBiosphere coral reef floor (HS_CoralReef): the reef framework between the coral
# colonies -- pale carbonate sand with dead-coral rubble (broken staghorn branches, knobby fragments), turf-algae and coralline-pink crusts.
# Seamless 2048 x 2048, same formats (vanilla SandWhite_ForAxisXZ). Photos looked at first (Wikimedia Commons, browser, 2026-10-31):
# "Diploria labyrinthiformis 304595069.jpg" (white rubble and sand around the dome), "Acropora hyacinthus, NPS.jpg", "Flower Garden Banks
# National Marine Sanctuary coral", "Healthy Staghorn.jpg". The living colonies are 3D items (tools/make_coral.py), not texture.
import sys, os, math, struct
import numpy as np
from PIL import Image
sys.argv = [sys.argv[0], sys.argv[1], "x"]; OUT = sys.argv[1]
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K
N = 2048; PX_MM = 1.2                                    # 2048 px = 2.46 m of reef floor
rng = np.random.default_rng(91)
H = np.zeros((N, N), np.float32)                          # pile height, mm
ALB = np.zeros((N, N, 3), np.float32)
def pnoise(scale, oct_=4):
    """Periodic noise (the tile repeats seamlessly): low-passed white noise; scale = feature size in px; unit std."""
    out = np.zeros((N, N), np.float32); amp = 1.0; f = np.fft.fftfreq(N)[:, None] ** 2 + np.fft.fftfreq(N)[None, :] ** 2
    for o in range(oct_):
        sc = max(1.0, scale / 2 ** o); F = np.fft.fft2(rng.standard_normal((N, N))) * np.exp(-f * (math.pi * sc) ** 2 / 2)
        a = np.real(np.fft.ifft2(F)); out += amp * a / (a.std() + 1e-9); amp *= 0.5
    return out / out.std()
g1 = pnoise(400); g2 = pnoise(4, 2); yy, xx = np.mgrid[0:N, 0:N].astype(np.float32) / N
rip = np.sin(2 * math.pi * (14 * yy + 2 * xx) + 3 * pnoise(500, 2)) * np.clip(pnoise(600, 2), 0, 1)   # rippled sand patches (photos)
ALB[:] = np.array([0.80, 0.78, 0.71]) * (0.93 + 0.04 * g1 + 0.05 * g2)[..., None]; H[:] = 1.5 * g1 + 1.0 * rip + 0.4 * g2   # pale carbonate sand (photos)
# rock types in the photos: grey and blue-grey (most), beige/buff, pink-brown sandstone, pale quartz, near-black
TYPES = [((0.85, 0.83, 0.77), 0.55, 0.05), ((0.74, 0.72, 0.66), 0.25, 0.06), ((0.60, 0.58, 0.42), 0.10, 0.08),   # bleached rubble, old rubble, turf-algae film
         ((0.78, 0.66, 0.64), 0.06, 0.06), ((0.70, 0.62, 0.48), 0.04, 0.08)]                                     # coralline-tinted, tan (photos: mostly white)
tw = np.array([t[1] for t in TYPES]); tw /= tw.sum()
mott = [pnoise(sc, 3) for sc in (3, 8, 20)]; spk = pnoise(1.0, 1)
count = 0
def place(dmm):
    global count
    a = dmm / 2 / PX_MM * rng.uniform(0.9, 1.15); b = a * (rng.uniform(0.18, 0.35) if rng.random() < 0.55 else rng.uniform(0.55, 0.9)); t = min(dmm * rng.uniform(0.4, 0.7) / 2, b * PX_MM * 1.1)   # broken branch pieces (long, round) and knobby fragments
    cx, cy = rng.uniform(0, N), rng.uniform(0, N); th = rng.uniform(0, math.pi); r = int(a) + 2
    ix = np.arange(int(cx) - r, int(cx) + r + 1); iy = np.arange(int(cy) - r, int(cy) + r + 1)
    X, Y = np.meshgrid(ix - cx, iy - cy); u = (X * math.cos(th) + Y * math.sin(th)) / a; v = (-X * math.sin(th) + Y * math.cos(th)) / b
    ang = np.arctan2(v, u); rad = np.ones_like(ang)
    for nn in (2, 3, 4, 5): rad += rng.uniform(0.02, 0.07) * np.sin(nn * ang + rng.uniform(0, 6.28))   # subangular outline, not an ellipse
    d2 = (u * u + v * v) / rad ** 2; inside = d2 < 1
    if not inside.any(): return
    if H[int(cy) % N, int(cx) % N] > MATRIX_TOP: return                # no stacking: a flat strewn with stones, not a pile (photos)
    prof = t * np.sqrt(np.clip(1 - d2, 0, 1)) ** 0.85             # rounded
    for _ in range(1):                                              # a little wear
        ph = rng.uniform(0, 6.28); prof = np.minimum(prof, t * (rng.uniform(0.75, 0.95) + 0.35 * (np.cos(ph) * u + np.sin(ph) * v)))
    tilt = (u * rng.normal(0, 0.12) + v * rng.normal(0, 0.12)) * t
    sub = np.ix_(iy % N, ix % N); under = H[sub]
    rest = np.median(under[inside]) - t * rng.uniform(0.6, 1.2)          # sunk into the flat (photos): only the tops show
    top = rest + prof + tilt
    win = inside & (top > under)
    if win.sum() < 0.3 * inside.sum(): return                       # mostly hidden: skip (no thin crescents of buried stones)
    k = rng.choice(len(TYPES), p=tw); base = np.array(TYPES[k][0]) * rng.uniform(0.88, 1.1); var = TYPES[k][2]
    m = (mott[0][sub] * 0.6 + mott[1][sub] * 0.3 + mott[2][sub] * 0.1); grain = spk[sub]
    col = base * (1 + var * 0.9 * m + 0.06 * grain)[..., None]          # granular rock, gentle colour variation
    if k in (0, 1, 2): col = col * (1 + 0.10 * (spk[sub] > 0.9))[..., None] - 0.05 * (spk[sub] < -0.9)[..., None]
    wetb = np.clip(1 - (top - rest - t * 0.6) / (t * 0.8), 0, 1)                  # wet-dark lower sides, just above the sediment
    col = col * (1 - 0.35 * wetb[..., None])
    if False:                                                       # (quartz veins: off -- they read as drawn stripes)
        q = np.abs(np.sin((u * 3 + v * rng.uniform(-2, 2)) * 2.5 + rng.uniform(0, 6))) < 0.08
        col = np.where(q[..., None], col * 0.4 + np.array([0.85, 0.84, 0.80]) * 0.6, col)
    edge = np.clip((1 - d2) * 3, 0, 1)[..., None]
    col = col * (0.88 + 0.12 * edge)
    A = ALB[sub]; A[win] = np.clip(col[win], 0, 1); ALB[sub] = A
    Hs = H[sub]; Hs[win] = top[win]; H[sub] = Hs; count += 1
MATRIX_TOP = float(np.percentile(H, 99)) + 2.0
sizes = np.sort(np.clip(rng.lognormal(math.log(55), 0.55, 7000), 15, 220))[::-1]   # 5-30 cm cobbles and small boulders (photos)
for d in sizes: place(d)
print("stones placed", count)
gx = (np.roll(H, -1, 1) - np.roll(H, 1, 1)) / (2 * PX_MM); gy = (np.roll(H, -1, 0) - np.roll(H, 1, 0)) / (2 * PX_MM)
n = np.dstack([-gx, gy, np.ones_like(H)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
occ = np.zeros_like(H)
for ang in np.linspace(0, 2 * math.pi, 8, endpoint=False):
    best = np.zeros_like(H)
    for step in (3, 7, 14, 25, 40):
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
Image.fromarray((np.clip(lit, 0, 1) ** (1 / 1.15) * 255).astype(np.uint8)).save(os.path.join(OUT, "CoralReef_lit_preview.png"))
def write(path, img, fmt):
    lv = K.mips(img, 12); data = b"".join(K.enc((np.clip(l, 0, 1) * 255 + 0.5).astype(np.uint8), ["-u4"]) for l in lv)
    hdr = struct.pack("<4sIIIIIII44s", b"DDS ", 124, 0xA1007, N, N, (N // 4) * (N // 4) * 16, 0, len(lv), b"\0" * 44)
    hdr += struct.pack("<IIIIIIII", 32, 0x4, struct.unpack("<I", b"DX10")[0], 0, 0, 0, 0, 0) + struct.pack("<IIIII", 0x401008, 0, 0, 0, 0)
    hdr += struct.pack("<IIIII", fmt, 3, 0, 1, 0); open(path, "wb").write(hdr + data)
for nm, img, fmt in ((() if os.environ.get("PREVIEW_ONLY") else (("cm", cm, 99), ("ng", ng, 98), ("add", add, 99)))):
    write(os.path.join(OUT, "CoralReef_ForAxisXZ_%s.dds" % nm), img, fmt)
print("written")
