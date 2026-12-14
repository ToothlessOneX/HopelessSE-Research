#!/usr/bin/env python3
"""
Small purpose-built worlds for the sculpting checks.

ONE TEST WORLD FOR SEVEN PROCESSES WOULD BE A MISTAKE, and the first attempt at
these checks made it. A gently rolling field is nowhere near the angle of
repose, so thermal erosion and slump both did exactly nothing on it and both
"passed" a check that asserted they had run -- because the check was reading a
zero it had asked for. A threshold process has to be tested on ground that
crosses the threshold, a valley-shaping process on a valley, and a coastal
process on a coast.

So each of these builds the smallest world that can show one thing:

    rolling   smooth hills, continuous everywhere, no seam and nothing steep.
              The control: whatever a brush does here, it is not responding to
              a cliff, and any seam that appears was put there by the brush.
    scarp     a cone steeper than any angle of repose, centred where the checks
              aim. Thermal and slump have something to fail.
    valley    a straight V groove of known depth and known wall angle, so
              "did this widen it or shallow it" is a measurement and not an
              impression.
    coast     rolling hills crossing a sea level, for the bench check.

EVERY ONE IS A FUNCTION OF DIRECTION, so all six faces come out continuous
across every edge and corner by construction -- there is no seam in the input,
which is what makes a seam in the output attributable.
"""

import numpy as np

from sculpt import brush as B

FACES = B.FACES

# Where every check aims: the +X+Y+Z cube corner, the one place on the whole
# planet where three faces meet and a face-at-a-time tool falls apart.
CORNER = np.array([1.0, 1.0, 1.0]) / np.sqrt(3.0)


def _unit(v):
    v = np.asarray(v, dtype=np.float64)
    return v / np.linalg.norm(v)


def rolling(res=192, amp=0.05, base=0.5):
    """Smooth hills. Continuous on the sphere, nothing near repose."""
    out = {}
    for f in FACES:
        d = B.dirs(f, res)
        h = (np.sin(9.0 * d[..., 0]) * np.cos(7.0 * d[..., 1]) +
             0.5 * np.sin(11.0 * d[..., 2])) * amp
        out[f] = h + base
    return out


def rough(res=192, amp=0.14, freq=80.0, base=0.55):
    """Mountainous: rough AND steep, with real hollows and real cliffs.

    THE WORLD THAT LETS TWO BRUSHES BE COMPARED ON THE SAME GROUND. The rolling
    world is too gentle for thermal erosion to have anything to do, and the
    scarp is a smooth cone with no hollows for water to pool in -- so an early
    version of the hydraulic check compared a river on rolling hills against
    thermal erosion on a cone and concluded the river was the LESS concentrated
    of the two. It was comparing two worlds, not two processes.

    The frequency and amplitude are set so that about 27 per cent of this
    stands over the 34 degree angle of repose -- which is what thermal erosion
    and slump need in order to have anything to do -- and so that the figure
    holds across resolution: 26.0% at 128, 27.5% at 192, 26.1% at 256, measured
    on the left face. [checked: erosion_check]
    """
    out = {}
    for f in FACES:
        d = B.dirs(f, res)
        h = (np.sin(freq * d[..., 0]) * np.cos(freq * 0.83 * d[..., 1]) +
             0.6 * np.sin(freq * 1.27 * d[..., 2] + 1.0)) * amp * 0.5
        h += (np.sin(6.0 * d[..., 0]) * np.cos(5.0 * d[..., 2])) * amp
        out[f] = h + base
    return out


def scarp(res=192, centre=None, tan_angle=1.2, reach=0.16, base=0.55):
    """A cone whose flanks stand at a known angle, steeper than any repose.

    THE ANGLE IS SET, NOT HOPED FOR. A cone of height gradient k per radian has
    a ground tangent of k * span * 2 / pi -- the same texel_factor conversion
    the erosion brushes use, with the texel size cancelled out because the cone
    is defined on the sphere rather than on the grid. So asking for tan 1.2 (50
    degrees) gives 50 degrees at any resolution, which is what lets the slump
    check sweep a trigger angle across it and see the exact moment it fires.
    """
    c = CORNER if centre is None else _unit(centre)
    span = 0.15
    k = tan_angle * np.pi / (2.0 * span)
    out = {}
    for f in FACES:
        d = B.dirs(f, res)
        rho = np.arccos(np.clip(d @ c, -1.0, 1.0))
        out[f] = base + np.maximum(0.0, reach - rho) * k
    return out


def valley_normal(centre=None):
    """The axis a valley() groove is cut against: sample ACROSS it along this.

    Returned rather than recomputed by the caller, because the first version of
    the glacial check recomputed it and got the perpendicular of the
    perpendicular -- it sampled ALONG the groove instead of across it, read a
    depth of 0.003 on a valley cut 0.12 deep, and concluded the ice brush had
    filled the valley in. A measurement taken along the wrong axis does not
    look like a mistake, it looks like a result.
    """
    c = CORNER if centre is None else _unit(centre)
    return _unit(np.cross(c, [0.0, 1.0, 0.0]))


def valley(res=192, centre=None, depth=0.12, half_width=0.10, base=0.60):
    """A straight V groove along a great circle through `centre`.

    Cut by distance from a PLANE through the origin, so the groove runs along a
    great circle and has the same cross-section everywhere along it -- including
    where it crosses a cube edge, which is the point. A groove built in face
    coordinates would change width at every boundary and the glacial check
    would be measuring the cube instead of the brush.
    """
    c = CORNER if centre is None else _unit(centre)
    n = valley_normal(centre)
    out = {}
    for f in FACES:
        d = B.dirs(f, res)
        off = np.abs(d @ n)                 # sine of the angle off the circle
        t = np.clip(off / half_width, 0.0, 1.0)
        out[f] = base - depth * (1.0 - t)
    return out


def channel(res=192, centre=None, tilt=0.55, depth=0.02, wid=0.02, base=0.55):
    """An inclined plane with one straight groove running straight down it.

    THE CONTROLLED EXPERIMENT FOR STREAM POWER, and it is built this way so
    that the check does not have to take the brush's word for anything. Along
    the groove the SLOPE IS CONSTANT -- it is a plane -- while the drainage
    area grows steadily downstream, because everything upstream drains through.
    So a law that depends on area erodes harder at the bottom than at the top,
    and a law that depends only on slope erodes the two the same.

    That is a difference a measurement can see without ever computing a
    drainage area itself, which is what makes it evidence rather than the
    hydraulic brush agreeing with its own arithmetic.
    """
    c = CORNER if centre is None else _unit(centre)
    n = _unit(np.cross(c, [0.0, 1.0, 0.0]))
    u = _unit(np.cross(n, c))
    out = {}
    for f in FACES:
        d = B.dirs(f, res)
        out[f] = (base - tilt * (d @ u)
                  - depth * np.exp(-((d @ n) / wid) ** 2))
    return out


def channel_axis(centre=None):
    """Downstream along channel()'s groove. Sample along this."""
    c = CORNER if centre is None else _unit(centre)
    n = _unit(np.cross(c, [0.0, 1.0, 0.0]))
    return _unit(np.cross(n, c))


def basin(res=192, centre=None, deep=0.10, rad=0.10, base=0.55):
    """A closed hollow with no outlet: the one thing only dissolution deepens.

    Every process driven by flow works on the way OUT of a landscape, so all of
    them attack a pit's rim and drain it. Dissolution has no outlet to find --
    the water leaves through the rock -- so it deepens the hole instead. A
    closed depression is therefore the cleanest possible discriminator, and it
    is a bowl rather than anything cleverer because a bowl is unambiguous.
    """
    c = CORNER if centre is None else _unit(centre)
    out = {}
    for f in FACES:
        d = B.dirs(f, res)
        rho = np.arccos(np.clip(d @ c, -1.0, 1.0))
        out[f] = base - deep * np.clip(1.0 - (rho / rad) ** 2, 0.0, 1.0)
    return out


def coast(res=192, sea=0.50, amp=0.06):
    """Rolling hills that cross a sea level, for the wave-cut bench."""
    return rolling(res, amp=amp, base=sea)


def cross_section(faces, centre, along, half_width, samples=161):
    """Height sampled along a great circle through `centre`, in direction `along`.

    `along` IS THE DIRECTION TO WALK, not an axis to derive one from. The first
    version took an axis and built the perpendicular of the perpendicular,
    which walks along a groove rather than across it -- see valley_normal.
    Taking the direction itself removes the chance to get it backwards.

    Sampling on a great circle rather than along a row of texels matters for
    the same reason everything else here works in directions: a row of texels
    changes what it means at every face boundary, and the measurement is a
    comparison of widths.
    """
    c = _unit(centre)
    a = np.asarray(along, dtype=np.float64)
    a = a - c * float(np.dot(a, c))          # make it tangent
    a = _unit(a)
    ts = np.linspace(-half_width, half_width, samples)
    dirs = np.stack([np.cos(t) * c + np.sin(t) * a for t in ts])
    from sculpt.render import sample
    return ts, sample(faces, dirs)
