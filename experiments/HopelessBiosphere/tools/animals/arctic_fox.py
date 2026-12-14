"""Arctic fox (Vulpes lagopus), autumn coat, for tools/animal_body.py (2026-11-05).
SIZES: head-body 55-75 cm (males), 50-65 cm (females); tail 28-42.5 cm (m), 25.5-32 cm (f); weight 3.58-4.23 kg (m), 3.14-3.69 kg (f)
(Handbook of the Mammals of the World 1, Canidae, pp. 436-437; via Zenodo 6335049) -> 3.65 kg, head-body 0.60 m. Diet inland in summer
mostly lemmings; dens in low mounds with 4-8 entrances (ADW, Vulpes lagopus).
SHAPE AND POSE measured off a reference photo: "Arcticfox (Alopex lagopus) at Svalbard.jpg" (Wikimedia Commons, Billy Lindblom,
CC BY 2.0, Svalbard, September 2009; 1024 x 768), a fox standing side-on FACING RIGHT (z = (X0 - x) PX). Scale: nose (x 819) to the
tail base (x 226) = 593 px for 0.60 m (head-body, HMW middle) -> 0.00101 m/px; withers row 302 over the paws at row 726 -> 0.43 m
(the autumn fur stands up). Measured points: nose 819/381, eye 739/312, ear tips 674/181 and 739/186, ear bases 667/253 and 720/255,
poll 650/270, throat 695/420, chest front 641/476, chest bottom 559/532, belly 437/518, back 396-504 at 288-302, rump 253/302, tail
base 226/350, tail tip 50/587; fore: elbow 545/532, carpus 525/671, paw 511-538/726; hind: stifle 348/587, hock 314/684, paw 355/726.
Hip and shoulder joints hidden: hip 300/400, shoulder blade top 560/320, point of shoulder 610/450 (GAME CHOICE inside the outline).
The rest pose stands square (GAME CHOICE).
COAT sampled in the browser (median 9 x 9 px): back 172/163/158, side 171/172/164, pale neck and flanks 175-187/176-188/168-174, darker
shoulder 119/115/109, head and cheek 68-78/67-77/65-72 (in shade; the lit crown reads about 110/105/97 in the photo: GAME CHOICE 112/106/98), muzzle 123/122/120, ear 180/182/181, belly 153/151/135, tail 161-170/161-164/
125-156, rear legs 106/95/91.
GAITS: tools/animals/ungulate.py (the same leg chains fit a digitigrade fox: hind thigh, shank, metatarsus with the paw; fore shoulder
blade, upper arm and forearm, metacarpus with the paw). Walk at Froude 0.10 (GAME CHOICE as the ungulates); Run = the Heglund &
Taylor preferred gallop of 3.65 kg (3.49 m/s, 3.63 Hz); idle standing, nosing the ground.
"""
import math, sys, os
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from animal_body import rot_x, rot_y, rot_z
import ungulate

NAME = "ArcticFox"
SOURCES = ["HMW 1 Canidae (Zenodo 6335049)", "ADW Vulpes lagopus", "Wikimedia Commons: Arcticfox (Alopex lagopus) at Svalbard.jpg (Billy Lindblom, CC BY 2.0)",
           "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
PX = 0.00101; X0 = 520; GROUND = 726; KG = 3.65; WALK_FR = 0.10; TILT = 30.0
GRAZE_NECK, GRAZE_HEAD, GRAZE_CHEST = 50.0, 25.0, 6.0     # the idle: nose to the ground, sniffing (GAME CHOICE)
PHOTO = "https://commons.wikimedia.org/wiki/File:Arcticfox_(Alopex_lagopus)_at_Svalbard.jpg"
def zz(x): return (X0 - x) * PX           # the photo faces RIGHT: forward (-z) is +x
def Y(y): return (GROUND - y) * PX
def P3(x, xpx, ypx): return (x, Y(ypx), zz(xpx))

BOX = ((-0.16, -0.008, -0.34), (0.16, 0.58, 0.52)); GRID = 0.0035; SKIN_SIGMA = 0.012
LOD_TRIS = [3000, 900, 260]; TEX = [512, 256, 128]; LOD_MIN_M = 15; GLOSS = 0.12

def E(c, r, bone, k=0.015, rot=None): return {"kind": "ell", "c": c, "r": r, "bone": bone, "k": k, "rot": rot}
def Cap(a, b, ra, rb, bone, k=0.012): return {"kind": "cap", "a": a, "b": b, "ra": ra, "rb": rb, "bone": bone, "k": k}

HX, FX = 0.045, 0.04       # leg planes (GAME CHOICE)
SCAP = (560, 345); SHOULDER = (610, 450); ELBOW = (565, 530); CARPUS = (550, 671); FTOE = (572, GROUND)
HIP = (300, 400); STIFLE = (348, 560); HOCK = (290, 672); HTOE = (335, GROUND)
SOLIDS = [
    E(P3(0, 430, 405), (0.075, 0.11, 0.135), "spine", 0.03),            # barrel: back 290, belly 518
    E(P3(0, 565, 425), (0.07, 0.115, 0.09), "chest", 0.03),             # chest: withers 302, chest bottom 532
    E(P3(0, 300, 400), (0.075, 0.105, 0.08), "pelvis", 0.03),           # haunch: rump 302
    Cap(P3(0, 590, 410), P3(0, 660, 330), 0.07, 0.055, "neck", 0.025),  # thick furred neck (throat 695/420)
    E(P3(0, 715, 318), (0.05, 0.055, 0.075), "head", 0.02),             # skull: poll 650/270
    Cap(P3(0, 750, 345), P3(0, 812, 378), 0.032, 0.016, "head", 0.012), # tapering muzzle to the nose 819/381
    Cap(P3(0, 226, 350), P3(0, 150, 440), 0.045, 0.07, "tail", 0.02),   # the bushy tail, curving down
    Cap(P3(0, 150, 440), P3(0, 62, 580), 0.07, 0.04, "tail", 0.02),
]
for s, x in (("L", 1), ("R", -1)):
    SOLIDS += [E((0.032 * x, Y(236), zz(690 if x > 0 else 728)), (0.01, 0.04, 0.024), "ear" + s, 0.012, rot_z(math.radians(-12 * x))),   # short ears (photo: tips 181-186, into the head at 265)
               Cap(P3(FX * x, *SCAP), P3(FX * x, *SHOULDER), 0.022, 0.032, "upper" + s, 0.02),
               Cap(P3(FX * x, *SHOULDER), P3(FX * x, *ELBOW), 0.035, 0.028, "fore" + s, 0.015),
               Cap(P3(FX * x, *ELBOW), P3(FX * x, *CARPUS), 0.022, 0.016, "fore" + s, 0.008),
               Cap(P3(FX * x, *CARPUS), P3(FX * x, FTOE[0] - 8, FTOE[1] - 8), 0.015, 0.014, "cannonF" + s, 0.006),
               E(P3(FX * x, FTOE[0] - 6, FTOE[1] - 8), (0.022, 0.012, 0.025), "cannonF" + s, 0.006),         # the furred paw
               Cap(P3(HX * x, *HIP), P3(HX * x, *STIFLE), 0.05, 0.03, "thigh" + s, 0.02),
               Cap(P3(HX * x, *STIFLE), P3(HX * x, *HOCK), 0.026, 0.016, "gaskin" + s, 0.01),
               Cap(P3(HX * x, *HOCK), P3(HX * x, HTOE[0] - 8, HTOE[1] - 8), 0.015, 0.014, "cannonH" + s, 0.006),
               E(P3(HX * x, HTOE[0] - 6, HTOE[1] - 8), (0.022, 0.012, 0.028), "cannonH" + s, 0.006)]

BONES = [("root", None, (0, 0, 0)), ("pelvis", "root", P3(0, 310, 395)), ("spine", "pelvis", P3(0, 430, 395)), ("chest", "spine", P3(0, 550, 400)),
         ("neck", "chest", P3(0, 590, 405)), ("head", "neck", P3(0, 662, 325)), ("tail", "pelvis", P3(0, 232, 345))]
for s, x in (("L", 1), ("R", -1)):
    BONES += [("ear" + s, "head", (0.03 * x, Y(250), zz(700))),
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
BACK, SIDE, PALE, SHOULDER_C, HEAD, MUZZLE, EAR, BELLY, TAIL, LEG, NOSE, EYE = (C(172, 163, 158), C(171, 172, 164), C(184, 185, 174), C(119, 115, 109),
    C(112, 106, 98), C(123, 122, 120), C(150, 148, 142), C(153, 151, 135), C(166, 162, 150), C(112, 101, 95), C(25, 22, 22), C(120, 95, 40))
EYES = [np.array((0.03 * x, Y(312), zz(739))) for x in (1, -1)]
def colour(P, N):
    n = len(P); x, y, z = P[:, 0], P[:, 1], P[:, 2]; up = N[:, 1]
    R = lambda c: c[None, :].repeat(n, 0); full = lambda v: np.full(n, v)
    c = mix(R(SIDE), R(BACK), up / 0.6)
    c = np.where((noise(P, 0.004) < 0.3)[:, None], mix(c, R(SHOULDER_C), full(0.25)), c)            # guard hairs
    pale = (y < Y(380)) & (y > Y(500)) & (z > zz(600)) & (z < zz(380)); c = np.where(pale[:, None], mix(c, R(PALE), full(0.7)), c)
    sh = (z < zz(500)) & (z > zz(600)) & (y < Y(430)) & (y > Y(540)); c = np.where(sh[:, None], mix(c, R(SHOULDER_C), full(0.6)), c)
    neck = (z < zz(600)) & (z > zz(660)) & (N[:, 2] < 0); c = np.where(neck[:, None], mix(c, R(PALE), full(0.8)), c)
    belly = up < -0.5; c = np.where(belly[:, None], mix(c, R(BELLY), full(0.8)), c)
    head = z < zz(655); c = np.where(head[:, None], R(HEAD), c)
    muz = z < zz(770); c = np.where(muz[:, None], R(MUZZLE), c); c = np.where((z < zz(812))[:, None], R(NOSE), c)
    ear = (y > Y(250)) & head; c = np.where(ear[:, None], R(EAR), c)
    legs = (y < Y(560)) & (np.abs(x) > 0.02); c = np.where(legs[:, None], mix(c, R(LEG), full(0.7)), c)
    tail = z > zz(232); c = np.where(tail[:, None], mix(R(TAIL), R(PALE), noise(P, 0.01) * 0.5), c)
    for e in EYES:
        d = np.linalg.norm(P - e, axis=1); c = np.where((d < 0.009)[:, None], R(EYE), c); c = np.where((d < 0.005)[:, None], R(NOSE), c)
    return c

ungulate.install(globals())
# spine, hind_c, fore_c, lift, pitch: fitted by tools/animal_tune.py 2026-11-05 (body drop held to 2 cm walking, 4 cm galloping):
#   walk worst IK miss 0.0 mm; gallop 3.3 mm (7.0 mm after the shoulder blade top moved down to row 345)
FIT = {"walk": (0.001, 0.211, -0.052, -0.019, 5.2), "run": (0.004, 0.179, -0.008, -0.040, 4.1)}
CLIPS = ungulate.clips(globals())
