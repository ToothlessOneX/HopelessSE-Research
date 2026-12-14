"""Cape hare (Lepus capensis), for tools/animal_body.py (2026-11-05).
BUILT FROM tools/animals/snowshoe_hare.py (same genus, same body plan and half-bound gait; the snowshoe spec's shape was measured off its
own side photo): its source is read and changed here, then run, so the snowshoe spec stays the one place for the shape and the gait.
SIZES: "Their mass varies from between 1.5 - 2.5 kg" (krugerpark.co.za, Cape hare); "about 2.5 kg" (namibian.org) -> 2.0 kg (GAME
CHOICE). The body is the snowshoe's scaled by mass^(1/3): (2.0 / 1.5)^(1/3) = 1.10.
EARS measured on a reference photo: "Lepus capensis (cropped).jpg" (Wikimedia Commons, Haplochromis, CC BY-SA 3.0; 1280 x 917 px),
sitting side-on facing left: ear base 407/239 to tip 492/42 = 214 px against eye-to-nose 107 px (ratio 2.0); the snowshoe photo
gives 1.5 -> the ears 1.33 times the scaled snowshoe's (about 96 mm).
COAT sampled in the browser on the same photo (median boxes), white-balanced on the white belly (photo 194/200/207; it has a cool
cast): back 225/218/214, flank 143/159/167, chest 151/146/137, head 106/114/111, cheek 108/113/106, inner ear 212/120/89, legs and
feet 204/199/190 (not white as the snowshoe's). Black ear tips and the black-topped tail (photo).
GAITS: the snowshoe's half-bound. HOP 1.79 m/s: the Heglund & Taylor trot-gallop speed of 2.0 kg (1.54 M^0.216). RUN 12.1 m/s: no
Cape hare speed found -> the snowshoe hare's ADW top speed (GAME CHOICE).
"""
import os, math
K = (2.0 / 1.5) ** (1 / 3); EARK = 1.33
_src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "snowshoe_hare.py")).read()
def _sub(a, b):
    global _src
    assert _src.count(a) == 1, a[:60]; _src = _src.replace(a, b)
_sub('NAME = "SnowshoeHare"', 'NAME = "CapeHare"')
_sub("PX = 0.00049;", "PX = 0.00049 * %r; RS = %r;" % (K, K))
_sub('def E(c, r, bone, k=0.012, rot=None): return {"kind": "ell", "c": c, "r": r, "bone": bone, "k": k, "rot": rot}',
     'def E(c, r, bone, k=0.012, rot=None): return {"kind": "ell", "c": c, "r": tuple(v * RS for v in r), "bone": bone, "k": k * RS, "rot": rot}')
_sub('def Cap(a, b, ra, rb, bone, k=0.010): return {"kind": "cap", "a": a, "b": b, "ra": ra, "rb": rb, "bone": bone, "k": k}',
     'def Cap(a, b, ra, rb, bone, k=0.010): return {"kind": "cap", "a": a, "b": b, "ra": ra * RS, "rb": rb * RS, "bone": bone, "k": k * RS}')
_sub("BOX = ((-0.11, -0.005, -0.22), (0.11, 0.32, 0.22));", "BOX = ((-0.12, -0.006, -0.25), (0.12, 0.42, 0.25));")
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
"""BACK, BACK2, SIDE, FLANK, BELLY, CHEST, HEAD, CHEEK, EAR, EARIN, RIM, EYE, RING, TICK, TIP, FEET = (C(196, 186, 170), C(180, 168, 150),
    C(160, 158, 150), C(143, 140, 130), C(226, 224, 220), C(151, 146, 137), C(120, 114, 104), C(108, 113, 106), C(170, 160, 150), C(212, 120, 89),
    C(30, 26, 24), C(25, 22, 22), C(205, 203, 190), C(60, 55, 48), C(220, 212, 196), C(204, 199, 190))""")
_sub('GAITS = {"hop": (1.68, 1.0), "run": (12.1, 2.5)}', 'GAITS = {"hop": (1.79, 1.0), "run": (12.1, 2.5)}')
_sub('"note": "1.68 m/s, stride', '"note": "1.79 m/s, stride')
_FIT_LINE = [l for l in _src.split("\n") if l.startswith("FIT = {")][0]
_src = _src.replace(_FIT_LINE, 'FIT = {"hop": (0.003, 0.083, -0.101, -0.014, 5.2), "run": (0.010, 0.079, -0.118, -0.080, 13.0)}   # fitted by tools/animal_tune.py 2026-11-05: hop 0.0 mm, run 18.4 mm')
exec(compile(_src, "snowshoe_hare.py (as CapeHare)", "exec"), globals())
SOURCES = ["krugerpark.co.za: Cape hare", "namibian.org: Cape hare", "Wikimedia Commons: Lepus capensis (cropped).jpg (Haplochromis, CC BY-SA 3.0)",
           "tools/animals/snowshoe_hare.py (shape, gait)", "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
