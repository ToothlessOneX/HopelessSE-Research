"""
Two new archetypes for Procedural Systems, written against gen_planet_maps.py's
own idiom: a function of unit-sphere direction vectors and a seed, evaluated in
strips, seamless by construction because nothing is ever computed per face.

TERMINATOR  a tidally locked world -- scorched fractured day side, an ice cap
            over the night side, and a band of meltwater relief between them.
            The star sits on +X by construction, so s = p.x is the cosine of
            the angle from the substellar point. This is the only archetype in
            the set whose features are a function of LONGITUDE rather than
            latitude, which is also why it needs its own material banding.

SPIRE       a stone forest -- thousands of thin needles and fins standing on a
            pavement, in dense stands with clearings between them. The needles
            come from sharpening a ridge field with a high power, which keeps
            only the crests and turns a connected ridge network into separate
            towers.
"""
import numpy as np

from . import gen_planet_maps as g
from .gen_planet_maps import Perlin3, fbm, ridged, warp


# ---------------------------------------------------------------------------
#  Cellular noise, because a stone forest is made of POINTS
# ---------------------------------------------------------------------------
#
# The first two attempts at Spire sharpened ridge fields, and both produced
# filaments rather than towers. That is not a tuning failure, it is what a
# ridge field IS: its crests are lines, so no amount of sharpening turns them
# into isolated objects. Multiplying two ridge fields does not fix it either,
# because two fields over the same warped domain crest along nearly the same
# curves.
#
# A cellular (Worley) distance field has isolated feature points by
# construction. One jittered point per lattice cell, distance to the nearest,
# and every local minimum is a separate tower.
#
# Implemented over the 27 neighbouring cells rather than with a spatial index
# so it stays a handful of vectorised array operations, which is what lets it
# run over a 2048-square face in strips like everything else here.

def _cell_hash(ix, iy, iz, seed):
    """Three independent [0,1) offsets per integer lattice cell."""
    h = (ix * 374761393 + iy * 668265263 + iz * 2147483647 + seed * 971)
    h = np.bitwise_and(h, 0x7fffffff).astype(np.int64)
    out = []
    for k in (1, 2, 3):
        v = (h * (1274126177 * k + 1) + 1013904223 * k)
        v = np.bitwise_and(v, 0x7fffffff)
        v = np.bitwise_xor(v, np.right_shift(v, 13))
        v = np.bitwise_and(v * 1274126177, 0x7fffffff)
        out.append(v.astype(np.float64) / 2147483647.0)
    return out


def worley_towers(p, freq, seed, radius, rim, hlo=0.40, hhi=1.0,
                  talus=0.0, shoulder=0.30):
    """
    A field of flat-topped towers standing on their own debris -- one per cell.

    THE PROFILE IS THE WHOLE POINT. A cone, however sharpened, hillshades as a
    dome: the eye reads slope, and a cone's slope changes smoothly from rim to
    tip. What reads as a TOWER is a flat top with a steep side, so the height is
    held at full value across the footprint and dropped over a rim instead of
    tapering across the whole radius.

    THE FIRST VERSION HAD NO TALUS AND IT WAS NOT A PLACE.

    Measured on the map that shipped: median tower width 147 metres -- three
    pixels at 2048 -- against 7.5 kilometres of relief from pavement to tip.
    That is twenty-five to one, not the six to one the gallery card promises,
    and at three pixels across the mesher has nothing to work with, so from a
    cockpit the world is a bed of nails rather than a forest. 11.7% of the
    surface stood over 75 degrees, and there was nowhere to land and nothing to
    walk on. [estimate] -- the 147 metres and the 11.7% were measured on maps
    that this function replaced, so no harness can produce them again. They are
    kept because they are why the code below looks the way it does, not as
    figures anybody should quote.

    For scale: the steepest of Keen's own worlds puts 0.2487% of itself over 75
    degrees, and that one is Pertam. [checked: claims_envelope]

    So a tower is now three pieces rather than two:

      the TOP      flat, out to `radius`, and wide enough to put a base on
      the WALL     the steep face, over `rim`
      the TALUS    an apron of fallen rock, over `talus`, carrying the bottom
                   `shoulder` of the height at a far gentler angle

    The apron is not decoration either. It is what a real butte has, it is what
    lets a rover reach the foot of the wall, and it converts the bottom third of
    every tower from a vertical face into ground.

    Each tower still gets its own height and its own radius from the hash of its
    own cell, because a forest of identical towers reads as a pattern rather
    than as geology.

    Returns the tower field, 0 on open ground.
    """
    x = p[..., 0] * freq
    y = p[..., 1] * freq
    z = p[..., 2] * freq
    xi = np.floor(x).astype(np.int64)
    yi = np.floor(y).astype(np.int64)
    zi = np.floor(z).astype(np.int64)

    def _ss(v):
        v = np.clip(v, 0.0, 1.0)
        return v * v * (3.0 - 2.0 * v)

    # EACH CELL IS SHAPED AND THEN COMBINED, rather than the nearest cell being
    # found and shaped once.
    #
    # Nearest-site-only is correct while a tower's profile falls to zero well
    # inside its own Voronoi cell, and that was true of the original because the
    # rim was a tenth of a cell. It is not true of an apron reaching nearly half
    # a cell: where two aprons meet at the cell boundary, the nearest-site form
    # switches from one tower's height to the other's IN ONE TEXEL, and since
    # every tower has its own height that is a straight vertical step running
    # along the boundary. They are visible in a hillshade as short straight
    # slivers between towers, and they are the same class of defect as
    # everything else this pass has removed.
    #
    # Taking the largest contribution instead lets aprons overlap and the taller
    # tower win, which is what two buttes sharing a debris slope actually do.
    out = np.zeros(x.shape)

    for dx in (-1, 0, 1):
        for dy in (-1, 0, 1):
            for dz in (-1, 0, 1):
                cx, cy, cz = xi + dx, yi + dy, zi + dz
                jx, jy, jz = _cell_hash(cx, cy, cz, seed)
                # Height and a radius multiplier, off the SAME two numbers
                # that jitter the position. NOT independent of it, which this
                # used to claim: bh reuses jx and br reuses jy, and jx and jy
                # are the x and y offsets three lines down -- so a tower's
                # height tracks how far it was nudged along x, and its width
                # tracks its y nudge. jz is not reused at all; it is only ever
                # the z offset. Invisible in the output because the jitter is
                # itself hash noise, but real, and two more hashes would cost
                # almost nothing if it ever mattered.
                bh = hlo + (hhi - hlo) * jx
                br = 0.62 + 0.76 * jy
                d = np.sqrt((x - (cx + jx)) ** 2 +
                            (y - (cy + jy)) ** 2 +
                            (z - (cz + jz)) ** 2) / br

                # 1 on the top, 0 at the foot of the wall.
                prof = 1.0 - _ss((d - radius) / max(rim, 1e-6))
                if talus > 0.0:
                    # 1 at the foot of the wall, 0 at the outer edge of the
                    # apron. The wall carries the upper (1 - shoulder) of the
                    # height and the apron the lower `shoulder`, and they meet
                    # at exactly `shoulder` with no step.
                    apron = 1.0 - _ss((d - (radius + rim)) / talus)
                    prof = shoulder * apron + (1.0 - shoulder) * prof

                out = np.maximum(out, prof * bh)

    return out


# ---------------------------------------------------------------------------
#  CUTS OF A KNOWN WIDTH
# ---------------------------------------------------------------------------
#
# A CRACK IS A DISTANCE, NOT A VALUE.
#
# Terminator's day side used to be cut by two crack networks written as
# Gaussians of a noise VALUE:
#
#     cracks = exp(-((g1 / 0.035) ** 2)) * 0.60 + exp(-((g2 / 0.028) ** 2)) * 0.34
#
# and that is a shaped charge. 0.035 is a width in the units of g1, and how far
# 0.035 of g1 reaches ACROSS THE GROUND depends entirely on how fast g1 happens
# to be changing there. Where the field crosses zero slowly the cut is a wide
# valley; where it crosses fast the same expression is a slot one or two texels
# across and kilometres deep. Two such networks crossing leave the rock between
# them standing as isolated pillars, which is what the world looked like from a
# cockpit: a pincushion with no ground to stand on.
#
# Measured on the maps that shipped before this rewrite, all six faces: p99
# slope 85.1 degrees, and 10.5% of the entire surface over 75 degrees. The left
# face alone was 22.7%. [estimate] -- those three figures describe maps this
# code replaced and cannot be re-measured. Kept as the reason for the ablation
# below, not as live data.
#
# Keen's own worlds never exceed 0.2487% over 75 degrees, which is what makes
# 10.5% the number it is. [checked: claims_envelope]
# Ablation is unambiguous: take the cracks out and the same world measures p99
# 25.0 degrees with NOTHING over 75. Every other term -- the rock, the ice
# dome, the crevasses, the meltwater channels -- was innocent.
#
# Widening the Gaussian does not fix it, and that was tried and measured first:
# at four times the width the p99 only fell from 86 to 81, because the tail of
# the slope distribution comes from the places where the field crosses zero
# FASTEST, and no constant in value units can reach them.
#
# So the cut is placed by distance instead. |f| / |grad f| is the first-order
# distance from a point to the zero set of f, in radians on the sphere, and a
# profile written against THAT has the same width everywhere by construction --
# which means its walls have the same slope everywhere, and that slope is a
# number this file can choose rather than a number the noise decides.
#
# The gradient is taken by finite difference along two tangents rather than
# analytically, because it has to work for a warped field as well, and because
# an epsilon of about one texel measures the slope the MAP will have rather
# than the slope the underlying function has in the limit.


def _tangents(p):
    """Two orthonormal vectors tangent to the sphere at each p."""
    a = np.zeros_like(p)
    a[..., 2] = 1.0
    alt = np.zeros_like(p)
    alt[..., 0] = 1.0
    a = np.where((np.abs(p[..., 2]) > 0.9)[..., None], alt, a)
    t1 = np.cross(p, a)
    t1 /= np.maximum(np.linalg.norm(t1, axis=-1, keepdims=True), 1e-12)
    t2 = np.cross(p, t1)
    t2 /= np.maximum(np.linalg.norm(t2, axis=-1, keepdims=True), 1e-12)
    return t1, t2


def _unit(v):
    return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-12)


def ridge_distance(f, p, eps=1.2e-3):
    """
    Distance in radians from each p to the zero set of the scalar field f.

    f is a callable taking unit vectors, so it can be any field including a
    warped one. Costs three evaluations of f.
    """
    v = f(p)
    t1, t2 = _tangents(p)
    d1 = (f(_unit(p + eps * t1)) - v) / eps
    d2 = (f(_unit(p + eps * t2)) - v) / eps
    return np.abs(v) / np.maximum(np.hypot(d1, d2), 1e-9)


def canyon(dist, half_width, floor=0.34):
    """
    1 inside the cut, 0 outside it, with a flat floor and a smooth wall.

    half_width is in radians, so on a sphere of any radius the cut is the same
    fraction of the circumference and the wall angle is fixed: the drop is
    depth * span * R and the run is (1 - floor) * half_width * R, and the R
    cancels. That is what makes the slope predictable before anything is
    generated, instead of measured afterwards and hoped about.

    The floor is not decoration. A V cut to the same depth has no ground at the
    bottom of it, so a canyon you can fly into is one you cannot land in.
    """
    u = np.clip(dist / max(half_width, 1e-9), 0.0, 1.0)
    t = np.clip((u - floor) / (1.0 - floor), 0.0, 1.0)
    return 1.0 - t * t * (3.0 - 2.0 * t)


# The raw range terminator() spans over the whole sphere, measured after
# generation. Height is normalised over that range before the definition's
# HillParams turn it into metres, so it is the conversion factor between a
# depth written here and the angle the ground actually makes.
TERMINATOR_RAW_RANGE = 0.83
TERMINATOR_HILL_SPAN = 0.22 - (-0.06)


def _depth_for(half_width, wall_deg, floor=0.34):
    """
    The cut depth, in raw units, whose wall stands at wall_deg.

    Writing the ANGLE and deriving the depth is the point. Depths were chosen
    by eye before, and by eye a number is either "deep enough to see" or not;
    nothing about it says what the ground will be like to walk on. The wall
    angle says exactly that, and it is the number the slope check measures.
    """
    return (np.tan(np.radians(wall_deg)) * (1.0 - floor) * half_width *
            TERMINATOR_RAW_RANGE / TERMINATOR_HILL_SPAN)


# ---------------------------------------------------------------------------
#  TERMINATOR
# ---------------------------------------------------------------------------

def terminator(p, seed):
    n = Perlin3(seed)
    s = p[..., 0]                       # +1 substellar, -1 antistellar

    q = warp(n, p * 1.25, 0.30, 0.9)

    # -- day side: baked rock, thermally fractured ------------------------
    #
    # Two crack networks at different scales crossing each other, which is what
    # makes thermal fracturing read as POLYGONAL rather than as a river system.
    # A single network gives dendritic valleys -- correct for water, wrong for
    # a surface that cracked because it was hot.
    rock = ridged(n, q, octaves=9, freq=1.0) * 0.34 \
         + fbm(n, q * 0.7 + 5.0, octaves=7, freq=1.0) * 0.22

    # The same two networks as before, at the same frequencies, so the pattern
    # on the ground is the reticulated one the gallery card shows. Only the CUT
    # changed -- and boost=False, because the extra octave at 2048 puts pixel-
    # scale wiggle into the centre line, and a profile drawn across a wiggling
    # line has a width that wiggles with it. That was measured: with the boost
    # left on, the distance form still left p99 at 78 degrees.
    f1 = lambda v: fbm(n, v * 3.1 + 61.0, octaves=3, freq=1.0, boost=False)
    f2 = lambda v: fbm(n, v * 5.7 + 23.0, octaves=3, freq=1.0, boost=False)

    c1 = canyon(ridge_distance(f1, p), 0.030)
    c2 = canyon(ridge_distance(f2, p), 0.016)
    # Combined so that a crossing is one canyon rather than two depths added.
    # 1-(1-a)(1-b) is smooth everywhere; max() would put a crease along every
    # place the two networks are equally deep.
    cracks = (c1 * _depth_for(0.030, 45.0) +
              (1.0 - c1) * c2 * _depth_for(0.016, 42.0))

    # -- night side: an ice sheet ------------------------------------------
    #
    # Thickest at the antistellar point, thinning towards the terminator. The
    # exponent puts the steepest part of that thinning near the edge, which is
    # what gives the ice a SCARP where it ends instead of a soft fade.
    dome = np.clip(-s, 0.0, 1.0) ** 0.55
    icetop = fbm(n, p * 1.1 + 17.0, octaves=6, freq=1.0, gain=0.42) * 0.06
    # Crevasse fields near the margin, where the sheet is moving fastest.
    # Narrow on purpose -- a crevasse IS narrow -- but narrow to a width now
    # rather than narrow to whatever the noise was doing.
    fcv = lambda v: fbm(n, v * 6.0 + 101.0, octaves=3, freq=1.0, boost=False)
    crevasse = (canyon(ridge_distance(fcv, p), 0.006, floor=0.20) *
                _depth_for(0.006, 50.0, floor=0.20))

    # -- the band: meltwater has run downhill here for a very long time -----
    fch = lambda v: fbm(n, warp(n, v * 1.25, 0.30, 0.9) * 1.9 + 91.0,
                        octaves=5, freq=1.0, boost=False)
    channels = canyon(ridge_distance(fch, p), 0.018) * _depth_for(0.018, 36.0)

    day   = np.clip((s - 0.06) / 0.26, 0.0, 1.0)
    night = np.clip((-s - 0.06) / 0.20, 0.0, 1.0)
    band  = np.clip(1.0 - day - night, 0.0, 1.0)

    h  = rock * (0.50 + 0.50 * day)     # relief is strongest in full daylight
    h -= cracks * day
    h -= channels * band
    h += (dome * 0.62 + icetop) * night
    h -= crevasse * night * (1.0 - dome)   # only near the margin
    return h


# ---------------------------------------------------------------------------
#  SPIRE
# ---------------------------------------------------------------------------

def spire(p, seed):
    """
    A stone forest at a scale a person can use.

    WHAT WAS WRONG WITH THE FIRST ONE
    #
    # It was drawn against the PIXEL and never against the player. The comment
    # that used to sit here reasoned carefully that 240 metres is five pixels at
    # 2048 and stopped there, as though the only question about a tower is
    # whether the map can resolve it. The map could. Measured on what shipped:
    # towers 147 metres wide against 7.5 kilometres of relief, twenty-five to
    # one, with 11.7% of the world standing over 75 degrees. You cannot land on
    # a 147 metre tower, you cannot walk between towers 400 metres apart with
    # kilometre walls on both sides, and at three pixels across the voxel
    # mesher renders them as shards. It photographed well from orbit and was
    # uninhabitable up close, which is the failure this whole pass is about.
    #
    # WHAT THE NUMBERS ARE NOW, on a 120 km world, 2048 per face, 46 m/pixel:
    #
    #   spacing        2.5 km      you can fly between them
    #   flat top       800 m       seventeen pixels; a base fits
    #   full footprint 1.9 km      top, wall and apron
    #   height         900 m       1.1 to 1 against the top, not 25 to 1
    #
    # THE FIRST TWO USED TO READ 2.1 km AND 510 m. Those are freq 28's numbers
    # and the code uses freq 24: by this file's own arithmetic below, 60000/24
    # is 2.5 km and the top is 2 x 0.16 x 2500 = 800 m. The inline comment on
    # t1 had it right and this table did not, which is how a table drifts --
    # the constant moved and the summary of it did not.
    #   wall           64 deg      steep, climbable at the corners
    #   talus          30 deg      driveable, and it reaches the wall's foot
    #
    # Real rock towers are close to this: Devils Tower is 264 m tall and 300 m
    # wide at the top. The six-to-one figure the gallery card quotes was never
    # what the map contained, and the card is being corrected to match.
    # Measured once, on maps or a build this replaced; no harness reproduces
    # it. [estimate]
    """
    n = Perlin3(seed)

    # Pavement. Long-wavelength swells only -- a few hundred metres of regional
    # relief so the world is not a billiard ball, but nothing that competes with
    # the towers for the height range. It used to be 0.50, which put THREE
    # KILOMETRES of rolling hills under a forest, so the forest read as texture
    # on a mountain range rather than as the subject.
    base = fbm(n, p * 1.1 + 3.0, octaves=7, freq=1.0) * 0.35

    # Towers. See worley_towers above for why this is cellular, why the profile
    # is a flat top with a steep wall, and why it now has an apron.
    #
    # Cell spacing is 60000/freq metres on a 60 km radius, so freq 24 puts the
    # big towers 2.5 km apart.
    #
    # radius + rim + talus wants to stay under about half a cell or the aprons
    # meet and there is no pavement left between them -- AND t3 already
    # exceeds that, at 0.22 + 0.14 + 0.16 = 0.52 before the per-tower br
    # multiplier, which reaches 1.38. So this is a guideline the code knowingly
    # breaks on the smallest population, where merged aprons read as broken
    # ground rather than as lost pavement. It is not the invariant the old
    # wording made it sound like.
    #
    # THE TOP HAS TO BE THE BIGGEST PART. The first attempt at this rework put
    # radius 0.12 against a wall of 0.16 and an apron of 0.16, and rendered a
    # field of beads: when the transition is wider than the flat it surrounds,
    # there is no flat left to see and the eye reads a dome. The top is 0.20 of
    # a cell now and everything else fits around it.
    #
    # TWO POPULATIONS, AND THEY ARE DOING DIFFERENT JOBS. A single set of
    # towers cannot be both: at the spacing that reads as a forest from orbit
    # the towers are small, and at the size that gives you somewhere to land
    # they are far enough apart to read as scattered buttes. The first rework
    # picked the second and lost the world's own picture. So the landmarks and
    # the forest are separate fields now.
    #
    # LANDMARKS. 2.5 km apart, 800 m across the top, 700-ish metres tall.
    t1 = worley_towers(p, 24.0, seed + 11, radius=0.16, rim=0.10, talus=0.13,
                       shoulder=0.22, hlo=0.50, hhi=1.0)

    # THE FOREST. 1 km apart, 360 m across the top -- eight pixels at 2048, so
    # the mesher has something to build with -- and about 280 m tall, which is
    # Devils Tower. Dense enough to stipple the globe the way the card shows.
    t2 = worley_towers(p, 60.0, seed + 29, radius=0.18, rim=0.11, talus=0.13,
                       shoulder=0.26, hlo=0.45, hhi=1.0)

    # THE STIPPLE. 460 m apart and about sixty metres tall -- knee-high next to
    # the other two, and that is the point. The gallery globe reads as a
    # stippled surface because the old world had something at every 400 metres;
    # the only way to keep that texture without going back to a bed of nails is
    # for the thing at every 400 metres to be a knoll you drive over rather than
    # a needle you crash into. Walls here are 35 degrees.
    t3 = worley_towers(p, 130.0, seed + 47, radius=0.22, rim=0.14, talus=0.16,
                       shoulder=0.30, hlo=0.40, hhi=1.0)

    towers = t1 * 0.45 + t2 * 0.16 + t3 * 0.034

    # Surface texture. Without it the tops and the aprons are glassy, which is
    # what a heightmap built entirely out of large smooth primitives looks like
    # from a hundred metres up. Small enough not to move the slope statistics:
    # about forty metres of relief at the shortest wavelength it carries.
    rough = fbm(n, p * 26.0 + 131.0, octaves=5, freq=1.0) * 0.020

    # Where the forest grows, so there are clearings and dense stands rather
    # than uniform stubble over the whole planet.
    #
    # Smoothstepped, not clipped. A clip puts a straight edge along the contour
    # where the stand begins, and a forest with a hard boundary reads as a
    # painted mask; it is visible in a hillshade as a line running through the
    # towers rather than around them.
    field = fbm(n, p * 1.3 + 55.0, octaves=4, freq=1.0)
    stand = np.clip((field + 0.22) / 0.30, 0.0, 1.0)
    stand = stand * stand * (3.0 - 2.0 * stand)

    # Fins: a ridge field at low amplitude, so some towers are joined into
    # walls the way a real stone forest has both needles and blades.
    #
    # freq 16 with the resolution boost put the crests at the pixel scale, and
    # ridged() is 1 - |n| * 2, which has a corner at every zero crossing. That
    # is a razor at every scale it is evaluated at. At freq 7 with the boost
    # off, a fin is a wall about a kilometre thick, which is what a blade in a
    # stone forest actually is.
    fins = np.clip(ridged(n, p * 4.0 + 77.0, octaves=2, freq=1.0,
                          boost=False), 0.0, 1.0) ** 2.0

    h = base + rough + (towers + fins * 0.07) * stand

    # The pavement between the towers is flat. Compressing what falls below it
    # stops the gaps reading as more rolling terrain and makes the towers stand
    # ON something.
    #
    # SMOOTHLY. The old form was h[h < floor] = floor + (h - floor) * 0.30,
    # which is a kink along the whole contour where the compression switches on
    # -- the same class of defect as the walls this pass exists to remove, just
    # quieter. tanh bends the same amount without a corner anywhere.
    floor, knee = -0.06, 0.09
    x = h - floor
    return floor + 0.30 * x + 0.70 * knee * np.logaddexp(0.0, x / knee)


ARCHETYPES = {
    "Terminator": terminator,
    "Spire":      spire,
}


# ---------------------------------------------------------------------------
#  preview: whole planet in one equirectangular image, so it can be LOOKED at
# ---------------------------------------------------------------------------

def equirect(fn, seed, w=1024, h=512):
    lon = (np.arange(w) + 0.5) / w * 2.0 * np.pi - np.pi
    lat = np.pi * 0.5 - (np.arange(h) + 0.5) / h * np.pi
    LON, LAT = np.meshgrid(lon, lat)
    # +X is the substellar direction, so longitude 0 is the centre of the
    # image and the day side sits in the middle of the preview.
    x = np.cos(LAT) * np.cos(LON)
    y = np.sin(LAT)
    z = np.cos(LAT) * np.sin(LON)
    p = np.stack([x, y, z], axis=-1)
    return fn(p, seed)


def to_png_grey(path, arr, lo=None, hi=None):
    """8-bit greyscale preview. Independent of the 16-bit shipping path."""
    import zlib, struct
    a = arr.astype(np.float64)
    if lo is None: lo = a.min()
    if hi is None: hi = a.max()
    a = np.clip((a - lo) / max(hi - lo, 1e-9), 0, 1)
    img = (a * 255).astype(np.uint8)
    hgt, wid = img.shape
    raw = bytearray()
    for y in range(hgt):
        raw.append(0)
        raw += img[y].tobytes()
    def chunk(tag, data):
        c = struct.pack(">I", len(data)) + tag + data
        return c + struct.pack(">I", zlib.crc32(tag + data) & 0xffffffff)
    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", wid, hgt, 8, 0, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(bytes(raw), 6))
    png += chunk(b"IEND", b"")
    open(path, "wb").write(png)


if __name__ == "__main__":
    import sys
    seed = 20260827
    for name, fn in ARCHETYPES.items():
        worst = g.check_seams(fn, seed, res=64)
        m = equirect(fn, seed)
        to_png_grey("/home/claude/newworlds/preview_%s.png" % name.lower(), m)
        print("%-12s seam error %.3e   relief %.3f .. %.3f"
              % (name, worst, m.min(), m.max()))


def hillshade(hm, span=0.14, az=315.0, alt=38.0):
    """
    Shaded relief. Raw height is almost unreadable for judging terrain -- the
    eye reads slope, not elevation -- so every visual check here is done on a
    hillshade, at the real vertical exaggeration the archetype will ship with.
    """
    gy, gx = np.gradient(hm.astype(np.float64))
    k = span * hm.shape[0] / np.pi
    gx *= k; gy *= k
    slope = np.arctan(np.hypot(gx, gy))
    aspect = np.arctan2(-gy, gx)
    a = np.radians(az); z = np.radians(alt)
    v = (np.sin(z) * np.cos(slope) +
         np.cos(z) * np.sin(slope) * np.cos(a - aspect))
    return np.clip(v, 0, 1)
