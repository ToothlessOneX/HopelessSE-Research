"""Spotted hyena (Crocuta crocuta), for tools/animal_body.py (2026-11-05).
SIZES: museum specimens (iDigBio / Arctos adults, n 2 only: weak): total length 1303 mm, tail 225 mm -> head and body 1.08 m; 38.6 kg.
-> head and body 1.16 m (set by the photo scale below), 40 kg (GAME CHOICE between the specimens' 38.6 kg and the volume check: 85 L -> 34-43 kg).
SHAPE AND POSE measured off a reference photo: "Spotted Hyena (Crocuta crocuta) walking to the waterhole.jpg" (Wikimedia Commons,
Bernard Dupont, CC BY-SA 2.0; 1280 x 853 px), walking side-on facing LEFT (zz = (x - X0) * PX). Scale 0.0013 m/px (GAME CHOICE:
nose x 231 to rump rear x 1122 = 891 px -> 1.16 m; the shoulder row 105 over the paws at row 678 -> 0.75 m). Measured points (grid
read and the canvas luminance profile): nose 231/283, eye 310/220, ear tip 409/130, crown 398/189, throat 419/304, shoulder 692/105,
rump 1069/231, rump rear 1122/335, belly 881/451, tail down to 1149/503; fore paws 503/671 and 692/681, hind paws 839/675 and
1174/671. The high shoulders and low rump are the hyena's shape. Legs stood square (GAME CHOICE) on the photo's joint heights.
COAT sampled in the browser (luminance percentiles of boxes): body p85 82/78/69, spots p10 46/43/34, sandy mane 175/145/111 (median of
a box on the crest), dark muzzle 39/42/42. Belly a little paler: GAME CHOICE.
GAITS: tools/animals/ungulate.py (walk at Froude 0.15: GAME CHOICE; H&T preferred gallop of 40 kg). Idle: standing, sniffing.
"""
import math, sys, os
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from animal_body import rot_x, rot_y, rot_z
import ungulate

NAME = "Hyena"
SOURCES = ["iDigBio / Arctos specimen measurements (Crocuta crocuta, n 2)", "SANBI Red List: Crocuta crocuta",
           "Wikimedia Commons: Spotted Hyena (Crocuta crocuta) walking to the waterhole.jpg (Bernard Dupont, CC BY-SA 2.0)",
           "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
PX = 0.0013; X0 = 680; GROUND = 678; KG = 40.0; WALK_FR = 0.15; TILT = 35.0
GRAZE_NECK, GRAZE_HEAD, GRAZE_CHEST = 40.0, 20.0, 8.0
PHOTO = "https://commons.wikimedia.org/wiki/File:Spotted_Hyena_(Crocuta_crocuta)_walking_to_the_waterhole.jpg"
def zz(x): return (x - X0) * PX
def Y(y): return (GROUND - y) * PX
def P3(x, xpx, ypx): return (x, Y(ypx), zz(xpx))

BOX = ((-0.30, -0.015, -0.70), (0.30, 0.85, 0.75)); GRID = 0.007; SKIN_SIGMA = 0.025
LOD_TRIS = [4000, 1200, 350]; TEX = [1024, 512, 256]; LOD_MIN_M = 25; GLOSS = 0.1

def E(c, r, bone, k=0.04, rot=None): return {"kind": "ell", "c": c, "r": r, "bone": bone, "k": k, "rot": rot}
def Cap(a, b, ra, rb, bone, k=0.03): return {"kind": "cap", "a": a, "b": b, "ra": ra, "rb": rb, "bone": bone, "k": k}

HX, FX = 0.10, 0.10        # leg planes (GAME CHOICE)
SCAP = (660, 150); SHOULDER = (610, 330); ELBOW = (660, 440); CARPUS = (660, 610); FTOE = (630, GROUND)
HIP = (1040, 290); STIFLE = (980, 400); HOCK = (1080, 545); HTOE = (1045, GROUND)
SOLIDS = [
    E(P3(0, 850, 305), (0.15, 0.18, 0.32), "spine", 0.08),            # barrel: belly 451
    E(P3(0, 650, 270), (0.15, 0.22, 0.15), "chest", 0.08),            # high shoulders: top 105
    E(P3(0, 1060, 320), (0.14, 0.14, 0.10), "pelvis", 0.07),          # low rump: top 231, rear 1122
    Cap(P3(0, 630, 230), P3(0, 460, 205), 0.13, 0.10, "neck", 0.05),  # thick neck
    Cap(P3(0, 750, 110), P3(0, 440, 170), 0.03, 0.025, "neck", 0.04), # the crest mane
    E(P3(0, 375, 228), (0.09, 0.09, 0.12), "head", 0.04),             # broad head: crown 398/189
    E(P3(0, 275, 265), (0.05, 0.05, 0.07), "head", 0.02),             # muzzle: nose 231/283
    Cap(P3(0, 1125, 320), P3(0, 1150, 500), 0.03, 0.04, "tail", 0.015),   # tail with its dark brush
]
for s, x in (("L", 1), ("R", -1)):
    SOLIDS += [E((0.055 * x, Y(155), zz(405)), (0.014, 0.04, 0.035), "ear" + s, 0.01, rot_z(math.radians(-15 * x))),   # round ears
               Cap(P3(FX * x, *SCAP), P3(FX * x, *SHOULDER), 0.06, 0.08, "upper" + s, 0.05),
               Cap(P3(FX * x, *SHOULDER), P3(FX * x, *ELBOW), 0.08, 0.06, "fore" + s, 0.03),
               Cap(P3(FX * x, *ELBOW), P3(FX * x, *CARPUS), 0.05, 0.035, "fore" + s, 0.015),
               Cap(P3(FX * x, *CARPUS), P3(FX * x, FTOE[0] + 5, FTOE[1] - 10), 0.035, 0.035, "cannonF" + s, 0.01),
               Cap(P3(HX * x, *HIP), P3(HX * x, *STIFLE), 0.09, 0.06, "thigh" + s, 0.04),
               Cap(P3(HX * x, *STIFLE), P3(HX * x, *HOCK), 0.05, 0.03, "gaskin" + s, 0.015),
               Cap(P3(HX * x, *HOCK), P3(HX * x, HTOE[0] + 5, HTOE[1] - 10), 0.03, 0.032, "cannonH" + s, 0.01)]

BONES = [("root", None, (0, 0, 0)), ("pelvis", "root", P3(0, 1040, 290)), ("spine", "pelvis", P3(0, 850, 260)), ("chest", "spine", P3(0, 680, 240)),
         ("neck", "chest", P3(0, 620, 220)), ("head", "neck", P3(0, 450, 205)), ("tail", "pelvis", P3(0, 1120, 300))]
for s, x in (("L", 1), ("R", -1)):
    BONES += [("ear" + s, "head", (0.055 * x, Y(175), zz(405))),
              ("thigh" + s, "pelvis", P3(HX * x, *HIP)), ("gaskin" + s, "thigh" + s, P3(HX * x, *STIFLE)), ("cannonH" + s, "gaskin" + s, P3(HX * x, *HOCK)),
              ("upper" + s, "chest", P3(FX * x, *SCAP)), ("fore" + s, "upper" + s, P3(FX * x, *SHOULDER)), ("cannonF" + s, "fore" + s, P3(FX * x, *CARPUS))]
HTOEP = {s: P3(HX * x, *HTOE) for s, x in (("L", 1), ("R", -1))}; FTOEP = {s: P3(FX * x, *FTOE) for s, x in (("L", 1), ("R", -1))}

# ------------------------------------------------------------------ coat
def mix(a, b, t): return a + (b - a) * np.clip(t, 0, 1)[:, None]
def C(r, g, b): return np.array([r, g, b], np.float32) / 255
GROUNDC, SPOT, MANE, MUZZLE, BELLY, EYE = (C(82, 78, 69), C(46, 43, 34), C(175, 145, 111), C(39, 42, 42), C(105, 98, 86), C(15, 12, 10))
EYES = [np.array((0.06 * x, Y(220), zz(310))) for x in (1, -1)]
def _h(i, j, k, seed):
    h = (i * 73856093) ^ (j * 19349663) ^ (k * 83492791) ^ (seed * 2654435761); h = (h ^ (h >> 13)) * 1274126177; return ((h ^ (h >> 16)) & 0xFFFF) / 65535.0
def cells(P, cell):
    q = np.floor(P / cell).astype(np.int64); best = np.full(len(P), 9.0)
    for di in (-1, 0, 1):
        for dj in (-1, 0, 1):
            for dk in (-1, 0, 1):
                i, j, k = q[:, 0] + di, q[:, 1] + dj, q[:, 2] + dk
                c = np.stack([i + _h(i, j, k, 1), j + _h(i, j, k, 2), k + _h(i, j, k, 3)], 1) * cell
                best = np.minimum(best, np.linalg.norm(P - c, axis=1) / cell)
    return best
def colour(P, N):
    n = len(P); x, y, z = P[:, 0], P[:, 1], P[:, 2]; up = N[:, 1]
    R = lambda c: c[None, :].repeat(n, 0)
    c = mix(R(BELLY), R(GROUNDC), (up + 0.4) / 0.4)
    spots = (cells(P, 0.045) < 0.33) & (z > zz(560)) & (z < zz(1110))                   # round dark spots on the body and legs
    c = np.where(spots[:, None], R(SPOT), c)
    mane = (y > Y(200)) & (z > zz(430)) & (z < zz(790)) & (np.abs(x) < 0.05); c = mix(c, R(MANE), mane * 0.8)
    c = mix(c, R(MUZZLE), np.clip((zz(330) - z) / 0.05, 0, 1))
    c = np.where(((z > zz(1115)) & (y < Y(440)))[:, None], R(SPOT), c)                        # dark tail brush
    for e in EYES:
        d = np.linalg.norm(P - e, axis=1); c = np.where((d < 0.014)[:, None], R(EYE), c)
    return c

ungulate.install(globals())
# spine, hind_c, fore_c, lift, pitch: fitted by tools/animal_tune.py 2026-11-05 (body drop held to 4 cm walking, 15 cm galloping):
#   walk worst IK miss 0.0 mm; gallop 17.6 mm.
FIT = {"walk": (0.010, 0.408, -0.047, -0.030, 2.4), "run": (0.008, 0.417, 0.023, -0.150, 6.8)}
CLIPS = ungulate.clips(globals())
