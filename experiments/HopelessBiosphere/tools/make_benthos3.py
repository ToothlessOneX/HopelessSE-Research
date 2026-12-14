# make_benthos3.py - HopelessBiosphere bottom animals, third set (v0.25.0): long-spined urchin, lobsters, murex snail, fan mussel, as clump
# models of 1, 2, 4, 8 (HS_Benthos_<model>_<n>.bin + _LOD1), atlas Benthos3. Helpers from make_benthos.py / make_benthos2.py. (saved tool)
# Masses and sizes: research/benthos_inventory2.json (sources there). Photos looked at first (Wikimedia Commons, browser, 2026-11-02);
# colours are k-means clusters (4, 160 px crops) of them (GAME CHOICE: a photo pixel as albedo):
#  Diadema mexicanum   "Diadema mexicanum 0zz.jpg": black, very long thin spines (about 1.7 test diameters, GAME CHOICE from the photo).
#                      Colours (6,17,15) (34,49,48). Test 43.8 mm (Alvarado 2016 via inventory2).
#  Panulirus penicillatus "Panulirus penicillatus Re...", "...0z": olive-brown, pale spots, thick spiny antennae longer than the body.
#                      Colours (37,25,19) (84,66,55) (131,120,111). CL 75 mm; total length 3.0 CL (GAME CHOICE, no source for the ratio).
#  Palinurus elephas   "Europ Languste.jpg", "Capo Gallo Aragosta.jpg": red-brown to orange, spiny. Colours (116,71,29) (174,125,68) (235,204,127).
#                      CL 80 mm (a landing size, inventory2); total length 3.0 CL (GAME CHOICE).
#  Scyllarides latus   "Barenkrebs0135/0137.JPG" (stand-in for S. astori): flat, broad, plate-shaped antennae, brown-mauve. Colours (60,32,33)
#                      (131,89,77) (174,130,111). CL 110 mm; total length 2.5 CL (GAME CHOICE).
#  Hexaplex princeps   "Hexaplex princeps.jpg": heavy spindle shell with frilled spiny ridges (varices), cream with dark brown bands.
#                      Colours (92,66,50) (150,132,110) (193,194,192). Shell 86 mm (inventory2).
#  Pinna nobilis       "Fan mussel (Pinna nobilis...)": a tall fan standing in the sand, pointed end buried, shell overgrown, grey-green-brown.
#                      Colours (102,115,78) (155,160,121) (203,208,173). Height 46.8 cm, 27.5 cm out of the sand, width 18.6 cm (inventory2).
# usage: python3 make_benthos3.py <out dir> <texture folder in game paths, e.g. Textures\Benthos>
import sys, os, math, struct, json
import numpy as np
from PIL import Image
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_benthos as B
import make_benthos2 as B2
K = B.K; C = B.C; norm = B.norm; S, CELL = B.S, B.CELL; OUT, TEXDIR = B.OUT, B.TEXDIR
B.URCHINS["urchin_diadema"] = dict(D=0.0438, hd=0.5, oval=1.0, n=170, L=0.075, r=0.0010, blunt=0.0, sides=3, test=[C(6,17,15), C(34,49,48)], sp=[C(6,17,15), C(20,30,30), C(34,49,48)], ring=None)
LOBSTERS = {  # CL carapace length (m), total/CL, w width/CL, flat, antenna type and length/TL, colours
  "lobster_panulirus": dict(CL=0.075, tl=3.0, w=0.75, flat=0.85, ant="whip", al=1.1, body=[C(37,25,19), C(84,66,55), C(131,120,111)]),
  "lobster_palinurus": dict(CL=0.080, tl=3.0, w=0.75, flat=0.85, ant="whip", al=1.0, body=[C(116,71,29), C(174,125,68), C(235,204,127)]),
  "lobster_scyllarides": dict(CL=0.110, tl=2.5, w=1.05, flat=0.45, ant="plate", al=0.25, body=[C(60,32,33), C(131,89,77), C(174,130,111)]),
}
SHELLS = {
  "snail_hexaplex": dict(L=0.086, col=[C(92,66,50), C(150,132,110), C(150,132,110)])   # (193,194,192) was the photo background,
}
FANS = {
  "mussel_pinna": dict(H=0.468, out=0.275, W=0.186, col=[C(102,115,78), C(155,160,121), C(203,208,173)]),
}
# v0.26.0 Barents Sea animals (masses: Jorgensen 2017 IMR report via research/benthos_inventory2; no published size found: spans GAME CHOICE
# from the photos). Photos: "Gorgonocephalus arcticus 31351634.jpg" (live, orange, disc about 1/5 of the span, arms branching again and
# again into coiled tips; museum specimens "(YPM IZ 031097)" coiled into a ball); feather star photos are of the related Florometra
# serratissima ("Feather stars.jpg", "Sanc1619 - Flickr - NOAA") - no photo of Heliometra glacialis was found on Commons (GAME CHOICE stand-in):
# 10 feathered arms raised like an open hand, tan to cream. Colours: basket star (158,76,39) (219,125,81) (246,178,138);
# feather star (103,78,58) (154,125,99) (199,169,144).
STARLIKE = {
  "basketstar_gorgonocephalus": dict(span=0.35, disc=0.07, col=[C(158,76,39), C(219,125,81), C(246,178,138)]),
  "featherstar_heliometra": dict(span=0.30, disc=0.02, col=[C(103,78,58), C(154,125,99), C(199,169,144)]),
}
ORDER = ["urchin_diadema"] + list(LOBSTERS) + list(SHELLS) + list(FANS) + list(STARLIKE)
B.ORDER.append("urchin_diadema")   # cell lookup for urchin() goes through B.ORDER; its own cells are in this atlas (index 0, 1)

def textures(rng):
    col = np.zeros((S, S, 3), np.float32); hh = np.zeros((S, S), np.float32); gl = np.full((S, S), 0.3, np.float32)
    def box(i): r = B.cell(i); return slice(int(r[1] * S), int(r[3] * S)), slice(int(r[0] * S), int(r[2] * S))
    for k, name in enumerate(ORDER):
        ys, xs = box(2 * k); ys2, xs2 = box(2 * k + 1)
        n1 = K._noise((CELL, CELL), 16, rng, 3); n2 = K._noise((CELL, CELL), 3, rng, 2); t = np.clip(0.5 + 0.6 * n1, 0, 1)[..., None]
        v = np.linspace(0, 1, CELL)[:, None] * np.ones((1, CELL))
        if name == "urchin_diadema":
            p = B.URCHINS[name]; col[ys, xs] = p["test"][0] * (1 - t) + p["test"][1] * t; gl[ys, xs] = 0.1
            col[ys2, xs2] = p["sp"][0] + (p["sp"][2] - p["sp"][0]) * v[..., None] * 0.6; gl[ys2, xs2] = 0.5
        elif name in LOBSTERS:
            a, b, e = LOBSTERS[name]["body"]; c = a * (1 - t) + b * t
            spots = np.clip((n2 - 1.0) * 3, 0, 1); bands = (np.sin(v * math.pi * 14) > 0.85).astype(np.float32)   # pale spots; segment joints
            col[ys, xs] = c * (1 - spots[..., None] * 0.6) + e * spots[..., None] * 0.6; col[ys, xs] = col[ys, xs] * (1 - 0.3 * bands[..., None])
            hh[ys, xs] = 0.4 * spots + 0.5 * bands; gl[ys, xs] = 0.45
            col[ys2, xs2] = b * (0.9 + 0.2 * np.clip(n1, -1, 1))[..., None] * (1 - 0.2 * v[..., None]); gl[ys2, xs2] = 0.4
        elif name in SHELLS:
            a, b, e = SHELLS[name]["col"]; band = (np.sin(v * math.pi * 9 + n1 * 0.8) > 0.65)[..., None]   # dark spiral bands on cream (photo)
            col[ys, xs] = np.where(band, a, e * 0.9 + b * 0.1) * (0.9 + 0.2 * np.clip(n2, -1, 1))[..., None]; hh[ys, xs] = 0.3 * band[..., 0]; gl[ys, xs] = 0.35
            col[ys2, xs2] = e * 0.95; gl[ys2, xs2] = 0.5                                                       # frills and aperture: pale
        elif name in STARLIKE:
            a, b, e = STARLIKE[name]["col"]; ring = (np.sin(v * math.pi * 30) > 0.5).astype(np.float32)          # arm segments (ossicles)
            col[ys, xs] = (a * (1 - t) + b * t) * (1 - 0.2 * ring[..., None]); hh[ys, xs] = ring * 0.4; gl[ys, xs] = 0.35
            col[ys2, xs2] = b * (1 - v[..., None]) + e * v[..., None]; gl[ys2, xs2] = 0.35                       # pinnules / arm tips: paler
        else:
            a, b, e = FANS[name]["col"]; growth = (np.sin(v * math.pi * 40) > 0.6).astype(np.float32)          # growth lines, overgrown
            col[ys, xs] = (a * (1 - t) + b * t) * (1 - 0.15 * growth[..., None]); col[ys, xs] += (e - col[ys, xs]) * np.clip((n2 - 1.2), 0, 1)[..., None]
            hh[ys, xs] = growth * 0.4 + 0.2 * np.clip(n2, -1, 1); gl[ys, xs] = 0.2
            col[ys2, xs2] = e; gl[ys2, xs2] = 0.3
    gx = np.gradient(hh, axis=1) * 4; gy = np.gradient(hh, axis=0) * 4
    nn = np.dstack([-gx, gy, np.ones_like(hh)]); nn /= np.linalg.norm(nn, axis=2, keepdims=True)
    return np.dstack([col, np.zeros((S, S), np.float32)]), np.dstack([nn * 0.5 + 0.5, gl])

def lobster(m, name, c, yaw, sc, rng, lod):
    p = LOBSTERS[name]; k = ORDER.index(name); RB, RL = B.cell(2 * k), B.cell(2 * k + 1); W = B2.W_(c, yaw)
    CL = p["CL"] * sc; TL = CL * p["tl"]; Wd = CL * p["w"]; lift = Wd * 0.25; n = 12 if lod == 0 else 6; pts, rad, ry = [], [], []
    for i in range(n):                                                   # head (x = +TL/2) -> tail; carapace is the front CL/TL of the length
        t = i / (n - 1); x = (0.5 - t) * TL; carap = t < CL / TL
        prof = (0.55 + 0.45 * math.sin(math.pi * min(1, t / (CL / TL)))) if carap else max(0.25, 0.85 - 0.6 * (t - CL / TL) / (1 - CL / TL))
        pts.append(W(np.array([x, lift + Wd / 2 * prof * p["flat"], 0]))); rad.append(Wd / 2 * prof); ry.append(p["flat"])
    B2.tube(m, pts, rad, ry, RB, 10 if lod == 0 else 6)
    tail = pts[-1]
    for q in range(5):                                                   # tail fan
        a = (q - 2) * 0.4; dd = W(np.array([-math.cos(a), 0, math.sin(a)])) - W(np.zeros(3)); up = np.array([0, 1.0, 0]); s = norm(np.cross(dd, up)); e = tail + dd * Wd * 0.6
        i0 = m.v(tail + s * Wd * 0.08, up, dd, B.sub(RB, 0.3, 0.95)); i1 = m.v(tail - s * Wd * 0.08, up, dd, B.sub(RB, 0.6, 0.95))
        i2 = m.v(e - s * Wd * 0.15, up, dd, B.sub(RB, 0.6, 1)); i3 = m.v(e + s * Wd * 0.15, up, dd, B.sub(RB, 0.3, 1)); m.tri(i0, i2, i1); m.tri(i0, i3, i2)
    head = pts[0]; fwd = W(np.array([1.0, 0, 0])) - W(np.zeros(3)); sides = 5 if lod == 0 else 3
    for side in (-1, 1):
        sd = W(np.array([0, 0, side * 1.0])) - W(np.zeros(3))
        if p["ant"] == "whip":                                           # spiny lobster: thick spiny antennae, forward and out
            A = TL * p["al"]; q0 = head + sd * Wd * 0.2
            ap = [q0, q0 + fwd * A * 0.25 + sd * A * 0.08 + np.array([0, A * 0.06, 0]), q0 + fwd * A * 0.55 + sd * A * 0.22 + np.array([0, A * 0.05, 0]), q0 + fwd * A * 0.8 + sd * A * 0.45]
            B2.tube(m, ap, [Wd * 0.13, Wd * 0.09, Wd * 0.05, Wd * 0.01], [1] * 4, RL, sides)
        else:                                                            # slipper lobster: flat plate antennae in front of the head
            q0 = head + sd * Wd * 0.22; pl = [q0, q0 + fwd * TL * 0.1 + sd * Wd * 0.25]
            B2.tube(m, pl, [Wd * 0.22, Wd * 0.18], [0.25, 0.25], RL, sides)
        for leg in range(5 if lod == 0 else 3):                          # walking legs under the carapace
            t = 0.08 + leg * (CL / TL) * 0.18; b0 = W(np.array([(0.5 - t) * TL, lift, side * Wd * 0.35])); f = b0 + sd * Wd * 0.75 + fwd * (0.04 - leg * 0.02) * TL
            f = f + np.array([0, -(f[1] - c[1]) + 0.002, 0]); kn = (b0 + f) / 2 + sd * Wd * 0.15 + np.array([0, Wd * 0.35, 0])
            B2.tube(m, [b0, kn, f], [Wd * 0.06, Wd * 0.05, Wd * 0.02], [1] * 3, RL, 3)

def murex(m, name, c, yaw, sc, rng, lod):
    p = SHELLS[name]; k = ORDER.index(name); RB, RF = B.cell(2 * k), B.cell(2 * k + 1); W = B2.W_(c, yaw); L = p["L"] * sc
    n = 12 if lod == 0 else 6; pts, rad = [], []                         # spindle shell lying on its side: siphonal canal (front) -> spire tip (back)
    for i in range(n):
        t = i / (n - 1); x = (t - 0.4) * L                               # profile: canal 0-0.25 (thin), body whorl 0.25-0.6, spire tapering to the tip
        r = L * (0.05 + 0.10 * t / 0.25 if t < 0.25 else 0.15 + 0.13 * math.sin(math.pi * (t - 0.25) / 0.35 / 2) if t < 0.6 else 0.28 * (1 - (t - 0.6) / 0.4) ** 1.2)
        pts.append(W(np.array([x, L * 0.24, 0]))); rad.append(max(r, L * 0.02))
    B2.tube(m, pts, rad, [0.9] * n, RB, 10 if lod == 0 else 6)
    if lod == 0:                                                          # frilled spines on 6 ridges (varices), photo
        for ridge in range(6):
            a = 2 * math.pi * ridge / 6
            for i in range(2, n - 2, 1):
                ax = norm(pts[i + 1] - pts[i - 1]); s1 = norm(np.cross(ax, [0, 1.0, 0])); s2 = np.cross(s1, ax); d = s1 * math.cos(a) + s2 * math.sin(a) * 0.9
                if (pts[i] + d * rad[i])[1] < c[1] + 0.003: continue
                B2.cone(m, pts[i] + d * rad[i] * 0.9, norm(d + ax * 0.3), L * 0.12 * (rad[i] / (L * 0.26)), L * 0.025, RF)

def pinna(m, name, c, yaw, sc, rng, lod):
    p = FANS[name]; k = ORDER.index(name); RB = B.cell(2 * k); W = B2.W_(c, yaw); H = p["out"] * sc; Wd = p["W"] * sc; th = Wd * 0.18
    nu, nv = (12, 8) if lod == 0 else (6, 4); ids = {}; lean = rng.normal(0, 0.12)
    for side in (-1, 1):                                                 # two valves: a fan, narrow at the sand, rounded top edge
        for j in range(nv + 1):
            h = j / nv
            for i in range(nu + 1):
                u = i / nu - 0.5; half = Wd / 2 * (0.25 + 0.75 * h ** 0.6) * (1 if h < 0.85 else math.sqrt(max(0, 1 - ((h - 0.85) / 0.15) ** 2 * 0.6)))
                x = u * 2 * half; y = h * H - 0.03; z = side * th / 2 * math.cos(u * math.pi) * (0.3 + 0.7 * h); x += lean * y
                nn = norm(np.array([0, 0.05, side * 1.0]) + np.array([-u * 0.6, 0, 0]))
                ids[(side, i, j)] = m.v(W(np.array([x, y, z])), W(nn) - W(np.zeros(3)), np.array([1.0, 0, 0]), B.sub(RB, i / nu, h))
        for j in range(nv):
            for i in range(nu):
                a, b, cc, e = ids[(side, i, j)], ids[(side, i + 1, j)], ids[(side, i + 1, j + 1)], ids[(side, i, j + 1)]; m.tri(a, cc, b); m.tri(a, e, cc)

def basket(m, name, c, yaw, sc, rng, lod):
    """Disc and 5 arms that fork again and again (4 forks), tips coiled up and in (photo)."""
    p = STARLIKE[name]; k = ORDER.index(name); RB, RT = B.cell(2 * k), B.cell(2 * k + 1); W = B2.W_(c, yaw); R = p["span"] / 2 * sc; d = p["disc"] / 2 * sc
    B2.tube(m, [W(np.array([0, 0.004, 0])), W(np.array([0, d * 0.5, 0])), W(np.array([0, d * 0.65, 0]))], [d, d * 0.85, d * 0.2], [0.6] * 3, RB, 10 if lod == 0 else 6)
    forks = 5 if lod == 0 else 2; sides = 3
    def arm(p0, dirv, length, r, level):
        n = 4 if level < 2 else 3; pts = [p0]; dd = dirv.copy()
        for i in range(1, n + 1):
            curl = 0.0 if level < forks else 0.9                             # last branches coil up and back in
            dd = norm(dd + np.array([0, 0.02 + curl * 0.7, 0]) - curl * 0.5 * norm(np.array([pts[-1][0] - c[0], 0, pts[-1][2] - c[2]]) + 1e-9) + rng.normal(0, 0.08, 3))
            pts.append(pts[-1] + dd * length / n)
        B2.tube(m, pts, [r * (1 - 0.3 * i / n) for i in range(n + 1)], [1] * (n + 1), RT if level >= forks else RB, sides)
        if level < forks:
            sd = norm(np.cross(dd, [0, 1.0, 0]))
            for sgn in (-1, 1): arm(pts[-1], norm(dd + sd * sgn * 0.6 + np.array([0, -0.05, 0])), length * 0.68, r * 0.7, level + 1)
    for a in range(5):
        ang = 2 * math.pi * a / 5 + rng.normal(0, 0.1); dirv = W(np.array([math.cos(ang), 0.05, math.sin(ang)])) - W(np.zeros(3))
        arm(W(np.array([0, d * 0.35, 0])) + dirv * d * 0.8, dirv, R * 0.32, d * 0.25, 0)

def feather(m, name, c, yaw, sc, rng, lod):
    """Small cup and 10 arms raised like an open hand, each with side pinnules (photos of the related Florometra)."""
    p = STARLIKE[name]; k = ORDER.index(name); RB, RT = B.cell(2 * k), B.cell(2 * k + 1); W = B2.W_(c, yaw); R = p["span"] / 2 * sc; d = p["disc"] / 2 * sc
    B2.tube(m, [W(np.array([0, 0.005, 0])), W(np.array([0, d * 1.2, 0]))], [d * 0.6, d], [1, 1], RB, 8 if lod == 0 else 5)
    na = 10; npin = 22 if lod == 0 else 0
    for a in range(na):
        ang = 2 * math.pi * a / na + rng.normal(0, 0.08); out = W(np.array([math.cos(ang), 0, math.sin(ang)])) - W(np.zeros(3)); pts = [W(np.array([0, d * 1.1, 0])) + out * d * 0.8]
        for i in range(1, 7):
            t = i / 6; pts.append(W(np.array([0, d * 1.1, 0])) + out * (d + R * 0.85 * math.sin(t * 1.3)) + np.array([0, R * 0.55 * t * t, 0]))
        B2.tube(m, pts, [d * 0.25 * (1 - 0.6 * i / 6) for i in range(7)], [1] * 7, RB, 3)
        for q in range(npin):                                                 # pinnules: thin cones on both sides of the arm
            t = (q + 1) / (npin + 1); i = t * 6; i0 = int(i); f = i - i0; i1 = min(6, i0 + 1); q0 = pts[i0] * (1 - f) + pts[i1] * f
            ax = norm(pts[i1] - pts[i0]); sd = norm(np.cross(ax, [0, 1.0, 0]))
            for sgn in (-1, 1): B2.cone(m, q0, norm(sd * sgn + ax * 0.5), R * 0.14 * (1 - 0.4 * t), d * 0.14, RT)

def clump(name, n, seed, lod):
    rng = np.random.default_rng(seed); m = B.M()
    if name.startswith("urchin"):
        p = B.URCHINS[name]; size = p["D"] + 2 * p["L"]; fn = lambda m_, nm, q, yaw, sc, r, l: B.urchin(m_, nm, q, yaw, sc, r, l)
    elif name in LOBSTERS: size = LOBSTERS[name]["CL"] * LOBSTERS[name]["tl"]; fn = lobster
    elif name in SHELLS: size = SHELLS[name]["L"] * 1.3; fn = murex
    elif name in STARLIKE: size = STARLIKE[name]["span"]; fn = basket if name.startswith("basket") else feather
    else: size = FANS[name]["W"] * 1.5; fn = pinna
    placed = []; spread = size * 0.8 * math.sqrt(n)
    for a in range(n):
        for _ in range(60):
            q = np.zeros(3) if a == 0 else np.array([rng.normal(0, spread / 2), 0, rng.normal(0, spread / 2)]); sc = rng.uniform(0.85, 1.15)
            if all(np.linalg.norm(q - p_) > size * 0.8 * (sc + s_) / 2 for p_, s_ in placed): break
        placed.append((q, sc)); fn(m, name, q, rng.uniform(0, 2 * math.pi), sc, rng, lod)
    return m

def write_meshbin(m, path, prefix):
    B.orient(m); n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    props = {"ColorMetalTexture": TEXDIR + "\\Benthos3_cm.dds", "NormalGlossTexture": TEXDIR + "\\Benthos3_ng.dds"}
    out.append(struct.pack("<i", 1)); out += [s(prefix + "_M"), s("MESH"), struct.pack("<i", len(props))] + [s(k) + s(v) for k, v in props.items()]
    out += [s(""), s(""), struct.pack("<i", len(m.I)), np.array(m.I, "<i4").tobytes()]
    open(path, "wb").write(b"".join(out)); return {"verts": n, "tris": len(m.I) // 3}

if __name__ == "__main__":
    # urchin() takes its cells from B.ORDER: point the Diadema at this atlas' cells 0 and 1
    _cell = B.cell; B.cell = lambda i: _cell(i - 2 * (len(B.ORDER) - 1)) if i >= 2 * (len(B.ORDER) - 1) else _cell(i)
    cm, ng = textures(np.random.default_rng(13))
    for nm, img in (("cm", cm), ("ng", ng)):
        Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "Benthos3_%s_preview.png" % nm))
        K.write_dds(os.path.join(OUT, "Benthos3_%s.dds" % nm), img, nm)
    info = {}
    for k, name in enumerate(ORDER):
        for n in (1, 2, 4, 8):
            for lod in (0, 1):
                nm = "HS_Benthos_%s_%d%s" % (name, n, "" if lod == 0 else "_LOD1")
                info[nm] = write_meshbin(clump(name, n, 900 + 100 * k + n, lod), os.path.join(OUT, nm + ".bin"), nm)
        print(name, {n: info["HS_Benthos_%s_%d" % (name, n)]["tris"] for n in (1, 2, 4, 8)})
    json.dump(info, open(os.path.join(OUT, "benthos3_info.json"), "w"), indent=1)
