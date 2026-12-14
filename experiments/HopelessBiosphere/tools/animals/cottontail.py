"""Eastern cottontail (Sylvilagus floridanus) for tools/animal_body.py (2026-11-04, rebuilt on the owner's standing photo).
SIZES (adult): head and body 430 mm (395-477), mass 0.8-1.53 kg (Animal Diversity Web, Sylvilagus floridanus); total 418 mm, tail 56, hind
foot 92, ear 52 mm from the notch (Mammals of Texas online, TTU).
SHAPE AND POSE built on the owner's reference photo, a cottontail standing with its legs out (research/refs/cottontail_standing_owner.webp,
supplied 2026-11-04; facing left): nose (x 218) to tail tip (x 785) = 567 px for head + body 430 mm + the visible tail -> 0.000811 m/px;
ground at row 448. Measured points: nose 218/240, eye 285/182, back 450/155 to 650/165, rump 750/240, tail puff 757/325, belly 550/380;
foreleg elbow 430/360, wrist 440/430, paw toes 400/448; hind hip 650/290, knee 625/395, heel 700/435, foot along the ground to 560/446
(0.113 m with claws: hind foot 92 mm + claws). The rest (modelling) pose IS this standing pose: legs are real legs. The sitting idle folds
them by inverse kinematics with the feet planted (the first reference, research/refs/cottontail_side_commons_morpeth.jpg, Wikimedia
Commons: a cottontail sitting, used for the coat).
COAT colours sampled from the daylight photo (median of 9 x 9 px; the standing photo is in evening light): back 122/102/91 and 152/125/103,
belly 236/237/240, legs 200/150/101, nape 193/145/102, head 151/132/113, ear 169/159/153; white tail underside and belly; dark-rimmed ears,
pale eye ring (Mammals of Texas: "upperparts deep ochraceous buff, heavily lined with blackish ... underparts, including tail, white").
GAIT: the half-bound (hind feet together, forefeet one after the other; Gambaryan 1974 as cited by Evol. Biol. 2022, doi
10.1007/s11692-022-09584-y). Stride and duty factors from Alexander & Jayes 1983 (J. Zool. 201:135): L/h = 2.4 Fr^0.34, duty fore 0.52
Fr^-0.14, hind 0.52 Fr^-0.18, Fr = v^2/(g h), h = the hip height of this pose.
  HOP 1.60 m/s: the slowest gallop of a 1.2 kg mammal (Heglund & Taylor 1988, J. Exp. Biol. 138:301: 1.54 M^0.216 m/s at 4.19 M^-0.150 /s).
  RUN 8.1 m/s: top speed 29-40 km/h (Evol. Biol. 2022 Table 2; ADW "up to 18 miles per hour"); escape is "a rapid and zig-zag series of
      bounds" to cover (ADW).
  Hind foot in stance turns 15 -> 124 deg to the ground (bioRxiv 10.1101/2022.02.02.478798: foot angle 15.0-123.9 deg).
GAME CHOICES: forefoot lead/trail at 0.50/0.58 of the stride; body bounce, pitch, spine flex (capped at +-1.5 cm); forepaw angle 25-70 deg;
the idle (3 s: sitting, nibbling twice, ears turning). Posture numbers fitted by tools/animal_tune.py to the least IK miss.
"""
import math
import numpy as np
from animal_body import rot_x, rot_y, rot_z, ik2

NAME = "Cottontail"
SOURCES = ["ADW Sylvilagus floridanus", "Mammals of Texas online (TTU)", "owner's standing photo 2026-11-04", "Wikimedia Commons photo, Morpeth 2025-07-05",
           "Heglund & Taylor 1988", "Alexander & Jayes 1983", "Evol. Biol. 2022 doi 10.1007/s11692-022-09584-y", "bioRxiv 10.1101/2022.02.02.478798"]
PX = 0.000811; X0 = 490; GROUND = 448
PHOTO = "../../research/refs/cottontail_standing_owner.webp"
def zz(x): return (x - X0) * PX            # photo x -> model z (the photo faces left = forward = -z)
def Y(y): return (GROUND - y) * PX         # photo row -> height (m)
def P3(x, xpx, ypx): return (x, Y(ypx), zz(xpx))

BOX = ((-0.10, -0.005, -0.25), (0.10, 0.37, 0.26)); GRID = 0.0025; SKIN_SIGMA = 0.008
LOD_TRIS = [3000, 800, 220]; TEX = [512, 256, 128]; LOD_MIN_M = 13; GLOSS = 0.12

def E(c, r, bone, k=0.012, rot=None): return {"kind": "ell", "c": c, "r": r, "bone": bone, "k": k, "rot": rot}
def Cap(a, b, ra, rb, bone, k=0.010): return {"kind": "cap", "a": a, "b": b, "ra": ra, "rb": rb, "bone": bone, "k": k}

HX, FX = 0.045, 0.026      # hind and fore leg planes (half the body width at hips / shoulders; the photos are side views: GAME CHOICE)
SOLIDS = [
    E(P3(0, 668, 272), (0.078, 0.094, 0.076), "pelvis", 0.03),        # haunch / rump
    E(P3(0, 540, 262), (0.072, 0.092, 0.110), "spine", 0.03),         # middle (back 155 to belly 380)
    E(P3(0, 405, 280), (0.060, 0.090, 0.068), "chest", 0.03),         # chest
    Cap(P3(0, 385, 228), P3(0, 340, 196), 0.042, 0.037, "neck", 0.025),
    E(P3(0, 298, 200), (0.040, 0.047, 0.056), "head", 0.02, rot_x(math.radians(-12))),
    E(P3(0, 245, 243), (0.025, 0.026, 0.027), "head", 0.012),         # muzzle
    E(P3(0, 757, 325), (0.030, 0.036, 0.024), "tail", 0.008),         # tail puff
]
EAR_BASE = Y(125); EAR_Z = zz(318)
for s, x in (("L", 1), ("R", -1)):
    SOLIDS += [E((0.018 * x, Y(78), zz(322)), (0.006, 0.056, 0.025), "ear" + s, 0.006, rot_z(math.radians(-6 * x)) @ rot_x(math.radians(4)))]   # tip row 18, base row 135 (into the head)
    SOLIDS += [Cap(P3(HX * x, 650, 290), P3(HX * x, 625, 395), 0.036, 0.022, "thigh" + s, 0.016),     # thigh inside the haunch
               Cap(P3(HX * x, 625, 395), P3(HX * x, 700, 432), 0.017, 0.012, "shank" + s, 0.008),
               Cap(P3(HX * x, 700, 438), P3(HX * x, 562, 445), 0.013, 0.010, "foot" + s, 0.006),
               Cap(P3(FX * x, 405, 250), P3(FX * x, 430, 360), 0.024, 0.015, "upper" + s, 0.018),     # from the top of the shoulder blade (row 250, below the back line)
               Cap(P3(FX * x, 430, 360), P3(FX * x, 440, 430), 0.013, 0.011, "fore" + s, 0.006),
               Cap(P3(FX * x, 440, 435), P3(FX * x, 402, 445), 0.011, 0.009, "paw" + s, 0.005)]

BONES = [("root", None, (0, 0, 0)), ("pelvis", "root", P3(0, 650, 285)), ("spine", "pelvis", P3(0, 540, 265)), ("chest", "spine", P3(0, 420, 275)),
         ("neck", "chest", P3(0, 385, 228)), ("head", "neck", P3(0, 335, 192)), ("tail", "pelvis", P3(0, 735, 315))]
for s, x in (("L", 1), ("R", -1)):
    BONES += [("ear" + s, "head", (0.018 * x, EAR_BASE, EAR_Z)),
              ("thigh" + s, "pelvis", P3(HX * x, 650, 290)), ("shank" + s, "thigh" + s, P3(HX * x, 625, 395)), ("foot" + s, "shank" + s, P3(HX * x, 700, 436)),
              ("upper" + s, "chest", P3(FX * x, 405, 250)), ("fore" + s, "upper" + s, P3(FX * x, 430, 360)), ("paw" + s, "fore" + s, P3(FX * x, 440, 433))]
TOE = {s: P3(HX * x, 562, 446) for s, x in (("L", 1), ("R", -1))}; FINGER = {s: P3(FX * x, 402, 446) for s, x in (("L", 1), ("R", -1))}

# ------------------------------------------------------------------ coat
def _hash(i, j, k):
    h = (i * 73856093) ^ (j * 19349663) ^ (k * 83492791); h = (h ^ (h >> 13)) * 1274126177; return ((h ^ (h >> 16)) & 0xFFFF) / 65535.0
def noise(P, cell):
    q = np.floor(P / cell).astype(np.int64); return _hash(q[:, 0], q[:, 1], q[:, 2])
def mix(a, b, t): return a + (b - a) * np.clip(t, 0, 1)[:, None]
def C(r, g, b): return np.array([r, g, b], np.float32) / 255
BACK, BACK2, SIDE, BELLY, CHEST, LEG, NAPE, HEAD, EAR, EARIN, RIM, EYE, RING, TICK, TIP = (C(122, 102, 91), C(152, 125, 103), C(160, 148, 132),
    C(236, 237, 240), C(200, 198, 196), C(200, 150, 101), C(193, 145, 102), C(151, 132, 113), C(150, 130, 116), C(186, 150, 140), C(70, 60, 55),
    C(25, 25, 30), C(222, 214, 196), C(55, 45, 38), C(205, 186, 156))
EYES = [np.array((0.032 * x, Y(182), zz(285))) for x in (1, -1)]
def colour(P, N):
    n = len(P); x, y, z = P[:, 0], P[:, 1], P[:, 2]; up = N[:, 1]
    R = lambda c: c[None, :].repeat(n, 0); full = lambda v: np.full(n, v)
    c = mix(R(SIDE), mix(R(BACK), R(BACK2), noise(P, 0.02)), up / 0.6)
    n1 = noise(P, 0.0016); n2 = noise(P + 0.37, 0.0016)                                              # agouti: dark bands, pale tips
    c = np.where((n1 < 0.30)[:, None], mix(c, R(TICK), full(0.42)), c); c = np.where((n2 < 0.22)[:, None], mix(c, R(TIP), full(0.35)), c)
    head = z < zz(370)
    c = np.where((head & (y > Y(290)))[:, None], mix(c, R(HEAD), full(0.6)), c)
    nape = (z > zz(372)) & (z < zz(420)) & (y > Y(215)) & (up > 0.3); c = np.where(nape[:, None], mix(c, R(NAPE), full(0.55)), c)
    legs = y < Y(385); c = np.where(legs[:, None], mix(c, R(LEG), np.clip((Y(385) - y) / 0.02, 0, 0.85)), c)
    belly = (up < -0.55) & (y < Y(320)) & ~head; c = np.where(belly[:, None], mix(c, R(BELLY), np.clip((-up - 0.55) * 3.0, 0, 1)), c)   # white underneath only (photo)
    chest = (z < zz(420)) & (z > zz(250)) & (N[:, 2] < -0.3) & (y < Y(290)); c = np.where(chest[:, None], mix(c, R(CHEST), np.clip(-N[:, 2], 0, 0.9)), c)
    tail = np.linalg.norm((P - np.array((0, Y(325), zz(757)))) / np.array((0.03, 0.04, 0.03)), axis=1) < 1.25
    c = np.where((tail & (up < 0.7))[:, None], R(BELLY), c)
    ear = y > Y(128); c = np.where(ear[:, None], R(EAR), c)
    c = np.where((ear & (N[:, 2] < -0.4))[:, None], R(EARIN), c); c = np.where((y > Y(18))[:, None], R(RIM), c)
    for e in EYES:
        d = np.linalg.norm(P - e, axis=1); c = np.where((d < 0.0115)[:, None], R(RING), c); c = np.where((d < 0.0075)[:, None], R(EYE), c)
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
HIP_H = P3(0, 650, 290)[1]                          # 0.128 m: the hip height of the standing pose (Froude h)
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
                s = (q - DFh) / (1 - DFh); tz = (hind_c + Lst / 2) - Lst * (0.5 - 0.5 * math.cos(math.pi * s)); ty = SWING * math.sin(math.pi * s); fa = math.radians(124 - 109 * s)
            miss = max(miss, leg_chain(loc, rig, Rw, Tw, "pelvis", "thigh" + side, "shank" + side, "foot" + side, TOE[side], (ty, tz), fa, +1))
            Lsf = v * T * DFf; q = (ph - (0.50 if side == "L" else 0.58)) % 1.0          # fore: lead 0.50, trail 0.58 (GAME CHOICE)
            if q < DFf: s = q / DFf; fz = fore_c - Lsf / 2 + Lsf * s; fy = 0.0; pa = math.radians(25 + 45 * s)
            else:
                s = (q - DFf) / (1 - DFf); fz = (fore_c + Lsf / 2) - Lsf * (0.5 - 0.5 * math.cos(math.pi * s)); fy = SWING * math.sin(math.pi * s); pa = math.radians(70 - 45 * s)
            miss = max(miss, leg_chain(loc, rig, Rw, Tw, "chest", "upper" + side, "fore" + side, "paw" + side, FINGER[side], (fy, fz), pa, -1))
        return loc, miss
    return pose, T, L, DFf, DFh

SIT_DROP = 0.045   # the sitting body is lower than the standing photo: rump 0.21 vs 0.24 m in the two photos at their own scales (GAME CHOICE rounding)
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

GAITS = {"hop": (1.60, 1.0), "run": (8.1, 2.5)}
# spine, hind_c, fore_c, lift, pitch: fitted by tools/animal_tune.py (spine flex capped at 1.5 cm; body drop up to 2 cm hopping, 8 cm running):
#   hop worst IK miss 0.0 mm (body 1.6 cm under the standing photo); run 27.0 mm (the 1.18 m stride at 8.1 m/s; a 22 ms stance at 13.5 cm a frame)
FIT = {"hop": (0.015, 0.048, -0.086, -0.016, 2.6), "run": (0.013, 0.068, -0.092, -0.080, 13.5)}
def _clip(name):
    v, sb = GAITS[name]; sp, hc, fc, lf, pd = FIT[name]; return gait(v, sb, sp, hc, fc, lf, pd)
_hop, T_HOP, L_HOP, DFF_HOP, DFH_HOP = _clip("hop"); _run, T_RUN, L_RUN, DFF_RUN, DFH_RUN = _clip("run")
CLIPS = {"hop": {"suffix": "", "seconds": T_HOP, "pose": _hop, "note": "1.60 m/s, stride %.3f m, duty fore %.2f hind %.2f" % (L_HOP, DFF_HOP, DFH_HOP)},
         "run": {"suffix": "Run", "seconds": T_RUN, "pose": _run, "note": "8.1 m/s, stride %.3f m, duty fore %.2f hind %.2f" % (L_RUN, DFF_RUN, DFH_RUN)},
         "idle": {"suffix": "Idle", "seconds": 3.0, "pose": idle, "note": "sitting, nibbling"}}
