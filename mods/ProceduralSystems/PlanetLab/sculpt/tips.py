#!/usr/bin/env python3
"""
Brush tip shapes, and the frame they are drawn in.

A round brush needs no frame: distance from the centre is the whole shape. The
moment a tip is square, elongated, a ring or a stamp, it needs to know which way
is up, and THAT is where a spherical sculpting tool usually reintroduces the
seam it just got rid of. The obvious source of "up" is the face -- its texel
rows -- and a tip aligned to face rows turns ninety degrees when you cross a
cube edge.

SO THE FRAME COMES FROM THE BRUSH, NOT FROM THE STORAGE.

    frame(centre, up_hint) builds two orthonormal vectors perpendicular to the
    brush centre direction, from that direction and a hint that the caller
    supplies -- the camera's up in the editor, a fixed vector in the checks,
    the stroke's own tangent in follow mode. Six cube faces do not enter into
    it. The tip is then a function of (x, y) in that frame and of nothing else,
    exactly as the round tip was a function of angle and of nothing else.

THE PROJECTION IS AZIMUTHAL EQUIDISTANT, and that is a real choice with a real
consequence. A texel's local coordinates are

    x = rho * cos(azimuth),  y = rho * sin(azimuth)

where rho is the true ANGLE from the brush centre. So distance from the centre
of the tip is an angle everywhere, in every direction, which means a square tip
is a square of the same size wherever you put it on the planet, and a 3 mm
diameter brush is 3 mm on the equator, at the pole, and dead on a cube corner.

The alternative -- gnomonic, which is what the cube itself uses -- would have
been cheaper by one arccos per texel and would have stretched every tip towards
its edges. The cube gets away with gnomonic because a face is fixed and the
distortion is baked into the map; a brush cannot, because the user moves it.

    THE JACOBIAN IS sin(rho)/rho. Area in the frame is not area on the sphere.
    A tip covering A square radians of frame covers slightly less solid angle
    than A, and regress/sculpt_check.py integrates exactly that factor to get
    an expected area for every shape without ever consulting the cube. It is
    the one reference in this file that is not this file.

WHAT A TIP IS

A function tip(x, y, radius) returning u, a normalised distance: u = 0 at the
hottest point of the tip, u = 1 at its rim, u > 1 outside. The profile
(brush.falloff) is applied to u afterwards, so every shape gets the same
pressure curve and hardness slider, and adding a shape means writing one line
of geometry rather than another copy of the falloff.
"""

import numpy as np

# ------------------------------------------------------------------- the frame


def frame(centre, up_hint=None, twist=0.0):
    """Two orthonormal vectors perpendicular to `centre`.

    THE POLE RULE IS COPIED FROM Globe.Shade ON PURPOSE. Any fixed hint is
    parallel to the centre direction somewhere, and there the cross product is
    zero and the frame is undefined -- one direction out of the whole sphere
    where the brush would produce nan. Globe already has this problem and
    already solves it by swapping to a different hint near the poles; using the
    same rule means the editor's frame and the preview's normals agree about
    which way is up, which matters the moment a stencil is projected.

    `twist` rotates the tip in its own plane, in radians. It rotates the FRAME,
    not the coordinates afterwards, so a twisted square is still exactly a
    square rather than a resampled one.
    """
    c = np.asarray(centre, dtype=np.float64)
    c = c / np.linalg.norm(c)
    if up_hint is None:
        up = np.array([1.0, 0.0, 0.0]) if abs(c[1]) > 0.9 else np.array([0.0, 1.0, 0.0])
    else:
        up = np.asarray(up_hint, dtype=np.float64)
        if abs(float(np.dot(up, c))) > 0.999:
            up = np.array([1.0, 0.0, 0.0]) if abs(c[1]) > 0.9 else np.array([0.0, 1.0, 0.0])
    e1 = np.cross(up, c)
    e1 /= np.linalg.norm(e1)
    e2 = np.cross(c, e1)
    if twist != 0.0:
        ct, st = np.cos(twist), np.sin(twist)
        e1, e2 = e1 * ct + e2 * st, -e1 * st + e2 * ct
    return c, e1, e2


def local(d, c, e1, e2):
    """Texel directions to (x, y) in the brush's own frame, in radians.

    (c, e1, e2) is an orthonormal basis, so d = c*(d.c) + e1*(d.e1) + e2*(d.e2)
    and the tangential part is read straight off two dot products -- no
    projection subtraction, no renormalising. The azimuth is then atan2 of
    those two, and the radius is the true angle from the centre.

    x and y come out as an ANGLE times a unit vector, which is what makes a
    square tip square rather than square-in-some-projection.
    """
    dot = d @ c
    a = d @ e1
    b = d @ e2
    rho = np.arccos(np.clip(dot, -1.0, 1.0))
    n = np.sqrt(a * a + b * b)
    # At the exact centre the azimuth is undefined and rho is 0, so any
    # direction will do; 1e-300 keeps the divide finite and the answer is
    # multiplied by rho = 0 anyway.
    n = np.where(n < 1e-300, 1e-300, n)
    return rho * (a / n), rho * (b / n)


# --------------------------------------------------------------- shared noise

# A 32-BIT INTEGER HASH, NOT A LIBRARY GENERATOR, and the reason is the same one
# Noise.cs gives for growing its own: the two PlanetLabs deliberately do not
# share a random number generator, so anything built on numpy's PCG64 cannot be
# reproduced in C# and cannot be held to the agreement harness. An integer hash
# with explicit 32-bit wrapping is identical in both languages by construction
# -- python masks, C# uses unchecked -- so the speckle tip is portable where a
# seeded shuffle would not be.

_M32 = 0xFFFFFFFF


def _hash3(ix, iy, iz, seed):
    h = (np.uint32(seed) ^ (ix.astype(np.uint32) * np.uint32(0x8DA6B343)) ^
         (iy.astype(np.uint32) * np.uint32(0xD8163841)) ^
         (iz.astype(np.uint32) * np.uint32(0xCB1AB31F)))
    h = h.astype(np.uint64)
    h = (h ^ (h >> np.uint64(15))) & np.uint64(_M32)
    h = (h * np.uint64(0x2C1B3C6D)) & np.uint64(_M32)
    h = (h ^ (h >> np.uint64(12))) & np.uint64(_M32)
    h = (h * np.uint64(0x297A2D39)) & np.uint64(_M32)
    h = (h ^ (h >> np.uint64(15))) & np.uint64(_M32)
    return h.astype(np.float64) / 4294967296.0


def value_noise3(p, seed, freq):
    """Trilinear value noise on a direction, in 0..1.

    KEYED ON THE DIRECTION, NOT ON THE DAB. That distinction is the whole
    reason this exists rather than a call to random(): a speckled brush whose
    speckles are redrawn per dab shimmers when you drag it and cancels itself
    out when you go over the same ground twice. Keyed on the surface, going
    over the same ground twice deepens the same speckles, which is what a
    speckled brush is for.
    """
    q = np.asarray(p, dtype=np.float64) * freq
    i = np.floor(q)
    f = q - i
    f = f * f * (3.0 - 2.0 * f)
    ix = i[..., 0].astype(np.int64)
    iy = i[..., 1].astype(np.int64)
    iz = i[..., 2].astype(np.int64)
    out = 0.0
    for dz in (0, 1):
        for dy in (0, 1):
            for dx in (0, 1):
                w = ((f[..., 0] if dx else 1.0 - f[..., 0]) *
                     (f[..., 1] if dy else 1.0 - f[..., 1]) *
                     (f[..., 2] if dz else 1.0 - f[..., 2]))
                out = out + w * _hash3(ix + dx, iy + dy, iz + dz, seed)
    return out


# ------------------------------------------------------------------- the tips
#
# Each returns u: 0 at the hot spot, 1 at the rim, above 1 outside. brush.py
# applies falloff(u, hardness) to it, so hardness and pressure work the same on
# every shape and a new shape is a line of geometry, not a copy of the profile.


def _aspect(x, y, aspect):
    """Stretch the frame before measuring. Area is preserved: one axis grows by
    sqrt(aspect) and the other shrinks by the same, so an aspect slider changes
    the SHAPE of a tip without changing how much brush you are holding."""
    if aspect == 1.0:
        return x, y
    k = np.sqrt(aspect)
    return x / k, y * k


def round_(x, y, r, aspect=1.0):
    """The default. A circle on the sphere: a spherical cap, exactly."""
    x, y = _aspect(x, y, aspect)
    return np.sqrt(x * x + y * y) / r


def square(x, y, r, aspect=1.0):
    """Chebyshev distance. A flat-sided chisel; good for mesas and plateaus."""
    x, y = _aspect(x, y, aspect)
    return np.maximum(np.abs(x), np.abs(y)) / r


def diamond(x, y, r, aspect=1.0):
    """Manhattan distance. Reads as a soft square turned forty-five degrees."""
    x, y = _aspect(x, y, aspect)
    return (np.abs(x) + np.abs(y)) / r


def chisel(x, y, r, aspect=4.0):
    """A long flat tip. `square` with a default that makes it a blade, kept as
    its own name because that is what anyone reaching for it will call it."""
    return square(x, y, r, aspect)


def ring(x, y, r, inner=0.55):
    """An annulus. The crater-rim and caldera tip, and the only one whose hot
    spot is not at the centre -- u is 0 on the ring itself and rises both ways,
    so the profile makes a raised circular wall rather than a dome."""
    rho = np.sqrt(x * x + y * y)
    mid = r * (1.0 + inner) * 0.5
    half = r * (1.0 - inner) * 0.5
    return np.abs(rho - mid) / max(half, 1e-12)


def star(x, y, r, points=5, depth=0.45):
    """A polar-modulated radius. Ridged mountains, and impact ray systems.

    The modulation is on the RIM, not on the value: the rim moves in and out
    with azimuth and the profile still runs cleanly from 1 to 0 along every
    ray, so the arms are the same shape as each other and as a round tip.
    """
    rho = np.sqrt(x * x + y * y)
    phi = np.arctan2(y, x)
    rim = r * (1.0 - depth * 0.5 * (1.0 - np.cos(points * phi)))
    return rho / np.maximum(rim, 1e-12)


def crescent(x, y, r, offset=0.55, thickness=0.45):
    """Two circles subtracted. Barchan dunes, cirques, blowouts.

    A shape with a genuinely non-convex support, which is here as much to prove
    the machinery does not assume convexity as because barchans are wanted.
    """
    rho = np.sqrt(x * x + y * y)
    u = rho / r
    # Distance from the bite, in the same normalised units.
    bx = x - offset * r
    v = np.sqrt(bx * bx + y * y) / (r * (1.0 - thickness) + 1e-12)
    # Outside the outer disc, or inside the bite, is outside the tip. Written as
    # a max of two normalised distances so the result is still a clean u.
    return np.maximum(u, np.where(v < 1.0, 2.0 - v, 0.0))


def speckle(x, y, r, dirs=None, seed=7, scale=140.0, bite=0.65):
    """A round tip eaten into by noise keyed on the SURFACE.

    Weathered rock, spatter, coarse scree. `dirs` is the texel directions,
    which is what makes the speckles stay put on the planet while the brush
    moves over them -- see value_noise3.
    """
    u = np.sqrt(x * x + y * y) / r
    if dirs is None:
        return u
    n = value_noise3(dirs, seed, scale)
    # Push u outward where the noise is low, so those texels fall past the rim
    # and receive nothing at all. bite 0 is a plain round tip.
    return u + bite * (1.0 - n)


def stamp(x, y, r, image=None, invert=False):
    """An arbitrary greyscale image as the tip, sampled bilinearly.

    MUDBOX'S STAMP, and its convention: black protects, white lets the tool
    through. So a bright texel means a small u -- near the hot spot -- and a
    black one means u past the rim. The image occupies the square from -r to r
    in the frame, which is why a stamp and a square tip have the same footprint.
    """
    if image is None:
        return np.sqrt(x * x + y * y) / r
    h, w = image.shape
    fx = (x / r + 1.0) * 0.5 * (w - 1)
    fy = (y / r + 1.0) * 0.5 * (h - 1)
    inside = (fx >= 0) & (fx <= w - 1) & (fy >= 0) & (fy <= h - 1)
    x0 = np.clip(np.floor(fx).astype(int), 0, w - 1)
    y0 = np.clip(np.floor(fy).astype(int), 0, h - 1)
    x1 = np.clip(x0 + 1, 0, w - 1)
    y1 = np.clip(y0 + 1, 0, h - 1)
    tx = np.clip(fx - x0, 0.0, 1.0)
    ty = np.clip(fy - y0, 0.0, 1.0)
    v = ((image[y0, x0] * (1 - tx) + image[y0, x1] * tx) * (1 - ty) +
         (image[y1, x0] * (1 - tx) + image[y1, x1] * tx) * ty)
    if invert:
        v = 1.0 - v
    # A white texel (v=1) is u=0; black (v=0) is u=1 and gets nothing.
    return np.where(inside, 1.0 - v, 2.0)


TIPS = {
    "round": round_,
    "square": square,
    "diamond": diamond,
    "chisel": chisel,
    "ring": ring,
    "star": star,
    "crescent": crescent,
    "speckle": speckle,
    "stamp": stamp,
}

# Which tips need the texel directions as well as the frame coordinates.
# Only speckle does, and it is listed rather than detected so that adding
# another surface-keyed tip is a deliberate act.
NEEDS_DIRS = ("speckle",)

# The area of each tip in its own frame, in square radians per radius squared,
# for shapes where it is exact. Used by the checks as a first sanity bound; the
# authoritative number comes from quadrature with the sin(rho)/rho Jacobian,
# which handles the shapes that have no closed form.
FLAT_AREA = {
    "round": np.pi,
    "square": 4.0,
    "diamond": 2.0,
}


def reach_of(name, args=None):
    """How far past its own radius a tip can throw, in radii.

    THE BRUSH SEARCHES A DISC AND THE TIP IS NOT ALWAYS INSIDE IT. A round tip
    of radius r fits exactly in a disc of radius r; a square one puts its
    corners at sqrt(2) r, and a chisel at aspect 4 reaches sqrt(4 + 1/4) = 2.06
    r along its long axis. Search only the radius and every square dab comes
    back with four curved bites taken out of it -- which reads as a design
    decision, not a bug, and would very likely ship.

    THIS MUST OVER-ESTIMATE OR IT IS WRONG, exactly like faces_touched. The
    values below are the true maxima with a small margin, derived rather than
    tuned, and check 12 compares every tip's footprint against one searched
    with three times the reach: if any of these is short, the two differ.
    """
    a = dict(args or {})
    if name in ("square", "diamond", "chisel", "stamp"):
        asp = a.get("aspect", 4.0 if name == "chisel" else 1.0)
        k = np.sqrt(asp)
        if name == "diamond":
            # Vertices at (r*k, 0) and (0, r/k).
            far = max(k, 1.0 / k)
        else:
            # Corners at (r*k, r/k). A stamp fills the same square.
            far = np.sqrt(k * k + 1.0 / (k * k))
        return float(far) * 1.001
    if name == "crescent":
        # The bite only removes area; the outer disc still bounds it.
        return 1.001
    # round, ring, star and speckle all satisfy u >= rho/r, so u < 1 implies
    # rho < r and the plain disc contains them.
    return 1.001
