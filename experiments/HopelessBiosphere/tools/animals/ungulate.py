"""ungulate.py (2026-11-05). The walk, gallop and standing idle of a hoofed animal, shared by the ungulate specs (caribou; the moose
spec has its own copy of the same code, 0.71.0). Saved tool module.
A spec module calls ungulate.install(globals()) after it defines: P3, HIP, HOCK, HTOE, CARPUS, FTOE, HTOEP, FTOEP (hoof tips per side),
KG (mass), WALK_FR (Froude number of the walk), and the bones thighX/gaskinX/cannonHX (hind) and upperX/foreX/cannonFX (fore, the
chain starting at the top of the shoulder blade), neck, head, earL/earR, tail, pelvis, chest, root.
GAITS (no species kinematics found for our ungulates):
  WALK lateral sequence (LH 0, LF 0.25, RH 0.5, RF 0.75: Hildebrand's ungulate walk) at the spec's Froude number; stride and duty
       factors from Alexander & Jayes 1983 (L/h = 2.4 Fr^0.34; duty fore 0.52 Fr^-0.14, hind 0.52 Fr^-0.18), h = hip height.
  RUN  the preferred gallop of the spec's mass (Heglund & Taylor 1988: 2.78 M^0.176 m/s at 4.44 M^-0.156 /s), transverse footfalls
       LH 0, RH 0.12, LF 0.45, RF 0.57 (GAME CHOICE), duty factors A&J.
  The cannon turns TILT degrees over a stance (the hoof rolls; GAME CHOICE) and folds in the swing (hock 60 deg, carpus 130 deg).
  IDLE standing and grazing: the head goes down and back up, ears turn, tail flicks (GAME CHOICE).
"""
import math
import numpy as np
from animal_body import rot_x, rot_y, ik2

G = 9.81
def ang(v): return math.atan2(v[0], v[1])
def turn(rest_vec, want_vec): return rot_x(-(ang(want_vec) - ang(rest_vec)))
def leg_chain(loc, rig, Rw, Tw, root_bone, b1, b2, b3, tip_rest, tip, foot_angle, bend):
    """3-segment leg (b3 = the cannon to the hoof tip); the tip at 'tip' (y, z), the joint b3 at tip + c (sin a, cos a). Returns the miss (m)."""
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

def install(S):
    """Adds HIP_H, gait(), idle(), WALK_V, RUN_V, TUNE_LO/HI and default FIT to the spec's namespace S (a dict)."""
    P3 = S["P3"]; HIP_H = P3(0, *S["HIP"])[1]; KG = S["KG"]; HTOEP = S["HTOEP"]; FTOEP = S["FTOEP"]
    CF_REST = rest_angle(P3(0, *S["CARPUS"]), P3(0, *S["FTOE"])); CH_REST = rest_angle(P3(0, *S["HOCK"]), P3(0, *S["HTOE"]))
    TILT = S.get("TILT", 50.0)
    def alexander(Fr): return HIP_H * 2.4 * Fr ** 0.34, 0.52 * Fr ** -0.14, 0.52 * Fr ** -0.18
    def gait(v, scale_body, spine, hind_c, fore_c, lift, pitch_deg, kind="walk"):
        Fr = v * v / (G * HIP_H); L, DFf, DFh = alexander(Fr)
        if kind == "gallop": f = 4.44 * KG ** -0.156; T = 1.0 / f; L = v * T; ph0 = {"thighL": 0.0, "thighR": 0.12, "upperL": 0.45, "upperR": 0.57}
        else: T = L / v; ph0 = {"thighL": 0.0, "upperL": 0.25, "thighR": 0.5, "upperR": 0.75}
        swing = (0.07 if kind == "walk" else 0.17) * HIP_H * scale_body                      # hoof lift: 7 % / 17 % of the hip height (GAME CHOICE)
        def pose(ph, rig):
            loc = {}; miss = 0.0
            bounce = 0.014 * HIP_H * math.cos(4 * math.pi * ph) if kind == "walk" else 0.04 * HIP_H * math.sin(2 * math.pi * (ph - 0.3))
            pitch = math.radians(pitch_deg) * math.sin(2 * math.pi * (ph - 0.2)) if kind == "gallop" else 0.0
            loc["root"] = (np.eye(3), np.array([0, lift + bounce, 0]))
            loc["pelvis"] = (rot_x(pitch), np.zeros(3)); loc["chest"] = (rot_x(-pitch * 0.5), np.array([0, 0, spine * math.sin(2 * math.pi * ph)]))
            nod = math.radians(4 if kind == "walk" else 8) * math.sin(4 * math.pi * ph if kind == "walk" else 2 * math.pi * ph)
            loc["neck"] = (rot_x(nod), np.zeros(3))
            Rw, Tw = rig.world(loc)
            for side in ("L", "R"):
                for hind in (True, False):
                    DF = DFh if hind else DFf; Ls = v * T * DF; c0 = hind_c if hind else fore_c
                    q = (ph - ph0[("thigh" if hind else "upper") + side]) % 1.0
                    rest = CH_REST if hind else CF_REST; fold = math.radians(60) if hind else math.radians(130)
                    if q < DF:
                        s = q / DF; tz = c0 - Ls / 2 + Ls * s; ty = 0.0; fa = rest + math.radians(TILT) * (s - 0.5)
                    else:
                        s = (q - DF) / (1 - DF); tz = (c0 + Ls / 2) - Ls * (0.5 - 0.5 * math.cos(math.pi * s)); ty = swing * math.sin(math.pi * s)
                        fa = rest + math.radians(TILT) * (0.5 - s) + (fold - rest) * math.sin(math.pi * s)
                    if hind: miss = max(miss, leg_chain(loc, rig, Rw, Tw, "pelvis", "thigh" + side, "gaskin" + side, "cannonH" + side, HTOEP[side], (ty, tz), fa, +1))
                    else: miss = max(miss, leg_chain(loc, rig, Rw, Tw, "chest", "upper" + side, "fore" + side, "cannonF" + side, FTOEP[side], (ty, tz), fa, -1))
            return loc, miss
        return pose, T, L, DFf, DFh
    def idle(ph, rig):
        loc = {}; down = 0.5 - 0.5 * math.cos(2 * math.pi * ph)
        loc["root"] = (np.eye(3), np.array([0, 0.003 * HIP_H * math.sin(2 * math.pi * ph * 3), 0]))
        loc["neck"] = (rot_x(-math.radians(S.get("GRAZE_NECK", 35) * down)), np.zeros(3)); loc["head"] = (rot_x(-math.radians(S.get("GRAZE_HEAD", 15) * down)), np.zeros(3))
        loc["chest"] = (rot_x(-math.radians(S.get("GRAZE_CHEST", 0) * down)), np.zeros(3))   # the forequarters dip a little (the fore legs stay planted by IK)   # negative: the head goes DOWN (a positive turn raised it: fixed 2026-11-05)
        loc["earL"] = (rot_y(math.radians(20 * math.sin(2 * math.pi * ph * 2))), np.zeros(3)); loc["earR"] = (rot_y(math.radians(-15 * math.sin(2 * math.pi * ph * 2 + 1.1))), np.zeros(3))
        loc["tail"] = (rot_y(math.radians(15 * math.sin(2 * math.pi * ph * 4))), np.zeros(3))
        Rw, Tw = rig.world(loc); miss = 0.0
        for side in ("L", "R"):
            t1 = np.array(HTOEP[side]); t2 = np.array(FTOEP[side])
            miss = max(miss, leg_chain(loc, rig, Rw, Tw, "pelvis", "thigh" + side, "gaskin" + side, "cannonH" + side, HTOEP[side], (t1[1], t1[2]), CH_REST, +1))
            miss = max(miss, leg_chain(loc, rig, Rw, Tw, "chest", "upper" + side, "fore" + side, "cannonF" + side, FTOEP[side], (t2[1], t2[2]), CF_REST, -1))
        return loc, miss
    span = 0.25 * HIP_H / 0.6
    S.update(HIP_H=HIP_H, gait=gait, idle=idle, WALK_V=S["WALK_V_SET"] if "WALK_V_SET" in S else math.sqrt(S["WALK_FR"] * G * HIP_H), RUN_V=2.78 * KG ** 0.176,
             TUNE_LO=[HTOEP["L"][2] - span, FTOEP["L"][2] - span, -0.2 * HIP_H, 0.0, 0.0], TUNE_HI=[HTOEP["L"][2] + span, FTOEP["L"][2] + span, 0.02 * HIP_H, 0.02 * HIP_H, 10.0])

def clips(S):
    """The three clips from the spec's FIT (spine, hind_c, fore_c, lift, pitch per gait)."""
    out = {}
    for name, kind, suffix in (("walk", "walk", ""), ("run", "gallop", "Run")):
        v = S["WALK_V"] if name == "walk" else S["RUN_V"]; sp, hc, fc, lf, pd = S["FIT"][name]
        pose, T, L, DFf, DFh = S["gait"](v, 1.0, sp, hc, fc, lf, pd, kind)
        out[name] = {"suffix": suffix, "seconds": T, "pose": pose, "note": "%.2f m/s %s, stride %.3f m, duty fore %.2f hind %.2f" % (v, kind, L, DFf, DFh)}
    out["idle"] = {"suffix": "Idle", "seconds": 6.0, "pose": S["idle"], "note": "standing, grazing"}
    return out
