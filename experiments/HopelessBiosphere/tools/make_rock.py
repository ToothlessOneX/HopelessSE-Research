# make_rock.py - HopelessBiosphere underwater rock: HS_SubtidalRock (sea) and HS_LakeRock (fresh water), seamless 2048 x 2048 voxel textures,
# same formats as make_ooze.py / make_shingle.py (vanilla-style _cm BC7 sRGB, _ng BC7 UNORM, _add BC7 sRGB, 12 mips).
# Why (owner 2026-11-01 19:54): grass and trees grew under water where the plan had no seabed kind (rock outside the kelp depths, rock too
# warm or cold for kelp, cliffs, steep lake sides: 62 % of the sea floor and 54 % of the lake floor on one EarthLike face kept the vanilla
# material). Owner chose our own rock built from photos (19:57: "a and 2").
# Photos looked at first (browser, 2026-11-01): Bing image results for urchin barrens / crustose coralline algae on rock (Great Southern
# Reef longspined urchin pages, Tula Foundation, Musings on Maps) and for lake-bottom rocks with periphyton (Tahoe Environmental Research
# Center "Algae", Vesi.fi periphyton, "Understanding - Periphyton").
# What they show, sea: grey rock in rounded bumps and blocks with dark cracks; patchy pink-to-lilac crustose coralline crust, pale almost
# white where urchins graze it bare; olive turf tufts in the cracks and hollows; small yellow-orange sponge spots.
# Lake: rounded grey cobbles and boulders coated by a soft olive-green to yellow-brown algal film, thickest on the tops; dark gaps between.
# usage: python3 make_rock.py <out dir> sea|lake   (PREVIEW_ONLY=1: only the lit preview png)   (saved tool)
import sys, os, math, struct
import numpy as np
from PIL import Image
OUT, KIND = sys.argv[1], sys.argv[2]; sys.argv = [sys.argv[0], OUT, "x"]; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K
from scipy.ndimage import gaussian_filter
N = 2048; PX_MM = 2.0                                        # 2048 px = 4.1 m of sea floor
rng = np.random.default_rng(41 if KIND == "sea" else 43)
f2 = np.fft.fftfreq(N)[:, None] ** 2 + np.fft.fftfreq(N)[None, :] ** 2
def pn(scale, oct_=3):
    out = np.zeros((N, N), np.float32); amp = 1.0
    for o in range(oct_):
        sc = max(1.0, scale / 2 ** o); a = np.real(np.fft.ifft2(np.fft.fft2(rng.standard_normal((N, N))) * np.exp(-f2 * (math.pi * sc) ** 2 / 2)))
        out += amp * a / (a.std() + 1e-9); amp *= 0.5
    return out / out.std()
def cells(count, jitter=0.9):
    """Seamless Voronoi: distance to the nearest and second-nearest point (wrapped), for blocks (sea) or cobbles (lake)."""
    g = int(math.sqrt(count)); pts = []
    for i in range(g):
        for j in range(g): pts.append(((i + 0.5 + rng.uniform(-jitter, jitter) / 2) * N / g, (j + 0.5 + rng.uniform(-jitter, jitter) / 2) * N / g))
    pts = np.array(pts, np.float32); d1 = np.full((N, N), 1e9, np.float32); d2 = np.full((N, N), 1e9, np.float32); idx = np.zeros((N, N), np.int32)
    yy, xx = np.mgrid[0:N, 0:N].astype(np.float32)
    for k, (px, py) in enumerate(pts):
        dx = np.abs(xx - px); dx = np.minimum(dx, N - dx); dy = np.abs(yy - py); dy = np.minimum(dy, N - dy); d = np.sqrt(dx * dx + dy * dy)
        closer = d < d1; d2 = np.where(closer, d1, np.minimum(d2, d)); idx = np.where(closer, k, idx); d1 = np.where(closer, d, d1)
    return d1, d2, idx
if KIND == "sea":
    d1, d2, idx = cells(49)                                   # blocks ~0.6 m (photos: rounded bumps and blocks)
    edge = np.clip((d2 - d1) / 40.0, 0, 1)                    # 0 at a crack, 1 inside a block
    crack = 1 - np.clip((d2 - d1) / 8.0, 0, 1)
    H = 60 * np.sqrt(edge) + 12 * pn(120, 3) + 4 * pn(15, 2) + 1.2 * pn(3, 1) - 25 * crack     # mm
    rock = np.array([0.40, 0.40, 0.38])
    cca = np.array([0.70, 0.47, 0.56]); cca2 = np.array([0.60, 0.42, 0.56]); pale = np.array([0.84, 0.78, 0.80]); turf = np.array([0.33, 0.36, 0.19]); sponge = np.array([0.86, 0.62, 0.20])
    cover = np.clip(0.5 + 0.9 * pn(90, 3), 0, 1)              # crust patches
    pal = np.clip((pn(160, 2) - 0.3) * 1.5, 0, 1)             # grazed pale crust
    tone = np.clip(0.5 + 0.5 * pn(40, 2), 0, 1)
    col = rock[None, None, :] * (0.9 + 0.1 * pn(20, 2))[..., None]
    c = cca[None, None, :] * tone[..., None] + cca2[None, None, :] * (1 - tone[..., None])
    col = col * (1 - cover[..., None]) + c * cover[..., None]
    col = col * (1 - pal[..., None] * cover[..., None]) + pale[None, None, :] * (pal * cover)[..., None]
    low = np.clip((0.35 - edge) * 3 + 0.25 * pn(12, 2), 0, 1)                       # turf in cracks and hollows
    col = col * (1 - low[..., None]) + turf[None, None, :] * (0.8 + 0.2 * pn(4, 1))[..., None] * low[..., None]
    H += 3 * low * pn(2, 1)
    spots = np.clip((pn(6, 1) - 2.6) * 3, 0, 1)                                     # sponge spots 1-3 cm
    col = col * (1 - spots[..., None]) + sponge[None, None, :] * spots[..., None]; H += 4 * spots
    col = col * (1 - 0.55 * crack[..., None]); gloss = 0.22; name = "SubtidalRock"
else:
    d1, d2, idx = cells(64)                                   # cobbles ~0.5 m
    r = np.array([rng.uniform(70, 110) for _ in range(int(idx.max()) + 1)], np.float32)[idx]
    dome = np.clip(1 - (d1 / r) ** 2, 0, 1)
    gap = 1 - np.clip((d2 - d1) / 10.0, 0, 1)
    H = 90 * np.sqrt(dome) + 6 * pn(60, 3) + 2 * pn(8, 2) + 1.5 * pn(2, 1) - 30 * gap
    stone = np.array([0.46, 0.46, 0.44]) * (0.9 + 0.1 * pn(25, 2))[..., None]
    film_g = np.array([0.40, 0.44, 0.20]); film_b = np.array([0.50, 0.44, 0.24])
    t = np.clip(0.5 + 0.6 * pn(70, 2), 0, 1)
    film = film_g[None, None, :] * t[..., None] + film_b[None, None, :] * (1 - t[..., None])
    cov = np.clip(0.35 + 0.8 * np.sqrt(dome) + 0.35 * pn(50, 2), 0, 1)             # thickest on the tops (photos)
    fuzz = 0.85 + 0.15 * pn(1.5, 1)
    col = stone * (1 - cov[..., None]) + film * fuzz[..., None] * cov[..., None]
    H += 1.5 * cov * pn(1.5, 1)
    col = col * (1 - 0.7 * gap[..., None]); gloss = 0.18; name = "LakeRock"
gx = (np.roll(H, -1, 1) - np.roll(H, 1, 1)) / (2 * PX_MM); gy = (np.roll(H, -1, 0) - np.roll(H, 1, 0)) / (2 * PX_MM)
n = np.dstack([-gx, gy, np.ones_like(H)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
cav = gaussian_filter(H, 12, mode="wrap") - H; ao = np.clip(1 - 0.012 * np.clip(cav, 0, None), 0.35, 1)
cm = np.dstack([np.clip(col, 0, 1), np.zeros((N, N))]).astype(np.float32)
ng = np.dstack([n * 0.5 + 0.5, np.full((N, N), gloss)]).astype(np.float32)
add = np.dstack([ao, np.zeros((N, N)), np.full((N, N), 134 / 255.0), np.zeros((N, N))]).astype(np.float32)
L = np.array([0.45, -0.35, 0.82]); L /= np.linalg.norm(L)
lit = col * (0.5 * ao[..., None] + 0.75 * np.clip((n * L).sum(2), 0, 1)[..., None])
Image.fromarray((np.clip(lit, 0, 1) ** (1 / 1.15) * 255).astype(np.uint8)).save(os.path.join(OUT, name + "_lit_preview.png"))
def write(path, img, fmt):
    lv = K.mips(img, 12); data = b"".join(K.enc((np.clip(l, 0, 1) * 255 + 0.5).astype(np.uint8), ["-u4"]) for l in lv)
    hdr = struct.pack("<4sIIIIIII44s", b"DDS ", 124, 0xA1007, N, N, (N // 4) * (N // 4) * 16, 0, len(lv), b"\0" * 44)
    hdr += struct.pack("<IIIIIIII", 32, 0x4, struct.unpack("<I", b"DX10")[0], 0, 0, 0, 0, 0) + struct.pack("<IIIII", 0x401008, 0, 0, 0, 0)
    hdr += struct.pack("<IIIII", fmt, 3, 0, 1, 0); open(path, "wb").write(hdr + data)
if not os.environ.get("PREVIEW_ONLY"):
    for nm, img, fmt in (("cm", cm, 99), ("ng", ng, 98), ("add", add, 99)): write(os.path.join(OUT, name + "_ForAxisXZ_%s.dds" % nm), img, fmt)
print("written", name)
