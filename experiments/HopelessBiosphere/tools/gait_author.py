#!/usr/bin/env python3
"""gait_author.py (2026-11-03). A WALK CYCLE for a quadruped rig, made from published gait rules, not by hand. Saved tool.
Why: Keen's ME_deer.mwm walk clip (deer_walk_02) is a still pose (46 identical keys) and the game has no other deer clip.
RULES (all cited; GAME CHOICE marked):
  - dimensionless speed (Froude) Fr = v^2 / (g h), h = hip height of the rig (measured from its femur bone).
  - Alexander & Jayes 1983 (J. Zool. 201:135), as tabled by Basu et al. 2019 (J. Exp. Biol. 222, walking giraffes, Table 2):
      relative stride length  L/h = 2.4 Fr^0.34;  forelimb duty factor 0.52 Fr^-0.14;  hindlimb duty factor 0.52 Fr^-0.18.
  - footfall order: lateral-sequence walk, diagonality D = 25 % (Cartmill, Lemelin & Schmitt 2002, Zool. J. Linn. Soc. 136:401:
      non-primate walks cluster at D = 25): LH 0, LF 0.25, RH 0.5, RF 0.75 of the stride.
  - speed: GAME CHOICE -- the same Froude number as Keen's own wolf walk clip (0.669 m/s measured from its paws, tools/vat_crowd.py, at
      the wolf's hip height), so all crowd species walk at dynamically similar speeds (dynamic similarity, Alexander & Jayes 1983).
  - in stance the hoof stays still on the ground (it moves back at the body speed in the animal's frame): no foot slide by construction;
      in swing it moves forward with a lift (GAME CHOICE: 0.10 h fore, 0.08 h hind) and the lower leg folds (carpus 55 deg, hock 25 deg,
      GAME CHOICE from photos of walking deer: the fore cannon folds back under the forearm in mid swing).
  - legs: two-bone analytic IK in the side plane (upper + middle bone), the lower bone (cannon) held at its rest angle plus the fold;
      the bend direction is the rest pose's (stifle forward, elbow back). The pelvis and ribcage do not move (GAME CHOICE for v1).
CHECKS written to the report, measured on the SKINNED result (astrorender's skinning, the game's rule): hoof slip in stance, duty factor
from hoof height, stride length, lowest hoof (ground contact).
usage: python3 gait_author.py <body.mwm> <rig: deer> <out dir> [keys]
   writes <out>/<rig>_walk.txt (MwmTool clipwrite text), <out>/<rig>_walk.json
"""
import sys, os, json, math
import numpy as np
sys.path.insert(0, os.environ.get("ASTRORENDER", "/home/claude/astro/astrorender")); sv = sys.argv; sys.argv = [sv[0]]
import astrorender as A
sys.argv = sv

RIGS = {"deer": {
    # leg: (upper, middle, lower (cannon), foot bone, phase, fore?)
    "LH": ("deer_LFemur", "deer_LTibia", "deer_LLargeCannon", "deer_LPhalanxPrima", 0.00, False),
    "LF": ("deer_LHumerus", "deer_LRadius", "deer_LMetacarpus", "deer_LPhalangesManus", 0.25, True),
    "RH": ("deer_RFemur", "deer_RTibia", "deer_RLargeCannon", "deer_RPhalanxPrima", 0.50, False),
    "RF": ("deer_FrontRLegHumerus", "deer_FrontRLegRadius", "deer_FrontRLegMetacarpus", "deer_FrontRLegPhalangesManus", 0.75, True),
    "hip": "deer_LFemur"}}
WOLF_SPEED, WOLF_HIP = 0.669, None   # wolf hip height is measured below from Keen's Wolf01 (its rear leg's top bone)

def rotx(a):
    c, s = math.cos(a), math.sin(a); R = np.eye(4); R[1, 1], R[1, 2], R[2, 1], R[2, 2] = c, s, -s, c; return R   # row-vector rotation about X

TARGET = {}; UNREACH = {}; MISS = []
def main():
    body_p, rig, out = sys.argv[1:4]; K = int(sys.argv[4]) if len(sys.argv) > 4 else 60; os.makedirs(out, exist_ok=True)
    R = RIGS[rig]; B = A.Body(body_p); g = 9.81
    ab0 = B.rest_abs; idx = B.index
    h = float(ab0[idx[R["hip"]]][3, 1])
    W = A.Body("/mnt/user-data/uploads/Content/Models/Characters/Wildlife/Wolf/Wolf01.mwm")
    wolf_hip = float(W.rest_abs[W.index["Wolf_L_Leg_1"]][3, 1])                               # the wolf's hip joint (rear leg top bone), 0.684 m
    Fr = WOLF_SPEED ** 2 / (g * wolf_hip); v = math.sqrt(Fr * g * h)
    L = h * 2.4 * Fr ** 0.34; T = L / v; bF = 0.52 * Fr ** -0.14; bH = 0.52 * Fr ** -0.18
    rep = dict(hip_height_m=round(h, 3), wolf_hip_m=round(wolf_hip, 3), froude=round(Fr, 4), speed_m_s=round(v, 3), stride_m=round(L, 3), cycle_s=round(T, 3),
               duty_fore=round(bF, 3), duty_hind=round(bH, 3), diagonality=25, keys=K)
    print(rep, flush=True)
    names = B.names; local_rest = B.rest_local
    def chain_abs(local): return B.absolute(local)
    def solve(t):
        local = [m.copy() for m in local_rest]
        for leg in ("LH", "LF", "RH", "RF"):
            up_n, mid_n, low_n, foot_n, ph, fore = R[leg]; iu, im, il, ifo = idx[up_n], idx[mid_n], idx[low_n], idx[foot_n]
            beta = bF if fore else bH; lift = (0.10 if fore else 0.08) * h; fold = math.radians(55 if fore else 25)
            s = (t / T - ph) % 1.0
            # foot target (the foot bone's origin) in the model frame: forward is -Z
            # mid-stance the leg stands under its top joint (hip / shoulder): the stance span is centred there, not at the rest foot
            # (Keen's rest foot of the hind leg is 0.28 m behind the hip: centred there the late stance was out of reach)
            f0 = ab0[ifo][3, :3].copy(); f0[2] = ab0[iu][3, 2]; span = beta * L
            if s < beta: u = s / beta; dz = -span / 2 + span * u; dy = 0.0; fl = 0.0                      # stance: hoof still on the ground
            else:
                u = (s - beta) / (1 - beta); e = (1 - math.cos(math.pi * u)) / 2
                dz = span / 2 - span * e; dy = lift * math.sin(math.pi * u); fl = fold * math.sin(math.pi * u)
            foot = f0 + np.array([0, dy, dz]); TARGET[(leg, round(t, 5))] = foot.copy()
            # lower bone (cannon): its rest vector rotated in the side plane by the fold (the tip trails back in swing: z grows)
            Au, Am, Al = ab0[iu], ab0[im], ab0[il]
            low_vec = ab0[ifo][3, :3] - Al[3, :3]
            root = Au[3, :3].copy(); a_ = np.linalg.norm((Am[3, :3] - root)[1:]); b_ = np.linalg.norm((Al[3, :3] - Am[3, :3])[1:])
            # the cannon keeps its rest angle (+ the swing fold) unless the upper two bones cannot reach: then it tilts by the smallest
            # angle that brings its top within 97 % of their reach (the hock / carpus opens), so the hoof stays planted (no slip)
            ang_low = -fl                                          # rotx(+a): y' = y c - z s, z' = y s + z c; a < 0 swings a downward tip back
            best = (1e9, 0.0)
            for extra in [0.0] + [sg * math.radians(k) for k in range(1, 61) for sg in (1, -1)]:
                c, s_ = math.cos(ang_low + extra), math.sin(ang_low + extra)
                lv = np.array([low_vec[0], low_vec[1] * c - low_vec[2] * s_, low_vec[1] * s_ + low_vec[2] * c])
                over = np.linalg.norm((foot - lv - root)[1:]) - 0.97 * (a_ + b_)
                if over <= 0: best = (0, extra); break
                if over < best[0]: best = (over, extra)
            if best[0] > 0: UNREACH[leg] = UNREACH.get(leg, 0) + 1; MISS.append((leg, round(s, 2), round(float(best[0]), 3)))
            ang_low += best[1]; c, s_ = math.cos(ang_low), math.sin(ang_low)
            low_new = np.array([low_vec[0], low_vec[1] * c - low_vec[2] * s_, low_vec[1] * s_ + low_vec[2] * c]); joint = foot - low_new
            def zy(p): return np.array([p[2], p[1]])
            r2, m2r, l2r, t2 = zy(root), zy(Am[3, :3]), zy(Al[3, :3]), zy(joint)
            cross = lambda u, w: u[0] * w[1] - u[1] * w[0]
            bend = np.sign(cross(l2r - r2, m2r - r2)) or 1.0       # the rest pose's bend side (stifle forward, elbow back)
            dvec = t2 - r2; dist = min(np.linalg.norm(dvec), a_ + b_ - 1e-4); phi = math.atan2(dvec[1], dvec[0])
            al = math.acos(max(-1.0, min(1.0, (a_ * a_ + dist * dist - b_ * b_) / (2 * a_ * dist))))
            best = None
            for sg in (1.0, -1.0):
                m2 = r2 + a_ * np.array([math.cos(phi + sg * al), math.sin(phi + sg * al)])
                if np.sign(cross(dvec, m2 - r2)) == bend: best = m2
            m2 = best if best is not None else r2 + a_ * np.array([math.cos(phi + al), math.sin(phi + al)])
            l2 = r2 + dist * np.array([math.cos(phi), math.sin(phi)])
            mid = np.array([Am[3, 0], m2[1], m2[0]]); low = np.array([Al[3, 0], l2[1], l2[0]])
            def turn(p_from, p_to, q_from, q_to):                  # the side-plane angle (from +y toward +z) the segment must turn
                a0 = math.atan2(p_to[2] - p_from[2], p_to[1] - p_from[1]); a1 = math.atan2(q_to[2] - q_from[2], q_to[1] - q_from[1]); return a1 - a0
            tu = turn(root, Am[3, :3], root, mid); tm = turn(Am[3, :3], Al[3, :3], mid, low); tl = turn(Al[3, :3], ab0[ifo][3, :3], low, low + low_new)
            want = {}
            for i_, tt, pos in ((iu, tu, root), (im, tm, mid), (il, tl, low)):
                M = ab0[i_].copy(); M[:3, :3] = ab0[i_][:3, :3] @ rotx(tt)[:3, :3]; M[3, :3] = pos; want[i_] = M
            # foot bone: in stance its rest angle (hoof flat on the ground); in swing the pastern folds 1.6 x the cannon fold (GAME CHOICE)
            Mf = ab0[ifo].copy(); Mf[:3, :3] = ab0[ifo][:3, :3] @ rotx(1.6 * -fl)[:3, :3]   # the fold only: a reach tilt of the cannon must not tip the hoof; Mf[3, :3] = low + low_new; want[ifo] = Mf
            # absolute -> local (parents first)
            ab = chain_abs(local)
            for i_ in (iu, im, il, ifo):
                par = B.bones[i_].parent; P = ab[par] if i_ == iu else want[B.bones[i_].parent] if B.bones[i_].parent in want else ab[par]
                local[i_] = want[i_] @ np.linalg.inv(P)
        return local
    frames = [solve(k / K * T) for k in range(K)]
    # ---- checks on the skinned bones (the foot bones' world positions)
    feet = {leg: idx[R[leg][3]] for leg in ("LH", "LF", "RH", "RF")}
    track = {leg: np.array([B.absolute(fr)[i][3, :3] for fr in frames]) for leg, i in feet.items()}
    chk = {}
    for leg, tr in track.items():
        y = tr[:, 1]; ground = y <= y.min() + 0.005; zz = tr[:, 2]
        slip = np.diff(zz[ground]) if ground.sum() > 2 else np.array([0.0])
        exp = v * T / K
        chk[leg] = dict(duty_measured=round(float(ground.mean()), 3), stance_slip_mm_per_key=round(float(np.abs(np.abs(slip[np.abs(slip) < 0.2]) - exp).max() * 1000) if len(slip) else 0, 2),
                        lift_m=round(float(y.max() - y.min()), 3), lowest_y=round(float(y.min()), 4), fore_aft_m=round(float(zz.max() - zz.min()), 3))
    rep["checks"] = chk; rep["keys_out_of_reach"] = UNREACH; print("MISS", [m for m in MISS if m[0] in ("LH", "LF")])
    for leg in chk:                                                   # the planted hoof must be where the gait rule put it
        err = [float(np.linalg.norm(track[leg][k] - TARGET[(leg, round(k / K * T, 5))])) for k in range(K)]
        chk[leg]["foot_target_error_mm_max"] = round(max(err) * 1000, 2)
    # skinned lowest vertex over the cycle (the hoof must touch the ground, not float)
    lows = [float(B.skin(fr)[0][:, 1].min()) for fr in frames[::6]]; rep["skinned_lowest_y_m"] = [round(x, 4) for x in lows]
    # ---- MwmTool clipwrite text: every bone, every key (local rotation + translation)
    with open(os.path.join(out, rig + "_walk.txt"), "w") as f:
        f.write("CLIP %s_walk_hs %r\n" % (rig, T))
        for b in B.bones:
            f.write("BONE %s %d\n" % (b.name, K + 1))
            for k in range(K + 1):
                m = frames[k % K][b.index]; q = A.mat_to_quat(m); p = m[3, :3]
                f.write(" ".join(repr(float(x)) for x in [k / K * T, q[0], q[1], q[2], q[3], p[0], p[1], p[2]]) + "\n")
    json.dump(rep, open(os.path.join(out, rig + "_walk.json"), "w"), indent=1); print(json.dumps(rep["checks"], indent=1)); print("skinned lowest y", rep["skinned_lowest_y_m"])

main()
