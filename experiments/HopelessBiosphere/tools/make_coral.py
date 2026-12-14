# make_coral.py - HopelessBiosphere coral reef models: grooved brain coral domes, staghorn coral thickets, table coral on a reef mound.
# Photos looked at first (Wikimedia Commons, browser, 2026-10-31): "Acropora cervicornis (Staghorn Coral - Haiti).jpg", "Healthy Staghorn.jpg",
# "Diploria labyrinthiformis 304595069.jpg" (dome on white sand), "Pseudodiploria strigosa, Bonaire.jpg", "Acropora hyacinthus, NPS.jpg"
# (tables on a reef mound), "Flower Garden Banks National Marine Sanctuary coral" (reef scene).
# What they show:
#  - staghorn: golden-tan antler branches a few cm thick, forking and splaying at wide angles, rough with protruding cup-shaped corallites,
#    pale (almost white) growing tips;
#  - brain coral: hemispherical domes, tan-yellow, covered in meandering ridges and valleys;
#  - table coral: flat horizontal plates on a short stalk, upper face a fine texture of branchlet tips, pinkish-brown/tan, paler growing
#    margin, dark shaded underside; tables stand on a mound of reef rock with encrusting colours.
# Published values:
#  - Diploria labyrinthiformis: colonies 1-2 m across; valleys 5-10 mm wide; tans, yellows and greys; to ~50 m (Animal Diversity Web).
#  - Acropora cervicornis: cylindrical branches from a few cm to over 2 m long; 0-30 m (NOAA Fisheries species page, archived).
#  - Acropora hyacinthus: plate- or table-shaped colonies; 1-25 m deep (Wikipedia, Acropora hyacinthus).
#  - Reef-building corals: mostly in the light zone to ~30 m; grow best at 23-29 C (NOAA Ocean Service, coral tutorial).
# Branch thickness (~2-3 cm) and table size (0.7-1.5 m across) are read from the photos (diver and fish for scale): no published value found.
# usage: python3 make_coral.py <out dir> <texture folder in game paths>
import sys, os, math, struct, json, random
import numpy as np
from PIL import Image, ImageFilter
OUT = sys.argv[1]; TEXDIR = sys.argv[2]; os.makedirs(OUT, exist_ok=True)
sys.argv = [sys.argv[0], os.path.join(OUT, "_unused"), TEXDIR]; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K
def norm(v): l = np.linalg.norm(v); return v / l if l > 1e-12 else v
def nmap(h, k):
    gx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * k; gy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * k
    n = np.dstack([-gx, gy, np.ones_like(h)]); return n / np.linalg.norm(n, axis=2, keepdims=True)
def pnoise(N, scale, rng, oct_=3):
    out = np.zeros((N, N), np.float32); amp = 1.0; f = np.fft.fftfreq(N)[:, None] ** 2 + np.fft.fftfreq(N)[None, :] ** 2
    for o in range(oct_):
        sc = max(1.0, scale / 2 ** o); a = np.real(np.fft.ifft2(np.fft.fft2(rng.standard_normal((N, N))) * np.exp(-f * (math.pi * sc) ** 2 / 2)))
        out += amp * a / (a.std() + 1e-9); amp *= 0.5
    return out / out.std()
# ------------------------------------------------------------------ textures
def brain_texture(N=2048):
    """Reaction-diffusion (Gray-Scott, labyrinth parameters) at N/2, upsampled 2x: ridge-and-valley period ~16 px = ~16 mm at 1 mm/px
    (valleys 5-10 mm, published). Tile 2.048 m. Ridges tan-yellow, valleys darker olive-brown, a fine groove along each ridge crest."""
    n = N // 2; rng = np.random.default_rng(7)
    U = np.ones((n, n), np.float32); V = np.zeros((n, n), np.float32)
    for _ in range(500):                                                            # seeds everywhere (growth fronts meet: the meanders fill the tile)
        x, y = rng.integers(0, n, 2); U[(np.arange(y - 4, y + 4) % n)[:, None], np.arange(x - 4, x + 4) % n] = 0.5; V[(np.arange(y - 4, y + 4) % n)[:, None], np.arange(x - 4, x + 4) % n] = 0.25
    V += 0.02 * rng.random((n, n)).astype(np.float32)
    Du, Dv, F, k = 0.16, 0.08, 0.0545, 0.062
    def lap(a): return np.roll(a, 1, 0) + np.roll(a, -1, 0) + np.roll(a, 1, 1) + np.roll(a, -1, 1) - 4 * a
    cache = os.path.join(OUT, "brain_rd_%d.npy" % n)
    if os.path.exists(cache): V = np.load(cache)
    else:
        for i in range(9000):
            uvv = U * V * V; U += Du * lap(U) - uvv + F * (1 - U); V += Dv * lap(V) + uvv - (F + k) * V
        np.save(cache, V)
    from scipy.ndimage import zoom; v = zoom(V, N // n, order=3, mode='grid-wrap'); v = (v - v.min()) / (v.max() - v.min() + 1e-9)
    from scipy.ndimage import gaussian_filter; h = gaussian_filter(v.astype(np.float32), 1.5, mode='wrap')
    ridge = np.clip((h - 0.35) / 0.3, 0, 1); crest = np.exp(-((h - h.max() * 0.97) / 0.05) ** 2)
    m = pnoise(N, 200, rng, 3)
    col = np.array([0.50, 0.38, 0.14]) * (1 - ridge[..., None]) + np.array([0.80, 0.64, 0.26]) * ridge[..., None]   # bright yellow-tan (photos)
    col = col * (0.9 + 0.08 * m)[..., None] * (1 - 0.25 * crest[..., None])
    H = ridge * 4.0 - crest * 0.8                                                   # mm
    return np.dstack([np.clip(col, 0, 1), np.zeros((N, N))]), np.dstack([nmap(H, 0.5) * 0.5 + 0.5, np.full((N, N), 0.35)])
def staghorn_texture(N=1024):
    """Branch surface, u = around (one turn), v = along (v=0 the tip end): golden-tan, studded with tubular corallites (photos); the top
    15 % pale (the growing tip)."""
    rng = np.random.default_rng(8); H = np.zeros((N, N), np.float32); col = np.zeros((N, N, 3), np.float32)
    base = np.array([0.80, 0.60, 0.24])                                               # golden (photos)
    for _ in range(2600):                                                            # corallites: small raised cups, ~3-4 mm
        x, y = rng.uniform(0, N), rng.uniform(0, N); r = rng.uniform(5, 9)
        ix = np.arange(int(x - r), int(x + r) + 1); iy = np.arange(int(y - r), int(y + r) + 1); X, Y = np.meshgrid(ix - x, iy - y); d = np.hypot(X, Y) / r
        cup = np.clip(1 - d, 0, 1) ** 0.6 - 0.8 * np.clip(1 - d / 0.45, 0, 1)        # a raised ring with a pit
        sub = np.ix_(iy % N, ix % N); H[sub] = np.maximum(H[sub], cup)
    m = pnoise(N, 8, rng, 2)
    tipz = np.clip((0.15 - np.linspace(0, 1, N)[:, None]) / 0.12, 0, 1) * np.ones((1, N))
    col[:] = base * (0.85 + 0.25 * H)[..., None] * (0.93 + 0.07 * m)[..., None]
    col = col * (1 - tipz[..., None]) + np.array([0.86, 0.82, 0.70]) * tipz[..., None]
    return np.dstack([np.clip(col, 0, 1), np.zeros((N, N))]), np.dstack([nmap(H * 3, 1) * 0.5 + 0.5, np.full((N, N), 0.30)])
def table_texture(N=1024):
    """Plate: top face (u,v within the disc) a dense field of branchlet tips, pinkish-brown with a paler growing margin; the underside
    uses the same map darkened by the model's own lower vertex (it faces down into shadow)."""
    rng = np.random.default_rng(9); H = np.zeros((N, N), np.float32)
    g = 9.0; ys, xs = np.mgrid[0:N, 0:N].astype(np.float32)
    jx = pnoise(N, 4, rng, 1) * 2; jy = pnoise(N, 4, rng, 1) * 2
    cx = ((xs + jx) % g) - g / 2; cy = ((ys + jy + (np.floor((xs + jx) / g) % 2) * g / 2) % g) - g / 2
    H = np.clip(1 - np.hypot(cx, cy) / (g * 0.45), 0, 1) ** 0.7                     # branchlet tips ~5 mm apart at ~0.6 mm/px
    r = np.hypot(xs - N / 2, ys - N / 2) / (N / 2); margin = np.clip((r - 0.86) / 0.1, 0, 1)
    m = pnoise(N, 120, rng, 3)
    col = np.array([0.56, 0.40, 0.36]) * (0.8 + 0.3 * H)[..., None] * (0.92 + 0.08 * m)[..., None]
    col = col * (1 - margin[..., None]) + np.array([0.78, 0.70, 0.62]) * margin[..., None]
    return np.dstack([np.clip(col, 0, 1), np.zeros((N, N))]), np.dstack([nmap(H * 2, 1) * 0.5 + 0.5, np.full((N, N), 0.25)])
def rock_texture(N=1024):
    """Reef framework rock (the table photo's mound): brown-tan carbonate with turf-algae olive, small bright encrusting patches (orange,
    pink, purple sponges and coralline) and dark holes; v = latitude (0 top, 1 bottom: darker, sand-dusted at the base)."""
    rng = np.random.default_rng(10); a = pnoise(N, 120, rng, 4); b = pnoise(N, 25, rng, 3); c = pnoise(N, 4, rng, 2)
    col = np.array([0.50, 0.38, 0.26]) * (0.85 + 0.12 * a)[..., None]
    turf = np.clip((b - 0.2) * 1.5, 0, 1)[..., None] * 0.5; col = col * (1 - turf) + np.array([0.36, 0.34, 0.18]) * turf
    for clr, th in (((0.80, 0.42, 0.18), 1.6), ((0.70, 0.40, 0.48), 1.7), ((0.42, 0.26, 0.42), 1.8), ((0.78, 0.66, 0.40), 1.5)):
        q = pnoise(N, 10, rng, 2); patch = np.clip((q - th - 0.5) * 3, 0, 1)[..., None] * 0.7; col = col * (1 - patch) + np.array(clr) * 0.85 * patch
    holes = np.clip((-c - 1.6) * 3, 0, 1)[..., None]; col = col * (1 - 0.7 * holes)
    ys = np.linspace(0, 1, N)[:, None] * np.ones((1, N)); low = np.clip((ys - 0.55) / 0.3, 0, 1)[..., None]
    col = col * (1 - 0.3 * low) + np.array([0.70, 0.66, 0.56]) * 0.25 * low
    H = 0.5 * a + 0.3 * b + 0.3 * c - 1.5 * holes[..., 0]
    return np.dstack([np.clip(col, 0, 1), np.zeros((N, N))]), np.dstack([nmap(H, 1.5) * 0.5 + 0.5, np.full((N, N), 0.2)])
# ------------------------------------------------------------------ geometry
class Mesh:
    def __init__(s, parts): s.P, s.N, s.T, s.UV = [], [], [], []; s.tri = {p: [] for p in parts}
    def v(s, p, n, t, uv): s.P.append(list(map(float, p))); s.N.append(list(map(float, n))); s.T.append(list(map(float, t)) + [1.0]); s.UV.append(list(map(float, uv))); return len(s.P) - 1
    def t(s, part, a, b, c): s.tri[part] += [a, c, b]                                # wound against the normal (the game's convention)
def dome(m, c, R, hgt, rng, tile=2.048):
    """Brain coral: a hemispherical dome (sides bulging a little, as the photos), azimuthal-equidistant UV (arc length from the pole) so the
    labyrinth keeps its size over the whole dome; the arc stays inside one texture tile."""
    nu, nv = 56, 22; idx = {}; ph0 = rng.uniform(0, 6.28); u0, v0 = rng.uniform(0.25, 0.3), rng.uniform(0.25, 0.3)
    for j in range(nv + 1):
        th = (math.pi / 2) * j / nv * 1.06                                           # just past the equator: the dome's undercut edge
        for i in range(nu + 1):
            ph = 2 * math.pi * i / nu
            d = np.array([math.sin(th) * math.cos(ph), math.cos(th), math.sin(th) * math.sin(ph)])
            wob = 1 + 0.04 * math.sin(3 * ph + ph0) + 0.03 * math.sin(5 * ph + 2 * ph0)
            p = c + np.array([d[0] * R * wob, d[1] * hgt - 0.05 * R, d[2] * R * wob])
            arc = th * (R + hgt) / 2; uv = (0.5 + math.cos(ph + ph0) * arc / tile, 0.5 + math.sin(ph + ph0) * arc / tile)
            n = norm(np.array([d[0] / R, d[1] / hgt, d[2] / R])); tg = np.array([-math.sin(ph), 0, math.cos(ph)])
            idx[(i, j)] = m.v(p, n, tg, uv)
    for j in range(nv):
        for i in range(nu):
            a, b, cc, d = idx[(i, j)], idx[(i + 1, j)], idx[(i + 1, j + 1)], idx[(i, j + 1)]; m.t("brain", a, cc, b); m.t("brain", a, d, cc)
def tube(m, part, pts, radii, vstart, vscale, sides=6):
    """A branch along pts with radius per point; u around, v along (v grows from the tip end)."""
    rings = []; L = 0.0
    for k, p in enumerate(pts):
        d = norm((pts[min(k + 1, len(pts) - 1)] - pts[max(k - 1, 0)]))
        a = norm(np.cross(d, [0, 1, 0]) if abs(d[1]) < 0.95 else np.cross(d, [1, 0, 0])); b = np.cross(d, a)
        if k > 0: L += np.linalg.norm(pts[k] - pts[k - 1])
        ring = []
        for s_ in range(sides + 1):
            ang = 2 * math.pi * s_ / sides; n = a * math.cos(ang) + b * math.sin(ang)
            ring.append(m.v(p + n * radii[k], n, d, (s_ / sides, vstart + L * vscale)))
        rings.append(ring)
    for k in range(len(rings) - 1):
        for s_ in range(sides):
            a, b, c, d = rings[k][s_], rings[k][s_ + 1], rings[k + 1][s_ + 1], rings[k + 1][s_]; m.t(part, a, c, b); m.t(part, a, d, c)
    tip = pts[-1] + norm(pts[-1] - pts[-2]) * radii[-1]; ti = m.v(tip, norm(pts[-1] - pts[-2]), [1, 0, 0], (0.5, vstart + (L + radii[-1]) * vscale))
    for s_ in range(sides): m.t(part, rings[-1][s_], ti, rings[-1][s_ + 1])
def staghorn(m, c, rng, size):
    """Antler branches: trunks splay out and up from the base, fork every 10-25 cm at 30-60 deg, radius ~1.2 cm tapering to ~0.8 cm."""
    def grow(p, d, length, r, depth):
        n = max(2, int(length / 0.05)); pts = [p]; dd = d.copy()
        for k in range(n):
            dd = norm(dd + rng.normal(0, 0.10, 3) + np.array([0, 0.05, 0])); pts.append(pts[-1] + dd * length / n)
        rr = [r * (1 - 0.2 * k / n) for k in range(len(pts))]
        # v: 0 at the branch's own tip end (pale tip in the texture): v = (length - along) / 0.6 m
        tube(m, "stag", pts[::-1], rr[::-1], 0.0, 1.0 / 0.6)
        if depth > 0 and length > 0.06:
            for f in range(2 if rng.random() < 0.8 else 3):
                ax = norm(np.cross(dd, rng.normal(0, 1, 3))); ang = math.radians(rng.uniform(30, 60))
                nd = norm(dd * math.cos(ang) + ax * math.sin(ang) + np.array([0, 0.15, 0]))
                grow(pts[-1] - dd * 0.01, nd, length * rng.uniform(0.65, 0.9), r * 0.88, depth - 1)
    for t_ in range(int(rng.integers(4, 7))):
        az = rng.uniform(0, 2 * math.pi); el = math.radians(rng.uniform(20, 55))
        d = np.array([math.cos(az) * math.cos(el), math.sin(el), math.sin(az) * math.cos(el)])
        grow(c + np.array([rng.normal(0, 0.05), -0.02, rng.normal(0, 0.05)]), d, size * rng.uniform(0.16, 0.24), 0.015, 3)   # ~3 cm thick at the base (photo)
def table(m, c, rng, R, stalk):
    """A short stalk and a horizontal plate (radius R, ~4 cm thick, irregular outline, slightly raised rim)."""
    tube(m, "table", [c, c + np.array([0, stalk * 0.5, 0]), c + np.array([0, stalk, 0])], [0.09, 0.07, 0.10], 0.9, 0.02, sides=10)
    na, nr = 48, 10; top = {}; bot = {}; ph0 = rng.uniform(0, 6.28); y0 = c[1] + stalk
    out = [1 + 0.10 * math.sin(2 * a + ph0) + 0.07 * math.sin(5 * a + 2 * ph0) + 0.04 * math.sin(9 * a + ph0) for a in np.linspace(0, 2 * math.pi, na + 1)]
    for i in range(na + 1):
        a = 2 * math.pi * i / na
        for j in range(nr + 1):
            t = j / nr; r = R * out[i] * t; x, z = c[0] + math.cos(a) * r, c[2] + math.sin(a) * r
            y = y0 + 0.04 * t ** 3                                                   # rim raised a little
            uv = (0.5 + math.cos(a) * t * out[i] * 0.48, 0.5 + math.sin(a) * t * out[i] * 0.48)
            top[(i, j)] = m.v((x, y + 0.02, z), (0, 1, 0), (1, 0, 0), uv); bot[(i, j)] = m.v((x, y - 0.02 + 0.03 * t, z), (0, -1, 0), (1, 0, 0), (uv[0] * 0.3, uv[1] * 0.3))
    for i in range(na):
        for j in range(nr):
            a, b, cc, d = top[(i, j)], top[(i + 1, j)], top[(i + 1, j + 1)], top[(i, j + 1)]; m.t("table", a, b, cc); m.t("table", a, cc, d)
            a, b, cc, d = bot[(i, j)], bot[(i + 1, j)], bot[(i + 1, j + 1)], bot[(i, j + 1)]; m.t("tableb", a, cc, b); m.t("tableb", a, d, cc)
        a, b, cc, d = top[(i, nr)], top[(i + 1, nr)], bot[(i + 1, nr)], bot[(i, nr)]                                 # the plate's edge
        p = np.array(m.P[a]) - c; e = norm(np.array([p[0], 0, p[2]]))
        ea, eb, ec, ed = [m.v(m.P[q], e, (0, 1, 0), (0.98, 0.5)) for q in (a, b, cc, d)]; m.t("table", ea, ec, eb); m.t("table", ea, ed, ec)
def write_meshbin(m, path, prefix, mats):
    n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    use = [p for p in m.tri if m.tri[p]]; out.append(struct.pack("<i", len(use)))
    for p in use:
        tx = mats[p]; props = {"ColorMetalTexture": TEXDIR + "\\" + tx + "_cm.dds", "NormalGlossTexture": TEXDIR + "\\" + tx + "_ng.dds"}
        out += [s(prefix + "_" + p), s("MESH"), struct.pack("<i", len(props))] + [s(k) + s(v) for k, v in props.items()]
        out += [s(""), s(""), struct.pack("<i", len(m.tri[p])), np.array(m.tri[p], "<i4").tobytes()]
    open(path, "wb").write(b"".join(out)); return {"verts": n, "tris": sum(len(m.tri[p]) for p in use) // 3}
MATS = {"brain": "CoralBrain", "stag": "CoralStaghorn", "table": "CoralTable", "tableb": "CoralTableUnder", "rock": "CoralRock"}
def model_brain(seed):
    rng = np.random.default_rng(seed); m = Mesh(MATS)
    R = rng.uniform(0.45, 0.65); dome(m, np.zeros(3), R, R * rng.uniform(0.6, 0.8), rng)               # 0.9-1.3 m across (published 1-2 m)
    for k in range(int(rng.integers(1, 3))):
        a = rng.uniform(0, 6.28); r = rng.uniform(0.15, 0.3); dome(m, np.array([math.cos(a) * (R + 0.6), 0, math.sin(a) * (R + 0.6)]), r, r * 0.7, rng)
    return m
def model_staghorn(seed):
    rng = np.random.default_rng(seed); m = Mesh(MATS)
    for k in range(int(rng.integers(2, 4))):                                       # a thicket of 2-3 colonies
        a = rng.uniform(0, 6.28); rr = rng.uniform(0, 0.5); staghorn(m, np.array([math.cos(a) * rr, 0, math.sin(a) * rr]), rng, rng.uniform(0.9, 1.3))   # colonies 0.6-1 m across (photo)
    return m
def model_table(seed):
    rng = np.random.default_rng(seed); m = Mesh(MATS)
    import importlib.util; spec = importlib.util.spec_from_file_location("reef", os.path.join(os.path.dirname(os.path.abspath(__file__)), "make_reef.py"))
    R_ = importlib.util.module_from_spec(spec); argv = sys.argv; sys.argv = [argv[0], os.path.join(OUT, "_unused"), TEXDIR]; spec.loader.exec_module(R_); sys.argv = argv
    rm = R_.M(); R_.rock(rm, np.array([0, 0, 0]), 0.9, 0.55, rng, sink=0.2)       # the reef mound (coralline-crusted reef rock, photo)
    off = len(m.P)
    for p, n_, t_, uv in zip(rm.P, rm.N, rm.T, rm.UV): m.v(p, n_, t_[:3], uv)
    for k in range(0, len(rm.R), 3): m.tri["rock"] += [rm.R[k] + off, rm.R[k + 1] + off, rm.R[k + 2] + off]
    top = 0.9 * 0.55 * 0.8
    for k in range(int(rng.integers(3, 5))):                                       # 3-4 tables, 0.7-1.5 m across, on the mound's shoulder, reaching out over its sides (photo)
        a = 2 * math.pi * k / 4 + rng.uniform(-0.4, 0.4); rr = rng.uniform(0.35, 0.65); y = top * max(0.15, 1 - (rr / 0.9) ** 2) - 0.05
        table(m, np.array([math.cos(a) * rr, y, math.sin(a) * rr]), rng, rng.uniform(0.35, 0.75), rng.uniform(0.12, 0.25))
    return m
if __name__ == "__main__":
    for nm, fn in (("CoralBrain", brain_texture), ("CoralStaghorn", staghorn_texture), ("CoralTable", table_texture), ("CoralRock", rock_texture)):
        if os.environ.get("GEOM_ONLY"): break
        cm, ng = fn(); print("texture", nm)
        for k, img in (("cm", cm), ("ng", ng)):
            Image.fromarray((np.clip(img[..., :3], 0, 1) * 255).astype(np.uint8)).save(os.path.join(OUT, "%s_%s_preview.png" % (nm, k)))
            K.write_dds(os.path.join(OUT, "%s_%s.dds" % (nm, k)), img.astype(np.float32), k)
        if nm == "CoralTable":
            K.write_dds(os.path.join(OUT, "CoralTableUnder_cm.dds"), np.dstack([np.clip(cm[..., :3] * 0.45, 0, 1), np.zeros(cm.shape[:2])]).astype(np.float32), "cm")
            K.write_dds(os.path.join(OUT, "CoralTableUnder_ng.dds"), ng.astype(np.float32), "ng")
    info = {}
    for name, mk in (("HS_CoralBrain", lambda: model_brain(81)), ("HS_CoralStaghorn", lambda: model_staghorn(82)), ("HS_CoralTable", lambda: model_table(83))):
        info[name] = write_meshbin(mk(), os.path.join(OUT, name + ".bin"), name, MATS); print(name, info[name])
    json.dump(info, open(os.path.join(OUT, "coral_info.json"), "w"), indent=1)
