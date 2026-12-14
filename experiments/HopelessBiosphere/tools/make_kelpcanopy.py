# make_kelpcanopy.py - HopelessBiosphere kelp CANOPY patches (2026-11-01, owner: "kelp also forms canopies"; "not all coral is canopy").
# Why patches: the game puts at most one environment item on a random spot about every 17 x 17 m (0.0034 per m2, FromLegacyPlanet), upright
# along gravity with a random turn (MyProceduralLogicalSector.ScanItems: Quaternion.CreateFromForwardUp(random perpendicular, -Gravity),
# measured from the IL). One plant per spot can never close a canopy, so every item is a patch about 20 m across that fills its spot.
# Photos looked at first (Wikimedia Commons, browser, 2026-11-01): "Kelp forest Channel Islands.JPG" and "Floating top of a kelp forest,
# Lime Kiln Point State Park.jpg" (fronds lying flat on the surface in long streamers), "Bosque de Macrocystis pyrifera desde el aire.jpg"
# (dark brown canopy mats covering the water along a rocky coast), "Macrocystis pyrifera kelp forest Cojo Anchorage.jpg" (golden fronds
# with many blades, from below), "Foret sous-marine a Molene (Ifremer 00675-78700 - 31609).jpg" (Laminaria hyperborea: stiff stipes about
# a metre, crusted with red seaweed, each topped by a hand-shaped frond split into straps, the fronds touching into a low canopy),
# "Kelp forest at Alphard Banks P4100481.jpg" (Ecklonia: a closed low canopy of overlapping strap blades about 1 m up).
# Published:
#  - Giant kelp (Macrocystis pyrifera): 3-30 m deep, most plants 6-30 m (Sanctuary SIMoN species page); anchors at up to about 30-40 m;
#    fronds that reach the surface spread into dense mats, in places covering the whole surface over the kelp's depth range; gas-filled
#    bladders along the fronds keep them up (LibreTexts, Introduction to Ocean Sciences 15.3 Kelp Forests); holdfast ~1 m high in old plants
#    (SIMoN).
#  - Laminaria hyperborea: stipe usually up to 1 m (to 3 m recorded); frond up to 1 m, divided into 5-20 straps; 1-36 m deep (MarLIN
#    species 1309); average maximum stipe length over 150 cm in Scotland, under 100 cm in southern England; forms a dense canopy that thins
#    with depth into a kelp "park" (MarLIN biotope LhypT, citing Pessarrodona et al. 2018).
# Game choices on top: canopy bands every 2 m from 4 to 30 m (a plant's surface canopy is 0.4-2.4 m under the water); the low canopy alone
# from 2 to 4 m and from 30 to 40 m (a thinner "park" there).
# SWAY: as make_kelp.py (height bands, each a material with its own user:WindScale; the base does not move). Canopy at the top band.
# usage: python3 make_kelpcanopy.py <out dir> <texture folder in game paths>
import sys, os, math, json, random, struct
import numpy as np
from PIL import Image
OUT = sys.argv[1]; TEXDIR = sys.argv[2]; os.makedirs(OUT, exist_ok=True)
sys.argv = [sys.argv[0], OUT, TEXDIR]; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K
BANDS = K.BANDS                                                     # (WindScale, WindFrequency) per height band: 0 base .. 3 top
R_PATCH = 10.5                                                      # patch radius, m (spots are ~17 m apart on average, at random)
SLOPE_BURY = 0.6                                                    # stipes go on below the item's ground plane by 0.6 x distance from the centre (~31 deg)
def v(*a): return np.array(a, float)
def norm(x): l = np.linalg.norm(x); return x / l if l > 1e-12 else x

# ------------------------------------------------------------------ Laminaria texture (frond atlas + stipe)
TW = TH = 1024; FU = 0.75                                           # two fronds stacked in u 0..0.75 (each v 0..0.5 / 0.5..1), stipe in u 0.8..1
def frond_cell(cw, ch, seed):
    rng = np.random.default_rng(seed); r = random.Random(seed)
    ys, xs = np.mgrid[0:ch, 0:cw].astype(np.float32); t = xs / (cw - 1); y = (ys - ch / 2) / (ch / 2)       # t along the frond, y across (-1..1)
    nst = r.randint(9, 14); split = r.uniform(0.14, 0.22)                                          # 5-20 straps (MarLIN); long fingers (Molene photo)
    half = np.clip(np.sin(np.pi * np.clip(t / 0.30, 0, 1) / 2), 0, 1) ** 0.6 * 0.95                         # the palm widens from the stipe
    inside = np.abs(y) < half
    # straps: from t=split the palm divides; each strap a band of the fan, tapering to its tip; lengths vary
    ang = np.arctan2(y, np.maximum(t, 1e-3) * 2.2)                                                           # fan angle
    k = (ang / (math.pi / 2) * 0.5 + 0.5) * nst; frac = k - np.floor(k); idx = np.floor(k).astype(int)
    tips = np.array([r.uniform(0.75, 1.0) for _ in range(nst + 1)])[np.clip(idx, 0, nst)]
    strap_w = np.clip(1 - t / tips, 0, 1) ** 0.5 * 0.85                                                            # strap narrows to its tip
    gap = np.abs(frac - 0.5) * 2 > np.maximum(strap_w * 0.92, 0.05)
    alpha = inside & (t <= tips) & ~((t > split) & gap)
    a = alpha.astype(np.float32)
    base = np.array([0.20, 0.13, 0.05]); gold = np.array([0.42, 0.29, 0.10]); tipc = np.array([0.50, 0.38, 0.15])   # dark glossy brown -> golden tips
    tt = t[..., None]; col = np.where(tt < 0.5, base + (gold - base) * (tt / 0.5), gold + (tipc - gold) * ((tt - 0.5) / 0.5))
    col = col * (0.85 + 0.25 * K._noise((ch, cw), 30, rng)[..., None] * 0.5)
    hh = 0.5 + 0.2 * np.sin(t * r.uniform(40, 60) + 0.3 * K._noise((ch, cw), 50, rng)) * np.clip(t - split, 0, 1) + 0.1 * K._noise((ch, cw), 8, rng)
    old = (K._noise((ch, cw), 25, rng) > 0.75) & (t > 0.7); col[old] = col[old] * 0.85 + np.array([0.55, 0.50, 0.40]) * 0.15   # pale epiphyte crust on old tips
    gl = np.full((ch, cw), 0.55, np.float32)
    return col, a, hh, gl
def laminaria_textures():
    col = np.zeros((TH, TW, 3), np.float32); al = np.zeros((TH, TW), np.float32); hh = np.zeros((TH, TW), np.float32); gl = np.full((TH, TW), 0.4, np.float32)
    cw, ch = int(TW * FU), TH // 2
    for k in range(2):
        c, a, h, g = frond_cell(cw, ch, 300 + k); y0 = k * ch
        col[y0:y0 + ch, :cw] = c; al[y0:y0 + ch, :cw] = a; hh[y0:y0 + ch, :cw] = h; gl[y0:y0 + ch, :cw] = g
    rng = np.random.default_rng(31); x0 = int(TW * 0.8); sw = TW - x0                              # stipe: rough brown, red seaweed crust (Molene photo)
    rough = K._noise((TH, sw), 12, rng); red = K._noise((TH, sw), 40, rng) > 0.1
    c = np.array([0.24, 0.17, 0.08]) * (0.8 + 0.3 * rough[..., None])
    c[red] = np.array([0.34, 0.12, 0.09]) * (0.8 + 0.4 * rough[red][..., None])
    col[:, x0:] = c; al[:, x0:] = 1; hh[:, x0:] = 0.4 + 0.3 * rough + 0.2 * red; gl[:, x0:] = 0.25
    m = al > 0.5; acc = col.copy(); mm = m.copy()                                                   # bleed colour past the mask (mips)
    for _ in range(16):
        s_ = np.zeros_like(acc); n_ = np.zeros(mm.shape, np.float32)
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0)):
            r_ = np.roll(mm, (dy, dx), (0, 1)); s_ += np.roll(acc, (dy, dx), (0, 1)) * r_[..., None]; n_ += r_
        new = (~mm) & (n_ > 0); acc[new] = s_[new] / n_[new][:, None]; mm |= new
    gx = np.gradient(hh, axis=1) * 6; gy = np.gradient(hh, axis=0) * 6
    n = np.dstack([-gx, gy, np.ones_like(hh)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    return np.dstack([acc, np.zeros_like(al)]), np.dstack([n * 0.5 + 0.5, gl]), np.dstack([al, al, al, np.ones_like(al)])

# ------------------------------------------------------------------ geometry
class Mesh:
    """Parts per (texture set, height band)."""
    def __init__(s): s.P, s.N, s.T, s.UV = [], [], [], []; s.tri = {}
    def quad(s, tex, band, a, b, c, d, n, t, uva, uvb, uvc, uvd):
        i = len(s.P)
        for p, uv in ((a, uva), (b, uvb), (c, uvc), (d, uvd)): s.P.append(list(p)); s.N.append(list(n)); s.T.append(list(t) + [1.0]); s.UV.append(uv)
        s.tri.setdefault((tex, band), []).extend([i, i + 2, i + 1, i, i + 3, i + 2])
def band_of(y, H):
    return 0 if y < 0.4 else 1 if y < H * 0.35 else 2 if y < H * 0.7 else 3
def strip(m, tex, pts, w, side, uv0, uv1, H, bandf=None):
    """Flat strip through pts (crossed with its twin by the caller if wanted), u from uv0[0]..uv1[0], v uv0[1]..uv1[1] along."""
    L = len(pts) - 1
    for k in range(L):
        p0, p1 = pts[k], pts[k + 1]; b = band_of((p0[1] + p1[1]) / 2, H) if bandf is None else bandf
        n = norm(np.cross(p1 - p0, side)); t = norm(side)
        va = uv0[1] + (uv1[1] - uv0[1]) * k / L; vb = uv0[1] + (uv1[1] - uv0[1]) * (k + 1) / L
        m.quad(tex, b, p0 - side * w, p0 + side * w, p1 + side * w, p1 - side * w, n, t, (uv0[0], va), (uv1[0], va), (uv1[0], vb), (uv0[0], vb))
def blade(m, tex, at, axis, side, L, wid, var, H, droop=0.12, seg=2, cells=(2, 2), cellw=0.75):
    cwu = cellw / cells[0]; cvh = 1.0 / cells[1]; cu, cv = (var % cells[0]) * cwu, (var // cells[0]) * cvh
    n = norm(np.cross(side, axis))
    for q in range(seg):
        t0, t1 = q / seg, (q + 1) / seg
        c0 = at + axis * L * t0 - v(0, droop * L * t0 * t0, 0); c1 = at + axis * L * t1 - v(0, droop * L * t1 * t1, 0)
        b = band_of((c0[1] + c1[1]) / 2, H)
        m.quad(tex, b, c0 - side * wid / 2, c0 + side * wid / 2, c1 + side * wid / 2, c1 - side * wid / 2, n, axis,
               (cu + t0 * cwu, cv), (cu + t0 * cwu, cv + cvh), (cu + t1 * cwu, cv + cvh), (cu + t1 * cwu, cv))
def bury(r): return SLOPE_BURY * r

def giant(m, base, H, r, drift, nfr, rnd, lod):
    """One Macrocystis: fronds rise from the holdfast to the surface (y = H) and lie there downstream as a mat."""
    yb = -bury(np.hypot(base[0], base[2])); step = 0.55 * (1, 2, 4)[lod]
    for f in range(nfr):
        # fronds lean downstream (the current) and wander: the Cojo Anchorage photo shows no straight columns
        az = drift + rnd.uniform(-1.0, 1.0); lean = rnd.uniform(0.15, 0.35) * H
        top = base + v(math.cos(az) * lean, H, math.sin(az) * lean)
        n_s = max(4, int((H - yb) / (1.5 * (1, 1.5, 3)[lod])))
        ph = [rnd.uniform(0, 6.28) for _ in range(4)]; amp = rnd.uniform(0.4, 1.1)
        pts = [base * (1 - s) + top * s + v(0, yb * (1 - s), 0)
               + v(math.sin(s * 5.1 + ph[0]) + 0.5 * math.sin(s * 11.3 + ph[1]), 0, math.cos(s * 4.3 + ph[2]) + 0.5 * math.sin(s * 9.7 + ph[3])) * amp * math.sin(math.pi * s) ** 0.7
               for s in np.linspace(0, 1, n_s + 1)]
        for side in ((v(1, 0, 0), v(0, 0, 1)) if lod < 2 else (v(1, 0, 0),)):
            strip(m, "kelp", pts, side * 0.02, side, (0.8, 1.0), (1.0, 0.0), H)
        # blades along the rising frond (golden-angle spread, rising 30-50 deg), one bladder-based blade every ~0.55 m
        y = 1.0; k = 0
        while y < H - 0.6:
            s = (y - yb) / (H - yb); i = min(len(pts) - 2, int(s * (len(pts) - 1))); fr = s * (len(pts) - 1) - i
            at = pts[i] * (1 - fr) + pts[i + 1] * fr
            ang = (az if rnd.random() < 0.6 else rnd.uniform(0, 6.28)) + rnd.uniform(-0.9, 0.9); d = v(math.cos(ang), 0, math.sin(ang))   # blades stream mostly downstream
            up = math.radians(rnd.uniform(25, 75)); axis = norm(d * math.sin(up) + v(0, math.cos(up), 0)); side = norm(np.cross(axis, v(0, 1, 0)) + v(0, rnd.uniform(-0.4, 0.4), 0))
            L = rnd.uniform(0.6, 1.3) * (1, 1.3, 1.6)[lod]; blade(m, "kelp", at, axis, side, L, L * rnd.uniform(0.24, 0.32), rnd.randrange(4), H, droop=rnd.uniform(0.1, 0.45), seg=1 if lod else 2)
            y += step * rnd.uniform(0.5, 1.5); k += 1
        # the surface canopy: the frond's top lies downstream (drift +- 40 deg) 3-8 m, blades lying flat on both sides
        cl = rnd.uniform(3.0, 8.0); ca = drift + rnd.uniform(-0.7, 0.7); cd = v(math.cos(ca), 0, math.sin(ca))
        nseg = max(2, int(cl / (1.0 if lod == 0 else 2.0)))
        cpts = [top + cd * cl * q / nseg + v(-cd[2], 0, cd[0]) * 0.4 * math.sin(q * 1.3 + f) - v(0, 0.08 * q / nseg, 0) for q in range(nseg + 1)]
        strip(m, "kelp", cpts, v(0, 0.02, 0), v(0, 1, 0), (0.8, 1.0), (1.0, 0.0), H, bandf=3)
        q = 0.3
        while q < cl:
            at = top + cd * q + v(-cd[2], 0, cd[0]) * 0.4 * math.sin(q / cl * nseg * 1.3 + f)
            for sgn in (1, -1):
                a2 = ca + sgn * rnd.uniform(0.35, 0.8); ax = v(math.cos(a2), rnd.uniform(-0.05, 0.02), math.sin(a2)); ax = norm(ax)
                sd = norm(np.cross(ax, v(0, 1, 0))) * -1; sd[1] = rnd.uniform(-0.15, 0.15); sd = norm(sd)
                L = rnd.uniform(0.7, 1.1); blade(m, "kelp", at, ax, sd, L, L * 0.32, rnd.randrange(4), H, droop=0.02, seg=1)
                if lod >= 1: break
            q += (0.45, 0.8, 1.5)[lod] * rnd.uniform(0.8, 1.2)
    # holdfast: a low tangle of haptera (~0.5-1 m), never moves
    for qq in range(8 if lod == 0 else 4):
        a0 = 2 * math.pi * qq / (8 if lod == 0 else 4); a1 = a0 + 2 * math.pi / (8 if lod == 0 else 4); rr = 0.45
        p0 = base + v(math.cos(a0) * rr, yb * 0 , math.sin(a0) * rr); p1 = base + v(math.cos(a1) * rr, 0, math.sin(a1) * rr)
        n = norm(v(math.cos((a0 + a1) / 2), 0.6, math.sin((a0 + a1) / 2)))
        m.quad("kelp", 0, p0, p1, base + v(0, 0.5, 0), base + v(0, 0.5, 0), n, norm(p1 - p0), (0.8, 1), (1, 1), (1, 0), (0.8, 0))

def laminaria(m, base, rnd, H, lod, stipe=(0.6, 1.5), frond=(0.6, 1.0)):
    """L. hyperborea / Ecklonia-type: a stiff stipe (0.6-1.5 m) and one digitate frond (0.6-1 m) bending over."""
    yb = -bury(np.hypot(base[0], base[2])); S = rnd.uniform(*stipe); lean = rnd.uniform(-0.15, 0.15)
    az = rnd.uniform(0, 2 * math.pi); top = base + v(math.cos(az) * lean, S, math.sin(az) * lean)
    bot = base + v(0, yb, 0)
    pts = [bot, base + (top - base) * 0.0, base + (top - base) * 0.5, top] if yb < -0.05 else [base, base + (top - base) * 0.5, top]
    for side in ((v(1, 0, 0), v(0, 0, 1)) if lod == 0 else (v(1, 0, 0),)):
        strip(m, "lam", pts, side * 0.022, side, (0.8, 1.0), (1.0, 0.0), H)
    L = rnd.uniform(*frond); fa = rnd.uniform(0, 2 * math.pi); fd = v(math.cos(fa), 0, math.sin(fa))
    up = math.radians(rnd.uniform(45, 85)); axis = norm(fd * math.sin(up) + v(0, math.cos(up), 0))     # fronds lie out sideways and touch; side = norm(np.cross(axis, v(0, 1, 0)))
    side = norm(side + v(0, rnd.uniform(-0.3, 0.3), 0))
    blade(m, "lam", top, axis, side, L, L * 0.75, rnd.randrange(2), H, droop=rnd.uniform(0.35, 0.7), seg=(3, 2, 1)[lod], cells=(1, 2), cellw=FU)

def patch(kind, H, seed, lod):
    """kind 'giant': giant kelp to the surface at y = H over a Laminaria understory; 'low': a closed low canopy; 'park': a thinner deep one."""
    rnd = random.Random(seed); m = Mesh(); drift = rnd.uniform(0, 2 * math.pi)
    def pos(rmax, centre_bias):
        while True:
            r = rmax * math.sqrt(rnd.random()) ; a = rnd.uniform(0, 2 * math.pi)
            if rnd.random() < math.exp(-centre_bias * (r / rmax) ** 2): return v(math.cos(a) * r, 0, math.sin(a) * r)
    if kind == "giant":
        ng = 9; under = 120
        for g in range(ng): giant(m, pos(R_PATCH * 0.8, 0.4), H, R_PATCH, drift, rnd.randint(6, 9), rnd, lod)
    elif kind == "low": under = 700
    else: under = 220
    if lod == 2: under //= 4
    elif lod == 1: under //= 2
    Hl = 2.5
    for _ in range(under):
        laminaria(m, pos(R_PATCH, 1.2 if kind != "giant" else 0.8), rnd, H if kind == "giant" else Hl, lod,
                  stipe=(0.8, 1.6) if kind != "park" else (0.6, 1.2))
    return m

TEX = {"kelp": ("Kelp_cm.dds", "Kelp_ng.dds", "Kelp_alphamask.dds"), "lam": ("Laminaria_cm.dds", "Laminaria_ng.dds", "Laminaria_alphamask.dds")}
def write_meshbin(m, path, prefix):
    n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    keys = sorted(k for k in m.tri if m.tri[k])
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    out.append(struct.pack("<i", len(keys)))
    for tex, b in keys:
        cm, ng, am = TEX[tex]
        props = {"ColorMetalTexture": TEXDIR + "\\" + cm, "NormalGlossTexture": TEXDIR + "\\" + ng, "AlphamaskTexture": TEXDIR + "\\" + am}
        if BANDS[b][0] > 0: props["user:WindScale"] = repr(BANDS[b][0]); props["user:WindFrequency"] = repr(BANDS[b][1])
        out += [s("%s_%s_B%d" % (prefix, tex, b)), s("ALPHA_MASKED"), struct.pack("<i", len(props))] + [s(k) + s(vv) for k, vv in props.items()]
        out += [s(""), s(""), struct.pack("<i", len(m.tri[(tex, b)])), np.array(m.tri[(tex, b)], "<i4").tobytes()]
    open(path, "wb").write(b"".join(out))
    return {"verts": n, "tris": sum(len(m.tri[k]) for k in keys) // 3}

# the model list: name -> (kind, H)
MODELS = {"HS_KelpLowCanopy": ("low", 0.0), "HS_KelpPark": ("park", 0.0)}
for d0 in range(4, 30, 2): MODELS["HS_KelpCanopy%02d" % d0] = ("giant", d0 - 0.4)
if __name__ == "__main__":
    only = os.environ.get("ONLY")
    if not os.environ.get("NO_TEX"):
        cm, ng, am = laminaria_textures()
        for nm, img, k in (("cm", cm, "cm"), ("ng", ng, "ng"), ("alphamask", am, "bc4")):
            Image.fromarray((np.clip(img[..., :3], 0, 1) * 255).astype(np.uint8)).save(os.path.join(OUT, "Laminaria_%s_preview.png" % nm))
            K.write_dds(os.path.join(OUT, "Laminaria_%s.dds" % nm), img, k)
    info = {}
    for name, (kind, H) in MODELS.items():
        if only and name not in only.split(","): continue
        seed = abs(hash(name)) % 100000 if False else sum(map(ord, name)) * 7
        for lod in range(3):
            nm = name + ("" if lod == 0 else "_LOD%d" % lod)
            info[nm] = write_meshbin(patch(kind, H, seed, lod), os.path.join(OUT, nm + ".bin"), name)
        print(name, info[name], info[name + "_LOD1"], info[name + "_LOD2"])
    json.dump(info, open(os.path.join(OUT, "kelpcanopy_info.json"), "w"), indent=1)
