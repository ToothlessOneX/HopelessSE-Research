# make_grasstuft.py - HopelessBiosphere land grass: red oat grass (Themeda triandra) tussocks, the plant most Serengeti herbivores eat
# (19 of 23; research/tree_roster.md). Textures + geometry (mesh.bin for MwmTool build), the same ribbon-leaf method as make_seagrass.py v2
# (every leaf a curved ribbon cut at 5 cm wind bands; no flat multi-blade cards: owner 2026-10-31 "that looks horrible").
# Photos looked at first (Wikimedia Commons, in the browser, 2026-11-02): "Themeda triandra plant12 (9600890721)", "plant4 (9604120814)",
# "Red Grass (Themeda triandra) (6021596923)", "(13912868212)", "Kangaroo Grass ... Wyndham Vale (4530201149)", "Themeda triandra,
# blompakkies midsomer, Skeerpoort, a", "Three zebras in Masai Mara National Park, Kenya", "head10 (9604102074)". What they show:
#  - dense tussocks: many fine leaves from a narrow crown, upright then arching out like a fountain; the cured tussock is a tan mop
#  - flowering culms stand above the leaves, thin and straight, ending in loose drooping clusters of rusty-red spikelets with dark
#    bent awns; green-season stands are green with red-brown heads; dry-season stands are straw to tan with red-brown heads
# Published values (Edgar & Connor 2000, Flora of New Zealand vol. V, via nzflora.info): culm 25-90 cm; leaf blade 15-35 cm x c. 2 mm;
# leaf sheath light greenish brown to reddish; stiff, reddish glaucous tufts; panicle 15-35 cm; spikelets 3.5-15 mm; awn 3.5-5.5 cm,
# geniculate, column brown.
# GAME CHOICE: leaf width 3 mm (2 mm ribbons alias to nothing at 20 m); 90 leaves and 10 culms a tussock (photos: dense crowns).
# Two models: HS_RedOatGrass (growing season) and HS_RedOatGrassDry (cured). Sway as make_seagrass.py (per-material WindScale bands).
# usage: python3 make_grasstuft.py <out dir> <texture folder in game paths, e.g. Textures\Land>
import sys, os, math, struct, random, json
import numpy as np
from PIL import Image
OUT = sys.argv[1]; TEXDIR = sys.argv[2]; os.makedirs(OUT, exist_ok=True)
sys.argv = [sys.argv[0], os.path.join(OUT, "_unused"), TEXDIR]
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K
TW, TH = 640, 2048; CW = 128                                   # 5 columns: leaf green, leaf glaucous-red, leaf cured, leaf dead, culm+heads
LEAF_V = 0.40                                                  # v range 0..1 = 40 cm of leaf (the longest leaf, 35 cm, fits)

def leaf_col(kind, v, d, rng):
    """kind 0 green, 1 glaucous reddish green, 2 cured straw, 3 dead grey-brown. v 0 tip .. 1 base (in LEAF_V units)."""
    base = [np.array([0.30, 0.42, 0.14]), np.array([0.36, 0.40, 0.22]), np.array([0.62, 0.50, 0.28]), np.array([0.42, 0.36, 0.28])][kind]
    tipc = [np.array([0.42, 0.40, 0.18]), np.array([0.50, 0.30, 0.20]), np.array([0.70, 0.56, 0.34]), np.array([0.46, 0.40, 0.32])][kind]
    up = 1 - v
    t = np.clip((up - 0.6) / 0.4, 0, 1)[..., None]                             # the outer 40 % turns to the tip colour (photos: reddish tips)
    col = base * (1 - t) + tipc * t
    col = col * (0.93 - 0.10 * np.exp(-(d / 0.15) ** 2))[..., None]             # midrib
    return col

def textures():
    rng = np.random.default_rng(7)
    col = np.zeros((TH, TW, 3), np.float32); al = np.zeros((TH, TW), np.float32); hh = np.zeros((TH, TW), np.float32)
    ys, xs = np.mgrid[0:TH, 0:CW].astype(np.float32); v = ys / (TH - 1); u = (xs + 0.5) / CW; d = np.abs(u - 0.5) * 2
    tip = 0.06                                                                # pointed tip: the leaf narrows over its top 6 % (2.4 cm)
    half = np.where(v < tip, (v / tip) ** 0.8, 1.0)
    a = np.clip((half - d) * 20, 0, 1)
    for k in range(4):
        c = leaf_col(k, v, d, rng) * (0.92 + 0.12 * K._noise((TH, CW), 25, rng, 3))[..., None]
        veins = 0.5 + 0.5 * np.cos(u * math.pi * 2 * 3)
        c = c * (0.94 + 0.08 * veins)[..., None]
        col[:, k * CW:(k + 1) * CW] = c; al[:, k * CW:(k + 1) * CW] = a; hh[:, k * CW:(k + 1) * CW] = (1 - d ** 2) * 0.4
    # column 4: top 512 px = one drooping raceme cluster (spikelets + bent awns) on transparent; below = culm strip (straw, nodes)
    c4 = np.zeros((TH, CW, 3), np.float32); a4 = np.zeros((TH, CW), np.float32)
    img = Image.new("RGBA", (CW * 4, 512 * 4), (0, 0, 0, 0)); from PIL import ImageDraw; dr = ImageDraw.Draw(img); r = random.Random(3)
    W4, H4 = CW * 4, 512 * 4
    for s in range(7):                                                        # 7 spikelets hang from a short stalk (photos: loose clusters)
        x0 = W4 * (0.5 + r.uniform(-0.12, 0.12)); y0 = H4 * (0.08 + 0.1 * s)
        sx = x0 + r.uniform(-0.18, 0.18) * W4; sy = y0 + H4 * r.uniform(0.10, 0.16)
        dr.line([(x0, y0), (sx, sy)], fill=(120, 70, 40, 255), width=6)
        dr.ellipse([sx - 34, sy - 80, sx + 34, sy + 80], fill=(int(150 + r.uniform(-20, 20)), 70, 40, 255))   # rusty-red spikelet (bold: reads at 5 m)
        ax = sx + r.uniform(-1, 1) * W4 * 0.25; ay = sy + H4 * 0.18; bx = ax + r.uniform(-1, 1) * W4 * 0.15; by = ay + H4 * 0.12
        dr.line([(sx, sy + 40), (ax, ay), (bx, by)], fill=(55, 38, 26, 255), width=5)   # dark geniculate awn
    dr.line([(W4 * 0.5, 0), (W4 * 0.5, H4 * 0.75)], fill=(140, 110, 70, 255), width=8)
    img = img.resize((CW, 512), Image.LANCZOS); ar = np.asarray(img).astype(np.float32) / 255
    c4[:512] = ar[..., :3]; a4[:512] = (ar[..., 3] > 0.35).astype(np.float32)
    cu = (np.abs(u[512:] - 0.5) * 2 < 0.8).astype(np.float32)                  # culm strip
    nodes = (np.abs(((ys[512:] / (TH - 512)) * 6) % 1 - 0.5) > 0.47).astype(np.float32)[..., None]
    c4[512:] = np.array([0.66, 0.55, 0.36]) * (1 - 0.35 * nodes); a4[512:] = cu
    col[:, 4 * CW:] = c4; al[:, 4 * CW:] = a4; hh[:, 4 * CW:] = a4 * 0.2
    gx = np.gradient(hh, axis=1) * 3; gy = np.gradient(hh, axis=0) * 3
    n = np.dstack([-gx, gy, np.ones_like(hh)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    cm = np.dstack([col, np.zeros_like(al)])
    ng = np.dstack([n[..., 0] * 0.5 + 0.5, n[..., 1] * 0.5 + 0.5, n[..., 2] * 0.5 + 0.5, np.full_like(al, 0.25)])   # dry, matte leaves
    am = np.dstack([al, al, al, np.ones_like(al)])
    return cm, ng, am, al

NB = 20; BAND_H = 0.05; STEP = 0.0015
BANDS = [(STEP * k, 1.1 if k else 0.0) for k in range(NB)]
def band_of(y): return max(0, min(NB - 1, int(y / BAND_H)))
MAXSEG = 0.09; OVER = 0.008
def rot(axis, ang, vec):
    axis = axis / np.linalg.norm(axis); c, s = math.cos(ang), math.sin(ang)
    return vec * c + np.cross(axis, vec) * s + axis * np.dot(axis, vec) * (1 - c)
def ribbon(m, base, L, w, lean_dir, arch, twist, face0, col, UP, v_len, v_top=0.0):
    """A curved ribbon from base, length L (m), width w; texture column col; v from v_top (tip) over v_len metres per unit."""
    u0, u1 = col * CW / TW, (col + 1) * CW / TW; n_s = 48; ds = L / n_s
    bend_axis = np.cross(UP, lean_dir) if np.linalg.norm(np.cross(UP, lean_dir)) > 1e-6 else np.array([1.0, 0, 0])
    P = [base.copy()]; S = []; arc = [0.0]
    for k in range(n_s + 1):
        t = k / n_s; d = rot(bend_axis, arch * t ** 1.6, UP)
        side = rot(d, twist * t, face0 - d * np.dot(face0, d)); side /= np.linalg.norm(side); S.append(side)
        if k < n_s: P.append(P[-1] + d * ds); arc.append(arc[-1] + ds)
    cuts = [0]
    for k in range(1, n_s + 1):
        if band_of(P[k][1]) != band_of(P[cuts[-1]][1]) or arc[k] - arc[cuts[-1]] >= MAXSEG or k == n_s: cuts.append(k)
    for i in range(len(cuts) - 1):
        a_, b_ = cuts[i], cuts[i + 1]; p0, p1 = P[a_], P[b_]
        p1e = p1 + (p1 - P[b_ - 1]) / ds * OVER if b_ < n_s else p1
        s0, s1 = S[a_] * w / 2, S[b_] * w / 2
        fn = np.cross(p1 - p0, S[a_]); nl = np.linalg.norm(fn); fn = fn / nl if nl > 1e-9 else UP
        if fn[1] < 0: fn = -fn
        n = K.norm(fn * 0.5 + UP * 0.5)                                       # ground cover: normals lean UP (foliage pipeline rule)
        v0 = v_top + (L - arc[a_]) / v_len; v1 = v_top + max(0.0, L - arc[b_] - (OVER if b_ < n_s else 0.0)) / v_len
        band = band_of(min(p0[1], p1[1]) + 1e-4)
        m.quad(p0 - s0, p0 + s0, p1e + s1, p1e - s1, list(n), list(S[a_]), (u0, v0), (u1, v0), (u1, v1), (u0, v1), band)
    return P[-1]
def card(m, centre, size_w, size_h, face, UP):
    """The drooping head cluster: a small vertical card (texture column 4, top 512 px), hanging below 'centre'."""
    u0, u1 = 4 * CW / TW, 1.0; v0, v1 = 0.0, 512 / TH
    side = np.array([math.cos(face), 0, math.sin(face)]) * size_w / 2; dn = -UP * size_h
    p0 = centre - side; p1 = centre + side; p2 = centre + side + dn; p3 = centre - side + dn
    nrm = K.norm(np.cross(side, dn) * 0 + np.array([-math.sin(face), 0.3, math.cos(face)]))
    m.quad(p0, p1, p2, p3, list(nrm), list(K.norm(side)), (u0, v0), (u1, v0), (u1, v1), (u0, v1), band_of(centre[1] - size_h))
def tussock(seed, dry, leaves=150, culms=9):
    r = random.Random(seed); m = K.Mesh(); m.tri = {b: [] for b in range(NB)}; UP = np.array([0, 1.0, 0])
    for l in range(leaves):
        a = r.uniform(0, 2 * math.pi); rr = 0.05 * math.sqrt(r.random())         # crown ~10 cm across (photos)
        sheath = r.uniform(0.04, 0.12)                                         # leaf sheaths hold the blades up (photos: a tall mop)
        base = np.array([math.cos(a) * rr, -0.02 + sheath, math.sin(a) * rr])
        L = r.uniform(0.15, 0.35)                                               # 15-35 cm (Edgar & Connor)
        lean = np.array([math.cos(a + r.gauss(0, 0.4)), 0, math.sin(a + r.gauss(0, 0.4))])
        arch = r.uniform(0.2, 1.4) * (0.4 + rr / 0.05 * 0.7)                     # inner leaves upright, outer arch over (fountain)
        face0 = np.array([-lean[2], 0, lean[0]])
        kind = (r.choice([2, 2, 2, 3]) if dry else r.choice([0, 0, 1, 1, 3]))
        if l % 3 == 0:                                                          # every 3rd leaf shows its sheath (the rest hide in the mop): straw strip
            ribbon(m, base - UP * (sheath + 0.01), sheath + 0.012, 0.005, lean, 0.05, 0.0, face0, 4, UP, (sheath + 0.012) / (1 - 512 / TH), v_top=512 / TH)
        ribbon(m, base, L, 0.004, lean, arch, r.uniform(-1.2, 1.2), face0, kind, UP, LEAF_V)
    for c in range(culms):
        a = r.uniform(0, 2 * math.pi); rr = 0.045 * math.sqrt(r.random()); base = np.array([math.cos(a) * rr, -0.02, math.sin(a) * rr])
        H = r.uniform(0.45, 0.90)                                              # culms 25-90 cm; flowering ones stand above the leaves
        lean = np.array([math.cos(a), 0, math.sin(a)]); arch = r.uniform(0.25, 0.7)    # culms splay out (photos), not one stick
        top = ribbon(m, base, H, 0.003, lean, arch, 0.0, np.array([-lean[2], 0, lean[0]]), 4, UP, H / (1 - 512 / TH), v_top=512 / TH)   # culm strip below the head sprite; the heads hang from its real tip
        for k in range(r.randint(2, 4)):                                        # 2-4 drooping clusters near the top
            ctr = top - UP * (0.05 * k) + np.array([r.uniform(-0.01, 0.01), 0, r.uniform(-0.01, 0.01)])
            card(m, ctr, 0.07, 0.11, r.uniform(0, math.pi), UP)
    return m

def write_meshbin(m, path, prefix):
    n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    use = [b for b in range(NB) if m.tri[b]]
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    out.append(struct.pack("<i", len(use)))
    tx = {"ColorMetalTexture": TEXDIR + "\\RedOatGrass_cm.dds", "NormalGlossTexture": TEXDIR + "\\RedOatGrass_ng.dds", "AlphamaskTexture": TEXDIR + "\\RedOatGrass_alphamask.dds"}
    for b in use:
        props = dict(tx)
        if BANDS[b][0] > 0: props["user:WindScale"] = repr(BANDS[b][0]); props["user:WindFrequency"] = repr(BANDS[b][1])
        out += [s("%s_B%d" % (prefix, b)), s("ALPHA_MASKED"), struct.pack("<i", len(props))] + [s(k) + s(vv) for k, vv in props.items()]
        out += [s(""), s(""), struct.pack("<i", len(m.tri[b])), np.array(m.tri[b], "<i4").tobytes()]
    open(path, "wb").write(b"".join(out))
    return {"verts": n, "tris": sum(len(m.tri[b]) for b in use) // 3, "parts": len(use)}

if __name__ == "__main__":
    cm, ng, am, al = textures()
    for nm, img, k in (("cm", cm, "cm"), ("ng", ng, "ng"), ("alphamask", am, "bc4")):
        Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "RedOatGrass_%s_preview.png" % nm))
        K.write_dds(os.path.join(OUT, "RedOatGrass_%s.dds" % nm), img, k)
    info = {"alpha_coverage": float((al > 0.5).mean())}
    for name, dry, seed in (("HS_RedOatGrass", False, 31), ("HS_RedOatGrassDry", True, 32)):
        info[name] = write_meshbin(tussock(seed, dry), os.path.join(OUT, name + ".bin"), name); print(name, info[name])
    json.dump(info, open(os.path.join(OUT, "grasstuft_info.json"), "w"), indent=1)
