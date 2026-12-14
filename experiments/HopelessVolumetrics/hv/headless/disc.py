"""How white is the planet from orbit, measured the way the reference was.

WHY THIS FILE EXISTS, and it is the most expensive lesson in the harness.

The distance level-of-detail in the shader is driven by the PIXEL FOOTPRINT:

    pixAng = 2 / (projection._22 * resolution.y)
    foot   = midT * pixAng
    detail = saturate(1 - foot / (HV_TILE_METRES * 0.08))

So the render RESOLUTION is a physical parameter of the shader, not a quality
setting. Rendering the harness small does not give a smaller picture of the
same thing; it gives a DIFFERENT SKY, because every pixel covers more ground
and the detail fades out sooner.

Measured at 90 km, same build, same scene, only the resolution changing:

      256x144   0.0% of the frame brighter than the cleared sky
      512x288   0.5%
      960x540   6.3%
     1920x1080  8.8%

The first of those was reported as "the planet is nearly invisible from orbit"
and used to justify a whole line of investigation. It was an artefact of
testing at a seventh of the game's resolution. Nothing was wrong with the
planet.

So: render at the resolution the game runs at, and measure WITHIN THE DISC,
because the fraction of the FRAME that is bright depends on how much empty
space happens to be around the planet.
"""
import math
import numpy as np
from PIL import Image

# The Earth reference, measured from the satellite GIF David supplied: this
# fraction of the visible disc reads as white cloud.
EARTH_WHITE_DISC = 0.197

# The harness clears to this, so "brighter than the background" means brighter
# than the sum of it.
CLEAR_RGB = (0.05, 0.10, 0.22)


def disc_mask(w, h, shell_radius, camera_radius, fov_deg=70.0):
    """Which pixels the planet covers, from the geometry rather than from the
    image - so an empty render still reports the right denominator.

    PASS THE GROUND RADIUS, NOT THE SHELL. The shell is the raymarch's proxy
    geometry and it is sized from the top of the cloud stack plus a margin, so
    it GROWS when the stack gets taller. Masking with it made the denominator a
    function of how tall the clouds are, which is not a property of the planet
    and made two configurations incomparable: the same sky measured 0.514 white
    with a 1,540 m shell and 0.374 with a 12,222 m one, and most of that
    difference was limb being added to the denominator rather than cloud being
    removed from the numerator.

    The planet's visible disc is the planet. Callers pass ground radius."""
    if camera_radius <= shell_radius:
        return np.ones((h, w), dtype=bool)
    half = math.asin(shell_radius / camera_radius)
    rad = (math.tan(half) / math.tan(math.radians(fov_deg * 0.5))) * (h / 2.0)
    yy, xx = np.mgrid[0:h, 0:w]
    return np.hypot(xx - (w - 1) / 2.0, yy - (h - 1) / 2.0) <= rad


def whiteness(path, shell_radius, camera_radius, fov_deg=70.0, white=2.0):
    """Fraction of the DISC that reads as white cloud."""
    im = np.asarray(Image.open(path).convert("RGB")) / 255.0
    h, w, _ = im.shape
    d = disc_mask(w, h, shell_radius, camera_radius, fov_deg)
    lum = im.sum(-1)
    n = max(int(d.sum()), 1)
    return {
        "disc_fraction_of_frame": float(d.mean()),
        "lit_of_disc": float(((lum > sum(CLEAR_RGB) + 0.03) & d).sum()) / n,
        "white_of_disc": float(((lum > white) & d).sum()) / n,
        "earth_white_of_disc": EARTH_WHITE_DISC,
    }


if __name__ == "__main__":
    import sys
    a = dict(arg.split('=') for arg in sys.argv[1:] if '=' in arg)
    r = whiteness(a["img"], float(a["shell"]), float(a["cam"]))
    print("  disc covers %.1f%% of the frame" % (100 * r["disc_fraction_of_frame"]))
    print("  lit:   %.1f%% of the disc" % (100 * r["lit_of_disc"]))
    print("  WHITE: %.1f%% of the disc   (Earth reference %.1f%%)"
          % (100 * r["white_of_disc"], 100 * r["earth_white_of_disc"]))
