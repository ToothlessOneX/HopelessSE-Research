#!/usr/bin/env python3
"""animal_outline.py (2026-11-05). The rest-pose side outline of a spec in its reference photo's pixel frame, as JSON polylines, for
drawing over the photo where the photo cannot be copied here (the browser: draw these on a canvas over the image). Same silhouette as
animal_overlay.py (the field < 0 anywhere across x). Saved tool. usage: python3 animal_outline.py <species> <width px> <height px> [step]"""
import sys, os, importlib, json, numpy as np, cv2
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "animals"))
import animal_body as AB
S = importlib.import_module(sys.argv[1]); W, H = int(sys.argv[2]), int(sys.argv[3]); step = int(sys.argv[4]) if len(sys.argv) > 4 else 4
xs, ys = np.meshgrid(np.arange(W), np.arange(H)); z = S.zz(xs); y = S.Y(ys)
inside = np.zeros((H, W), bool); P = np.stack([np.zeros_like(z), y, z], -1).reshape(-1, 3).astype(np.float64)
for xv in np.linspace(S.BOX[0][0], S.BOX[1][0], 41):   # 2026-11-05: across the whole body (was +-0.1 m: rabbit-sized)
    P[:, 0] = xv; inside |= (AB.field(P, S.SOLIDS) < 0).reshape(H, W)
cnt, _ = cv2.findContours(inside.astype(np.uint8) * 255, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE)
print(json.dumps([c[::step, 0, :].tolist() for c in cnt if len(c) > 20], separators=(",", ":")))
