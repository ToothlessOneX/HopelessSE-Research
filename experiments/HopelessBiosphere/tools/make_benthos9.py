# make_benthos9.py - HopelessBiosphere yellow gorgonian Eunicella cavolini (v0.33.0) for the seagrass food web (Port-Cros, NW Mediterranean),
# clump models of 1, 2, 4, 8 colonies (HS_Benthos_gorgonian_eunicella_<n>.bin + _LOD1), atlas Benthos9. Builder: make_benthos4.branches.
# (saved tool, 2026-11-02)
# Density 14.9/m2 (survey mean, 50 x 50 cm quadrats across the Mediterranean; Marseille, nearest to Port-Cros, 24.1 +/- 27) and colony height
# 15.6 +/- 8.9 cm, max 62: Sini et al. 2015, PLoS ONE 10: e0126253 (research/benthos_sessile.json).
# Photos looked at first (Wikimedia Commons search, browser, 2026-11-02): "Isola-Finistruna Eunicella.jpg" (lit by a dive light: true colour,
# yellow-ochre fans, many thin branches in one plane, mostly upward), "Yellow gorgon (Eunicella cavolinii).JPG", "Eunicella cavolinii.jpg",
# "Eunicella cavolinii gorgonia gialla a Tor Paterno.jpg". Colours k-means (5, 160 px, the lit photo): base (120,88,55), branches
# (169,118,57) (218,162,80), tips (250,211,125). Branching: 5 levels, 0.30 rad, planar (GAME CHOICE from the photos).
# usage: python3 make_benthos9.py <out dir> <texture folder in game paths, e.g. Textures\Benthos>
import sys, os, math, struct, json
import numpy as np
from PIL import Image
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_benthos4 as B4
B = B4.B; K = B.K; C = B.C; OUT, TEXDIR = B.OUT, B.TEXDIR
NAME = "gorgonian_eunicella"
BASE = len(B4.ORDER)
B4.KINDS[NAME] = dict(H=0.156, col=[C(120,88,55), C(169,118,57), C(218,162,80), C(250,211,125)]); B4.ORDER.append(NAME)

def clump(n, seed, lod):
    rng = np.random.default_rng(seed); m = B.M(); size = B4.KINDS[NAME]["H"] * 0.6; placed = []; spread = size * 0.9 * math.sqrt(n)
    for a in range(n):
        for _ in range(60):
            q = np.zeros(3) if a == 0 else np.array([rng.normal(0, spread / 2), 0, rng.normal(0, spread / 2)])
            sc = float(np.clip(rng.normal(1.0, 8.9 / 15.6), 0.25, 62 / 15.6))   # height spread from the published mean +/- SD, within 4 cm .. max 62 cm
            if all(np.linalg.norm(q - p_) > size * 0.8 * (sc + s_) / 2 for p_, s_ in placed): break
        placed.append((q, sc)); B4.branches(m, NAME, q, rng.uniform(0, 2 * math.pi), sc, rng, lod, planar=True, levels=5 if lod == 0 else 3, spread=0.30, twigs=0)
    return m

if __name__ == "__main__":
    _cell = B.cell; B.cell = lambda i: _cell(i - 2 * BASE) if i >= 2 * BASE else _cell(i)
    _ord = B4.ORDER; B4.ORDER = [NAME]; cm, ng = B4.textures(np.random.default_rng(37)); B4.ORDER = _ord
    for nm, img in (("cm", cm), ("ng", ng)):
        Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "Benthos9_%s_preview.png" % nm))
        K.write_dds(os.path.join(OUT, "Benthos9_%s.dds" % nm), img, nm)
    info = {}
    for n in (1, 2, 4, 8):
        for lod in (0, 1):
            nm = "HS_Benthos_%s_%d%s" % (NAME, n, "" if lod == 0 else "_LOD1"); m = clump(n, 2700 + n, lod); B.orient(m); f = lambda a: np.array(a, "<f4").tobytes(); nv = len(m.P)
            out = [struct.pack("<i", nv), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((nv, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (nv, 1)).tobytes()]
            s = lambda x: struct.pack("<i", len(x.encode())) + x.encode(); props = {"ColorMetalTexture": TEXDIR + "\\Benthos9_cm.dds", "NormalGlossTexture": TEXDIR + "\\Benthos9_ng.dds"}
            out.append(struct.pack("<i", 1)); out += [s(nm + "_M"), s("MESH"), struct.pack("<i", len(props))] + [s(a) + s(b) for a, b in props.items()]
            out += [s(""), s(""), struct.pack("<i", len(m.I)), np.array(m.I, "<i4").tobytes()]
            open(os.path.join(OUT, nm + ".bin"), "wb").write(b"".join(out)); info[nm] = {"verts": nv, "tris": len(m.I) // 3}
    print(NAME, {n: info["HS_Benthos_%s_%d" % (NAME, n)]["tris"] for n in (1, 2, 4, 8)})
    json.dump(info, open(os.path.join(OUT, "benthos9_info.json"), "w"), indent=1)
