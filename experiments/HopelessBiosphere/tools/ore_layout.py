# ore_layout.py (HopelessBiosphere, 2026-11-02) - a new ore map for a planet: the SAME ores, the SAME number of deposits of each ore, the
# SAME deposit shapes and depth bands as Keen's (his deposit stamps are copied: each deposit is a small group of map values, and each value
# has its own Start/Depth in the planet's OreMappings), but each deposit sits where its geology would put it INSIDE ITS OWN LOCAL BLOCK, so
# every place keeps the same reach to every ore (owner 2026-11-02: "Ore can be spread out through each local biome without making the
# game much harder"). Ice deposits stay exactly where Keen put them (ice is the water plugins' subject).
#
# Reach: Keen's deposits of one ore are spread evenly (measured: 1536-2818 deposits a face, one every 39-52 map pixels). Here each face
# is cut into blocks of that same spacing for each ore, and each block gets one deposit of it: the reach cannot grow past a block.
#
# Where inside the block (the geology; settings from USGS Bulletin 1693, Mineral Deposit Models, Cox & Singer 1986, Table 1; how a
# setting is read from the terrain is GAME CHOICE, marked):
#   Gold      36a low-sulfide Au-quartz veins (regionally metamorphosed belts: mountains) and 39a placer Au (stream gravels below them).
#             Terrain: high relief and steep, or a valley floor next to high relief.
#   Silver    25b-d epithermal veins, subaerial volcanic: high, rugged ground.
#   Iron      34a Superior Fe (chemical sediments on a stable shelf, now old flat uplands): flat, raised ground.
#   Nickel    6a/6b/7a Ni-Cu sulfide (greenstone belts, intrusions in orogens) and 38a lateritic Ni (tropical weathering of ultramafic
#             rock): mountain flanks, and flat ground within 30 deg of the equator.
#   Cobalt    8c Limassol Forest Co-Ni (ophiolites, serpentine) and 24d Blackbird Co-Cu: with nickel, on mountain flanks.
#   Magnesium magnesite from ultramafic rock (with nickel) and brines in closed basins (USGS Minerals Yearbook, Magnesium): mountain flanks,
#             and low, flat ground that holds water.
#   Silicon   quartz sand and sandstone (USGS Mineral Commodity Summaries, Industrial sand): low, flat ground (valley floors, plains, coasts).
#   Platinum  2b Stillwater Ni-Cu-PGE (layered mafic-ultramafic intrusions) and 39b placer PGE: mountain flanks and the valleys below them.
#   Uranium   30c sandstone uranium (sedimentary basins): low, flat ground.
#   Ice       unchanged.
# usage: python3 ore_layout.py <planet def xml> <dir with <face>_mat.png> <dir with 0..5.u16> <out dir> [R HillMin HillMax SeaM]
# writes <face>_mat.png (red and green channels unchanged, blue = the new ore map) and ore_layout_report.txt        (saved tool)
import re, sys, os, numpy as np
from PIL import Image
from scipy import ndimage
XML, MAT, HGT, OUT = sys.argv[1:5]; os.makedirs(OUT, exist_ok=True)
R = float(sys.argv[5]) if len(sys.argv) > 5 else 60000; MN = float(sys.argv[6]) if len(sys.argv) > 6 else -0.01
MX = float(sys.argv[7]) if len(sys.argv) > 7 else 0.12; SEA = float(sys.argv[8]) if len(sys.argv) > 8 and sys.argv[8] != 'none' else (R * MN if len(sys.argv) > 8 else 1040)   # 'none' (no sea in Water's model): heights over the planet's lowest ground   # sea: Hopeless Water's sea level over R (EarthLike, measured 2026-11-02)
FACES = ["front", "back", "left", "right", "up", "down"]          # the .u16 files are 0..5 in this order (checked: equal to the PNGs)
d = open(XML).read()
v2o = {int(v): t.split("_")[0] for v, t in re.findall(r'<Ore Value="(\d+)" Type="(.*?)"', d)}
ORES = sorted(set(v2o.values()))
rng = np.random.default_rng(20261102)
MIX_SHARE = float(os.environ.get("ORE_MIX", "0.3"))   # GAME CHOICE: the 30 % most ultramafic nickel spots are mixed Ni-Co-Mg spots
UM_MIN = 1e9
KEEP = {"Ice"} | {x.strip() for x in os.environ.get("ORE_KEEP", "").split(",") if x.strip()}   # ores left where Keen put them: ice always; others when
# moving them cannot keep their reach within Keen's on that planet (measured with ore_reach.py; e.g. Silver on Moon and Europa, 2026-11-02)
CENTRE = float(os.environ.get("ORE_CENTRE", "0.6"))   # share of a block's edge the deposit may move in: 0.6 MEASURED to keep every ore's reach (p90) within Keen's on EarthLike (2026-11-02; 1.0 broke it)
PX = (np.pi / 2) * R / 2048                                           # metres a map pixel at a face's middle (about 46 m)
HS = (MX - MN) * R / ((0.12 + 0.01) * 60000)                          # GAME CHOICE: the height ranges below are EarthLike's, scaled to this planet's hill range

def terrain(h):
    m = R * MN + h / 65535.0 * (R * MX - R * MN) - SEA               # metres above the sea
    gy, gx = np.gradient(m, PX); slope = np.degrees(np.arctan(np.hypot(gx, gy)))
    k = 21                                                            # ~1 km window (GAME CHOICE)
    relief = ndimage.maximum_filter(m, k) - ndimage.minimum_filter(m, k)
    valley = ndimage.uniform_filter(m, k) - m                        # > 0: lower than its surroundings (a valley floor or basin)
    return m, slope, relief, valley

def n01(x, lo, hi): return np.clip((x - lo) / (hi - lo), 0, 1)

def scores(m, slope, relief, valley, lat):
    land = (m > 0).astype(float); wet = 0.25                          # GAME CHOICE: under the sea a site counts a quarter (players can reach it, but it is harder)
    W = land + (1 - land) * wet
    mount = n01(relief, 150 * HS, 900 * HS) * n01(slope, 8, 30)                 # GAME CHOICE ranges, from the planet's own terrain spread
    flatup = n01(m, 300 * HS, 2500 * HS) * (1 - n01(slope, 3, 12)) * (1 - n01(relief, 100 * HS, 500 * HS))
    lowflat = (1 - n01(m, 50 * HS, 600 * HS)) * (1 - n01(slope, 2, 8))
    vfloor = n01(valley, 5 * HS, 60 * HS) * (1 - n01(slope, 3, 10))
    near_mount = ndimage.maximum_filter(mount, 41)
    tropics = (np.abs(lat) < 30).astype(float)
    S = {
        "Gold": np.maximum(mount, vfloor * near_mount),
        "Silver": n01(m, 800 * HS, 3500 * HS) * n01(relief, 200 * HS, 1000 * HS),
        "Iron": flatup,
        "Nickel": np.maximum(0.8 * mount * n01(m, 200 * HS, 2500 * HS), tropics * (1 - n01(slope, 3, 12)) * n01(m, 50 * HS, 1500 * HS)),
        "Cobalt": 0.8 * mount * n01(m, 200 * HS, 2500 * HS),
        "Magnesium": np.maximum(0.8 * mount * n01(m, 200 * HS, 2500 * HS), vfloor * lowflat),
        "Silicon": np.maximum(lowflat, vfloor),
        "Platinum": np.maximum(0.8 * mount * n01(m, 200 * HS, 2500 * HS), vfloor * near_mount),   # 2b Stillwater / layered mafic-ultramafic PGE; 39b placer PGE
        "Uranium": np.maximum(lowflat, vfloor) * (1 - n01(slope, 2, 8)),                        # 30c sandstone U (sedimentary basins)
    }
    for o in ORES:                                                     # an ore with no geology here (a modded planet): evenly placed (Keen's way)
        S.setdefault(o, np.zeros_like(m))
    return {o: (s + 0.15 * rng.random(s.shape)) * W for o, s in S.items()}   # GAME CHOICE: a little noise so equal sites do not line up

def lat_of(face, n=2048):
    u = (np.arange(n) + 0.5) / n * 2 - 1; U, V = np.meshgrid(u, u); one = np.ones_like(U)
    mm = {"front": (U, -V, -one), "back": (-U, -V, one), "left": (-one, -V, -U), "right": (one, -V, U), "up": (U, one, V), "down": (U, -one, -V)}[face]
    v = np.stack(mm, -1); v /= np.linalg.norm(v, axis=-1, keepdims=True); return np.degrees(np.arcsin(v[..., 1]))
# NOTE: the latitude here uses a standard cube layout (as tools/ore_reach.py); it only decides "within 30 deg of the equator" for laterite.

report = []; Probe = {}
for k, f in enumerate(FACES):
    rgb = np.array(Image.open(os.path.join(MAT, f + "_mat.png")).convert("RGB")); B = rgb[..., 2]
    h = np.fromfile(os.path.join(HGT, "%d.u16" % k), "<u2").reshape(2048, 2048).astype(np.float64)
    m, slope, relief, valley = terrain(h); S = scores(m, slope, relief, valley, lat_of(f))
    newB = np.full_like(B, 255)
    ice = np.isin(B, [v for v, o in v2o.items() if o in KEEP]); newB[ice] = B[ice]        # ice (and ORE_KEEP ores): Keen's, unchanged
    taken = ice.copy(); nickel = []   # nickel deposits placed on ultramafic ground: (Y, X, h, w, ultramafic score)
    U = S["Cobalt"]                     # the ultramafic setting (mountain flanks), as scored for cobalt
    for o in ["Nickel"] + [x for x in ORES if x != "Nickel"]:   # nickel first: cobalt and magnesium may join its spots
        if o in KEEP: continue
        mask = np.isin(B, [v for v, x in v2o.items() if x == o])
        lab, n = ndimage.label(mask, structure=np.ones((3, 3)))
        if n == 0: continue
        stamps = [B[sl] * (lab[sl] == i + 1) for i, sl in enumerate(ndimage.find_objects(lab))]   # Keen's own deposits (values in place, 0 outside)
        step = 2048 / np.sqrt(n)                                       # Keen's mean spacing of this ore
        ny = max(1, int(np.floor(np.sqrt(n)))); nx = int(np.ceil(n / ny))   # a grid of ny x nx >= n blocks, as few spare as possible (each spare
        ey = np.linspace(0, 2048, ny + 1).astype(int); ex = np.linspace(0, 2048, nx + 1).astype(int)   # block is a gap in the reach)
        order = rng.permutation(len(stamps)); cand = []; mixed = 0
        for bi in range(ny):                                           # the best free site of each block, with its score
            for bj in range(nx):
                y0, y1, x0, x1 = ey[bi], ey[bi + 1], ex[bj], ex[bj + 1]
                st = stamps[order[(bi * nx + bj) % len(order)]]; sh, sw = st.shape
                cy, cx = (y1 - y0) * (1 - CENTRE) / 2, (x1 - x0) * (1 - CENTRE) / 2   # the reach rule: only the block's middle part may be chosen
                y0, y1, x0, x1 = int(y0 + cy), int(y1 - cy), int(x0 + cx), int(x1 - cx)
                sub = S[o][y0:max(y0 + 1, y1 - sh + 1), x0:max(x0 + 1, x1 - sw + 1)].copy()
                if sub.size == 0: continue
                if o in ("Cobalt", "Magnesium") and nickel:          # MIXED SPOT (owner 2026-11-02: "Keep some mixed spots"): an ultramafic
                    best = None                                        # nickel spot in this block's window takes this ore beside it, as in
                    for (NY, NX, nh, nw, nu) in nickel:                # real ultramafic rock (USGS 8c Co-Ni, 38a lateritic Ni; magnesite)
                        if y0 <= NY < y1 and x0 <= NX < x1 and nu >= UM_MIN and (best is None or nu > best[4]): best = (NY, NX, nh, nw, nu)
                    if best is not None:
                        NY, NX, nh, nw, nu = best; done = False
                        for dy, dx in ((0, nw), (nh, 0), (0, -sw), (-sh, 0), (nh, nw), (-sh, -sw), (nh, -sw), (-sh, nw)):
                            Y, X = NY + dy, NX + dx
                            if Y < 0 or X < 0 or Y + sh > 2048 or X + sw > 2048: continue
                            if not (taken[Y:Y + sh, X:X + sw] & (st > 0)).any(): cand.append((nu, Y, X, st)); mixed += 1; done = True; break
                        if done: continue
                ok = False
                for _ in range(min(sub.size, 400)):                    # the best free site in the block's middle part
                    yy, xx = np.unravel_index(np.argmax(sub), sub.shape); Y, X = y0 + yy, x0 + xx
                    if sub[yy, xx] < -0.5: break
                    if not (taken[Y:Y + sh, X:X + sw] & (st > 0)).any(): ok = True; break
                    sub[yy, xx] = -1
                if not ok: Probe["no_free_site"] = Probe.get("no_free_site", 0) + 1; continue   # counted: a block whose middle is full
                cand.append((sub[yy, xx], Y, X, st))
        # exactly Keen's number of deposits: the blocks with the poorest geology give up theirs, spread over the face (every k-th of the
        # lowest scores), so no area loses its reach (the drop count is ny*nx - n, fewer than one row)
        drop = len(cand) - n
        if drop > 0:
            # one drop in each of `drop` equal runs of the block list (rows in order), the poorest geology in its run: the gaps are spread
            # evenly over the face instead of meeting where the geology is poor (measured: clustered drops cost the moons' silver reach)
            runs = np.array_split(np.arange(len(cand)), drop); dropset = set(int(r[np.argmin([cand[i][0] for i in r])]) for r in runs if len(r))
            cand = [c for i, c in enumerate(cand) if i not in dropset]
        placed = 0
        for sc, Y, X, st in cand:
            put = st > 0
            if (taken[Y:Y + st.shape[0], X:X + st.shape[1]] & put).any(): continue
            newB[Y:Y + st.shape[0], X:X + st.shape[1]][put] = st[put]; taken[Y:Y + st.shape[0], X:X + st.shape[1]] |= put; placed += 1
            if o == "Nickel": nickel.append((Y, X, st.shape[0], st.shape[1], float(U[Y, X])))
        if o == "Nickel" and nickel: UM_MIN = float(np.percentile([q[4] for q in nickel], 100 - MIX_SHARE * 100))   # the most ultramafic nickel spots
        report.append("%s %-9s Keen deposits %5d  ours %5d  (blocks %d x %d, Keen spacing %.0f px)%s" % (f, o, n, placed, ny, nx, step, "; %d beside an ultramafic nickel spot" % mixed if mixed else ""))
    rgb[..., 2] = newB
    Image.fromarray(rgb).save(os.path.join(OUT, f + "_mat.png"))
    print(f, "done")
report.append("blocks with no free site: %d" % Probe.get("no_free_site", 0)); open(os.path.join(OUT, "ore_layout_report.txt"), "w").write("\n".join(report) + "\n"); print("\n".join(report[:9]))
