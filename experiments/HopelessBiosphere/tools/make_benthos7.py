# make_benthos7.py - HopelessBiosphere bottom animals for the Western Antarctic Peninsula food web (polar_s), v0.30.0: Sterechinus neumayeri and
# Odontaster validus, clump models of 1, 2, 4, 8 (HS_Benthos_<model>_<n>.bin + _LOD1), atlas Benthos7. Builders from make_benthos.py.
# (saved tool, 2026-11-02)
# Counts: White 2012, MSc thesis, University of Alabama at Birmingham, "Assessment of nearshore distribution and abundance of echinoderms in
# the vicinity of Anvers Island on the central western Antarctic Peninsula", Table 1: all echinoderms in 45 quadrats of 0.125 m2 (5.625 m2),
# 2-15 m, 5 sites. Sterechinus 22 -> 3.91/m2; Odontaster 32 -> 5.69/m2 (the thesis' class means: echinoids 3.9, asteroids 18.7/m2).
# Photos looked at first (Wikimedia Commons, browser, 2026-11-02); colours are k-means clusters (5, 160 px crops) (GAME CHOICE: a photo pixel):
#  Sterechinus neumayeri "Sea urchins, Sterechinus neumayeri.jpg" (live) and USNM E21812 specimens: red to dull purple, dense strong spines
#      with pale tips. Test to 5 cm (NHM Echinoid Directory via Wikipedia); modal 18-20 mm at Rothera (Barnes & Brockington 2003, MEPS 249:
#      145-155, callipers, >= 80 a depth): 2.0 cm used. Spines half the test (GAME CHOICE from the photos). Colours (121,35,34) (185,62,57);
#      tips (219,105,96) (238,171,159).
#  Odontaster validus "Odontaster validus 229771878.jpg" (live), "Red starfish, Odontaster validus.jpg", USNM E53551: stiff five-armed star,
#      broad disc and short triangular arms, granular surface, dark red above. Diameter 2-11 cm, mean 6-8 cm (ADW): 7 cm. Disc r/R 0.45 from
#      the specimen photo (GAME CHOICE). Colours (107,53,34) (163,53,28); granules (167,112,74).
# usage: python3 make_benthos7.py <out dir> <texture folder in game paths, e.g. Textures\Benthos>
import sys, os, math, struct, json
import numpy as np
from PIL import Image
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_benthos as B
K = B.K; C = B.C; S, CELL = B.S, B.CELL; OUT, TEXDIR = B.OUT, B.TEXDIR
NEW_U = {"urchin_sterechinus": dict(D=0.020, hd=0.55, oval=1.0, n=260, L=0.010, r=0.0005, blunt=0.0, sides=3, test=[C(121,35,34), C(185,62,57)], sp=[C(185,62,57), C(219,105,96), C(238,171,159)], ring=None)}
NEW_S = {"seastar_odontaster": dict(n=5, R=0.035, rr=0.45, th=0.012, body=[C(107,53,34), C(163,53,28)], tub=[C(167,112,74), C(167,112,74)], pat="dots", spines=0)}
BASE = len(B.ORDER)
B.URCHINS.update(NEW_U); B.STARS.update(NEW_S); ORDER = list(NEW_U) + list(NEW_S)
for k in ORDER: B.ORDER.append(k)
if __name__ == "__main__":
    _cell = B.cell; B.cell = lambda i: _cell(i - 2 * BASE) if i >= 2 * BASE else _cell(i)    # builders look up 2*ORDER.index: this atlas
    _ord = B.ORDER; B.ORDER = ORDER                                                         # textures() of make_benthos over our kinds only
    cm, ng = B.textures(np.random.default_rng(29)); B.ORDER = _ord
    for nm, img in (("cm", cm), ("ng", ng)):
        Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "Benthos7_%s_preview.png" % nm))
        K.write_dds(os.path.join(OUT, "Benthos7_%s.dds" % nm), img, nm)
    info = {}
    for k, name in enumerate(ORDER):
        for n in (1, 2, 4, 8):
            for lod in (0, 1):
                nm = "HS_Benthos_%s_%d%s" % (name, n, "" if lod == 0 else "_LOD1")
                m = B.clump(name, n, 2100 + 100 * k + n, lod); B.orient(m); f = lambda a: np.array(a, "<f4").tobytes(); nv = len(m.P)
                out = [struct.pack("<i", nv), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((nv, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (nv, 1)).tobytes()]
                s = lambda x: struct.pack("<i", len(x.encode())) + x.encode()
                props = {"ColorMetalTexture": TEXDIR + "\\Benthos7_cm.dds", "NormalGlossTexture": TEXDIR + "\\Benthos7_ng.dds"}
                out.append(struct.pack("<i", 1)); out += [s(nm + "_M"), s("MESH"), struct.pack("<i", len(props))] + [s(a) + s(b) for a, b in props.items()]
                out += [s(""), s(""), struct.pack("<i", len(m.I)), np.array(m.I, "<i4").tobytes()]
                open(os.path.join(OUT, nm + ".bin"), "wb").write(b"".join(out)); info[nm] = {"verts": nv, "tris": len(m.I) // 3}
        print(name, {n: info["HS_Benthos_%s_%d" % (name, n)]["tris"] for n in (1, 2, 4, 8)})
    json.dump(info, open(os.path.join(OUT, "benthos7_info.json"), "w"), indent=1)
