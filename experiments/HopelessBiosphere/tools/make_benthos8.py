# make_benthos8.py - HopelessBiosphere North Sea brittle star Ophiura albida (v0.32.0) for the open_cold food web, clump models of 1, 2, 4, 8
# (HS_Benthos_ophiura_albida_<n>.bin + _LOD1), atlas Benthos8. (saved tool, 2026-11-02)
# Count: Reiss & Kroencke 2004, ICES J. Mar. Sci. 61: 882-905, Table 2, 2 m beam trawl (4 mm liner), annual means per 500 m2 at 3 southern
# North Sea stations: German Bight 6192, Oyster Ground and Dogger Bank not among their 6 dominant species (<= 4 and <= 9 per 500 m2, taken as 0)
# -> mean of the 3 = 6192 / 1500 m2 = 4.13 /m2 (a trawl undercounts the smallest ones).
# Size: disc to 1.5 cm, arms to 6 cm (Wikipedia, Ophiura albida); 2/3 of the maximum used (disc 1.0 cm, arms 4.0 cm; GAME CHOICE: no mean
# size found). Photos looked at first (Wikimedia Commons, browser, 2026-11-02): "Ophiura albida - Heller Schlangenstern.jpg" (lab, white
# background: red-brown disc, pale plates at the arm bases, long thin arms with short spines), "Ophiura albida 243394423.jpg" and
# "...167539003.jpg" (live on sand: arms lying out flat, gently curved). Colours k-means (4 clusters, 160 px crop of the lab photo):
# (64,35,33) (111,71,65); pale plates (186,175,172).
# usage: python3 make_benthos8.py <out dir> <texture folder in game paths, e.g. Textures\Benthos>
import sys, os, math, struct, json
import numpy as np
from PIL import Image
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_benthos as B
import make_benthos2 as B2
K = B.K; C = B.C; norm = B.norm; S, CELL = B.S, B.CELL; OUT, TEXDIR = B.OUT, B.TEXDIR
P = dict(disc=0.010, arm=0.040, body=[C(64,35,33), C(111,71,65)], pale=C(186,175,172))
NAME = "ophiura_albida"

def textures(rng):
    col = np.zeros((S, S, 3), np.float32); hh = np.zeros((S, S), np.float32); gl = np.full((S, S), 0.3, np.float32)
    def box(i): r = B.cell(i); return slice(int(r[1] * S), int(r[3] * S)), slice(int(r[0] * S), int(r[2] * S))
    ys, xs = box(0); ys2, xs2 = box(1); u = (np.arange(CELL) + 0.5) / CELL * 2 - 1; X, Z = np.meshgrid(u, u); r = np.hypot(X, Z); th = np.arctan2(Z, X)
    n1 = K._noise((CELL, CELL), 10, rng, 3); t = np.clip(0.5 + 0.6 * n1, 0, 1)[..., None]; c = P["body"][0] * (1 - t) + P["body"][1] * t
    plates = (np.abs(np.sin(th * 2.5)) < 0.18) & (r > 0.6)                       # pale plates at the edge, at the arm bases (photo)
    scales = ((np.sin(X * 40) * np.sin(Z * 40)) > 0.5).astype(np.float32)          # small disc plates
    col[ys, xs] = np.where(plates[..., None], P["pale"], c * (0.9 + 0.2 * scales[..., None])); hh[ys, xs] = 0.3 * scales; gl[ys, xs] = 0.3
    v = np.linspace(0, 1, CELL)[:, None] * np.ones((1, CELL)); seg = (np.sin(v * math.pi * 40) > 0.3).astype(np.float32)   # arm segments
    ca = P["body"][1] * (1 - 0.35 * v[..., None]) + P["pale"] * 0.35 * v[..., None]
    col[ys2, xs2] = ca * (0.85 + 0.25 * seg[..., None]); hh[ys2, xs2] = 0.4 * seg; gl[ys2, xs2] = 0.3
    gx = np.gradient(hh, axis=1) * 4; gy = np.gradient(hh, axis=0) * 4
    nn = np.dstack([-gx, gy, np.ones_like(hh)]); nn /= np.linalg.norm(nn, axis=2, keepdims=True)
    return np.dstack([col, np.zeros((S, S), np.float32)]), np.dstack([nn * 0.5 + 0.5, gl])

def star(m, c, yaw, sc, rng, lod):
    RD, RA = B.cell(0), B.cell(1); W = B2.W_(c, yaw); rd = P["disc"] / 2 * sc; L = P["arm"] * sc; nu, nv = (12, 3) if lod == 0 else (6, 2); ids = {}
    for j in range(nv + 1):                                                        # disc: a low dome, 0.35 of its width high
        th = math.pi / 2 * j / nv
        for i in range(nu + 1):
            ph = 2 * math.pi * i / nu; rr = rd * math.sin(th) * (1 + 0.08 * math.cos(5 * ph)); y = rd * 0.7 * math.cos(th) + 0.0015
            ids[(i, j)] = m.v(W(np.array([math.cos(ph) * rr, y, math.sin(ph) * rr])), W(norm(np.array([math.cos(ph) * math.sin(th), math.cos(th) * 1.5, math.sin(ph) * math.sin(th)]))) - W(np.zeros(3)),
                              np.array([1.0, 0, 0]), B.sub(RD, 0.5 + 0.48 * math.cos(ph) * math.sin(th), 0.5 + 0.48 * math.sin(ph) * math.sin(th)))
    for j in range(nv):
        for i in range(nu):
            a, b, cc, e = ids[(i, j)], ids[(i + 1, j)], ids[(i + 1, j + 1)], ids[(i, j + 1)]; m.tri(a, cc, b); m.tri(a, e, cc)
    ns = 6 if lod == 0 else 3
    for k in range(5):                                                             # 5 thin arms lying on the sand, gently curved (photos)
        a0 = 2 * math.pi * k / 5 + rng.normal(0, 0.12); bend = rng.normal(0, 0.5); pts = []
        for s in range(ns + 1):
            t = s / ns; a = a0 + bend * t * t; d = rd * 0.85 + L * t
            pts.append(W(np.array([math.cos(a) * d, 0.0022 * (1 - t) + 0.0012, math.sin(a) * d])))
        rad = [rd * 0.28 * (1 - 0.75 * s / ns) + 0.0004 for s in range(ns + 1)]
        B2.tube(m, pts, rad, [0.7] * (ns + 1), RA, 4 if lod == 0 else 3)

def clump(n, seed, lod):
    """n brittle stars spread over the square (they lie apart, arms touching at most; GAME CHOICE spacing from the photos)."""
    rng = np.random.default_rng(seed); m = B.M(); size = P["disc"] + 2 * P["arm"]; placed = []; spread = size * 1.0 * math.sqrt(n)
    for a in range(n):
        for _ in range(60):
            q = np.zeros(3) if a == 0 else np.array([rng.normal(0, spread / 2), 0, rng.normal(0, spread / 2)]); sc = rng.uniform(0.8, 1.2)
            if all(np.linalg.norm(q - p_) > size * 0.6 * (sc + s_) / 2 for p_, s_ in placed): break
        placed.append((q, sc)); star(m, q, rng.uniform(0, 2 * math.pi), sc, rng, lod)
    return m

if __name__ == "__main__":
    cm, ng = textures(np.random.default_rng(31))
    for nm, img in (("cm", cm), ("ng", ng)):
        Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "Benthos8_%s_preview.png" % nm))
        K.write_dds(os.path.join(OUT, "Benthos8_%s.dds" % nm), img, nm)
    info = {}
    for n in (1, 2, 4, 8):
        for lod in (0, 1):
            nm = "HS_Benthos_%s_%d%s" % (NAME, n, "" if lod == 0 else "_LOD1"); m = clump(n, 2500 + n, lod); B.orient(m); f = lambda a: np.array(a, "<f4").tobytes(); nv = len(m.P)
            out = [struct.pack("<i", nv), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((nv, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (nv, 1)).tobytes()]
            s = lambda x: struct.pack("<i", len(x.encode())) + x.encode(); props = {"ColorMetalTexture": TEXDIR + "\\Benthos8_cm.dds", "NormalGlossTexture": TEXDIR + "\\Benthos8_ng.dds"}
            out.append(struct.pack("<i", 1)); out += [s(nm + "_M"), s("MESH"), struct.pack("<i", len(props))] + [s(a) + s(b) for a, b in props.items()]
            out += [s(""), s(""), struct.pack("<i", len(m.I)), np.array(m.I, "<i4").tobytes()]
            open(os.path.join(OUT, nm + ".bin"), "wb").write(b"".join(out)); info[nm] = {"verts": nv, "tris": len(m.I) // 3}
    print(NAME, {n: info["HS_Benthos_%s_%d" % (NAME, n)]["tris"] for n in (1, 2, 4, 8)})
    json.dump(info, open(os.path.join(OUT, "benthos8_info.json"), "w"), indent=1)
