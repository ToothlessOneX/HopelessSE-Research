"""Ocelot (Leopardus pardalis), for tools/animal_body.py (2026-11-05).
SIZES: museum specimens (iDigBio / Arctos adults, n 5): total length 1070 mm (951-1150), tail 320 mm, hind foot 157, ear 62 -> head
and body 750 mm; mass 8-15.1 kg (IUCN Cat Specialist Group, ocelot), one specimen 8.3 kg -> 10 kg (GAME CHOICE inside the range).
SHAPE AND POSE measured off a reference photo: "Leopardus pardalis-- Ocelot (27328421953).jpg" (Wikimedia Commons, Dick Culbert,
CC BY 2.0; 900 x 776 px), standing side-on facing RIGHT (zz = (X0 - x) * PX), head turned a little to the camera. Scale: nose
(x 785) to rump rear (x 120) = 665 px for 0.75 m -> 0.00113 m/px; check: shoulder top row 292 over the fore paws at row 676 ->
0.43 m. Measured points (grid read): eye 750/349, ear tips 819/269 and 716/252, crown 779/281, back 344/246, shoulder top 641/292,
rump 172/218, rump rear 120/263, belly 378/481, chest bottom 596/481, tail hanging from 120/240 to 46/401; fore leg elbow 596/493,
carpus 584/619, paw 619/676; hind hip 183/344, hock 149/538, paw 229/630 (on a rise: stood level at row 676, GAME CHOICE).
The head is set straight forward (GAME CHOICE; the photo's is turned).
COAT sampled in the browser (luminance percentiles of boxes): flank ground p50-p70 158/134/108-195/174/181, rosettes p15 29/20/21,
pale belly and legs p92 219/215/206, head p50 198/179/147. Rosette pattern: open dark rings with darker tawny centres on the body,
solid spots on the legs and head, rings on the tail (photo; the layout is procedural, GAME CHOICE).
GAITS: tools/animals/ungulate.py (lateral-sequence walk at Froude 0.15, GAME CHOICE; H&T preferred gallop of 10 kg); the paw rolls
30 deg over a stance. Idle: standing, sniffing the ground (GAME CHOICE).
"""
import math, sys, os
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from animal_body import rot_x, rot_y, rot_z
import ungulate

NAME = "Ocelot"
SOURCES = ["iDigBio / Arctos specimen measurements (Leopardus pardalis)", "IUCN SSC Cat Specialist Group: ocelot",
           "Wikimedia Commons: Leopardus pardalis-- Ocelot (27328421953).jpg (Dick Culbert, CC BY 2.0)", "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
PX = 0.00113; X0 = 450; GROUND = 676; KG = 10.0; WALK_FR = 0.15; TILT = 30.0
GRAZE_NECK, GRAZE_HEAD, GRAZE_CHEST = 35.0, 20.0, 6.0
PHOTO = "https://commons.wikimedia.org/wiki/File:Leopardus_pardalis--_Ocelot_(27328421953).jpg"
def zz(x): return (X0 - x) * PX
def Y(y): return (GROUND - y) * PX
def P3(x, xpx, ypx): return (x, Y(ypx), zz(xpx))

BOX = ((-0.15, -0.01, -0.50), (0.15, 0.55, 0.55)); GRID = 0.004; SKIN_SIGMA = 0.012
LOD_TRIS = [3000, 900, 280]; TEX = [512, 256, 128]; LOD_MIN_M = 18; GLOSS = 0.12

def E(c, r, bone, k=0.02, rot=None): return {"kind": "ell", "c": c, "r": r, "bone": bone, "k": k, "rot": rot}
def Cap(a, b, ra, rb, bone, k=0.015): return {"kind": "cap", "a": a, "b": b, "ra": ra, "rb": rb, "bone": bone, "k": k}

HX, FX = 0.055, 0.05       # leg planes (GAME CHOICE)
SCAP = (600, 300); SHOULDER = (622, 410); ELBOW = (592, 495); CARPUS = (588, 625); FTOE = (618, GROUND)
HIP = (190, 340); STIFLE = (250, 455); HOCK = (165, 570); HTOE = (220, GROUND)
SOLIDS = [
    E(P3(0, 370, 365), (0.09, 0.13, 0.27), "spine", 0.04),            # body: back 246, belly 481
    E(P3(0, 570, 385), (0.085, 0.12, 0.09), "chest", 0.04),           # chest: bottom 596/481
    E(P3(0, 180, 330), (0.085, 0.12, 0.08), "pelvis", 0.04),          # haunch: rump rear 120
    Cap(P3(0, 600, 350), P3(0, 705, 325), 0.07, 0.052, "neck", 0.03),
    E(P3(0, 755, 318), (0.055, 0.05, 0.052), "head", 0.02),           # round head (crown 779/281); preview: was too long, shortened to ~12 cm
    E(P3(0, 800, 333), (0.028, 0.026, 0.026), "head", 0.012),         # muzzle (set forward: GAME CHOICE)
    Cap(P3(0, 120, 245), P3(0, 72, 365), 0.024, 0.02, "tail", 0.01),  # tail hanging (320 mm)
    Cap(P3(0, 72, 365), P3(0, 50, 500), 0.02, 0.016, "tail", 0.01),
]
for s, x in (("L", 1), ("R", -1)):
    SOLIDS += [E((0.036 * x, Y(270), zz(750)), (0.011, 0.032, 0.025), "ear" + s, 0.008, rot_z(math.radians(-15 * x))),   # ear 62 mm
               Cap(P3(FX * x, *SCAP), P3(FX * x, *SHOULDER), 0.03, 0.04, "upper" + s, 0.025),
               Cap(P3(FX * x, *SHOULDER), P3(FX * x, *ELBOW), 0.04, 0.032, "fore" + s, 0.015),
               Cap(P3(FX * x, *ELBOW), P3(FX * x, *CARPUS), 0.03, 0.022, "fore" + s, 0.01),
               Cap(P3(FX * x, *CARPUS), P3(FX * x, FTOE[0] - 5, FTOE[1] - 8), 0.022, 0.024, "cannonF" + s, 0.008),   # broad fore paw
               Cap(P3(HX * x, *HIP), P3(HX * x, *STIFLE), 0.05, 0.035, "thigh" + s, 0.02),
               Cap(P3(HX * x, *STIFLE), P3(HX * x, *HOCK), 0.03, 0.02, "gaskin" + s, 0.01),
               Cap(P3(HX * x, *HOCK), P3(HX * x, HTOE[0] - 5, HTOE[1] - 8), 0.016, 0.02, "cannonH" + s, 0.008)]

BONES = [("root", None, (0, 0, 0)), ("pelvis", "root", P3(0, 190, 320)), ("spine", "pelvis", P3(0, 370, 330)), ("chest", "spine", P3(0, 560, 340)),
         ("neck", "chest", P3(0, 610, 340)), ("head", "neck", P3(0, 730, 320)), ("tail", "pelvis", P3(0, 122, 245))]
for s, x in (("L", 1), ("R", -1)):
    BONES += [("ear" + s, "head", (0.036 * x, Y(290), zz(748))),
              ("thigh" + s, "pelvis", P3(HX * x, *HIP)), ("gaskin" + s, "thigh" + s, P3(HX * x, *STIFLE)), ("cannonH" + s, "gaskin" + s, P3(HX * x, *HOCK)),
              ("upper" + s, "chest", P3(FX * x, *SCAP)), ("fore" + s, "upper" + s, P3(FX * x, *SHOULDER)), ("cannonF" + s, "fore" + s, P3(FX * x, *CARPUS))]
HTOEP = {s: P3(HX * x, *HTOE) for s, x in (("L", 1), ("R", -1))}; FTOEP = {s: P3(FX * x, *FTOE) for s, x in (("L", 1), ("R", -1))}

# ------------------------------------------------------------------ coat
def mix(a, b, t): return a + (b - a) * np.clip(t, 0, 1)[:, None]
def C(r, g, b): return np.array([r, g, b], np.float32) / 255
TAWNY, SPOTC, PALE, HEAD, CENTRE, NOSE, EYE = (C(176, 150, 112), C(29, 20, 21), C(219, 215, 206), C(198, 179, 147), C(150, 115, 75),
    C(198, 143, 146), C(70, 75, 40))
EYES = [np.array((0.042 * x, Y(325), zz(782))) for x in (1, -1)]
def _h(i, j, k, seed):
    h = (i * 73856093) ^ (j * 19349663) ^ (k * 83492791) ^ (seed * 2654435761); h = (h ^ (h >> 13)) * 1274126177; return ((h ^ (h >> 16)) & 0xFFFF) / 65535.0
def cells(P, cell):
    """distance to the nearest jittered cell centre, in cell units (a 3-D Worley field)."""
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
    c = mix(R(PALE), R(TAWNY), (up + 0.35) / 0.4)                                   # pale belly and inner legs, tawny back and flanks
    d = cells(P * np.array([1.0, 1.0, 0.6]), 0.035)                                  # rosettes stretched along the body (photo)
    body = (z > zz(640)) & (z < zz(140)) & (y > Y(500))
    c = np.where((body & (d < 0.32))[:, None], mix(c, R(CENTRE), np.full(n, 0.7)), c)            # darker centres
    c = np.where((body & (d >= 0.32) & (d < 0.52))[:, None], R(SPOTC), c)                         # open dark rings
    small = cells(P, 0.016)
    c = np.where(((~body) & (small < 0.36))[:, None], R(SPOTC), c)                                # solid spots: legs, head, tail
    c = mix(c, R(HEAD), np.clip((zz(715) - z) / 0.02, 0, 1) * (small >= 0.36))
    c = np.where((z < zz(822))[:, None], R(NOSE), c)
    for e in EYES:
        dd = np.linalg.norm(P - e, axis=1); c = np.where((dd < 0.011)[:, None], R(EYE), c); c = np.where((dd < 0.005)[:, None], R(SPOTC), c)
    return c

ungulate.install(globals())
# spine, hind_c, fore_c, lift, pitch: fitted by tools/animal_tune.py 2026-11-05 (body drop held to 3 cm walking, 7 cm galloping):
#   walk worst IK miss 0.0 mm; gallop 32.1 mm. Volume check: 24 L -> 9.6-12 kg (0.40-0.51 kg/L).
FIT = {"walk": (0.001, 0.288, -0.189, -0.029, 5.2), "run": (0.003, 0.238, -0.174, -0.070, 1.1)}
CLIPS = ungulate.clips(globals())
