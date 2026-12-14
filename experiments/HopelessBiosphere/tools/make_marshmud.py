# make_marshmud.py - HopelessBiosphere salt-marsh mud voxel textures, seamless 2048 x 2048, formats as make_shingle.py (vanilla SandWhite
# _ForAxisXZ: _cm BC7 sRGB, _ng BC7 UNORM, _add BC7 sRGB, 12 mips; _add R = ambient occlusion, B ~134).
# Photos looked at first (Wikimedia Commons, browser, 2026-10-31): geograph "Anyone for a Mud Bath", "Mud beside Garborough Creek",
# "The tide is out", "Salt-marsh Freiston 11.9.2003", "Spartina anglica.jpg", "Spartina alterniflora.jpg", "Salt marsh.jpg".
# What they show: grey-brown silty mud, wet and shiny in the low places, soft ripples and small drainage runnels, patches of green
# algae film, scattered dead grass straw and small shell bits; small round crab burrows on the marsh mud. (Seen under the cordgrass.)
# usage: python3 make_marshmud.py <out dir>
import sys, os, math, struct
import numpy as np
from PIL import Image
OUT = sys.argv[1]; sys.argv = [sys.argv[0], OUT, "x"]
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K
N = 2048; PX_MM = 1.0                                       # 2048 px = 2.05 m of marsh floor
rng = np.random.default_rng(23)
def tile_noise(scale, oct_=4):
    """Periodic noise (tiles seamlessly): white noise low-passed in the frequency domain; scale = feature size in px; unit std."""
    out = np.zeros((N, N), np.float32); amp = 1.0
    f = np.fft.fftfreq(N)[:, None] ** 2 + np.fft.fftfreq(N)[None, :] ** 2
    for o in range(oct_):
        sc = max(1.0, scale / 2 ** o)
        w = rng.standard_normal((N, N)); F = np.fft.fft2(w) * np.exp(-f * (math.pi * sc) ** 2 / 2)
        a = np.real(np.fft.ifft2(F)); out += amp * (a / (a.std() + 1e-9)); amp *= 0.5
    return out / out.std()
def seamless(a): return a                                                   # tile_noise is periodic already
big = seamless(tile_noise(500, 4)); mid = seamless(tile_noise(120, 4)); fine = seamless(tile_noise(6, 3))   # K._noise: scale = cell size in px
H = 6.0 * big + 1.5 * mid + 0.3 * fine                                     # mm: gentle undulation
# ripples: soft, irregular, crests ~6-10 cm apart (photos: low mud ripples), warped by noise; seamless (integer waves per tile)
yy, xx = np.mgrid[0:N, 0:N].astype(np.float32) / N
warp = seamless(tile_noise(400, 3))
rip = np.sin(2 * math.pi * (24 * yy + 3 * xx) + 5.0 * warp)
H += 2.2 * rip * (0.6 + 0.4 * seamless(tile_noise(300, 2)))
# runnels: small drainage channels where the noise crosses zero (a few cm wide, ~1-2 cm deep)
ch = np.abs(seamless(tile_noise(700, 3)))
run = np.clip(1 - ch / 0.05, 0, 1) ** 2
H -= 0 * run                                                               # (closed noise loops did not look like runnels: off)
# crab burrows: small round holes 10-20 mm across (photos of marsh mud)
burrow = np.zeros((N, N), np.float32)
for _ in range(120):
    cx, cy, r = rng.uniform(0, N), rng.uniform(0, N), rng.uniform(5, 10) / PX_MM
    x0, x1, y0, y1 = int(cx - r * 2), int(cx + r * 2) + 1, int(cy - r * 2), int(cy + r * 2) + 1
    X, Y = np.meshgrid(np.arange(x0, x1), np.arange(y0, y1)); d = np.hypot(X - cx, Y - cy) / r
    hole = np.clip(1 - d, 0, 1) ** 0.5 * 18; rim = np.exp(-((d - 1.3) / 0.3) ** 2) * 1.5
    sub = np.ix_(np.arange(y0, y1) % N, np.arange(x0, x1) % N)
    H[sub] += rim - hole; burrow[sub] = np.maximum(burrow[sub], np.clip(1 - d, 0, 1))
wet = np.clip((-(H - np.percentile(H, 40))) / 6, 0, 1)                      # low places hold water: darker and glossy
algae = np.clip((seamless(tile_noise(140, 4)) - 1.0) * 1.6, 0, 1) * (0.5 + 0.5 * wet)
mud = np.array([0.40, 0.38, 0.34]); mud_wet = np.array([0.25, 0.25, 0.23]); green = np.array([0.30, 0.35, 0.17])   # photos: grey-brown, wet grey
col = mud * (0.9 + 0.12 * mid)[..., None] * (0.95 + 0.06 * fine)[..., None]
col = col * (1 - wet[..., None]) + mud_wet * wet[..., None]
col = col * (1 - 0.55 * algae[..., None]) + green * 0.55 * algae[..., None]
col = col * (1 - 0.6 * burrow[..., None])
# straw litter and shell bits on top (straw: thin pale strips 2-4 mm x 3-12 cm; shells: pale flecks 2-6 mm)
from PIL import ImageDraw
lit = Image.new("L", (N, N), 0); dr = ImageDraw.Draw(lit)
for _ in range(220):
    x, y = rng.uniform(0, N), rng.uniform(0, N); a = rng.uniform(0, math.pi); L = rng.uniform(30, 120) / PX_MM
    for ox in (-N, 0, N):
        for oy in (-N, 0, N):
            dr.line([(x + ox, y + oy), (x + ox + math.cos(a) * L, y + oy + math.sin(a) * L)], fill=int(rng.uniform(150, 255)), width=int(rng.uniform(1, 3)))
lit = np.asarray(lit).astype(np.float32) / 255
shell = np.clip((seamless(tile_noise(1.5, 1)) - 3.0) * 3, 0, 1)
col = col * (1 - lit[..., None]) + np.array([0.62, 0.55, 0.40])[None, None, :] * (0.8 + 0.3 * fine[..., None]) * lit[..., None]
col = col * (1 - shell[..., None]) + np.array([0.75, 0.72, 0.66]) * shell[..., None]
H += lit * 1.5 + shell * 1.0
gloss = np.clip(0.25 + 0.55 * wet - 0.15 * lit, 0.1, 0.9)
gx = (np.roll(H, -1, 1) - np.roll(H, 1, 1)) / (2 * PX_MM); gy = (np.roll(H, -1, 0) - np.roll(H, 1, 0)) / (2 * PX_MM)
n = np.dstack([-gx, gy, np.ones_like(H)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
occ = np.zeros_like(H)
for ang in np.linspace(0, 2 * math.pi, 8, endpoint=False):
    best = np.zeros_like(H)
    for step in (3, 7, 14, 25):
        dx, dy = int(round(math.cos(ang) * step)), int(round(math.sin(ang) * step))
        best = np.maximum(best, (np.roll(H, (dy, dx), (0, 1)) - H) / (step * PX_MM))
    occ += np.arctan(best) / (math.pi / 2)
ao = np.clip(1 - occ / 8 * 1.2, 0.2, 1.0)
cm = np.dstack([np.clip(col * (0.85 + 0.15 * ao[..., None]), 0, 1), np.zeros((N, N), np.float32)])
ng = np.dstack([n[..., 0] * 0.5 + 0.5, n[..., 1] * 0.5 + 0.5, n[..., 2] * 0.5 + 0.5, gloss])
add = np.dstack([ao, np.zeros((N, N), np.float32), np.full((N, N), 134 / 255.0, np.float32), np.zeros((N, N), np.float32)])
L = np.array([0.45, -0.35, 0.82]); L /= np.linalg.norm(L)
V = np.array([0, 0, 1.0]); Hh = (L + V) / np.linalg.norm(L + V)
spec = np.clip((n * Hh).sum(2), 0, 1) ** (8 + 120 * gloss) * gloss * 0.5
lit_img = col * (0.50 * ao[..., None] + 0.75 * np.clip((n * L).sum(2), 0, 1)[..., None] * (0.55 + 0.45 * ao[..., None])) + spec[..., None]
Image.fromarray((np.clip(lit_img, 0, 1) ** (1 / 1.15) * 255).astype(np.uint8)).save(os.path.join(OUT, "Marsh_lit_preview.png"))
def write(path, img, fmt):
    lv = K.mips(img, 12); data = b"".join(K.enc((np.clip(l, 0, 1) * 255 + 0.5).astype(np.uint8), ["-u4"]) for l in lv)
    hdr = struct.pack("<4sIIIIIII44s", b"DDS ", 124, 0xA1007, N, N, (N // 4) * (N // 4) * 16, 0, len(lv), b"\0" * 44)
    hdr += struct.pack("<IIIIIIII", 32, 0x4, struct.unpack("<I", b"DX10")[0], 0, 0, 0, 0, 0) + struct.pack("<IIIII", 0x401008, 0, 0, 0, 0)
    hdr += struct.pack("<IIIII", fmt, 3, 0, 1, 0); open(path, "wb").write(hdr + data)
if not os.environ.get("PREVIEW_ONLY"):
    for nm, img, fmt in (("cm", cm, 99), ("ng", ng, 98), ("add", add, 99)):
        write(os.path.join(OUT, "Marsh_ForAxisXZ_%s.dds" % nm), img, fmt)
print("written")
