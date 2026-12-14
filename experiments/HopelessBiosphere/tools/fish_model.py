# fish_model.py - build a fish mesh from its measured side outline (fish_silhouette.py output): a lofted body (one ellipse ring per
# column of the measured body edge) and a fin sheet (the measured fins: outline minus body) on the mid plane. Units: body length L = 1,
# snout at x = 0, tail tip at x = 1, y up, z = left/right. Texture coordinates map the side picture (u = x along the outline bbox,
# v = picture row), so the preview can show the picture the outline was measured on (preview only; shipped textures are our own).
# Body width (2026-11-01): MEASURED width/depth at 10, 25, 50, 75, 90 % of length (Di Santo et al. 2021, Dryad resultsMeansSE.csv,
# research/kinematics/width_profiles.json): the species' own when measured, else the median of the measured species with the same
# FishBase body shape (morphdat BodyShapeII: compressed / oval / circular / angular), else the median of all 46 measured species.
# (saved tool)   usage: python3 fish_model.py <sil prefix> <species name> <out.npz> [research dir]
import sys, json, numpy as np, cv2
import os
def width_profile(species, research):
    W = json.load(open(os.path.join(research, "kinematics/width_profiles.json")))
    if species in W["by_species"]: return W["by_species"][species], "measured, this species"
    shape = None
    try:
        e = json.load(open(os.path.join(research, "fish_species_db.json"))).get(species) or {}
        shape = (e.get("morph") or {}).get("BodyShapeII") or e.get("cross_section")
    except Exception: pass
    if shape in W["by_shape"]: return W["by_shape"][shape]["wd"], "median of %d measured %s species" % (W["by_shape"][shape]["n"], shape)
    return W["all"]["wd"], "median of all %d measured species (no shape class)" % W["all"]["n"]
def build(prefix, species, rings=72, seg=20, research=None, gu=96, gv=32):
    S = json.load(open(prefix + "_sil.json")); m = cv2.imread(prefix + "_mask.png", 0); fins = cv2.imread(prefix + "_fins.png", 0)
    pr = np.array(S["profile"], float); x0, L = S["x0"], S["len_px"]; ct = S["caudal_t"]
    ys, xs = np.nonzero(m); yA, yB = ys.min(), ys.max()                      # picture rows of the outline (texture v range)
    t, bt, bb = pr[:, 0], pr[:, 1], pr[:, 2]
    yref = np.interp(0.0, t, (bt + bb) / 2)                                   # the snout's height is y = 0
    research = research or os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "research")
    wd, wsrc = width_profile(species, research)
    kx = lambda tt: float(np.interp(tt, [0.10, 0.25, 0.50, 0.75, 0.90], wd))
    def V(px_y): return (yB - px_y) / max(1, yB - yA)                         # texture v (0 at the lowest outline row)
    P, UV, I = [], [], []
    ts = np.linspace(0, ct, rings)
    for i, tt in enumerate(ts):
        top, bot = np.interp(tt, t, bt), np.interp(tt, t, bb)
        cy = -((top + bot) / 2 - yref) / L; h = (bot - top) / 2 / L
        if i == 0: h = 0.0                                                       # closed snout
        w = kx(tt) * h
        for j in range(seg):
            a = 2 * np.pi * j / seg; yy = cy + h * np.cos(a); zz = w * np.sin(a)
            P.append([tt, yy, zz]); UV.append([tt, V(yref - yy * L)])
    for i in range(rings - 1):
        for j in range(seg):
            a, b = i * seg + j, i * seg + (j + 1) % seg; c, d = a + seg, b + seg
            I += [a, c, b, b, c, d]
    # tail end cap
    cc = len(P); top, bot = np.interp(ct, t, bt), np.interp(ct, t, bb); P.append([ct, -((top + bot) / 2 - yref) / L, 0]); UV.append([ct, 0.5])
    base = (rings - 1) * seg; I += sum([[base + j, base + (j + 1) % seg, cc] for j in range(seg)], [])
    body = (np.array(P, "f4"), np.array(UV, "f4"), np.array(I, "i4"))
    # fin sheet: a grid over the outline's bounding box on z = 0, its alpha is the measured fin mask
    FP, FUV, FI = [], [], []
    for i in range(gu + 1):
        for j in range(gv + 1):
            u = i / gu; py = yA + j / gv * (yB - yA); FP.append([u, -(py - yref) / L, 0.0]); FUV.append([u, V(py)])
    for i in range(gu):
        for j in range(gv):
            a = i * (gv + 1) + j; b = a + 1; c = a + gv + 1; d = c + 1; FI += [a, c, b, b, c, d]
    fin = (np.array(FP, "f4"), np.array(FUV, "f4"), np.array(FI, "i4"))
    crop = lambda im: im[yA:yB + 1, x0:x0 + L]
    return body, fin, crop, {"caudal_t": ct, "width_over_depth": wd, "width_source": wsrc, "yA": int(yA), "yB": int(yB), "x0": int(x0), "L": int(L)}
if __name__ == "__main__":
    body, fin, crop, meta = build(sys.argv[1], sys.argv[2], research=sys.argv[4] if len(sys.argv) > 4 else None)
    np.savez(sys.argv[3], bP=body[0], bUV=body[1], bI=body[2], fP=fin[0], fUV=fin[1], fI=fin[2], meta=json.dumps(meta))
    print("body", len(body[0]), "verts", len(body[2]) // 3, "tris; fin sheet", len(fin[2]) // 3, "tris;", meta)
