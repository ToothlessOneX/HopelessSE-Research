# fish_silhouette.py - measure a fish's side outline from its FishBase picture (the picture FishBase's own morphmet landmarks were
# digitised on). Drawings on white: ink + holes filled. Photos: GrabCut from the picture border. The outline is split into the body
# (morphological opening removes thin fins) and the fins (outline minus body). Output: masks + per-column top/bottom of body and outline,
# normalised so the snout is x=0 and the tail end x=1 (total length). (saved tool)
# usage: python3 fish_silhouette.py <pic> <out prefix> [--drawing auto|yes|no]
import sys, json, numpy as np, cv2
MAXW = None                                                                     # set by batch tools: measure on a copy at most this wide
_CACHE = {}
def load(p):
    from PIL import Image                                                       # PIL for all: GIFs carry a transparent background
    pi = Image.open(p).convert("RGBA"); bg = Image.new("RGBA", pi.size, (255, 255, 255, 255)); bg.alpha_composite(pi)
    im = cv2.cvtColor(np.array(bg.convert("RGB")), cv2.COLOR_RGB2BGR)
    if MAXW and im.shape[1] > MAXW: im = cv2.resize(im, (MAXW, int(im.shape[0] * MAXW / im.shape[1])), interpolation=cv2.INTER_AREA)
    return im
def border_px(im):
    h, w = im.shape[:2]; b = max(3, min(h, w) // 50)
    return np.concatenate([im[:b].reshape(-1, 3), im[-b:].reshape(-1, 3), im[:, :b].reshape(-1, 3), im[:, -b:].reshape(-1, 3)]).astype(np.float32)
def is_drawing(im):
    # a drawing has a flat background: the border pixels are nearly one colour (white paper or a flat blue panel)
    bp = border_px(im); med = np.median(bp, 0); return float(np.mean(np.linalg.norm(bp - med, axis=1) < 18)) > 0.70
def fill_holes(m):
    h, w = m.shape; f = m.copy(); mk = np.zeros((h + 2, w + 2), np.uint8); cv2.floodFill(f, mk, (0, 0), 255); return m | cv2.bitwise_not(f)
def largest(m):
    n, lab, st, _ = cv2.connectedComponentsWithStats(m, 8)
    if n <= 1: return m
    k = 1 + int(np.argmax(st[1:, cv2.CC_STAT_AREA])); return np.where(lab == k, 255, 0).astype(np.uint8)
def outline(im, drawing):
    h, w = im.shape[:2]
    if drawing:
        med = np.median(border_px(im), 0); dist = np.linalg.norm(im.astype(np.float32) - med, axis=2)
        ink = (dist > 45).astype(np.uint8) * 255; f = max(4, min(h, w) // 100)
        ink[:f] = 0; ink[-f:] = 0; ink[:, :f] = 0; ink[:, -f:] = 0                  # drop the picture frame line, if any
        ink = cv2.morphologyEx(ink, cv2.MORPH_CLOSE, np.ones((5, 5), np.uint8)); m = fill_holes(ink)
    else:
        m = np.zeros((h, w), np.uint8); bg = np.zeros((1, 65), np.float64); fg = np.zeros((1, 65), np.float64)
        r = (max(2, w // 60), max(2, h // 40), w - 2 * max(2, w // 60), h - 2 * max(2, h // 40))
        cv2.grabCut(im, m, r, bg, fg, 6, cv2.GC_INIT_WITH_RECT); m = np.where((m == 1) | (m == 3), 255, 0).astype(np.uint8)
        m = cv2.morphologyEx(m, cv2.MORPH_OPEN, np.ones((3, 3), np.uint8))
        # cast shadows: same colour (a, b) as the background, only darker, and smooth -> background
        lab = cv2.cvtColor(im, cv2.COLOR_BGR2LAB).astype(np.float32); b = max(3, min(h, w) // 40)
        border = np.concatenate([lab[:b].reshape(-1, 3), lab[-b:].reshape(-1, 3), lab[:, :b].reshape(-1, 3), lab[:, -b:].reshape(-1, 3)])
        ab0 = np.median(border[:, 1:], 0); dab = np.linalg.norm(lab[..., 1:] - ab0, axis=2)
        g = lab[..., 0]; var = cv2.blur(g * g, (9, 9)) - cv2.blur(g, (9, 9)) ** 2
        shadow = (dab < 6) & (var < 25) & (g < np.median(border[:, 0]) + 5)
        m[shadow] = 0; m = cv2.morphologyEx(m, cv2.MORPH_OPEN, np.ones((5, 5), np.uint8))
    return fill_holes(largest(m))
def als(y, lam, p, it=12, up=True):
    # asymmetric least squares baseline (Eilers & Boelens 2005): a smooth curve that hugs the body and lets fins stand out as peaks
    from scipy import sparse; from scipy.sparse.linalg import spsolve
    n = len(y); D = sparse.diags([1, -2, 1], [0, -1, -2], shape=(n, n - 2)); D = lam * D.dot(D.T); w = np.ones(n)
    for _ in range(it):
        W = sparse.spdiags(w, 0, n, n); z = spsolve((W + D).tocsc(), w * y)
        w = np.where((y > z) if up else (y < z), p, 1 - p)
    return z
def body_from_outline(m, x0, L, caudal_t=None, N=200):
    top = np.full(N + 1, np.nan); bot = np.full(N + 1, np.nan)
    for i in range(N + 1):
        c = np.nonzero(m[:, int(round(x0 + i / N * (L - 1)))])[0]
        if len(c): top[i], bot[i] = c.min(), c.max()
    t = np.linspace(0, 1, N + 1); ok = ~np.isnan(top); top = np.interp(t, t[ok], top[ok]); bot = np.interp(t, t[ok], bot[ok])
    if caudal_t is None:                                                       # the peduncle: the thinnest outline between 70 and 95 % of length
        r = (t > 0.7) & (t < 0.95); caudal_t = float(t[r][np.argmin((bot - top)[r])])
    # fins rise ABOVE the top edge (smaller y) and hang BELOW the bottom edge (larger y): fit a baseline that lies inside the fins
    bt = als(-top, 2e3, 0.02, up=True); bt = -bt                                # top edge: baseline under the dorsal-fin peaks
    bb = als(bot, 2e3, 0.02, up=True)                                          # bottom edge: baseline above the ventral-fin peaks
    bt = np.maximum(bt, top); bb = np.minimum(bb, bot)                          # never outside the outline
    return t, top, bot, bt, bb, caudal_t
def run(pic, out, drawing="auto", caudal_t=None):
    key = (pic, drawing, caudal_t, MAXW)
    if key in _CACHE: return _CACHE[key]
    r = _run(pic, out, drawing, caudal_t)
    if MAXW: _CACHE[key] = r
    return r
def _run(pic, out, drawing="auto", caudal_t=None):
    im = load(pic); d = is_drawing(im) if drawing == "auto" else drawing == "yes"
    m = outline(im, d); ys, xs = np.nonzero(m); x0, x1 = xs.min(), xs.max(); L = x1 - x0 + 1
    t, top, bot, bt, bb, ct = body_from_outline(m, x0, L, caudal_t)
    body = np.zeros_like(m)
    for i in range(len(t)):
        if t[i] > ct: break
        xa = int(round(x0 + t[i] * (L - 1))); xb = int(round(x0 + min(1, t[i] + 1 / (len(t) - 1)) * (L - 1)))
        body[int(bt[i]):int(bb[i]) + 1, xa:xb + 1] = 255
    body &= m; fins = cv2.subtract(m, body)
    prof = [[float(a), float(b), float(c), float(d), float(e)] for a, b, c, d, e in zip(t, bt, bb, top, bot)]
    cv2.imwrite(out + "_mask.png", m); cv2.imwrite(out + "_body.png", body); cv2.imwrite(out + "_fins.png", fins)
    res = {"pic": pic, "drawing": d, "caudal_t": ct, "x0": int(x0), "x1": int(x1), "len_px": int(L), "profile_cols": ["t", "body_top", "body_bot", "out_top", "out_bot"], "profile": prof}
    json.dump(res, open(out + "_sil.json", "w")); return res, im, m, body, fins
if __name__ == "__main__":
    r = run(sys.argv[1], sys.argv[2], sys.argv[3] if len(sys.argv) > 3 else "auto"); print(sys.argv[1], "drawing" if r[0]["drawing"] else "photo", "length px", r[0]["len_px"])
