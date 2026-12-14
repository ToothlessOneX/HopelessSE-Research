# make_benthos2.py - HopelessBiosphere bottom animals, second set (v0.24.0): sea cucumbers, crabs and shrimps, as clump models of 1, 2, 4, 8
# animals (HS_Benthos_<model>_<n>.bin + _LOD1), atlas Benthos2. Geometry helpers from make_benthos.py. (saved tool, 2026-11-02)
# Sizes and masses: research/benthos_inventory.json. Photos looked at first (Wikimedia Commons, browser, 2026-11-02); colours are k-means
# clusters (3-4, 160 px crops) of them (GAME CHOICE: a photo pixel as albedo):
#  Isostichopus fuscus  "Isostichopus fuscus & Eucidaris galapagensis.jpg", "Seegurke-Galapagos-Champion.jpg": flat oval body, width ~0.4 of
#                       length, rows of big conical warts on the back, brown with paler warts. Colours (82,69,65) (117,113,99) / (150,138,112).
#                       Length 21.3 cm (inventory).
#  Holothuria tubulosa  "Cohombro marron (Holothuria tubulosa).jpg", "Derived from Sjogurka stor ugglan": long round body (~5:1), dark
#                       brown with many small pale-tipped papillae. Colours (58,44,39) (116,93,80) / (167,141,124). Length 15.5 cm (inventory).
#  Cancer pagurus       "Arge edible crab.jpg", "Arthropods crab.jpg": oval carapace with a pie-crust edge, red-brown, big claws with black
#                       tips. Colours (109,72,61) (154,109,97) / tips (30,25,25) (photo: black). Carapace width 150 mm (inventory).
#  Paralithodes camtschaticus "Alaska King Crab.JPG": rounded triangular spiny carapace, long spiny legs, orange-red-brown. Colours (156,95,31)
#                       (217,140,60) / spines (243,198,134). Carapace 17 cm; leg span GAME CHOICE 5.5 x carapace (published max 1.8 m).
#  Crangon crangon      "Crangon crangon (dorsal).jpg", "Brown shrips, 2016 (01).jpg": flattened, sandy and speckled, broad tail fan, short
#                       antennal scales. Colours (96,70,35) (147,114,71) (195,162,115). Length 40 mm (inventory). Half sunk in sand (inventory).
#  Aristeus antennatus  "Gambadenia.JPG": red, long thin antennae. Colours (156,30,22) (219,76,64) (235,142,135). Total length GAME CHOICE
#                       4.2 x the 35.8 mm carapace (inventory gives carapace only).
# usage: python3 make_benthos2.py <out dir> <texture folder in game paths, e.g. Textures\Benthos>
import sys, os, math, struct, json
import numpy as np
from PIL import Image
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_benthos as B
K = B.K; C = B.C; norm = B.norm; S, CELL = B.S, B.CELL; OUT, TEXDIR = B.OUT, B.TEXDIR
CUKES = {   # L length (m), w width/L, h height/width, warts, wart size (fraction of width), colours
  "seacucumber_isostichopus": dict(L=0.213, w=0.40, h=0.55, warts=60, ws=0.10, body=[C(82,69,65), C(117,113,99)], wart=C(150,138,112)),
  "seacucumber_holothuria":   dict(L=0.155, w=0.20, h=0.85, warts=110, ws=0.16, body=[C(58,44,39), C(116,93,80)], wart=C(167,141,124)),
}
CRABS = {   # W carapace width (m), l length/W, h height/length, leg span/W, colours, claw tip, spines
  "crab_cancer":   dict(W=0.15, l=0.65, h=0.38, span=1.7, legr=0.07, body=[C(109,72,61), C(154,109,97)], tip=C(30,25,25), spines=0, claw=0.55),
  "crab_kingcrab": dict(W=0.17, l=0.95, h=0.45, span=5.5, legr=0.06, body=[C(156,95,31), C(217,140,60)], tip=C(243,198,134), spines=90, claw=0.45),
}
SHRIMPS = { # TL total length (m), w width/TL, flat, antenna length/TL, colours, sunk (fraction of height under the floor)
  "shrimp_crangon":  dict(TL=0.040, w=0.21, flat=0.55, ant=0.35, body=[C(96,70,35), C(147,114,71), C(195,162,115)], sunk=0.4),
  "shrimp_aristeus": dict(TL=0.150, w=0.12, flat=0.9, ant=2.0, body=[C(156,30,22), C(219,76,64), C(235,142,135)], sunk=0.0),
}
ORDER = list(CUKES) + list(CRABS) + list(SHRIMPS)

def textures(rng):
    col = np.zeros((S, S, 3), np.float32); hh = np.zeros((S, S), np.float32); gl = np.full((S, S), 0.3, np.float32)
    def box(i): r = B.cell(i); return slice(int(r[1] * S), int(r[3] * S)), slice(int(r[0] * S), int(r[2] * S))
    for k, name in enumerate(ORDER):
        ys, xs = box(2 * k); ys2, xs2 = box(2 * k + 1)
        n1 = K._noise((CELL, CELL), 16, rng, 3); n2 = K._noise((CELL, CELL), 3, rng, 2); t = np.clip(0.5 + 0.6 * n1, 0, 1)[..., None]
        if name in CUKES:
            p = CUKES[name]; c = p["body"][0] * (1 - t) + p["body"][1] * t; sp = np.clip((n2 - 0.9) * 3, 0, 1)
            col[ys, xs] = c * (1 - sp[..., None] * 0.4) + p["wart"] * sp[..., None] * 0.4; hh[ys, xs] = 0.12 * np.clip(K._noise((CELL, CELL), 8, rng, 2), -1, 1); gl[ys, xs] = 0.35
            v = np.linspace(0, 1, CELL)[:, None] * np.ones((1, CELL))                      # wart: base (0) -> tip (1), body colour to pale tip
            col[ys2, xs2] = (p["body"][1] + (p["wart"] - p["body"][1]) * v[..., None]); hh[ys2, xs2] = 0.2; gl[ys2, xs2] = 0.3
        elif name in CRABS:
            p = CRABS[name]; c = p["body"][0] * (1 - t) + p["body"][1] * t; gr = np.clip((n2 - 0.6) * 3, 0, 1)   # granules
            col[ys, xs] = c * (1 - 0.15 * gr[..., None]); hh[ys, xs] = gr * 0.5; gl[ys, xs] = 0.4
            v = np.linspace(0, 1, CELL)[:, None] * np.ones((1, CELL))                      # legs/claws: v base -> tip; last 20 % the tip colour
            c2 = p["body"][0] * 0.5 + p["body"][1] * 0.5 + 0 * v[..., None]
            col[ys2, xs2] = np.where((v > 0.8)[..., None], p["tip"], c2 * (0.9 + 0.2 * np.clip(n1, -1, 1))[..., None]); hh[ys2, xs2] = 0.3; gl[ys2, xs2] = 0.45
        else:
            p = SHRIMPS[name]; a, b, e = p["body"]; c = a * (1 - t) + b * t; sp = np.clip((n2 - 0.5) * 3, 0, 1)   # speckles (Crangon), pale rings
            col[ys, xs] = c * (1 - sp[..., None] * 0.5) + e * sp[..., None] * 0.5; hh[ys, xs] = 0.2 * sp; gl[ys, xs] = 0.6
            col[ys2, xs2] = b; gl[ys2, xs2] = 0.5
    gx = np.gradient(hh, axis=1) * 4; gy = np.gradient(hh, axis=0) * 4
    nn = np.dstack([-gx, gy, np.ones_like(hh)]); nn /= np.linalg.norm(nn, axis=2, keepdims=True)
    return np.dstack([col, np.zeros((S, S), np.float32)]), np.dstack([nn * 0.5 + 0.5, gl])

def tube(m, pts, radii, ry, cellr, sides, flatten=1.0, closed=True):
    """A tapered tube along points (n x 3) with radius per point; ry: vertical squash; u around, v along the cell."""
    n = len(pts); ids = []
    for i in range(n):
        ax = norm(pts[min(n - 1, i + 1)] - pts[max(0, i - 1)]); s1 = norm(np.cross(ax, [0, 1.0, 0])) if abs(ax[1]) < 0.95 else np.array([1.0, 0, 0]); s2 = np.cross(s1, ax)
        ring = []
        for q in range(sides + 1):
            a = 2 * math.pi * q / sides; d = s1 * math.cos(a) * radii[i] + s2 * math.sin(a) * radii[i] * ry[i]
            nn = norm(s1 * math.cos(a) / max(1e-6, radii[i]) + s2 * math.sin(a) / max(1e-6, radii[i] * ry[i]))
            ring.append(m.v(pts[i] + d, nn, ax, B.sub(cellr, q / sides, i / (n - 1))))
        ids.append(ring)
    for i in range(n - 1):
        for q in range(sides):
            a, b, c, d = ids[i][q], ids[i][q + 1], ids[i + 1][q + 1], ids[i + 1][q]; m.tri(a, c, b); m.tri(a, d, c)
    return ids

def cone(m, base, ax, L, r, cellr):
    s1 = norm(np.cross(ax, [0.31, 0.83, 0.47])); s2 = np.cross(ax, s1); tip = base + ax * L
    ring = [base + (s1 * math.cos(a) + s2 * math.sin(a)) * r for a in (0, 2.094, 4.189)]
    for q in range(3):
        p0, p1 = ring[q], ring[(q + 1) % 3]; fn = norm(np.cross(p1 - p0, tip - p0))
        if np.dot(fn, (p0 + p1) / 2 - base) < 0: fn = -fn
        a_ = m.v(p0, fn, ax, B.sub(cellr, 0.2, 0)); b_ = m.v(p1, fn, ax, B.sub(cellr, 0.8, 0)); t_ = m.v(tip, fn, ax, B.sub(cellr, 0.5, 1)); m.tri(a_, t_, b_)

def W_(c, yaw):
    cy, sy = math.cos(yaw), math.sin(yaw); return lambda p: c + np.array([p[0] * cy - p[2] * sy, p[1], p[0] * sy + p[2] * cy])

def cucumber(m, name, c, yaw, sc, rng, lod):
    p = CUKES[name]; k = ORDER.index(name); RB, RW = B.cell(2 * k), B.cell(2 * k + 1); L = p["L"] * sc; Wd = p["w"] * L; W = W_(c, yaw)
    n = 14 if lod == 0 else 7; bend = rng.normal(0, 0.12) * L; pts, rad, ry = [], [], []
    for i in range(n):
        t = i / (n - 1); x = (t - 0.5) * L; z = bend * (4 * t * (1 - t)) ; prof = max(0.08, math.sin(math.pi * (0.06 + 0.88 * t)) ** 0.6)
        r = Wd / 2 * prof; pts.append(W(np.array([x, r * p["h"], z]))); rad.append(r); ry.append(p["h"])
    tube(m, pts, rad, ry, RB, 10 if lod == 0 else 6)
    nw = p["warts"] if lod == 0 else p["warts"] // 3
    for w in range(nw):                                                   # warts in rows along the back (upper half)
        t = 0.1 + 0.8 * rng.random(); i = t * (n - 1); i0 = int(i); f = i - i0; i1 = min(n - 1, i0 + 1)
        ctr = pts[i0] * (1 - f) + pts[i1] * f; r = rad[i0] * (1 - f) + rad[i1] * f
        a = rng.uniform(0.15, 0.85) * math.pi; d = W(np.array([0, 0, 0])) ; ax_ = norm(pts[i1] - pts[i0]); s1 = norm(np.cross(ax_, [0, 1.0, 0])); s2 = np.cross(s1, ax_)
        nn = norm(s1 * math.cos(a) + s2 * math.sin(a) * 1.0); base = ctr + s1 * math.cos(a) * r * 0.95 + s2 * math.sin(a) * r * p["h"] * 0.95
        if base[1] - c[1] < r * p["h"] * 0.6: continue
        cone(m, base, norm(nn + np.array([0, 0.4, 0])), Wd * p["ws"] * rng.uniform(0.7, 1.3), Wd * p["ws"] * 0.45, RW)

def crab(m, name, c, yaw, sc, rng, lod):
    p = CRABS[name]; k = ORDER.index(name); RB, RL = B.cell(2 * k), B.cell(2 * k + 1); Wc = p["W"] * sc; Lc = Wc * p["l"]; H = Lc * p["h"]; W = W_(c, yaw)
    lift = Wc * 0.18                                                        # body held this far off the floor by the legs
    nu, nv = (16, 6) if lod == 0 else (10, 3); ids = {}
    for j in range(nv + 1):
        th = math.pi / 2 * j / nv
        for i in range(nu + 1):
            ph = 2 * math.pi * i / nu; ex = math.cos(ph); ez = math.sin(ph)
            crust = 1 + (0.04 * math.cos(ph * 9) if name == "crab_cancer" else 0)     # pie-crust edge (photos)
            if name == "crab_kingcrab": ez *= 1 - 0.25 * max(0, math.sin(ph))          # narrower toward the back (rounded triangle)
            x, z = ex * math.sin(th) * Wc / 2 * crust, ez * math.sin(th) * Lc / 2 * crust; y = lift + math.cos(th) * H
            nn = norm(np.array([ex * math.sin(th) / (Wc / 2), math.cos(th) / H, ez * math.sin(th) / (Lc / 2)]))
            ids[(i, j)] = m.v(W(np.array([x, y, z])), W(nn) - W(np.zeros(3)), np.array([1.0, 0, 0]), B.sub(RB, 0.5 + 0.5 * x / (Wc / 2), 0.5 + 0.5 * z / (Lc / 2)))
    for j in range(nv):
        for i in range(nu):
            a, b, cc, e = ids[(i, j)], ids[(i + 1, j)], ids[(i + 1, j + 1)], ids[(i, j + 1)]; m.tri(a, cc, b); m.tri(a, e, cc)
    cap = m.v(W(np.array([0, lift, 0])), W(np.array([0, -1.0, 0])) - W(np.zeros(3)), np.array([1.0, 0, 0]), B.sub(RB, 0.5, 0.5))
    for i in range(nu): m.tri(cap, ids[(i, nv)], ids[(i + 1, nv)])
    if p["spines"]:
        for s in range(p["spines"] if lod == 0 else p["spines"] // 4):
            th = rng.uniform(0.1, 1.2); ph = rng.uniform(0, 2 * math.pi); x, z = math.cos(ph) * math.sin(th) * Wc / 2, math.sin(ph) * math.sin(th) * Lc / 2
            base = np.array([x, lift + math.cos(th) * H, z]); cone(m, W(base), norm(W(norm(np.array([x / Wc, 0.8, z / Lc]))) - W(np.zeros(3))), Wc * 0.05, Wc * 0.012, RL)
    span = Wc * p["span"] / 2; sides = 6 if lod == 0 else 3
    for side in (-1, 1):
        for leg in range(4):                                                # walking legs: hip -> knee (up) -> foot on the floor
            a = math.radians(-50 + leg * 33) ; hip = np.array([side * Wc * 0.42, lift + H * 0.2, Lc * 0.35 * math.sin(a) - Lc * 0.05])
            out = np.array([side * math.cos(a), 0, math.sin(a) * 0.9]); reach = span * (0.8 + 0.1 * (leg in (1, 2)))
            knee = hip + out * reach * 0.45 + np.array([0, H * 0.5, 0]); foot = hip + out * reach + np.array([0, -hip[1] + 0.002, 0])
            pts = [hip, (hip + knee) / 2 + np.array([0, H * 0.2, 0]), knee, knee * 0.5 + foot * 0.5 + np.array([0, H * 0.25, 0]), foot]
            r0 = Wc * p["legr"]; tube(m, [W(q) for q in pts], [r0, r0 * 0.9, r0 * 0.8, r0 * 0.55, r0 * 0.15], [1] * 5, RL, sides)
        # claw (cheliped): forward, palm swollen, black fingers
        sh = np.array([side * Wc * 0.3, lift + H * 0.3, Lc * 0.45]); el = sh + np.array([side * Wc * 0.25, H * 0.2, Lc * 0.25])
        hand = el + np.array([-side * Wc * 0.05, -H * 0.3, Lc * 0.30 * p["claw"] / 0.5]); tip = hand + np.array([-side * Wc * 0.12, -H * 0.4, Lc * 0.25])
        rc = Wc * p["legr"] * 1.5; pr = Wc * 0.14 * p["claw"] / 0.55   # big claws (photos)
        tube(m, [W(sh), W(el), W(hand), W((hand + tip) / 2), W(tip)], [rc, rc, pr, pr * 0.7, pr * 0.15], [1, 1, 0.8, 0.8, 0.8], RL, sides)

def shrimp(m, name, c, yaw, sc, rng, lod):
    p = SHRIMPS[name]; k = ORDER.index(name); RB, RA = B.cell(2 * k), B.cell(2 * k + 1); L = p["TL"] * sc; Wd = p["w"] * L; W = W_(c, yaw)
    n = 10 if lod == 0 else 6; curl = 0.25 if name == "shrimp_aristeus" else 0.1; pts, rad, ry = [], [], []
    for i in range(n):                                                     # head (t=0) -> tail (t=1), slight downward curl of the tail
        t = i / (n - 1); x = (0.5 - t) * L; y = Wd * 0.5 * p["flat"] - curl * L * t * t * 0.4
        prof = (0.75 + 0.25 * math.sin(math.pi * min(1, t * 1.6))) * (1 - 0.65 * max(0, t - 0.55) / 0.45)
        y = max(y - p["sunk"] * Wd * p["flat"], Wd * prof * p["flat"] * (0.5 - p["sunk"]))
        pts.append(W(np.array([x, y, 0]))); rad.append(Wd / 2 * prof); ry.append(p["flat"])
    tube(m, pts, rad, ry, RB, 8 if lod == 0 else 5)
    tail = pts[-1]; d = norm(pts[-1] - pts[-2])                             # tail fan: a flat fan of 5 blades
    for q in range(5):
        a = (q - 2) * 0.35; dd = W(np.array([-math.cos(a), 0, math.sin(a)])) - W(np.zeros(3)); up = np.array([0, 1.0, 0])
        s = norm(np.cross(dd, up)); e = tail + dd * Wd * 1.2
        i0 = m.v(tail + s * Wd * 0.08, up, dd, B.sub(RB, 0.3, 0.9)); i1 = m.v(tail - s * Wd * 0.08, up, dd, B.sub(RB, 0.6, 0.9))
        i2 = m.v(e - s * Wd * 0.18, up, dd, B.sub(RB, 0.6, 1)); i3 = m.v(e + s * Wd * 0.18, up, dd, B.sub(RB, 0.3, 1)); m.tri(i0, i2, i1); m.tri(i0, i3, i2)
    head = pts[0]; fwd = W(np.array([1.0, 0, 0])) - W(np.zeros(3))
    if lod == 0:
        for side in (-1, 1):                                               # antennae: thin, swept back over the body (photos)
            sd = W(np.array([0, 0, side * 1.0])) - W(np.zeros(3)); A = L * p["ant"]; q0 = head + fwd * Wd * 0.3
            ap = [q0, q0 + fwd * A * 0.15 + sd * A * 0.08 + np.array([0, A * 0.05, 0]), q0 + fwd * A * 0.1 + sd * A * 0.3, q0 - fwd * A * 0.3 + sd * A * 0.55]
            tube(m, ap, [Wd * 0.03, Wd * 0.025, Wd * 0.02, Wd * 0.008], [1] * 4, RA, 3)
            for leg in range(5):                                           # walking legs
                t = 0.1 + leg * 0.08; b = W(np.array([(0.5 - t) * L, Wd * 0.2, side * Wd * 0.3])); f = b + sd * Wd * 0.45 + np.array([0, -b[1] + c[1] + 0.001, 0])
                tube(m, [b, (b + f) / 2 + sd * Wd * 0.1 + np.array([0, Wd * 0.2, 0]), f], [Wd * 0.04, Wd * 0.035, Wd * 0.02], [1] * 3, RA, 3)

def clump(name, n, seed, lod):
    rng = np.random.default_rng(seed); m = B.M()
    size = CUKES[name]["L"] if name in CUKES else CRABS[name]["W"] * (1 + CRABS[name]["span"]) / 2 if name in CRABS else SHRIMPS[name]["TL"]
    fn = cucumber if name in CUKES else crab if name in CRABS else shrimp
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
    props = {"ColorMetalTexture": TEXDIR + "\\Benthos2_cm.dds", "NormalGlossTexture": TEXDIR + "\\Benthos2_ng.dds"}
    out.append(struct.pack("<i", 1)); out += [s(prefix + "_M"), s("MESH"), struct.pack("<i", len(props))] + [s(k) + s(v) for k, v in props.items()]
    out += [s(""), s(""), struct.pack("<i", len(m.I)), np.array(m.I, "<i4").tobytes()]
    open(path, "wb").write(b"".join(out)); return {"verts": n, "tris": len(m.I) // 3}

if __name__ == "__main__":
    cm, ng = textures(np.random.default_rng(9))
    for nm, img in (("cm", cm), ("ng", ng)):
        Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "Benthos2_%s_preview.png" % nm))
        K.write_dds(os.path.join(OUT, "Benthos2_%s.dds" % nm), img, nm)
    info = {}
    for k, name in enumerate(ORDER):
        for n in (1, 2, 4, 8):
            for lod in (0, 1):
                nm = "HS_Benthos_%s_%d%s" % (name, n, "" if lod == 0 else "_LOD1")
                info[nm] = write_meshbin(clump(name, n, 500 + 100 * k + n, lod), os.path.join(OUT, nm + ".bin"), nm)
        print(name, {n: info["HS_Benthos_%s_%d" % (name, n)]["tris"] for n in (1, 2, 4, 8)})
    json.dump(info, open(os.path.join(OUT, "benthos2_info.json"), "w"), indent=1)
