# fish_preview.py - GIF preview of BUILT fish models (.mwm read back by Keen's importer) with the SHIPPED textures (.dds, decoded by
# Pillow), moving with the same body wave as the game shader (render_patches.py fish branch: species row, key-colour phase and rate).
# One tile per species, camera scaled to the fish's length (shown on the tile), 3 fish each with different key colours, swimming past
# in place (the game moves them; this shows the body wave only). Tiles are joined into one GIF. (saved tool)
# usage: python3 fish_preview.py <mwm dir> <dds dir> <waves csv> <out.gif> <row> [row ...]
import sys, os, json, subprocess, numpy as np
from PIL import Image, ImageDraw
MD, TD, CSV, OUT = sys.argv[1:5]; rows = [int(a) for a in sys.argv[5:]]
here = os.path.dirname(os.path.abspath(__file__)); tmp = os.path.join(os.path.dirname(OUT) or ".", "_prev"); os.makedirs(tmp, exist_ok=True)
W = {int(l.split(",")[0]): l.split(",") for l in open(CSV) if l[:1].isdigit()}
FR, FPS, TW, TH = 48, 24, 400, 260
tiles = []
for row in rows:
    sp, L = W[row][1], float(W[row][2]); n = "HS_Fish_%03d" % row
    for k in ("cm", "ng", "am"):                                   # the renderer reads PNG/DDS through Pillow; decode the shipped DDS once
        Image.open(os.path.join(TD, n + "_%s.dds" % k)).save(os.path.join(tmp, n + "_%s.png" % k))
    t = lambda k: os.path.join(tmp, n + "_%s.png" % k)
    rng = np.random.default_rng(row)
    # three fish, staggered in depth, all swimming along +x (yaw so the model's -Z snout points +x), 1 L/s: placed per frame by the renderer?
    # render_patches places spots statically, so the camera tracks the school instead (the water and floor still show the motion)
    pose = int(W[row][9]) if len(W[row]) > 9 else 0                    # fish_waves.csv pose: flatfish on their side, seahorses upright
    spots = [["m", 0.0, (i - 1) * 0.6 * L, -1.5708, (0.5 + 0.25 * i + (0.6 if pose == 2 else 0)) * L, float(rng.random()), float((rng.random() - 0.5) * 0.3), pose] for i in range(3)]
    scene = {"models": {"m": os.path.join(MD, n + ".mwm")}, "textures": {"_body": [t("cm"), t("ng"), None], "_fins": [t("cm"), t("ng"), t("am")]},
             "spots": spots, "fishcsv": CSV, "depth": 3 * L, "fog": 12 * L, "floor": [0.32, 0.29, 0.22], "size": [TW, TH], "surface": False,
             "views": [{"name": "side", "cam": [0.2 * L, 0.9 * L, 2.6 * L], "tgt": [0, 0.75 * L, 0], "fov": 45, "frames": FR, "fps": FPS}]}
    sj = os.path.join(tmp, n + ".json"); json.dump(scene, open(sj, "w"))
    r = subprocess.run([sys.executable, os.path.join(here, "render_patches.py"), sj, os.path.join(tmp, n)], capture_output=True, text=True)
    if r.returncode: raise SystemExit(r.stdout[-500:] + r.stderr[-1500:])
    g = Image.open(os.path.join(tmp, n + "_side.gif")); fr = []
    for i in range(FR):
        g.seek(i); f = g.convert("RGB"); d = ImageDraw.Draw(f); d.rectangle([0, TH - 18, TW, TH], fill=(20, 20, 20))
        d.text((4, TH - 15), "%s  %.2f m  row %d" % (sp, L, row), fill=(255, 255, 255)); fr.append(f)
    tiles.append(fr); print(sp, "ok")
C = 2; R = (len(tiles) + C - 1) // C; out = []
for i in range(FR):
    im = Image.new("RGB", (C * TW, R * TH), (20, 20, 20))
    for k, fr in enumerate(tiles): im.paste(fr[i], ((k % C) * TW, (k // C) * TH))
    out.append(im.quantize(colors=200, method=Image.MEDIANCUT))
out[0].save(OUT, save_all=True, append_images=out[1:], duration=int(1000 / FPS), loop=0)
print("wrote", OUT, len(tiles), "species")
