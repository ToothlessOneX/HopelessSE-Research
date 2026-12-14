#!/usr/bin/env python3
"""animal_volume.py (2026-11-05). Volume of a spec's rest-pose body (the same field animal_body.py meshes), counted on its grid.
With a density this is the model's mass: used to check the photo scale (PX) of a spec against the species' measured mass, calibrated
on a species already checked (the volume a photo outline gives includes the fur). Saved tool.
usage: python3 animal_volume.py <species> [<species> ...]   -> litres"""
import sys, os, importlib, numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "animals"))
import animal_body as AB
for name in sys.argv[1:]:
    S = importlib.import_module(name); lo = np.array(S.BOX[0]); hi = np.array(S.BOX[1]); h = max(0.004, 1.5 * S.GRID)   # 2026-11-05: grid by the animal size (moose)
    ax = [np.arange(lo[i], hi[i], h) for i in range(3)]; G = np.stack(np.meshgrid(*ax, indexing="ij"), -1).reshape(-1, 3)
    n = sum(int((AB.field(G[i:i + 400000], S.SOLIDS) < 0).sum()) for i in range(0, len(G), 400000))
    print("%s: %.3f L (grid %.0f mm)" % (name, n * h ** 3 * 1000, h * 1000))
