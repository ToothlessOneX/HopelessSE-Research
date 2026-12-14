"""Roosevelt elk (Cervus canadensis roosevelti), adult cow, for tools/animal_body.py (2026-11-05).
SIZES: cows 261-283 kg (Robb 2001, cited in research/biome_animals.md; secondary) -> 270 kg. Length 2.35 m nose to rump (GAME CHOICE
inside the species' 2.0-2.5 m: 2.2 m gave 371 L, about 170 kg at the caribou/moose 0.40-0.51 kg/L; 2.35 m and a broader barrel -> see the
volume check below).
SHAPE AND POSE measured off a reference photo: "Cervus canadensis 32zz.jpg" (Wikimedia Commons, David J. Stang, CC BY-SA 4.0;
1000 px), a cow walking side-on facing RIGHT (zz = (X0 - x) * PX). Scale: nose (x 737) to rump rear (x 211) = 526 px for 2.35 m ->
0.00447 m/px; check: back row 222 over the hooves at row 540 -> 1.42 m at the withers. Measured points: nose 737/268, eye 674/233,
ear tip 647/162, poll 626/204, back 220-226, rump rear 211/261, belly 411/402, chest front 605/353. Legs (grid read, browser):
hind hip 254/316, stifle 306/376, hock 250/428, hoof 270/540; planted fore leg shoulder-blade top 534/252, point of shoulder
566/356, elbow 486/392, carpus 470/460, hoof 462/540. The rest pose stands square (GAME CHOICE) on those joint heights.
COAT sampled in the browser (median boxes): tan side 186/166/128, dark neck 119/85/58, head 70/39/26, legs 75/45/32, pale rump patch.
GAITS: tools/animals/ungulate.py (walk at Froude 0.10 as the moose and caribou: GAME CHOICE; H&T preferred gallop of 270 kg).
"""
import math, sys, os
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from animal_body import rot_x, rot_y, rot_z
import ungulate

NAME = "RooseveltElk"
SOURCES = ["Wikimedia Commons: Cervus canadensis 32zz.jpg (David J. Stang, CC BY-SA 4.0)", "Robb 2001 (cow mass, secondary)",
           "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
PX = 0.00447; X0 = 470; GROUND = 540; KG = 270.0; WALK_FR = 0.10; TILT = 50.0
GRAZE_NECK, GRAZE_HEAD, GRAZE_CHEST = 70.0, 30.0, 10.0
PHOTO = "https://commons.wikimedia.org/wiki/File:Cervus_canadensis_32zz.jpg"
def zz(x): return (X0 - x) * PX
def Y(y): return (GROUND - y) * PX
def P3(x, xpx, ypx): return (x, Y(ypx), zz(xpx))

BOX = ((-0.42, -0.02, -1.42), (0.42, 1.85, 1.42)); GRID = 0.010; SKIN_SIGMA = 0.035
LOD_TRIS = [4000, 1200, 350]; TEX = [1024, 512, 256]; LOD_MIN_M = 35; GLOSS = 0.15

RS = PX / 0.00418           # the radii below were set at 0.00418 m/px: scaled with the photo scale
def E(c, r, bone, k=0.05, rot=None): return {"kind": "ell", "c": c, "r": tuple(v * RS for v in r), "bone": bone, "k": k * RS, "rot": rot}
def Cap(a, b, ra, rb, bone, k=0.04): return {"kind": "cap", "a": a, "b": b, "ra": ra * RS, "rb": rb * RS, "bone": bone, "k": k * RS}

HX, FX = 0.15, 0.13        # leg planes (GAME CHOICE)
SCAP = (534, 252); SHOULDER = (566, 356); ELBOW = (515, 400); CARPUS = (512, 465); FTOE = (510, GROUND)
HIP = (254, 316); STIFLE = (306, 376); HOCK = (240, 440); HTOE = (245, GROUND)
SOLIDS = [
    E(P3(0, 395, 312), (0.26, 0.38, 0.62), "spine", 0.10),            # barrel: back 222, belly 402 (outline check: raised 2026-11-05)
    E(P3(0, 545, 310), (0.24, 0.37, 0.20), "chest", 0.10),            # chest and shoulders: chest front 605
    E(P3(0, 252, 295), (0.23, 0.30, 0.18), "pelvis", 0.10),           # haunch: rump rear 211
    Cap(P3(0, 548, 285), P3(0, 625, 225), 0.20, 0.12, "neck", 0.07),  # neck (poll 626/204)
    E(P3(0, 683, 236), (0.09, 0.11, 0.27), "head", 0.05, rot_x(math.radians(-30))),   # head: poll 626/204 -> nose 737/268
    E(P3(0, 722, 262), (0.065, 0.07, 0.07), "head", 0.03),            # muzzle
    E(P3(0, 214, 262), (0.04, 0.06, 0.035), "tail", 0.02),            # short tail
]
for s, x in (("L", 1), ("R", -1)):
    SOLIDS += [E((0.06 * x, Y(180), zz(641)), (0.02, 0.075, 0.04), "ear" + s, 0.015, rot_z(math.radians(-25 * x))),   # ear tip 647/162
               Cap(P3(FX * x, *SCAP), P3(FX * x, *SHOULDER), 0.05, 0.07, "upper" + s, 0.05),
               Cap(P3(FX * x, *SHOULDER), P3(FX * x, *ELBOW), 0.08, 0.065, "fore" + s, 0.05),
               Cap(P3(FX * x, *ELBOW), P3(FX * x, *CARPUS), 0.06, 0.042, "fore" + s, 0.02),
               Cap(P3(FX * x, *CARPUS), P3(FX * x, FTOE[0] + 3, FTOE[1] - 10), 0.037, 0.032, "cannonF" + s, 0.012),
               E(P3(FX * x, FTOE[0] + 3, FTOE[1] - 6), (0.045, 0.028, 0.05), "cannonF" + s, 0.012),
               Cap(P3(HX * x, *HIP), P3(HX * x, *STIFLE), 0.13, 0.08, "thigh" + s, 0.06),
               Cap(P3(HX * x, *STIFLE), P3(HX * x, *HOCK), 0.08, 0.05, "gaskin" + s, 0.02),
               Cap(P3(HX * x, *HOCK), P3(HX * x, HTOE[0] + 2, HTOE[1] - 10), 0.04, 0.033, "cannonH" + s, 0.012),
               E(P3(HX * x, HTOE[0] + 4, HTOE[1] - 6), (0.045, 0.028, 0.05), "cannonH" + s, 0.012)]

BONES = [("root", None, (0, 0, 0)), ("pelvis", "root", P3(0, 265, 300)), ("spine", "pelvis", P3(0, 395, 300)), ("chest", "spine", P3(0, 525, 300)),
         ("neck", "chest", P3(0, 570, 290)), ("head", "neck", P3(0, 630, 210)), ("tail", "pelvis", P3(0, 214, 255))]
for s, x in (("L", 1), ("R", -1)):
    BONES += [("ear" + s, "head", (0.055 * x, Y(200), zz(636))),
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
SIDE, BACK, NECK, HEAD, LEG, RUMP, HOOF, NOSE, EYE = (C(186, 166, 128), C(196, 178, 140), C(119, 85, 58), C(92, 55, 36), C(75, 45, 32),
    C(222, 205, 170), C(30, 25, 22), C(25, 20, 18), C(8, 8, 8))
EYES = [np.array((0.08 * x, Y(233), zz(674))) for x in (1, -1)]
def colour(P, N):
    n = len(P); x, y, z = P[:, 0], P[:, 1], P[:, 2]; up = N[:, 1]
    R = lambda c: c[None, :].repeat(n, 0); full = lambda v: np.full(n, v)
    c = mix(R(SIDE), R(BACK), up / 0.6)
    c = np.where((noise(P, 0.02) < 0.25)[:, None], mix(c, R(NECK), full(0.15)), c)
    c = mix(c, R(NECK), np.clip((zz(520) - z) / 0.25, 0, 1))                                  # the dark mane and neck, blended in over 25 cm
    c = mix(c, R(HEAD), np.clip((zz(625) - z) / 0.08, 0, 1))
    c = mix(c, R(LEG), np.clip((Y(395) - y) / 0.15, 0, 1) * (np.abs(x) > 0.05))                 # dark legs, belly line
    c = np.where((z < zz(728))[:, None], R(NOSE), c)
    c = mix(c, R(RUMP), np.clip((z - zz(245)) / 0.08, 0, 1) * (y > Y(390)))                     # pale rump patch
    c = np.where((y < Y(528))[:, None], R(HOOF), c)
    for e in EYES:
        d = np.linalg.norm(P - e, axis=1); c = np.where((d < 0.016)[:, None], R(EYE), c)
    return c

ungulate.install(globals())
# spine, hind_c, fore_c, lift, pitch: fitted by tools/animal_tune.py 2026-11-05 (body drop held to 5 cm walking, 15 cm galloping):
#   walk worst IK miss 0.0 mm; gallop 53.5 mm (as the caribou). Volume check: 531 L -> 212-270 kg at the moose/caribou 0.40-0.51 kg/L.
FIT = {"walk": (0.003, 0.961, -0.286, -0.017, 2.2), "run": (0.016, 0.934, -0.229, -0.150, 1.0)}
CLIPS = ungulate.clips(globals())
