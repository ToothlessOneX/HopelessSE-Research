# render_plan.py - picture of the seabed plan on one face, with Hopeless Water's real sea and lakes (saved tool).
# usage: python3 render_plan.py <prefix> <n> <innerR> <outerR> <out.png>
import sys, numpy as np
from PIL import Image, ImageDraw
p, n, inner, outer, out = sys.argv[1], int(sys.argv[2]), float(sys.argv[3]), float(sys.argv[4]), sys.argv[5]
h = np.fromfile(p + "_h.bin", "<f4").reshape(n, n); c = np.fromfile(p + "_class.bin", np.uint8).reshape(n, n)
lv = np.fromfile(p + "_level.bin", "<f4").reshape(n, n); kind = np.fromfile(p + "_kind.bin", np.uint8).reshape(n, n)
ground = inner + h * (outer - inner); depth = np.where(np.isnan(lv), -1, lv - ground); wet = depth > 0
g = np.clip((ground - inner) / (outer - inner) * 2.5, 0, 1)[..., None]
img = (np.array([96, 120, 70]) * (1 - g) + np.array([200, 190, 170]) * g).astype(np.uint8)
dd = np.clip(depth / 300, 0, 1)[..., None]
sea = (np.array([70, 140, 175]) * (1 - dd) + np.array([12, 30, 70]) * dd).astype(np.uint8); lake = (np.array([90, 150, 190]) * (1 - dd) + np.array([30, 60, 110]) * dd).astype(np.uint8)
img[wet & (kind == 2)] = sea[wet & (kind == 2)]; img[wet & (kind == 3)] = lake[wet & (kind == 3)]
col = {1: (90, 220, 70), 2: (230, 150, 30), 3: (225, 210, 150), 4: (150, 110, 80), 7: (255, 255, 255), 8: (120, 120, 140), 9: (120, 160, 60)}
for k, v in col.items():
    m = c == k
    if k == 3: m = m & (depth < 60)                          # sand shown only to 60 m, so the deep sea stays readable
    img[m] = v
best, bx, by = -1, 0, 0
kk = (c == 2).astype(np.int32) * 8 + (c == 1) + ((c == 7) | (c == 8)).astype(np.int32) * 40; S = np.cumsum(np.cumsum(np.pad(kk, ((1, 0), (1, 0))), 0), 1)
for y in range(0, n - 256, 16):
    for x in range(0, n - 256, 16):
        v = S[y + 256, x + 256] - S[y, x + 256] - S[y + 256, x] + S[y, x]
        if v > best: best, bx, by = v, x, y
full = Image.fromarray(img).resize((768, 768), Image.NEAREST); dr = ImageDraw.Draw(full); s = 768 / n
dr.rectangle([bx * s, by * s, (bx + 256) * s, (by + 256) * s], outline=(255, 0, 0), width=2)
zoom = Image.fromarray(img[by:by + 256, bx:bx + 256]).resize((768, 768), Image.NEAREST)
sheet = Image.new("RGB", (1556, 920), (24, 24, 28)); sheet.paste(full, (0, 0)); sheet.paste(zoom, (788, 0)); dr = ImageDraw.Draw(sheet); y = 778
for name, cc in (("seagrass (salt sea, flat, 0.5-31.5 m)", col[1]), ("kelp reef (salt sea, 8-70 deg, 2-40 m, water 5-24 C)", col[2]), ("seabed sand (flat sea floor; shown to 60 m)", col[3]), ("lake bed (fresh lakes)", col[4]), ("sand beach (water line, under 6 deg)", col[7]), ("shingle beach (water line, 6-20 deg)", col[8])):
    dr.rectangle([10, y, 30, y + 16], fill=cc); dr.text((38, y + 2), name, fill=(230, 230, 230)); y += 22
dr.text((788, 778), "EarthLike front face, Hopeless Water's manifest (sea 61,039.7 m, 2,301 lakes)", fill=(230, 230, 230))
dr.text((788, 800), "zoom: 256 x 256 texels at (%d,%d), about 46 m per texel" % (bx, by), fill=(230, 230, 230))
import os
if os.path.exists(p + "_temp.bin"):
    t = np.fromfile(p + "_temp.bin", "<f4").reshape(n, n)
    warm = (c == 0) & wet & (kind == 2) & (depth >= 2) & (depth <= 30) & (t > 20)
    z = np.zeros((n, n, 3), np.uint8); z[:] = img
    dr.text((10, 868 - 0), "", fill=(0, 0, 0))
sheet.save(out); print("zoom", bx, by)
