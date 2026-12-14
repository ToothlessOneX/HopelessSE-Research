# fish_textures_all.py - textures for every species: try its colour photo candidates (research/fish_colour_pics.json: Randall's tank
# photos, aquarium, public aquarium, photo, underwater, colour drawing, in that order), measure how well each photo's outline matches the
# model's outline (the drawing the model was built from): depth/length ratio and fill of the body; take the best; write the texture and
# a QA sheet (photo with its measured outline | our texture) so every species is checked by eye. (saved tool)
# usage: python3 fish_textures_all.py <research dir> <outlines dir> <out dir> [species ...]
import sys, os, json, numpy as np, cv2, warnings; warnings.filterwarnings("ignore")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import fish_silhouette as fs, fish_texture as ft
R, OL, O = sys.argv[1:4]; only = [a for a in sys.argv[4:] if not a.startswith("--")]; os.makedirs(O, exist_ok=True)
shard = next((a[8:] for a in sys.argv if a.startswith("--shard=")), "0/1"); SI, SN = map(int, shard.split("/"))
fs.MAXW = 480
cand = json.load(open(f"{R}/fish_colour_pics.json")); P = f"{R}/fishbase/pics"; have = {f.lower(): f for f in os.listdir(P)}
def depth_ratio(prof):
    pr = np.array(prof); return float(np.max(pr[:, 2] - pr[:, 1]))
res = {}; tiles = []
for ii, n in enumerate(sorted(cand)):
    if only and n not in only: continue
    if ii % SN != SI: continue
    fs._CACHE.clear()
    pre = os.path.join(OL, n.replace(" ", "_"))
    if not os.path.exists(pre + "_sil.json"): res[n] = {"error": "no model outline"}; continue
    S = json.load(open(pre + "_sil.json")); want = depth_ratio(S["profile"]) / S["len_px"]
    best = None
    for pic, kind in cand[n]:
        f = have.get(pic.lower())
        if not f: continue
        try:
            r, im, m, body, fins = fs.run(os.path.join(P, f), os.path.join(O, "_tmp"))
            got = depth_ratio(r["profile"]) / r["len_px"]
            grey = float(np.std(im.astype(np.float32), axis=2).mean()) < 4             # a black-and-white picture carries no colour
            score = abs(np.log(max(got, 1e-3) / want)) + (5 if grey else 0) + (0 if r["len_px"] > 0.5 * im.shape[1] else 1)
            if best is None or score < best[0]: best = (score, f, kind, got)
        except Exception as e: continue
    if best is None: res[n] = {"error": "no usable colour photo"}; continue
    score, f, kind, got = best
    try:
        grid, fin, meta = ft.sample(os.path.join(P, f), O)
        out = os.path.join(O, n.replace(" ", "_")); rgb = ft.paint(grid, fin, pre, out)
        json.dump({"species": n, **meta, "kind": kind, "score": score, "grid_lab": grid.round(1).tolist(), "fin_lab": fin.round(1).tolist()}, open(out + "_grid.json", "w"))
        res[n] = {"photo": f, "kind": kind, "score": round(score, 3), "depth_ratio_photo": round(got, 3), "depth_ratio_model": round(want, 3)}
        r, im, m, body, fins = fs.run(os.path.join(P, f), os.path.join(O, "_tmp"))
        v = im.copy(); edge = cv2.morphologyEx(body, cv2.MORPH_GRADIENT, np.ones((3, 3), np.uint8)); v[edge > 0] = (0, 255, 255)
        a = cv2.resize(v, (300, max(1, int(v.shape[0] * 300 / v.shape[1]))))[:170]
        b = cv2.cvtColor(rgb, cv2.COLOR_RGB2BGR); am = cv2.imread(out + "_am.png", 0); body_m = np.zeros(b.shape[:2], np.uint8)
        b = cv2.resize(b, (300, max(1, int(b.shape[0] * 300 / b.shape[1]))))[:170]
        t = np.full((190, 600, 3), 40, np.uint8); t[:a.shape[0], :300] = a; t[:b.shape[0], 300:300 + b.shape[1]] = b
        cv2.putText(t, "%s  %s  %.2f" % (n[:30], kind[:10], score), (4, 184), cv2.FONT_HERSHEY_SIMPLEX, 0.42, (255, 255, 255), 1); tiles.append(t)
    except Exception as e: res[n] = {"error": str(e)}
json.dump(res, open(os.path.join(O, "textures_%d.json" % SI), "w"), indent=1)
for s in range(0, len(tiles), 20):
    tt = tiles[s:s + 20] + [np.full((190, 600, 3), 40, np.uint8)] * (-len(tiles[s:s + 20]) % 2)
    cv2.imwrite(os.path.join(O, "qa_%d_%02d.png" % (SI, s // 20)), np.vstack([np.hstack(tt[i:i + 2]) for i in range(0, len(tt), 2)]))
print(len(res), "species;", sum(1 for v in res.values() if "error" in v), "without texture:", [k for k, v in res.items() if "error" in v][:20])
