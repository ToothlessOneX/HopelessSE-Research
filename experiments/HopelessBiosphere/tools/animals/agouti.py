"""Red-rumped agouti (Dasyprocta leporina), for tools/animal_body.py (2026-11-05).
SIZES: 3-5.9 kg, 49-64 cm long, tail about 6 cm (The Animal Facts, red-rumped agouti: secondary); no museum measurements (iDigBio:
2 adult records, none with sizes) -> 4 kg, head and body 0.55 m (GAME CHOICE inside the ranges).
SHAPE AND POSE measured off a reference photo: "Dasyprocta leporina 9012542.jpg" (Wikimedia Commons, Nick Block, CC BY 4.0;
1200 x 857 px), side-on facing RIGHT (zz = (X0 - x) * PX), stretched forward sniffing with the head low (kept: GAME CHOICE, an
agouti's usual carriage). Scale: nose (x 991) to rump rear (x 199) = 792 px for 0.55 m -> 0.000694 m/px. Measured points (grid
read): nose 991/412, eye 884/386, ear tip 831/253, ear base 811/306, neck top 771/299, back 346/219, rump rear 199/286-399, belly
505/465, chest 665/485, fore elbow 665/492, carpus 705/585, fore paw 731/632, hind paws 140/492 and 379/512. The paws stand on two
levels (grass and paving): ground set at row 560 and the legs stood level (GAME CHOICE); back 0.24 m over the ground.
COAT sampled in the browser (median boxes, shade): back 104/88/85, side 72/59/49, rump 93/72/66 (rufous: tinted, GAME CHOICE), neck
64/66/72, head 131/95/88, pink ear 233/187/189, legs 28/28/23, belly 36/34/24, nose 129/99/99.
GAITS: tools/animals/ungulate.py (walk at Froude 0.15, GAME CHOICE; H&T preferred gallop of 4 kg). Idle: standing, nose down
(feeding on fallen fruit and seeds: GAME CHOICE).
"""
import math, sys, os
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from animal_body import rot_x, rot_y, rot_z
import ungulate

NAME = "Agouti"
SOURCES = ["The Animal Facts: red-rumped agouti (secondary)", "Wikimedia Commons: Dasyprocta leporina 9012542.jpg (Nick Block, CC BY 4.0)",
           "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
PX = 0.000694; X0 = 600; GROUND = 560; KG = 4.0; WALK_FR = 0.15; TILT = 30.0
GRAZE_NECK, GRAZE_HEAD, GRAZE_CHEST = 15.0, 20.0, 4.0
PHOTO = "https://commons.wikimedia.org/wiki/File:Dasyprocta_leporina_9012542.jpg"
def zz(x): return (X0 - x) * PX
def Y(y): return (GROUND - y) * PX
def P3(x, xpx, ypx): return (x, Y(ypx), zz(xpx))

BOX = ((-0.10, -0.006, -0.30), (0.10, 0.30, 0.32)); GRID = 0.0025; SKIN_SIGMA = 0.008
LOD_TRIS = [2400, 700, 220]; TEX = [512, 256, 128]; LOD_MIN_M = 12; GLOSS = 0.15

def E(c, r, bone, k=0.012, rot=None): return {"kind": "ell", "c": c, "r": r, "bone": bone, "k": k, "rot": rot}
def Cap(a, b, ra, rb, bone, k=0.008): return {"kind": "cap", "a": a, "b": b, "ra": ra, "rb": rb, "bone": bone, "k": k}

HX, FX = 0.04, 0.035       # leg planes (GAME CHOICE)
SCAP = (600, 300); SHOULDER = (628, 395); ELBOW = (620, 468); CARPUS = (650, 528); FTOE = (672, GROUND)
HIP = (235, 330); STIFLE = (300, 420); HOCK = (205, 488); HTOE = (322, GROUND)
SOLIDS = [
    E(P3(0, 425, 342), (0.07, 0.085, 0.156), "spine", 0.03),          # body: back 219, belly 465
    E(P3(0, 255, 325), (0.072, 0.09, 0.075), "pelvis", 0.03),         # high rump: rear 199
    E(P3(0, 605, 372), (0.058, 0.075, 0.06), "chest", 0.025),         # chest 665/485
    Cap(P3(0, 640, 335), P3(0, 790, 340), 0.05, 0.042, "neck", 0.02),
    E(P3(0, 870, 375), (0.04, 0.045, 0.075), "head", 0.015, rot_x(math.radians(-27))),   # head: neck top 771/299 -> nose 991/412
    E(P3(0, 962, 402), (0.024, 0.024, 0.03), "head", 0.01),           # muzzle
    E(P3(0, 202, 330), (0.012, 0.015, 0.02), "tail", 0.006),          # tail stub (about 6 cm)
]
for s, x in (("L", 1), ("R", -1)):
    SOLIDS += [E((0.03 * x, Y(280), zz(820)), (0.006, 0.022, 0.016), "ear" + s, 0.005, rot_z(math.radians(-20 * x))),   # rounded ears
               Cap(P3(FX * x, *SCAP), P3(FX * x, *SHOULDER), 0.022, 0.03, "upper" + s, 0.015),
               Cap(P3(FX * x, *SHOULDER), P3(FX * x, *ELBOW), 0.028, 0.02, "fore" + s, 0.01),
               Cap(P3(FX * x, *ELBOW), P3(FX * x, *CARPUS), 0.016, 0.011, "fore" + s, 0.006),
               Cap(P3(FX * x, *CARPUS), P3(FX * x, FTOE[0] - 3, FTOE[1] - 5), 0.009, 0.008, "cannonF" + s, 0.004),
               Cap(P3(HX * x, *HIP), P3(HX * x, *STIFLE), 0.045, 0.028, "thigh" + s, 0.015),
               Cap(P3(HX * x, *STIFLE), P3(HX * x, *HOCK), 0.022, 0.013, "gaskin" + s, 0.006),
               Cap(P3(HX * x, *HOCK), P3(HX * x, HTOE[0] - 3, HTOE[1] - 5), 0.01, 0.009, "cannonH" + s, 0.004)]   # long hind foot

BONES = [("root", None, (0, 0, 0)), ("pelvis", "root", P3(0, 240, 320)), ("spine", "pelvis", P3(0, 425, 320)), ("chest", "spine", P3(0, 590, 340)),
         ("neck", "chest", P3(0, 640, 335)), ("head", "neck", P3(0, 780, 320)), ("tail", "pelvis", P3(0, 205, 325))]
for s, x in (("L", 1), ("R", -1)):
    BONES += [("ear" + s, "head", (0.03 * x, Y(300), zz(815))),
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
BACK, SIDE, RUMP, NECK, HEAD, EAR, LEG, BELLY, NOSE, EYE = (C(104, 88, 85), C(72, 59, 49), C(125, 68, 48), C(64, 66, 72), C(131, 95, 88),
    C(233, 187, 189), C(28, 28, 23), C(36, 34, 24), C(129, 99, 99), C(8, 8, 8))
EYES = [np.array((0.034 * x, Y(386), zz(884))) for x in (1, -1)]
def colour(P, N):
    n = len(P); x, y, z = P[:, 0], P[:, 1], P[:, 2]; up = N[:, 1]
    R = lambda c: c[None, :].repeat(n, 0); full = lambda v: np.full(n, v)
    c = mix(R(SIDE), R(BACK), up / 0.6)
    c = np.where((noise(P, 0.004) < 0.3)[:, None], mix(c, R(LEG), full(0.3)), c)                       # grizzled
    c = mix(c, R(RUMP), np.clip((z - zz(380)) / 0.12, 0, 1) * 0.6 * (up > -0.2))                        # the red rump, blended in (preview: was a hard red cap)
    c = mix(c, R(NECK), np.clip((zz(640) - z) / 0.04, 0, 1))
    c = mix(c, R(HEAD), np.clip((zz(820) - z) / 0.03, 0, 1))
    c = np.where((up < -0.5)[:, None], mix(c, R(BELLY), full(0.7)), c)
    c = mix(c, R(LEG), np.clip((Y(455) - y) / 0.02, 0, 1) * (np.abs(x) > 0.02))
    ear = (y > Y(300)) & (np.abs(x) > 0.022) & (z < zz(790)) & (z > zz(850)); c = np.where(ear[:, None], R(EAR), c)
    c = np.where((z < zz(985))[:, None], R(NOSE), c)
    for e in EYES:
        d = np.linalg.norm(P - e, axis=1); c = np.where((d < 0.007)[:, None], R(EYE), c)
    return c

ungulate.install(globals())
# spine, hind_c, fore_c, lift, pitch: fitted by tools/animal_tune.py 2026-11-05 (body drop held to 1.5 cm walking, 7 cm galloping):
#   walk worst IK miss 0.0 mm; gallop 45.7 mm (a 1.0 m stride on 0.16 m hips at 3.55 Hz: the paws slide). Volume check: 7.5 L -> 3.0-3.8 kg.
FIT = {"walk": (0.003, 0.217, -0.012, -0.012, 1.9), "run": (0.001, 0.200, -0.004, -0.070, 2.5)}
CLIPS = ungulate.clips(globals())
