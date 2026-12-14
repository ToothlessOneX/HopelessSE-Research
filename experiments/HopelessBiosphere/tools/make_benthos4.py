# make_benthos4.py - HopelessBiosphere fixed bottom animals (v0.27.0): black coral, red gorgonian, leather sponge, Geodia sponge, as clump
# models of 1, 2, 4, 8 colonies (HS_Benthos_<model>_<n>.bin + _LOD1), atlas Benthos4. Helpers from make_benthos*.py. (saved tool, 2026-11-02)
# Placed by published field density (Data/benthos.csv density column; research/benthos_sessile.md has the sources).
# Photos looked at first (Wikimedia Commons, browser, 2026-11-02); colours are k-means clusters (4, 160 px crops) of them (GAME CHOICE:
# a photo pixel as albedo):
#  Antipathes galapagensis "Coral (Antipathes galapagensis)": a golden bush of thin branches with fine side branchlets (bottlebrush), dark
#                          stems. Colours (71,50,36) stem, (114,100,32) (164,154,40). Height 4-140 cm (Agarwal 2024); 0.5 m here (GAME CHOICE).
#  Paramuricea clavata     "Paramuricea clavata (Risso, ...)", "Gorgonias rojas": red fans branching in one plane. Colours (70,25,17) base,
#                          (144,26,49) (180,39,34) (191,69,83). Colony height 29.3 cm (Harmelin & Garrabou 2005 via inventory 1).
#  Chondrosia reniformis   "Chondrosia reniformis01/02", "Esponja de cuero": smooth flat kidney-shaped lobes, grey-mauve with paler spots.
#                          Colours (113,92,85) (146,121,114) (174,144,136). Size not published in the sources found: 15 cm (GAME CHOICE).
#  Geodia barretti         "Geodia barretti.jpg" (out of water), "Geodia cydonium" (in place): a massive round lump with oscula on top,
#                          cream-grey. Colours (114,113,91) (183,167,134). 20-30 cm across (inventory sessile, Barents video survey).
# usage: python3 make_benthos4.py <out dir> <texture folder in game paths, e.g. Textures\Benthos>
import sys, os, math, struct, json
import numpy as np
from PIL import Image
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_benthos as B
import make_benthos2 as B2
K = B.K; C = B.C; norm = B.norm; S, CELL = B.S, B.CELL; OUT, TEXDIR = B.OUT, B.TEXDIR
KINDS = {
  "coral_antipathes":       dict(H=0.50, col=[C(71,50,36), C(114,100,32), C(164,154,40)]),
  "gorgonian_paramuricea":  dict(H=0.293, col=[C(70,25,17), C(144,26,49), C(180,39,34), C(191,69,83)]),
  "sponge_chondrosia":      dict(H=0.15, col=[C(113,92,85), C(146,121,114), C(174,144,136)]),
  "sponge_geodia":          dict(H=0.25, col=[C(150,140,112), C(183,167,134), C(114,113,91)]),
}
ORDER = list(KINDS)

def textures(rng):
    col = np.zeros((S, S, 3), np.float32); hh = np.zeros((S, S), np.float32); gl = np.full((S, S), 0.3, np.float32)
    def box(i): r = B.cell(i); return slice(int(r[1] * S), int(r[3] * S)), slice(int(r[0] * S), int(r[2] * S))
    for k, name in enumerate(ORDER):
        ys, xs = box(2 * k); ys2, xs2 = box(2 * k + 1); cs = KINDS[name]["col"]
        n1 = K._noise((CELL, CELL), 16, rng, 3); n2 = K._noise((CELL, CELL), 3, rng, 2); t = np.clip(0.5 + 0.6 * n1, 0, 1)[..., None]
        v = np.linspace(0, 1, CELL)[:, None] * np.ones((1, CELL))
        if name.startswith("coral") or name.startswith("gorgonian"):        # branches: v base (stem colour) -> tip; polyp dots
            a = cs[0]; b = cs[1]; e = cs[-1]; c = np.where((v < 0.3)[..., None], a + (b - a) * (v / 0.3)[..., None], b + (e - b) * ((v - 0.3) / 0.7)[..., None])
            dots = np.clip((n2 - 0.7) * 3, 0, 1); col[ys, xs] = c * (1 - 0.2 * dots[..., None]) + e * 0.2 * dots[..., None]; hh[ys, xs] = dots * 0.5; gl[ys, xs] = 0.3
            col[ys2, xs2] = e; gl[ys2, xs2] = 0.3
        else:                                                                  # sponge surface: mottled, paler spots, oscula darker
            c = cs[0] * (1 - t) + cs[1] * t; spots = np.clip((n2 - 0.9) * 3, 0, 1)
            col[ys, xs] = c * (1 - 0.4 * spots[..., None]) + cs[2] * 0.4 * spots[..., None]
            hh[ys, xs] = 0.3 * np.clip(K._noise((CELL, CELL), 6, rng, 2), -1, 1); gl[ys, xs] = 0.45 if name == "sponge_chondrosia" else 0.15   # leather sponge: smooth, shiny
            col[ys2, xs2] = cs[0] * 0.4; gl[ys2, xs2] = 0.2                    # inside of an osculum: dark
    gx = np.gradient(hh, axis=1) * 4; gy = np.gradient(hh, axis=0) * 4
    nn = np.dstack([-gx, gy, np.ones_like(hh)]); nn /= np.linalg.norm(nn, axis=2, keepdims=True)
    return np.dstack([col, np.zeros((S, S), np.float32)]), np.dstack([nn * 0.5 + 0.5, gl])

def branches(m, name, c, yaw, sc, rng, lod, planar, levels, spread, twigs):
    """A colony of tubes: stems from the base, branching; planar=True keeps them in one plane (a fan)."""
    p = KINDS[name]; k = ORDER.index(name); RB, RT = B.cell(2 * k), B.cell(2 * k + 1); W = B2.W_(c, yaw); H = p["H"] * sc
    sides = 4 if lod == 0 else 3
    def br(p0, d, length, r, lv):
        n = 3; pts = [p0]
        for i in range(n):
            d = norm(d + rng.normal(0, 0.12, 3) * np.array([1, 0.3, 0 if planar else 1]) + np.array([0, 0.08, 0]))
            pts.append(pts[-1] + d * length / n)
        B2.tube(m, [W(q) for q in pts], [r, r * 0.85, r * 0.7, r * 0.55], [1] * 4, RB, sides)
        if lod == 0 and twigs:                                              # bottlebrush branchlets (black coral)
            for i in range(1, n + 1):
                for _ in range(twigs):
                    a = rng.uniform(0, 2 * math.pi); td = norm(np.array([math.cos(a), 0.4, math.sin(a)]))
                    B2.cone(m, W(pts[i]), norm(W(td) - W(np.zeros(3))), length * 0.22, r * 0.5, RT)
        if lv < levels:
            for s in (-1, 1):
                a = s * spread * rng.uniform(0.7, 1.2); dd = np.array([d[0] * math.cos(a) - d[1] * math.sin(a), d[0] * math.sin(a) + d[1] * math.cos(a), 0 if planar else d[2] + rng.normal(0, 0.3)])
                br(pts[-1], norm(dd), length * 0.75, r * 0.75, lv + 1)
    for s in range(4 if planar else 5):
        a = (s - 1.5) * 0.45 if planar else rng.uniform(-0.6, 0.6); b = 0 if planar else rng.uniform(0, 2 * math.pi)
        d0 = norm(np.array([math.sin(a) * math.cos(b), math.cos(a), math.sin(a) * math.sin(b) if not planar else 0]))
        br(np.array([0, 0, 0.0]), d0, H * (0.3 if planar else 0.32), H * (0.016 if planar else 0.012), 1)

def sponge(m, name, c, yaw, sc, rng, lod):
    p = KINDS[name]; k = ORDER.index(name); RB, RO = B.cell(2 * k), B.cell(2 * k + 1); W = B2.W_(c, yaw); D = p["H"] * sc
    flat = 0.35 if name == "sponge_chondrosia" else 0.75; nu, nv = (24, 10) if lod == 0 else (12, 5); ids = {}
    off = rng.uniform(0, 10, 4); lobes = 3 if name == "sponge_chondrosia" else 1
    for j in range(nv + 1):
        th = math.pi / 2 * j / nv
        for i in range(nu + 1):
            ph = 2 * math.pi * i / nu
            r = D / 2 * (1 + 0.18 * math.sin(lobes * ph + off[0]) + 0.08 * math.sin(5 * ph + off[1]) * math.sin(3 * th + off[2]))
            x, z = math.cos(ph) * math.sin(th) * r, math.sin(ph) * math.sin(th) * r * (0.75 if lobes > 1 else 1); y = math.cos(th) * D / 2 * flat * 2 * 0.5
            nn = norm(np.array([math.cos(ph) * math.sin(th) / r, math.cos(th) / (D / 2 * flat), math.sin(ph) * math.sin(th) / r]))
            ids[(i, j)] = m.v(W(np.array([x, y, z])), W(nn) - W(np.zeros(3)), np.array([1.0, 0, 0]), B.sub(RB, i / nu, j / nv))
    for j in range(nv):
        for i in range(nu):
            a, b, cc, e = ids[(i, j)], ids[(i + 1, j)], ids[(i + 1, j + 1)], ids[(i, j + 1)]; m.tri(a, cc, b); m.tri(a, e, cc)
    if name == "sponge_geodia" and lod == 0:                                  # 2-4 oscula on top: dark rings
        for o in range(int(rng.integers(2, 5))):
            ph = rng.uniform(0, 2 * math.pi); rr = rng.uniform(0, 0.25) * D; q = np.array([math.cos(ph) * rr, D / 2 * flat * 0.98, math.sin(ph) * rr])
            ring = [q + np.array([math.cos(a) * D * 0.04, 0.002, math.sin(a) * D * 0.04]) for a in np.linspace(0, 2 * math.pi, 9)]
            ci = m.v(W(q + np.array([0, 0.0025, 0])), np.array([0, 1.0, 0]), np.array([1.0, 0, 0]), B.sub(RO, 0.5, 0.5))
            ri = [m.v(W(x), np.array([0, 1.0, 0]), np.array([1.0, 0, 0]), B.sub(RO, 0.5, 0.9)) for x in ring]
            for a in range(8): m.tri(ci, ri[a], ri[a + 1])

def clump(name, n, seed, lod):
    rng = np.random.default_rng(seed); m = B.M(); size = KINDS[name]["H"] * (0.8 if name.startswith("sponge") else 0.6)
    placed = []; spread = size * 0.9 * math.sqrt(n)
    for a in range(n):
        for _ in range(60):
            q = np.zeros(3) if a == 0 else np.array([rng.normal(0, spread / 2), 0, rng.normal(0, spread / 2)]); sc = rng.uniform(0.7, 1.2)
            if all(np.linalg.norm(q - p_) > size * 0.8 * (sc + s_) / 2 for p_, s_ in placed): break
        placed.append((q, sc)); yaw = rng.uniform(0, 2 * math.pi)
        if name == "coral_antipathes": branches(m, name, q, yaw, sc, rng, lod, planar=False, levels=4, spread=0.5, twigs=5)
        elif name == "gorgonian_paramuricea": branches(m, name, q, yaw, sc, rng, lod, planar=True, levels=5, spread=0.55, twigs=0)
        else: sponge(m, name, q, yaw, sc, rng, lod)
    return m

def write_meshbin(m, path, prefix):
    B.orient(m); n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    props = {"ColorMetalTexture": TEXDIR + "\\Benthos4_cm.dds", "NormalGlossTexture": TEXDIR + "\\Benthos4_ng.dds"}
    out.append(struct.pack("<i", 1)); out += [s(prefix + "_M"), s("MESH"), struct.pack("<i", len(props))] + [s(k) + s(v) for k, v in props.items()]
    out += [s(""), s(""), struct.pack("<i", len(m.I)), np.array(m.I, "<i4").tobytes()]
    open(path, "wb").write(b"".join(out)); return {"verts": n, "tris": len(m.I) // 3}

if __name__ == "__main__":
    cm, ng = textures(np.random.default_rng(17))
    for nm, img in (("cm", cm), ("ng", ng)):
        Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "Benthos4_%s_preview.png" % nm))
        K.write_dds(os.path.join(OUT, "Benthos4_%s.dds" % nm), img, nm)
    info = {}
    for k, name in enumerate(ORDER):
        for n in (1, 2, 4, 8):
            for lod in (0, 1):
                nm = "HS_Benthos_%s_%d%s" % (name, n, "" if lod == 0 else "_LOD1")
                info[nm] = write_meshbin(clump(name, n, 1300 + 100 * k + n, lod), os.path.join(OUT, nm + ".bin"), nm)
        print(name, {n: info["HS_Benthos_%s_%d" % (name, n)]["tris"] for n in (1, 2, 4, 8)})
    json.dump(info, open(os.path.join(OUT, "benthos4_info.json"), "w"), indent=1)
