# make_benthos6.py - HopelessBiosphere West Hawaii stony corals (v0.29.0) for the reef food web (Kaloko-Honokohau, Kona), as clump models of 1,
# 2, 4, 8 colonies (HS_Benthos_<model>_<n>.bin + _LOD1), atlas Benthos6. (saved tool, 2026-11-02)
# Counts and sizes: NOAA PIFSC NCRMP adult coral colonies (>= 5 cm), West Hawaii 2013-2024, 53 site visits, 564.45 m2 surveyed (NCEI
# accession 0298217; subset in research/coral_westhawaii_ncrmp.json). Each colony in a model takes a length DRAWN FROM THE MEASURED
# LENGTHS of its species and size class (the colonies the divers measured), so the models carry the measured size spread.
# Size classes 5-20, 20-60 and >= 60 cm are separate kinds (densities per class from the same data): big colonies are rarer and seen further.
# Photos looked at first (Wikimedia Commons, browser, 2026-11-02); colours are k-means clusters (4, 160 px crops) (GAME CHOICE: a photo pixel
# as albedo):
#  Porites lobata    "Porites lobata, Hawai.jpg", "Porites lobata.jpg", "Auliflower coral (Pocillopora meandrina), lobe coral (Porites
#                    lobata), and finger coral (Porites compressa) (5762963067).jpg": smooth lumpy mounds of rounded lobes, khaki green-tan,
#                    a fine pore texture. NCRMP: 2056 of 2757 colonies 'mounding', 542 'encrusting (mounding)'. Colours (92,103,65) (154,164,119).
#                    Height/length 0.5 (mounding), 0.25 (encrusting): GAME CHOICE from the photos (no height in NCRMP).
#  Porites compressa "Porites compresa, Hawai.jpg", "Porites compressa, Kalaupapa.jpg": thickets of upright fingers with blunt round tips,
#                    yellow-khaki. NCRMP: 734 of 882 'branching'. Colours (133,141,88) (205,200,132). Finger 2 cm thick, 3.5 cm apart,
#                    thicket height 0.45 length (max 0.5 m): GAME CHOICE from the photos.
#  Montipora capitata "Montipora capitata 404827705.jpg", "...90134167.jpg" (with a colour card): low crusts and bumpy mounds, brown with a
#                    paler rim. NCRMP: 368 of 457 'encrusting (mounding)', 86 'encrusting (flat)'. Colours (102,75,42) (140,103,58).
#  Pocillopora meandrina "Pocillopora meandrina, Hawai.jpg", "...NPS.jpg", "...Kaneohe.jpg": round bush of branches from one point, ends
#                    flattened and curved, bumpy (verrucae), pink-brown to tan. Height/length 0.55: Marrack et al. 2014 Table 10 (Kaloko:
#                    length 23.8-25.9 cm, height 12.4-15.7 cm). Branches 2-5 cm thick, 1-2.5 cm apart (Smith 2019 NMFS status review).
#                    Colours (123,90,88) (191,160,165) (Hawaii, water cast) / (132,103,51) (197,153,73) (Kaneohe, beside a colour card:
#                    used); paler ends (214,184,120) GAME CHOICE.
# usage: python3 make_benthos6.py <out dir> <texture folder in game paths, e.g. Textures\Benthos>
import sys, os, math, struct, json
import numpy as np
from PIL import Image
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_benthos as B
import make_benthos2 as B2
K = B.K; C = B.C; norm = B.norm; S, CELL = B.S, B.CELL; OUT, TEXDIR = B.OUT, B.TEXDIR
HERE = os.path.dirname(os.path.abspath(__file__))
DATA = json.load(open(os.path.join(HERE, "..", "research", "coral_westhawaii_ncrmp.json")))["colonies"]
SPECIES = {   # atlas cells 2k (body), 2k+1 (detail); colours from the photos
  "poritesl":   dict(taxa=["Porites lobata"], col=[C(92,103,65), C(154,164,119)], det=C(170,176,130)),
  "poritesc":   dict(taxa=["Porites compressa"], col=[C(133,141,88), C(205,200,132)], det=C(214,208,150)),
  "montipora":  dict(taxa=["Montipora capitata"], col=[C(102,75,42), C(140,103,58)], det=C(176,140,92)),
  "pocillopora": dict(taxa=["Pocillopora meandrina", "Pocillopora meandrina/verrucosa complex"], col=[C(132,103,51), C(197,153,73)], det=C(214,184,120)),
}
SP_ORDER = list(SPECIES)
CLASSES = {"s": (5, 20), "m": (20, 60), "l": (60, 1e9)}
KINDS = {}    # model name -> (species, lo, hi)
for sp, cl in (("poritesl", "sml"), ("poritesc", "sml"), ("montipora", "a"), ("pocillopora", "sm")):
    for c in cl:
        lo, hi = (5, 1e9) if c == "a" else CLASSES[c]; KINDS["stony_%s%s" % (sp, "" if c == "a" else "_" + c)] = (sp, lo, hi)
def lengths(name):
    sp, lo, hi = KINDS[name]; return np.minimum(1.6, np.array([r[0] for t in SPECIES[sp]["taxa"] for r in DATA[t] if lo <= r[0] < hi]) / 100.0)   # GAME CHOICE: one object at most 1.6 m (11 of 4,276 colonies are longer, 3 finger-coral thickets 8.5-17.8 m: shown as 1.6 m pieces)
def morphs(name):
    sp, lo, hi = KINDS[name]; return [r[1] for t in SPECIES[sp]["taxa"] for r in DATA[t] if lo <= r[0] < hi]

def textures(rng):
    col = np.zeros((S, S, 3), np.float32); hh = np.zeros((S, S), np.float32); gl = np.full((S, S), 0.25, np.float32)
    def box(i): r = B.cell(i); return slice(int(r[1] * S), int(r[3] * S)), slice(int(r[0] * S), int(r[2] * S))
    yy, xx = np.mgrid[0:CELL, 0:CELL]
    for k, sp in enumerate(SP_ORDER):
        p = SPECIES[sp]; ys, xs = box(2 * k); ys2, xs2 = box(2 * k + 1)
        n1 = K._noise((CELL, CELL), 12, rng, 3); t = np.clip(0.5 + 0.6 * n1, 0, 1)[..., None]; c = p["col"][0] * (1 - t) + p["col"][1] * t
        if sp in ("poritesl", "poritesc"):     # tiny corallite pores (~1.5 mm) all over: a fine dark dot net
            pores = (K._noise((CELL, CELL), 1.5, rng, 1) > 0.9).astype(np.float32)   # isotropic dots (a sine net streaked on the stretched UV)
        elif sp == "montipora":                 # papillae: small pale bumps
            pores = (K._noise((CELL, CELL), 2, rng, 1) > 0.6).astype(np.float32) * -1
        else:                                   # verrucae: round bumps ~3 mm
            pores = (((xx % 9) - 4) ** 2 + ((yy % 9 + (xx // 9 % 2) * 4) % 9 - 4) ** 2 < 9).astype(np.float32) * -1
        col[ys, xs] = c * (1 - 0.18 * np.clip(pores, 0, 1)[..., None]) + p["det"] * 0.25 * np.clip(-pores, 0, 1)[..., None]
        hh[ys, xs] = -0.5 * pores + 0.2 * n1; gl[ys, xs] = 0.2
        v = np.linspace(0, 1, CELL)[:, None] * np.ones((1, CELL))     # detail cell: rim / growing tips (v 0 -> 1 = paler, as in the photos)
        col[ys2, xs2] = c * (1 - v[..., None]) + p["det"] * v[..., None]; hh[ys2, xs2] = 0.2 * n1; gl[ys2, xs2] = 0.25
    # v0.34.0 cell 8: reef rock (the base the reef patches stand on, tools/make_coralpatch.py): mottled, colours = k-means (4) of our own coral
    # reef ground texture Mod/Textures/Voxels/CoralReef_ForAxisXZ_cm.dds: (122,116,100) (159,155,142) (187,183,166)
    ys, xs = box(8); n1 = K._noise((CELL, CELL), 8, rng, 3); n2 = K._noise((CELL, CELL), 2, rng, 2); t = np.clip(0.5 + 0.7 * n1, 0, 1)[..., None]
    rk = [C(122,116,100), C(159,155,142), C(187,183,166)]; c = rk[0] * (1 - t) + rk[1] * t; pits = np.clip((n2 - 0.6) * 3, 0, 1)
    col[ys, xs] = c * (1 - 0.3 * pits[..., None]) + rk[2] * 0.2 * (1 - pits[..., None]) * (n2 > 0)[..., None]; hh[ys, xs] = 0.5 * n1 - 0.4 * pits; gl[ys, xs] = 0.15
    gx = np.gradient(hh, axis=1) * 3; gy = np.gradient(hh, axis=0) * 3
    nn = np.dstack([-gx, gy, np.ones_like(hh)]); nn /= np.linalg.norm(nn, axis=2, keepdims=True)
    return np.dstack([col, np.zeros((S, S), np.float32)]), np.dstack([nn * 0.5 + 0.5, gl])

def lumpy(m, c, yaw, Lm, H, rng, lod, k, lobes):
    """A mound of rounded lobes: a dome whose radius and height swell in bumps (Porites lobata, Montipora). Rim UV goes to the detail cell."""
    RB, RD = B.cell(2 * k), B.cell(2 * k + 1); W = B2.W_(c, yaw); R = Lm / 2
    nu, nv = (36, 12) if lod == 0 else (12, 4); off = rng.uniform(0, 2 * math.pi, 8); ids = {}
    bump = lambda ph, th: 1 + math.sin(th) * (0.15 * math.sin(lobes * ph + off[0]) + 0.08 * math.sin((lobes + 3) * ph + off[1]) + 0.12 * math.sin(3 * th + off[2]) * math.cos(2 * ph + off[3]) + 0.05 * math.sin(7 * th + off[4]) * math.sin(9 * ph + off[5]))   # ph terms fade to 0 at the top (no spike)
    for j in range(nv + 1):
        th = math.pi / 2 * j / nv
        for i in range(nu + 1):
            ph = 2 * math.pi * i / nu; b = bump(ph, th); r = R * math.sin(th) * b * (0.85 + 0.15 * math.sin(th)); y = H * math.cos(th) * b
            x, z = math.cos(ph) * r, math.sin(ph) * r * 0.85
            nn = norm(np.array([math.cos(ph) * math.sin(th) / R, math.cos(th) / max(H, 1e-3), math.sin(ph) * math.sin(th) / (R * 0.85)]))
            uv = B.sub(RB, i / nu, j / nv) if j < nv else B.sub(RD, i / nu, 0.6)   # no wrap inside a triangle (wrapped UV smeared the texture)
            ids[(i, j)] = m.v(W(np.array([x, max(y, 0.0), z])), W(nn) - W(np.zeros(3)), np.array([1.0, 0, 0]), uv)
    for j in range(nv):
        for i in range(nu):
            a, b_, cc, e = ids[(i, j)], ids[(i + 1, j)], ids[(i + 1, j + 1)], ids[(i, j + 1)]; m.tri(a, cc, b_); m.tri(a, e, cc)

def fingers(m, c, yaw, Lm, rng, lod, k):
    """Finger coral thicket: upright fingers on a low base, blunt round tips paler (growing tips)."""
    RB, RD = B.cell(2 * k), B.cell(2 * k + 1); W = B2.W_(c, yaw); R = Lm / 2; H = min(0.5, 0.45 * Lm)
    lumpy(m, c, yaw, Lm, H * 0.25, rng, lod, k, 3)                              # the base the fingers stand on
    cap = 140 if lod == 0 else 40                                               # GAME CHOICE: at most 140 fingers a colony (triangle budget);
    sp = max(0.035 if lod == 0 else 0.06, R * math.sqrt(math.pi * 0.85 / cap))  # big thickets get wider-set fingers, made thicker to match
    n = max(3, int(math.pi * R * R * 0.85 / (sp * sp))); ga = math.pi * (3 - math.sqrt(5)); fr = 0.0125 * max(1.0, sp / 0.035) ** 0.5
    for f in range(n):
        rr = R * 0.92 * math.sqrt((f + 0.5) / n); ph = f * ga; x, z = math.cos(ph) * rr, math.sin(ph) * rr * 0.85
        h = H * (0.55 + 0.45 * math.sqrt(max(0, 1 - (rr / R) ** 2))) * rng.uniform(0.8, 1.1)
        y0 = H * 0.25 * math.sqrt(max(0, 1 - (rr / R) ** 2)) * 0.8; lean = np.array([x, 0, z]) / max(R, 1e-3) * 0.15 * h
        pts = [np.array([x, y0, z]) + lean * t * t + np.array([0, (h - y0) * t, 0]) for t in np.linspace(0, 1, 4 if lod == 0 else 3)]
        pts = [q + rng.normal(0, fr * 0.25, 3) * (t > 0) for t, q in enumerate(pts)]   # knobby, not straight (photos)
        fork = rng.random() < 0.4 and lod == 0                                    # GAME CHOICE from the photos: 4 in 10 fingers fork near the top
        rad = [fr * rng.uniform(0.85, 1.15)] * len(pts); rad[-1] *= 0.9
        ends = [pts]
        if fork:
            mid = pts[len(pts) // 2]; up = pts[-1] - mid
            for sgn in (-1, 1):
                sd = norm(np.cross(up, [0.3, 0.1, 0.9])) * sgn * fr * 1.6
                ends.append([mid, mid + up * 0.5 + sd * 0.7, mid + up * 0.95 + sd])
            ends[0] = pts[:len(pts) // 2 + 1]
        for e in ends:
            rr = [rad[0]] * len(e); rr[-1] = rad[-1] * (0.85 if len(ends) > 1 else 1)
            ring = B2.tube(m, [W(q) for q in e], rr, [1] * len(e), RD, 6 if lod == 0 else 4)
            if e is ends[0] and len(ends) > 1: continue                          # trunk of a fork: no cap
            d = norm(e[-1] - e[-2]); tip = m.v(W(e[-1] + d * rr[-1] * 0.9), W(d) - W(np.zeros(3)), np.array([1.0, 0, 0]), B.sub(RD, 0.5, 1.0))
            last = ring[-1]
            for q in range(len(last) - 1): m.tri(last[q], tip, last[q + 1])

def bush(m, c, yaw, Lm, rng, lod, k):
    """Cauliflower coral: a round head of short flattened branch ends packed over a dome, joined back through forks to one base (photos);
    height 0.55 length (Marrack 2014); branch ends 2-5 cm thick, 1-2.5 cm apart (Smith 2019) -> end centres about 4.5 cm apart."""
    RB, RD = B.cell(2 * k), B.cell(2 * k + 1); W = B2.W_(c, yaw); R = Lm / 2; H = 0.55 * Lm
    tr = max(0.008, min(0.02, Lm * 0.06))                                         # end radius (half the 2-5 cm thickness, smaller on small colonies)
    gap = (2 * tr + 0.010) * (1.0 if lod == 0 else 1.8); nt = max(6, int(2 * math.pi * R * R * 0.8 / (gap * gap))); ga = math.pi * (3 - math.sqrt(5))
    tips = []
    for i in range(nt):                                                           # ends spread evenly over the head (upper 85 % of a half-ellipsoid)
        y = 1 - (i + 0.5) / nt * 0.85; rr = math.sqrt(max(0, 1 - y * y)); ph = i * ga
        tips.append(np.array([math.cos(ph) * rr * R, y * H, math.sin(ph) * rr * R * 0.9]))
    tips = np.array(tips)
    def kmeans(P, kk):
        kk = max(1, min(kk, len(P))); Cc = P[rng.choice(len(P), kk, replace=False)].copy()
        for _ in range(8):
            lab = np.argmin(((P[:, None] - Cc[None]) ** 2).sum(-1), 1)
            for j in range(kk):
                if (lab == j).any(): Cc[j] = P[lab == j].mean(0)
        return lab, Cc
    lab1, C1 = kmeans(tips, max(3, nt // 12)); base = np.array([0, 0.0, 0])
    def seg(p0, p1, r0, r1, cellr, cap=False):
        n = 3; pts = [W(p0 + (p1 - p0) * t) for t in np.linspace(0, 1, n)]
        ring = B2.tube(m, pts, [r0 + (r1 - r0) * t for t in np.linspace(0, 1, n)], [1] * n, cellr, 5 if lod == 0 else 4)
        if cap:
            d = norm(p1 - p0); ci = m.v(W(p1 + d * r1 * 0.35), W(d) - W(np.zeros(3)), np.array([1.0, 0, 0]), B.sub(RD, 0.5, 1.0))
            for q in range(len(ring[-1]) - 1): m.tri(ring[-1][q], ci, ring[-1][q + 1])
    for j in range(len(C1)):
        T = tips[lab1 == j] + rng.normal(0, gap * 0.15, (int((lab1 == j).sum()), 3)) * np.array([1, 0.6, 1])   # uneven head (photos)
        if len(T) == 0: continue
        n1 = C1[j] * 0.45; n1[1] = C1[j][1] * 0.35                                # first fork low in the head
        seg(base, n1, tr * 1.6, tr * 1.3, RB)
        lab2, C2 = kmeans(T, max(1, len(T) // 4))
        for q in range(len(C2)):
            T2 = T[lab2 == q]
            if len(T2) == 0: continue
            n2 = n1 + (C2[q] - n1) * 0.72; seg(n1, n2, tr * 1.3, tr * 1.1, RB)
            for t in T2:                                                              # ends turn upward before the tip (upright branches, photos)
                e0 = t - np.array([0, max(tr * 4, 0.25 * (t[1] - n2[1]) + tr * 2), 0]); seg(n2, e0, tr * 1.1, tr, RB); seg(e0, t, tr, tr, RD, cap=True)

def clump(name, n, seed, lod):
    rng = np.random.default_rng(seed); m = B.M(); sp = KINDS[name][0]; k = SP_ORDER.index(sp); Ls = lengths(name); Ms = morphs(name)
    placed = []
    for a in range(n):
        i = int(rng.integers(0, len(Ls))); Lm = float(Ls[i]); mo = Ms[i]                     # a measured colony: its length and form
        for _ in range(80):
            spread = 0.45 * math.sqrt(n) + Lm * 0.3
            q = np.zeros(3) if a == 0 else np.array([rng.uniform(-spread, spread), 0, rng.uniform(-spread, spread)])
            if all(np.linalg.norm(q - p_) > (Lm + l_) * 0.5 for p_, l_ in placed): break
        placed.append((q, Lm)); yaw = rng.uniform(0, 2 * math.pi)
        if sp == "poritesc" and mo in ("BR", "CO", "KN"): fingers(m, q, yaw, Lm, rng, lod, k)
        elif sp == "pocillopora": bush(m, q, yaw, Lm, rng, lod, k)
        else:
            H = Lm * (0.5 if mo in ("MD", "KN", "CO") else 0.25 if mo == "EM" else 0.1)            # mounding / encrusting-mounding / flat (GAME CHOICE)
            lumpy(m, q, yaw, Lm, H, rng, lod, k, 4 if Lm < 0.3 else 6)
    return m

def write_meshbin(m, path, prefix):
    B.orient(m); n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    props = {"ColorMetalTexture": TEXDIR + "\\Benthos6_cm.dds", "NormalGlossTexture": TEXDIR + "\\Benthos6_ng.dds"}
    out.append(struct.pack("<i", 1)); out += [s(prefix + "_M"), s("MESH"), struct.pack("<i", len(props))] + [s(k) + s(v) for k, v in props.items()]
    out += [s(""), s(""), struct.pack("<i", len(m.I)), np.array(m.I, "<i4").tobytes()]
    open(path, "wb").write(b"".join(out)); return {"verts": n, "tris": len(m.I) // 3}

if __name__ == "__main__":
    cm, ng = textures(np.random.default_rng(23))
    for nm, img in (("cm", cm), ("ng", ng)):
        Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "Benthos6_%s_preview.png" % nm))
        K.write_dds(os.path.join(OUT, "Benthos6_%s.dds" % nm), img, nm)
    info = {}; only = os.environ.get("ONLY")
    for kk, name in enumerate(KINDS):
        if only and only not in name: continue
        for n in (1, 2, 4, 8):
            for lod in (0, 1):
                nm = "HS_Benthos_%s_%d%s" % (name, n, "" if lod == 0 else "_LOD1")
                info[nm] = write_meshbin(clump(name, n, 1700 + 100 * kk + n, lod), os.path.join(OUT, nm + ".bin"), nm)
        Ls = lengths(name); print(name, "colonies measured", len(Ls), "median %.2f m" % np.median(Ls), {n: info["HS_Benthos_%s_%d" % (name, n)]["tris"] for n in (1, 2, 4, 8)})
    json.dump(info, open(os.path.join(OUT, "benthos6_info.json"), "w"), indent=1)
