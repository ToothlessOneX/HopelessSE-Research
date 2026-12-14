"""The harness can tell night from noon.

It could not, until today, and the failure was silent in the worst way: every
frame came back at about the same mean luminance whatever the sun was doing,
so "it looks the same at night" was a measurement the harness was incapable of
contradicting.

THE CAUSE WAS THE SUN, and the measurement says so. It was built against the
WORLD Y axis, which is harmless for as long as the camera is nailed to the
north pole, where the local up IS +Y. The camera can now stand anywhere, and
at 16.6 N a sun asked for 12 degrees BELOW the horizon came out 57 degrees
above it. The harness was rendering daylight and labelling it night.

The eye-adaptation clamp below is a SECOND fault and a smaller one, recorded
honestly because it was first blamed for the whole thing: engine_exposure_log2
handed the raw frame average to CalculateExposure with no bound, where the
engine clamps its adaptation to
[2^MinEyeAdaptationLogBrightness, 2^MaxEyeAdaptationLogBrightness] = [0.5, 4.0],
traced out of MyPostprocessSettings. Removing the clamp again brightens a
night frame by about 2.1 times - from 0.078 to 0.167 - which is a real
fidelity error and is NOT the difference between night and noon.

Run with --prove to re-demonstrate change-sensitivity by removing the clamp.
"""
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
os.environ.setdefault("HV_SPLICED", "/tmp/spliced.hlsl")
import numpy as np
from PIL import Image
import splice, post

VIEW = dict(cam_alt=6000.0, pitch_deg=-2.0, w=960, h=544, t=1.0,
            lat_deg=16.6, lon_deg=-164.4, tonemap=True)
DARKER_THAN = 0.5      # night must be at most half as bright as day


def frame(elev, tag):
    import render_clouds
    f = "/tmp/hv/headless/out/night_%s.png" % tag
    render_clouds.render(sun_elev_deg=elev, out=f, **VIEW)
    return float(np.asarray(Image.open(f).convert("L"),
                            dtype=np.float64).mean() / 255.0)


if __name__ == "__main__":
    ok = True

    # The clamp, tested directly - no render needed and no ambiguity.
    dark = np.full((8, 8, 3), 0.01, dtype=np.float32)
    clamped = post.engine_exposure_log2(dark)
    loose = post.engine_exposure_log2(dark, clamp_adaptation=False)
    good = clamped < loose - 1.0
    ok = ok and good
    print("  %s  a dark frame is not adapted back to noon: exposure %+.2f "
          "clamped against %+.2f unclamped" % ("PASS" if good else "FAIL",
                                               clamped, loose))
    good = abs(2.0 ** post.MIN_ADAPT_LOG - 0.5) < 1e-9 \
        and abs(2.0 ** post.MAX_ADAPT_LOG - 4.0) < 1e-9
    ok = ok and good
    print("  %s  and the bounds are the game's own: [%.2f, %.2f] from "
          "MyPostprocessSettings" % ("PASS" if good else "FAIL",
                                     2.0 ** post.MIN_ADAPT_LOG,
                                     2.0 ** post.MAX_ADAPT_LOG))

    splice.build(emit_args="60000 32 24 11 0.7 continental 0.0070 0.55".split())
    day = frame(38.0, "day")
    night = frame(-12.0, "night")
    good = night < DARKER_THAN * day
    ok = ok and good
    print("  %s  night is dark: mean %.4f against daylight's %.4f (%.0f%% of it)"
          % ("PASS" if good else "FAIL", night, day, 100.0 * night / day))

    if "--prove" in sys.argv:
        # Without the clamp the same night frame comes back at daylight.
        import render_clouds
        hdr = render_clouds.render(sun_elev_deg=-12.0,
                                   out="/tmp/hv/headless/out/night_prove.png",
                                   **dict(VIEW, tonemap=False))
        e_off = post.engine_exposure_log2(hdr[..., :3], clamp_adaptation=False)
        lifted = np.asarray(post.tonemap(np.ascontiguousarray(hdr[..., :3]),
                                         exposure_log2=e_off),
                            dtype=np.float64)
        if lifted.max() > 1.5:          # already 0..255
            lifted = lifted / 255.0
        m = float((lifted[..., 0] * 0.2126 + lifted[..., 1] * 0.7152
                   + lifted[..., 2] * 0.0722).mean())
        broke = m > 1.8 * night
        ok = ok and broke
        print("  %s  removing the clamp brightens the SAME night frame "
              "%.1fx, to %.4f - a real error, and not the whole one"
              % ("PASS" if broke else "FAIL - NOT CHANGE-SENSITIVE",
                 m / max(night, 1e-9), m))

    raise SystemExit(0 if ok else 1)
