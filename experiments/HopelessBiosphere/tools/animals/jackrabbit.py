"""Black-tailed jackrabbit (Lepus californicus), for tools/animal_body.py (2026-11-05).
BUILT FROM tools/animals/snowshoe_hare.py as the Cape hare (cape_hare.py): same genus, same body plan and half-bound gait.
SIZES: museum specimens (iDigBio / Arctos adults): weight 2380 g (n 42), total length 585 mm (488-645, n 55), tail 83 mm, hind foot 132 mm,
ear 127 mm (116-140, n 54). The body is the snowshoe's scaled by mass^(1/3): (2.38 / 1.5)^(1/3) = 1.166. EARS: 127 mm against the
snowshoe's 66 mm (ADW) scaled by 1.166 -> 1.65 times longer.
COAT sampled in the browser on "Black-tailed jackrabbit near Hart Mountain (43044947982).jpg" (Wikimedia Commons, BLM Oregon &
Washington, public domain; 1280 x 1116 px; head-on, so used for colours only): back 194/183/163, buff chest 145/115/71, inner ear
181/99/49, black ear tips; flanks, head and legs fell in shade: GAME CHOICE from the back and chest. White belly; black tail top (name).
GAITS: the snowshoe's half-bound. HOP 1.88 m/s: the Heglund & Taylor trot-gallop speed of 2.38 kg (1.54 M^0.216). RUN 15.6 m/s:
"top speeds of 30-35 mph over a zigzag course" (ADW, Lepus californicus) -> 35 mph.
"""
import os, math
K = (2.38 / 1.5) ** (1 / 3); EARK = 1.65
_src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "snowshoe_hare.py")).read()
def _sub(a, b):
    global _src
    assert _src.count(a) == 1, a[:60]; _src = _src.replace(a, b)
_sub('NAME = "SnowshoeHare"', 'NAME = "Jackrabbit"')
_sub("PX = 0.00049;", "PX = 0.00049 * %r; RS = %r;" % (K, K))
_sub('def E(c, r, bone, k=0.012, rot=None): return {"kind": "ell", "c": c, "r": r, "bone": bone, "k": k, "rot": rot}',
     'def E(c, r, bone, k=0.012, rot=None): return {"kind": "ell", "c": c, "r": tuple(v * RS for v in r), "bone": bone, "k": k * RS, "rot": rot}')
_sub('def Cap(a, b, ra, rb, bone, k=0.010): return {"kind": "cap", "a": a, "b": b, "ra": ra, "rb": rb, "bone": bone, "k": k}',
     'def Cap(a, b, ra, rb, bone, k=0.010): return {"kind": "cap", "a": a, "b": b, "ra": ra * RS, "rb": rb * RS, "bone": bone, "k": k * RS}')
_sub("BOX = ((-0.11, -0.005, -0.22), (0.11, 0.32, 0.22));", "BOX = ((-0.13, -0.006, -0.27), (0.13, 0.50, 0.27));")
_sub("HX, FX = 0.050, 0.028", "HX, FX = 0.050 * RS, 0.028 * RS")
# the longer ears: the ear solid grows from its base (row 195) by EARK
_sub("SOLIDS += [E((0.019 * x, Y(108), zz(388)), (0.0065, 0.052, 0.023),",
     "SOLIDS += [E((0.019 * x, Y(195) + (Y(108) - Y(195)) * %r, zz(388)), (0.0065, 0.052 * %r, 0.025),"  % (EARK, EARK))
_sub("c = np.where((ear & (N[:, 2] < -0.4))[:, None], R(EARIN), c); c = np.where((y > Y(30))[:, None], R(RIM), c)",
     "c = np.where((ear & (N[:, 2] < -0.4))[:, None], R(EARIN), c); c = np.where((y > Y(195) + (Y(30) - Y(195)) * %r)[:, None], R(RIM), c)   # black ear tips" % EARK)
# the Cape hare's coat (white-balanced photo values; see the docstring)
_sub("""BACK, BACK2, SIDE, FLANK, BELLY, CHEST, HEAD, CHEEK, EAR, EARIN, RIM, EYE, RING, TICK, TIP, FEET = (C(135, 127, 112), C(134, 125, 100),
    C(121, 116, 104), C(104, 98, 79), C(222, 222, 220), C(172, 147, 126), C(159, 128, 98), C(175, 148, 108), C(169, 154, 151), C(190, 150, 144),
    C(48, 42, 36), C(25, 22, 22), C(205, 203, 190), C(50, 44, 36), C(190, 176, 150), C(226, 226, 224))""",
"""BACK, BACK2, SIDE, FLANK, BELLY, CHEST, HEAD, CHEEK, EAR, EARIN, RIM, EYE, RING, TICK, TIP, FEET = (C(194, 183, 163), C(180, 166, 140),
    C(170, 158, 138), C(160, 146, 124), C(226, 224, 220), C(145, 115, 71), C(150, 135, 110), C(160, 140, 105), C(175, 160, 140), C(181, 99, 49),
    C(30, 24, 20), C(25, 22, 22), C(205, 203, 190), C(60, 52, 42), C(215, 205, 185), C(200, 178, 140))""")
_sub('GAITS = {"hop": (1.68, 1.0), "run": (12.1, 2.5)}', 'GAITS = {"hop": (1.88, 1.0), "run": (15.6, 2.5)}')
_sub('"note": "1.68 m/s, stride', '"note": "1.88 m/s, stride')
_sub('"note": "12.1 m/s, stride', '"note": "15.6 m/s, stride')
_FIT_LINE = [l for l in _src.split("\n") if l.startswith("FIT = {")][0]
_src = _src.replace(_FIT_LINE, 'FIT = {"hop": (0.003, 0.083, -0.101, -0.014, 5.2), "run": (0.011, 0.055, -0.120, -0.080, 14.7)}   # fitted by tools/animal_tune.py 2026-11-05: hop 0.0 mm, run 44.2 mm (15.6 m/s)')
exec(compile(_src, "snowshoe_hare.py (as Jackrabbit)", "exec"), globals())
SOURCES = ["iDigBio / Arctos specimen measurements (Lepus californicus)", "ADW Lepus californicus",
           "Wikimedia Commons: Black-tailed jackrabbit near Hart Mountain (43044947982).jpg (BLM, public domain)",
           "tools/animals/snowshoe_hare.py (shape, gait)", "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
