"""Snowshoe hare (Lepus americanus), summer coat, for tools/animal_body.py (2026-11-05).
SIZES (adult): mass 1.43-1.55 kg, total length 413-518 mm, hind foot 117-147 mm, ear 62-70 mm from the notch (Animal Diversity Web,
Lepus americanus). Femur: Sylvilagus floridanus 81.8 mm, Lepus europaeus 132.4 mm (Cermak et al., Acta Palaeontol. Pol. 52:447, Table 3);
L. americanus has no published value we found -> 95 mm, L. europaeus scaled by mass^(1/3) to 1.5 kg (GAME CHOICE scaling). Tibia (knee
to heel here) in the cottontail's ratio (the crural index of Lepus is "close to" Sylvilagus, same paper).
SHAPE AND POSE measured off a reference photo: "Lepus americanus PGJ 03.jpg" (Wikimedia Commons, Cephas, CC BY-SA 4.0, parc national
des Grands-Jardins, Quebec, 2024-06-10; the 960 px rendition), a hare crouched side-on facing left. Scale from the hind foot lying on
the ground: 270 px for 132 mm (ADW middle) -> 0.00049 m/px. Measured points (960 px image): nose 210/343, eye 299/261, ear tip 390/7,
ear base 380/190, back top 700/203, rump about 975 (the photo cuts it at 960), belly 610/508, fore elbow 505/500, wrist 510/600, paw toes
385/628, hind heel 900/575, foot along the ground to 600-645. Ground row 628 (the forepaws; the hind foot reads ~25 px higher -- the
body is turned a little; the feet are put on one ground: GAME CHOICE). The hip and knee are hidden by fur: hip in the haunch at 870/420
(GAME CHOICE), knee placed by the femur length.
The rest pose is this crouch (feet planted, legs folded): the same posture as the cottontail's rest pose (belly 0.06 m off the ground in
both). "L. americanus employs the rabbit type of locomotion" (Averianov 1995, cited in the same Acta paper) -> the cottontail's half-bound.
COAT sampled in the browser (median of 9 x 9 px) and white-balanced on the white forefoot (the photo has a green-blue cast from shade
and grass): back 135/127/112, back2 134/125/100, side 121/116/104, flank 104/98/79, head 159/128/98, cheek 175/148/108, chest
172/147/126, ear inside 190/150/144, ear back 169/154/151; white belly, chin and feet (the hind feet white even in summer: ADW
"the feet ... white"? -- the photo: white feet). Ear tips rimmed dark (photo). Eye ring pale (photo 189/189/174).
GAIT: the half-bound (as the cottontail). Stride and duty factors from Alexander & Jayes 1983.
  HOP 1.68 m/s: the trot-gallop transition of a 1.5 kg mammal (Heglund & Taylor 1988: 1.54 M^0.216).
  RUN 12.1 m/s: "At top speed, a snowshoe hare can travel up to 27 mile per hour" (ADW).
GAME CHOICES: as the cottontail (forefoot lead/trail, bounce, pitch, spine flex capped, paw angles, the idle).
"""
import math
import numpy as np
from animal_body import rot_x, rot_y, rot_z, ik2

NAME = "SnowshoeHare"
SOURCES = ["ADW Lepus americanus", "Cermak et al. Acta Palaeontol. Pol. 52:447", "Wikimedia Commons: Lepus americanus PGJ 03.jpg (Cephas, CC BY-SA 4.0)",
           "Heglund & Taylor 1988", "Alexander & Jayes 1983", "Evol. Biol. 2022 doi 10.1007/s11692-022-09584-y", "bioRxiv 10.1101/2022.02.02.478798"]
PX = 0.00049; X0 = 592; GROUND = 628
PHOTO = "https://commons.wikimedia.org/wiki/File:Lepus_americanus_PGJ_03.jpg"
def zz(x): return (x - X0) * PX
def Y(y): return (GROUND - y) * PX
def P3(x, xpx, ypx): return (x, Y(ypx), zz(xpx))

BOX = ((-0.11, -0.005, -0.22), (0.11, 0.32, 0.22)); GRID = 0.0025; SKIN_SIGMA = 0.008
LOD_TRIS = [3000, 800, 220]; TEX = [512, 256, 128]; LOD_MIN_M = 13; GLOSS = 0.12

def E(c, r, bone, k=0.012, rot=None): return {"kind": "ell", "c": c, "r": r, "bone": bone, "k": k, "rot": rot}
def Cap(a, b, ra, rb, bone, k=0.010): return {"kind": "cap", "a": a, "b": b, "ra": ra, "rb": rb, "bone": bone, "k": k}

HX, FX = 0.050, 0.028      # leg planes (GAME CHOICE, the cottontail's x 1.1)
HIP = (870, 420); KNEE = (767, 577); HEEL = (915, 600); TOEP = (645, 624)
SCAP = (450, 330); ELBOW = (505, 500); WRIST = (510, 600); PAWT = (385, 626)
SOLIDS = [
    E(P3(0, 868, 395), (0.078, 0.072, 0.053), "pelvis", 0.03),        # haunch / rump: 255..545 rows, 765..975 px
    E(P3(0, 645, 372), (0.074, 0.081, 0.100), "spine", 0.03),         # middle: back 205, belly 540 (white belly hair)
    E(P3(0, 455, 380), (0.062, 0.076, 0.066), "chest", 0.03),         # chest: 225..535 (the back line runs on from the head)
    Cap(P3(0, 420, 318), P3(0, 365, 285), 0.052, 0.043, "neck", 0.025),
    E(P3(0, 318, 292), (0.040, 0.043, 0.047), "head", 0.02, rot_x(math.radians(-14))),
    E(P3(0, 255, 340), (0.024, 0.025, 0.022), "head", 0.012),         # muzzle (nose at 210)
    E(P3(0, 968, 425), (0.022, 0.026, 0.018), "tail", 0.008),         # tail (25-50 mm; hidden in the photo: GAME CHOICE place)
]
EAR_BASE = Y(195); EAR_Z = zz(382)
for s, x in (("L", 1), ("R", -1)):
    SOLIDS += [E((0.019 * x, Y(108), zz(388)), (0.0065, 0.052, 0.023), "ear" + s, 0.006, rot_z(math.radians(-6 * x)) @ rot_x(math.radians(-3)))]   # tip row 7, into the head at 195
    SOLIDS += [Cap(P3(HX * x, *HIP), P3(HX * x, *KNEE), 0.038, 0.022, "thigh" + s, 0.016),
               Cap(P3(HX * x, *KNEE), P3(HX * x, *HEEL), 0.021, 0.016, "shank" + s, 0.008),
               Cap(P3(HX * x, HEEL[0], HEEL[1] + 6), P3(HX * x, TOEP[0] + 12, TOEP[1] - 4), 0.021, 0.017, "foot" + s, 0.006),   # the big furred foot (photo: about 40 px = 20 mm deep)
               Cap(P3(FX * x, *SCAP), P3(FX * x, *ELBOW), 0.026, 0.016, "upper" + s, 0.018),
               Cap(P3(FX * x, *ELBOW), P3(FX * x, *WRIST), 0.014, 0.012, "fore" + s, 0.006),
               Cap(P3(FX * x, WRIST[0], WRIST[1] + 6), P3(FX * x, PAWT[0] + 8, PAWT[1] - 3), 0.014, 0.012, "paw" + s, 0.005)]

BONES = [("root", None, (0, 0, 0)), ("pelvis", "root", P3(0, 860, 410)), ("spine", "pelvis", P3(0, 650, 370)), ("chest", "spine", P3(0, 470, 390)),
         ("neck", "chest", P3(0, 415, 330)), ("head", "neck", P3(0, 360, 280)), ("tail", "pelvis", P3(0, 950, 420))]
for s, x in (("L", 1), ("R", -1)):
    BONES += [("ear" + s, "head", (0.019 * x, EAR_BASE, EAR_Z)),
              ("thigh" + s, "pelvis", P3(HX * x, *HIP)), ("shank" + s, "thigh" + s, P3(HX * x, *KNEE)), ("foot" + s, "shank" + s, P3(HX * x, *HEEL)),
              ("upper" + s, "chest", P3(FX * x, *SCAP)), ("fore" + s, "upper" + s, P3(FX * x, *ELBOW)), ("paw" + s, "fore" + s, P3(FX * x, *WRIST))]
TOE = {s: P3(HX * x, TOEP[0], GROUND) for s, x in (("L", 1), ("R", -1))}; FINGER = {s: P3(FX * x, PAWT[0], GROUND) for s, x in (("L", 1), ("R", -1))}

# ------------------------------------------------------------------ coat
def _hash(i, j, k):
    h = (i * 73856093) ^ (j * 19349663) ^ (k * 83492791); h = (h ^ (h >> 13)) * 1274126177; return ((h ^ (h >> 16)) & 0xFFFF) / 65535.0
def noise(P, cell):
    q = np.floor(P / cell).astype(np.int64); return _hash(q[:, 0], q[:, 1], q[:, 2])
def mix(a, b, t): return a + (b - a) * np.clip(t, 0, 1)[:, None]
def C(r, g, b): return np.array([r, g, b], np.float32) / 255
BACK, BACK2, SIDE, FLANK, BELLY, CHEST, HEAD, CHEEK, EAR, EARIN, RIM, EYE, RING, TICK, TIP, FEET = (C(135, 127, 112), C(134, 125, 100),
    C(121, 116, 104), C(104, 98, 79), C(222, 222, 220), C(172, 147, 126), C(159, 128, 98), C(175, 148, 108), C(169, 154, 151), C(190, 150, 144),
    C(48, 42, 36), C(25, 22, 22), C(205, 203, 190), C(50, 44, 36), C(190, 176, 150), C(226, 226, 224))
EYES = [np.array((0.031 * x, Y(261), zz(299))) for x in (1, -1)]
def colour(P, N):
    n = len(P); x, y, z = P[:, 0], P[:, 1], P[:, 2]; up = N[:, 1]
    R = lambda c: c[None, :].repeat(n, 0); full = lambda v: np.full(n, v)
    c = mix(mix(R(FLANK), R(SIDE), noise(P, 0.03)), mix(R(BACK), R(BACK2), noise(P, 0.02)), up / 0.6)
    n1 = noise(P, 0.0016); n2 = noise(P + 0.37, 0.0016)                                              # agouti: dark bands, pale tips
    c = np.where((n1 < 0.32)[:, None], mix(c, R(TICK), full(0.45)), c); c = np.where((n2 < 0.20)[:, None], mix(c, R(TIP), full(0.35)), c)
    head = z < zz(400)
    c = np.where((head & (y > Y(300)))[:, None], mix(c, R(HEAD), full(0.6)), c)
    cheek = head & (y < Y(290)) & (y > Y(400)); c = np.where(cheek[:, None], mix(c, R(CHEEK), full(0.6)), c)
    belly = (up < -0.5) & (y < Y(430)); c = np.where(belly[:, None], mix(c, R(BELLY), np.clip((-up - 0.5) * 3.0, 0, 1)), c)
    chest = (z < zz(520)) & (z > zz(300)) & (N[:, 2] < -0.3) & (y < Y(380)); c = np.where(chest[:, None], mix(c, R(CHEST), np.clip(-N[:, 2], 0, 0.8)), c)
    chin = head & (y < Y(380)) & (up < 0); c = np.where(chin[:, None], R(BELLY), c)
    feet = y < Y(560); c = np.where(feet[:, None], mix(c, R(FEET), np.clip((Y(560) - y) / 0.012, 0, 1)), c)   # white feet (photo)
    tail = np.linalg.norm((P - np.array((0, Y(425), zz(968)))) / np.array((0.022, 0.026, 0.018)), axis=1) < 1.3
    c = np.where((tail & (up < 0.3))[:, None], R(BELLY), c)
    ear = y > Y(195); c = np.where(ear[:, None], R(EAR), c)
    c = np.where((ear & (N[:, 2] < -0.4))[:, None], R(EARIN), c); c = np.where((y > Y(30))[:, None], R(RIM), c)
    for e in EYES:
        d = np.linalg.norm(P - e, axis=1); c = np.where((d < 0.0110)[:, None], R(RING), c); c = np.where((d < 0.0072)[:, None], R(EYE), c)
    return c

# ------------------------------------------------------------------ legs by inverse kinematics
G = 9.81
def ang(v): return math.atan2(v[0], v[1])          # angle of a (y, z) vector from +z toward +y
def turn(rest_vec, want_vec): return rot_x(-(ang(want_vec) - ang(rest_vec)))   # rot_x(a) turns angles by -a
def leg_chain(loc, rig, Rw, Tw, root_bone, b1, b2, b3, tip_rest, tip, foot_angle, bend):
    """Places a 3-segment leg (b1 upper, b2 lower, b3 foot/paw) so its tip is at 'tip' (y, z) with the foot at 'foot_angle' to the
    ground (the joint b3 lies at the tip + c (cos a, sin a) toward +z/up). Returns the reach miss (m)."""
    h = rig.head; i = rig.i; top = Tw[i[b1]]; j1 = h[i[b2]]; j2 = h[i[b3]]; t0 = np.array(tip_rest)
    a = np.linalg.norm(j1[1:] - h[i[b1]][1:]); b = np.linalg.norm(j2[1:] - j1[1:]); c = np.linalg.norm(t0[1:] - j2[1:])
    jt = (tip[0] + c * math.sin(foot_angle), tip[1] + c * math.cos(foot_angle))
    mid, ok = ik2((top[1], top[2]), jt, a, b, bend); miss = 0.0
    if not ok:
        L = math.hypot(jt[0] - top[1], jt[1] - top[2]); miss = max(0.0, L - (a + b))
        jt = (top[1] + (jt[0] - top[1]) * (a + b) / L, top[2] + (jt[1] - top[2]) * (a + b) / L) if L > a + b else jt
    Rp = Rw[i[root_bone]]
    R1 = turn((j1[1] - h[i[b1]][1], j1[2] - h[i[b1]][2]), (mid[0] - top[1], mid[1] - top[2]))
    R2 = turn((j2[1] - j1[1], j2[2] - j1[2]), (jt[0] - mid[0], jt[1] - mid[1]))
    R3 = turn((t0[1] - j2[1], t0[2] - j2[2]), (tip[0] - jt[0], tip[1] - jt[1]))
    loc[b1] = (Rp.T @ R1, np.zeros(3)); loc[b2] = (R1.T @ R2, np.zeros(3)); loc[b3] = (R2.T @ R3, np.zeros(3))
    return miss
def rest_angle(heel, toe): return math.atan2(heel[1] - toe[1], heel[2] - toe[2])   # the foot's angle to the ground in the rest pose
HIP_H = P3(0, *HIP)[1]                              # the hip height of the rest pose (Froude h)
def alexander(v):
    Fr = v * v / (G * HIP_H); L = HIP_H * 2.4 * Fr ** 0.34; return L, 0.52 * Fr ** -0.14, 0.52 * Fr ** -0.18

SWING = 0.03   # foot lift in the swing (GAME CHOICE; 3 cm: a 7.5 cm lift put the hind foot through the rump at full stride)
def gait(v, scale_body, spine, hind_c, fore_c, lift, pitch_deg):
    L, DFf, DFh = alexander(v); T = L / v
    def pose(ph, rig):
        loc = {}; miss = 0.0
        bounce = 0.012 * scale_body * max(0, math.sin(2 * math.pi * (ph - DFh)))
        pitch = -math.radians(pitch_deg) * math.sin(2 * math.pi * (ph - 0.25))       # + raises the nose: up at the hind touchdown, down at the fore
        ext = -math.cos(2 * math.pi * ph)                                              # -1 gathered at the hind touchdown, +1 stretched at the fore
        loc["root"] = (np.eye(3), np.array([0, lift + bounce, 0]))
        loc["pelvis"] = (rot_x(pitch), np.array([0, 0, spine * ext])); loc["chest"] = (rot_x(-pitch * 0.6), np.array([0, 0, -spine * ext]))
        loc["head"] = (rot_x(-pitch * 0.4), np.zeros(3)); loc["earL"] = (rot_x(math.radians(18 * scale_body)), np.zeros(3)); loc["earR"] = loc["earL"]
        Rw, Tw = rig.world(loc)
        for side in ("L", "R"):
            Lst = v * T * DFh; q = ph % 1.0                                            # hind: both together, stance [0, DFh)
            if q < DFh: s = q / DFh; tz = hind_c - Lst / 2 + Lst * s; ty = 0.0; fa = math.radians(15 + 109 * s)
            else:
                s = (q - DFh) / (1 - DFh); tz = (hind_c + Lst / 2) - Lst * (0.5 - 0.5 * math.cos(math.pi * s)); ty = SWING * math.sin(math.pi * s); fa = math.radians(124 - 109 * s ** 0.4)   # GAME CHOICE: the long foot folds early in the swing (at 124 deg it stood above the back)
            miss = max(miss, leg_chain(loc, rig, Rw, Tw, "pelvis", "thigh" + side, "shank" + side, "foot" + side, TOE[side], (ty, tz), fa, +1))
            Lsf = v * T * DFf; q = (ph - (0.50 if side == "L" else 0.58)) % 1.0          # fore: lead 0.50, trail 0.58 (GAME CHOICE)
            if q < DFf: s = q / DFf; fz = fore_c - Lsf / 2 + Lsf * s; fy = 0.0; pa = math.radians(25 + 45 * s)
            else:
                s = (q - DFf) / (1 - DFf); fz = (fore_c + Lsf / 2) - Lsf * (0.5 - 0.5 * math.cos(math.pi * s)); fy = SWING * math.sin(math.pi * s); pa = math.radians(70 - 45 * s)
            miss = max(miss, leg_chain(loc, rig, Rw, Tw, "chest", "upper" + side, "fore" + side, "paw" + side, FINGER[side], (fy, fz), pa, -1))
        return loc, miss
    return pose, T, L, DFf, DFh

SIT_DROP = 0.015   # the rest pose is already a crouch; sitting drops it a little more (GAME CHOICE)
def idle(ph, rig):
    """Sitting (the first photo's posture): the body lowered, feet where they stand, legs folded by IK; nibbling twice, ears turning."""
    t = ph * 3.0; loc = {}
    nib = max(0.0, math.sin(2 * math.pi * (t / 1.5))) ** 2
    loc["root"] = (np.eye(3), np.array([0, -SIT_DROP + 0.0015 * math.sin(2 * math.pi * ph * 6), 0]))   # breathing (GAME CHOICE)
    loc["pelvis"] = (rot_x(math.radians(-6)), np.zeros(3))
    loc["neck"] = (rot_x(math.radians(14 * nib)), np.zeros(3)); loc["head"] = (rot_x(math.radians(12 * nib)), np.zeros(3))
    loc["earL"] = (rot_y(math.radians(14 * math.sin(2 * math.pi * ph))), np.zeros(3)); loc["earR"] = (rot_y(math.radians(-10 * math.sin(2 * math.pi * ph + 1.3))), np.zeros(3))
    Rw, Tw = rig.world(loc); miss = 0.0; h = rig.head; i = rig.i
    for side in ("L", "R"):
        toe = np.array(TOE[side]); fin = np.array(FINGER[side])
        miss = max(miss, leg_chain(loc, rig, Rw, Tw, "pelvis", "thigh" + side, "shank" + side, "foot" + side, TOE[side], (toe[1], toe[2]), rest_angle(h[i["foot" + side]], toe) * 0.6, +1))
        miss = max(miss, leg_chain(loc, rig, Rw, Tw, "chest", "upper" + side, "fore" + side, "paw" + side, FINGER[side], (fin[1], fin[2]), rest_angle(h[i["paw" + side]], fin), -1))
    return loc, miss

GAITS = {"hop": (1.68, 1.0), "run": (12.1, 2.5)}
# spine, hind_c, fore_c, lift, pitch: fitted by tools/animal_tune.py 2026-11-05 (spine flex capped at 1.5 cm; body drop up to 5 cm hopping,
#   8 cm running): hop worst IK miss 0.0 mm; run 19.6 mm (12.1 m/s)
FIT = {"hop": (0.003, 0.083, -0.101, -0.014, 5.2), "run": (0.013, 0.052, -0.108, -0.080, 11.1)}
def _clip(name):
    v, sb = GAITS[name]; sp, hc, fc, lf, pd = FIT[name]; return gait(v, sb, sp, hc, fc, lf, pd)
_hop, T_HOP, L_HOP, DFF_HOP, DFH_HOP = _clip("hop"); _run, T_RUN, L_RUN, DFF_RUN, DFH_RUN = _clip("run")
CLIPS = {"hop": {"suffix": "", "seconds": T_HOP, "pose": _hop, "note": "1.68 m/s, stride %.3f m, duty fore %.2f hind %.2f" % (L_HOP, DFF_HOP, DFH_HOP)},
         "run": {"suffix": "Run", "seconds": T_RUN, "pose": _run, "note": "12.1 m/s, stride %.3f m, duty fore %.2f hind %.2f" % (L_RUN, DFF_RUN, DFH_RUN)},
         "idle": {"suffix": "Idle", "seconds": 3.0, "pose": idle, "note": "sitting, nibbling"}}
