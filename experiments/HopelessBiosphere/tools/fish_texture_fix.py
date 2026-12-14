# fish_texture_fix.py - re-make the textures the QA review rejected (research/fish_texture_overrides.json). Per species: which colour
# photo candidate (index into research/fish_colour_pics.json), a crop rectangle around the one fish (fractions of the picture, set by
# eye on a 10 % grid), flip (snout on the right -> mirror so the snout is left, as the model's drawing), and a mode:
#   grid - the normal measured 24 x 8 colour grid (fish_texture.sample) on the crop
#   band - for bodies that are curved, coiled, seen from above or cut off: the colour is measured per height band only (back to belly,
#          median over the whole outline), so no head-to-tail position is read from a picture where it cannot be read
#   poly  - an outline drawn by eye as points (fractions of the whole picture) where the photo cut-out finds nothing
#   borrow - no usable colour picture: the measured colour grid of a close relative (from), painted on this species' outline
# Writes the texture files over the batch output and a QA sheet fixqa_NN.png (crop with outline | texture). (saved tool)
# usage: python3 fish_texture_fix.py <research> <outlines> <texdir> [species ...]
import sys, os, json, numpy as np, cv2, warnings; warnings.filterwarnings("ignore")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import fish_silhouette as fs, fish_texture as ft
from PIL import Image
R, OL, O = sys.argv[1:4]; only = sys.argv[4:]
ov = json.load(open(f"{R}/fish_texture_overrides.json")); cand = json.load(open(f"{R}/fish_colour_pics.json"))
P = f"{R}/fishbase/pics"; have = {f.lower(): f for f in os.listdir(P)}; tmp = os.path.join(O, "_fix"); os.makedirs(tmp, exist_ok=True)
fs.MAXW = 640
def crop(sp, o):
    pic = cand[sp][o["cand"]][0]; f = have[pic.lower()]
    pi = Image.open(os.path.join(P, f)).convert("RGBA"); bg = Image.new("RGBA", pi.size, (255, 255, 255, 255)); bg.alpha_composite(pi)
    im = np.array(bg.convert("RGB")); h, w = im.shape[:2]
    if o["rect"]: x0, y0, x1, y1 = o["rect"]; im = im[int(y0 * h):int(y1 * h), int(x0 * w):int(x1 * w)]
    if o["flip"]: im = im[:, ::-1]
    if o.get("poly") and o["mode"] == "grid":                   # grid mode + drawn outline: blank everything outside it to white paper,
        im = im.copy(); im[polymask(o, im.shape, f) == 0] = 255  # so the cut-out reads it as a drawing on a flat background
    p = os.path.join(tmp, sp.replace(" ", "_") + "_crop.png"); Image.fromarray(np.ascontiguousarray(im)).save(p); return p, f
def polymask(o, shape, f):
    h0, w0 = Image.open(os.path.join(P, f)).size[::-1]; x0, y0, x1, y1 = o["rect"] or [0, 0, 1, 1]
    pts = np.array([[(px - x0) / (x1 - x0), (py - y0) / (y1 - y0)] for px, py in o["poly"]])
    if o["flip"]: pts[:, 0] = 1 - pts[:, 0]
    m = np.zeros(shape[:2], np.uint8); cv2.fillPoly(m, [np.round(pts * [shape[1] - 1, shape[0] - 1]).astype(np.int32)], 255); return m
def band(photo, o=None, f=None):
    if o and o.get("poly"):
        im = fs.load(photo); m = polymask(o, im.shape, f); r = {"drawing": False}; body = m
    else: r, im, m, body, fins = fs.run(photo, os.path.join(tmp, "_b"))
    lab = cv2.cvtColor(im, cv2.COLOR_BGR2LAB).astype(np.float32); H, W = m.shape
    rows = [[] for _ in range(ft.NV)]
    for x in range(W):
        c = np.nonzero(m[:, x])[0]
        if len(c) < ft.NV: continue
        a, b = c.min(), c.max()
        for j in range(ft.NV):
            ya, yb = int(a + (b - a) * j / ft.NV), int(a + (b - a) * (j + 1) / ft.NV) + 1
            sel = m[ya:yb, x] > 0
            if sel.any(): rows[j].append(lab[ya:yb, x][sel])
    med = np.array([np.median(np.concatenate(v), 0) if v else [np.nan] * 3 for v in rows], np.float32)
    allm = np.nanmedian(med, 0); med = np.where(np.isnan(med), allm, med)
    grid = np.repeat(med[None], ft.NT, 0)
    fin = np.zeros((ft.NT, 3, 3), np.float32); fin[:, 0] = med[0]; fin[:, 1] = med[-1]; fin[:, 2] = allm
    return grid, fin, {"photo": photo, "drawing": r["drawing"]}, (im, body if body.any() else m)
res = {}; tiles = []
for sp, o in sorted(ov.items()):
    if only and sp not in only: continue
    fs._CACHE.clear(); pre = os.path.join(OL, sp.replace(" ", "_"))
    if not os.path.exists(pre + "_sil.json"): res[sp] = {"error": "no model outline"}; continue
    try:
        if o["mode"] == "borrow":                               # no usable colour picture: a close relative's MEASURED colour grid, painted
            G = json.load(open(os.path.join(O, o["from"].replace(" ", "_") + "_grid.json")))   # on this species' own outline (GAME CHOICE)
            grid, fin = np.array(G["grid_lab"], np.float32), np.array(G["fin_lab"], np.float32)
            out = os.path.join(O, sp.replace(" ", "_")); rgb = ft.paint(grid, fin, pre, out)
            json.dump({"species": sp, "borrowed_from": o["from"], "override": o, "grid_lab": grid.round(1).tolist(), "fin_lab": fin.round(1).tolist()}, open(out + "_grid.json", "w"))
            res[sp] = {"borrowed_from": o["from"]}; continue
        photo, f = crop(sp, o)
        if o["mode"] == "band": grid, fin, meta, (im, bm) = band(photo, o, f)
        else:
            grid, fin, meta = ft.sample(photo, tmp); r, im, m, bm, fins = fs.run(photo, os.path.join(tmp, "_g"))
        out = os.path.join(O, sp.replace(" ", "_")); rgb = ft.paint(grid, fin, pre, out)
        json.dump({"species": sp, **meta, "source": f, "override": o, "grid_lab": grid.round(1).tolist(), "fin_lab": fin.round(1).tolist()}, open(out + "_grid.json", "w"))
        res[sp] = {"photo": f, **o}
        v = im.copy(); edge = cv2.morphologyEx(bm, cv2.MORPH_GRADIENT, np.ones((3, 3), np.uint8)); v[edge > 0] = (0, 255, 255)
        a = cv2.resize(v, (300, max(1, int(v.shape[0] * 300 / v.shape[1]))))[:170]; b = cv2.cvtColor(rgb, cv2.COLOR_RGB2BGR)
        b = cv2.resize(b, (300, max(1, int(b.shape[0] * 300 / b.shape[1]))))[:170]
        t = np.full((190, 600, 3), 40, np.uint8); t[:a.shape[0], :300] = a; t[:b.shape[0], 300:300 + b.shape[1]] = b
        cv2.putText(t, "%s  %s%s" % (sp[:30], o["mode"], " flip" if o["flip"] else ""), (4, 184), cv2.FONT_HERSHEY_SIMPLEX, 0.42, (255, 255, 255), 1); tiles.append(t)
    except Exception as e: res[sp] = {"error": repr(e)}
json.dump(res, open(os.path.join(O, "textures_fix.json"), "w"), indent=1)
for s in range(0, len(tiles), 20):
    tt = tiles[s:s + 20] + [np.full((190, 600, 3), 40, np.uint8)] * (-len(tiles[s:s + 20]) % 2)
    cv2.imwrite(os.path.join(O, "fixqa_%02d.png" % (s // 20)), np.vstack([np.hstack(tt[i:i + 2]) for i in range(0, len(tt), 2)]))
print(len(res), "re-made;", [k for k, v in res.items() if "error" in v])
