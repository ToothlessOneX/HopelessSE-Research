# fish_texture.py - our own fish texture, made from MEASURED colours: the species' FishBase colour photo is outlined (fish_silhouette),
# and the median colour of the body is taken in a coarse grid (24 steps head to tail x 8 steps back to belly) and of the fins in 24
# steps along the fish (above the body / below it / tail). The texture is painted from that grid on the model's own layout (the outline
# the model was built from: u = along the fish, v = height), smoothed, with fine scale shading of our own. No pixel of the photo is
# copied; the grid only carries the colour pattern at the scale of a band or a large spot. (saved tool)
# usage: python3 fish_texture.py <species> <research dir> <model outline prefix> <out prefix> [size]
#   writes <out>_cm.png (colour, alpha = metalness 0), <out>_ng.png (flat normal + gloss), <out>_am.png (fin alpha), <out>_grid.json
import sys, os, json, numpy as np, cv2
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import fish_silhouette as fs
NT, NV = 24, 8
def sample(photo, outdir):
    r, im, m, body, fins = fs.run(photo, os.path.join(outdir, "_photo"))
    pr = np.array(r["profile"]); x0, L, ct = r["x0"], r["len_px"], r["caudal_t"]
    lab = cv2.cvtColor(im, cv2.COLOR_BGR2LAB).astype(np.float32)
    grid = np.full((NT, NV, 3), np.nan, np.float32); fin = np.full((NT, 3, 3), np.nan, np.float32)   # fin: 0 above, 1 below, 2 tail
    H, W = m.shape
    for i in range(NT):
        t0, t1 = ct * i / NT, ct * (i + 1) / NT
        xa, xb = int(x0 + t0 * (L - 1)), max(int(x0 + t1 * (L - 1)), int(x0 + t0 * (L - 1)) + 1)
        top = np.interp((t0 + t1) / 2, pr[:, 0], pr[:, 1]); bot = np.interp((t0 + t1) / 2, pr[:, 0], pr[:, 2])
        for j in range(NV):
            ya, yb = int(top + (bot - top) * j / NV), int(top + (bot - top) * (j + 1) / NV) + 1
            sel = body[ya:yb, xa:xb] > 0
            if sel.sum() >= 4: grid[i, j] = np.median(lab[ya:yb, xa:xb][sel], 0)
        for k, (ya, yb) in enumerate(((0, int(top)), (int(bot) + 1, H))):
            sel = fins[ya:yb, xa:xb] > 0
            if sel.sum() >= 4: fin[i, k] = np.median(lab[ya:yb, xa:xb][sel], 0)
    xt = int(x0 + ct * (L - 1)); sel = fins[:, xt:x0 + L] > 0
    tail = np.median(lab[:, xt:x0 + L][sel], 0) if sel.sum() >= 4 else np.nanmedian(grid[-3:].reshape(-1, 3), 0)
    fin[:, 2] = tail
    # holes: nearest filled cell along the fish, then the whole body's median
    allmed = np.nanmedian(grid.reshape(-1, 3), 0)
    for j in range(NV):
        col = grid[:, j]; ok = ~np.isnan(col[:, 0])
        for c in range(3): col[:, c] = np.interp(np.arange(NT), np.nonzero(ok)[0], col[ok, c]) if ok.any() else allmed[c]
    for k in range(2):
        col = fin[:, k]; ok = ~np.isnan(col[:, 0])
        for c in range(3): col[:, c] = np.interp(np.arange(NT), np.nonzero(ok)[0], col[ok, c]) if ok.any() else allmed[c]
    return grid, fin, {"photo": photo, "caudal_t": ct, "drawing": r["drawing"]}
def paint(grid, fin, model_prefix, out, size=512):
    S = json.load(open(model_prefix + "_sil.json")); m = cv2.imread(model_prefix + "_mask.png", 0); finm = cv2.imread(model_prefix + "_fins.png", 0)
    ys, xs = np.nonzero(m); yA, yB = ys.min(), ys.max(); x0, L = S["x0"], S["len_px"]; pr = np.array(S["profile"]); ct = S["caudal_t"]
    Wt, Ht = size, max(64, int(round(size * (yB - yA + 1) / L / 32)) * 32)
    u = (np.arange(Wt) + 0.5) / Wt; py = yA + (np.arange(Ht) + 0.5) / Ht * (yB - yA)                     # texture rows = picture rows
    top = np.interp(u, pr[:, 0], pr[:, 1]); bot = np.interp(u, pr[:, 0], pr[:, 2])
    tt = np.clip(u / ct * NT - 0.5, 0, NT - 1); vv = np.clip((py[:, None] - top[None, :]) / np.maximum(bot - top, 1)[None, :] * NV - 0.5, 0, NV - 1)
    gi = cv2.resize(grid, (NV, NT), interpolation=cv2.INTER_NEAREST)                                       # (NT, NV, 3)
    gs = cv2.GaussianBlur(np.ascontiguousarray(gi), (3, 3), 0.6)
    i0 = np.floor(tt).astype(int); i1 = np.minimum(i0 + 1, NT - 1); fi = tt - i0
    j0 = np.floor(vv).astype(int); j1 = np.minimum(j0 + 1, NV - 1); fj = vv - j0
    I0, I1 = np.broadcast_to(i0, vv.shape), np.broadcast_to(i1, vv.shape); FI = np.broadcast_to(fi, vv.shape)[..., None]; FJ = fj[..., None]
    col = (gs[I0, j0] * (1 - FI) * (1 - FJ) + gs[I1, j0] * FI * (1 - FJ) + gs[I0, j1] * (1 - FI) * FJ + gs[I1, j1] * FI * FJ)
    # fins: above the body -> fin row 0, below -> row 1, behind the peduncle -> tail
    above = py[:, None] < top[None, :]; below = py[:, None] > bot[None, :]; behind = np.broadcast_to(u[None, :] > ct, above.shape)
    fcol = np.where(behind[..., None], fin[0, 2][None, None, :], np.where(above[..., None], fin[np.broadcast_to(i0, above.shape), 0], fin[np.broadcast_to(i0, above.shape), 1]))
    outside = above | below | behind
    col = np.where(outside[..., None], fcol, col)
    # our own fine detail: a scale lattice in lightness (about 60 rows of scales along the fish), soft
    yy, xx = np.mgrid[0:Ht, 0:Wt].astype(np.float32); k = Wt / 60.0
    sc = 0.5 + 0.5 * np.cos(2 * np.pi * (xx / k + 0.5 * np.floor(yy / (0.7 * k)))) * np.cos(np.pi * (yy % (0.7 * k)) / (0.7 * k))
    col[..., 0] = np.where(outside, col[..., 0], col[..., 0] * (0.94 + 0.08 * sc))
    rgb = cv2.cvtColor(np.clip(col, 0, 255).astype(np.uint8), cv2.COLOR_LAB2RGB)
    a = np.zeros((Ht, Wt), np.uint8)                                                                       # metalness 0
    cv2.imwrite(out + "_cm.png", cv2.cvtColor(np.dstack([rgb, a]), cv2.COLOR_RGBA2BGRA))
    ng = np.dstack([np.full((Ht, Wt), 128, np.uint8), np.full((Ht, Wt), 128, np.uint8), np.full((Ht, Wt), 255, np.uint8),
                    np.where(outside, 90, 150).astype(np.uint8)])                                         # wet skin glossier than fins
    cv2.imwrite(out + "_ng.png", cv2.cvtColor(ng, cv2.COLOR_RGBA2BGRA))
    fm = cv2.resize(finm[yA:yB + 1, x0:x0 + L], (Wt, Ht), interpolation=cv2.INTER_AREA)
    cv2.imwrite(out + "_am.png", np.flipud(np.where(fm > 96, 255, 0).astype(np.uint8))[::-1])
    return rgb
if __name__ == "__main__":
    sp, R, mp, out = sys.argv[1:5]; size = int(sys.argv[5]) if len(sys.argv) > 5 else 512
    cp = json.load(open(os.path.join(R, "fish_pics.json")))[sp]; P = os.path.join(R, "fishbase/pics")
    have = {f.lower(): f for f in os.listdir(P)}; photo = os.path.join(P, have[cp.lower()])
    os.makedirs(os.path.dirname(out) or ".", exist_ok=True)
    grid, fin, meta = sample(photo, os.path.dirname(out) or ".")
    rgb = paint(grid, fin, mp, out, size)
    json.dump({"species": sp, **meta, "grid_lab": grid.round(1).tolist(), "fin_lab": fin.round(1).tolist()}, open(out + "_grid.json", "w"))
    print(sp, "texture", rgb.shape, "from", os.path.basename(photo), "(drawing!)" if meta["drawing"] else "")
