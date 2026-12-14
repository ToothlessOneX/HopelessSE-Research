# sim_search.py - runs the /seabed goto spiral (same steps and budgets as Commands.Search) on the EarthLike front face with Water's
# manifest dump and the plan's classes standing in for GetMaterialAt; reports distance found and frames used. (saved tool)
import sys, math, numpy as np
P = "preview/front"; n = 2048; R = 60000.0; inner, outer = 59400.0, 67200.0
cls = np.fromfile(P + "_class.bin", np.uint8).reshape(n, n); lv = np.fromfile(P + "_level.bin", "<f4").reshape(n, n)
h = np.fromfile(P + "_h.bin", "<f4").reshape(n, n)
def texel(d):                                   # front face: dir = (-u, -v, -1) normalised  (measured orientation)
    x, y, z = d
    if z >= 0 or abs(x) > -z or abs(y) > -z: return None
    u, v = -x / -z, -y / -z
    i = int((u + 1) / 2 * n); j = int((v + 1) / 2 * n)
    return (min(n - 1, max(0, j)), min(n - 1, max(0, i)))
Step, Max, DIRS, PROBES = 60.0, 60000.0, 3000, 150
def search(start_tex, kind):
    j0, i0 = start_tex; u = (i0 + 0.5) / n * 2 - 1; v = (j0 + 0.5) / n * 2 - 1
    up = np.array([-u, -v, -1.0]); up /= np.linalg.norm(up)
    e1 = np.cross(up, [0, 1, 0]); e1 /= np.linalg.norm(e1); e2 = np.cross(up, e1)
    ring, i, cnt, frames, dirs, probes = 0.0, 0, 1, 0, 0, 0
    while True:
        frames += 1; pr = 0
        for _ in range(DIRS):
            if pr >= PROBES: break
            if i >= cnt: ring += Step; i = 0; cnt = max(1, math.ceil(2 * math.pi * ring / Step))
            if ring > Max: return None, frames, dirs, probes
            a = ring / R; th = 2 * math.pi * i / cnt; i += 1; dirs += 1
            d = up * math.cos(a) + (e1 * math.cos(th) + e2 * math.sin(th)) * math.sin(a)
            t = texel(d)
            if t is None or np.isnan(lv[t]): continue
            pr += 1; probes += 1
            if inner + h[t] * (outer - inner) >= lv[t]: continue
            if cls[t] == kind: return ring, frames, dirs, probes
names = {1: "seagrass", 2: "kelp", 3: "sand", 4: "lake bed"}
rng = np.random.default_rng(1)
for kind in (2, 1, 3, 4):
    res = []
    for _ in range(12):
        s = (int(rng.integers(300, 1750)), int(rng.integers(300, 1750)))
        res.append(search(s, kind))
    found = [r for r in res if r[0] is not None]
    print("%-9s found from %2d of 12 random starts; distance median %5.1f km max %5.1f km; frames median %4d max %4d (%.1f s at 60 fps)" % (
        names[kind], len(found), np.median([r[0] for r in found]) / 1000 if found else -1, max([r[0] for r in found]) / 1000 if found else -1,
        np.median([r[1] for r in res]), max(r[1] for r in res), max(r[1] for r in res) / 60))
