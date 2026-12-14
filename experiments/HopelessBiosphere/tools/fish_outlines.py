# fish_outlines.py - run fish_silhouette on the chosen picture of every species (drawings first) and write QA contact sheets.
# usage: python3 fish_outlines.py <research dir> <out dir>      (saved tool)
import sys, os, json, cv2, numpy as np, warnings; warnings.filterwarnings("ignore")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import fish_silhouette as fs
R, O = sys.argv[1], sys.argv[2]; os.makedirs(O, exist_ok=True)
pick = json.load(open(f"{R}/fish_pics_pick.json")); old = json.load(open(f"{R}/fish_pics.json")); P = f"{R}/fishbase/pics"
have = {f.lower(): f for f in os.listdir(P)}; res = {}; tiles = []
for n in sorted(pick):
    f = have.get(pick[n][0].lower()) or have.get(old[n].lower())
    if not f: res[n] = {"error": "no picture"}; continue
    try:
        r, im, m, b, fi = fs.run(f"{P}/{f}", f"{O}/{n.replace(' ', '_')}")
        r["kind"] = pick[n][1] if have.get(pick[n][0].lower()) == f else "morphmet pic"; res[n] = r
        v = im.copy(); v[fi > 0] = (0.45 * v[fi > 0] + np.array([0, 0, 140])).astype(np.uint8); v[b > 0] = (0.45 * v[b > 0] + np.array([140, 70, 0])).astype(np.uint8)
        v = cv2.resize(v, (320, max(1, int(v.shape[0] * 320 / v.shape[1])))); v = cv2.copyMakeBorder(v[:200], 0, max(0, 220 - min(200, v.shape[0])), 0, 0, cv2.BORDER_CONSTANT, value=(255, 255, 255))
        cv2.putText(v, n[:34], (4, 214), cv2.FONT_HERSHEY_SIMPLEX, 0.42, (0, 0, 0), 1); tiles.append(v[:220])
    except Exception as e: res[n] = {"error": str(e)}
json.dump(res, open(f"{O}/outlines.json", "w"))
for s in range(0, len(tiles), 30):
    t = tiles[s:s + 30] + [np.full((220, 320, 3), 255, np.uint8)] * (-len(tiles[s:s + 30]) % 5)
    cv2.imwrite(f"{O}/sheet_{s // 30:02d}.png", np.vstack([np.hstack(t[i:i + 5]) for i in range(0, len(t), 5)]))
print(len(res), "species;", sum(1 for v in res.values() if "error" in v), "errors:", [k for k, v in res.items() if "error" in v])
