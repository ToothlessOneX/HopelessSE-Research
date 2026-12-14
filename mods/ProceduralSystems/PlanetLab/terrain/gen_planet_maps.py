#!/usr/bin/env python3
"""
Seamless planet heightmap cubemap generator for Space Engineers.

Face convention recovered from Sandbox_Game.dll (MyCubemapHelpers):
    index 0 = front = -Z    texX = -x/|z|   texY = -y/|z|
    index 1 = back  = +Z    texX = +x/|z|   texY = -y/|z|
    index 2 = left  = +X    texX = -z/|x|   texY = -y/|x|
    index 3 = right = -X    texX = +z/|x|   texY = -y/|x|
    index 4 = up    = +Y    texX = -x/|y|   texY = -z/|y|
    index 5 = down  = -Y    texX = +x/|y|   texY = -z/|y|
    tex = (tex + 1) * 0.5

All six faces are sampled from one continuous 3D field evaluated on the unit
sphere, so edges match by construction regardless of face orientation.

Output: 16-bit grayscale PNG per face, in Data/PlanetDataFiles/<Name>/
"""

import numpy as np
import os

# Keep the documented direct-script invocation equivalent to module execution.
if __name__ == '__main__' and not __package__:
    import sys
    sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    __package__ = 'terrain'
    sys.modules['terrain.gen_planet_maps'] = sys.modules[__name__]

FACES = ["front", "back", "left", "right", "up", "down"]


def face_dirs(face, res, y0=0, y1=None):
    """
    Unit direction vectors for pixel centres of a face, optionally for just
    rows [y0, y1).

    The row range exists for memory. At 2048 a full face's direction array is
    100 MB, and warp() triples that through three fbm calls; an 11-octave
    ridged archetype pushed past the container's 3 GB and the process was
    killed outright. Generating in strips keeps peak use to a few hundred MB
    at negligible cost, because every archetype function is elementwise in the
    point array and none of them normalise across the whole face.
    Arithmetic on the values beside it rather than an observation; nothing
    recomputes it. [estimate]
    """
    if y1 is None:
        y1 = res
    i = (np.arange(res, dtype=np.float64) + 0.5) / res
    s = 2.0 * i - 1.0            # texX axis, left->right
    t = (2.0 * (np.arange(y0, y1, dtype=np.float64) + 0.5) / res) - 1.0
    S, T = np.meshgrid(s, t)     # S varies along columns, T along rows

    if face == "front":    x, y, z = -S, -T, -np.ones_like(S)
    elif face == "back":   x, y, z = S, -T, np.ones_like(S)
    elif face == "left":   x, y, z = np.ones_like(S), -T, -S
    elif face == "right":  x, y, z = -np.ones_like(S), -T, S
    elif face == "up":     x, y, z = -S, np.ones_like(S), -T
    elif face == "down":   x, y, z = S, -np.ones_like(S), -T
    else: raise ValueError(face)

    v = np.stack([x, y, z], axis=-1)
    v /= np.linalg.norm(v, axis=-1, keepdims=True)
    return v


def pad_face(faces, face, pad=2, dtype=np.float32):
    """One face with a ring of `pad` texels taken from its TRUE neighbours.

    MOVED HERE FROM pipeline.py ON 2026-09-01, unchanged. It uses face_dirs_at
    and sample_cube, both of which live in this file, and pipeline.py imports
    this module -- so it sat one level above everything it depended on, and
    terrain/erode.py could not reach it without an import cycle. pipeline.py
    still exposes `pad_face`, so nothing that used it has to change.

    THIS IS THE PART THAT IS EASY TO SKIP AND EXPENSIVE TO SKIP. A face's left
    edge continues onto a different face, not onto its own right edge, so any
    neighbourhood filter run per face with ordinary padding writes the wrong
    values into a ring right where the seam checker looks. Measured on the
    shipping maps, filtering each face on its own moved the border texels five
    to eleven times as far as it moved the interior.

    The fix is GIMP's, from tileblur.scm: it blurs a tiling texture without a
    join by laying the image out three by three, blurring the big canvas and
    cropping the middle back out -- the filter never meets an edge because in
    the padded domain there isn't one. A cube needs the same thing and gets it
    from face_dirs_at: an index off the side of a face is still a direction,
    and sample_cube already knows which face owns any direction.

    THE DTYPE IS A PARAMETER BECAUSE TWO CALLERS WANT DIFFERENT ONES. The
    de-fin filter works in float32 and always has; changing that would move
    every shipped map. terrain/erode.py works in float64, and if its ring came
    back as float32 the halo would be the only part of the array that had been
    rounded -- which is invisible inside python and becomes a real disagreement
    the moment the same algorithm is written in C#, where a Grid is double
    throughout. Defaulting to float32 keeps defin bit-identical.
    """
    a = faces[face]
    res = a.shape[0]
    out = np.empty((res + 2 * pad, res + 2 * pad), dtype)
    out[pad:res + pad, pad:res + pad] = a

    wide = np.arange(-pad, res + pad)
    tall = np.arange(0, res)
    for rows, cols, dst in (
            (np.arange(-pad, 0), wide, (slice(0, pad), slice(None))),
            (np.arange(res, res + pad), wide,
             (slice(res + pad, None), slice(None))),
            (tall, np.arange(-pad, 0),
             (slice(pad, res + pad), slice(0, pad))),
            (tall, np.arange(res, res + pad),
             (slice(pad, res + pad), slice(res + pad, None)))):
        out[dst] = sample_cube(faces, face_dirs_at(face, res, rows, cols),
                               dtype=dtype)
    return out

def face_dirs_at(face, res, rows, cols):
    """Directions for arbitrary texel indices, INCLUDING ones off the face.

    face_dirs walks 0..res-1 and stops. This takes the indices as arguments, so
    -1 and res and res+1 are all allowed, and it puts exactly the same formula
    behind them: s = 2*(k + 0.5)/res - 1.

    THAT IS THE WHOLE TRICK BEHIND CUBE-AWARE FILTERING. An index off the left
    of a face produces s < -1, which produces a direction vector that is still
    a perfectly good direction -- it simply points at a part of the sphere that
    another face happens to hold. Sample the cube with it and the answer is the
    neighbouring face's texel, correctly rotated, with no edge table to get
    wrong. The rotation is not handled because it never comes up: only
    directions are ever passed around, and a direction has no orientation.
    """
    s = 2.0 * (np.asarray(cols, dtype=np.float64) + 0.5) / res - 1.0
    t = 2.0 * (np.asarray(rows, dtype=np.float64) + 0.5) / res - 1.0
    S, T = np.meshgrid(s, t)

    if face == "front":    x, y, z = -S, -T, -np.ones_like(S)
    elif face == "back":   x, y, z = S, -T, np.ones_like(S)
    elif face == "left":   x, y, z = np.ones_like(S), -T, -S
    elif face == "right":  x, y, z = -np.ones_like(S), -T, S
    elif face == "up":     x, y, z = -S, np.ones_like(S), -T
    elif face == "down":   x, y, z = S, -np.ones_like(S), -T
    else: raise ValueError(face)

    v = np.stack([x, y, z], axis=-1)
    v /= np.linalg.norm(v, axis=-1, keepdims=True)
    return v


def locate_cube(v, res):
    """
    Directions -> (face index into FACES, row, col). The inverse of face_dirs.

    FACTORED OUT OF sample_cube, WHICH NOW CALLS IT. sample_cube answers "what
    is the value there"; the water solver needs "which cell IS that", because a
    flux is attached to a cell and a direction rather than to a position. Two
    hand-written copies of a mapping this fiddly is how two parts of a program
    come to disagree about where the edge of a face is -- the same reason
    sample_cube itself exists only once.
    """
    x, y, z = v[..., 0], v[..., 1], v[..., 2]
    ax, ay, az = np.abs(x), np.abs(y), np.abs(z)

    fi = np.zeros(x.shape, np.int8)
    row = np.zeros(x.shape, np.intp)
    col = np.zeros(x.shape, np.intp)

    mx = (ax >= ay) & (ax >= az)
    my = (ay > ax) & (ay >= az)
    mz = (az > ax) & (az > ay)

    for mask, face, (sx, ux), (sy, uy), den in (
            (mx & (x > 0),  "left",  (-1.0, z), (-1.0, y), ax),
            (mx & (x <= 0), "right", ( 1.0, z), (-1.0, y), ax),
            (my & (y > 0),  "up",    (-1.0, x), (-1.0, z), ay),
            (my & (y <= 0), "down",  ( 1.0, x), (-1.0, z), ay),
            (mz & (z > 0),  "back",  ( 1.0, x), (-1.0, y), az),
            (mz & (z <= 0), "front", (-1.0, x), (-1.0, y), az)):
        if not mask.any():
            continue
        d = np.maximum(den[mask], 1e-12)
        tx = np.clip(sx * ux[mask] / d, -1.0, 1.0)
        ty = np.clip(sy * uy[mask] / d, -1.0, 1.0)
        fi[mask] = FACES.index(face)
        col[mask] = np.clip(((tx + 1.0) * 0.5 * res).astype(np.intp), 0, res - 1)
        row[mask] = np.clip(((ty + 1.0) * 0.5 * res).astype(np.intp), 0, res - 1)
    return fi, row, col


def sample_cube(cube, v, dtype=np.float32):
    """Direction vectors to values, using the face convention at the top.

    Nearest-neighbour, and the inverse of face_dirs: hand it a direction and it
    finds which of the six faces owns that direction and which texel.

    ONE COPY, TWO CALLERS. PlanetLab's globe preview and the cube-aware filter
    in pipeline.py both need this, and a second hand-written copy of a mapping
    this fiddly is how two parts of a program come to disagree about where the
    edge of a face is.

    It masks before it divides: every texel belongs to exactly one face, so
    selecting first and dividing the selection does a sixth of the arithmetic.
    The divisor is floored rather than guarded with nan_to_num -- a direction
    can point exactly along a face boundary, where 0/0 must give the centre
    texel and anything-over-0 must give the edge texel, and flooring plus the
    clip below gives both without building a boolean array to tell them apart.
    """
    res = next(iter(cube.values())).shape[0]
    out = np.zeros(v.shape[:-1], dtype)
    fi, row, col = locate_cube(v, res)
    for k, face in enumerate(FACES):
        if face not in cube:
            continue
        m = fi == k
        if m.any():
            out[m] = cube[face][row[m], col[m]]
    return out


# ---------------------------------------------------------------- noise

_GRAD3 = np.array([
    [1,1,0],[-1,1,0],[1,-1,0],[-1,-1,0],
    [1,0,1],[-1,0,1],[1,0,-1],[-1,0,-1],
    [0,1,1],[0,-1,1],[0,1,-1],[0,-1,-1]], dtype=np.float64)


class Perlin3:
    def __init__(self, seed):
        rng = np.random.default_rng(seed)
        p = rng.permutation(256).astype(np.int32)
        self.p = np.concatenate([p, p])

    def _g(self, ix, iy, iz, dx, dy, dz):
        h = self.p[(self.p[(self.p[ix & 255] + iy) & 255] + iz) & 255] % 12
        g = _GRAD3[h]
        return g[..., 0]*dx + g[..., 1]*dy + g[..., 2]*dz

    def __call__(self, x, y, z):
        xi = np.floor(x).astype(np.int32)
        yi = np.floor(y).astype(np.int32)
        zi = np.floor(z).astype(np.int32)
        xf, yf, zf = x - xi, y - yi, z - zi
        u = xf*xf*xf*(xf*(xf*6 - 15) + 10)
        v = yf*yf*yf*(yf*(yf*6 - 15) + 10)
        w = zf*zf*zf*(zf*(zf*6 - 15) + 10)

        n000 = self._g(xi,   yi,   zi,   xf,   yf,   zf)
        n100 = self._g(xi+1, yi,   zi,   xf-1, yf,   zf)
        n010 = self._g(xi,   yi+1, zi,   xf,   yf-1, zf)
        n110 = self._g(xi+1, yi+1, zi,   xf-1, yf-1, zf)
        n001 = self._g(xi,   yi,   zi+1, xf,   yf,   zf-1)
        n101 = self._g(xi+1, yi,   zi+1, xf-1, yf,   zf-1)
        n011 = self._g(xi,   yi+1, zi+1, xf,   yf-1, zf-1)
        n111 = self._g(xi+1, yi+1, zi+1, xf-1, yf-1, zf-1)

        x00 = n000 + u*(n100 - n000)
        x10 = n010 + u*(n110 - n010)
        x01 = n001 + u*(n101 - n001)
        x11 = n011 + u*(n111 - n011)
        y0 = x00 + v*(x10 - x00)
        y1 = x01 + v*(x11 - x01)
        return y0 + w*(y1 - y0)


# Extra octaves at high resolution. The archetype functions use a fixed octave
# count, so the finest terrain feature has a fixed ANGULAR size regardless of
# how many pixels the map has. Doubling resolution without this just samples
# the same field more finely and adds no detail at all. One extra octave at
# 2048 puts real structure at the new pixel scale.
DETAIL_BOOST = 0


def fbm(noise, p, octaves=8, freq=1.0, lac=2.0, gain=0.5, boost=True):
    """
    boost=False opts a field OUT of the resolution-dependent extra octave.

    Terrain wants the boost: more pixels should mean more detail. A field used
    as a SHAPE -- the centre line of a canyon, a coastline, anything whose
    profile is then drawn across it -- does not, because the extra octave adds
    wiggle at the pixel scale to a curve whose whole purpose is to be smooth
    enough that a profile drawn across it has a predictable width.
    """
    if boost:
        octaves += DETAIL_BOOST
    total = np.zeros(p.shape[:-1])
    amp, f, norm = 1.0, freq, 0.0
    for _ in range(octaves):
        total += amp * noise(p[..., 0]*f, p[..., 1]*f, p[..., 2]*f)
        norm += amp
        amp *= gain
        f *= lac
    return total / norm


def ridged(noise, p, octaves=8, freq=1.0, lac=2.0, gain=0.5, boost=True):
    """boost=False: see fbm. ridged() is 1 - |n| * 2, so it has a corner at
    every zero crossing of every octave -- the extra octave at 2048 puts one of
    those corners at the pixel scale, which is a razor rather than a ridge."""
    if boost:
        octaves += DETAIL_BOOST
    total = np.zeros(p.shape[:-1])
    amp, f, norm = 1.0, freq, 0.0
    for _ in range(octaves):
        n = noise(p[..., 0]*f, p[..., 1]*f, p[..., 2]*f)
        total += amp * (1.0 - np.abs(n) * 2.0)
        norm += amp
        amp *= gain
        f *= lac
    return total / norm


def warp(noise, p, strength, freq):
    """Domain warp — breaks up the isotropic 'blobby noise' look."""
    dx = fbm(noise, p + 11.3, octaves=4, freq=freq)
    dy = fbm(noise, p + 47.9, octaves=4, freq=freq)
    dz = fbm(noise, p + 83.1, octaves=4, freq=freq)
    return p + strength * np.stack([dx, dy, dz], axis=-1)


def tangent_field(c, seed, freq=0.5):
    """A slowly varying unit tangent direction at each of the directions `c`.

    NOT A GRADIENT FIELD, deliberately. grad(f) is curl-free, and a curl-free
    wave vector integrates straight back into a single-valued phase -- which
    is the ring problem in phasor() below arriving through a different door.
    Three independent noise components projected onto the tangent plane carry
    no such constraint.

    YOU CANNOT COMB A SPHERE, so this field must vanish somewhere and the
    crests must swirl around those points. The count is a choice and the
    minimum is two: measured on a 200,000-point near-uniform sample, freq 0.3
    gives 6 cores, 0.5 gives 12, 0.8 gives 18 and 1.1 gives 31.
    [checked: phasor_check]
    """
    n = Perlin3(seed)
    v = np.stack([fbm(n, c * freq + 5.0, octaves=3, freq=1.0, boost=False),
                  fbm(n, c * freq + 61.0, octaves=3, freq=1.0, boost=False),
                  fbm(n, c * freq + 131.0, octaves=3, freq=1.0, boost=False)],
                 axis=-1)
    v = v - c * (v * c).sum(axis=-1, keepdims=True)
    ln = np.linalg.norm(v, axis=-1, keepdims=True)
    bad = ln[..., 0] < 1e-9
    if bad.any():
        alt = np.zeros_like(v)
        alt[..., 0] = 1.0
        alt = alt - c * (alt * c).sum(axis=-1, keepdims=True)
        v = np.where(bad[..., None], alt, v)
        ln = np.linalg.norm(v, axis=-1, keepdims=True)
    return v / np.maximum(ln, 1e-12)


def phasor(p, seed, wavelength=0.03, support=2.2, dir_freq=0.5, kernels=None,
           overlap=8.0, parts=False):
    """
    Long, locally parallel crests that TERMINATE and FORK. Range [-1, 1].

    `parts=True` also returns the complex sum as (out, re, im), which exists
    for exactly one caller: regress/phasor_check.py needs arg(P) and |P| to
    measure the dislocations and the packet overlap. The alternative was a
    second hand-written copy of this function inside the check, which is how
    a check and the thing it checks come to disagree -- the same reason
    sample_cube and pad_face each exist only once.

    ============================================================
     THE CONTOUR PROBLEM, WHICH THIS EXISTS TO SOLVE
    ============================================================

    dunes() builds crests as the ISO-CONTOURS of a smooth scalar field:

        phase = fbm(p) * A
        crest = (0.5 * (sin(phase) + 1)) ** 1.7

    Level sets of a scalar field are CLOSED CURVES AROUND ITS EXTREMA. At the
    amplitude that ships, A = 22, the crests are roughly 750 texels apart at
    2048 -- read off a render, not computed by anything here -- and the rings
    are far too big to notice, which is the only reason that construction has
    ever looked acceptable. [estimate] Turn A up towards a real
    dune wavelength and every extremum becomes the centre of a bullseye and
    the world reads as a contour map. The comparison is in
    out/dune_freq2.png and out/contour_fix.png.

    NO AMOUNT OF WARPING OR EXTRA OCTAVES FIXES IT. A warped field still has
    extrema and they still have rings around them. It is not a tuning failure,
    it is what an iso-contour is.

    WHY REAL DUNE FIELDS DO NOT LOOK LIKE THAT: their phase is not a
    single-valued function of position. Crests end. Two crests merge into one.
    Those are DISLOCATIONS -- points where the phase advances by 2*pi around a
    small loop -- and no field of the form sin(f(p)) can contain one, because
    f is single valued.

    That makes the two separable with no threshold to argue about: counted on
    one face at 1024, the old construction scores exactly 0 and this one
    scores 295, holding at 299 and 285 when the sampling is halved and
    doubled. A real defect stays put under refinement; aliasing would not.
    [checked: phasor_check]

    ============================================================
     WHAT THIS DOES INSTEAD
    ============================================================

    Phasor noise, after Tricard et al., SIGGRAPH 2019. Scatter oriented wave
    packets over the sphere and sum them AS COMPLEX NUMBERS:

        P(p) = sum_k  w_k(p) * exp( i * (2*pi * (p . t_k) / wavelength + phi_k) )

    with w_k a Gaussian window on the angle from kernel centre c_k, t_k the
    kernel's wave direction from tangent_field, and phi_k a random phase.
    Then the output is sin(arg(P)), which is Im(P) / |P|.

    Dividing by |P| is what separates this from plain Gabor noise: it makes
    the CONTRAST CONSTANT, where Gabor keeps the summed amplitude and fades
    wherever packets cancel, reading as blotchy. And the zeros of P are the
    dislocations -- they fall where packets of differing phase cancel, which
    is exactly where a crest should end or fork.

    `p . t_k` is used directly as the along-wave coordinate rather than a
    projected tangent offset: t_k is perpendicular to c_k, so for points
    inside the window the two agree to the accuracy the window cares about.

    SEAMLESS ACROSS CUBE FACES BY CONSTRUCTION, like every other function
    here: it is a function of the 3D direction and knows nothing about faces.

    RESOLUTION-INDEPENDENT. The kernel set depends on the seed and the
    wavelength, never on `res`, so the same world at 512 and at 2048 is the
    same dune field sampled more finely.

    ============================================================
     COST, AND THE CULLING THAT MAKES IT AFFORDABLE
    ============================================================

    A packet reaches `2.5 * support * wavelength` radians and no further, so
    most kernels cannot touch most of the array. The work is culled against
    SQUARE TILES. Culling against rows alone was tried and was worth almost
    nothing: a 64-row block of a 2048 face still spans the full width of the
    face, so its bounding cone is about half a radian and rules out little.
    Tiles took the measured pass from 14.4 s to 4.7 s, on a 700-row strip at
    2048 with 8000 kernels; nothing re-takes those timings. [estimate]

    THE CULL CANNOT CHANGE THE ANSWER. A point only ever receives from kernels
    within the cutoff; the cull only drops kernels that cannot be within it
    for any point in the tile; survivors are summed in index order either way.
    So splitting the array cannot move a bit, which is what makes this safe
    inside _face_height's strip loop -- and regress/phasor_check.py evaluates
    the same points whole and in pieces and compares exactly, rather than
    trusting the argument. [checked: phasor_check]

    `kernels` defaults to the count that gives `overlap` packets over an
    average point. Too few and the packets stop overlapping, |P| collapses in
    patches and the field goes to noise there rather than to isolated defects.
    """
    sigma = support * wavelength
    if kernels is None:
        # Sphere area over packet area, times the overlap wanted.
        kernels = int(max(64, round(overlap * 4.0 / (sigma * sigma))))

    rng = np.random.default_rng(seed)
    c = rng.normal(size=(kernels, 3))
    c /= np.linalg.norm(c, axis=1, keepdims=True)
    t = tangent_field(c, seed + 4409, dir_freq)
    phi = rng.random(kernels) * 2.0 * np.pi

    cutoff = 2.5 * sigma                    # exp(-6.25), two parts in a thousand
    cos_cut = np.cos(cutoff)
    k = 2.0 * np.pi / wavelength
    all_k = np.arange(kernels)

    shape = p.shape[:-1]
    re = np.zeros(shape)
    im = np.zeros(shape)

    TILE = 128
    if len(shape) == 2:
        boxes = [(slice(y, min(y + TILE, shape[0])),
                  slice(x, min(x + TILE, shape[1])))
                 for y in range(0, shape[0], TILE)
                 for x in range(0, shape[1], TILE)]
    else:
        step = TILE * TILE
        boxes = [(slice(y, min(y + step, shape[0])),)
                 for y in range(0, shape[0], step)]

    for box in boxes:
        sub = p[box]
        q = sub.reshape(-1, 3)
        if q.size == 0:
            continue
        mid = q.mean(axis=0)
        nm = np.linalg.norm(mid)
        if nm < 1e-9:
            near = all_k
        else:
            mid = mid / nm
            reach = np.arccos(np.clip(q @ mid, -1.0, 1.0)).max() + cutoff
            near = (all_k if reach >= np.pi
                    else np.nonzero((c @ mid) > np.cos(reach))[0])
        if near.size == 0:
            continue
        rb = np.zeros(q.shape[0])
        ib = np.zeros(q.shape[0])
        for j in near:
            dot = q @ c[j]
            m = dot > cos_cut
            if not m.any():
                continue
            th = np.arccos(np.clip(dot[m], -1.0, 1.0))
            w = np.exp(-(th / sigma) ** 2)
            ph = k * (q[m] @ t[j]) + phi[j]
            rb[m] += w * np.cos(ph)
            ib[m] += w * np.sin(ph)
        re[box] = rb.reshape(sub.shape[:-1])
        im[box] = ib.reshape(sub.shape[:-1])

    mag = np.sqrt(re * re + im * im)
    out = np.where(mag > 1e-12, im / np.maximum(mag, 1e-12), 0.0)
    return (out, re, im) if parts else out


def craters(p, seed, count, rmin, rmax, depth=1.0):
    """Impact craters: raised rim, flat floor. Placed on the sphere."""
    rng = np.random.default_rng(seed)
    out = np.zeros(p.shape[:-1])
    c = rng.normal(size=(count, 3))
    c /= np.linalg.norm(c, axis=1, keepdims=True)
    radii = rmin * (rmax/rmin) ** rng.random(count)
    for k in range(count):
        d = np.arccos(np.clip(p @ c[k], -1, 1)) / radii[k]
        m = d < 1.4
        if not m.any():
            continue
        dm = d[m]
        bowl = np.where(dm < 1.0, -(1.0 - dm**2) * 0.8, 0.0)
        rim = np.exp(-((dm - 1.0) / 0.22) ** 2) * 0.55
        out[m] += (bowl + rim) * depth * (radii[k] / rmax) ** 0.35
    return out


# ---------------------------------------------------------------- archetypes

def continental(p, seed):
    n = Perlin3(seed)
    q = warp(n, p * 1.6, 0.35, 1.1)
    base = fbm(n, q, octaves=9, freq=1.0)
    land = np.tanh(base * 2.6)
    mount = ridged(n, q * 2.1 + 5.0, octaves=8, freq=1.0)
    mask = np.clip((land - 0.02) * 3.0, 0, 1)
    h = land * 0.55 + mount * mask * 0.42
    sea = h < 0.0
    h[sea] *= 0.30                       # shallow, flat ocean basins
    return h


def highland(p, seed):
    n = Perlin3(seed)
    q = warp(n, p * 1.9, 0.5, 1.4)
    r = ridged(n, q, octaves=10, freq=1.2)
    b = fbm(n, q * 0.6 + 13.0, octaves=6, freq=1.0)
    return r * 0.75 + b * 0.45


def cratered(p, seed):
    n = Perlin3(seed)
    base = fbm(n, p * 1.3, octaves=7, freq=1.0) * 0.35
    big = craters(p, seed + 1, 26, 0.16, 0.42, depth=1.0)
    mid = craters(p, seed + 2, 150, 0.045, 0.16, depth=0.7)
    small = craters(p, seed + 3, 900, 0.012, 0.045, depth=0.45)
    return base + big * 0.8 + mid * 0.6 + small * 0.4


def canyon(p, seed):
    n = Perlin3(seed)
    q = warp(n, p * 1.4, 0.28, 0.9)
    plateau = fbm(n, q, octaves=8, freq=1.0)
    plateau = np.sign(plateau) * np.abs(plateau) ** 0.65
    channels = ridged(n, q * 3.0 + 21.0, octaves=7, freq=1.0)
    cut = np.clip((channels - 0.55) * 4.0, 0, 1)
    h = plateau * 0.7 - cut * 0.55
    h += craters(p, seed + 7, 40, 0.03, 0.11, depth=0.35)
    return h


def archipelago(p, seed):
    n = Perlin3(seed)
    # Low-frequency "shelf" decides where island groups may exist at all.
    shelf = fbm(n, warp(n, p * 0.8, 0.3, 0.7), octaves=5, freq=1.0)
    group = np.clip((shelf + 0.10) * 2.6, 0, 1)
    # Arcs ride the shelf; ridged noise at moderate scale gives chains.
    q = warp(n, p * 1.5, 0.35, 1.1)
    arcs = ridged(n, q + 9.0, octaves=6, freq=1.0)
    blob = fbm(n, q * 1.2 + 41.0, octaves=5, freq=1.0)
    raw = (arcs - 0.40) * 1.5 * group + blob * 0.18 * group
    # Steep smoothstep gives defined coastlines rather than a soft haze.
    e = np.clip(raw / 0.16, 0, 1)
    coast = e * e * (3 - 2 * e)
    interior = fbm(n, q * 3.5 + 27.0, octaves=7, freq=1.0)
    land = coast * (0.20 + 0.26 * np.clip(interior + 0.4, 0, 1.4))
    # Seamounts and basins so the ocean floor is not a flat plate.
    floor = fbm(n, q * 2.0 + 61.0, octaves=7, freq=1.0) * 0.08
    h = land + floor * (1.0 - coast) - 0.045
    deep = h < 0.0
    h[deep] *= 0.55
    return h


def _smoothstep(x):
    x = np.clip(x, 0.0, 1.0)
    return x * x * (3.0 - 2.0 * x)


def blend_plate_heights(scores, heights, width=0.015):
    """Blend all plates in the band; runner-up changes cannot create steps.

    Each contribution enters/leaves with zero weight. Isolated plate interiors
    retain their original height. Scores are dot products with site directions.
    """
    if width <= 0:
        raise ValueError("Plate blend width must be positive")
    best = scores.max(axis=-1)
    total = np.zeros_like(best)
    value = np.zeros_like(best)
    for i, height in enumerate(heights):
        weight = _smoothstep(1.0 - (best - scores[..., i]) / width)
        total += weight
        value += weight * height
    return value / total


def shattered(p, seed):
    """
    A shell blown apart from the inside: fragments left at different levels,
    with deep cracks opened between them.

    WHAT THIS USED TO BE, AND WHY IT WAS WRONG

    The first version got the boundaries upside down. Both of its boundary
    terms were ADDED --

        scarp = clip(1 - edge*260, 0, 1)**1.5   at +0.22
        apron = clip(1 - edge*45,  0, 1)**2.2   at +0.16

    -- so every crack came out as a raised welt with a hairline ridge along its
    crest, when what the world is named for is a groove going DOWN.

    Separately, the fragments came from

        plate = heights[argmax(d)]

    which is a STEP FUNCTION of position: crossing a boundary, the ground
    jumped by up to two thirds of the field's range over ZERO distance. A step
    lands entirely inside whichever texel the boundary falls in, so every plate
    edge was a vertical wall one texel wide -- about 35 m of ground carrying
    three kilometres of drop on a 90 km world. Seen from orbit the horizon sawed
    through those walls and the planet had a serrated limb.

    Three things were tried against the symptom before the cause was found, and
    each is worth recording because each looked plausible: dropping a noise
    octave (moved the 99th-percentile slope by 0.1 degrees), supersampling
    (cannot help -- box-averaging a step of height H leaves H/2 in the next
    texel, and a 15x reduction was needed), and widening the scarp while leaving
    the step underneath it (the step simply reappeared). What found it was an
    ablation: removing the scarp term alone took the 99th percentile from 79.2
    to 56.2 degrees, and no other term moved it by more than a degree.

    WHAT IT IS NOW

      THE FRAGMENTS STILL STAND AT DIFFERENT LEVELS. That is the whole look and
      it is kept, at very nearly the original amplitude. What changed is that
      the transition has a WIDTH: each point blends all nearby fragments with
      continuous weights over a narrow band, so a plate edge is a
      steep wall roughly a dozen texels across instead of a discontinuity no
      texel can hold. Fragment interiors are untouched -- blending only bites
      within the band, so the level differences are exactly as pronounced as
      before.

      THE CRACKS GO DOWN. The two boundary terms are subtracted now: a deep
      narrow groove with a wider gentle downwarp leading into it.

      Export checks the actual normalized samples at the requested resolution,
      including face boundaries; feature width in score units alone does not
      guarantee a minimum width in map pixels.
    """
    rng = np.random.default_rng(seed)
    n = Perlin3(seed)
    sites = rng.normal(size=(48, 3))
    sites /= np.linalg.norm(sites, axis=1, keepdims=True)
    heights = rng.random(48) * 2 - 1

    q = warp(n, p, 0.22, 2.0)
    qn = q / np.linalg.norm(q, axis=-1, keepdims=True)
    d = qn @ sites.T

    # Nearest and second-nearest fragment, and the gap between them. The gap is
    # zero exactly on a boundary and grows into a fragment's interior, so it
    # serves as both the wall's ramp coordinate and the crack's profile.
    top2 = np.argpartition(d, -2, axis=-1)[..., -2:]
    a2 = np.take_along_axis(d, top2, axis=-1)
    swap = a2[..., 0] > a2[..., 1]
    i1 = np.where(swap, top2[..., 0], top2[..., 1])
    edge = np.abs(a2[..., 1] - a2[..., 0])

    plate = blend_plate_heights(d, heights)

    crack = _smoothstep(1.0 - edge * 40.0)
    trough = _smoothstep(1.0 - edge * 18.0)

    tilt = (qn * sites[i1]).sum(axis=-1)
    interior = fbm(n, q * 2.4 + 31.0, octaves=8, freq=1.0)
    fine = ridged(n, q * 6.0 + 77.0, octaves=6, freq=1.0)

    return (plate * 0.30
            + tilt * plate * 0.14
            + interior * 0.30
            + fine * 0.10
            - trough * 0.14
            - crack * 0.26)


def volcanic(p, seed):
    """Shield volcanoes with summit calderas over ridged lava plains. Alien."""
    n = Perlin3(seed)
    rng = np.random.default_rng(seed + 5)
    q = warp(n, p * 1.7, 0.32, 1.2)
    plains = fbm(n, q, octaves=8, freq=1.0) * 0.30
    flows = ridged(n, q * 3.2 + 17.0, octaves=7, freq=1.0)
    h = plains + np.clip(flows - 0.5, 0, None) * 0.35

    # Shield cones: broad, low-angle, with a caldera punched in the summit.
    sites = rng.normal(size=(14, 3))
    sites /= np.linalg.norm(sites, axis=1, keepdims=True)
    radii = 0.10 + rng.random(14) * 0.16
    for k in range(14):
        d = np.arccos(np.clip(p @ sites[k], -1, 1)) / radii[k]
        m = d < 1.3
        if not m.any():
            continue
        dm = d[m]
        cone = np.exp(-(dm ** 1.7) * 2.2) * 0.55
        caldera = -np.exp(-((dm / 0.16) ** 2)) * 0.42
        h[m] += cone + caldera
    return h


def glacial(p, seed):
    """Smooth ice shell scored by fracture lineaments. Europa."""
    n = Perlin3(seed)
    q = warp(n, p * 1.1, 0.18, 0.8)
    base = fbm(n, q, octaves=6, freq=1.0, gain=0.42) * 0.30
    # Fractures: thin, deep, and long. Ridged noise inverted into grooves.
    f1 = ridged(n, q * 2.2 + 13.0, octaves=5, freq=1.0)
    f2 = ridged(n, q * 4.6 + 61.0, octaves=4, freq=1.0)
    grooves = np.clip(f1 - 0.62, 0, None) * 1.9 + np.clip(f2 - 0.70, 0, None) * 1.1
    return base - grooves * 0.30


def dunes(p, seed, crests="phasor"):
    """
    Long parallel dune trains, low relief, warped by terrain. Pertam.

    THE CRESTS ARE PHASOR NOISE NOW, AND THE OLD PATH IS STILL HERE.

    This function used to draw its crests as the ISO-CONTOURS of a smooth
    field, and the docstring said why a globally linear phase was rejected in
    favour of that: on a sphere, bands of `p . axis` tighten into concentric
    rings at two antipodal points and the planet reads as a contour map. That
    reasoning was right about the linear phase and wrong to stop there.
    ISO-CONTOURS HAVE THE SAME DISEASE, just distributed: level sets of any
    scalar field close into rings around EVERY extremum, not around two poles.

    It never showed because the amplitude was 22, which puts the crests
    roughly 750 texels apart at 2048 -- not dune trains at all but planet-scale
    swells, too broad for the rings to read. Turned up to a real dune
    wavelength it becomes a fingerprint. That spacing was read off a render;
    nothing in this tree computes it. See phasor() for the part that IS
    measured, and out/dune_freq2.png for the picture. [estimate]

    So `crests="phasor"` builds them out of oriented wave packets instead,
    which gives crests that END and FORK. The default wavelength of 0.030
    radians is about 39 texels at 2048, which on a 90 km world is 2.7 km --
    the spacing of real linear dunes rather than a number that looked nice.
    Both of those are arithmetic on the constants beside them, not
    observations. [estimate]

    `crests="legacy"` IS THE SHIPPED WORLD AND MUST STAY BIT-IDENTICAL.
    Procedural Systems' Dunes maps were generated by the old path and are not
    being regenerated: the terrain under anybody's base does not move for a
    cosmetic improvement to a tool. So the old expression stays here exactly
    as it was, and regress/phasor_check.py regenerates a face through it and
    correlates against the shipped PNG to prove it still comes out the same
    world. [checked: phasor_check]
    """
    n = Perlin3(seed)
    if crests == "legacy":
        # Signed sine, not |sin|. The absolute value doubles the frequency into
        # sharp V-grooves that read as contour lines; a signed wave raised to a
        # power gives the broad crest and long windward slope of a real dune.
        # THIS IS THE SHIPPED EXPRESSION. Do not tidy it.
        phase = fbm(n, p * 1.15 + 3.0, octaves=3, freq=1.0) * 22.0
        crest = (0.5 * (np.sin(phase) + 1.0)) ** 1.7
        amp = 0.26
    else:
        # A separate seed offset so the crest field does not correlate with the
        # supply and swell drawn from the same Perlin3 below.
        crest = (0.5 * (phasor(p, seed + 8117, wavelength=0.030) + 1.0)) ** 1.7
        # 0.035, NOT THE LEGACY 0.26. That amplitude was set for crests
        # hundreds of texels apart; these are about 39, and height over spacing
        # is what a slope is. Carrying 0.26 across put the dunes at tens of
        # degrees and, on the C# side where the same mistake was made first,
        # the span solver answered by collapsing the world's vertical range to
        # 0.046 -- a flat planet, to make room for absurd dunes. Real linear
        # dunes stand about 8 per cent as tall as their spacing.
        amp = 0.035
    # Dune fields are patchy: interdune flats where the supply runs out.
    supply = np.clip(fbm(n, p * 1.4 + 51.0, octaves=5, freq=1.0) * 2.0 + 0.45, 0, 1)
    swell = fbm(n, warp(n, p * 0.9, 0.25, 0.8) + 29.0, octaves=6, freq=1.0)
    return swell * 0.30 + crest * supply * amp


def mesa(p, seed):
    """Flat-topped plateaus separated by sharp scarps. Mars."""
    n = Perlin3(seed)
    q = warp(n, p * 1.5, 0.26, 1.0)
    base = fbm(n, q, octaves=8, freq=1.0)
    steps = 5.0
    # Quantise into terraces, then blend a sliver of the smooth field back so
    # the risers are not perfectly vertical (which reads as a rendering fault).
    terraced = np.floor(base * steps) / steps
    blend = np.clip((base * steps) % 1.0, 0, 1) ** 6
    h = (terraced + blend / steps) * 0.75
    h += fbm(n, q * 4.0 + 37.0, octaves=6, freq=1.0) * 0.06
    return h


def tundra(p, seed):
    """Rolling lowland with lake basins and snow-capped rises. EarthLike."""
    n = Perlin3(seed)
    rng = np.random.default_rng(seed + 11)
    q = warp(n, p * 1.2, 0.30, 0.9)
    roll = fbm(n, q, octaves=8, freq=1.0, gain=0.46)
    h = np.sign(roll) * np.abs(roll) ** 1.35 * 0.55
    # Shallow lake basins: wide, flat-bottomed depressions.
    sites = rng.normal(size=(40, 3))
    sites /= np.linalg.norm(sites, axis=1, keepdims=True)
    radii = 0.05 + rng.random(40) * 0.13
    for k in range(40):
        d = np.arccos(np.clip(p @ sites[k], -1, 1)) / radii[k]
        m = d < 1.6
        if not m.any():
            continue
        # Irregular rim: without this the basins read as circular punctures.
        wobble = 1.0 + 0.40 * fbm(n, p[m] * 7.0 + k * 3.7, octaves=3, freq=1.0)
        dm = d[m] * wobble
        h[m] -= (1.0 / (1.0 + np.exp((dm - 0.75) * 6.0))) * 0.20
    return h


def basin(p, seed):
    """Ancient impact basins (maria) with later small craters. Moon."""
    n = Perlin3(seed)
    base = fbm(n, p * 1.1, octaves=7, freq=1.0) * 0.28
    big = craters(p, seed + 21, 6, 0.30, 0.55, depth=1.2)
    mid = craters(p, seed + 22, 90, 0.05, 0.18, depth=0.6)
    small = craters(p, seed + 23, 700, 0.012, 0.05, depth=0.4)
    return base + big * 0.9 + mid * 0.5 + small * 0.35


def methane(p, seed):
    """
    Titan: polar methane seas, equatorial dune fields, dissected uplands.

    WHAT WAS WRONG WITH THE FIRST VERSION, MEASURED RATHER THAN FELT.

    It read "Titan is almost flat: compress relief hard", and did:

        h = sign(base) * |base| ** 1.5 * 0.40
        h[h < -0.02] = -0.02 + (h + 0.02) * 0.12

    Both of those crush gradient. The 1.5 power flattens everything that is
    not already extreme, and the second line took the whole of the low ground
    -- most of the world -- down to a twelfth of its depth. The result was the
    flattest thing in either mod: slope p99 11.0 against Keen's own Titan at
    34.4, re-measured at OUR span so the height range is out of the
    comparison. Three times flatter than the moon it inherits from.

    AND THE SPAN WAS NEVER THE PROBLEM, which is the part worth keeping. This
    world's HillParams span is 0.050 -- identical to Keen's Pertam, which
    nobody calls flat, and Pertam measures p99 55.7 on the same ruler. A low
    vertical range is the archetype and it has not changed. What changed is
    that something is now happening inside it. [checked: check_slope]

    THE LANDFORMS

    1. POLAR SEAS. Kraken, Ligeia and Punga all sit within about 20 degrees of
       the north pole. So the low ground is placed AT THE POLES rather than
       wherever the noise happened to dip, and one spherical water radius then
       floods the poles and nothing else. That is the shape of every
       photograph of Titan, and it is also the only way a mod that gets a
       single sea radius per planet can have seas that are anywhere in
       particular.

    2. DISSECTED UPLANDS. Titan has a methane hydrological cycle and its
       drainage networks are the clearest sign of it. A ridged field is a
       CONNECTED network of lines, so subtracting a power of it carves a
       connected network of valleys rather than a scatter of unrelated dents.
       The power is 2.0, which narrows the valleys and steepens their walls;
       at 1.6 the same amount of carving spent itself on width instead and the
       steep tail came in short. This is the landform that does the work here.

    3. AN EQUATORIAL SWELL, AND IT IS NOT DUNES, WHICH IS WHY IT IS NOT CALLED
       THAT. The first draft of this said "equatorial dune seas -- Belet,
       Shangri-La and Fensal", using dunes()'s crest construction. Looking at
       a render rather than at a statistic settled it: that construction puts
       its crests roughly 750 texels apart at 2048, three or four wavelengths
       across a whole face. They are planet-scale swells, not dune trains.
       That spacing was read off the picture; nothing in this tree computes
       it. [estimate]

       Pushing the phase up to a real dune wavelength was tried, at 40 to 60
       texels, and it fails the way dunes()'s own docstring warns: the crests
       are ISO-CONTOURS of a scalar field, so they close into concentric rings
       around every extremum, and at full amplitude the equatorial band reads
       as a fingerprint laid over the world. The rendered comparison is in
       out/methane_dunes_true.png.

       So the swell stays at the wavelength where it is invisible as an
       artefact and reads as broad relief, and the word "dunes" does not
       appear in what this world claims to have. THE SAME MEASUREMENT APPLIES
       TO THE Dunes ARCHETYPE, whose docstring says "long parallel dune
       trains" -- see STATE.md.

    Every term is a function of the 3D direction, so this is seamless across
    face boundaries by construction, exactly as before.
    """
    n = Perlin3(seed)
    q = warp(n, p * 0.9, 0.28, 0.7)

    # Continental form.
    h = fbm(n, q, octaves=7, freq=1.0, gain=0.48) * 0.55

    # Polar low. |y| is latitude; the ramp runs from 33 to 52 degrees.
    lat = np.abs(p[..., 1])
    pole = _smoothstep(np.clip((lat - 0.55) / 0.30, 0.0, 1.0))
    h = h - pole * 0.30

    # Dissected uplands. `upland` keeps the knife out of the sea floors, which
    # have no rivers on them.
    # 0.60, not 0.50. At 0.50 the six-face slope came out p99 30.3 against
    # Keen's Titan at 34.4 on the same ruler -- most of the way, but still the
    # bottom of the range this was aimed at.
    net = ridged(n, q * 3.4 + 13.0, octaves=7, freq=1.0)
    upland = np.clip((h + 0.05) / 0.28, 0.0, 1.0)
    h = h - np.clip(net, 0.0, None) ** 2.0 * 0.60 * upland

    # The equatorial swell. Broad relief, deliberately not dune-scale.
    phase = fbm(n, p * 1.15 + 3.0, octaves=3, freq=1.0, boost=False) * 22.0
    crest = (0.5 * (np.sin(phase) + 1.0)) ** 1.7
    supply = np.clip(fbm(n, p * 1.4 + 51.0, octaves=5, freq=1.0) * 2.0 + 0.45,
                     0.0, 1.0)
    equator = 1.0 - _smoothstep(np.clip((lat - 0.10) / 0.45, 0.0, 1.0))
    dry = np.clip((h + 0.16) / 0.10, 0.0, 1.0)
    h = h + crest * supply * equator * dry * 0.115

    # Fine roughness. Ground is not smooth at the hundred-metre scale, and
    # p99.9 is measured one texel at a time -- a field with no detail there
    # renders as a surface rather than as terrain.
    h = h + fbm(n, q * 6.0 + 19.0, octaves=6, freq=1.0) * 0.045

    # Sea floors are flat, but not crushed: 0.18, not the old 0.12, so the
    # drowned valley mouths stay visible through the methane instead of the
    # sea reading as a mirror laid over the world.
    lo = h < -0.16
    h[lo] = -0.16 + (h[lo] + 0.16) * 0.18
    return h


def rift(p, seed):
    """Rugged ice crust split by long deep rift valleys. Triton."""
    n = Perlin3(seed)
    q = warp(n, p * 1.4, 0.34, 1.1)
    massif = ridged(n, q, octaves=9, freq=1.0) * 0.55
    relief = fbm(n, q * 0.8 + 7.0, octaves=7, freq=1.0) * 0.42
    # Rifts follow contours of a smooth field, same trick as the dune crests:
    # it keeps them long and locally parallel instead of blobby.
    guide = fbm(n, p * 0.9 + 43.0, octaves=3, freq=1.0)
    cut = np.exp(-((guide / 0.055) ** 2)) * 0.75
    h = massif + relief - cut
    # Rift floors are flat-bottomed, not V-shaped.
    floor = h < -0.30
    h[floor] = -0.30 + (h[floor] + 0.30) * 0.20
    return h


ARCHETYPES = {
    "Continental":  continental,
    "Highland":     highland,
    "Cratered":     cratered,
    "Canyon":       canyon,
    "Archipelago":  archipelago,
    "Shattered":    shattered,
    "Volcanic":     volcanic,
    "Glacial":      glacial,
    "Dunes":        dunes,
    "Mesa":         mesa,
    "Tundra":       tundra,
    "Basin":        basin,
    "Methane":      methane,
    "Rift":         rift,
}


# ---- second wave: Terminator and Spire -----------------------------------
# Defined in newarch.py so the cellular-noise primitive they need lives with
# them. Imported here so `python3 gen_planet_maps.py <out> Terminator` works
# exactly like it does for the original fourteen.
try:
    from .newarch import ARCHETYPES as _NEW
    ARCHETYPES.update(_NEW)
except ImportError:
    pass

# ---- the four moons -------------------------------------------------------
# Same reason: moonarch.py holds the cellular tessellation the ice worlds need,
# and importing it here means every list of archetypes in this program is the
# whole set rather than whichever wave somebody remembered.
try:
    from .moonarch import ARCHETYPES as _MOONS
    ARCHETYPES.update(_MOONS)
except ImportError:
    pass

# ---- next-gen plate tectonics + ETOPO5 hypsometry ------------------------
try:
    from .tectonics import ARCHETYPES as _TECT
    ARCHETYPES.update(_TECT)
except ImportError:
    pass


# ---------------------------------------------------------------- output

# SE requires: resolution divisible by 8, and the quotient a power of 4.
# So 8*4^k -> 32, 128, 512, 2048, 8192. 1024 FAILS: 1024/8 = 128, and 128 is
# not a power of 4. The game still loads such a map but logs
#   "Cannot build prunning tree for heightmap face ..."
# and disables voxel optimisations, which is expensive on a busy server.
VALID_RES = (32, 128, 512, 2048, 8192)


STRIP_ROWS = 256


def _face_height(fn, face, seed, res):
    """Evaluate one face in horizontal strips and stitch the result."""
    out = np.empty((res, res), dtype=np.float64)
    for y0 in range(0, res, STRIP_ROWS):
        y1 = min(y0 + STRIP_ROWS, res)
        out[y0:y1] = fn(face_dirs(face, res, y0, y1), seed)
    return out


def generate(name, fn, seed, res, outroot, hill_span=None, hill_min=-0.1,
             wall_angle=80.0):
    if res not in VALID_RES:
        raise ValueError(
            "resolution %d is invalid; SE needs one of %s" % (res, VALID_RES))
    global DETAIL_BOOST
    DETAIL_BOOST = 1 if res >= 2048 else 0
    faces = {}
    lo, hi = np.inf, -np.inf
    for f in FACES:
        h = _face_height(fn, f, seed, res)
        faces[f] = h
        lo = min(lo, h.min()); hi = max(hi, h.max())

    span = max(hi - lo, 1e-9)
    normalized = {f: (faces[f] - lo) / span for f in FACES}
    # Guard the final normalized surface, not the raw noise. The default
    # minimum radius is conservative; callers with definitions should pass
    # their actual HillParams.Min. Unknown archetypes need an explicit span.
    from . import wall_guard
    if hill_span is None:
        from .gen_mat import HILL_SPAN
        if name not in HILL_SPAN:
            raise ValueError("Supply hill_span to validate " + name)
        hill_span = HILL_SPAN[name]
    normalized, _ = wall_guard.repair(normalized, hill_span, hill_min, wall_angle)
    encoded = {f: np.rint(np.clip(normalized[f], 0, 1) * 65535).astype(np.uint16)
               for f in FACES}
    quantized = {f: encoded[f].astype(np.float64) / 65535 for f in FACES}
    result = wall_guard.audit(quantized, hill_span, hill_min, wall_angle)
    if result['bad_pixels'] or result['fin_pixels']:
        raise ValueError("Terrain failed the wall guard: " + str(result))
    outdir = os.path.join(outroot, name)
    os.makedirs(outdir, exist_ok=True)
    for f in FACES:
        write_png16(os.path.join(outdir, f + ".png"), encoded[f])
    return faces, (lo, hi)


def write_png16(path, arr):
    """
    16-bit grayscale PNG, no external deps.

    FILTERED. This used to write filter type 0 on every row -- no filtering at
    all -- which is the simplest correct PNG you can write and the largest.
    Terrain is the ideal case for filtering: neighbouring texels differ by a
    few hundred out of 65,535, so subtracting the pixel above turns a map full
    of large numbers into a map full of small ones and zlib eats it.

    Measured over eight faces from eight different worlds: 57.6 MB unfiltered
    against 37.7 MB filtered, and the decoded pixels are identical. Across the
    whole set that is 724 MB of heightmaps down to about 474 MB -- a quarter of
    a gigabyte off the download, with nothing lost.
    Measured once, on maps or a build this replaced; no harness reproduces it.
    [estimate]

    The filter is chosen per row, which is what the format is for: PNG stores
    one filter byte per scanline precisely so an encoder can pick. The choice
    uses the sum of absolute differences heuristic from the PNG specification's
    own encoder notes.

    TWO CANDIDATES, NOT FIVE: None and Up. This used to say the choice included
    Paeth and that it "is not always the winner", which was wrong twice over --
    Paeth was computed and then never read, so it was never in the running, and
    five full-row array operations per scanline were being thrown away inside
    the very loop this file worries about elsewhere. On a flat sea floor Up
    produces a row of zeros and nothing beats that, which is the case the
    two-candidate choice exists for.
    """
    import zlib, struct
    h, w = arr.shape
    be = arr.astype(">u2").tobytes()
    stride = w * 2
    bpp = 2                                   # 16-bit grey: two bytes a pixel

    raw = bytearray()
    prev = np.zeros(stride, np.int16)
    for y in range(h):
        cur = np.frombuffer(be, np.uint8, count=stride,
                            offset=y * stride).astype(np.int16)

        left = np.zeros(stride, np.int16); left[bpp:] = cur[:-bpp]
        up = prev
        upleft = np.zeros(stride, np.int16); upleft[bpp:] = prev[:-bpp]

        pa = np.abs(up - upleft)
        pb = np.abs(left - upleft)
        pc = np.abs(left + up - 2 * upleft)
        paeth = np.where((pa <= pb) & (pa <= pc), left,
                         np.where(pb <= pc, up, upleft))

        # TWO FILTERS, NOT FIVE, AND THE READER IS THE REASON.
        #
        # Measured on a real 2048 face: unfiltered 7.38 MB, none-or-up 5.48,
        # all five 5.38. The last three types are worth 0.1 MB in twenty, and
        # they cost something a file size does not show -- Sub, Average and
        # Paeth each reconstruct a byte from the byte two places to its LEFT,
        # which is a sequential scan along every row, and in Python that is
        # seven seconds a face to read back. None and Up are whole-array
        # operations in both directions.
        # Measured once, on maps or a build this replaced; no harness
        # reproduces it. [estimate]
        #
        # A generator whose own output takes a minute to re-read is a
        # generator nobody iterates with.
        best = None
        for ftype, pred in ((0, None), (2, up)):
            d = cur if pred is None else (cur - pred)
            d = (d & 0xFF).astype(np.uint8)
            # Signed sum of absolute values: bytes near 0 or 255 are both
            # "small" once zlib sees them as deltas.
            score = int(np.abs(d.astype(np.int8).astype(np.int32)).sum())
            if best is None or score < best[0]:
                best = (score, ftype, d)

        raw.append(best[1])
        raw += best[2].tobytes()
        prev = cur

    def chunk(tag, data):
        c = struct.pack(">I", len(data)) + tag + data
        return c + struct.pack(">I", zlib.crc32(tag + data) & 0xffffffff)
    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 16, 0, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(bytes(raw), 6))
    png += chunk(b"IEND", b"")
    with open(path, "wb") as fh:
        fh.write(png)


def check_seams(fn, seed, res=64):
    """Sample each face edge and its neighbour across the shared edge."""
    vals = {}
    for f in FACES:
        p = face_dirs(f, res)
        vals[f] = (p, fn(p, seed))
    worst = 0.0
    for f, (p, h) in vals.items():
        for edge, (pe, he) in [("top", (p[0], h[0])), ("bot", (p[-1], h[-1])),
                               ("lef", (p[:, 0], h[:, 0])), ("rig", (p[:, -1], h[:, -1]))]:
            for g, (pg, hg) in vals.items():
                if g == f:
                    continue
                for pge, hge in [(pg[0], hg[0]), (pg[-1], hg[-1]),
                                 (pg[:, 0], hg[:, 0]), (pg[:, -1], hg[:, -1])]:
                    d = np.linalg.norm(pe[:, None, :] - pge[None, :, :], axis=-1)
                    close = d.min(axis=1)
                    if close.max() < 3.0 / res:
                        j = d.argmin(axis=1)
                        worst = max(worst, np.abs(he - hge[j]).max())
    return worst


if __name__ == "__main__":
    import sys
    res = int(sys.argv[1]) if len(sys.argv) > 1 else 2048
    seed = int(sys.argv[2]) if len(sys.argv) > 2 else 20260814
    outroot = sys.argv[3] if len(sys.argv) > 3 else "/home/claude/out/Data/PlanetDataFiles"
    for i, (name, fn) in enumerate(ARCHETYPES.items()):
        f, rng_ = generate(name, fn, seed + i * 7919, res, outroot)
        print(f"{name:14s} range {rng_[0]:+.3f}..{rng_[1]:+.3f}  -> {outroot}/{name}/")
