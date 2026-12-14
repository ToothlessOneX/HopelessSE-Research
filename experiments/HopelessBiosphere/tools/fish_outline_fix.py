# fish_outline_fix.py - re-measure the model outlines the QA review rejected (research/fish_outline_overrides.json). Per species:
#   {"pic": FishBase picture file, "rect": [x0,y0,x1,y1] crop as fractions, "flip": snout on the right -> mirror, "rot": degrees to
#    turn the crop so the fish lies level (positive = counter-clockwise), "mode": "auto" | "drawing" | "photo" | "poly" | "borrow",
#    "poly": outline drawn by eye (fractions of the CROP, after flip/rot), "from": species to borrow the outline from, "body_poly": the body drawn by eye where the fin split fails, "why": text}
# auto/drawing/photo: fish_silhouette on the prepared crop. poly: the crop is blanked to white outside the drawn outline, then measured
# as a drawing. borrow: a straight outline of a close relative is copied (GAME CHOICE, for curled or missing pictures).
# Writes the outline files over research/fish_outlines/<Species>_* and a QA sheet outfix_NN.png. (saved tool)
# usage: python3 fish_outline_fix.py <research> <outlines> <qa dir> [species ...]
import sys, os, json, shutil, numpy as np, cv2, warnings; warnings.filterwarnings("ignore")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import fish_silhouette as fs
from PIL import Image
R, OL, Q = sys.argv[1:4]; only = sys.argv[4:]; os.makedirs(Q, exist_ok=True)
ov = json.load(open(f"{R}/fish_outline_overrides.json")); P = f"{R}/fishbase/pics"; have = {f.lower(): f for f in os.listdir(P)}
tmp = os.path.join(Q, "_prep"); os.makedirs(tmp, exist_ok=True)
def prep(sp, o):
    pi = Image.open(os.path.join(P, have[o["pic"].lower()])).convert("RGBA"); bg = Image.new("RGBA", pi.size, (255, 255, 255, 255)); bg.alpha_composite(pi)
    im = np.array(bg.convert("RGB")); h, w = im.shape[:2]
    if o.get("rect"): x0, y0, x1, y1 = o["rect"]; im = im[int(y0 * h):int(y1 * h), int(x0 * w):int(x1 * w)]
    if o.get("flip"): im = im[:, ::-1]
    if o.get("rot"):
        h, w = im.shape[:2]; M = cv2.getRotationMatrix2D((w / 2, h / 2), o["rot"], 1.0)
        im = cv2.warpAffine(np.ascontiguousarray(im), M, (w, h), borderMode=cv2.BORDER_REPLICATE)
    if o.get("mode") == "poly":
        h, w = im.shape[:2]; m = np.zeros((h, w), np.uint8)
        cv2.fillPoly(m, [np.round(np.array(o["poly"]) * [w - 1, h - 1]).astype(np.int32)], 255); im = im.copy(); im[m == 0] = 255
    p = os.path.join(tmp, sp.replace(" ", "_") + ".png"); Image.fromarray(np.ascontiguousarray(im)).save(p); return p
tiles = []; res = {}
for sp, o in sorted(ov.items()):
    if only and sp not in only: continue
    out = os.path.join(OL, sp.replace(" ", "_"))
    try:
        if o["mode"] == "borrow":
            src = os.path.join(OL, o["from"].replace(" ", "_"))
            for suf in ("_mask.png", "_body.png", "_fins.png"): shutil.copy(src + suf, out + suf)
            S = json.load(open(src + "_sil.json")); S["borrowed_from"] = o["from"]; S["why"] = o.get("why", ""); json.dump(S, open(out + "_sil.json", "w"))
            im = cv2.imread(out + "_mask.png"); body = cv2.imread(out + "_body.png", 0)
        else:
            p = prep(sp, o); d = {"auto": "auto", "drawing": "yes", "photo": "no", "poly": "yes"}[o["mode"]]
            fs._CACHE.clear(); r, im, m, body, fins = fs.run(p, out, d)
            S = json.load(open(out + "_sil.json")); S["override"] = o
            if o.get("body_poly"):                  # body drawn by eye (fractions of the prepared crop) where the fin split fails (Mola)
                h, w = m.shape; bp = np.zeros((h, w), np.uint8)
                cv2.fillPoly(bp, [np.round(np.array(o["body_poly"]) * [w - 1, h - 1]).astype(np.int32)], 255)
                body = cv2.bitwise_and(m, bp); fins = cv2.subtract(m, body)
                x0, L = S["x0"], S["len_px"]; pr = S["profile"]; last = 0.0
                for row in pr:
                    c = np.nonzero(body[:, int(round(x0 + row[0] * (L - 1)))])[0]
                    if len(c): row[1], row[2] = float(c.min()), float(c.max()); last = row[0]
                S["caudal_t"] = last; cv2.imwrite(out + "_body.png", body); cv2.imwrite(out + "_fins.png", fins)
            json.dump(S, open(out + "_sil.json", "w"))
        res[sp] = "ok"
        v = im.copy(); e = cv2.morphologyEx(body, cv2.MORPH_GRADIENT, np.ones((3, 3), np.uint8)); v[e > 0] = (0, 255, 255)
        mk = cv2.imread(out + "_mask.png", 0); f = cv2.imread(out + "_fins.png", 0); v[(mk > 0) & (f > 0) & (e == 0)] = (v[(mk > 0) & (f > 0) & (e == 0)] * 0.5 + np.array([0, 128, 0])).astype(np.uint8)
        v = cv2.resize(v, (360, max(1, int(v.shape[0] * 360 / v.shape[1]))))[:200]
        t = np.full((220, 360, 3), 40, np.uint8); t[:v.shape[0]] = v; cv2.putText(t, "%s  %s" % (sp[:30], o["mode"]), (4, 214), cv2.FONT_HERSHEY_SIMPLEX, 0.42, (255, 255, 255), 1); tiles.append(t)
    except Exception as e: res[sp] = "FAIL " + repr(e)
for s in range(0, len(tiles), 15):
    tt = tiles[s:s + 15] + [np.full((220, 360, 3), 40, np.uint8)] * (-len(tiles[s:s + 15]) % 3)
    cv2.imwrite(os.path.join(Q, "outfix_%02d.png" % (s // 15)), np.vstack([np.hstack(tt[i:i + 3]) for i in range(0, len(tt), 3)]))
print(sum(v == "ok" for v in res.values()), "outlines re-made;", {k: v for k, v in res.items() if v != "ok"})
