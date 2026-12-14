# make_benthos.py - HopelessBiosphere bottom animals (v0.24.0): urchins and sea stars, each as clump models of 1, 2, 4 and 8 animals
# (HS_Benthos_<model>_<n>.bin -> .mwm with tools/fish_build_mwm.py's exporter), for Game/Benthos.cs. (saved tool, 2026-11-02)
# Owner 2026-11-01: "your list of things on the seafloor is still small"; rule: look at real photos first and build to match them.
# Sizes and masses: research/benthos_inventory.json (sources there). Shapes and colours: photos on Wikimedia Commons, looked at in the browser
# 2026-11-02; colours are k-means clusters (4-5 clusters, 160 px crops) of those photos (GAME CHOICE: a photo pixel used as albedo):
#  Paracentrotus lividus  "Paracentrotus lividus profil.JPG": dense straight spines all round, dark purple; spines 12.5 mm on a 47.6 mm test
#                         (72.5 mm with spines, Pais 2006 via the inventory); profile height/width with spines 0.68 (measured on the photo).
#                         Colours: (32,14,18) (53,21,32) (69,59,61).
#  Eucidaris galapagensis "Cidaroid urchin in Galapagos.jpg", "Eucidaris thouarsii Santiago.jpg": few (~40) thick blunt pencil spines about as
#                         long as the test is wide, grey-mauve, rough with growth; small dark test. Colours: spines (67,58,69) (130,123,137).
#  Lytechinus semituberculatus "Lytechinus semituberculatus 12770656.jpg": short olive-green spines with pale lines, radiating flat; test
#                         flattened (dry test photo, 20 mm bar). Colours: (87,70,35) (136,143,82) (180,193,142).
#  Echinometra mathaei    "Burrowing urchin (Echinometra mathaei)", "...(3 polymorphes)", dry tests "(48739934958)": medium spines, dark
#                         brown-purple with a pale ring at the base; test oval (dry test photo). Colours: (46,24,22) (64,50,39) (176,158,122).
#  Tripneustes depressus  "Tripneustes depressus sea of Cortez.jpg": big rounded test, dark purple, covered in short pale grey spines.
#                         Colours: (49,32,55) (132,123,135) (187,184,192).
#  Pentaceraster cumingi  "Estrella cojin (Pentaceraster cumingi), La Paz ... DD 37/46": thick cushion, five broad arms, a net of orange-red
#                         tubercle ridges along the arms and edges on mauve or blue-grey. Colours: (99,55,75) (50,70,90) / (226,155,28) (193,84,69).
#  Asterias rubens        "Aquarium de La Rochelle - Asteria rubens 001", "Asterias rubens (aquarium)": five tapering arms, small disc, orange-red
#                         to tan with pale spines. Colours: (173,60,37) (124,84,60) (227,116,100).
#  Acanthaster planci     "Acanthaster Mayotte.jpg", "20140808--IMG 4786": many arms (8-21 published, 15 here), wide disc, covered in long
#                         spines (40-50 mm published), dark red-brown spines on a grey-tan body. Colours: (46,24,22) (118,94,75) (176,158,122).
# Shape values with no source are marked GAME CHOICE where set. Test height/diameter of regular urchins 0.5-0.55: GAME CHOICE from the photos.
# usage: python3 make_benthos.py <out dir> <texture folder in game paths, e.g. Textures\Benthos>
import sys, os, math, struct, json
import numpy as np
from PIL import Image
OUT = sys.argv[1]; TEXDIR = sys.argv[2]; os.makedirs(OUT, exist_ok=True)
sys.argv = [sys.argv[0], os.path.join(OUT, "_unused"), TEXDIR]
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K
S = 1024; CELL = 256
C = lambda *c: np.array(c, np.float32) / 255
def norm(x): l = np.linalg.norm(x); return x / l if l > 1e-12 else x
def cell(i): return ((i % 4) * 0.25, (i // 4) * 0.25, (i % 4) * 0.25 + 0.25, (i // 4) * 0.25 + 0.25)
def sub(r, u, v): return (r[0] + (r[2] - r[0]) * (0.02 + 0.96 * u), r[1] + (r[3] - r[1]) * (0.02 + 0.96 * v))

URCHINS = {   # D test (m), hd height/diameter, oval (long/short), spines, L spine (m), r spine base (m), blunt (tip/base radius), sides, colours
  "urchin_paracentrotus": dict(D=0.0476, hd=0.5, oval=1.0, n=320, L=0.0125, r=0.0009, blunt=0.0, sides=3, test=[C(32,14,18), C(53,21,32)], sp=[C(32,14,18), C(53,21,32), C(69,59,61)], ring=None),
  "urchin_eucidaris":     dict(D=0.039, hd=0.55, oval=1.0, n=40, L=0.042, r=0.0022, blunt=0.75, sides=6, test=[C(46,24,22), C(67,58,69)], sp=[C(67,58,69), C(130,123,137), C(110,102,112)], ring=None),
  "urchin_lytechinus":    dict(D=0.039, hd=0.5, oval=1.0, n=300, L=0.0135, r=0.0007, blunt=0.0, sides=3, test=[C(87,70,35), C(136,143,82)], sp=[C(87,70,35), C(136,143,82), C(180,193,142)], ring=None),
  "urchin_echinometra":   dict(D=0.0466, hd=0.55, oval=1.15, n=240, L=0.022, r=0.0011, blunt=0.0, sides=3, test=[C(36,32,31), C(64,50,39)], sp=[C(64,50,39), C(46,24,22), C(78,60,50)], ring=C(176,158,122)),
  "urchin_tripneustes":   dict(D=0.097, hd=0.55, oval=1.0, n=800, L=0.011, r=0.0009, blunt=0.0, sides=3, test=[C(49,32,55), C(89,72,89)], sp=[C(132,123,135), C(160,154,163), C(187,184,192)], ring=None),
}
STARS = {     # arms, R arm tip radius (m), disc r/R, thickness (m), body colours, tubercle colours, pattern, spines
  "seastar_pentaceraster": dict(n=5, R=0.062, rr=0.42, th=0.032, body=[C(99,55,75), C(94,76,78)], tub=[C(226,155,28), C(193,84,69)], pat="net", spines=0),
  "seastar_asterias":      dict(n=5, R=0.060, rr=0.20, th=0.012, body=[C(173,60,37), C(124,84,60)], tub=[C(227,116,100), C(227,116,100)], pat="dots", spines=0),
  "seastar_cots":          dict(n=15, R=0.150, rr=0.58, th=0.035, body=[C(118,94,75), C(70,57,44)], tub=[C(118,94,75), C(46,24,22)], pat="dots", spines=420),
}
ORDER = list(URCHINS) + list(STARS)          # atlas cells: 2 per kind (body, spine)

def textures(rng):
    col = np.zeros((S, S, 3), np.float32); hh = np.zeros((S, S), np.float32); gl = np.full((S, S), 0.3, np.float32)
    def box(i): r = cell(i); return slice(int(r[1] * S), int(r[3] * S)), slice(int(r[0] * S), int(r[2] * S))
    for k, name in enumerate(ORDER):
        ys, xs = box(2 * k); n1 = K._noise((CELL, CELL), 18, rng, 3); n2 = K._noise((CELL, CELL), 4, rng, 2)
        if name in URCHINS:
            p = URCHINS[name]; t = np.clip(0.5 + 0.6 * n1, 0, 1)[..., None]
            c = p["test"][0] * (1 - t) + p["test"][1] * t; dots = (n2 > 0.75)                       # tubercles (paler bumps where spines sit)
            col[ys, xs] = c * (1 + 0.35 * dots[..., None]); hh[ys, xs] = dots * 0.8; gl[ys, xs] = 0.08   # matt test (photos: no shine)
            ys2, xs2 = box(2 * k + 1); v = np.linspace(0, 1, CELL)[:, None] * np.ones((1, CELL))       # spine: v base (0) -> tip (1)
            a, b, e = p["sp"]; c = np.where((v < 0.5)[..., None], a + (b - a) * (v / 0.5)[..., None], b + (e - b) * ((v - 0.5) / 0.5)[..., None])
            if p["ring"] is not None: m = ((v > 0.04) & (v < 0.16))[..., None]; c = np.where(m, p["ring"], c)   # Echinometra: pale ring at the base
            stripe = (np.sin(np.linspace(0, 1, CELL)[None, :] * math.pi * 6) > 0.6)[..., None] * (name == "urchin_lytechinus")
            c = c * (1 - 0.25 * stripe) + p["sp"][2] * 0.25 * stripe
            rough = K._noise((CELL, CELL), 3, rng, 2) if p["blunt"] > 0 else np.zeros((CELL, CELL))   # pencil spines: rough with growth
            col[ys2, xs2] = c * (0.9 + 0.15 * np.clip(rough, -1, 1))[..., None]; hh[ys2, xs2] = 0.3 + 0.3 * rough; gl[ys2, xs2] = 0.45 if p["blunt"] == 0 else 0.2
        else:
            p = STARS[name]; u = (np.arange(CELL) + 0.5) / CELL * 2 - 1; X, Z = np.meshgrid(u, u)          # planar map: u,v = x,z / R
            r = np.hypot(X, Z); th = np.arctan2(Z, X); arm = np.cos(p["n"] * th / 2) ** 2               # 1 on an arm's midline
            edge = star_edge(th, p) ; inner = np.clip((edge - r) / 0.12, 0, 1)
            t = np.clip(0.5 + 0.7 * n1, 0, 1)[..., None]; c = p["body"][0] * (1 - t) + p["body"][1] * t
            if p["pat"] == "net":   # ridges of tubercles: arm midline and along the arm edges, joined by cross ridges (photos)
                ridge = np.maximum(np.clip((arm - 0.93) * 14, 0, 1), np.clip(1 - np.abs(edge - r - 0.07) / 0.035, 0, 1))
                cross = np.clip(1 - np.abs(np.sin(r * 22)) / 0.3, 0, 1) * np.clip((arm - 0.5) * 3, 0, 1) * (r < edge - 0.1)
                gy_, gx_ = np.mgrid[0:CELL, 0:CELL]; knob = ((np.sin(gx_ * 0.9) * np.sin(gy_ * 0.9)) > 0.35).astype(np.float32)   # tubercles as separate knobs
                m = np.clip(np.maximum(ridge, cross) * knob + 0.35 * np.maximum(ridge, cross), 0, 1)
                tc = np.where((K._noise((CELL, CELL), 10, rng, 2) > 0)[..., None], p["tub"][0], p["tub"][1])
                c = c * (1 - m[..., None]) + tc * m[..., None]; h = m
            else:                   # small pale spines/tubercles over the surface
                d = np.clip((n2 - 0.6) * 4, 0, 1); c = c * (1 - 0.6 * d[..., None]) + p["tub"][0] * 0.6 * d[..., None]; h = d
            col[ys, xs] = c * (0.9 + 0.2 * inner)[..., None]; hh[ys, xs] = h * 0.8; gl[ys, xs] = 0.3
            ys2, xs2 = box(2 * k + 1); v = np.linspace(0, 1, CELL)[:, None] * np.ones((1, CELL))       # COTS spines: base -> tip
            a, b = p["tub"]; col[ys2, xs2] = a + (b - a) * v[..., None]; hh[ys2, xs2] = 0.3; gl[ys2, xs2] = 0.5
    gx = np.gradient(hh, axis=1) * 4; gy = np.gradient(hh, axis=0) * 4
    nn = np.dstack([-gx, gy, np.ones_like(hh)]); nn /= np.linalg.norm(nn, axis=2, keepdims=True)
    return np.dstack([col, np.zeros((S, S), np.float32)]), np.dstack([nn * 0.5 + 0.5, gl])

def star_edge(th, p):
    """Outline radius / R at angle th: disc rr, arms to 1 (tapering, rounded tips)."""
    a = np.abs(np.cos(p["n"] * th / 2)); return p["rr"] + (1 - p["rr"]) * a ** (2.2 if p["n"] <= 5 else 4.0)

class M:
    def __init__(s): s.P, s.N, s.T, s.UV, s.I = [], [], [], [], []
    def v(s, p, n, t, uv): s.P.append(list(p)); s.N.append(list(n)); s.T.append(list(t) + [1.0]); s.UV.append(list(uv)); return len(s.P) - 1
    def tri(s, a, b, c): s.I.extend([a, c, b])          # wound against the normal (the game's convention, as make_reef)

def frame(c, yaw, up=np.array([0, 1.0, 0])):
    side = np.array([math.cos(yaw), 0, math.sin(yaw)]); fwd = np.cross(side, up)
    return lambda p: c + side * p[0] + up * p[1] + fwd * p[2], lambda d: norm(side * d[0] + up * d[1] + fwd * d[2]), side

def urchin(m, name, c, yaw, scale, rng, lod):
    p = URCHINS[name]; k = ORDER.index(name); RT, RS = cell(2 * k), cell(2 * k + 1)
    r = p["D"] / 2 * scale; rx, rz = r, r / p["oval"]; hgt = p["hd"] * 2 * r; W, Dn, side = frame(c, yaw)
    nu, nv = (12, 6) if lod == 0 else (8, 3); ids = {}
    for j in range(nv + 1):                                                 # dome: equator at 35 % of the height (oral side flat on the floor)
        th = math.pi * 0.62 * j / nv
        for i in range(nu + 1):
            ph = 2 * math.pi * i / nu; d = np.array([math.sin(th) * math.cos(ph), math.cos(th), math.sin(th) * math.sin(ph)])
            q = np.array([d[0] * rx, hgt * 0.35 + d[1] * hgt * 0.65, d[2] * rz]); q[1] = max(q[1], 0.0)
            nn = norm(np.array([d[0] / rx, d[1] / (hgt * 0.65), d[2] / rz]))
            ids[(i, j)] = m.v(W(q), Dn(nn), side, sub(RT, i / nu, j / nv))
    for j in range(nv):
        for i in range(nu):
            a, b, cc, e = ids[(i, j)], ids[(i + 1, j)], ids[(i + 1, j + 1)], ids[(i, j + 1)]; m.tri(a, cc, b); m.tri(a, e, cc)
    n_sp = p["n"] if lod == 0 else max(12, p["n"] // 4); ga = math.pi * (3 - math.sqrt(5))
    for s in range(n_sp):                                                   # spines: golden spiral over the upper 80 % of the test
        y = 1 - (s + 0.5) / n_sp * 1.2; rr_ = math.sqrt(max(0, 1 - min(1, y * y))); ph = s * ga
        d = np.array([rr_ * math.cos(ph), y, rr_ * math.sin(ph)])
        base = np.array([d[0] * rx * 0.95, hgt * 0.35 + d[1] * hgt * 0.62, d[2] * rz * 0.95]); base[1] = max(base[1], 0.004)
        nn = norm(np.array([d[0] / rx, max(d[1], -0.2) / (hgt * 0.65), d[2] / rz]) + rng.normal(0, 0.1, 3))
        if p.get("lift") is not None:                                       # v0.28.0 slate pencil: spines radiate low (photos), not straight up
            hz = np.array([nn[0], 0, nn[2]]); hz = norm(hz) if np.linalg.norm(hz) > 0.05 else norm(np.array([math.cos(ph), 0, math.sin(ph)]))
            nn = norm(hz + np.array([0, p["lift"] * rng.uniform(0.3, 1.4), 0]))
        if base[1] < 0.01 and nn[1] < 0.15: nn = norm(nn + np.array([0, 0.25, 0]))   # lower spines brace on the floor, not into it
        L = p["L"] * scale * rng.uniform(0.8, 1.15) * (1 if lod == 0 else 1.1); br = p["r"] * scale * (1 if lod == 0 else 1.6)
        b0 = W(base); ax = Dn(nn); tip = b0 + ax * L
        s1 = norm(np.cross(ax, [0.31, 0.83, 0.47])); s2 = np.cross(ax, s1); sides = p["sides"] if lod == 0 else 3
        ring0 = [b0 + (s1 * math.cos(a) + s2 * math.sin(a)) * br for a in np.linspace(0, 2 * math.pi, sides, endpoint=False)]
        if p["blunt"] > 0:                                                  # pencil spine: a tapered cylinder with a flat end
            ring1 = [tip + (q - b0) * p["blunt"] for q in ring0]
            for q in range(sides):
                a0, a1, t0, t1 = ring0[q], ring0[(q + 1) % sides], ring1[q], ring1[(q + 1) % sides]; fn = norm((a0 + a1) / 2 - b0)
                i0 = m.v(a0, fn, ax, sub(RS, q / sides, 0)); i1 = m.v(a1, fn, ax, sub(RS, (q + 1) / sides, 0))
                i2 = m.v(t1, fn, ax, sub(RS, (q + 1) / sides, 1)); i3 = m.v(t0, fn, ax, sub(RS, q / sides, 1)); m.tri(i0, i2, i1); m.tri(i0, i3, i2)
            capc = m.v(tip, ax, s1, sub(RS, 0.5, 1)); cap = [m.v(t, ax, s1, sub(RS, 0.5, 0.97)) for t in ring1]
            for q in range(sides): m.tri(capc, cap[(q + 1) % sides], cap[q])
        else:
            for q in range(sides):
                p0, p1 = ring0[q], ring0[(q + 1) % sides]; fn = norm(np.cross(p1 - p0, tip - p0))
                if np.dot(fn, (p0 + p1) / 2 - b0) < 0: fn = -fn
                a_ = m.v(p0, fn, ax, sub(RS, 0.2, 0.0)); b_ = m.v(p1, fn, ax, sub(RS, 0.8, 0.0)); t_ = m.v(tip, fn, ax, sub(RS, 0.5, 1.0)); m.tri(a_, t_, b_)

def seastar(m, name, c, yaw, scale, rng, lod):
    p = STARS[name]; k = ORDER.index(name); RB, RS = cell(2 * k), cell(2 * k + 1); R = p["R"] * scale; W, Dn, side = frame(c, yaw)
    na = p["n"] * (14 if lod == 0 else 6); nr = 8 if lod == 0 else 4; ids = {}; curl = rng.normal(0, 0.25, p["n"])
    pts = {}
    for i in range(na + 1):
        th = 2 * math.pi * i / na; e = float(star_edge(np.array(th), p)); arm = int(round(th / (2 * math.pi / p["n"]))) % p["n"]
        for j in range(nr + 1):
            t = j / nr; rr_ = e * t * R
            bend = curl[arm] * (rr_ / R) ** 2 * R * 0.25                     # arms lie a little curved (photos)
            h = p["th"] * scale * (math.sqrt(max(0, 1 - t * t)) * (0.55 + 0.45 * (1 - rr_ / R)))
            x, z = math.cos(th) * rr_ - math.sin(th) * bend, math.sin(th) * rr_ + math.cos(th) * bend
            pts[(i, j)] = np.array([x, max(h, 0.0015), z])
    for i in range(na + 1):
        for j in range(nr + 1):
            q = pts[(i, j)]; a = pts[((i + 1) % na, j)] - pts[((i - 1) % na, j)]; b = pts[(i, min(nr, j + 1))] - pts[(i, max(0, j - 1))]
            nn = norm(np.cross(a, b)) if j > 0 else np.array([0, 1.0, 0])
            if nn[1] < 0: nn = -nn
            u, v = q[0] / (2 * R / scale * scale) + 0.5, q[2] / (2 * R) + 0.5
            ids[(i, j)] = m.v(W(q), Dn(nn), side, sub(RB, min(1, max(0, u)), min(1, max(0, v))))
    for i in range(na):
        for j in range(nr):
            a, b, cc, e = ids[(i, j)], ids[(i + 1, j)], ids[(i + 1, j + 1)], ids[(i, j + 1)]; m.tri(a, b, cc); m.tri(a, cc, e)
    if p["spines"]:                                                          # COTS: long spines over the upper surface (published 40-50 mm)
        ns = p["spines"] if lod == 0 else p["spines"] // 5
        for s in range(ns):
            i = int(rng.integers(0, na)); j = int(rng.integers(1, nr)); q = pts[(i, j)] + np.array([0, -0.002, 0])
            ax = norm(np.array([q[0] / R, 1.2, q[2] / R]) + rng.normal(0, 0.25, 3)); L = rng.uniform(0.03, 0.045) * scale; br = 0.0022 * scale
            b0 = W(q); a3 = Dn(ax); tip = b0 + a3 * L; s1 = norm(np.cross(a3, [0.31, 0.83, 0.47])); s2 = np.cross(a3, s1)
            ring = [b0 + (s1 * math.cos(a) + s2 * math.sin(a)) * br for a in (0, 2.094, 4.189)]
            for q3 in range(3):
                p0, p1 = ring[q3], ring[(q3 + 1) % 3]; fn = norm(np.cross(p1 - p0, tip - p0))
                if np.dot(fn, (p0 + p1) / 2 - b0) < 0: fn = -fn
                a_ = m.v(p0, fn, a3, sub(RS, 0.2, 0)); b_ = m.v(p1, fn, a3, sub(RS, 0.8, 0)); t_ = m.v(tip, fn, a3, sub(RS, 0.5, 1)); m.tri(a_, t_, b_)

def clump(name, n, seed, lod):
    """n animals: urchins in a tight group (they aggregate in crevices), sea stars spread wider. GAME CHOICE spacing from the photos."""
    rng = np.random.default_rng(seed); m = M(); is_u = name in URCHINS; size = (URCHINS[name]["D"] + 2 * URCHINS[name]["L"]) if is_u else 2 * STARS[name]["R"]
    placed = []; spread = size * (0.9 if is_u else 1.0) * math.sqrt(n)   # stays inside the 1 m square
    for a in range(n):
        for _ in range(60):
            q = np.zeros(3) if a == 0 else np.array([rng.normal(0, spread / 2), 0, rng.normal(0, spread / 2)])
            sc = rng.uniform(0.82, 1.15)                                    # size spread around the measured mean (GAME CHOICE +-15 %)
            if all(np.linalg.norm(q - p_) > (size * (0.75 if is_u else 0.9)) * (sc + s_) / 2 for p_, s_ in placed): break
        placed.append((q, sc)); yaw = rng.uniform(0, 2 * math.pi)
        (urchin if is_u else seastar)(m, name, q, yaw, sc, rng, lod)
    return m

def orient(m):
    """Every triangle stored so that its (p1-p0)x(p2-p0) points along its vertices' normal: the order the game draws as the front
    (measured on the in-game HS_UrchinRock.bin: 98 % of its triangles; a wrong order is culled and the animal is invisible from above)."""
    P = np.array(m.P, np.float64); N = np.array(m.N, np.float64); I = np.array(m.I, np.int64).reshape(-1, 3)
    c = np.cross(P[I[:, 1]] - P[I[:, 0]], P[I[:, 2]] - P[I[:, 0]]); bad = (c * N[I].mean(1)).sum(1) < 0
    I[bad] = I[bad][:, [0, 2, 1]]; m.I = I.reshape(-1).tolist(); return float(1 - bad.mean())
def write_meshbin(m, path, prefix):
    orient(m); n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    props = {"ColorMetalTexture": TEXDIR + "\\Benthos_cm.dds", "NormalGlossTexture": TEXDIR + "\\Benthos_ng.dds"}
    out.append(struct.pack("<i", 1)); out += [s(prefix + "_M"), s("MESH"), struct.pack("<i", len(props))] + [s(k) + s(v) for k, v in props.items()]
    out += [s(""), s(""), struct.pack("<i", len(m.I)), np.array(m.I, "<i4").tobytes()]
    open(path, "wb").write(b"".join(out)); return {"verts": n, "tris": len(m.I) // 3}

if __name__ == "__main__":
    cm, ng = textures(np.random.default_rng(5))
    for nm, img in (("cm", cm), ("ng", ng)):
        Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "Benthos_%s_preview.png" % nm))
        K.write_dds(os.path.join(OUT, "Benthos_%s.dds" % nm), img, nm)
    info = {}
    for k, name in enumerate(ORDER):
        for n in (1, 2, 4, 8):
            for lod in (0, 1):
                nm = "HS_Benthos_%s_%d%s" % (name, n, "" if lod == 0 else "_LOD1")
                info[nm] = write_meshbin(clump(name, n, 100 * k + n, lod), os.path.join(OUT, nm + ".bin"), nm)
        print(name, {n: info["HS_Benthos_%s_%d" % (name, n)]["tris"] for n in (1, 2, 4, 8)})
    json.dump(info, open(os.path.join(OUT, "benthos_info.json"), "w"), indent=1)
