#!/usr/bin/env python3
"""clip_speed.py (2026-11-04). The ground speed a clip must move at so the paws do not slide, measured from the paws in stance (the
same rule as tools/vat_crowd.py step 3), for Keen's body or a morph of it (env MORPH=coyote: tools/morph_coyote.py). Also the clip
length and the paw cycle. Saved tool.
usage: python3 clip_speed.py <body.mwm> <clip.mwm>      prints JSON
"""
import sys, os, json
import numpy as np
sys.path.insert(0, os.environ.get("ASTRORENDER", "/home/claude/astro/astrorender")); sv = sys.argv; sys.argv = [sv[0]]
import astrorender as A
sys.argv = sv; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
B = A.Body(sys.argv[1]); C = A.Clip(sys.argv[2]); T = C.duration
names = B.names; ab0 = B.rest_abs
cand = [i for i, n in enumerate(names) if any(k in n.lower() for k in ("paw", "toe", "foot", "phalan", "finger", "digit")) and ab0[i][3, 1] > 0.005]
if len(cand) < 4: cand = sorted([i for i in range(len(names)) if ab0[i][3, 1] > 0.005], key=lambda i: ab0[i][3, 1])[:4]
cand = sorted(cand, key=lambda i: ab0[i][3, 1])[:4]
morph = None
if os.environ.get("MORPH"):
    import importlib; morph = importlib.import_module("morph_" + os.environ["MORPH"]).Morph(B, C)
S = 240; tracks = np.zeros((S, len(cand), 3))
for s in range(S):
    pose = C.sample(B, s / S * T)
    if morph is None: ab = B.absolute(pose); tracks[s] = [ab[i][3, :3] for i in cand]
    else:
        ab = morph.absolute(pose); tracks[s] = [ab[i][3, :3] for i in cand]
head = [i for i, n in enumerate(names) if "head" in n.lower()]
sign = 1.0 if (head and ab0[head[0]][3, 2] > 0) else -1.0
speeds = []
for k in range(len(cand)):
    y = tracks[:, k, 1]; z = tracks[:, k, 2] * sign
    stance = y <= y.min() + float(os.environ.get("STANCE", "0.25")) * (y.max() - y.min())
    dz = np.diff(z, append=z[:1]) / (T / S)
    if stance.sum() > 2: speeds.append(float(-dz[stance].mean()))
print(json.dumps(dict(clip=os.path.basename(sys.argv[2]), morph=os.environ.get("MORPH"), clip_s=T, paws=[names[i] for i in cand], paw_speeds=[round(v, 3) for v in speeds], speed_m_s=round(float(np.median(speeds)) if speeds else 0.0, 3))))
