# make_seagrass.py (v2) - HopelessBiosphere 3D eelgrass (Zostera marina) patches: textures + geometry (mesh.bin for MwmTool build).
# Plant values (published):
#  - leaves 20-50 cm long, occasionally to 110 cm; 5-10 mm wide; rounded tips (seaweed.ie, Zostera marina);
#    up to 1.2 m long, 2-12 mm wide (USDA NRCS plant fact sheet, Zostera marina)
#  - 4.0 leaves per shoot on average (Ibarra-Obando et al. 1997, Aquatic Botany)
# v1 (make_seagrass_v1.py) used flat multi-blade cards: owner, 2026-10-31: "that looks horrible". v2 models every leaf as a curved,
# twisting ribbon (the way close-up hero grass is built): no card edges, and no wasted alpha (only the rounded tip is cut).
# Sway: Space Engineers moves a model vertex by WindScale*10*|wind|*sin(t*freq + x)*NORMAL (VertexTemplateBase.hlsli; |wind| = 0.3),
# with WindScale per MATERIAL (measured in Content\Shaders\Geometry\VertexTemplateBase.hlsli line 436). A joint between two bands
# opens by (difference of WindScale)*10*|wind| -- 12 bands of 0.0035 gave 1 cm steps on 1 cm leaves (visible kinks, measured in the
# preview against a wind-0 frame). Now 20 bands of 5 cm, 0.002 apart: a joint opens at most 0.6 cm; each segment overlaps the next by
# 1.2 cm. Tip sway up to 0.038*3 = 11.4 cm.
# Normals: 3/4 the ribbon's face normal, 1/4 straight up: the sway goes mostly sideways (the normal is the sway direction), and the
# lighting still leans toward the ground-cover rule (normals up).
# usage: python3 make_seagrass.py <out dir> <texture folder in game paths, e.g. Textures\Kelp>
import sys, os, math, struct, random, json
import numpy as np
from PIL import Image
OUT = sys.argv[1]; TEXDIR = sys.argv[2]; os.makedirs(OUT, exist_ok=True)
sys.argv = [sys.argv[0], os.path.join(OUT, "_unused"), TEXDIR]
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K                                          # shared: noise, DDS writer (bc7enc), mips, Mesh
TW, TH, VAR = 512, 2048, 4                                     # atlas: 4 leaf variants side by side, each 128 px wide; v = 1 m of leaf
LEAF_MAX = 1.0
def leaf_texture(seed, kind):
    """One leaf strip: tip at v=0 (top), base at v=1. kind 0 young green, 1 mature, 2 with epiphytes, 3 old brown tip."""
    rng = np.random.default_rng(seed); cw = TW // VAR
    ys, xs = np.mgrid[0:TH, 0:cw].astype(np.float32); v = ys / (TH - 1); u = (xs + 0.5) / cw
    d = np.abs(u - 0.5) * 2                                                   # 0 midline .. 1 edge
    tip = 0.012                                                               # rounded tip over the top 1.2 cm
    half = np.where(v < tip, np.sqrt(np.clip(1 - ((tip - v) / tip) ** 2, 0, 1)), 1.0)
    alpha = np.clip((half - d) * 25, 0, 1)
    # colours read from underwater photos of Zostera marina beds (Wikimedia Commons "Zostera marina 2.jpg"; Ifremer 00562-67389 series):
    # young leaves yellow-green, most leaves olive-green, older leaves olive with dark epiphyte dots; dead leaves dark brown on the sand
    base = [np.array([0.38, 0.52, 0.14]), np.array([0.26, 0.42, 0.12]), np.array([0.24, 0.36, 0.11]), np.array([0.13, 0.10, 0.05])][kind]
    up = 1 - v                                                                # 0 at the base .. 1 at the tip
    col = base * (0.85 + 0.15 * (1 - up))[..., None] + np.array([0.06, 0.05, 0.0]) * up[..., None]   # paler, warmer toward the tip
    col = col * (1.0 - 0.10 * np.exp(-(d / 0.12) ** 2))[..., None]                                   # darker midrib
    veins = 0.5 + 0.5 * np.cos(u * math.pi * 2 * 5)                                                 # fine parallel veins (pale stripes in the photos)
    col = col * (0.90 + 0.18 * veins)[..., None] * (1.06 - 0.12 * d ** 3)[..., None]
    col = col * (0.92 + 0.10 * K._noise((TH, cw), 30, rng, 3))[..., None]                            # gentle mottling
    if kind == 2:                                                             # small dark epiphyte dots on the older upper leaf (photos)
        dots = np.clip((K._noise((TH, cw), 3, rng, 2) - 0.95) * 4, 0, 1) * np.clip((up - 0.3) / 0.3, 0, 1)
        col = col * (1 - 0.6 * dots[..., None])
        b = np.clip((up - 0.85) / 0.1, 0, 1)[..., None] * 0.5; col = col * (1 - b) + np.array([0.36, 0.38, 0.16]) * b   # paler worn tip
    if kind == 3:                                                             # dead leaf: dark brown, darker blotches
        col = col * (0.8 + 0.4 * K._noise((TH, cw), 12, rng, 3))[..., None]
    hgt = (1 - d ** 2) * 0.5 + 0.08 * veins
    return col, alpha, hgt
def textures():
    col = np.zeros((TH, TW, 3), np.float32); al = np.zeros((TH, TW), np.float32); hh = np.zeros((TH, TW), np.float32); cw = TW // VAR
    for k in range(VAR):
        c, a, h = leaf_texture(400 + k, k); col[:, k * cw:(k + 1) * cw] = c; al[:, k * cw:(k + 1) * cw] = a; hh[:, k * cw:(k + 1) * cw] = h
    gx = np.gradient(hh, axis=1) * 3; gy = np.gradient(hh, axis=0) * 3
    n = np.dstack([-gx, gy, np.ones_like(hh)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    cm = np.dstack([col, np.zeros_like(al)])
    ng = np.dstack([n[..., 0] * 0.5 + 0.5, n[..., 1] * 0.5 + 0.5, n[..., 2] * 0.5 + 0.5, np.full_like(al, 0.42)])   # wet, smooth leaf
    am = np.dstack([al, al, al, np.ones_like(al)])
    return cm, ng, am, al
NB = 18; BAND_H = 0.05; STEP = 0.0015
BANDS = [(STEP * k, 1.1 if k else 0.0) for k in range(NB)]
def band_of(y): return max(0, min(NB - 1, int(y / BAND_H)))
MAXSEG = 0.07; OVER = 0.010
# Each leaf is cut where its height crosses a band boundary (every 5 cm), so every segment lies in ONE band and two joined segments
# differ by exactly one step: a joint opens at most 0.0015*10*0.3 = 0.45 cm (half a leaf width). v2 cut by arc length and skipped
# bands (1-2 cm kinks in the preview).
def rot(axis, ang, vec):
    axis = axis / np.linalg.norm(axis); c, s = math.cos(ang), math.sin(ang)
    return vec * c + np.cross(axis, vec) * s + axis * np.dot(axis, vec) * (1 - c)
def leaf(m, base, L, w, lean_dir, arch, twist, face0, var, UP, flat=False):
    u0, u1 = var / VAR, (var + 1) / VAR; n_s = 96; ds = L / n_s
    rr_ = random.Random(int(L * 1e6) ^ var); wav = rr_.uniform(0.0, 0.18); ph = rr_.uniform(0, 6.28)   # a slight, slow S-curve (flexible ribbon)
    bend_axis = np.cross(UP, lean_dir) if np.linalg.norm(np.cross(UP, lean_dir)) > 1e-6 else np.array([1.0, 0, 0])
    P = [base.copy()]; S = []; arc = [0.0]
    for k in range(n_s + 1):
        t = k / n_s; d = rot(bend_axis, arch * t ** 1.5 + wav * math.sin(t * 3.0 + ph) * t, UP) if not flat else lean_dir
        side = rot(d, twist * t, face0 - d * np.dot(face0, d)); side /= np.linalg.norm(side); S.append(side)
        if k < n_s: P.append(P[-1] + d * ds); arc.append(arc[-1] + ds)
    cuts = [0]
    for k in range(1, n_s + 1):                                               # cut at band crossings and every MAXSEG of length
        if band_of(P[k][1]) != band_of(P[cuts[-1]][1]) or arc[k] - arc[cuts[-1]] >= MAXSEG or k == n_s: cuts.append(k)
    for i in range(len(cuts) - 1):
        a_, b_ = cuts[i], cuts[i + 1]; p0, p1 = P[a_], P[b_]; seglen = arc[b_] - arc[a_]
        ext = OVER / seglen if b_ < n_s else 0.0; p1e = p1 + (p1 - P[b_ - 1]) / ds * OVER if b_ < n_s else p1
        s0, s1 = S[a_] * w / 2, S[b_] * w / 2
        fn = np.cross(p1 - p0, S[a_]); nl = np.linalg.norm(fn); fn = fn / nl if nl > 1e-9 else UP
        if fn[1] < 0: fn = -fn
        n = K.norm(fn * 0.75 + UP * 0.25)
        v0 = L - arc[a_]; v1 = max(0.0, L - arc[b_] - (OVER if b_ < n_s else 0.0))   # tip at v=0 (rounded tip in the texture)
        band = band_of(min(p0[1], p1[1]) + 1e-4)
        m.quad(p0 - s0, p0 + s0, p1e + s1, p1e - s1, list(n), list(S[a_]), (u0, v0), (u1, v0), (u1, v1), (u0, v1), band)
def patch(radius, shoots, seed):
    r = random.Random(seed); m = K.Mesh(); m.tri = {b: [] for b in range(NB)}
    UP = np.array([0, 1.0, 0]); flow = r.uniform(0, 2 * math.pi)            # the whole bed streams one way with the current (photos)
    for s in range(shoots):
        a = r.uniform(0, 2 * math.pi); rr = radius * math.sqrt(r.random())
        base = np.array([math.cos(a) * rr, -0.04, math.sin(a) * rr])
        edge = 1 - 0.5 * (rr / radius) ** 2
        sh_az = flow + math.pi / 2 + r.gauss(0, 0.4)                          # leaves of a shoot are a flat fan across the flow
        for l in range(4):                                                    # 4 leaves a shoot (Ibarra-Obando 1997)
            L = min(LEAF_MAX, max(0.15, r.lognormvariate(math.log(0.55), 0.30) * edge * (0.7 + 0.12 * l)))   # 20-110 cm, beds in the photos ~0.5-1 m
            w = r.uniform(0.007, 0.011)                                       # 7-11 mm (published 5-10, to 12)
            la = flow + r.gauss(0, 0.9); lean_dir = np.array([math.cos(la), 0, math.sin(la)])
            arch = r.uniform(0.25, 1.3)                                       # smooth arcs, from nearly upright to lying over (reference photo)
            face0 = np.array([math.cos(sh_az), 0, math.sin(sh_az)])
            var = r.choice([0, 1, 1, 1, 2, 2])
            leaf(m, base, L, w, lean_dir, arch, r.uniform(-0.8, 0.8), face0, var, UP)
    for _ in range(max(2, shoots // 12)):                                     # dead leaves lying on the sand (photos)
        a = r.uniform(0, 2 * math.pi); rr = radius * 1.1 * math.sqrt(r.random())
        base = np.array([math.cos(a) * rr, 0.005, math.sin(a) * rr]); da = r.uniform(0, 2 * math.pi)
        lean_dir = np.array([math.cos(da), 0, math.sin(da)])
        leaf(m, base, r.uniform(0.2, 0.6), r.uniform(0.007, 0.01), lean_dir, 0.0, r.uniform(-0.3, 0.3), np.array([-lean_dir[2], 0, lean_dir[0]]), 3, UP, flat=True)
    return m
def write_meshbin(m, path, prefix):
    n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    use = [b for b in range(NB) if m.tri[b]]
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    out.append(struct.pack("<i", len(use)))
    tx = {"ColorMetalTexture": TEXDIR + "\\Seagrass3D_cm.dds", "NormalGlossTexture": TEXDIR + "\\Seagrass3D_ng.dds", "AlphamaskTexture": TEXDIR + "\\Seagrass3D_alphamask.dds"}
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
        Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "Seagrass3D_%s_preview.png" % nm))
        K.write_dds(os.path.join(OUT, "Seagrass3D_%s.dds" % nm), img, k)
    info = {"alpha_coverage": float((al > 0.5).mean())}
    for name, rad, shoots, seed in (("HS_SeagrassPatch", 0.6, 80, 21), ("HS_SeagrassMeadow", 1.1, 170, 22)):
        info[name] = write_meshbin(patch(rad, shoots, seed), os.path.join(OUT, name + ".bin"), name); print(name, info[name])
    print("alpha coverage of the atlas", round(info["alpha_coverage"], 3))
    json.dump(info, open(os.path.join(OUT, "seagrass_info.json"), "w"), indent=1)
