# make_benthos10.py - HopelessBiosphere deep-sea floor animals (v0.37.0) for the deep food web (Deep Western Mediterranean, Tecchio 2013), on
# soft bottom below 200 m: clump models of 1, 2, 4, 8 (HS_Benthos_<model>_<n>.bin + _LOD1), atlas Benthos10. (saved tool, 2026-11-02)
# Counts: Grinyo et al. 2020, Deep-Sea Research I 103369, "Evidences of human impact on megabenthic assemblages of bathyal sediments in the
# Alboran Sea": ROV (Max-Rover, lasers), 6 dives, 500-860 m, muddy bottom, 1904 sampling units of 0.7 x 2.9 m (3865 m2); Table 2 totals:
# Isidella elongata 118, Arachnanthus oligopodus 106, Thenea muricata 74, Hymenodiscus coronata 36, Leptometra phalangium 35, Mesothuria
# intestinalis 33, Kophobelemnon stelliferum 21, Cerianthus membranaceus 17, Funiculina quadrangularis 7 (447). Density = total / 3865 m2.
# (The paper's 5521 m of usable footage x 1 m would give 0.70 x these; the sampling units are the paper's own unit.) Not built: Thenea (a
# 2-5 cm sponge, too small to see far) and Leptometra (a crinoid that sits on Isidella). The paper's total megafauna density, 0.12/m2 over
# all units, agrees with Rex et al. 2006 (MEPS 317: 1-8), whose global regression gives 0.30/m2 at 700 m including demersal fish.
# Sizes:
#  Isidella elongata: mean colony height 36 cm (Bo et al. 2015a,b, cited by Carbonara et al. 2020, DSR I); candelabrum shape (Carbonara 2020).
#  Hymenodiscus coronata: 10-50 cm across, 79 % over 15 cm; ~half with 8 arms; 54 % arms flat, 29 % partly raised, 17 % raised (Toma et al.
#      2024, Diversity 16: 238, ROV, Strait of Sicily). 25 cm used (middle of the classes). 9-12 orange to reddish arms (same paper).
#  Mesothuria intestinalis: to 30 cm long, 6 cm thick (seawater.no, K. Telnes); 2/3 of the maximum used (GAME CHOICE, as Ophiura): 20 cm.
#  Funiculina quadrangularis: males 1.5-2.1 m, females > 50 cm (MarLIN species 1154); white axis, polyps often pink; square axis, upper third
#      curved, polyps in short oblique rows. 1.0 m used (GAME CHOICE between the classes).
#  Kophobelemnon stelliferum: to 70-75 cm long, mature at ~25 cm, mostly buried, only the polyp part shows (MarLIN habitat 1193;
#      seawater.no); polyps large, white or pale brown, set directly on the stalk. Shown part 15 cm (GAME CHOICE: no measured exposed height).
#  Cerianthus membranaceus: tube to 40 cm, crown to 40 cm across (Wikipedia); 2/3 used: 27 cm (GAME CHOICE).
#  Arachnanthus oligopodus: ~20 marginal tentacles (Stampar et al. 2018, ZooKeys 748, Table 2); no size found: crown 10 cm (GAME CHOICE).
# Photos looked at first (Wikimedia Commons, browser, 2026-11-02); colours are k-means clusters of photo pixels (GAME CHOICE: a pixel as albedo):
#  Isidella: Etnoyer et al. 2022 Fig. 4h "Isidella sp., 548 m" (live, ROV light): white-cream candelabrum, branches curving up, in one plane.
#      Colours (155,183,155) (227,243,227) (water-tinted; cream used: (225,228,210)); dark nodes GAME CHOICE (60,52,44).
#  Arachnanthus oligopodus.jpg (black background): ~20 long banded tentacles, white-lilac and brown bands: (219,211,231) (153,149,199)
#      (170,133,122) (105,79,77).
#  Cerianthus membranaceus 01.JPG: long thin violet-dark tentacles with pale edges: (31,44,68) (182,203,197).
#  Hymenodiscus coronata 01 Espen Rekdal.jpg (black background) and Toma 2024 / d16120753 Fig. 1a (ROV on mud): small disc, long thin spiny
#      arms: (137,95,69) (181,135,106) (216,176,150).
#  Mesothuria intestinalis - Buskerud 01.jpg: soft grey-pink cylinder with brown patches: (155,144,136) (93,61,43).
#  Funiculina quadrangularis sandbotten.png (MAREANO, live on mud): straight thin axis, orange-pink, rows of pale polyps: axis (209,156,135)
#      (171,123,99); polyps (232,198,175).
#  Kophobelemnon: no photo found on Commons (iNaturalist behind a bot check, not used); built from the text: pale stalk, large white polyps.
# usage: python3 make_benthos10.py <out dir> <texture folder in game paths, e.g. Textures\Benthos>
import sys, os, math, struct, json
import numpy as np
from PIL import Image
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_benthos as B
import make_benthos2 as B2
K = B.K; C = B.C; S, CELL = B.S, B.CELL; OUT, TEXDIR = B.OUT, B.TEXDIR; norm = B.norm

KINDS = {   # H size (m, largest length), colours
  "bamboo_isidella":      dict(H=0.36, a=C(225,228,210), b=C(200,205,185), node=C(60,52,44), pol=C(240,238,225)),
  "anemone_arachnanthus": dict(H=0.10, n=20, tube=C(105,79,77), bands=[C(219,211,231), C(153,149,199), C(170,133,122), C(105,79,77)]),
  "seastar_hymenodiscus": dict(H=0.25, a=C(137,95,69), b=C(181,135,106), c=C(216,176,150)),
  "seacucumber_mesothuria": dict(H=0.20, a=C(155,144,136), b=C(93,61,43)),
  "seapen_kophobelemnon": dict(H=0.15, a=C(200,190,170), pol=C(238,232,220)),
  "anemone_cerianthus":   dict(H=0.27, n=48, tube=C(72,60,50), bands=[C(31,44,68), C(182,203,197)]),
  "seapen_funiculina":    dict(H=1.00, a=C(209,156,135), b=C(171,123,99), pol=C(232,198,175)),
}
ORDER = list(KINDS)

def textures(rng):
    col = np.zeros((S, S, 3), np.float32); hh = np.zeros((S, S), np.float32); gl = np.full((S, S), 0.3, np.float32)
    def box(i): r = B.cell(i); return slice(int(r[1] * S), int(r[3] * S)), slice(int(r[0] * S), int(r[2] * S))
    v = np.linspace(0, 1, CELL)[:, None] * np.ones((1, CELL)); u = np.ones((CELL, 1)) * np.linspace(0, 1, CELL)[None, :]
    for k, name in enumerate(ORDER):
        p = KINDS[name]; ys, xs = box(2 * k); ys2, xs2 = box(2 * k + 1)
        n1 = K._noise((CELL, CELL), 16, rng, 3); n2 = K._noise((CELL, CELL), 4, rng, 2); t = np.clip(0.5 + 0.6 * n1, 0, 1)[..., None]
        if name == "bamboo_isidella":    # internodes (white, fine lengthwise grooves) with dark nodes: 8 along a branch piece
            c = p["a"] * (1 - t) + p["b"] * t; node = (np.abs(((v * 3) % 1) - 0.5) > 0.46)[..., None]
            col[ys, xs] = np.where(node, p["node"], c * (0.92 + 0.08 * np.sin(u * 40 * math.pi))[..., None]); hh[ys, xs] = node[..., 0] * 0.4; gl[ys, xs] = 0.25
            col[ys2, xs2] = p["pol"] * (0.9 + 0.1 * np.clip(n2, -1, 1))[..., None]; gl[ys2, xs2] = 0.2
        elif name.startswith("anemone"):  # tube (mud-coated, rough) / tentacle: bands along its length
            col[ys, xs] = p["tube"] * (0.75 + 0.35 * t); hh[ys, xs] = 0.3 * np.clip(n2, -1, 1); gl[ys, xs] = 0.1
            bands = p["bands"]; nb = len(bands); idx = ((v * (6 if nb > 2 else 1) * nb).astype(int)) % nb
            if nb == 2: c = bands[0] * (1 - u)[..., None] + bands[1] * u[..., None]; c = np.where((np.abs(u - 0.5) > 0.35)[..., None], bands[1], bands[0] * (1 - 0.3 * v[..., None]) + bands[1] * 0.3 * v[..., None])
            else: c = np.stack(bands)[idx]
            col[ys2, xs2] = c; gl[ys2, xs2] = 0.45
        elif name == "seastar_hymenodiscus":   # body: mottled; arm cell: base -> tip, pale spine rings
            c = p["a"] * (1 - t) + p["b"] * t; col[ys, xs] = c; hh[ys, xs] = 0.2 * np.clip(n2, -1, 1); gl[ys, xs] = 0.3
            ring = (((v * 24) % 1) < 0.2)[..., None]; c2 = p["b"] * (1 - v[..., None]) + p["c"] * v[..., None]
            col[ys2, xs2] = np.where(ring, p["c"], c2); hh[ys2, xs2] = ring[..., 0] * 0.5; gl[ys2, xs2] = 0.35
        elif name == "seacucumber_mesothuria":  # grey-pink with brown patches (photo), soft matt skin
            patch = np.clip((K._noise((CELL, CELL), 10, rng, 2) - 0.35) * 3, 0, 1)[..., None]
            col[ys, xs] = p["a"] * (0.9 + 0.15 * t) * (1 - patch) + p["b"] * patch; hh[ys, xs] = 0.15 * np.clip(n2, -1, 1); gl[ys, xs] = 0.5
            col[ys2, xs2] = p["a"]; gl[ys2, xs2] = 0.5
        else:                              # sea pens: axis / polyps
            c = (p["a"] * (1 - t) + p.get("b", p["a"]) * t); col[ys, xs] = c; gl[ys, xs] = 0.35
            col[ys2, xs2] = p["pol"] * (1 - 0.15 * v[..., None]); gl[ys2, xs2] = 0.3
    gx = np.gradient(hh, axis=1) * 4; gy = np.gradient(hh, axis=0) * 4
    nn = np.dstack([-gx, gy, np.ones_like(hh)]); nn /= np.linalg.norm(nn, axis=2, keepdims=True)
    return np.dstack([col, np.zeros((S, S), np.float32)]), np.dstack([nn * 0.5 + 0.5, gl])

def R2(k): return B.cell(2 * k), B.cell(2 * k + 1)
def rot(c, yaw):
    cy, sy = math.cos(yaw), math.sin(yaw); return lambda q: c + np.array([q[0] * cy - q[2] * sy, q[1], q[0] * sy + q[2] * cy])

def isidella(m, c, yaw, sc, rng, lod):
    """Candelabrum: a short stem, then forks in one plane (GAME CHOICE from Fig. 4h); each branch bends upright."""
    k = ORDER.index("bamboo_isidella"); RB, RP = R2(k); H = KINDS["bamboo_isidella"]["H"] * sc; W = rot(c, yaw); sides = 5 if lod == 0 else 3
    def seg(p0, d, L, r, lev):
        n = 5 if lod == 0 else 3; pts = []; rad = []; q = np.array(p0, float); dd = norm(np.array(d, float))
        for i in range(n):
            pts.append(W(q)); rad.append(r * (1 - 0.35 * i / (n - 1)))
            if i < n - 1: dd = norm(dd + np.array([0, 0.5, 0]) * (1.0 / n)); q = q + dd * L / (n - 1)
        B2.tube(m, pts, rad, [1.0] * n, RB, sides)
        if lev == 0 or (lod == 1 and lev < 2):
            return
        a = rng.uniform(0.6, 0.95)
        for s in (-1, 1):
            side_ = norm(np.cross(dd, [0, 0, 1.0])) if abs(dd[2]) < 0.9 else np.array([1.0, 0, 0]); nd = norm(dd * math.cos(a) + side_ * s * math.sin(a) + np.array([0, 0, rng.normal(0, 0.08)]))
            seg(q, nd, L * rng.uniform(0.62, 0.8), r * 0.8, lev - 1)
    seg(np.zeros(3), [rng.normal(0, 0.1), 1, 0], H * 0.16, H * 0.014, 4)

def anemone(m, name, c, yaw, sc, rng, lod):
    """Tube anemone: a mud-coated tube rim at the floor, a whorl of long thin tentacles curving out and down (photos)."""
    k = ORDER.index(name); RT, RS = R2(k); p = KINDS[name]; D = p["H"] * sc; W = rot(c, yaw); rt = D * 0.06
    rim = [W(np.array([0, y, 0])) for y in (-0.01, D * 0.05)]; B2.tube(m, rim, [rt, rt * 0.95], [1, 1], RT, 8 if lod == 0 else 5, closed=False)
    n = p["n"] if lod == 0 else max(8, p["n"] // 3); L = D * 0.5
    for i in range(n):
        a = 2 * math.pi * (i + rng.uniform(-0.2, 0.2)) / n; out = np.array([math.cos(a), 0, math.sin(a)]); up = rng.uniform(0.5, 1.1)
        pts = []; m_ = 6 if lod == 0 else 3
        for j in range(m_):
            t = j / (m_ - 1); q = out * (rt * 0.8 + L * t) + np.array([0, D * 0.05 + L * (up * t - 0.9 * t * t), 0]); q[1] = max(q[1], 0.004); pts.append(W(q))
        B2.tube(m, pts, [rt * 0.18 * (1 - 0.7 * j / (m_ - 1)) for j in range(m_)], [1.0] * m_, RS, 3)
    if lod == 0:                                                              # short inner whorl
        for i in range(max(6, n // 2)):
            a = 2 * math.pi * i / max(6, n // 2); out = np.array([math.cos(a), 0, math.sin(a)])
            B2.cone(m, W(np.array([0, D * 0.05, 0]) + out * rt * 0.4), norm(out * 0.4 + np.array([0, 1, 0])), D * 0.09, rt * 0.12, RS)

def brisingid(m, c, yaw, sc, rng, lod):
    """Small disc, 8 long thin arms (Toma 2024: about half of them 8); arm pose flat 54 %, tips raised 29 %, raised 17 % (same paper)."""
    k = ORDER.index("seastar_hymenodiscus"); RB, RA = R2(k); D = KINDS["seastar_hymenodiscus"]["H"] * sc; W = rot(c, yaw); rd = D * 0.07
    disc = [W(np.array([0, y, 0])) for y in (0.0, rd * 0.6, rd * 0.75)]; B2.tube(m, disc, [rd, rd * 0.9, rd * 0.3], [1, 1, 1], RB, 10 if lod == 0 else 6)
    u = rng.random(); pose = 0 if u < 0.54 else (1 if u < 0.83 else 2); na = 8
    for i in range(na):
        a = 2 * math.pi * i / na + rng.normal(0, 0.06); out = np.array([math.cos(a), 0, math.sin(a)]); L = D / 2 * rng.uniform(0.8, 1.05)
        n = 8 if lod == 0 else 4; pts = []
        for j in range(n):
            t = j / (n - 1); r = rd + (L - rd) * t
            lift = 0.0 if pose == 0 else (0.25 * max(0, t - 0.6) / 0.4 * L if pose == 1 else 0.85 * t * L)
            q = out * (r * (1 - 0.5 * (pose == 2) * t)) + np.array([0, rd * 0.4 * (1 - t) + 0.004 + lift, 0]); pts.append(W(q))
        B2.tube(m, pts, [D * 0.008 * (1 - 0.8 * j / (n - 1)) + 0.0006 for j in range(n)], [0.8] * n, RA, 5 if lod == 0 else 3)

def mesothuria(m, c, yaw, sc, rng, lod):
    k = ORDER.index("seacucumber_mesothuria"); RB, _ = R2(k); L = KINDS["seacucumber_mesothuria"]["H"] * sc; Wd = L * 0.2; W = rot(c, yaw)
    n = 12 if lod == 0 else 6; bend = rng.normal(0, 0.15) * L; pts, rad, ry = [], [], []
    for i in range(n):
        t = i / (n - 1); prof = max(0.15, math.sin(math.pi * (0.04 + 0.92 * t)) ** 0.4); r = Wd / 2 * prof
        pts.append(W(np.array([(t - 0.5) * L, r * 0.8, bend * 4 * t * (1 - t)]))); rad.append(r); ry.append(0.8)
    B2.tube(m, pts, rad, ry, RB, 10 if lod == 0 else 6)

def seapen(m, name, c, yaw, sc, rng, lod):
    k = ORDER.index(name); RA, RP = R2(k); H = KINDS[name]["H"] * sc; W = rot(c, yaw); fun = name == "seapen_funiculina"
    n = 14 if lod == 0 else 6; lean = np.array([rng.normal(0, 0.05), 0, rng.normal(0, 0.05)]); pts = []; d = norm(np.array([0, 1.0, 0]) + lean); q = np.array([0, -0.02, 0])
    for i in range(n):
        t = i / (n - 1); pts.append(q.copy())
        if fun and t > 0.66: d = norm(d + np.array([0.05, -0.01, 0]))             # upper third curved (MarLIN)
        q = q + d * (H + 0.02) / (n - 1)
    r0 = H * (0.006 if fun else 0.06)
    B2.tube(m, [W(p_) for p_ in pts], [r0 * (1 - 0.6 * i / (n - 1)) if fun else r0 * (0.6 + 0.6 * math.sin(math.pi * min(1, i / (n - 1) * 0.9 + 0.1))) for i in range(n)], [1.0] * n, RA, 4 if fun else (8 if lod == 0 else 5))
    if lod == 1 and fun: return
    np_ = (60 if fun else 18) if lod == 0 else (0 if fun else 6)
    for j in range(np_):
        t = (0.25 if fun else 0.35) + (0.73 if fun else 0.6) * j / max(1, np_ - 1); i = t * (n - 1); i0 = int(i); f = i - i0; i1 = min(n - 1, i0 + 1)
        base = pts[i0] * (1 - f) + pts[i1] * f; ax = norm(pts[i1] - pts[i0]); a = j * (2.4 if not fun else math.pi * 0.5) + rng.normal(0, 0.2)
        side = norm(np.cross(ax, [math.cos(a), 0, math.sin(a)]) + np.array([math.cos(a), 0, math.sin(a)]))
        r = r0 * (1 - 0.6 * t) if fun else r0 * 0.9
        L = H * (0.025 if fun else 0.07); B2.cone(m, W(base + side * r), norm(side + ax * (0.6 if fun else 0.5)), L, L * (0.25 if fun else 0.8), RP)

def build(name, m, q, yaw, sc, rng, lod):
    if name == "bamboo_isidella": isidella(m, q, yaw, sc, rng, lod)
    elif name.startswith("anemone"): anemone(m, name, q, yaw, sc, rng, lod)
    elif name == "seastar_hymenodiscus": brisingid(m, q, yaw, sc, rng, lod)
    elif name == "seacucumber_mesothuria": mesothuria(m, q, yaw, sc, rng, lod)
    else: seapen(m, name, q, yaw, sc, rng, lod)

def clump(name, n, seed, lod):
    """n animals spread on the floor, none overlapping. Size spread: Isidella 0.6-1.4 x the mean (GAME CHOICE: no SD found), the rest +-15 %."""
    rng = np.random.default_rng(seed); m = B.M(); size = KINDS[name]["H"] * (0.5 if name.startswith("seapen") else 1.0); placed = []
    spread = size * 0.9 * math.sqrt(n)
    for a in range(n):
        for _ in range(60):
            q = np.zeros(3) if a == 0 else np.array([rng.normal(0, spread / 2), 0, rng.normal(0, spread / 2)])
            sc = float(rng.uniform(0.6, 1.4)) if name == "bamboo_isidella" else float(rng.uniform(0.85, 1.15))
            if all(np.linalg.norm(q - p_) > size * 0.8 * (sc + s_) / 2 for p_, s_ in placed): break
        placed.append((q, sc)); build(name, m, q, rng.uniform(0, 2 * math.pi), sc, rng, lod)
    return m

if __name__ == "__main__":
    cm, ng = textures(np.random.default_rng(41))
    for nm, img in (("cm", cm), ("ng", ng)):
        Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "Benthos10_%s_preview.png" % nm))
        K.write_dds(os.path.join(OUT, "Benthos10_%s.dds" % nm), img, nm)
    info = {}
    for k, name in enumerate(ORDER):
        for n in (1, 2, 4, 8):
            for lod in (0, 1):
                nm = "HS_Benthos_%s_%d%s" % (name, n, "" if lod == 0 else "_LOD1")
                m = clump(name, n, 4100 + 100 * k + n, lod); B.orient(m); f = lambda a: np.array(a, "<f4").tobytes(); nv = len(m.P)
                out = [struct.pack("<i", nv), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((nv, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (nv, 1)).tobytes()]
                s = lambda x: struct.pack("<i", len(x.encode())) + x.encode()
                props = {"ColorMetalTexture": TEXDIR + "\\Benthos10_cm.dds", "NormalGlossTexture": TEXDIR + "\\Benthos10_ng.dds"}
                out.append(struct.pack("<i", 1)); out += [s(nm + "_M"), s("MESH"), struct.pack("<i", len(props))] + [s(a) + s(b) for a, b in props.items()]
                out += [s(""), s(""), struct.pack("<i", len(m.I)), np.array(m.I, "<i4").tobytes()]
                open(os.path.join(OUT, nm + ".bin"), "wb").write(b"".join(out)); info[nm] = {"verts": nv, "tris": len(m.I) // 3}
        print(name, {n: (info["HS_Benthos_%s_%d" % (name, n)]["tris"], info["HS_Benthos_%s_%d_LOD1" % (name, n)]["tris"]) for n in (1, 2, 4, 8)})
    json.dump(info, open(os.path.join(OUT, "benthos10_info.json"), "w"), indent=1)
