"""Brown lemming (Lemmus trimucronatus), for tools/animal_body.py (2026-11-05).
SIZES measured from museum specimens (iDigBio / Arctos dynamicProperties, adults, tools/browser/idigbio_measurements.js): weight 50.5 g
median (10-90 %: 35-68.7, n 65); total length 136 mm (122-155, n 76); tail 13 mm (10-19); hind foot with claw 19 mm (17-21); ear 10 mm
(8-11). Head and body = 136 - 13 = 123 mm.
SHAPE measured off a reference photo of the same genus (no clean side view of L. trimucronatus found; the wild photo below is half
hidden in plants): "Norway lemming (Lemmus lemmus), Natural History Museum, London, Mammals Gallery.JPG" (Wikimedia Commons, John
Cummings, CC BY-SA 3.0; 1280 px rendition), a mounted lemming side-on facing left. Scale: nose (x 244) to rump rear (x 993) = 749 px
for the 123 mm head and body -> 0.000164 m/px; back 372 over the ground row 830 -> 75 mm. Measured points: nose 244/675, eye 367/567,
forehead 295/452, crown 431/401, back top 648/372, rump top 864/415, rump rear 993/560, rump bottom 978/690, belly 720/769, chest 475/762,
throat 330/690, fore paw 518/841. Legs are hidden in the fur: joints placed inside the outline (GAME CHOICE), the hind foot 19 mm long.
COAT sampled in the browser from "Lemmus trimucronatus 28785694.jpg" (Wikimedia Commons, oncidium_fan, CC BY-SA 4.0, Northeast Cape,
Alaska, 2009-07-24), median 11 x 11 px on the visible back and side: 93-127/73-97/51-71 (brown, a little rufous), darker hairs
82/68/50. Belly, head and feet tones: GAME CHOICE (not visible in the photo).
GAITS: tools/animals/ungulate.py. The walk of a 31 mm hip at a slow Froude number would be 5 cm/s; lemmings scurry -> the moving clip
runs at the Heglund & Taylor trot-gallop speed of 50.5 g (1.54 M^0.216 = 0.73 m/s; GAME CHOICE as the cottontail's hop), A&J stride;
Run = the H&T preferred gallop of 50.5 g (1.64 m/s, 7.07 Hz); idle sitting, nose down (feeding on moss and sedge: GAME CHOICE).
"""
import math, sys, os
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from animal_body import rot_x, rot_y, rot_z
import ungulate

NAME = "Lemming"
SOURCES = ["iDigBio / Arctos specimen measurements (Lemmus trimucronatus)", "Wikimedia Commons: Norway lemming, NHM London (John Cummings, CC BY-SA 3.0)",
           "Wikimedia Commons: Lemmus trimucronatus 28785694.jpg (oncidium_fan, CC BY-SA 4.0)", "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
PX = 0.000164; X0 = 620; GROUND = 830; KG = 0.0505; WALK_FR = 1.0; TILT = 25.0
WALK_V_SET = 1.54 * KG ** 0.216
GRAZE_NECK, GRAZE_HEAD, GRAZE_CHEST = 20.0, 25.0, 4.0
PHOTO = "https://commons.wikimedia.org/wiki/File:Norway_lemming_(Lemmus_lemmus),_Natural_History_Museum,_London,_Mammals_Gallery.JPG"
def zz(x): return (x - X0) * PX
def Y(y): return (GROUND - y) * PX
def P3(x, xpx, ypx): return (x, Y(ypx), zz(xpx))

BOX = ((-0.04, -0.002, -0.07), (0.04, 0.08, 0.07)); GRID = 0.0008; SKIN_SIGMA = 0.0025
LOD_TRIS = [1500, 450, 140]; TEX = [256, 128, 64]; LOD_MIN_M = 4; GLOSS = 0.1

def E(c, r, bone, k=0.004, rot=None): return {"kind": "ell", "c": c, "r": r, "bone": bone, "k": k, "rot": rot}
def Cap(a, b, ra, rb, bone, k=0.003): return {"kind": "cap", "a": a, "b": b, "ra": ra, "rb": rb, "bone": bone, "k": k}

HX, FX = 0.012, 0.011      # leg planes (GAME CHOICE)
SCAP = (520, 600); SHOULDER = (470, 700); ELBOW = (500, 770); CARPUS = (510, 815); FTOE = (480, GROUND)
HIP = (880, 650); STIFLE = (830, 745); HOCK = (935, 812); HTOE = (820, GROUND)
SOLIDS = [
    E(P3(0, 720, 575), (0.024, 0.032, 0.048), "spine", 0.008),          # body: back 372, belly 769
    E(P3(0, 900, 560), (0.023, 0.028, 0.017), "pelvis", 0.008),         # rump: rear 993
    E(P3(0, 500, 595), (0.021, 0.029, 0.023), "chest", 0.008),          # shoulders and chest (no visible neck)
    E(P3(0, 420, 520), (0.017, 0.018, 0.022), "neck", 0.007),            # the crown runs on into the back (photo: 409-420)
    E(P3(0, 345, 570), (0.016, 0.02, 0.019), "head", 0.006, rot_x(math.radians(-15))),   # head: crown 401, nose 244/675
    E(P3(0, 268, 655), (0.009, 0.009, 0.011), "head", 0.004),           # snout
    Cap(P3(0, 985, 640), P3(0, 1060, 660), 0.003, 0.002, "tail", 0.002),   # tail 13 mm
]
for s, x in (("L", 1), ("R", -1)):
    SOLIDS += [E((0.012 * x, Y(470), zz(440)), (0.003, 0.005, 0.005), "ear" + s, 0.003),          # ears hidden in fur (10 mm)
               Cap(P3(FX * x, *SCAP), P3(FX * x, *SHOULDER), 0.005, 0.006, "upper" + s, 0.004),
               Cap(P3(FX * x, *SHOULDER), P3(FX * x, *CARPUS), 0.005, 0.0035, "fore" + s, 0.002),
               Cap(P3(FX * x, *CARPUS), P3(FX * x, FTOE[0] + 4, FTOE[1] - 4), 0.003, 0.0025, "cannonF" + s, 0.0015),
               Cap(P3(HX * x, *HIP), P3(HX * x, *STIFLE), 0.008, 0.005, "thigh" + s, 0.004),
               Cap(P3(HX * x, *STIFLE), P3(HX * x, *HOCK), 0.004, 0.003, "gaskin" + s, 0.002),
               Cap(P3(HX * x, *HOCK), P3(HX * x, HTOE[0] + 4, HTOE[1] - 4), 0.003, 0.0028, "cannonH" + s, 0.0015)]

BONES = [("root", None, (0, 0, 0)), ("pelvis", "root", P3(0, 880, 600)), ("spine", "pelvis", P3(0, 720, 590)), ("chest", "spine", P3(0, 540, 600)),
         ("neck", "chest", P3(0, 440, 600)), ("head", "neck", P3(0, 400, 590)), ("tail", "pelvis", P3(0, 980, 640))]
for s, x in (("L", 1), ("R", -1)):
    BONES += [("ear" + s, "head", (0.012 * x, Y(480), zz(445))),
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
BACK, SIDE, RUMP, DARK, BELLY, HEAD, FEET, NOSE, EYE = (C(117, 90, 62), C(100, 80, 58), C(127, 92, 61), C(82, 68, 50), C(150, 135, 115),
    C(97, 86, 72), C(160, 140, 120), C(60, 45, 40), C(8, 8, 8))
EYES = [np.array((0.014 * x, Y(567), zz(367))) for x in (1, -1)]
def colour(P, N):
    n = len(P); x, y, z = P[:, 0], P[:, 1], P[:, 2]; up = N[:, 1]
    R = lambda c: c[None, :].repeat(n, 0); full = lambda v: np.full(n, v)
    c = mix(R(SIDE), R(BACK), up / 0.6)
    c = np.where((noise(P, 0.0012) < 0.3)[:, None], mix(c, R(DARK), full(0.5)), c)
    c = mix(c, R(RUMP), np.clip((z - zz(760)) / 0.02, 0, 1) * 0.6)                                   # rufous rump, blended in over 2 cm
    belly = up < -0.4; c = np.where(belly[:, None], mix(c, R(BELLY), full(0.7)), c)
    c = mix(c, R(HEAD), np.clip((zz(470) - z) / 0.015, 0, 1) * 0.6)                                  # greyer head, blended in
    c = np.where((z < zz(255))[:, None], R(NOSE), c)
    feet = y < Y(812); c = np.where(feet[:, None], R(FEET), c)
    for e in EYES:
        d = np.linalg.norm(P - e, axis=1); c = np.where((d < 0.0028)[:, None], R(EYE), c)
    return c

ungulate.install(globals())
TUNE_HI[3] = 0.02   # a running rodent bends its back a lot (the gallop stride is 8 times the hip height): spine sway up to 2 cm (GAME CHOICE)
# spine, hind_c, fore_c, lift, pitch: fitted by tools/animal_tune.py 2026-11-05 (body drop held to 3 mm moving, 10 mm galloping: a
# running rodent crouches): moving worst IK miss 0.0 mm; gallop 12.4 mm (a 0.23 m stride on 3 cm legs: the paws slide a little at 7.07 Hz)
FIT = {"walk": (0.0, 0.022, -0.020, -0.003, 0.8), "run": (0.0, 0.030, -0.020, -0.010, 0.7)}
CLIPS = ungulate.clips(globals())
