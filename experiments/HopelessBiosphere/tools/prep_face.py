# prep_face.py - normalised height and slope (deg) of one planet heightmap face, for PlanPreview (saved tool).
# Height value / 65535 is the game's normalised height (0 = lowest hill, 1 = highest). Slope from the height gradient.
# usage: python3 prep_face.py <face.png> <face_mat.png> <radius m> <hillMin> <hillMax> <out prefix>
import sys, math, numpy as np
from PIL import Image
f, fm, R, hmin, hmax, out = sys.argv[1], sys.argv[2], float(sys.argv[3]), float(sys.argv[4]), float(sys.argv[5]), sys.argv[6]
h = np.asarray(Image.open(f), dtype=np.float32) / 65535.0
n = h.shape[0]; rng = (hmax - hmin) * R; px = (math.pi / 2 * R) / n          # metres per pixel along the face (face spans 90 deg)
gy, gx = np.gradient(h * rng, px)
slope = np.degrees(np.arctan(np.hypot(gx, gy))).astype(np.float32)
red = np.asarray(Image.open(fm).convert("RGB"))[..., 0]
h.astype("<f4").tofile(out + "_h.bin"); slope.astype("<f4").tofile(out + "_s.bin"); red.astype(np.uint8).tofile(out + "_red.bin")
print(n, "px; range %.0f m; %.1f m/px; slope median %.1f p99 %.1f deg" % (rng, px, np.median(slope), np.percentile(slope, 99)))
