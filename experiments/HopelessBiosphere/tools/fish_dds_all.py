# fish_dds_all.py - convert every species' texture PNGs (fish_textures_all / fish_texture_fix output, named by species) to the game's
# DDS (fish_dds.py) named by model row: <out>/HS_Fish_<row>_cm/_ng/_am.dds. Writes <out>/dds_log.txt. (saved tool)
# usage: python3 fish_dds_all.py <texture png dir> <waves csv> <out dir> [--jobs=2] [--maxs=256]
import sys, os
from multiprocessing import Pool
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import fish_dds as D
T, CSV, O = sys.argv[1:4]; os.makedirs(O, exist_ok=True); J = int(next((a[7:] for a in sys.argv if a.startswith("--jobs=")), "2"))
MAXS = int(next((a[7:] for a in sys.argv if a.startswith("--maxs=")), "256"))   # GAME CHOICE: 256 px along the fish; the colour comes from a
def cap(img):                                                                    # 24 x 8 measured grid, so 512 px carried no more detail (121 MB -> ~30 MB)
    import numpy as np; from PIL import Image
    h, w = img.shape[:2]; k = max(1, max(h, w) // MAXS)
    if k == 1: return img
    return img.reshape(h // k, k, w // k, k, -1).mean((1, 3)) if img.ndim == 3 else img
def one(r):
    idx, sp = int(r[0]), r[1]; src = os.path.join(T, sp.replace(" ", "_")); dst = os.path.join(O, "HS_Fish_%03d" % idx)
    if not os.path.exists(src + "_cm.png"): return "%03d %s: no texture" % (idx, sp)
    D.write_dds(dst + "_cm.dds", cap(D.load(src + "_cm.png", "RGBA")), "cm")
    D.write_dds(dst + "_ng.dds", cap(D.load(src + "_ng.png", "RGBA")), "ng")
    D.write_dds(dst + "_am.dds", cap(D.load(src + "_am.png", "L")), "bc4")
    # probe: read the DDS back (Pillow decodes BC7/BC4) and compare the mean colour with the source PNG
    import numpy as np; from PIL import Image
    a = np.asarray(Image.open(src + "_cm.png").convert("RGB"), np.float32).mean((0, 1)); b = np.asarray(Image.open(dst + "_cm.dds").convert("RGB"), np.float32).mean((0, 1))
    if np.abs(a - b).max() > 6: return "%03d %s: FAIL readback colour %s vs %s" % (idx, sp, b.round(1), a.round(1))
    return "%03d %s: ok" % (idx, sp)
rows = [l.split(",") for l in open(CSV) if l[:1].isdigit()]
with Pool(J) as p: res = p.map(one, rows)
open(os.path.join(O, "dds_log.txt"), "w").write("\n".join(res) + "\n")
print(sum(r.endswith("ok") for r in res), "species converted;", [r for r in res if not r.endswith("ok")])
