"""The march's sampling, measured two ways: stipple in a still, and shimmer.

WHY BOTH. Pixel-scale residual alone can be improved by deleting the cloud -
a frame with no small cumulus in it has no stipple either, and during this
work a change that removed 82 percent of the distant cloud scored as the best
result on that metric. So the stipple bound is paired with a floor on how much
cloud must still be lit, and with a shimmer test that no amount of blurring
can fake: the frame is rendered twice with the camera 1 m apart, which at
2600 m altitude is a fraction of a pixel of parallax on anything past a
kilometre. Whatever moves is instability.

Run with --prove to re-demonstrate that these bounds are change-sensitive, by
putting HV_GRAZE_FLOOR back to the 0.05 it used to be hardcoded at.
"""
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
os.environ.setdefault("HV_SPLICED", "/tmp/spliced.hlsl")
import numpy as np
from PIL import Image
import splice

RESID_MAX = 0.0340     # measured 0.03232 at the shipped default
SHIMMER_MAX = 0.0035   # measured 0.00321
LIT_MIN = 48.0         # per cent of the frame lit; measured 49.78


def _resid(a):
    k = np.ones((3, 3)) / 9.0
    p = np.pad(a, 1, mode="edge")
    b = sum(p[i:i + a.shape[0], j:j + a.shape[1]] * k[i, j]
            for i in range(3) for j in range(3))
    return float(np.sqrt(((a - b) ** 2).mean()))


def run(floor=None):
    splice.build(overrides=({"HV_GRAZE_FLOOR": floor} if floor else None))
    if floor:
        splice.assert_effective("/tmp/spliced.hlsl", HV_GRAZE_FLOOR=floor)
    import render_clouds
    f = []
    for alt in (2600.0, 2601.0):
        o = "/tmp/hv/headless/out/march_%g.png" % alt
        render_clouds.render(cam_alt=alt, pitch_deg=-14.0, w=1920, h=1080,
                             out=o, tonemap=True)
        f.append(np.asarray(Image.open(o).convert("L"), dtype=np.float64) / 255.0)
    return _resid(f[0]), float(np.abs(f[0] - f[1]).mean()), (f[0] > 120 / 255.0).mean() * 100


if __name__ == "__main__":
    r, sh, lit = run()
    ok = r <= RESID_MAX and sh <= SHIMMER_MAX and lit >= LIT_MIN
    print("  %s  stipple %.5f (max %.4f)  shimmer %.5f (max %.4f)  lit %.2f%% (min %.1f)"
          % ("PASS" if ok else "FAIL", r, RESID_MAX, sh, SHIMMER_MAX, lit, LIT_MIN))
    if "--prove" in sys.argv:
        br, bsh, blit = run("0.05")
        broke = br > RESID_MAX or bsh > SHIMMER_MAX
        print("  %s  with HV_GRAZE_FLOOR back at 0.05: stipple %.5f, shimmer %.5f"
              % ("PASS" if broke else "FAIL - THE CHECK IS NOT CHANGE-SENSITIVE",
                 br, bsh))
        ok = ok and broke
    raise SystemExit(0 if ok else 1)
