# make_lakeplants.py - HopelessBiosphere 3D freshwater lake plants: one texture atlas + 3 plants, geometry as mesh.bin for MwmTool build.
# Photos looked at first (Wikimedia Commons, in the browser, 2026-10-31): "Vallisnérie Vallisneria spiralis Brantôme-Dronne 2014" 2/4/5,
# "Eelgrass Pupuke.jpg", "Vallisneria asiatica.JPG", "Herbier d'élodées (Elodea canadensis) ... Lille aout 2018" 01/03, "Elodea canadensis
# kz01.jpg", Lindman's plate "Vattenpest", "Potamogeton praelongus, Llyn Cregennen Isaf, Wales.jpg", "Potamogeton compressus underwater.jpg".
# What the photos show:
#  - Tape grass (Vallisneria): long narrow ribbons from rosettes, the whole bed streaming one way, most leaves lying at a low angle;
#    olive to yellow-green, some bright green young leaves, orange-red tips and edges; fine lengthwise veins; brown dead leaves.
#  - Waterweed (Elodea): dense low bushy mats; each shoot a stem with crowded whorls of 3 small recurved leaves, crowded into a dense head
#    at the tip; bright green young, olive-brown and silt-coated in the mats.
#  - White-stem pondweed (P. praelongus): pale straight-ish stems, alternate lance-shaped leaves that clasp the stem, arch out and curl,
#    wavy edges, boat-shaped tip, bright green with a pale midrib and pale parallel veins.
# Published values:
#  - Vallisneria americana: leaves to 3 m long, to 2.5 cm wide, blunt tip, green to sometimes reddish, midrib zone with many parallel veins
#    bounded by clear outer zones; leaves in bundles from short stems on creeping rhizomes; depths 1 to 4 m (Washington State Dept. of
#    Ecology, Aquatic Plant Guide, "valame").
#  - Elodea canadensis: leaves in whorls of three (rarely 2 or 4), 6-17 mm long, 1-4 mm broad, bright green, translucent; stems to 3 m or
#    more (Maryland Biodiversity Project 1764).
#  - Potamogeton praelongus: leaves 4-8 in (10-20 cm) long, 2-4 cm wide, lance-linear to lance-elliptic, boat-shaped tip, usually wavy
#    edges, alternate, more or less spiral; leaves bright green; stems straw-coloured to whitish; plant to 6+ ft; shallow to 20+ ft deep
#    (minnesotawildflowers.info, White-stem Pondweed).
# Game lengths are kept at the lower part of these ranges (lake beds in the game are 1-20 m deep): tape grass 0.4-1.4 m, pondweed 0.6-1.6 m.
# Sway: per-material WindScale bands, as make_seagrass.py (joint opening at most STEP*10*0.3 = 0.45 cm).
# usage: python3 make_lakeplants.py <out dir> <texture folder in game paths, e.g. Textures\Kelp>
import sys, os, math, struct, random, json
import numpy as np
from PIL import Image
OUT = sys.argv[1]; TEXDIR = sys.argv[2]; os.makedirs(OUT, exist_ok=True)
sys.argv = [sys.argv[0], os.path.join(OUT, "_unused"), TEXDIR]
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K
S = 2048                                                       # atlas 2048 x 2048
# atlas regions (pixels):  tape grass leaves x 0-511 (4 x 128 px = up to 2.5 cm; v: 2048 px = 1.5 m)
#                          pondweed leaves x 512-1023, y 0-511 (4 x 128 px = 4 cm wide, 512 px = 20 cm long); pondweed stem x 512-543, y 512-2047
#                          waterweed sprig cards x 1024-2047 (4 x 256 px = 12 cm wide, 2048 px = 40 cm long)
VAL_V = 1.5; POT_LEN = 0.20; ELO_W, ELO_LEN = 0.12, 0.40; ELO_ROW = 1024   # sprig cards: 256 x 854 px, two rows of 4
col = np.zeros((S, S, 3), np.float32); al = np.zeros((S, S), np.float32); hh = np.zeros((S, S), np.float32); gl = np.full((S, S), 0.40, np.float32)
rng = np.random.default_rng(77)

def tape_leaf(k):
    """Tape grass ribbon, tip at v=0. k: 0 bright green young, 1 olive-yellow, 2 olive with red-orange tip and edges, 3 dead brown."""
    cw = 128; ys, xs = np.mgrid[0:S, 0:cw].astype(np.float32); v = ys / (S - 1) * VAL_V; u = (xs + 0.5) / cw
    d = np.abs(u - 0.5) * 2
    tip = 0.008; half = np.where(v < tip, np.sqrt(np.clip(1 - ((tip - v) / tip) ** 2, 0, 1)), 1.0)   # blunt tip (WA Ecology)
    a = np.clip((half - d) * 25, 0, 1)
    base = [np.array([0.36, 0.54, 0.13]), np.array([0.52, 0.50, 0.15]), np.array([0.46, 0.44, 0.13]), np.array([0.20, 0.14, 0.06])][k]
    up = np.clip(1 - v / 1.2, 0, 1)                                           # 1 at the tip
    c = base * (0.88 + 0.12 * (1 - up))[..., None] + np.array([0.05, 0.04, -0.01]) * up[..., None]
    zone = np.exp(-(d / 0.55) ** 6)                                           # veined midrib zone, clearer (paler, thinner) outer zones
    c = c * (0.86 + 0.14 * zone)[..., None] + (1 - zone)[..., None] * np.array([0.05, 0.05, 0.02])
    veins = 0.5 + 0.5 * np.cos(u * math.pi * 2 * 7)
    c = c * (0.92 + 0.12 * veins * zone)[..., None] * (0.92 + 0.10 * K._noise((S, cw), 40, rng, 3))[..., None]
    if k == 2:                                                                # red-orange tip and edges (photos)
        red = np.clip((up - 0.85) / 0.12, 0, 1) * 0.6 + np.clip((d - 0.75) / 0.25, 0, 1) * 0.35 * np.clip((up - 0.5) / 0.5, 0, 1)
        c = c * (1 - red[..., None]) + np.array([0.55, 0.26, 0.08]) * red[..., None]
    if k == 3: c = c * (0.8 + 0.4 * K._noise((S, cw), 15, rng, 3))[..., None]
    h = (1 - d ** 2) * 0.4 + 0.06 * veins
    return c, a, h

def pond_leaf(k):
    """Pondweed leaf, 4 cm x 20 cm cell, tip at y=0, base (clasping) at y=511. Lance shape, boat tip, pale midrib + parallel veins."""
    cw, ch = 128, 512; r = random.Random(k)
    ys, xs = np.mgrid[0:ch, 0:cw].astype(np.float32); t = ys / (ch - 1); u = (xs + 0.5) / cw; x = (u - 0.5) * 2
    wid = np.clip(np.clip(np.sin(np.clip(t, 0, 1) * math.pi), 0, 1) ** 0.55 * (1 - 0.25 * t), 0, 1) * 0.96   # widest a little above the middle
    wid = np.maximum(wid, 0.32 * np.clip((t - 0.86) / 0.06, 0, 1) * np.clip((1.0 - t) / 0.03, 0, 1))   # rounded base clasping the stem
    a = np.clip((wid - np.abs(x)) * 60, 0, 1)
    base = [np.array([0.30, 0.50, 0.12]), np.array([0.27, 0.46, 0.11]), np.array([0.33, 0.47, 0.13]), np.array([0.36, 0.38, 0.13])][k]
    rel = np.abs(x) / np.maximum(wid, 0.05)
    mid = np.exp(-(np.abs(x) / 0.035) ** 2)
    veins = np.zeros_like(x)
    for vv in (0.33, 0.62, 0.85): veins = np.maximum(veins, np.exp(-((rel - vv) / 0.035) ** 2) * 0.7)
    c = base * (0.95 + 0.08 * K._noise((ch, cw), 20, rng, 3))[..., None]
    c = c * (1 - 0.6 * mid)[..., None] + np.array([0.78, 0.80, 0.55]) * (0.6 * mid)[..., None]
    c = c * (1 - 0.30 * veins)[..., None] + np.array([0.60, 0.68, 0.36]) * (0.30 * veins)[..., None]
    c = c * (1.04 - 0.12 * rel ** 3)[..., None]
    if k == 3: c = c * (1 - 0.12 * np.clip(K._noise((ch, cw), 10, rng, 2), 0, 1))[..., None]   # older leaf, darker patches
    h = (1 - rel ** 2) * 0.3 + 0.2 * mid + 0.08 * veins
    return c, a, h

def stem_strip():
    cw, ch = 32, 1536; ys, xs = np.mgrid[0:ch, 0:cw].astype(np.float32); u = (xs + 0.5) / cw; d = np.abs(u - 0.5) * 2
    a = np.clip((0.9 - d) * 20, 0, 1)
    c = np.array([0.55, 0.57, 0.38]) * (0.85 + 0.15 * (1 - d ** 2))[..., None] * (0.95 + 0.08 * K._noise((ch, cw), 30, rng, 2))[..., None]
    return c, a, (1 - d ** 2) * 0.5

def elodea_card(k):
    """A waterweed SPRIG (branch card): a main shoot with 3-5 side shoots, drawn from a 3D model of it. Each shoot: a stem with crowded
    whorls of 3 recurved leaves (6-17 x 1-4 mm, here 10-14 x 2.5-3.5 mm), crowded into a dense head at the tip (photos, Lindman's plate).
    One sprig card stands for a tangle of shoots, as game foliage does (leaf -> branch card -> plant). Tip of the main shoot at y=0."""
    cw = 256; px = cw / ELO_W; ch = int(ELO_LEN * px) + 1; r = random.Random(500 + k)
    zb = np.full((ch, cw), -1e9, np.float32); c = np.zeros((ch, cw, 3), np.float32)
    base = [np.array([0.24, 0.42, 0.10]), np.array([0.24, 0.34, 0.10]), np.array([0.27, 0.28, 0.11]), np.array([0.30, 0.25, 0.15])][k % 4]   # photos: bright green young, olive-brown silted mats
    silt = [0.0, 0.1, 0.35, 0.55][k % 4]                                      # mats in the photos are silt-coated olive-brown
    def splat(P, colr, depth):
        X = (P[:, 0] * px + cw / 2).astype(int); Y = (P[:, 1] * px).astype(int)
        ok = (X >= 0) & (X < cw) & (Y >= 0) & (Y < ch)
        for xi, yi, zi, ci in zip(X[ok], Y[ok], depth[ok], colr[ok]):
            if zi > zb[yi, xi]: zb[yi, xi] = zi; c[yi, xi] = ci
    def shoot(tip, attach, sway):
        """Stem from attach (lower, y large) to tip (upper); y grows downward on the card."""
        n = 200; T = np.linspace(0, 1, n)                                      # 0 at the tip
        P = tip[None, :] * (1 - T[:, None]) + attach[None, :] * T[:, None]
        P[:, 0] += sway * np.sin(T * math.pi) ; P[:, 2] += sway * 0.5 * np.sin(T * math.pi * 1.3)
        tang = np.gradient(P, axis=0); tang /= np.linalg.norm(tang, axis=1, keepdims=True)   # points from tip toward the base
        Ls = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(P, axis=0), axis=1))])
        for q in range(0, n, 2):
            for w_ in (-0.0006, 0, 0.0006):
                pp = P[q] + np.array([w_, 0, 0]); splat(pp[None, :], (base * 1.2 + 0.03)[None, :], np.array([pp[2] + 0.0004]))
        s = 0.004; i = 0
        while s < Ls[-1] - 0.003:
            q = int(np.searchsorted(Ls, s)); q = min(q, n - 1); p0 = P[q]; dvec = -tang[q]      # dvec points toward the tip
            crowd = min(1, s / 0.06)
            a1 = np.cross(dvec, [0, 0, 1.0]); a1 = a1 / (np.linalg.norm(a1) + 1e-9); a2 = np.cross(dvec, a1)
            for j in range(3):
                az = 2 * math.pi * j / 3 + i * math.pi / 3 + r.uniform(-0.2, 0.2)
                radial = a1 * math.cos(az) + a2 * math.sin(az)
                Lf = r.uniform(0.010, 0.014) * (0.65 + 0.35 * crowd); W = r.uniform(0.0025, 0.0035)
                elev = math.radians(r.uniform(15, 35) if crowd < 0.5 else r.uniform(45, 75))   # head: leaves close up to the stem; lower: spread
                ts = np.linspace(0, 1, 34); ws = np.linspace(-1, 1, 7); Tg, Wg = np.meshgrid(ts, ws); Tg = Tg.ravel(); Wg = Wg.ravel()
                ang = elev + math.radians(30) * Tg ** 2                         # recurved
                half = W / 2 * np.clip(np.sin(Tg * math.pi), 0, 1) ** 0.5 * (1 - 0.3 * Tg)
                sidev = np.cross(dvec, radial)
                Pq = p0[None, :] + (Tg * Lf)[:, None] * (np.cos(ang)[:, None] * dvec[None, :] + np.sin(ang)[:, None] * radial[None, :]) + (Wg * half)[:, None] * sidev[None, :]
                face = 0.75 + 0.25 * radial[2]
                cc = base * face * (0.9 + 0.2 * r.random()) + 0.05 * Tg[:, None] * np.array([0.6, 0.6, 0.2])
                cc = cc * (1 - silt) + np.array([0.30, 0.27, 0.20]) * silt * (0.8 + 0.4 * r.random())
                splat(Pq, cc, Pq[:, 2])
            s += 0.0012 + 0.0022 * crowd * r.uniform(0.8, 1.2); i += 1
    main_tip = np.array([r.uniform(-0.003, 0.003), 0.012, 0]); main_base = np.array([r.uniform(-0.01, 0.01), ELO_LEN, 0])
    shoot(main_tip, main_base, r.uniform(-0.01, 0.01))
    nb = r.randint(3, 5)
    for b in range(nb):                                                       # side shoots: attach low, tips up and out (branching sprig)
        ay = r.uniform(0.12, 0.36); side = (-1) ** b
        at = np.array([main_base[0] * ay / ELO_LEN, ay, 0.0])
        tip = np.array([side * r.uniform(0.022, ELO_W / 2 - 0.016), r.uniform(0.03, ay - 0.08), r.uniform(-0.02, 0.02)])
        shoot(tip, at, side * r.uniform(0.004, 0.012))
    a = (zb > -1e8).astype(np.float32)
    from PIL import ImageFilter
    a = np.asarray(Image.fromarray((a * 255).astype(np.uint8)).filter(ImageFilter.MaxFilter(3)).filter(ImageFilter.GaussianBlur(0.6))).astype(np.float32) / 255
    filled = zb > -1e8
    for _ in range(3):                                                        # bleed colour into the 1-2 px alpha fringe
        cc = np.stack([np.asarray(Image.fromarray(c[..., q]).filter(ImageFilter.MaxFilter(3))) for q in range(3)], -1)
        c = np.where(filled[..., None], c, cc); filled = filled | (cc.sum(-1) > 0)
    hgt = np.where(zb > -1e8, (zb + 0.03) / 0.06, 0)
    return c, np.clip((a - 0.35) * 3, 0, 1), np.clip(hgt, 0, 1) * 0.6

def build_atlas():
    for k in range(4):
        c, a, h = tape_leaf(k); col[:, k * 128:(k + 1) * 128] = c; al[:, k * 128:(k + 1) * 128] = a; hh[:, k * 128:(k + 1) * 128] = h; gl[:, k * 128:(k + 1) * 128] = 0.45
        c, a, h = pond_leaf(k); x0 = 512 + k * 128; col[0:512, x0:x0 + 128] = c; al[0:512, x0:x0 + 128] = a; hh[0:512, x0:x0 + 128] = h; gl[0:512, x0:x0 + 128] = 0.50
        for row in (0, 1):
            c, a, h = elodea_card(k + 4 * row); x0 = 1024 + k * 256; y0 = row * ELO_ROW; n_ = c.shape[0]
            col[y0:y0 + n_, x0:x0 + 256] = c; al[y0:y0 + n_, x0:x0 + 256] = a; hh[y0:y0 + n_, x0:x0 + 256] = h; gl[y0:y0 + n_, x0:x0 + 256] = 0.15
        print("atlas variant", k)
    c, a, h = stem_strip(); col[512:2048, 512:544] = c; al[512:2048, 512:544] = a; hh[512:2048, 512:544] = h
    gx = np.gradient(hh, axis=1) * 3; gy = np.gradient(hh, axis=0) * 3
    n = np.dstack([-gx, gy, np.ones_like(hh)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    cm = np.dstack([col, np.zeros_like(al)]); ng = np.dstack([n * 0.5 + 0.5, gl]); am = np.dstack([al, al, al, np.ones_like(al)])
    return cm, ng, am

# ---------------------------------------------------------------- geometry
NB = 34; BAND_H = 0.05; STEP = 0.0015
BANDS = [(STEP * k, 1.1 if k else 0.0) for k in range(NB)]
K.BANDS = BANDS
def band_of(y): return max(0, min(NB - 1, int(y / BAND_H)))
MAXSEG = 0.07; OVER = 0.010; UP = np.array([0, 1.0, 0])
def rot(axis, ang, vec):
    axis = axis / np.linalg.norm(axis); c, s = math.cos(ang), math.sin(ang)
    return vec * c + np.cross(axis, vec) * s + axis * np.dot(axis, vec) * (1 - c)
def curve(base, L, lean_dir, arch, twist, face0, n_s, wav=0.0, ph=0.0, flat=False, start_dir=None, prof=1.5):
    bend_axis = np.cross(UP, lean_dir); bend_axis = bend_axis if np.linalg.norm(bend_axis) > 1e-6 else np.array([1.0, 0, 0])
    d0 = UP if start_dir is None else start_dir
    P = [base.copy()]; Sd = []; Dd = []; arc = [0.0]; ds = L / n_s
    for k in range(n_s + 1):
        t = k / n_s
        d = lean_dir if flat else rot(bend_axis, arch * t ** prof + wav * math.sin(t * 3.0 + ph) * t, d0)
        side = rot(d, twist * t, face0 - d * np.dot(face0, d)); nl = np.linalg.norm(side); side = side / nl if nl > 1e-9 else np.cross(d, UP)
        Sd.append(side); Dd.append(d)
        if k < n_s: P.append(P[-1] + d * ds); arc.append(arc[-1] + ds)
    return P, Sd, Dd, arc
def cuts_of(P, arc):
    cuts = [0]; n_s = len(P) - 1
    for k in range(1, n_s + 1):
        if band_of(P[k][1]) != band_of(P[cuts[-1]][1]) or arc[k] - arc[cuts[-1]] >= MAXSEG or k == n_s: cuts.append(k)
    return cuts
def strip(m, P, Sd, arc, w, u0, u1, vmap, keel=0.0, wave=None):
    """Quads along the curve, cut at band boundaries. vmap(arc) -> v. keel>0: two halves folded about the midline (pondweed leaf).
    wave(arc) -> margin lift (m) along the normal (wavy edges)."""
    n_s = len(P) - 1; ds = arc[1] - arc[0]; L = arc[-1]; cuts = cuts_of(P, arc)
    for i in range(len(cuts) - 1):
        a_, b_ = cuts[i], cuts[i + 1]; p0, p1 = P[a_], P[b_]; last = b_ == n_s
        p1e = p1 if last else p1 + (p1 - P[b_ - 1]) / ds * OVER
        fn = np.cross(p1 - p0, Sd[a_]); nl = np.linalg.norm(fn); fn = fn / nl if nl > 1e-9 else UP
        if fn[1] < 0: fn = -fn
        n = K.norm(fn * 0.75 + UP * 0.25); band = band_of(min(p0[1], p1[1]) + 1e-4)
        v0 = vmap(arc[a_]); v1 = vmap(min(L, arc[b_] + (0 if last else OVER)))
        wa = w(arc[a_]) if callable(w) else w; wb = w(arc[b_]) if callable(w) else w
        if keel <= 0:
            s0, s1 = Sd[a_] * wa / 2, Sd[b_] * wb / 2
            m.quad(p0 - s0, p0 + s0, p1e + s1, p1e - s1, list(n), list(Sd[a_]), (u0, v0), (u1, v0), (u1, v1), (u0, v1), band)
        else:
            um = (u0 + u1) / 2
            for sgn, uo in ((-1, u0), (1, u1)):
                lift0 = keel * wa / 2 + (wave(arc[a_]) * sgn if wave else 0); lift1 = keel * wb / 2 + (wave(arc[b_]) * sgn if wave else 0)
                e0 = p0 + Sd[a_] * sgn * wa / 2 + fn * lift0; e1 = p1e + Sd[b_] * sgn * wb / 2 + fn * lift1
                hn = K.norm(np.cross(p1e - p0, e0 - p0)); hn = hn if hn[1] >= 0 else -hn
                hn = K.norm(hn * 0.75 + UP * 0.25)
                if sgn < 0: m.quad(e0, p0, p1e, e1, list(hn), list(Sd[a_]), (uo, v0), (um, v0), (um, v1), (uo, v1), band)
                else: m.quad(p0, e0, e1, p1e, list(hn), list(Sd[a_]), (um, v0), (uo, v0), (uo, v1), (um, v1), band)

def new_mesh(): m = K.Mesh(); m.tri = {b: [] for b in range(NB)}; return m

def tape_bed(radius, rosettes, seed):
    r = random.Random(seed); m = new_mesh(); flow = r.uniform(0, 2 * math.pi)
    for s in range(rosettes):
        a = r.uniform(0, 2 * math.pi); rr = radius * math.sqrt(r.random()); base = np.array([math.cos(a) * rr, -0.04, math.sin(a) * rr])
        edge = 1 - 0.45 * (rr / radius) ** 2; n = r.randint(4, 8)                    # rosettes of 4-8 leaves (photos)
        sh_az = flow + math.pi / 2 + r.gauss(0, 0.5)
        for l in range(n):
            L = min(1.4, max(0.35, r.lognormvariate(math.log(0.75), 0.30) * edge))      # 0.4-1.4 m in the game (published to 3 m)
            w = r.uniform(0.006, 0.013)                                                  # 6-13 mm (photos; published to 25 mm)
            la = flow + r.gauss(0, 0.45); lean = np.array([math.cos(la), 0, math.sin(la)])
            arch = r.uniform(1.05, 1.50)                                                 # most leaves lie at a low angle, streaming (photos)
            face0 = np.array([math.cos(sh_az), 0, math.sin(sh_az)]); var = r.choice([0, 1, 1, 1, 2, 2, 2])
            P, Sd, Dd, arc = curve(base, L, lean, arch, r.uniform(-1.0, 1.0), face0, 96, r.uniform(0, 0.25), r.uniform(0, 6.28), prof=0.45)
            strip(m, P, Sd, arc, w, var * 128 / S, (var + 1) * 128 / S, lambda s_, L=L: (L - s_) / VAL_V / 1.0)
    for _ in range(max(3, rosettes // 6)):                                               # dead leaves on the bottom (photos)
        a = r.uniform(0, 2 * math.pi); rr = radius * 1.1 * math.sqrt(r.random()); base = np.array([math.cos(a) * rr, 0.005, math.sin(a) * rr])
        da = r.uniform(0, 2 * math.pi); lean = np.array([math.cos(da), 0, math.sin(da)]); L = r.uniform(0.25, 0.7)
        P, Sd, Dd, arc = curve(base, L, lean, 0, r.uniform(-0.3, 0.3), np.array([-lean[2], 0, lean[0]]), 24, flat=True)
        strip(m, P, Sd, arc, r.uniform(0.006, 0.011), 3 * 128 / S, 4 * 128 / S, lambda s_, L=L: (L - s_) / VAL_V)
    return m

def elodea_mat(radius, shoots, seed):
    r = random.Random(seed); m = new_mesh(); flow = r.uniform(0, 2 * math.pi)
    for s in range(shoots):
        a = r.uniform(0, 2 * math.pi); rr = radius * math.sqrt(r.random()); base = np.array([math.cos(a) * rr, -0.03, math.sin(a) * rr])
        edge = 1 - 0.7 * (rr / radius) ** 2                                          # mats are domed: lower at the edge
        L = min(ELO_LEN, max(0.18, r.uniform(0.30, 0.40) * edge))                     # mats 20-40 cm high (photo); stems longer lie over
        la = flow + r.gauss(0, 1.0) if r.random() < 0.7 else r.uniform(0, 6.28); lean = np.array([math.cos(la), 0, math.sin(la)])
        arch = r.uniform(0.15, 0.9); var = r.choice([0, 1, 2, 2, 3, 3, 3]) + 4 * r.randint(0, 1); az = r.uniform(0, math.pi)   # tangled, olive-brown silted mats (photo)
        for cross in (0, math.pi / 2):                                                # two crossed cards per shoot (branch-card method)
            face0 = np.array([math.cos(az + cross), 0, math.sin(az + cross)])
            P, Sd, Dd, arc = curve(base, L, lean, arch, r.uniform(-0.4, 0.4), face0, 40, r.uniform(0, 0.6), r.uniform(0, 6.28), prof=0.8)
            u0 = (1024 + (var % 4) * 256) / S; u1 = (1024 + (var % 4 + 1) * 256) / S; row = var // 4
            strip(m, P, Sd, arc, ELO_W, u0, u1, lambda s_, L=L, row=row: (row * ELO_ROW + (L - s_) / ELO_LEN * (ELO_LEN * 256 / ELO_W)) / S)
    return m

def pondweed_stand(radius, stems, seed):
    r = random.Random(seed); m = new_mesh(); flow = r.uniform(0, 2 * math.pi)
    def stem(base, H, lean, arch, start_dir, leaf0):
        az = r.uniform(0, math.pi); keep = None
        for cross in (0, math.pi / 2):                                                # stem: two crossed 3 mm strips
            face0 = np.array([math.cos(az + cross), 0, math.sin(az + cross)])
            P, Sd, Dd, arc = curve(base, H, lean, arch, 0, face0, 60, 0.35, leaf0 * 7, start_dir=start_dir, prof=1.0)
            strip(m, P, Sd, arc, 0.003, 514 / S, 542 / S, lambda s_: (520 + s_ * 900) / S)
            keep = (P, Dd, arc)
        P, Dd, arc = keep; y = r.uniform(0.06, 0.12); i = 0; phy = r.uniform(0, 6.28); tips = []
        while y < H - 0.01:                                                           # alternate leaves, about 2/5 turn apart (spiral)
            k = min(len(P) - 1, int(y / H * (len(P) - 1))); p = P[k]; d = Dd[k]
            out_az = phy + i * 2 * math.pi * 0.4; o = np.array([math.cos(out_az), 0, math.sin(out_az)]); o = o - d * np.dot(o, d); o /= np.linalg.norm(o)
            top = 1 - y / H
            Lf = r.uniform(0.10, 0.20) * (0.7 + 0.3 * min(1, top * 4)); W = r.uniform(0.02, 0.04)   # 10-20 cm x 2-4 cm (Minnesota Wildflowers)
            spread = math.radians(r.uniform(50, 75) if top > 0.15 else r.uniform(20, 40))        # leaves spread from the stem; the top ones close up
            start = K.norm(d * math.cos(spread) + o * math.sin(spread))
            face0 = np.cross(start, o); face0 = face0 / np.linalg.norm(face0) if np.linalg.norm(face0) > 1e-6 else np.array([1.0, 0, 0])
            PL, SL, DL, AL = curve(p, Lf, o, r.uniform(0.2, 1.1), r.uniform(-0.7, 0.7), face0, 24, r.uniform(0, 0.4), r.uniform(0, 6), start_dir=start, prof=1.3)   # arching and curling (photo)
            var = r.choice([0, 1, 1, 2, 3]); u0 = (512 + var * 128) / S; u1 = (512 + (var + 1) * 128) / S
            amp = r.uniform(0.002, 0.004); fq = r.uniform(5, 8) * 2 * math.pi / Lf
            strip(m, PL, SL, AL, W, u0, u1, lambda s_, L=Lf: (1 - s_ / L) * 511 / S, keel=0.20,
                  wave=lambda s_, amp=amp, fq=fq, L=Lf: amp * math.sin(s_ * fq) * math.sin(min(1, s_ / L) * math.pi))
            y += r.uniform(0.03, 0.06) * (0.6 + 0.4 * min(1, top * 3)); i += 1        # leaves crowd toward the top
            tips.append((p, d, o))
        return tips
    for s in range(stems):
        a = r.uniform(0, 2 * math.pi); rr = radius * math.sqrt(r.random()); base = np.array([math.cos(a) * rr, -0.03, math.sin(a) * rr])
        H = r.uniform(0.5, 1.4); la = flow + r.gauss(0, 0.5); lean = np.array([math.cos(la), 0, math.sin(la)])
        nodes = stem(base, H, lean, r.uniform(0.2, 0.7), None, s)
        for _ in range(r.choice([0, 1, 1, 2])):                                       # 0-2 branches from the upper half (denser crown)
            p, d, o = nodes[r.randint(len(nodes) // 2, len(nodes) - 1)] if len(nodes) > 2 else nodes[-1]
            start = K.norm(d * math.cos(0.5) + o * math.sin(0.5))
            stem(p, r.uniform(0.2, 0.45), o, r.uniform(0.1, 0.5), start, s + 50)
    return m


TEXNAME = "LakePlants"                                           # atlas name (make_cordgrass.py reuses this module with its own)
def write_meshbin(m, path, prefix):
    n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    use = [b for b in range(NB) if m.tri[b]]
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    out.append(struct.pack("<i", len(use)))
    tx = {"ColorMetalTexture": TEXDIR + "\\%s_cm.dds" % TEXNAME, "NormalGlossTexture": TEXDIR + "\\%s_ng.dds" % TEXNAME, "AlphamaskTexture": TEXDIR + "\\%s_alphamask.dds" % TEXNAME}
    for b in use:
        props = dict(tx)
        if BANDS[b][0] > 0: props["user:WindScale"] = repr(BANDS[b][0]); props["user:WindFrequency"] = repr(BANDS[b][1])
        out += [s("%s_B%d" % (prefix, b)), s("ALPHA_MASKED"), struct.pack("<i", len(props))] + [s(k) + s(vv) for k, vv in props.items()]
        out += [s(""), s(""), struct.pack("<i", len(m.tri[b])), np.array(m.tri[b], "<i4").tobytes()]
    open(path, "wb").write(b"".join(out))
    return {"verts": n, "tris": sum(len(m.tri[b]) for b in use) // 3, "parts": len(use)}

if __name__ == "__main__":
    info = {}
    models = (("HS_TapeGrassBed", lambda: tape_bed(1.2, 70, 31)), ("HS_TapeGrassPatch", lambda: tape_bed(0.7, 30, 32)),
              ("HS_WaterweedMat", lambda: elodea_mat(0.8, 200, 33)), ("HS_Pondweed", lambda: pondweed_stand(0.6, 14, 34)))
    for name, mk in models:
        info[name] = write_meshbin(mk(), os.path.join(OUT, name + ".bin"), name); print(name, info[name])
    if os.environ.get("GEOM_ONLY"): sys.exit(0)
    cm, ng, am = build_atlas()
    for nm, img, k in (("cm", cm, "cm"), ("ng", ng, "ng"), ("alphamask", am, "bc4")):
        Image.fromarray((np.clip(img[..., :3], 0, 1) * 255).astype(np.uint8), "RGB").resize((1024, 1024)).save(os.path.join(OUT, "LakePlants_%s_preview.png" % nm))
        K.write_dds(os.path.join(OUT, "LakePlants_%s.dds" % nm), img, k)
    info["alpha_coverage"] = float((am[..., 0] > 0.5).mean())
    json.dump(info, open(os.path.join(OUT, "lake_info.json"), "w"), indent=1); print("done")
