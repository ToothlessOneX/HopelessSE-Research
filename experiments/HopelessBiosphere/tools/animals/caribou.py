"""Barren-ground caribou (Rangifer tarandus groenlandicus / granti), adult cow, for tools/animal_body.py (2026-11-05).
SIZES: caribou 55-318 kg, total length 150-230 cm, shoulder up to 120 cm, short tail; both sexes carry antlers, cows keep theirs until
spring; "can reach speeds of 80 km/hr"; gregarious (Animal Diversity Web, Rangifer tarandus). Beverly herd (barren-ground, N-central
Canada, 1982-1987, n = 1171): mature (5-10 y) pregnant cows 85.3-87.1 kg (95 % CI of the mean), non-pregnant 74.0-79.4 kg (Arctic
journal 63486, antler mass vs body condition) -> 86 kg.
SHAPE AND POSE measured off a reference photo: "Caribou (48750748221).jpg" (Wikimedia Commons, USFWS Alaska, public domain; Hulahula
River, Arctic National Wildlife Refuge, 2019-09-17; 1280 px rendition), a caribou walking side-on facing left, small velvet antlers
(a cow or a young animal: we model it as the cow). Scale: nose (x 438) to rump rear (x 1067) = 629 px for 1.75 m (GAME CHOICE inside
ADW's 1.5-2.3 m: a cow is at the low end) -> 0.00278 m/px; check: withers row 372 over the hooves at row 736 -> 1.01 m (ADW: up to
1.2 m). Measured points: nose 438/410, eye 533/381, poll 590/357, antler base 581/338, beam tip 643/305, brow tine 543/338, withers
686/372, back 781-971 at 360, rump 1029/362, rump rear 1067/381-487, throat 505/444, chest front 657/525, chest bottom 686/549,
belly 829-971 at 535-554, elbow 714/554, hooves at row 736. Leg widths from the photo: forearm about 18 px (0.05 m), cannons about 11 px (0.03 m). The photo animal is mid-stride: the rest pose stands square (GAME CHOICE)
with the joints placed on the photo's leg lines: hip 1000/400, stifle 975/500, hock 1035/600; shoulder blade top 700/380, point of
shoulder 665/470, elbow 705/550, carpus 712/645.
COAT sampled in the browser (median 9 x 9 px, overcast; mid-moult in September): back 152/128/116, side 131/116/116, flank 83/63/56,
chest 101/79/71, pale neck 132/113/107, dark face 24/22/23 with the head 57/46/46, white rump and tail underside 218/207/204, antler
velvet 64/59/56; dark legs with pale bands over the hooves (photo).
GAITS: tools/animals/ungulate.py (walk at Froude 0.10 as the moose: GAME CHOICE; Heglund & Taylor preferred gallop of 86 kg).
"""
import math, sys, os
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from animal_body import rot_x, rot_y, rot_z
import ungulate

NAME = "Caribou"
SOURCES = ["ADW Rangifer tarandus", "Arctic journal 63486 (Beverly herd cows)", "Wikimedia Commons: Caribou (48750748221).jpg (USFWS, public domain)",
           "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
PX = 0.00278; X0 = 750; GROUND = 736; KG = 86.0; WALK_FR = 0.10
GRAZE_NECK, GRAZE_HEAD, GRAZE_CHEST = 70.0, 30.0, 10.0   # the idle grazes: muzzle 0.26 m down to about 0.2 m over the ground (GAME CHOICE; the
# model's neck pivot at 0.85 m cannot reach lower without bending the fore legs)
PHOTO = "https://commons.wikimedia.org/wiki/File:Caribou_(48750748221).jpg"
def zz(x): return (x - X0) * PX
def Y(y): return (GROUND - y) * PX
def P3(x, xpx, ypx): return (x, Y(ypx), zz(xpx))

BOX = ((-0.30, -0.015, -0.95), (0.30, 1.30, 0.95)); GRID = 0.008; SKIN_SIGMA = 0.03
LOD_TRIS = [4000, 1200, 350]; TEX = [1024, 512, 256]; LOD_MIN_M = 30; GLOSS = 0.15

def E(c, r, bone, k=0.04, rot=None): return {"kind": "ell", "c": c, "r": r, "bone": bone, "k": k, "rot": rot}
def Cap(a, b, ra, rb, bone, k=0.035): return {"kind": "cap", "a": a, "b": b, "ra": ra, "rb": rb, "bone": bone, "k": k}

HX, FX = 0.11, 0.095       # leg planes (GAME CHOICE; side photo; body half-width 0.16-0.17 m: GAME CHOICE)
SCAP = (700, 380); SHOULDER = (665, 470); ELBOW = (705, 550); CARPUS = (712, 645); FTOE = (700, GROUND)
HIP = (1000, 400); STIFLE = (975, 500); HOCK = (1035, 600); HTOE = (1040, GROUND)
SOLIDS = [
    E(P3(0, 860, 455), (0.17, 0.26, 0.50), "spine", 0.08),            # barrel: back 360, belly 550
    E(P3(0, 725, 460), (0.16, 0.26, 0.17), "chest", 0.08),            # chest and shoulders
    E(P3(0, 1015, 430), (0.17, 0.24, 0.15), "pelvis", 0.08),          # haunch: rump rear 1067
    Cap(P3(0, 680, 445), P3(0, 590, 395), 0.13, 0.085, "neck", 0.06), # neck with its mane
    E(P3(0, 518, 385), (0.075, 0.09, 0.22), "head", 0.04, rot_x(math.radians(-19))),   # head: poll 590/357 -> nose 438/410
    E(P3(0, 458, 410), (0.055, 0.06, 0.06), "head", 0.03),            # muzzle
    E(P3(0, 1062, 395), (0.04, 0.06, 0.035), "tail", 0.02),           # short tail
]
for s, x in (("L", 1), ("R", -1)):
    SOLIDS += [E((0.055 * x, Y(345), zz(600)), (0.015, 0.05, 0.03), "ear" + s, 0.015, rot_z(math.radians(-35 * x))),
               # antlers (small, a cow's): beam from the base back and up, a brow tine forward (photo)
               Cap((0.035 * x, Y(345), zz(583)), (0.06 * x, Y(320), zz(603)), 0.018, 0.016, "head", 0.01),
               Cap((0.06 * x, Y(320), zz(603)), (0.075 * x, Y(305), zz(640)), 0.016, 0.012, "head", 0.008),
               Cap((0.045 * x, Y(335), zz(590)), (0.05 * x, Y(336), zz(545)), 0.012, 0.009, "head", 0.008),
               Cap(P3(FX * x, *SCAP), P3(FX * x, *SHOULDER), 0.04, 0.055, "upper" + s, 0.04),
               Cap(P3(FX * x, *SHOULDER), P3(FX * x, *ELBOW), 0.065, 0.05, "fore" + s, 0.04),
               Cap(P3(FX * x, *ELBOW), P3(FX * x, *CARPUS), 0.05, 0.036, "fore" + s, 0.02),
               Cap(P3(FX * x, *CARPUS), P3(FX * x, FTOE[0] + 8, FTOE[1] - 12), 0.032, 0.029, "cannonF" + s, 0.012),
               E(P3(FX * x, FTOE[0] + 5, FTOE[1] - 7), (0.045, 0.026, 0.05), "cannonF" + s, 0.012),          # the broad hoof
               Cap(P3(HX * x, *HIP), P3(HX * x, *STIFLE), 0.10, 0.065, "thigh" + s, 0.05),
               Cap(P3(HX * x, *STIFLE), P3(HX * x, *HOCK), 0.065, 0.042, "gaskin" + s, 0.02),
               Cap(P3(HX * x, *HOCK), P3(HX * x, HTOE[0] + 2, HTOE[1] - 12), 0.034, 0.029, "cannonH" + s, 0.012),
               E(P3(HX * x, HTOE[0] - 3, HTOE[1] - 7), (0.045, 0.026, 0.05), "cannonH" + s, 0.012)]

BONES = [("root", None, (0, 0, 0)), ("pelvis", "root", P3(0, 990, 405)), ("spine", "pelvis", P3(0, 860, 420)), ("chest", "spine", P3(0, 740, 420)),
         ("neck", "chest", P3(0, 680, 430)), ("head", "neck", P3(0, 595, 380)), ("tail", "pelvis", P3(0, 1060, 380))]
for s, x in (("L", 1), ("R", -1)):
    BONES += [("ear" + s, "head", (0.05 * x, Y(360), zz(598))),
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
BACK, SIDE, FLANK, CHEST, NECK, HEAD, FACE, WHITE, ANTLER, LEG, EYE = (C(152, 128, 116), C(131, 116, 116), C(83, 63, 56), C(101, 79, 71),
    C(150, 132, 124), C(57, 46, 46), C(28, 25, 25), C(218, 207, 204), C(64, 59, 56), C(70, 54, 46), C(10, 9, 9))
EYES = [np.array((0.06 * x, Y(381), zz(533))) for x in (1, -1)]
def colour(P, N):
    n = len(P); x, y, z = P[:, 0], P[:, 1], P[:, 2]; up = N[:, 1]
    R = lambda c: c[None, :].repeat(n, 0); full = lambda v: np.full(n, v)
    c = mix(R(FLANK), mix(R(SIDE), R(BACK), (up - 0.3) / 0.5), (y - Y(520)) / (Y(420) - Y(520)))     # dark low flank, pale back
    c = np.where((noise(P, 0.012) < 0.25)[:, None], mix(c, R(FLANK), full(0.5)), c)                   # the moulting coat (patches: photo)
    neck = (z < zz(690)) & (z > zz(570)); c = np.where(neck[:, None], mix(c, R(NECK), full(0.75)), c)
    chest = (z < zz(740)) & (y < Y(480)) & (N[:, 2] < 0); c = np.where(chest[:, None], mix(c, R(CHEST), full(0.6)), c)
    head = z < zz(575); c = np.where(head[:, None], R(HEAD), c)
    face = z < zz(520); c = np.where((face & (np.abs(x) < 0.07))[:, None], mix(R(FACE), R(HEAD), noise(P, 0.02) * 0.3), c)
    legs = (y < Y(560)) & (np.abs(x) > 0.05); c = np.where(legs[:, None], R(LEG), c)
    socks = (y < Y(712)) & (y > Y(728)); c = np.where(socks[:, None], R(WHITE) * 0.9, c)
    c = np.where((y < Y(728))[:, None], R(FACE), c)                                                     # hooves
    rump = (z > zz(1045)) & (y > Y(500)) & (N[:, 2] > 0.2); c = np.where(rump[:, None], R(WHITE), c)
    antler = (y > Y(350)) & (np.abs(x) > 0.025) & (z < zz(650)) & (z > zz(535)); c = np.where(antler[:, None], R(ANTLER), c)
    for e in EYES:
        d = np.linalg.norm(P - e, axis=1); c = np.where((d < 0.016)[:, None], R(EYE), c)
    return c

ungulate.install(globals())
# spine, hind_c, fore_c, lift, pitch: fitted by tools/animal_tune.py 2026-11-05 (body drop held to 5 cm walking, 10 cm galloping):
#   walk worst IK miss 0.0 mm; gallop 53.3 mm (A&J duty 0.42 over a 2.8 m stride)
FIT = {"walk": (0.009, 0.710, -0.151, -0.040, 5.8), "run": (0.019, 0.668, -0.080, -0.100, 2.3)}
CLIPS = ungulate.clips(globals())
