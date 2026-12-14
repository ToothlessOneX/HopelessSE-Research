# make_coralpatch.py - HopelessBiosphere reef PATCHES rebuilt from West Hawaii data (v0.31.0; owner 2026-11-02: "rebuild them"). Replaces the
# Acropora tables/elkhorn patches of tools/make_coralcanopy.py (kept as history): the NOAA NCRMP West Hawaii colonies (research/
# coral_westhawaii_ncrmp.json, 53 site visits) hold no Acropora. Same names and LOD scheme (HS_CoralCrest/Slope/Deep + _LOD1, _LOD2), so the
# environment items (Mod/Data/HopelessBiosphere_Kelp.sbc) still place them, one patch ~21 m across about every 17 m.
# A patch carries the lobe and finger coral colonies of 20 cm and more (the cover you see from far, everywhere on the reef). The 5-20 cm
# colonies, cauliflower and rice coral stay in the bottom-animal layer (Data/benthos.csv stony_* kinds) near the diver. v0.35.0: the 20-60
# and >= 60 cm lobe/finger benthos kinds are back at 0.733 x density (the patches cover 26.7 % of the ground), so the mean is the NCRMP value.
# Counts per patch = NCRMP density of the 20-60 cm and >= 60 cm colonies in the zone's depth bin x 294 m2 (the area of one item spot), spread
# over the 10.5 m patch radius; Poisson from the seed:
#   crest = NCRMP 'Shallow' (0-6 m, 233.2 m2 surveyed), slope = 'Mid' (6-18 m, 196.25 m2), deep = 'Deep' (18-30 m, 135.0 m2 = 564.45 - the
#   other two). Each colony takes a measured length and form drawn from the colonies of its species and class in that bin (all bins if fewer than
#   5 there); lengths over 1.6 m are drawn as 1.6 m (GAME CHOICE, as make_benthos6).
# Shapes and texture atlas: make_benthos6.py (Benthos6; photos and colours listed there). Lower tessellation for patches (GAME CHOICE: a patch is
# seen far more often from a distance). Mounds continue into the ground (skirt) so they sit on slopes (as make_coralcanopy.bury).
# usage: python3 make_coralpatch.py <out dir> 'Textures\Benthos'
import sys, os, math, json, struct
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_benthos6 as B6
B = B6.B; B2 = B6.B2; norm = B.norm; OUT, TEXDIR = B.OUT, B.TEXDIR
DATA = B6.DATA; R_PATCH = 5.0; SLOPE_BURY = 0.6   # v0.34.0: 5 m (was 10.5): see platform()
AREA = math.pi * R_PATCH ** 2   # v0.34.0: the patch carries the NCRMP density over its own area (a reef head); one patch per item spot
                    # (0.0034 per m2, measured from the IL, tools/make_kelpcanopy.py) covers 27 % of the coral ground with big colonies (was the
                    # whole spot area at 10.5 m: on 10-14 deg coral ground the 21 m patch stood up to 2.7 m off the ground downhill)
BIN_AREA = {"S": 233.2, "M": 196.25, "D": 564.45 - 233.2 - 196.25}
ZONES = {"HS_CoralCrest": "S", "HS_CoralSlope": "M", "HS_CoralDeep": "D"}
SPECIES = {"poritesl": "Porites lobata", "poritesc": "Porites compressa"}   # the taxa with >= 60 cm colonies (others < 0.01/m2 or none)

def big(sp, b, lo=60, hi=1e9):
    rows = [r for r in DATA[SPECIES[sp]] if lo <= r[0] < hi]; here = [r for r in rows if r[2] == b]
    return len(here) / BIN_AREA[b], (here if len(here) >= 5 else rows)

def mound(m, c, yaw, Lm, H, rng, k, nu, nv, lobes):
    """Lumpy dome (as make_benthos6.lumpy) on a short reef-rock foot 12 cm into the patch's platform (see platform())."""
    RB, RR = B.cell(2 * k), B.cell(8); W = B2.W_(c, yaw); R = Lm / 2; off = rng.uniform(0, 2 * math.pi, 6); ids = {}
    bump = lambda ph, th: 1 + math.sin(th) * (0.15 * math.sin(lobes * ph + off[0]) + 0.08 * math.sin((lobes + 3) * ph + off[1]) + 0.12 * math.sin(3 * th + off[2]) * math.cos(2 * ph + off[3]))
    drop = 0.12                                                                     # down into the reef-rock platform under the patch
    for j in range(nv + 1):
        th = math.pi / 2 * j / nv
        for i in range(nu + 1):
            ph = 2 * math.pi * i / nu; b = bump(ph, th); r = R * math.sin(th) * b; y = H * math.cos(th) * b
            x, z = math.cos(ph) * r, math.sin(ph) * r * 0.85
            nn = norm(np.array([math.cos(ph) * math.sin(th) / R, math.cos(th) / max(H, 1e-3), math.sin(ph) * math.sin(th) / (R * 0.85)]))
            ids[(i, j)] = m.v(W(np.array([x, y, z])), W(nn) - W(np.zeros(3)), np.array([1.0, 0, 0]), B.sub(RB, i / nu, j / nv))
    for j in range(nv):
        for i in range(nu):
            a, b_, cc, e = ids[(i, j)], ids[(i + 1, j)], ids[(i + 1, j + 1)], ids[(i, j + 1)]; m.tri(a, cc, b_); m.tri(a, e, cc)
    top, bot = [], []                                                               # the rock base: equator ring -> flared ring below the ground
    for i in range(nu + 1):
        ph = 2 * math.pi * i / nu; b = bump(ph, math.pi / 2); r = R * b; fl = r + 0.5 * drop
        nn = norm(np.array([math.cos(ph), 0.8, math.sin(ph)]))
        top.append(m.v(W(np.array([math.cos(ph) * r, 0.0, math.sin(ph) * r * 0.85])), W(nn) - W(np.zeros(3)), np.array([1.0, 0, 0]), B.sub(RR, i / nu, 0.0)))
        bot.append(m.v(W(np.array([math.cos(ph) * fl, -drop, math.sin(ph) * fl * 0.85])), W(nn) - W(np.zeros(3)), np.array([1.0, 0, 0]), B.sub(RR, i / nu, min(1.0, drop / 2))))
    for i in range(nu):
        m.tri(top[i], top[i + 1], bot[i + 1]); m.tri(top[i], bot[i + 1], bot[i])

def thicket(m, c, yaw, Lm, rng, k, cap, nu, nv):
    """Finger coral thicket for patches: a packed mound of fingers (photos: the fingers touch, the thicket reads as one lumpy mound) drawn as a
    mound 0.8 of the thicket height with at most `cap` short blunt finger ends standing out of its top (GAME CHOICE for the triangle budget)."""
    RD = B.cell(2 * k + 1); W = B2.W_(c, yaw); R = Lm / 2; H = min(0.5, 0.45 * Lm); Hm = 0.8 * H
    mound(m, c, yaw, Lm, Hm, rng, k, nu, nv, 9)
    n = cap; ga = math.pi * (3 - math.sqrt(5)); fr = max(0.011, min(0.03, R / math.sqrt(n) * 0.35))
    for f in range(n):
        rr = R * 0.8 * math.sqrt((f + 0.5) / n); ph = f * ga; x, z = math.cos(ph) * rr, math.sin(ph) * rr * 0.85
        y0 = Hm * math.sqrt(max(0, 1 - (rr / (R * 0.95)) ** 2)) * 0.9; h = y0 + (H - Hm) * rng.uniform(0.7, 1.3) + fr
        pts = [np.array([x, y0 - fr, z]), np.array([x, h, z]) + rng.normal(0, fr * 0.2, 3)]
        ring = B2.tube(m, [W(q) for q in pts], [fr, fr * 0.95], [1, 1], RD, 4)
        tip = m.v(W(pts[-1] + np.array([0, fr * 0.8, 0])), np.array([0, 1.0, 0]), np.array([1.0, 0, 0]), B.sub(RD, 0.5, 1.0))
        for q in range(len(ring[-1]) - 1): m.tri(ring[-1][q], tip, ring[-1][q + 1])

def platform(m, rng, lod):
    """v0.34.0: the reef-rock platform the colonies stand on. The game turns an item along gravity only, and coral ground is 10-14 deg
    steep (measured on the BenthosSim scene: coral cells' slope p10 10.8, p99 14.4 deg), so on the downhill side of a 21 m patch the ground
    lies up to ~2.7 m under its colonies. Under each colony a skirt showed as a pillar (BenthosSim scene render); one platform under the
    whole patch shows instead as a reef ledge on the downhill side (reef framework the corals grow on) and is under the ground uphill and on
    flat ground (3 cm down). Edge: lumpy; it drops 0.27 x the radius + 0.3 m and flares out 0.6 m per m (GAME CHOICE)."""
    RR = B.cell(8); na = (32, 20, 12)[lod]; nr = (6, 3, 2)[lod]; off = rng.uniform(0, 2 * math.pi, 4); Re = R_PATCH + 0.6
    edge = [Re * (1 + 0.05 * math.sin(5 * a + off[0]) + 0.03 * math.sin(11 * a + off[1])) for a in np.linspace(0, 2 * math.pi, na + 1)]
    pt = lambda i, j: np.array([math.cos(2 * math.pi * i / na) * edge[i] * j / nr, -0.03, math.sin(2 * math.pi * i / na) * edge[i] * j / nr])
    up = np.array([0, 1.0, 0]); tg = np.array([1.0, 0, 0])
    for i in range(na):                                                             # each quad maps the whole rock cell (~1 m a repeat; the
        for j in range(nr):                                                         # atlas cannot wrap, so quads get their own corners)
            q = [m.v(pt(i, j), up, tg, B.sub(RR, 0, 0)), m.v(pt(i + 1, j), up, tg, B.sub(RR, 1, 0)), m.v(pt(i + 1, j + 1), up, tg, B.sub(RR, 1, 1)), m.v(pt(i, j + 1), up, tg, B.sub(RR, 0, 1))]
            m.tri(q[0], q[2], q[1]); m.tri(q[0], q[3], q[2])
    drop = 0.27 * Re + 0.3
    for i in range(na):
        cs = []
        for ii in (i, i + 1):
            a = 2 * math.pi * ii / na; e = edge[ii]; nn = norm(np.array([math.cos(a), 0.6, math.sin(a)]))
            cs.append((np.array([math.cos(a) * e, -0.03, math.sin(a) * e]), np.array([math.cos(a) * (e + 0.6 * drop), -drop, math.sin(a) * (e + 0.6 * drop)]), nn))
        vv = min(1.0, drop / 1.5)
        q = [m.v(cs[0][0], cs[0][2], tg, B.sub(RR, 0, 0)), m.v(cs[1][0], cs[1][2], tg, B.sub(RR, 1, 0)), m.v(cs[1][1], cs[1][2], tg, B.sub(RR, 1, vv)), m.v(cs[0][1], cs[0][2], tg, B.sub(RR, 0, vv))]
        m.tri(q[0], q[1], q[2]); m.tri(q[0], q[2], q[3])

def pos_in(rng, rmax):
    r = rmax * math.sqrt(rng.random()); a = rng.uniform(0, 2 * math.pi); return np.array([math.cos(a) * r, 0.0, math.sin(a) * r])

def patch(name, seed, lod):
    rng = np.random.default_rng(seed); m = B.M(); b = ZONES[name]; keep = (1.0, 0.6, 0.35)[lod]   # lower LODs drop colonies (GAME CHOICE, as before)
    counts = {}; platform(m, np.random.default_rng(seed + 1), lod)
    for cls, lo, hi in (("l", 60, 1e9), ("m", 20, 60)):
        nu, nv, cap = {("l", 0): (12, 5, 40), ("l", 1): (9, 3, 12), ("l", 2): (7, 2, 0), ("m", 0): (8, 3, 12), ("m", 1): (6, 2, 0), ("m", 2): (5, 2, 0)}[(cls, lod)]
        for sp in SPECIES:
            dens, pool = big(sp, b, lo, hi); n = int(rng.poisson(dens * AREA)); counts[sp + "_" + cls] = n
            for i in range(n):
                if rng.random() > keep: continue
                row = pool[int(rng.integers(0, len(pool)))]; Lm = min(1.6, row[0] / 100.0); c = pos_in(rng, R_PATCH); yaw = rng.uniform(0, 2 * math.pi)
                k = B6.SP_ORDER.index(sp)
                if sp == "poritesc" and row[1] in ("BR", "CO", "KN") and cap > 0: thicket(m, c, yaw, Lm, rng, k, cap, nu, nv)
                elif sp == "poritesc" and row[1] in ("BR", "CO", "KN"): mound(m, c, yaw, Lm, min(0.5, 0.45 * Lm), rng, k, nu, nv, 7)   # far LOD: the thicket as a mound
                else: mound(m, c, yaw, Lm, Lm * (0.5 if row[1] in ("MD", "KN", "CO") else 0.25 if row[1] == "EM" else 0.1), rng, k, nu, nv, 6)
    return m, counts

if __name__ == "__main__":
    info = {}
    for name in ZONES:
        seed = sum(map(ord, name)) * 17
        for lod in range(3):
            nm = name + ("" if lod == 0 else "_LOD%d" % lod); m, counts = patch(name, seed, lod)
            info[nm] = dict(B6.write_meshbin(m, os.path.join(OUT, nm + ".bin"), nm), colonies=counts)
        print(name, ZONES[name], info[name], info[name + "_LOD1"]["tris"], info[name + "_LOD2"]["tris"])
    json.dump(info, open(os.path.join(OUT, "coralpatch_info.json"), "w"), indent=1)
