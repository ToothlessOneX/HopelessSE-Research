# make_coralcanopy.py - HopelessBiosphere coral reef PATCHES by depth zone (2026-11-01, owner: "coral forms canopies and you missed that";
# "not all coral is canopy"). One environment item per random spot about every 17 x 17 m (see make_kelpcanopy.py), so each item is a
# patch about 20 m across.
# Photos looked at first (Wikimedia Commons, browser, 2026-11-01): "Acropora hyacinthus-multilevel.jpg" (many tables at different heights,
# overlapping in tiers, a second plate under the first, pale rims, dark shade beneath), "Acropora hyacinthus, Poruma.JPG" and "Acropora
# cytherea, Poruma.JPG" (cream-tan plates on a short central stalk, lobed edge, a fine bumpy top of upturned branchlet tips), "Acropora
# cytherea.jpg" (a large plate over lumpy khaki Porites boulders and smaller domes), "Acropora palmata Gaulin Reef 2000.jpg" and "Acropora
# palmata Alligator Reef 20230711.jpg" (elkhorn: thick flattened antler branches, mustard-brown, standing in a thicket in shallow water),
# "Acropora muricata, Port Launay" (staghorn-type thickets).
# Published:
#  - Acropora hyacinthus: plate- or table-shaped colonies of thin branches; 1-25 m deep (Wikipedia); colony maximum diameter 300 cm
#    (Coral Trait Database, trait 90). Coral cover beneath A. hyacinthus tables is four times lower than on the open reef crest; recruits
#    under the tables mostly die (Baird & Hughes, JCU 12914): tables shade the reef under them -- a canopy.
#  - Acropora palmata (elkhorn): thick, sturdy antler-like branches, over 2 m; shallow water 1-5 m, reef crest and fore reef shallower than
#    6 m, isolated colonies to 20 m; extensive, densely aggregated thickets (NOAA Fisheries species page, archived).
#  - Reef-building corals mostly in the light zone to ~30 m (NOAA coral tutorial).
# Zones (game choice on the published ranges): crest 0.5-6 m (elkhorn thickets, a few tables), slope 6-25 m (tiered table canopy over massive
# corals and staghorn), deep 25-30 m (no canopy: massive and plating corals only).
# Plate thickness (~4 cm), stalk thickness and table spacing are read from the photos (no published value found).
# usage: python3 make_coralcanopy.py <out dir> <texture folder in game paths>
import sys, os, math, json, importlib.util
import numpy as np
from PIL import Image
OUT = sys.argv[1]; TEXDIR = sys.argv[2]; os.makedirs(OUT, exist_ok=True)
HERE = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("coral", os.path.join(HERE, "make_coral.py")); C = importlib.util.module_from_spec(spec)
_argv = sys.argv; sys.argv = [_argv[0], OUT, TEXDIR]; spec.loader.exec_module(C); sys.argv = _argv
K = C.K; norm = C.norm
R_PATCH = 10.5; SLOPE_BURY = 0.6
def bury(x, z): return -SLOPE_BURY * math.hypot(x, z)
MATS = dict(C.MATS); MATS.update({"table": "CoralTable2", "tableb": "CoralTableUnder", "porites": "CoralPorites", "elk": "CoralStaghorn"})

# ------------------------------------------------------------------ textures
def table2_texture(N=1024):
    """Top of a table: radiating branches under a carpet of short upturned branchlet tips (dots ~1 cm), cream-tan, pale rim."""
    rng = np.random.default_rng(71)
    y, x = (np.mgrid[0:N, 0:N].astype(np.float32) - N / 2) / (N / 2); r = np.hypot(x, y); a = np.arctan2(y, x)
    cells = C.pnoise(N, 3.0, rng, 1); dots = np.clip((cells - 0.3) * 2.5, 0, 1)            # branchlet tips
    rays = 0.5 + 0.5 * np.sin(a * 90 + 6 * C.pnoise(N, 60, rng, 2))                         # radiating branches showing between tips
    h = 0.6 * dots + 0.25 * rays * (1 - dots) + 0.15 * C.pnoise(N, 12, rng, 2)
    base = np.array([0.80, 0.71, 0.52]); tipc = np.array([0.90, 0.85, 0.72]); low = np.array([0.50, 0.42, 0.29])
    col = low[None, None] * (1 - h[..., None]) + base[None, None] * h[..., None]
    col = col * (0.9 + 0.12 * C.pnoise(N, 150, rng, 3)[..., None])
    rim = np.clip((r - 0.86) / 0.1, 0, 1)[..., None]; col = col * (1 - rim) + tipc * rim         # paler growing margin (photos)
    col = np.clip(col, 0, 1)
    n = C.nmap(h * 3.0, 1.0)
    return np.dstack([col, np.zeros((N, N))]).astype(np.float32), np.dstack([n * 0.5 + 0.5, np.full((N, N), 0.35)]).astype(np.float32)
def porites_texture(N=1024):
    """Massive Porites: khaki to yellow-brown, a fine pitted surface (corallites ~1-2 mm), soft lumps."""
    rng = np.random.default_rng(72)
    pits = C.pnoise(N, 1.6, rng, 1); lumps = C.pnoise(N, 120, rng, 3)
    h = 0.3 * np.clip(pits, -1, 1) + 0.7 * lumps
    col = np.array([0.62, 0.55, 0.34])[None, None] * (0.85 + 0.15 * lumps[..., None]) * (1 - 0.12 * np.clip(-pits, 0, 1)[..., None])
    col = col * (1 + 0.08 * C.pnoise(N, 300, rng, 2)[..., None])
    n = C.nmap(h * 1.5, 1.0)
    return np.dstack([np.clip(col, 0, 1), np.zeros((N, N))]).astype(np.float32), np.dstack([n * 0.5 + 0.5, np.full((N, N), 0.3)]).astype(np.float32)

# ------------------------------------------------------------------ geometry
def plate(m, c, R, rng, lod, dish=0.0, part="table"):
    """A lobed horizontal plate ~4 cm thick: top (branchlet carpet), underside, edge; slightly dished or flat."""
    na, nr = (28, 4) if lod == 0 else (16, 2) if lod == 1 else (10, 1)
    ph = [rng.uniform(0, 6.28) for _ in range(4)]
    out = [1 + 0.13 * math.sin(3 * a + ph[0]) + 0.08 * math.sin(5 * a + ph[1]) + 0.05 * math.sin(11 * a + ph[2]) for a in np.linspace(0, 2 * math.pi, na + 1)]
    top = {}; bot = {}
    for i in range(na + 1):
        a = 2 * math.pi * i / na
        for j in range(nr + 1):
            t = j / nr; rr = R * out[i] * t; x, z = c[0] + math.cos(a) * rr, c[2] + math.sin(a) * rr
            yy = c[1] + dish * t * t
            uv = (0.5 + math.cos(a) * t * out[i] * 0.46, 0.5 + math.sin(a) * t * out[i] * 0.46)
            top[(i, j)] = m.v((x, yy + 0.02, z), (0, 1, 0), (1, 0, 0), uv); bot[(i, j)] = m.v((x, yy - 0.025, z), (0, -1, 0), (1, 0, 0), (uv[0] * 0.3, uv[1] * 0.3))
    for i in range(na):
        for j in range(nr):
            a, b, cc, d = top[(i, j)], top[(i + 1, j)], top[(i + 1, j + 1)], top[(i, j + 1)]; m.t(part, a, b, cc); m.t(part, a, cc, d)
            a, b, cc, d = bot[(i, j)], bot[(i + 1, j)], bot[(i + 1, j + 1)], bot[(i, j + 1)]; m.t("tableb", a, cc, b); m.t("tableb", a, d, cc)
        a, b, cc, d = top[(i, nr)], top[(i + 1, nr)], bot[(i + 1, nr)], bot[(i, nr)]
        p = np.array(m.P[a]) - np.array(c); e = norm(np.array([p[0], 0.0, p[2]]))
        ea, eb, ec, ed = [m.v(m.P[q], e, (0, 1, 0), (0.97, 0.5)) for q in (a, b, cc, d)]; m.t(part, ea, ec, eb); m.t(part, ea, ed, ec)
def table(m, c, R, height, rng, lod, tiers=1):
    """Acropora hyacinthus/cytherea: a stout central stalk (into the ground on slopes) and one or two plates (the multilevel photo)."""
    yb = bury(c[0], c[2]) - 0.1; top = c + np.array([0, height, 0])
    stalk(m, c + np.array([0, yb, 0]), top - np.array([0, 0.03, 0]), 0.12 + 0.08 * R, 8 if lod == 0 else 5)   # short, stout, hidden under the plate (photos)
    plate(m, top, R, rng, lod, dish=rng.uniform(-0.02, 0.06))
    if tiers > 1 and lod < 2:                                                         # a second, smaller plate 15-30 cm under the first
        plate(m, top - np.array([rng.uniform(-0.2, 0.2), rng.uniform(0.15, 0.3), rng.uniform(-0.2, 0.2)]), R * rng.uniform(0.5, 0.75), rng, lod, dish=0.02)
def stalk(m, a, b, r, sides):
    """An open cylinder (no caps) a -> b, flaring a little at the top, on the dark underside texture."""
    rings = []
    for k, (p, rr) in enumerate(((a, r), ((a + b) / 2, r * 0.85), (b, r * 1.3))):
        ring = []
        for s_ in range(sides + 1):
            ang = 2 * math.pi * s_ / sides; n = np.array([math.cos(ang), 0.0, math.sin(ang)])
            ring.append(m.v(p + n * rr, n, (0, 1, 0), (0.45 + 0.1 * s_ / sides, 0.45 + k * 0.05)))   # the dark middle of the underside texture
        rings.append(ring)
    for k in range(2):
        for s_ in range(sides):
            a_, b_, c_, d_ = rings[k][s_], rings[k][s_ + 1], rings[k + 1][s_ + 1], rings[k + 1][s_]; m.t("tableb", a_, c_, b_); m.t("tableb", a_, d_, c_)
def mound(m, c, R, hgt, rng, lod, part="porites"):
    """A massive coral mound: a lumpy dome continued straight down into the ground (slopes), azimuthal UV as make_coral.dome."""
    nu, nv = (20, 7) if lod == 0 else (14, 4) if lod == 1 else (9, 3)
    ph0 = rng.uniform(0, 6.28); lob = [rng.uniform(0, 6.28) for _ in range(3)]; yb = bury(c[0], c[2]) - 0.2; idx = {}
    rows = [(math.pi / 2) * j / nv for j in range(nv + 1)] + [None]
    for j, th in enumerate(rows):
        for i in range(nu + 1):
            p_ = 2 * math.pi * i / nu
            wob = 1 + 0.10 * math.sin(3 * p_ + lob[0]) + 0.06 * math.sin(5 * p_ + lob[1]) + 0.04 * math.sin(7 * p_ + lob[2])
            if th is None: d = np.array([math.cos(p_), 0.0, math.sin(p_)]); pos = c + np.array([d[0] * R * wob, yb, d[2] * R * wob]); thv = math.pi / 2 + 0.3
            else:
                d = np.array([math.sin(th) * math.cos(p_), math.cos(th), math.sin(th) * math.sin(p_)])
                bump = 1 + 0.06 * math.sin(4 * th + 3 * p_ + lob[0]) * math.sin(th)
                pos = c + np.array([d[0] * R * wob * bump, d[1] * hgt * bump, d[2] * R * wob * bump]); thv = th
            arc = thv * (R + hgt) / 2; uv = (0.5 + math.cos(p_ + ph0) * arc / 2.0, 0.5 + math.sin(p_ + ph0) * arc / 2.0)
            n = norm(np.array([d[0] / R, (d[1] / hgt) if th is not None else 0.0, d[2] / R])); tg = np.array([-math.sin(p_), 0, math.cos(p_)])
            idx[(i, j)] = m.v(pos, n, tg, uv)
    for j in range(len(rows) - 1):
        for i in range(nu):
            a, b, cc, d = idx[(i, j)], idx[(i + 1, j)], idx[(i + 1, j + 1)], idx[(i, j + 1)]; m.t(part, a, cc, b); m.t(part, a, d, cc)
def flat_branch(m, pts, widths, thick, lod):
    """An elkhorn branch: a flattened tube (elliptical section, wide in the horizontal), v along for the pale tips."""
    sides = 8 if lod == 0 else 5; rings = []; L = 0.0
    for k, p in enumerate(pts):
        d = norm(pts[min(k + 1, len(pts) - 1)] - pts[max(k - 1, 0)])
        a = norm(np.cross(d, [0, 1, 0]) if abs(d[1]) < 0.95 else np.cross(d, [1, 0, 0])); b = np.cross(d, a)
        if k > 0: L += np.linalg.norm(pts[k] - pts[k - 1])
        ring = []
        for s in range(sides + 1):
            ang = 2 * math.pi * s / sides; off = a * math.cos(ang) * widths[k] + b * math.sin(ang) * thick
            nn = norm(a * math.cos(ang) / max(widths[k], 1e-3) + b * math.sin(ang) / thick)
            ring.append(m.v(p + off, nn, d, (s / sides, (L - 0) / 0.6)))
        rings.append(ring)
    tot = L
    for ring in rings:                                                                # v measured from the tip (pale tips in the staghorn texture)
        for q in ring: m.UV[q][1] = min(0.95, (tot - m.UV[q][1] * 0.6) / 0.6)
    for k in range(len(rings) - 1):
        for s in range(sides):
            a_, b_, c_, d_ = rings[k][s], rings[k][s + 1], rings[k + 1][s + 1], rings[k + 1][s]; m.t("elk", a_, c_, b_); m.t("elk", a_, d_, c_)
def elkhorn(m, c, size, rng, lod):
    """Acropora palmata: a thick trunk from the ground and 3-6 broad flattened branches rising then spreading, forking once or twice."""
    yb = bury(c[0], c[2]) - 0.1
    def grow(p, d, length, w, depth):
        n = 3 if lod == 0 else 2; pts = [p]; dd = d.copy()
        for k in range(n):
            dd = norm(dd + rng.normal(0, 0.06, 3) + np.array([0, -0.12 * (k / n), 0])); pts.append(pts[-1] + dd * length / n)   # palms level out
        flat_branch(m, pts, [w * (1 - 0.15 * k / n) for k in range(len(pts))], 0.03, lod)
        if depth > 0:
            for f in range(2):
                side = norm(np.cross(dd, [0, 1, 0])) * (1 if f else -1); ang = math.radians(rng.uniform(25, 45))
                nd = norm(dd * math.cos(ang) + side * math.sin(ang)); grow(pts[-1] - dd * 0.03, nd, length * rng.uniform(0.6, 0.8), w * 0.7, depth - 1)
    trunk_top = c + np.array([0, 0.18 * size, 0])
    C.tube(m, "elk", [c + np.array([0, yb, 0]), c, trunk_top], [0.10, 0.09, 0.08], 0.0, 1.0 / 0.6, sides=6 if lod == 0 else 4)
    for k in range(int(rng.integers(3, 6))):
        az = rng.uniform(0, 2 * math.pi); el = math.radians(rng.uniform(15, 40))
        d = np.array([math.cos(az) * math.cos(el), math.sin(el), math.sin(az) * math.cos(el)])
        grow(trunk_top, d, size * rng.uniform(0.3, 0.45), rng.uniform(0.12, 0.2), 1)

def pos_in(rng, rmax, bias=0.6):
    while True:
        r = rmax * math.sqrt(rng.random()); a = rng.uniform(0, 2 * math.pi)
        if rng.random() < math.exp(-bias * (r / rmax) ** 2): return np.array([math.cos(a) * r, 0.0, math.sin(a) * r])
def patch(zone, seed, lod):
    rng = np.random.default_rng(seed); m = C.Mesh(MATS); keep = (1.0, 0.6, 0.35)[lod]
    def some(n): return max(1, int(round(n * keep)))
    if zone == "crest":                                                               # elkhorn thicket (dense), a few tables, small domes
        for _ in range(some(30)): elkhorn(m, pos_in(rng, R_PATCH), rng.uniform(1.6, 2.6), rng, lod)
        for _ in range(some(5)): c = pos_in(rng, R_PATCH); table(m, c, rng.uniform(0.5, 1.0), rng.uniform(0.15, 0.4), rng, lod)
        for _ in range(some(6)): c = pos_in(rng, R_PATCH); mound(m, c, rng.uniform(0.3, 0.7), rng.uniform(0.25, 0.5), rng, lod, part=("porites" if rng.random() < 0.6 else "brain"))
    elif zone == "slope":                                                             # tiered tables over massive corals (the canopy)
        for _ in range(some(16)):
            c = pos_in(rng, R_PATCH, 0.4); R = rng.uniform(0.6, 1.4); mound(m, c, R, R * rng.uniform(0.5, 0.9), rng, lod, part=("porites" if rng.random() < 0.7 else "brain"))
        for _ in range(some(40)):                                                     # tables 0.6-3 m across (max 300 cm, Coral Trait DB), plates 0.3-1.6 m up, in tiers
            c = pos_in(rng, R_PATCH, 0.5); R = min(1.5, rng.lognormal(math.log(0.65), 0.35))
            table(m, c, R, rng.uniform(0.15, 0.7) + (0.5 if rng.random() < 0.25 else 0.0), rng, lod, tiers=2 if rng.random() < 0.3 else 1)   # most plates 0.15-0.7 m up; a quarter stand higher (tiers)
    else:                                                                             # deep: massive mounds and plating corals close to the rock, no canopy
        for _ in range(some(22)):
            c = pos_in(rng, R_PATCH, 0.4); R = rng.uniform(0.4, 1.3); mound(m, c, R, R * rng.uniform(0.4, 0.8), rng, lod, part=("porites" if rng.random() < 0.6 else "brain"))
        for _ in range(some(18)):                                                     # plating: low shelves on the rock, tilted
            c = pos_in(rng, R_PATCH, 0.4); c[1] = rng.uniform(0.0, 0.25); plate(m, c, rng.uniform(0.3, 0.8), rng, lod, dish=rng.uniform(0.02, 0.1))
    return m

def write_meshbin(m, path, prefix):
    import struct
    n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    use = [p for p in m.tri if m.tri[p]]; out.append(struct.pack("<i", len(use)))
    for p in use:
        tx = MATS[p]; props = {"ColorMetalTexture": TEXDIR + "\\" + tx + "_cm.dds", "NormalGlossTexture": TEXDIR + "\\" + tx + "_ng.dds"}
        out += [s(prefix + "_" + p), s("MESH"), struct.pack("<i", len(props))] + [s(k) + s(v) for k, v in props.items()]
        out += [s(""), s(""), struct.pack("<i", len(m.tri[p])), np.array(m.tri[p], "<i4").tobytes()]
    open(path, "wb").write(b"".join(out)); return {"verts": n, "tris": sum(len(m.tri[p]) for p in use) // 3}

MODELS = {"HS_CoralCrest": "crest", "HS_CoralSlope": "slope", "HS_CoralDeep": "deep"}
if __name__ == "__main__":
    if not os.environ.get("NO_TEX"):
        for nm, fn in (("CoralTable2", table2_texture), ("CoralPorites", porites_texture)):
            cm, ng = fn()
            for k, img in (("cm", cm), ("ng", ng)):
                Image.fromarray((np.clip(img[..., :3], 0, 1) * 255).astype(np.uint8)).save(os.path.join(OUT, "%s_%s_preview.png" % (nm, k)))
                K.write_dds(os.path.join(OUT, "%s_%s.dds" % (nm, k)), img, k)
    info = {}
    for name, zone in MODELS.items():
        seed = sum(map(ord, name)) * 13
        for lod in range(3):
            nm = name + ("" if lod == 0 else "_LOD%d" % lod)
            info[nm] = write_meshbin(patch(zone, seed, lod), os.path.join(OUT, nm + ".bin"), name)
        print(name, info[name], info[name + "_LOD1"], info[name + "_LOD2"])
    json.dump(info, open(os.path.join(OUT, "coralcanopy_info.json"), "w"), indent=1)
