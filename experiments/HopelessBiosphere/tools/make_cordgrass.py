# make_cordgrass.py - HopelessBiosphere salt-marsh cordgrass (Spartina alterniflora / Sporobolus alterniflorus): atlas + 2 models.
# Photos looked at first (Wikimedia Commons, browser, 2026-10-31): "Salt marsh.jpg" (short-form meadow: dense upright green grass
# with grey-purple seed heads and brown dead leaves), "Spartina alterniflora.jpg" (tall form at the water: dense upright culms, blue-
# green leaves arching over at the top, yellow-orange-brown culm bases), "Sporobolus alterniflorus Bic 01.jpg" (culm close-up: pale
# green, fine parallel ribs), "Salt-marsh Freiston", "Spartina anglica.jpg".
# Published values:
#  - plant 20-250 cm; leaf blades up to 60 cm long, 3-25 mm wide; stem thickness at base 0.3-20 mm; inflorescence 100-400 mm
#    (Native Plant Trust Go Botany, Spartina alterniflora).
#  - short form to 2 ft (0.6 m), tall form to 7 ft (2.1 m); leaves 12-20 in (30-50 cm) long, 1/2 in (13 mm) wide, flat, tapering to a
#    point; round hollow stems; grows between the low- and high-tide marks; the tall form on low ground flooded every day, the short
#    form on slightly higher ground (Chesapeake Bay Program field guide, Smooth Cordgrass).
# Game sizes: short form culms 0.15-0.35 m with leaves 15-35 cm (plants 0.3-0.6 m); tall form culms 0.5-1.1 m with leaves 30-55 cm
# (plants 1.0-1.6 m, under the published 2.1 m).
# usage: python3 make_cordgrass.py <out dir> <texture folder in game paths>
import sys, os, math, random, json, importlib.util
import numpy as np
from PIL import Image
OUT = sys.argv[1]; TEXDIR_ = sys.argv[2]; os.makedirs(OUT, exist_ok=True)
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
spec = importlib.util.spec_from_file_location("lp", os.path.join(HERE, "make_lakeplants.py")); lp = importlib.util.module_from_spec(spec)
sys.argv = [sys.argv[0], OUT, TEXDIR_]; spec.loader.exec_module(lp)          # geometry helpers: curve, strip, bands, write_meshbin
K = lp.K; lp.TEXNAME = "Cordgrass"; S = 2048
LEAF_V = 0.6; CULM_V = 1.6; SPIKE_V = 0.4
rng = np.random.default_rng(91)
col = np.zeros((S, S, 3), np.float32); al = np.zeros((S, S), np.float32); hh = np.zeros((S, S), np.float32); gl = np.full((S, S), 0.30, np.float32)
LEAF_COL = [(0.36, 0.50, 0.20), (0.30, 0.45, 0.30), (0.48, 0.52, 0.22), (0.36, 0.48, 0.22), (0.66, 0.56, 0.36), (0.42, 0.32, 0.20), (0.40, 0.45, 0.32), (0.40, 0.40, 0.28)]

def leaf(k):
    """Grass blade, tip at v=0: full width below, tapering to a fine point over the top 24 cm; fine parallel ribs."""
    cw = 128; ys, xs = np.mgrid[0:S, 0:cw].astype(np.float32); v = ys / (S - 1) * LEAF_V; u = (xs + 0.5) / cw; d = np.abs(u - 0.5) * 2
    w = np.clip(v / 0.24, 0, 1) ** 0.8 * 0.92
    a = np.clip((w - d) * 40, 0, 1)
    base = np.array(LEAF_COL[k]); c = base * (0.92 + 0.10 * K._noise((S, cw), 40, rng, 3))[..., None]
    ribs = 0.5 + 0.5 * np.cos(u * math.pi * 2 * 9)
    c = c * (0.93 + 0.10 * ribs)[..., None] * (1.03 - 0.10 * d ** 2)[..., None]
    if k == 3:                                                                # dry brown tip (photos)
        b = np.clip((0.12 - v) / 0.08, 0, 1)[..., None]; c = c * (1 - b) + np.array([0.55, 0.42, 0.25]) * b
    if k in (4, 5): c = c * (0.85 + 0.3 * K._noise((S, cw), 12, rng, 2))[..., None]
    return c, a, (1 - d ** 2) * 0.3 + 0.08 * ribs

def culm():
    cw = 64; ys, xs = np.mgrid[0:S, 0:cw].astype(np.float32); v = ys / (S - 1); u = (xs + 0.5) / cw; d = np.abs(u - 0.5) * 2
    a = np.clip((0.92 - d) * 20, 0, 1)
    low = np.clip((v - 0.75) / 0.25, 0, 1)[..., None]                       # yellow-orange-brown base (tall form photo)
    c = np.array([0.42, 0.52, 0.27]) * (1 - low) + np.array([0.66, 0.50, 0.28]) * low
    c = c * (0.85 + 0.15 * (1 - d ** 2))[..., None] * (0.95 + 0.1 * (0.5 + 0.5 * np.cos(u * math.pi * 2 * 5)))[..., None]
    return c, a, (1 - d ** 2) * 0.5

def spike():
    """Seed head: a narrow spike of overlapping spikelets, straw to grey-purple (Salt marsh.jpg), tip at v=0, 0.4 m."""
    cw, ch = 64, 1024; c = np.zeros((ch, cw, 3), np.float32); a = np.zeros((ch, cw), np.float32); h = np.zeros((ch, cw), np.float32)
    r = random.Random(4); y = 4.0
    while y < ch * 0.85:
        side = r.choice([-1, 1]); L = r.uniform(22, 34); W = r.uniform(5, 8)
        for t in np.linspace(0, 1, 40):
            for wq in np.linspace(-1, 1, 9):
                x = cw / 2 + side * (3 + t * 8) + wq * W / 2 * math.sin(t * math.pi) ** 0.6; yy = y + t * L
                xi, yi = int(x), int(yy)
                if 0 <= xi < cw and 0 <= yi < ch:
                    a[yi, xi] = 1; c[yi, xi] = np.array([0.55, 0.47, 0.42]) * (0.85 + 0.25 * r.random()) * (0.9 + 0.1 * t); h[yi, xi] = 0.5 * math.sin(t * math.pi)
        y += r.uniform(5, 9)
    a[:, cw // 2 - 1:cw // 2 + 2] = 1; c[:, cw // 2 - 1:cw // 2 + 2] = np.array([0.50, 0.46, 0.34])
    from PIL import ImageFilter
    a = np.asarray(Image.fromarray((a * 255).astype(np.uint8)).filter(ImageFilter.MaxFilter(3))).astype(np.float32) / 255
    return c, a, h

def atlas():
    for k in range(8):
        c, a, h = leaf(k); col[:, k * 128:(k + 1) * 128] = c; al[:, k * 128:(k + 1) * 128] = a; hh[:, k * 128:(k + 1) * 128] = h
    c, a, h = culm(); col[:, 1024:1088] = c; al[:, 1024:1088] = a; hh[:, 1024:1088] = h
    c, a, h = spike(); col[0:1024, 1100:1164] = c; al[0:1024, 1100:1164] = a; hh[0:1024, 1100:1164] = h
    gx = np.gradient(hh, axis=1) * 3; gy = np.gradient(hh, axis=0) * 3
    n = np.dstack([-gx, gy, np.ones_like(hh)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    return np.dstack([col, np.zeros_like(al)]), np.dstack([n * 0.5 + 0.5, gl]), np.dstack([al, al, al, np.ones_like(al)])

UP = lp.UP
def stand(radius, culms, seed, tall):
    r = random.Random(seed); m = lp.new_mesh(); wind = r.uniform(0, 2 * math.pi)
    for c_ in range(culms):
        a = r.uniform(0, 2 * math.pi); rr = radius * math.sqrt(r.random()); base = np.array([math.cos(a) * rr, -0.02, math.sin(a) * rr])
        edge = 1 - 0.4 * (rr / radius) ** 2
        Hc = (r.uniform(0.5, 1.1) if tall else r.uniform(0.15, 0.35)) * edge
        la = wind + r.gauss(0, 0.6); lean = np.array([math.cos(la), 0, math.sin(la)]); az = r.uniform(0, math.pi)
        thick = r.uniform(0.006, 0.010) if tall else r.uniform(0.003, 0.005)
        keep = None
        for cross in (0, math.pi / 2):                                        # culm: two crossed strips
            face0 = np.array([math.cos(az + cross), 0, math.sin(az + cross)])
            P, Sd, Dd, arc = lp.curve(base, Hc, lean, r.uniform(0.02, 0.15), 0, face0, 30, 0.05, r.uniform(0, 6))
            lp.strip(m, P, Sd, arc, thick, 1026 / S, 1086 / S, lambda s_, H=Hc: (S - 1 - (s_ / CULM_V) * (S - 1) * 1.0) / S)
            keep = (P, Dd)
        P, Dd = keep; nl = r.randint(5, 8); phy = r.uniform(0, 6.28)
        for i in range(nl):                                                   # alternate leaves (2 ranks), the top one continues the culm
            f = 0.08 + 0.92 * (i / (nl - 1)) ** 0.9; k = min(len(P) - 1, int(f * (len(P) - 1))); p = P[k]; d = Dd[k]
            out_az = phy + i * math.pi + r.gauss(0, 0.3); o = np.array([math.cos(out_az), 0, math.sin(out_az)]); o = o - d * np.dot(o, d); o /= np.linalg.norm(o)
            top = i == nl - 1
            Lf = (r.uniform(0.30, 0.55) if tall else r.uniform(0.15, 0.35)) * (0.75 if i == 0 else 1.0)
            W = r.uniform(0.008, 0.013) if tall else r.uniform(0.005, 0.009)    # 1/2 in (13 mm) on the tall form (Chesapeake Bay Program)
            spread = math.radians(r.uniform(5, 15) if top else r.uniform(15, 35))
            start = lp.K.norm(d * math.cos(spread) + o * math.sin(spread))
            arch = r.uniform(0.3, 1.0) if top else r.uniform(0.6, 1.7)          # blades arch over at the top (tall form photo)
            face0 = np.cross(start, o); face0 = face0 / np.linalg.norm(face0) if np.linalg.norm(face0) > 1e-6 else np.array([1.0, 0, 0])
            PL, SL, DL, AL = lp.curve(p, Lf, o, arch, r.uniform(-0.8, 0.8), face0, 30, r.uniform(0, 0.2), r.uniform(0, 6), start_dir=start, prof=1.6)
            var = r.choice([0, 0, 1, 1, 2, 3, 6, 7] if i > 1 else [3, 4, 5, 6])    # lower leaves dry and brown first (photos)
            lp.strip(m, PL, SL, AL, W, var * 128 / S, (var + 1) * 128 / S, lambda s_, L=Lf: (L - s_) / LEAF_V)
        if tall and r.random() < 0.35:                                          # seed spike at the top (100-400 mm; here 15-30 cm)
            Ls = r.uniform(0.15, 0.30); p = P[-1]; d = Dd[-1]
            for cross in (0, math.pi / 2):
                face0 = np.array([math.cos(az + cross), 0, math.sin(az + cross)])
                PS, SS, DS, AS = lp.curve(p, Ls, lean, r.uniform(0.0, 0.3), 0, face0, 10, start_dir=d)
                lp.strip(m, PS, SS, AS, 0.02, 1100 / S, 1164 / S, lambda s_, L=Ls: (L - s_) / SPIKE_V * 1024 / S)
    for _ in range(culms // 4):                                               # dead blades lying on the mud (photos)
        a = r.uniform(0, 2 * math.pi); rr = radius * 1.1 * math.sqrt(r.random()); base = np.array([math.cos(a) * rr, 0.004, math.sin(a) * rr])
        da = r.uniform(0, 6.28); lean = np.array([math.cos(da), 0, math.sin(da)]); L = r.uniform(0.1, 0.4)
        P, Sd, Dd, arc = lp.curve(base, L, lean, 0, r.uniform(-0.3, 0.3), np.array([-lean[2], 0, lean[0]]), 12, flat=True)
        lp.strip(m, P, Sd, arc, r.uniform(0.005, 0.01), 4 * 128 / S if r.random() < 0.6 else 5 * 128 / S, (5 if r.random() < 0.6 else 6) * 128 / S, lambda s_, L=L: (L - s_) / LEAF_V)
    return m

if __name__ == "__main__":
    info = {}
    for name, mk in (("HS_CordgrassShort", lambda: stand(1.0, 150, 41, False)), ("HS_CordgrassTall", lambda: stand(0.8, 70, 42, True))):
        info[name] = lp.write_meshbin(mk(), os.path.join(OUT, name + ".bin"), name); print(name, info[name])
    if os.environ.get("GEOM_ONLY"): sys.exit(0)
    cm, ng, am = atlas()
    for nm, img, k in (("cm", cm, "cm"), ("ng", ng, "ng"), ("alphamask", am, "bc4")):
        Image.fromarray((np.clip(img[..., :3], 0, 1) * 255).astype(np.uint8), "RGB").resize((1024, 1024)).save(os.path.join(OUT, "Cordgrass_%s_preview.png" % nm))
        K.write_dds(os.path.join(OUT, "Cordgrass_%s.dds" % nm), img, k)
    json.dump(info, open(os.path.join(OUT, "cordgrass_info.json"), "w"), indent=1); print("done")
