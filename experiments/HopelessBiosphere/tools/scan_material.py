# scan_material.py - turn one ambientCG photo-scan (CC0) into our voxel material textures. (saved tool, 2026-11-01)
# Why: owner 2026-11-01 "I wont be happy untill our seabed looks freal" - real scanned surfaces instead of hand-made noise (make_rock.py rejected).
# In:  <scan dir>/<Id>_2K-JPG_{Color,NormalGL,Roughness,AmbientOcclusion,Displacement}.jpg  (research/scans/<Id>, zips on D:\Claude\HopelessBiosphere\research\scans)
# Out: <Name>_ForAxisXZ_{cm,ng,add}.dds, same formats as make_ooze.py: _cm BC7 sRGB (fmt 99) colour + metalness 0;
#      _ng BC7 UNORM (fmt 98) normal n*0.5+0.5 in OpenGL convention (= our (-gx, gy, 1)) + gloss in A; _add (AO, 0, 134/255, 0); 2048 px, 12 mips.
#      Plus <Name>_lit_preview.png (2 x 2 tiles, top light: seams show) and <Name>_view.png (eye-height oblique view of the real textures).
# Research used:
#  - Colour is kept as scanned, no wet tint: Zhang & Voss 2006 (Appl. Opt. 45(34)) measured submerged sediment albedo from +16 % (bright
#    ooid sand) to -35 % (dark volcanic sand) of dry; Lekner & Dorf 1988 darkening needs an air-water film, which a submerged bed has not.
#  - Gloss = 1 - scanned roughness (no water film sheen under water, same source).
#  - Tile size: ambientCG publishes no physical size (api v2 dimensionsData = 0 for all 17 scans, checked 2026-11-01). Rippled sand is
#    sized by its measured ripple wavelength against current ripples lambda ~ 1000 d50 (Soulsby 1997, Dynamics of Marine Sands);
#    other scans: GAME CHOICE, judged from the preview.
# usage: python3 -I scan_material.py <scan dir> <out dir> <Name> --tile <metres> [--name-id <Id>] [--preview-only]
import sys, os, math, struct, argparse
import numpy as np
from PIL import Image
HERE = os.path.dirname(os.path.abspath(__file__))
ap = argparse.ArgumentParser(); ap.add_argument("scan"); ap.add_argument("out"); ap.add_argument("name"); ap.add_argument("--tile", type=float, required=True)
ap.add_argument("--preview-only", action="store_true")
ap.add_argument("--replace-hue", help="hlo,hhi,smin,R,G,B: pixels of hue hlo-hhi deg and saturation > smin take colour RGB (soft edge); "
                "used to take land plants (dry grass) out of a scan")
o = ap.parse_args()
sys.argv = [sys.argv[0], o.out, "x"]; sys.path.insert(0, HERE)
import make_kelp as K
N = 2048; sid = os.path.basename(os.path.normpath(o.scan))
def load(map_, mode):
    p = os.path.join(o.scan, "%s_2K-JPG_%s.jpg" % (sid, map_))
    if not os.path.exists(p): p = os.path.join(o.scan, "%s_%s.png" % (sid, map_))      # a made map set (tools/rock_cover.py): <Id>_<Map>.png
    im = Image.open(p).convert(mode)
    a = np.asarray(im).astype(np.float32) / 255.0
    if a.shape[0] != a.shape[1]:                     # 2048 x 1024 scans: repeat along the short side (ambientCG maps tile both ways)
        reps = (a.shape[1] // a.shape[0], 1) if a.shape[0] < a.shape[1] else (1, a.shape[0] // a.shape[1])
        a = np.tile(a, reps + ((1,) if a.ndim == 3 else ()))
    if a.shape[0] != N: a = np.asarray(Image.fromarray((a * 255).astype(np.uint8)).resize((N, N), Image.LANCZOS)).astype(np.float32) / 255
    return a
col = load("Color", "RGB"); nrm = load("NormalGL", "RGB") * 2 - 1; rough = load("Roughness", "L"); ao = load("AmbientOcclusion", "L")
nrm /= np.linalg.norm(nrm, axis=2, keepdims=True) + 1e-9
if o.replace_hue:
    from scipy.ndimage import gaussian_filter
    hlo, hhi, smin, R, G, B = [float(x) for x in o.replace_hue.split(",")]
    hsv = np.asarray(Image.fromarray((col * 255).astype(np.uint8)).convert("HSV")).astype(np.float32) / 255
    hue = hsv[..., 0] * 360; m = ((hue > hlo) & (hue < hhi) & (hsv[..., 1] > smin)).astype(np.float32)
    m = np.clip(gaussian_filter(m, 2, mode="wrap") * 1.6, 0, 1); lum = col.mean(2, keepdims=True) / max(1e-3, col.mean())
    col = col * (1 - m[..., None]) + np.array([R, G, B], np.float32) * (0.8 + 0.4 * lum) * m[..., None]
    print("replaced %.1f %% of the colour (hue %g-%g)" % (m.mean() * 100, hlo, hhi))
gloss = 1.0 - rough
cm = np.dstack([col, np.zeros((N, N), np.float32)]); ng = np.dstack([nrm * 0.5 + 0.5, gloss]).astype(np.float32)
add = np.dstack([ao, np.zeros((N, N)), np.full((N, N), 134 / 255.0), np.zeros((N, N))]).astype(np.float32)
os.makedirs(o.out, exist_ok=True)
# --- previews from the arrays that go into the DDS files (no separate look) ---
L = np.array([0.45, -0.35, 0.82]); L /= np.linalg.norm(L)
def shade(c, n, a): return c * (0.45 * a[..., None] + 0.8 * np.clip((n * L).sum(2), 0, 1)[..., None])
lit = shade(col, nrm, ao); big = np.tile(lit, (2, 2, 1))
Image.fromarray((np.clip(big, 0, 1) * 255).astype(np.uint8)).resize((1400, 1400), Image.LANCZOS).save(os.path.join(o.out, o.name + "_lit_preview.png"))
# oblique view: eye 1.7 m over the bed, looking 30 deg down, 75 deg wide; world x,z -> uv = x / tile (what InitialScale does in game)
W, Hh = 1600, 900; fov = math.radians(75); f = (W / 2) / math.tan(fov / 2); pitch = math.radians(30); eye = 1.7
yy, xx = np.mgrid[0:Hh, 0:W].astype(np.float32); dx = (xx - W / 2) / f; dy = -(yy - Hh / 2) / f
dirx = dx; diry = dy * math.cos(pitch) - math.sin(pitch); dirz = dy * math.sin(pitch) + math.cos(pitch)
t = np.where(diry < -1e-3, eye / -diry, np.inf); X = dirx * t; Z = dirz * t
ok = np.isfinite(t) & (t < 60)
u = np.mod(np.where(ok, X, 0) / o.tile, 1.0); v = np.mod(np.where(ok, Z, 0) / o.tile, 1.0)
lvl = K.mips(np.dstack([lit]), 12)
# pick a mip by footprint (texels per pixel) so the far field does not alias, as the GPU does
fp = np.where(ok, t / f * N / o.tile, 1); m = np.clip(np.log2(np.maximum(fp, 1)), 0, 11).astype(int)
img = np.zeros((Hh, W, 3), np.float32)
for k in range(12):
    s = (m == k) & ok
    if not s.any(): continue
    a = lvl[k]; n = a.shape[0]; img[s] = a[(v[s] * n).astype(int) % n, (u[s] * n).astype(int) % n]
img[~ok] = (0.55, 0.62, 0.66)
Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8)).save(os.path.join(o.out, o.name + "_view.png"))
print("%s from %s: tile %.2f m -> InitialScale %.3f; mean colour %s, mean gloss %.2f, mean AO %.2f" % (o.name, sid, o.tile, o.tile / 2,
      np.round(col.reshape(-1, 3).mean(0), 3), gloss.mean(), ao.mean()))
if o.preview_only: sys.exit(0)
def write(path, img, fmt):
    lv = K.mips(img, 12); data = b"".join(K.enc((np.clip(l, 0, 1) * 255 + 0.5).astype(np.uint8), ["-u4"]) for l in lv)
    hdr = struct.pack("<4sIIIIIII44s", b"DDS ", 124, 0xA1007, N, N, (N // 4) * (N // 4) * 16, 0, len(lv), b"\0" * 44)
    hdr += struct.pack("<IIIIIIII", 32, 0x4, struct.unpack("<I", b"DX10")[0], 0, 0, 0, 0, 0) + struct.pack("<IIIII", 0x401008, 0, 0, 0, 0)
    hdr += struct.pack("<IIIII", fmt, 3, 0, 1, 0); open(path, "wb").write(hdr + data)
for nm, im, fmt in (("cm", cm, 99), ("ng", ng, 98), ("add", add, 99)): write(os.path.join(o.out, o.name + "_ForAxisXZ_%s.dds" % nm), im, fmt)
print("written", o.name)
