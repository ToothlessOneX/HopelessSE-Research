"""Collared peccary (Pecari tajacu), for tools/animal_body.py (2026-11-05).
SIZES (Ultimate Ungulate, Pecari tajacu): 14-31 kg, head-body 80-105 cm, shoulder 30-50 cm, tail 2-4.5 cm, groups 2-20.
No museum measurements (iDigBio: no adult records with sizes). -> head-body 0.80 m so the withers stay inside 30-50 cm (GAME CHOICE;
the photo's mane stands up), 20 kg (GAME CHOICE inside the range; volume check below).
SHAPE AND POSE measured off a reference photo: "Collared Peccary crossing the road (cropped).jpg" (Wikimedia Commons, Alan Vernon,
CC BY 2.0; 499 x 398 px), walking side-on facing RIGHT (zz = (X0 - x) * PX). Scale: nose (x 459) to rump rear (x 38) = 421 px for
0.80 m -> 0.0019 m/px; withers about row 75 over the hooves at row 343 -> 0.51 m. Measured points (grid read): nose 459/230,
eye 427/197, ear tip 417/94, back 152/61, rump 61/106, rump rear 38/197, belly 227/250, throat 386/258. Legs short and hidden to the
belly in the coat; joints on the photo's leg lines, stood square (GAME CHOICE).
COAT sampled in the browser (median boxes; bright sun): back 191/167/131, side 187/156/111, head 97/63/32, legs 90/66/43, snout
44/22/13; dark grizzled hairs and the pale collar band over the shoulder (photo; colours GAME CHOICE).
GAITS: tools/animals/ungulate.py (walk at Froude 0.15: GAME CHOICE, a brisk trotting walk; H&T preferred gallop of 20 kg).
Idle: standing, rooting with the snout down (GAME CHOICE).
"""
import math, sys, os
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from animal_body import rot_x, rot_y, rot_z
import ungulate

NAME = "Peccary"
SOURCES = ["Ultimate Ungulate: Pecari tajacu", "Wikimedia Commons: Collared Peccary crossing the road (cropped).jpg (Alan Vernon, CC BY 2.0)",
           "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
PX = 0.0019; X0 = 250; GROUND = 343; KG = 20.0; WALK_FR = 0.15; TILT = 40.0
GRAZE_NECK, GRAZE_HEAD, GRAZE_CHEST = 30.0, 30.0, 6.0
PHOTO = "https://commons.wikimedia.org/wiki/File:Collared_Peccary_crossing_the_road_(cropped).jpg"
def zz(x): return (X0 - x) * PX
def Y(y): return (GROUND - y) * PX
def P3(x, xpx, ypx): return (x, Y(ypx), zz(xpx))

BOX = ((-0.20, -0.01, -0.50), (0.20, 0.60, 0.50)); GRID = 0.005; SKIN_SIGMA = 0.02
LOD_TRIS = [3000, 900, 280]; TEX = [512, 256, 128]; LOD_MIN_M = 20; GLOSS = 0.1

def E(c, r, bone, k=0.03, rot=None): return {"kind": "ell", "c": c, "r": r, "bone": bone, "k": k, "rot": rot}
def Cap(a, b, ra, rb, bone, k=0.02): return {"kind": "cap", "a": a, "b": b, "ra": ra, "rb": rb, "bone": bone, "k": k}

HX, FX = 0.07, 0.065       # leg planes (GAME CHOICE)
SCAP = (330, 110); SHOULDER = (355, 200); ELBOW = (320, 245); CARPUS = (325, 300); FTOE = (330, GROUND)
HIP = (90, 150); STIFLE = (125, 230); HOCK = (85, 290); HTOE = (95, GROUND)
SOLIDS = [
    E(P3(0, 215, 158), (0.13, 0.185, 0.33), "spine", 0.06),           # body: back 61, belly 250, rump rear 38
    E(P3(0, 330, 165), (0.12, 0.17, 0.12), "chest", 0.05),            # shoulders and chest
    E(P3(0, 85, 170), (0.12, 0.16, 0.10), "pelvis", 0.05),            # haunch
    E(P3(0, 395, 175), (0.075, 0.09, 0.13), "head", 0.03, rot_x(math.radians(-40))),   # wedge head: ears 417/94 -> nose 459/230
    E(P3(0, 449, 222), (0.035, 0.035, 0.035), "head", 0.015),         # snout disc
    E(P3(0, 40, 175), (0.02, 0.03, 0.02), "tail", 0.01),              # tail 2-4.5 cm
]
for s, x in (("L", 1), ("R", -1)):
    SOLIDS += [E((0.045 * x, Y(112), zz(412)), (0.012, 0.035, 0.022), "ear" + s, 0.01, rot_z(math.radians(-20 * x))),   # outline check: was floating 4 px over the head
               Cap(P3(FX * x, *SCAP), P3(FX * x, *SHOULDER), 0.03, 0.045, "upper" + s, 0.03),
               Cap(P3(FX * x, *SHOULDER), P3(FX * x, *ELBOW), 0.045, 0.035, "fore" + s, 0.02),
               Cap(P3(FX * x, *ELBOW), P3(FX * x, *CARPUS), 0.03, 0.02, "fore" + s, 0.01),
               Cap(P3(FX * x, *CARPUS), P3(FX * x, FTOE[0] + 3, FTOE[1] - 5), 0.018, 0.015, "cannonF" + s, 0.006),
               Cap(P3(HX * x, *HIP), P3(HX * x, *STIFLE), 0.06, 0.04, "thigh" + s, 0.03),
               Cap(P3(HX * x, *STIFLE), P3(HX * x, *HOCK), 0.035, 0.022, "gaskin" + s, 0.01),
               Cap(P3(HX * x, *HOCK), P3(HX * x, HTOE[0] + 3, HTOE[1] - 5), 0.018, 0.015, "cannonH" + s, 0.006)]

BONES = [("root", None, (0, 0, 0)), ("pelvis", "root", P3(0, 95, 150)), ("spine", "pelvis", P3(0, 215, 150)), ("chest", "spine", P3(0, 320, 150)),
         ("neck", "chest", P3(0, 360, 150)), ("head", "neck", P3(0, 375, 140)), ("tail", "pelvis", P3(0, 42, 165))]
for s, x in (("L", 1), ("R", -1)):
    BONES += [("ear" + s, "head", (0.045 * x, Y(118), zz(410))),
              ("thigh" + s, "pelvis", P3(HX * x, *HIP)), ("gaskin" + s, "thigh" + s, P3(HX * x, *STIFLE)), ("cannonH" + s, "gaskin" + s, P3(HX * x, *HOCK)),
              ("upper" + s, "chest", P3(FX * x, *SCAP)), ("fore" + s, "upper" + s, P3(FX * x, *SHOULDER)), ("cannonF" + s, "fore" + s, P3(FX * x, *CARPUS))]
HTOEP = {s: P3(HX * x, *HTOE) for s, x in (("L", 1), ("R", -1))}; FTOEP = {s: P3(FX * x, *FTOE) for s, x in (("L", 1), ("R", -1))}

# ------------------------------------------------------------------ coat
def _hash(i, j, k):
    h = (i * 73856093) ^ (j * 19349663) ^ (k * 83492791); h = (h ^ (h >> 13)) * 1274126177; return ((h ^ (h >> 16)) & 0xFFFF) / 65535.0
def noise(P, cell):
    q = np.floor(P / cell).astype(np.int64); return _hash(q[:, 0], q[:, 1], q[:, 2])
def mix(a, b, t): return a + (b - a) * np.clip(t, 0, 1)[:, None]
def C(r, g, b): return np.array([r, g, b], np.float32) / 255
BACK, SIDE, DARK, COLLAR, HEAD, LEG, SNOUT, EYE = (C(191, 167, 131), C(187, 156, 111), C(80, 62, 45), C(220, 205, 175), C(97, 63, 32),
    C(90, 66, 43), C(44, 22, 13), C(10, 8, 8))
EYES = [np.array((0.05 * x, Y(197), zz(427))) for x in (1, -1)]
def colour(P, N):
    n = len(P); x, y, z = P[:, 0], P[:, 1], P[:, 2]; up = N[:, 1]
    R = lambda c: c[None, :].repeat(n, 0); full = lambda v: np.full(n, v)
    c = mix(R(SIDE), R(BACK), up / 0.6)
    c = mix(c, R(DARK), np.where(noise(P, 0.005) < 0.5, 0.62, 0.42))                                     # grizzled: dark-tipped hairs (preview: too pale; the sunlit photo median is brighter than the animal in shade)
    band = np.clip(1.5 - np.abs(z - zz(262) + (y - Y(150)) * 0.35) / 0.03, 0, 1) * (y > Y(250))          # pale collar over the shoulder (preview: was a thin line)
    c = mix(c, R(COLLAR), band * 0.6)
    c = mix(c, R(HEAD), np.clip((zz(370) - z) / 0.05, 0, 1))
    c = mix(c, R(LEG), np.clip((Y(255) - y) / 0.05, 0, 1) * (np.abs(x) > 0.03))
    c = np.where((z < zz(452))[:, None], R(SNOUT), c)
    c = np.where((y < Y(336))[:, None], R(SNOUT), c)                                                     # hooves
    for e in EYES:
        d = np.linalg.norm(P - e, axis=1); c = np.where((d < 0.009)[:, None], R(EYE), c)
    return c

ungulate.install(globals())
# spine, hind_c, fore_c, lift, pitch: fitted by tools/animal_tune.py 2026-11-05 (body drop held to 3 cm walking, 8 cm galloping):
#   walk worst IK miss 0.0 mm; gallop 52.9 mm (short legs, a 1.9 m stride). Volume check: 46 L -> 18-23 kg (0.40-0.51 kg/L).
FIT = {"walk": (0.001, 0.322, -0.151, -0.029, 5.2), "run": (0.0, 0.292, -0.129, -0.080, 3.2)}
CLIPS = ungulate.clips(globals())
