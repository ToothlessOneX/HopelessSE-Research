"""Douglas squirrel (Tamiasciurus douglasii), for tools/animal_body.py (2026-11-05).
SIZES (Animal Diversity Web, Tamiasciurus douglasii): mass 141-312 g, length 270-355 mm (total), tail 100-160 mm, hind foot 44-60 mm.
Museum medians not reached (iDigBio blocked from the browser page used) -> GAME CHOICE midpoints: 210 g, total 312 mm, tail 130 mm,
head and body 182 mm.
SHAPE AND POSE measured off a reference photo: "Douglas Squirrel DSC3742vvc.jpg" (Wikimedia Commons, VJAnderson, CC BY-SA 4.0;
1280 px), a squirrel on a log side-on facing LEFT (zz = (x - X0) * PX). Scale: nose (x 188) to rump rear (x 797) = 609 px for 182 mm
-> 0.000299 m/px; check: back row 317 over the paws at row 651 -> 0.10 m. Measured points (grid read): nose 188/353, eye 275/322,
ear tip (tufts) 364/197, crown 324/268, back top 606/317, rump top 733/423, rump rear 797/564, belly 606/578, chest 353/465, fore
paw 338/649, elbow 423/564, carpus 374/620, hind foot heel 677/620 to toes 592/651; the bushy tail rises from 804/564 to 987/338,
curls over to about 1100 and hangs down to row 663.
COAT sampled in the browser (median boxes): back and side 158/151/154, head 183/162/139, orange chest and belly 245/202/142, legs
211/159/113, tail 156/130/106, darker tail tip 91/84/85, eye ring 77/76/84 (the photo's pale ring is thin: GAME CHOICE pale), dark
side stripe (photo; colour GAME CHOICE).
GAITS: tools/animals/ungulate.py as the lemming: the moving clip runs at the Heglund & Taylor trot-gallop speed of 210 g (1.54 M^0.216:
GAME CHOICE, they scamper), Run = the H&T preferred gallop of 210 g; idle sitting, nose down (feeding: GAME CHOICE). Climbing: not
modelled (they spawn on the ground: GAME CHOICE).
"""
import math, sys, os
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from animal_body import rot_x, rot_y, rot_z
import ungulate

NAME = "DouglasSquirrel"
SOURCES = ["ADW Tamiasciurus douglasii", "Wikimedia Commons: Douglas Squirrel DSC3742vvc.jpg (VJAnderson, CC BY-SA 4.0)",
           "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
PX = 0.000299; X0 = 600; GROUND = 651; KG = 0.21; WALK_FR = 1.0; TILT = 25.0
WALK_V_SET = 1.54 * KG ** 0.216
GRAZE_NECK, GRAZE_HEAD, GRAZE_CHEST = 20.0, 25.0, 4.0
PHOTO = "https://commons.wikimedia.org/wiki/File:Douglas_Squirrel_DSC3742vvc.jpg"
def zz(x): return (x - X0) * PX
def Y(y): return (GROUND - y) * PX
def P3(x, xpx, ypx): return (x, Y(ypx), zz(xpx))

BOX = ((-0.05, -0.003, -0.13), (0.05, 0.15, 0.17)); GRID = 0.0012; SKIN_SIGMA = 0.004
LOD_TRIS = [1800, 500, 160]; TEX = [256, 128, 64]; LOD_MIN_M = 6; GLOSS = 0.1

def E(c, r, bone, k=0.006, rot=None): return {"kind": "ell", "c": c, "r": r, "bone": bone, "k": k, "rot": rot}
def Cap(a, b, ra, rb, bone, k=0.004): return {"kind": "cap", "a": a, "b": b, "ra": ra, "rb": rb, "bone": bone, "k": k}

HX, FX = 0.016, 0.014      # leg planes (GAME CHOICE)
SCAP = (440, 410); SHOULDER = (405, 480); ELBOW = (423, 564); CARPUS = (380, 625); FTOE = (345, GROUND)
HIP = (705, 480); STIFLE = (620, 555); HOCK = (690, 622); HTOE = (595, GROUND)
SOLIDS = [
    E(P3(0, 600, 455), (0.030, 0.038, 0.055), "spine", 0.012),          # body: back 317, belly 578
    E(P3(0, 730, 515), (0.029, 0.036, 0.024), "pelvis", 0.012),         # haunch: rump rear 797
    E(P3(0, 430, 455), (0.025, 0.033, 0.030), "chest", 0.010),          # chest 353/465
    E(P3(0, 360, 375), (0.020, 0.024, 0.024), "neck", 0.008),
    E(P3(0, 290, 305), (0.021, 0.023, 0.031), "head", 0.008, rot_x(math.radians(-25))),   # crown 324/268 -> nose 188/353
    E(P3(0, 215, 343), (0.011, 0.011, 0.014), "head", 0.005),           # snout
    Cap(P3(0, 800, 555), P3(0, 905, 450), 0.010, 0.020, "tail", 0.006),  # bushy tail: up from the rump ...
    Cap(P3(0, 905, 450), P3(0, 995, 350), 0.020, 0.027, "tail", 0.006),
    Cap(P3(0, 995, 350), P3(0, 1095, 430), 0.027, 0.024, "tail", 0.006), # ... over and down
]
for s, x in (("L", 1), ("R", -1)):
    SOLIDS += [E((0.012 * x, Y(225), zz(368)), (0.003, 0.012, 0.007), "ear" + s, 0.003),          # ear with its tuft (tip 364/197)
               Cap(P3(FX * x, *SCAP), P3(FX * x, *SHOULDER), 0.007, 0.008, "upper" + s, 0.005),
               Cap(P3(FX * x, *SHOULDER), P3(FX * x, *CARPUS), 0.007, 0.0045, "fore" + s, 0.003),
               Cap(P3(FX * x, *CARPUS), P3(FX * x, FTOE[0] + 4, FTOE[1] - 4), 0.004, 0.003, "cannonF" + s, 0.002),
               Cap(P3(HX * x, *HIP), P3(HX * x, *STIFLE), 0.012, 0.008, "thigh" + s, 0.005),
               Cap(P3(HX * x, *STIFLE), P3(HX * x, *HOCK), 0.007, 0.005, "gaskin" + s, 0.003),
               Cap(P3(HX * x, *HOCK), P3(HX * x, HTOE[0] + 4, HTOE[1] - 4), 0.005, 0.0035, "cannonH" + s, 0.002)]

BONES = [("root", None, (0, 0, 0)), ("pelvis", "root", P3(0, 720, 490)), ("spine", "pelvis", P3(0, 600, 470)), ("chest", "spine", P3(0, 450, 450)),
         ("neck", "chest", P3(0, 380, 400)), ("head", "neck", P3(0, 330, 330)), ("tail", "pelvis", P3(0, 795, 555))]
for s, x in (("L", 1), ("R", -1)):
    BONES += [("ear" + s, "head", (0.012 * x, Y(250), zz(370))),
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
BACK, HEAD, BELLY, LEG, TAIL, TIP, STRIPE, RING, NOSE, EYE = (C(158, 151, 154), C(183, 162, 139), C(245, 202, 142), C(211, 159, 113),
    C(156, 130, 106), C(91, 84, 85), C(70, 64, 62), C(225, 215, 200), C(60, 45, 40), C(8, 8, 8))
EYEP = [np.array((0.016 * x, Y(322), zz(275))) for x in (1, -1)]
def colour(P, N):
    n = len(P); x, y, z = P[:, 0], P[:, 1], P[:, 2]; up = N[:, 1]
    R = lambda c: c[None, :].repeat(n, 0); full = lambda v: np.full(n, v)
    c = R(BACK).copy()
    c = np.where((noise(P, 0.0018) < 0.3)[:, None], mix(c, R(TIP), full(0.3)), c)                      # grizzled
    c = mix(c, R(HEAD), np.clip((zz(390) - z) / 0.012, 0, 1) * (up > -0.3))
    c = mix(c, R(BELLY), np.clip((Y(520) - y) / 0.012, 0, 1) * ((z < zz(790)) & (np.abs(x) < 0.03)))     # orange underparts
    c = mix(c, R(BELLY), np.clip((Y(380) - y) / 0.01, 0, 1) * (z < zz(420)))                              # orange throat and chest
    stripe = np.clip(1 - np.abs(y - Y(505)) / 0.004, 0, 1) * np.clip(np.minimum(z - zz(520), zz(680) - z) / 0.012, 0, 1) * (np.abs(x) > 0.02)
    c = mix(c, R(STRIPE), stripe * 0.7)                                                                   # soft dark side stripe (preview: a hard bar was wrong)
    c = np.where(((y < Y(600)) & (np.abs(x) > 0.008))[:, None], R(LEG), c)
    tail = z > zz(810); c = np.where(tail[:, None], mix(R(TAIL), R(TIP), np.clip((z - zz(1000)) / 0.03, 0, 1)), c)
    c = np.where((z < zz(193))[:, None], R(NOSE), c)
    for e in EYEP:
        d = np.linalg.norm(P - e, axis=1); c = np.where((d < 0.0062)[:, None], R(RING), c); c = np.where((d < 0.0045)[:, None], R(EYE), c)
    return c

ungulate.install(globals())
TUNE_HI[1] += 0.03; TUNE_HI[3] = 0.025   # a running rodent bends its back a lot (as the lemming: spine sway up to 2.5 cm, GAME CHOICE)
# spine, hind_c, fore_c, lift, pitch: fitted by tools/animal_tune.py 2026-11-05 (body drop held to 4 mm moving, 15 mm galloping):
#   moving worst IK miss 1.9 mm; gallop 19.1 mm (a 0.36 m stride on 7 cm legs at 5.9 Hz: the paws slide, as the lemming's).
#   Volume check: 0.72 L (much of it tail fur) -> about 160 g at the lemming's 0.22 kg/L (ADW 141-312 g).
FIT = {"walk": (0.0, 0.004, -0.055, -0.004, 8.9), "run": (0.0, 0.014, -0.055, -0.015, 0.2)}
CLIPS = ungulate.clips(globals())
