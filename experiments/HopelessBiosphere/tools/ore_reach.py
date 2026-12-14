# ore_reach.py (HopelessBiosphere, 2026-11-02) - the ore reach rule's measure: for each ore of a planet, the distance from random places
# on the planet to the nearest map texel of that ore (median and 90th percentile, km), from the planet's material maps (blue channel = ore
# value, the planet definition's OreMappings give the ore). Keen's EarthLike (measured 2026-11-02): Silicon 0.5/1.0, Magnesium 0.6/1.0,
# Cobalt 0.7/1.3, Nickel 0.7/1.5, Gold 0.8/1.4, Silver 0.8/1.5, Iron 0.8/1.7, Ice 0.8/1.4 km. Our ore layout must be within these.
# Note: the face-to-direction layout here is a standard cube; distances are only compared between maps measured the same way.
# usage: python3 ore_reach.py <planet definition xml> <dir with front|back|left|right|up|down_mat.png> [radius m]     (saved tool)
import re, sys, numpy as np
from PIL import Image
from scipy.spatial import cKDTree
d = open(sys.argv[1]).read(); D = sys.argv[2].rstrip("/") + "/"; R = float(sys.argv[3]) if len(sys.argv) > 3 else 60000
val2ore = {int(v): t.split("_")[0] for v, t in re.findall(r'<Ore Value="(\d+)" Type="(.*?)"', d)}
def dirs(face, n):
    u = (np.arange(n) + 0.5) / n * 2 - 1; U, V = np.meshgrid(u, u); one = np.ones_like(U)
    m = {"front": (U, -V, -one), "back": (-U, -V, one), "left": (-one, -V, -U), "right": (one, -V, U), "up": (U, one, V), "down": (U, -one, -V)}[face]
    v = np.stack(m, -1); return v / np.linalg.norm(v, axis=-1, keepdims=True)
pts, samp = {}, []
for f in ["front", "back", "left", "right", "up", "down"]:
    b = np.array(Image.open(D + f + "_mat.png").convert("RGB"))[..., 2]; n = b.shape[0]; dv = dirs(f, n)
    for v, o in val2ore.items():
        m = b == v
        if m.any(): pts.setdefault(o, []).append(dv[m])
    k = np.random.default_rng(1).integers(0, n, (4000, 2)); samp.append(dv[k[:, 0], k[:, 1]])
samp = np.concatenate(samp)
print("ore        texels   nearest from a random place: p50 / p90 km")
for o, L in sorted(pts.items()):
    P = np.concatenate(L); dd, _ = cKDTree(P).query(samp); dist = 2 * R * np.arcsin(np.clip(dd / 2, 0, 1)) / 1000
    print("%-10s %7d   %.2f / %.2f" % (o, len(P), np.median(dist), np.percentile(dist, 90)))
