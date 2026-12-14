#!/usr/bin/env python3
"""animal_tune.py (2026-11-04). Fits a spec's GAME-CHOICE posture numbers (stance centres, body height, spine flex, pitch) so the feet
reach their measured paths: random search, then local refinement, minimising the summed IK miss over the clip's frames. Saved tool.
usage: python3 animal_tune.py <species> <clip> <v m/s> <body scale> [tries]   -> prints the best set and its worst miss"""
import sys, os, importlib, numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "animals"))
import animal_body as AB
S = importlib.import_module(sys.argv[1]); clip, v, sb = sys.argv[2], float(sys.argv[3]), float(sys.argv[4]); tries = int(sys.argv[5]) if len(sys.argv) > 5 else 300
rig = AB.Rig(S.BONES); rng = np.random.default_rng(1)
lo = np.array([0.02, -0.12, -float(os.environ.get("DROP_MAX", "0.05")), 0.0, 0.0]); hi = np.array([0.16, 0.02, 0.04, float(os.environ.get("SPINE_MAX", "0.015")), 20.0])   # hind_c, fore_c, lift, spine, pitch deg
if hasattr(S, "TUNE_LO"): lo, hi = np.array(S.TUNE_LO, float), np.array(S.TUNE_HI, float)   # 2026-11-05: the spec's own ranges (a moose is not a rabbit)
if hasattr(S, "TUNE_LO") and "DROP_MAX" in os.environ: lo[2] = -float(os.environ["DROP_MAX"])          # the least body drop wanted (a walking moose does not crouch)
kind = os.environ.get("KIND")                                                                   # 2026-11-05: specs with several gaits (moose: walk, gallop)
def cost(x):
    args = (v, sb, x[3], x[0], x[1], x[2], x[4]) + ((kind,) if kind else ())
    pose = S.gait(*args)[0]; ms = [pose(f / 30, rig)[1] for f in range(30)]; return sum(ms) + 3 * max(ms), max(ms)
best = None
for t in range(tries):
    x = lo + rng.random(5) * (hi - lo); c = cost(x)
    if best is None or c[0] < best[1][0]: best = (x, c)
x, c = best; step = (hi - lo) * 0.1
for it in range(150):
    y = np.clip(x + rng.normal(0, 1, 5) * step, lo, hi); cy = cost(y)
    if cy[0] < c[0]: x, c = y, cy
    if it % 50 == 49: step *= 0.5
print("%s: hind_c %.3f fore_c %.3f lift %.3f spine %.3f pitch %.1f deg -> worst miss %.1f mm, summed %.1f mm" % (clip, x[0], x[1], x[2], x[3], x[4], c[1] * 1000, (c[0] - 3 * c[1]) * 1000))
