# render_forestmap.py (HopelessBiosphere, 2026-11-02) - Keen's tree map and ours side by side, whole planet (Water's lat/lon: lat asin(y),
# lon atan2(x, -z)), from the face rasters (Keen's: the _mat.png green channel; ours: Tests/ForestMapCheck.exe output, the plugin's own
# Core code). Face directions as measured from the game (Core/ForestPlan.Dir). (saved tool)
# usage: python3 render_forestmap.py <dir with <face>_green.raw> <ours prefix> <out.png>
import sys, numpy as np
from PIL import Image, ImageDraw
K, O, OUT = sys.argv[1:4]; FACES = ["front", "back", "left", "right", "up", "down"]; res = 2048; W, H = 1600, 800
u = (np.arange(res) + 0.5) / res * 2 - 1; U, V = np.meshgrid(u, u)
def d(f):
    o = np.ones_like(U); return {0: (-U, -V, -o), 1: (U, -V, o), 2: (o, -V, -U), 3: (-o, -V, U), 4: (-U, o, -V), 5: (U, -o, -V)}[f]
COL = {85: (222, 208, 160), 113: (150, 170, 80), 141: (60, 120, 50), 198: (20, 70, 30)}
def paint(get, wet=None):
    img = np.full((H, W, 3), 40, np.uint8)
    for f in range(6):
        x, y, z = d(f); l = np.sqrt(x * x + y * y + z * z); lat = np.arcsin(y / l); lon = np.arctan2(x / l, -z / l)
        r = ((0.5 - lat / np.pi) * H).astype(int).clip(0, H - 1); c = ((lon + np.pi) / (2 * np.pi) * W).astype(int).clip(0, W - 1)
        g = get(f); col = np.zeros(g.shape + (3,), np.uint8) + 120
        for v, cc in COL.items(): col[g == v] = cc
        col[(g == 140) | (g == 142)] = COL[141]; col[g == 114] = COL[113]
        if wet is not None: col[wet(f) == 1] = (70, 110, 170)
        img[r.ravel(), c.ravel()] = col.reshape(-1, 3)
    return img
WET = lambda f: np.fromfile("%s_%s_water.raw" % (O, FACES[f]), np.uint8).reshape(res, res)
k = paint(lambda f: np.fromfile("%s/%s_green.raw" % (K, FACES[f]), np.uint8).reshape(res, res), WET)
o = paint(lambda f: np.fromfile("%s_%s_ours.raw" % (O, FACES[f]), np.uint8).reshape(res, res), WET)
full = Image.new("RGB", (W, 2 * H + 90), (255, 255, 255)); full.paste(Image.fromarray(k), (0, 30)); full.paste(Image.fromarray(o), (0, H + 60))
dr = ImageDraw.Draw(full); dr.text((8, 8), "Keen's tree map (EarthLike)", fill=(0, 0, 0)); dr.text((8, H + 38), "Ours: from the land biomes (Hopeless Water's climate)", fill=(0, 0, 0))
for i, (n, v) in enumerate([("no trees", 85), ("forest edge", 113), ("forest", 141), ("dense forest", 198)]):
    dr.rectangle([700 + i * 200, 2 * H + 66, 720 + i * 200, 2 * H + 84], fill=COL[v]); dr.text((726 + i * 200, 2 * H + 70), n, fill=(0, 0, 0))
dr.text((8, 2 * H + 70), "blue: sea and lakes (Hopeless Water); grey: not a tree value", fill=(0, 0, 0)); full.save(OUT); print("wrote", OUT)
