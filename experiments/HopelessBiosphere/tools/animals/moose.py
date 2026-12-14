"""Moose (Alces alces), adult cow, for tools/animal_body.py (2026-11-05).
SIZES: cows 270-400 kg, length 2.3-3.0 m (bulls 360-600 kg, 2.4-3.1 m), up to 2.3 m at the shoulder, ears 250 mm, tail 80-120 mm;
"Maximum speeds have been clocked at 56 km/hr and sustained speeds at 9.6 km/hr"; "the least social species among cervids, remaining
fairly solitary" (Animal Diversity Web, Alces alces). Alaska cows 360-590 kg (FEIS Alces americanus).
WHY A COW: no antlers to model or shed by season; a bull with antlers can come later (GAME CHOICE).
SHAPE AND POSE measured off a reference photo: "Cameron Pass Moose 2 (6171191228).jpg" (Wikimedia Commons, KimonBerlin, CC BY-SA 2.0,
Colorado, 2011-08-14; the 1280 px rendition), a cow side-on facing left, legs visible. Scale from the length: nose (x 95) to rump (x 718)
= 623 px for 2.65 m (ADW cow length, middle of 2.3-3.0) -> 0.0043 m/px; check: withers 120 -> 1.84 m over the ground row 550 (ADW: up to
2.3 m). Measured points (1280 px image): nose 95/290, eye 170/225, ear tips 165/128 and 238/125, poll 250/185, withers (hump) 392/120,
back 500-650 at 125, rump top 690/140, rump rear 718/230, belly 480/360, chest bottom 340/365, fore elbow 365/365, carpus 375/450,
fetlock 372/520; hind stifle 622/330, hock 680/445, fetlock 695/530; the cow's white vulval patch at 705/215. The hooves are in grass
and the near and far hooves stand at rows 530-567 (perspective): one ground row 550 (GAME CHOICE). Hip and shoulder joints are hidden:
hip 655/215, shoulder blade top 412/150, point of shoulder 352/288 (GAME CHOICE inside the outline). The rest pose stands square (both legs of a pair together; the photo
cow is mid-step): GAME CHOICE, for clean skinning.
COAT sampled in the browser (median 9 x 9 px; overcast light, the white patch reads 153/145/147, near neutral): lit back and hump
137-146/122-126/125-128 (grizzled), head 78/72/79, muzzle 98/78/80, nose 50/42/43, ear 130/118/128, upper legs 134/124/126, lower
fore 86/75/73. The shaded sides read 19-28/22-32/29-41: too dark to be the albedo (the sky lights the back only) -> body 58/47/43
(GAME CHOICE: the dark brown between the shaded side and the lit back).
GAITS (no moose-specific kinematics found):
  WALK lateral sequence (hind, same-side fore 0.25 later: Hildebrand's ungulate walk), at Froude 0.10 (v^2 / g h, h = hip height
       1.44 m) = 1.19 m/s (GAME CHOICE: a browsing walk at the low end of Alexander & Jayes' walking range). Stride and duty factors
       from Alexander & Jayes 1983 (L/h = 2.4 Fr^0.34; duty fore 0.52 Fr^-0.14, hind 0.52 Fr^-0.18).
  RUN  the preferred gallop of a 335 kg mammal (Heglund & Taylor 1988: 2.78 M^0.176 = 7.73 m/s at 4.44 M^-0.156 = 1.79 Hz; ADW top
       speed 56 km/h = 15.6 m/s), transverse gallop footfalls LH 0, RH 0.12, LF 0.45, RF 0.57 (GAME CHOICE), duty factors A&J.
  IDLE standing, browsing: the head lowers and rises, ears turn, tail flicks (GAME CHOICE).
"""
import math
import numpy as np
from animal_body import rot_x, rot_y, rot_z, ik2

NAME = "Moose"
SOURCES = ["ADW Alces alces", "FEIS Alces americanus", "Wikimedia Commons: Cameron Pass Moose 2 (6171191228).jpg (KimonBerlin, CC BY-SA 2.0)",
           "Heglund & Taylor 1988", "Alexander & Jayes 1983"]
PX = 0.0043; X0 = 405; GROUND = 550
PHOTO = "https://commons.wikimedia.org/wiki/File:Cameron_Pass_Moose_2_(6171191228).jpg"
def zz(x): return (x - X0) * PX
def Y(y): return (GROUND - y) * PX
def P3(x, xpx, ypx): return (x, Y(ypx), zz(xpx))

BOX = ((-0.46, -0.02, -1.45), (0.46, 1.95, 1.45)); GRID = 0.012; SKIN_SIGMA = 0.045
LOD_TRIS = [4000, 1200, 350]; TEX = [1024, 512, 256]; LOD_MIN_M = 40; GLOSS = 0.15

def E(c, r, bone, k=0.06, rot=None): return {"kind": "ell", "c": c, "r": r, "bone": bone, "k": k, "rot": rot}
def Cap(a, b, ra, rb, bone, k=0.05): return {"kind": "cap", "a": a, "b": b, "ra": ra, "rb": rb, "bone": bone, "k": k}

HX, FX = 0.18, 0.15        # leg planes (GAME CHOICE; side photo). Body half-widths 0.25-0.27 m: GAME CHOICE (no width measured; a front
                           # photo, CabotMoose.jpg, is at an angle) -> model volume about 0.8 m3 for a 335 kg cow (fur and the ellipsoid fit)
SCAP = (412, 150); SHOULDER = (352, 288); ELBOW = (365, 365); CARPUS = (375, 450); FTOE = (360, GROUND)   # the fore chain starts at the
# top of the shoulder blade (withers): in an ungulate the scapula swings with the leg; humerus + forearm move as one IK segment (GAME CHOICE)
HIP = (655, 215); STIFLE = (622, 330); HOCK = (680, 445); HTOE = (692, GROUND)
SOLIDS = [
    E(P3(0, 530, 245), (0.27, 0.50, 0.80), "spine", 0.12),            # barrel: back 125, belly 365
    E(P3(0, 395, 250), (0.25, 0.52, 0.34), "chest", 0.12),            # chest and shoulders
    E(P3(0, 400, 170), (0.16, 0.20, 0.30), "chest", 0.10),            # the hump over the withers (top 120)
    E(P3(0, 660, 235), (0.26, 0.44, 0.27), "pelvis", 0.12),           # haunch: rump top 140, rear 718
    Cap(P3(0, 350, 235), P3(0, 260, 215), 0.27, 0.21, "neck", 0.10),  # short thick neck
    E(P3(0, 192, 233), (0.13, 0.175, 0.33), "head", 0.06, rot_x(math.radians(-28))),   # long head, nose down (poll 250/185 -> nose 95/290)
    E(P3(0, 122, 288), (0.12, 0.12, 0.12), "head", 0.05),             # the overhanging muzzle
    Cap(P3(0, 165, 285), P3(0, 275, 280), 0.09, 0.12, "head", 0.06),  # jaw and throat (photo throat at row 290)
    Cap(P3(0, 228, 300), P3(0, 232, 335), 0.045, 0.03, "head", 0.03), # the bell (dewlap), small on a cow; moves with the head
    E(P3(0, 716, 195), (0.05, 0.08, 0.04), "tail", 0.03),             # tail 80-120 mm
]
for s, x in (("L", 1), ("R", -1)):
    SOLIDS += [E((0.11 * x, Y(166), zz(208)), (0.025, 0.13, 0.06), "ear" + s, 0.02, rot_z(math.radians(-25 * x)) @ rot_x(math.radians(30))),   # ears 250 mm
               Cap(P3(FX * x, *SCAP), P3(FX * x, *SHOULDER), 0.06, 0.08, "upper" + s, 0.06),
               Cap(P3(FX * x, *SHOULDER), P3(FX * x, *ELBOW), 0.12, 0.09, "fore" + s, 0.07),
               Cap(P3(FX * x, *ELBOW), P3(FX * x, *CARPUS), 0.075, 0.055, "fore" + s, 0.03),
               Cap(P3(FX * x, *CARPUS), P3(FX * x, FTOE[0] + 8, FTOE[1] - 12), 0.05, 0.045, "cannonF" + s, 0.02),
               E(P3(FX * x, FTOE[0] + 4, FTOE[1] - 6), (0.06, 0.05, 0.08), "cannonF" + s, 0.02),            # hoof
               Cap(P3(HX * x, *HIP), P3(HX * x, *STIFLE), 0.17, 0.11, "thigh" + s, 0.08),
               Cap(P3(HX * x, *STIFLE), P3(HX * x, *HOCK), 0.10, 0.06, "gaskin" + s, 0.03),
               Cap(P3(HX * x, *HOCK), P3(HX * x, HTOE[0] + 2, HTOE[1] - 12), 0.05, 0.045, "cannonH" + s, 0.02),
               E(P3(HX * x, HTOE[0] - 4, HTOE[1] - 6), (0.06, 0.05, 0.08), "cannonH" + s, 0.02)]

BONES = [("root", None, (0, 0, 0)), ("pelvis", "root", P3(0, 640, 220)), ("spine", "pelvis", P3(0, 530, 230)), ("chest", "spine", P3(0, 420, 230)),
         ("neck", "chest", P3(0, 345, 230)), ("head", "neck", P3(0, 255, 205)), ("tail", "pelvis", P3(0, 712, 175))]
for s, x in (("L", 1), ("R", -1)):
    BONES += [("ear" + s, "head", (0.10 * x, Y(178), zz(212))),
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
BODY, BACK, HEAD, MUZZLE, NOSE, EAR, LEGUP, LEGLOW, HOOF, PATCH, EYE = (C(58, 47, 43), C(112, 98, 92), C(80, 68, 62), C(98, 78, 72),
    C(50, 42, 40), C(120, 106, 100), C(140, 128, 120), C(92, 80, 74), C(30, 26, 24), C(205, 200, 196), C(15, 12, 12))
EYES = [np.array((0.11 * x, Y(225), zz(172))) for x in (1, -1)]
def colour(P, N):
    n = len(P); x, y, z = P[:, 0], P[:, 1], P[:, 2]; up = N[:, 1]
    R = lambda c: c[None, :].repeat(n, 0); full = lambda v: np.full(n, v)
    c = mix(R(BODY), R(BACK), (up - 0.4) / 0.5 * (0.6 + 0.4 * noise(P, 0.05)))              # the grizzled hump and back
    c = np.where((noise(P, 0.008) < 0.25)[:, None], mix(c, R(BODY) * 0.8, full(0.5)), c)      # hair texture
    head = z < zz(270)
    c = np.where(head[:, None], mix(R(HEAD), R(BODY), noise(P, 0.04) * 0.4), c)
    c = np.where((z < zz(150))[:, None], R(MUZZLE), c); c = np.where((z < zz(108))[:, None], R(NOSE), c)
    legs = (y < Y(372)) & (np.abs(x) > 0.08); c = np.where(legs[:, None], mix(c, R(LEGUP), np.clip((Y(372) - y) / 0.15, 0, 1)), c)      # pale lower legs (photo)
    shin = (y < Y(460)) & (N[:, 2] < -0.2); c = np.where(shin[:, None], mix(c, R(LEGLOW), full(0.6)), c)
    c = np.where((y < 0.06)[:, None], R(HOOF), c)
    patch = np.linalg.norm((P - np.array((0, Y(212), zz(712)))) / np.array((0.08, 0.10, 0.06)), axis=1) < 1.0
    c = np.where((patch & (N[:, 2] > 0.3))[:, None], R(PATCH), c)
    ear = y > Y(182); c = np.where((ear & head)[:, None], R(EAR), c)
    for e in EYES:
        d = np.linalg.norm(P - e, axis=1); c = np.where((d < 0.022)[:, None], R(EYE), c)
    return c

# ------------------------------------------------------------------ legs by inverse kinematics
G = 9.81
def ang(v): return math.atan2(v[0], v[1])
def turn(rest_vec, want_vec): return rot_x(-(ang(want_vec) - ang(rest_vec)))
def leg_chain(loc, rig, Rw, Tw, root_bone, b1, b2, b3, tip_rest, tip, foot_angle, bend):
    """3-segment leg (b1, b2, b3 = the cannon to the hoof tip); the tip at 'tip' (y, z), the cannon at 'foot_angle' (the joint b3 lies at
    tip + c (sin a, cos a) in (y, z)). Returns the reach miss (m). Same as the cottontail's."""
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
def rest_angle(top, toe): return math.atan2(top[1] - toe[1], top[2] - toe[2])
HIP_H = P3(0, *HIP)[1]                                # 1.44 m (Froude h)
def alexander(Fr): return HIP_H * 2.4 * Fr ** 0.34, 0.52 * Fr ** -0.14, 0.52 * Fr ** -0.18
CF_REST = rest_angle(P3(0, *CARPUS), P3(0, *FTOE)); CH_REST = rest_angle(P3(0, *HOCK), P3(0, *HTOE))

TILT = 50.0   # deg: the cannon turns this much over a stance (fetlock and pastern; GAME CHOICE, the hoof rolls from heel strike to toe-off)
def gait(v, scale_body, spine, hind_c, fore_c, lift, pitch_deg, kind="walk"):
    """kind 'walk': lateral sequence LH 0, LF 0.25, RH 0.5, RF 0.75 at A&J stride; 'gallop': LH 0, RH 0.12, LF 0.45, RF 0.57 at the
    Heglund & Taylor stride frequency. Cannon angles: stance from the rest angle tilting forward to back as the body passes over; in
    the swing the hind cannon folds to 60 deg and the fore to 130 deg (GAME CHOICE, flexed hock / carpus)."""
    Fr = v * v / (G * HIP_H); L, DFf, DFh = alexander(Fr)
    if kind == "gallop": f = 4.44 * 335 ** -0.156; T = 1.0 / f; L = v * T; ph0 = {"thighL": 0.0, "thighR": 0.12, "upperL": 0.45, "upperR": 0.57}
    else: T = L / v; ph0 = {"thighL": 0.0, "upperL": 0.25, "thighR": 0.5, "upperR": 0.75}
    swing = (0.10 if kind == "walk" else 0.25) * scale_body
    def pose(ph, rig):
        loc = {}; miss = 0.0
        bounce = 0.02 * scale_body * math.cos(4 * math.pi * ph) if kind == "walk" else 0.06 * scale_body * math.sin(2 * math.pi * (ph - 0.3))
        pitch = math.radians(pitch_deg) * math.sin(2 * math.pi * (ph - 0.2)) if kind == "gallop" else 0.0
        loc["root"] = (np.eye(3), np.array([0, lift + bounce, 0]))
        loc["pelvis"] = (rot_x(pitch), np.zeros(3)); loc["chest"] = (rot_x(-pitch * 0.5), np.array([0, 0, spine * math.sin(2 * math.pi * ph)]))
        nod = math.radians(4 if kind == "walk" else 8) * math.sin(4 * math.pi * ph if kind == "walk" else 2 * math.pi * ph)   # the head bobs with the fore steps
        loc["neck"] = (rot_x(nod), np.zeros(3))
        Rw, Tw = rig.world(loc)
        for side in ("L", "R"):
            for hind in (True, False):
                DF = DFh if hind else DFf; Ls = v * T * DF; c0 = hind_c if hind else fore_c
                q = (ph - ph0[("thigh" if hind else "upper") + side]) % 1.0
                rest = CH_REST if hind else CF_REST; fold = math.radians(60) if hind else math.radians(130)
                if q < DF:
                    s = q / DF; tz = c0 - Ls / 2 + Ls * s; ty = 0.0; fa = rest + math.radians(TILT) * (s - 0.5)   # foot ahead: the upper joint behind the hoof; foot behind: ahead
                else:
                    s = (q - DF) / (1 - DF); tz = (c0 + Ls / 2) - Ls * (0.5 - 0.5 * math.cos(math.pi * s)); ty = swing * math.sin(math.pi * s)
                    fa = rest + math.radians(TILT) * (0.5 - s) + (fold - rest) * math.sin(math.pi * s)   # continuous with the stance ends
                if hind:
                    miss = max(miss, leg_chain(loc, rig, Rw, Tw, "pelvis", "thigh" + side, "gaskin" + side, "cannonH" + side, HTOEP[side], (ty, tz), fa, +1))
                else:
                    miss = max(miss, leg_chain(loc, rig, Rw, Tw, "chest", "upper" + side, "fore" + side, "cannonF" + side, FTOEP[side], (ty, tz), fa, -1))
        return loc, miss
    return pose, T, L, DFf, DFh

def idle(ph, rig):
    """Standing and browsing (3 s x 2 = 6 s clip): the head goes down to the shrubs and back, ears turn, tail flicks. Feet planted."""
    loc = {}; t = ph
    down = 0.5 - 0.5 * math.cos(2 * math.pi * t)                               # 0 -> 1 -> 0 over the clip
    loc["root"] = (np.eye(3), np.array([0, 0.004 * math.sin(2 * math.pi * ph * 3), 0]))   # breathing
    loc["neck"] = (rot_x(-math.radians(28 * down)), np.zeros(3)); loc["head"] = (rot_x(-math.radians(12 * down)), np.zeros(3))   # 0.72.0: negative lowers the head (0.71.0 raised it)
    loc["earL"] = (rot_y(math.radians(20 * math.sin(2 * math.pi * ph * 2))), np.zeros(3)); loc["earR"] = (rot_y(math.radians(-15 * math.sin(2 * math.pi * ph * 2 + 1.1))), np.zeros(3))
    loc["tail"] = (rot_y(math.radians(15 * math.sin(2 * math.pi * ph * 4))), np.zeros(3))
    Rw, Tw = rig.world(loc); miss = 0.0; h = rig.head; i = rig.i
    for side in ("L", "R"):
        t1 = np.array(HTOEP[side]); t2 = np.array(FTOEP[side])
        miss = max(miss, leg_chain(loc, rig, Rw, Tw, "pelvis", "thigh" + side, "gaskin" + side, "cannonH" + side, HTOEP[side], (t1[1], t1[2]), CH_REST, +1))
        miss = max(miss, leg_chain(loc, rig, Rw, Tw, "chest", "upper" + side, "fore" + side, "cannonF" + side, FTOEP[side], (t2[1], t2[2]), CF_REST, -1))
    return loc, miss

WALK_V = math.sqrt(0.10 * G * HIP_H); RUN_V = 2.78 * 335 ** 0.176
GAITS = {"walk": (WALK_V, 1.0), "run": (RUN_V, 1.0)}
# tools/animal_tune.py ranges: hind_c, fore_c (stance centres, m), lift (body height), spine (chest sway), pitch (deg)
TUNE_LO = [HTOEP['L'][2] - 0.35, FTOEP['L'][2] - 0.35, -0.30, 0.0, 0.0]; TUNE_HI = [HTOEP['L'][2] + 0.35, FTOEP['L'][2] + 0.35, 0.03, 0.03, 10.0]
# spine, hind_c, fore_c, lift, pitch: placeholder, fitted by tools/animal_tune.py below
# fitted by tools/animal_tune.py 2026-11-05 (KIND walk / gallop; body drop held to 8 cm walking, 15 cm galloping):
#   walk worst IK miss 0.0 mm (body 5.8 cm lower than the photo); gallop 53.2 mm (stance 1.8 m at A&J duty 0.42)
FIT = {"walk": (0.011, 1.151, -0.071, -0.058, 5.4), "run": (0.020, 1.048, 0.091, -0.150, 0.3)}
def _clip(name):
    v, sb = GAITS[name]; sp, hc, fc, lf, pd = FIT[name]; return gait(v, sb, sp, hc, fc, lf, pd, "walk" if name == "walk" else "gallop")
_walk, T_WALK, L_WALK, DFF_WALK, DFH_WALK = _clip("walk"); _run, T_RUN, L_RUN, DFF_RUN, DFH_RUN = _clip("run")
CLIPS = {"walk": {"suffix": "", "seconds": T_WALK, "pose": _walk, "note": "%.2f m/s, stride %.3f m, duty fore %.2f hind %.2f" % (WALK_V, L_WALK, DFF_WALK, DFH_WALK)},
         "run": {"suffix": "Run", "seconds": T_RUN, "pose": _run, "note": "%.2f m/s gallop, stride %.3f m, duty fore %.2f hind %.2f" % (RUN_V, L_RUN, DFF_RUN, DFH_RUN)},
         "idle": {"suffix": "Idle", "seconds": 6.0, "pose": idle, "note": "standing, browsing"}}
