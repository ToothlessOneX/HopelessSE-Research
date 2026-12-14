"""American black bear (Ursus americanus), adult female, for tools/animal_body.py (2026-11-05).
SIZES: "Head and body length 150-180 cm, tail about 12 cm, mass about 90-140 kg for females, 115-270 kg for males" (Nowak 1991, as
given by Encyclopedia of Puget Sound, Ursus americanus); females shoulder 0.75-0.94 m (dimensions.com, secondary) -> a female, head and
body 1.5 m, 120 kg (GAME CHOICE inside the ranges; volume check: 324 L -> 130-165 kg at the moose/caribou 0.40-0.51 kg/L).
SHAPE AND POSE measured off a reference photo: "Jasper-Bear-Hunt-38.jpg" (Wikimedia Commons, Dwayne Reilander, CC BY-SA 4.0; 1280 px),
a black bear walking side-on facing RIGHT (zz = (X0 - x) * PX). Scale: nose (x 1181) to rump rear (x 110) = 1071 px for 1.5 m ->
0.0014 m/px; check: shoulder hump row 90 over the paws at row 743 -> 0.91 m (females 0.75-0.94 m). Measured points (grid read):
nose 1181/269, eye 1110/205, ear tip 1056/75, hump 711/90, back 86-97, rump rear 110-134/431, belly 539/560, chest front 948/388.
Legs are hidden in the fur; joints read on the photo's leg lines and stood square (GAME CHOICE): plantigrade, the heel and wrist near
the ground, hind foot 0.17 m, fore paw 0.12 m.
COAT sampled in the browser (median boxes): body 23/21/25, back 32/31/35, legs 30/26/28, head 31/25/27, brown muzzle 112/83/63.
GAITS: tools/animals/ungulate.py (lateral-sequence walk; walk at Froude 0.15: GAME CHOICE, about 1 m/s; H&T preferred gallop of 100 kg);
the paw rolls 40 deg over a stance (heel lifts: GAME CHOICE). Idle: standing, nose down, sniffing (GAME CHOICE).
"""
import math, sys, os
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from animal_body import rot_x, rot_y, rot_z
import ungulate

NAME = "BlackBear"
SOURCES = ["Wikimedia Commons: Jasper-Bear-Hunt-38.jpg (Dwayne Reilander, CC BY-SA 4.0)", "Nowak 1991 via Encyclopedia of Puget Sound",
           "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
PX = 0.0014; X0 = 640; GROUND = 743; KG = 120.0; WALK_FR = 0.15; TILT = 40.0
GRAZE_NECK, GRAZE_HEAD, GRAZE_CHEST = 45.0, 25.0, 8.0
PHOTO = "https://commons.wikimedia.org/wiki/File:Jasper-Bear-Hunt-38.jpg"
def zz(x): return (X0 - x) * PX
def Y(y): return (GROUND - y) * PX
def P3(x, xpx, ypx): return (x, Y(ypx), zz(xpx))

BOX = ((-0.40, -0.02, -0.85), (0.40, 1.05, 0.85)); GRID = 0.008; SKIN_SIGMA = 0.035
LOD_TRIS = [4000, 1200, 350]; TEX = [1024, 512, 256]; LOD_MIN_M = 30; GLOSS = 0.1

def E(c, r, bone, k=0.05, rot=None): return {"kind": "ell", "c": c, "r": r, "bone": bone, "k": k, "rot": rot}
def Cap(a, b, ra, rb, bone, k=0.04): return {"kind": "cap", "a": a, "b": b, "ra": ra, "rb": rb, "bone": bone, "k": k}

HX, FX = 0.15, 0.14        # leg planes (GAME CHOICE: a broad animal)
SCAP = (770, 140); SHOULDER = (850, 370); ELBOW = (740, 490); CARPUS = (765, 705); FTOE = (850, GROUND)
HIP = (270, 290); STIFLE = (330, 500); HOCK = (215, 705); HTOE = (335, GROUND)
SOLIDS = [
    E(P3(0, 520, 330), (0.26, 0.33, 0.52), "spine", 0.10),            # barrel: back 95, belly 560
    E(P3(0, 790, 300), (0.25, 0.30, 0.22), "chest", 0.10),            # shoulders and hump (hump 711/90), chest front 948
    E(P3(0, 280, 320), (0.24, 0.30, 0.20), "pelvis", 0.10),           # haunch: rump rear 110-134
    Cap(P3(0, 880, 300), P3(0, 1010, 210), 0.21, 0.15, "neck", 0.08), # thick neck
    E(P3(0, 1050, 195), (0.13, 0.12, 0.15), "head", 0.05, rot_x(math.radians(-25))),
    E(P3(0, 1140, 248), (0.06, 0.06, 0.08), "head", 0.03, rot_x(math.radians(-25))),   # muzzle: nose 1181/269
    E(P3(0, 125, 300), (0.04, 0.05, 0.04), "tail", 0.02),             # tail about 12 cm
]
for s, x in (("L", 1), ("R", -1)):
    SOLIDS += [E((0.08 * x, Y(95), zz(1050)), (0.02, 0.045, 0.04), "ear" + s, 0.015, rot_z(math.radians(-20 * x))),   # round ears, tip 1056/75
               Cap(P3(FX * x, *SCAP), P3(FX * x, *SHOULDER), 0.08, 0.10, "upper" + s, 0.06),
               Cap(P3(FX * x, *SHOULDER), P3(FX * x, *ELBOW), 0.11, 0.10, "fore" + s, 0.06),
               Cap(P3(FX * x, *ELBOW), P3(FX * x, *CARPUS), 0.10, 0.075, "fore" + s, 0.04),
               E(P3(FX * x, 805, 728), (0.065, 0.035, 0.08), "cannonF" + s, 0.02),          # fore paw
               Cap(P3(HX * x, *HIP), P3(HX * x, *STIFLE), 0.15, 0.10, "thigh" + s, 0.07),
               Cap(P3(HX * x, *STIFLE), P3(HX * x, *HOCK), 0.10, 0.07, "gaskin" + s, 0.04),
               E(P3(HX * x, 275, 728), (0.06, 0.035, 0.10), "cannonH" + s, 0.02)]          # hind foot, heel to toe

BONES = [("root", None, (0, 0, 0)), ("pelvis", "root", P3(0, 280, 300)), ("spine", "pelvis", P3(0, 520, 300)), ("chest", "spine", P3(0, 760, 300)),
         ("neck", "chest", P3(0, 880, 300)), ("head", "neck", P3(0, 1010, 200)), ("tail", "pelvis", P3(0, 130, 300))]
for s, x in (("L", 1), ("R", -1)):
    BONES += [("ear" + s, "head", (0.08 * x, Y(110), zz(1045))),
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
BODY, BACK, LEG, HEAD, MUZZLE, NOSE, EYE, CLAW = (C(23, 21, 25), C(32, 31, 35), C(30, 26, 28), C(31, 25, 27), C(112, 83, 63), C(15, 12, 12),
    C(20, 14, 10), C(90, 85, 75))
EYES = [np.array((0.065 * x, Y(205), zz(1110))) for x in (1, -1)]
def colour(P, N):
    n = len(P); x, y, z = P[:, 0], P[:, 1], P[:, 2]; up = N[:, 1]
    R = lambda c: c[None, :].repeat(n, 0)
    c = mix(R(BODY), R(BACK), up / 0.6)                                                        # glossy back catches more light
    c = mix(c, R(BACK), (noise(P, 0.02) < 0.3) * 0.5)
    c = mix(c, R(MUZZLE), np.clip((zz(1110) - z) / 0.04, 0, 1))                                # brown muzzle, blended in
    c = np.where((z < zz(1172))[:, None], R(NOSE), c)
    c = np.where(((y < Y(735)) & (np.abs(x) > 0.08) & ((z < zz(890)) | ((z < zz(340)) & (z > zz(370)))))[:, None], R(CLAW), c)   # claws at the paw fronts
    for e in EYES:
        d = np.linalg.norm(P - e, axis=1); c = np.where((d < 0.012)[:, None], R(EYE), c)
    return c

ungulate.install(globals())
# spine, hind_c, fore_c, lift, pitch: fitted by tools/animal_tune.py 2026-11-05 (body drop held to 5 cm walking, 15 cm galloping):
#   walk worst IK miss 0.0 mm; gallop 66.6 mm (a 3.5 m stride on 0.64 m hips: the paws slide a little)
FIT = {"walk": (0.001, 0.474, -0.293, -0.048, 5.2), "run": (0.007, 0.386, -0.164, -0.149, 5.9)}
CLIPS = ungulate.clips(globals())
