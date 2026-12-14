"""Impala (Aepyceros melampus), adult ram, for tools/animal_body.py (2026-11-05).
SIZES: museum specimens (iDigBio / Arctos, adults, sexes mixed, n 13): 45.8 kg median (38.3-48.3 kg, 10-90 %) -> 45.8 kg (the
specimen median; the volume check gave 29-36 kg at first: the body half-width was raised from 0.14 to 0.17 m, GAME CHOICE). Shoulder 0.90 m (GAME CHOICE: the usual 75-92 cm range of field guides, not
re-checked here: the photo scale is set by it).
SHAPE AND POSE measured off a reference photo: "Impala walking near trees - DPLA - 242e2669c1a72d15738c7e44fedab827.jpg" (Wikimedia
Commons, Warren Garst, CC BY-SA 4.0; 1280 x 849 px), a ram walking side-on facing RIGHT (zz = (X0 - x) * PX). Scale: withers row 288
over the hooves at row 726 = 438 px for 0.90 m -> 0.00206 m/px; nose (x 938) to rump rear (x 382) = 556 px -> 1.15 m. Measured
points (grid read): nose 938/376, eye 875/292, ear tip 794/211, poll 857/246, horn base 843/239, horn bend 783/140, horn tip 800/80,
withers 702/288, back 534/274, rump 407/302, rump rear 382/351, belly 562/463, chest front 716/421, throat 829/337; hind hip 435/365,
stifle 485/463, hock 428/590, hoof 428/723; fore shoulder-blade top 709/309, point of shoulder 709/421, elbow 660/492, carpus
667/618, hoof 660/723. The rest pose stands square (GAME CHOICE).
COAT sampled in the browser (median boxes; hazy light): back 202/162/137, flanks 190/164/139, head 192/157/130, rump 150/113/89.
White belly, black rump and tail stripes, black hind-fetlock tufts, dark horns: GAME CHOICE colours (seen in the photo).
GAITS: tools/animals/ungulate.py (walk at Froude 0.10 as the other ungulates: GAME CHOICE; H&T preferred gallop of 55 kg).
"""
import math, sys, os
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from animal_body import rot_x, rot_y, rot_z
import ungulate

NAME = "Impala"
SOURCES = ["iDigBio / Arctos specimen measurements (Aepyceros melampus)", "Wikimedia Commons: Impala walking near trees - DPLA (Warren Garst, CC BY-SA 4.0)",
           "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
PX = 0.00206; X0 = 600; GROUND = 726; KG = 45.8; WALK_FR = 0.10; TILT = 50.0
GRAZE_NECK, GRAZE_HEAD, GRAZE_CHEST = 70.0, 30.0, 10.0
PHOTO = "https://commons.wikimedia.org/wiki/File:Impala_walking_near_trees_-_DPLA_-_242e2669c1a72d15738c7e44fedab827.jpg"
def zz(x): return (X0 - x) * PX
def Y(y): return (GROUND - y) * PX
def P3(x, xpx, ypx): return (x, Y(ypx), zz(xpx))

BOX = ((-0.25, -0.015, -0.75), (0.25, 1.40, 0.60)); GRID = 0.007; SKIN_SIGMA = 0.025
LOD_TRIS = [4000, 1200, 350]; TEX = [1024, 512, 256]; LOD_MIN_M = 25; GLOSS = 0.2

def E(c, r, bone, k=0.035, rot=None): return {"kind": "ell", "c": c, "r": r, "bone": bone, "k": k, "rot": rot}
def Cap(a, b, ra, rb, bone, k=0.03): return {"kind": "cap", "a": a, "b": b, "ra": ra, "rb": rb, "bone": bone, "k": k}

HX, FX = 0.09, 0.08        # leg planes (GAME CHOICE)
SCAP = (705, 305); SHOULDER = (709, 421); ELBOW = (668, 492); CARPUS = (667, 618); FTOE = (668, GROUND)
HIP = (435, 365); STIFLE = (485, 463); HOCK = (425, 590); HTOE = (432, GROUND)
SOLIDS = [
    E(P3(0, 548, 368), (0.17, 0.195, 0.31), "spine", 0.07),           # barrel: back 274, belly 463
    E(P3(0, 685, 372), (0.15, 0.18, 0.12), "chest", 0.06),            # chest: front 716/421
    E(P3(0, 425, 345), (0.15, 0.17, 0.10), "pelvis", 0.06),           # haunch: rump rear 382
    Cap(P3(0, 700, 335), P3(0, 845, 268), 0.10, 0.065, "neck", 0.04),
    E(P3(0, 888, 305), (0.055, 0.07, 0.13), "head", 0.03, rot_x(math.radians(-50))),   # head: poll 857/246 -> nose 938/376
    E(P3(0, 925, 360), (0.035, 0.04, 0.045), "head", 0.015),          # muzzle
    E(P3(0, 388, 325), (0.03, 0.06, 0.025), "tail", 0.015),           # tail
]
for s, x in (("L", 1), ("R", -1)):
    SOLIDS += [E((0.05 * x, Y(226), zz(812)), (0.012, 0.05, 0.035), "ear" + s, 0.01, rot_z(math.radians(-25 * x))),   # ear tip 794/211
               # lyre horns (a ram): up and back from the base, out, then the tips turn forward (photo)
               Cap((0.03 * x, Y(239), zz(843)), (0.07 * x, Y(150), zz(790)), 0.022, 0.016, "head", 0.008),
               Cap((0.07 * x, Y(150), zz(790)), (0.09 * x, Y(100), zz(785)), 0.016, 0.012, "head", 0.006),
               Cap((0.09 * x, Y(100), zz(785)), (0.075 * x, Y(75), zz(805)), 0.012, 0.006, "head", 0.004),
               Cap(P3(FX * x, *SCAP), P3(FX * x, *SHOULDER), 0.035, 0.05, "upper" + s, 0.035),
               Cap(P3(FX * x, *SHOULDER), P3(FX * x, *ELBOW), 0.055, 0.04, "fore" + s, 0.03),
               Cap(P3(FX * x, *ELBOW), P3(FX * x, *CARPUS), 0.035, 0.024, "fore" + s, 0.015),
               Cap(P3(FX * x, *CARPUS), P3(FX * x, FTOE[0] + 3, FTOE[1] - 10), 0.02, 0.017, "cannonF" + s, 0.008),
               Cap(P3(HX * x, *HIP), P3(HX * x, *STIFLE), 0.08, 0.05, "thigh" + s, 0.04),
               Cap(P3(HX * x, *STIFLE), P3(HX * x, *HOCK), 0.05, 0.028, "gaskin" + s, 0.015),
               Cap(P3(HX * x, *HOCK), P3(HX * x, HTOE[0] + 3, HTOE[1] - 10), 0.02, 0.017, "cannonH" + s, 0.008)]

BONES = [("root", None, (0, 0, 0)), ("pelvis", "root", P3(0, 430, 340)), ("spine", "pelvis", P3(0, 548, 340)), ("chest", "spine", P3(0, 670, 340)),
         ("neck", "chest", P3(0, 705, 335)), ("head", "neck", P3(0, 848, 250)), ("tail", "pelvis", P3(0, 388, 310))]
for s, x in (("L", 1), ("R", -1)):
    BONES += [("ear" + s, "head", (0.045 * x, Y(240), zz(830))),
              ("thigh" + s, "pelvis", P3(HX * x, *HIP)), ("gaskin" + s, "thigh" + s, P3(HX * x, *STIFLE)), ("cannonH" + s, "gaskin" + s, P3(HX * x, *HOCK)),
              ("upper" + s, "chest", P3(FX * x, *SCAP)), ("fore" + s, "upper" + s, P3(FX * x, *SHOULDER)), ("cannonF" + s, "fore" + s, P3(FX * x, *CARPUS))]
HTOEP = {s: P3(HX * x, *HTOE) for s, x in (("L", 1), ("R", -1))}; FTOEP = {s: P3(FX * x, *FTOE) for s, x in (("L", 1), ("R", -1))}

# ------------------------------------------------------------------ coat
def mix(a, b, t): return a + (b - a) * np.clip(t, 0, 1)[:, None]
def C(r, g, b): return np.array([r, g, b], np.float32) / 255
BACK, FLANK, HEAD, WHITE, BLACK, HORN, LEG, EYE = (C(185, 125, 85), C(205, 165, 130), C(192, 157, 130), C(228, 222, 212), C(25, 20, 18),
    C(55, 47, 42), C(200, 165, 128), C(10, 8, 8))
EYES = [np.array((0.055 * x, Y(292), zz(875))) for x in (1, -1)]
HORN_SEGS = [(np.array(a), np.array(b)) for x in (1, -1) for a, b in (((0.03 * x, Y(239), zz(843)), (0.07 * x, Y(150), zz(790))),
             ((0.07 * x, Y(150), zz(790)), (0.09 * x, Y(100), zz(785))), ((0.09 * x, Y(100), zz(785)), (0.075 * x, Y(75), zz(805))))]
def colour(P, N):
    n = len(P); x, y, z = P[:, 0], P[:, 1], P[:, 2]; up = N[:, 1]
    R = lambda c: c[None, :].repeat(n, 0)
    c = mix(R(FLANK), R(BACK), (y - Y(360)) / 0.08)                                     # two-tone: reddish saddle over fawn flanks
    c = mix(c, R(WHITE), np.clip((Y(430) - y) / 0.04, 0, 1) * (np.abs(x) < 0.15) * (up < 0.2))   # white belly
    c = mix(c, R(HEAD), np.clip((zz(840) - z) / 0.04, 0, 1))
    c = mix(c, R(LEG), np.clip((Y(480) - y) / 0.06, 0, 1) * (np.abs(x) > 0.05))
    stripe = (np.abs(z - zz(398)) < 0.012) & (y > Y(420)) & (y < Y(320)) & (np.abs(x) > 0.05)   # black stripe down each haunch
    c = np.where(stripe[:, None], R(BLACK), c)
    c = np.where(((z > zz(392)) & (y > Y(380)) & (np.abs(x) < 0.06))[:, None], R(WHITE), c)          # white under the tail ...
    c = np.where(((z > zz(392)) & (y > Y(330)) & (np.abs(x) < 0.015))[:, None], R(BLACK), c)         # ... and the black tail line
    tuft = (y < Y(660)) & (y > Y(690)) & (np.abs(x) > 0.07) & (z > zz(470)); c = np.where(tuft[:, None], R(BLACK), c)   # hind-fetlock tufts
    c = np.where((y < Y(714))[:, None], R(BLACK), c)                                                    # hooves
    horn = np.zeros(n, bool)                                                                             # near a horn segment (not the ears)
    for a, b in HORN_SEGS:
        ab = b - a; t = np.clip(((P - a) @ ab) / (ab @ ab), 0, 1); horn |= np.linalg.norm(P - (a + t[:, None] * ab), axis=1) < 0.03
    c = np.where(horn[:, None], R(HORN), c)
    c = np.where((z < zz(932))[:, None], R(BLACK), c)                                                   # nose
    for e in EYES:
        d = np.linalg.norm(P - e, axis=1); c = np.where((d < 0.014)[:, None], R(EYE), c)
    return c

ungulate.install(globals())
# spine, hind_c, fore_c, lift, pitch: fitted by tools/animal_tune.py 2026-11-05 (body drop held to 4 cm walking, 15 cm galloping):
#   walk worst IK miss 3.2 mm; gallop 0.0 mm. Volume check: 79 L -> 32-40 kg (0.40-0.51 kg/L; a slender antelope: kept at the specimen median).
FIT = {"walk": (0.014, 0.371, -0.248, -0.040, 7.5), "run": (0.010, 0.266, -0.121, -0.150, 5.9)}
CLIPS = ungulate.clips(globals())
