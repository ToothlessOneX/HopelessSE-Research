# make_benthos5.py - HopelessBiosphere bottom animals, fifth set (v0.28.0): the Hawaii reef urchins counted at Kaloko-Honokohau (the reef food
# web's own site), as clump models of 1, 2, 4, 8 (HS_Benthos_<model>_<n>.bin + _LOD1), atlas Benthos5. Urchin builder from make_benthos.py.
# (saved tool, 2026-11-02)
# Counts: Marrack, Beavers, Weijerman & Most 2014, PCSU Tech. Rep. 190, Table 6 (n per 17.5 m2, Kaloko-10m and Kaloko-Shallow, fall 2006
# and summer 2007; https://core.ac.uk/download/32299175.pdf). Mean of the 4 rows / 17.5 m2 -> Data/benthos.csv density_m2.
# Photos looked at first (Wikimedia Commons, browser, 2026-11-02); colours are k-means clusters (5, 160 px crops) of them (GAME CHOICE: a
# photo pixel as albedo):
#  Heterocentrotus mamillatus "Heterocentrotus mammillatus in situ from Hawaii.JPG", "Red pencil urchin.jpg": about 20 thick, blunt, red-brown
#      pencil spines radiating low and flat from a pale test; a pale ring at each spine base. Test > 8 cm, spines to 10 cm (Clark 1971 via
#      Wikipedia); spine base 0.7 cm wide, tips 4-7 cm long (Ebert 1988, Pac. Sci. 42, Honaunau Bay, Kona). Wet mass 154.3 g (Lewis et al.
#      2018, Maui). Colours spines (68,32,21) (117,51,37) (196,97,54); test (198,217,193) (152,153,137);
#      the test's green is the water's cast: (205,205,190) used (GAME CHOICE). Spine width 1 cm mid-length and low radiating angle: from the photos.
#  Tripneustes gratilla "Collector urchin Hawa'e.JPG" (Hawaii): tall dark brown-purple dome covered in short white spines. Test 7.0 cm (Lewis
#      et al. 2018, Maui). Spine length about 1/7 of the test (GAME CHOICE from the photo). Colours test (39,35,31) (77,62,49); spines
#      (77,62,49) (184,181,154) (231,231,209).
#  Echinothrix diadema "Sea urchin in kona.jpg", "Echinothrix diadema 38685017.jpg", "...dorsal.jpg": black-green, dense long hollow spines,
#      some banded pale (young animals, Wikipedia); 10-20 cm across with spines (Wikipedia). Test a third of the span (GAME CHOICE from the
#      dorsal photo). Colours (16,18,16) (20,29,33) (48,57,44); bands (150,147,116).
# usage: python3 make_benthos5.py <out dir> <texture folder in game paths, e.g. Textures\Benthos>
import sys, os, math, struct, json
import numpy as np
from PIL import Image
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_benthos as B
K = B.K; C = B.C; S, CELL = B.S, B.CELL; OUT, TEXDIR = B.OUT, B.TEXDIR
NEW = {
  "urchin_heterocentrotus": dict(D=0.082, hd=0.5, oval=1.1, n=20, L=0.085, r=0.0050, blunt=0.95, sides=8, lift=0.55, test=[C(205,205,190), C(152,153,137)], sp=[C(196,97,54), C(117,51,37), C(68,32,21)], ring=C(198,217,193), band=None),
  "urchin_tripneustesg":    dict(D=0.070, hd=0.6, oval=1.0, n=700, L=0.010, r=0.0008, blunt=0.0, sides=3, test=[C(39,35,31), C(77,62,49)], sp=[C(77,62,49), C(184,181,154), C(231,231,209)], ring=None, band=None),
  "urchin_echinothrix":     dict(D=0.055, hd=0.5, oval=1.0, n=220, L=0.050, r=0.0013, blunt=0.0, sides=4, test=[C(16,18,16), C(20,29,33)], sp=[C(16,18,16), C(20,29,33), C(48,57,44)], ring=None, band=C(150,147,116)),
}
BASE = len(B.ORDER)
for k, v in NEW.items(): B.URCHINS[k] = v; B.ORDER.append(k)
ORDER = list(NEW)

def textures(rng):
    col = np.zeros((S, S, 3), np.float32); hh = np.zeros((S, S), np.float32); gl = np.full((S, S), 0.3, np.float32)
    def box(i): r = B.cell(i); return slice(int(r[1] * S), int(r[3] * S)), slice(int(r[0] * S), int(r[2] * S))
    for k, name in enumerate(ORDER):
        p = NEW[name]; ys, xs = box(2 * k); ys2, xs2 = box(2 * k + 1)
        n1 = K._noise((CELL, CELL), 18, rng, 3); n2 = K._noise((CELL, CELL), 4, rng, 2); t = np.clip(0.5 + 0.6 * n1, 0, 1)[..., None]
        c = p["test"][0] * (1 - t) + p["test"][1] * t; dots = (n2 > 0.75)
        col[ys, xs] = c * (1 + 0.25 * dots[..., None]); hh[ys, xs] = dots * 0.8; gl[ys, xs] = 0.08
        v = np.linspace(0, 1, CELL)[:, None] * np.ones((1, CELL)); a, b, e = p["sp"]
        c = np.where((v < 0.5)[..., None], a + (b - a) * (v / 0.5)[..., None], b + (e - b) * ((v - 0.5) / 0.5)[..., None])
        if name == "urchin_heterocentrotus": c = a * (1 - v[..., None]) + b * v[..., None]   # photos: red-orange at the base, red-brown at the end
        if p["ring"] is not None: m = ((v > 0.02) & (v < 0.10))[..., None]; c = np.where(m, p["ring"], c)
        if p["band"] is not None:   # Echinothrix: pale bands on one side of each spine (urchin() maps a spine's faces to u 0.2-0.8; GAME CHOICE)
            u = np.linspace(0, 1, CELL)[None, :] * np.ones((CELL, 1)); m = ((np.sin(v * math.pi * 14) > 0.4) & (u < 0.45))[..., None]
            c = np.where(m, p["band"], c)
        rough = K._noise((CELL, CELL), 3, rng, 2) if p["blunt"] > 0 else np.zeros((CELL, CELL))
        col[ys2, xs2] = c * (0.9 + 0.15 * np.clip(rough, -1, 1))[..., None]; hh[ys2, xs2] = 0.3 + 0.3 * rough; gl[ys2, xs2] = 0.45 if p["blunt"] == 0 else 0.25
    gx = np.gradient(hh, axis=1) * 4; gy = np.gradient(hh, axis=0) * 4
    nn = np.dstack([-gx, gy, np.ones_like(hh)]); nn /= np.linalg.norm(nn, axis=2, keepdims=True)
    return np.dstack([col, np.zeros((S, S), np.float32)]), np.dstack([nn * 0.5 + 0.5, gl])

def clump(name, n, seed, lod):
    """As make_benthos.clump: a tight group (urchins gather in holes)."""
    rng = np.random.default_rng(seed); m = B.M(); p = NEW[name]; size = p["D"] + 2 * p["L"]
    placed = []; spread = size * 0.9 * math.sqrt(n)
    for a in range(n):
        for _ in range(60):
            q = np.zeros(3) if a == 0 else np.array([rng.normal(0, spread / 2), 0, rng.normal(0, spread / 2)]); sc = rng.uniform(0.82, 1.15)
            if all(np.linalg.norm(q - p_) > size * 0.75 * (sc + s_) / 2 for p_, s_ in placed): break
        placed.append((q, sc)); B.urchin(m, name, q, rng.uniform(0, 2 * math.pi), sc, rng, lod)
    return m

def write_meshbin(m, path, prefix):
    B.orient(m); n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    props = {"ColorMetalTexture": TEXDIR + "\\Benthos5_cm.dds", "NormalGlossTexture": TEXDIR + "\\Benthos5_ng.dds"}
    out.append(struct.pack("<i", 1)); out += [s(prefix + "_M"), s("MESH"), struct.pack("<i", len(props))] + [s(k) + s(v) for k, v in props.items()]
    out += [s(""), s(""), struct.pack("<i", len(m.I)), np.array(m.I, "<i4").tobytes()]
    open(path, "wb").write(b"".join(out)); return {"verts": n, "tris": len(m.I) // 3}

if __name__ == "__main__":
    _cell = B.cell; B.cell = lambda i: _cell(i - 2 * BASE) if i >= 2 * BASE else _cell(i)   # urchin() looks up 2*ORDER.index: map to this atlas
    cm, ng = textures(np.random.default_rng(17))
    for nm, img in (("cm", cm), ("ng", ng)):
        Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "Benthos5_%s_preview.png" % nm))
        K.write_dds(os.path.join(OUT, "Benthos5_%s.dds" % nm), img, nm)
    info = {}
    for k, name in enumerate(ORDER):
        for n in (1, 2, 4, 8):
            for lod in (0, 1):
                nm = "HS_Benthos_%s_%d%s" % (name, n, "" if lod == 0 else "_LOD1")
                info[nm] = write_meshbin(clump(name, n, 1300 + 100 * k + n, lod), os.path.join(OUT, nm + ".bin"), nm)
        print(name, {n: info["HS_Benthos_%s_%d" % (name, n)]["tris"] for n in (1, 2, 4, 8)})
    json.dump(info, open(os.path.join(OUT, "benthos5_info.json"), "w"), indent=1)
