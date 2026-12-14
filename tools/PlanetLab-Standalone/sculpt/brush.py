#!/usr/bin/env python3
"""
A sculpting brush for a cube-mapped planet, and the layer stack under it.

This is the spike behind MUDBOX_EDITOR.md. It exists to answer one question
with measurements instead of promises: can a hand-sculpting tool touch a
planet without putting seams in it?

THE ANSWER IS YES, AND NOT BECAUSE OF CARE. It is yes because of a choice of
formulation, and the choice is the whole design:

    A BRUSH NEVER LEARNS WHICH FACE IT IS ON.

Everything a stroke does is a function of the angle between a texel's
direction and the brush centre's direction. There is no face index in the
falloff, no (u,v) distance, no per-face pass, no stitching afterwards. A
texel one step to the left of a face's left edge is not a special case; it is
a direction like any other, and it happens to be stored on a different face.

That is the same principle already load-bearing in gen_planet_maps.face_dirs
and Cube.Dir: an index off the side of a face is still a direction. What is
new here is applying it to an operation the USER aims, rather than one a
noise function evaluates everywhere at once.

WHY THAT IS NOT OBVIOUS, AND WHY THE CHECK EXISTS

The natural way to write a sculpting brush is the wrong way. You have the
face under the cursor, you have a (u,v) hit on it, so you loop over texels of
that face within some radius in (u,v) and deposit. It works, it is fast, it
looks correct in a screenshot, and it is wrong twice over:

    IT STOPS AT THE FACE EDGE. Half a brush lands, the other half does not
    exist. A hard edge appears exactly on the cube seam.

    ITS RADIUS IS NOT A RADIUS. A cube face is a gnomonic projection, so
    equal (u,v) distance is not equal angle. Area goes as 1/r^3 with
    r = sqrt(1+u^2+v^2), which makes the centre cell of a face 3^(3/2) =
    5.196 times the solid angle of a corner cell in the limit, and 5.18 at
    the 512 the maps are built at. [checked: sculpt_check] A brush of fixed
    (u,v) radius is physically a different size depending on where you put
    it, and the two halves of a brush straddling an edge disagree about
    their own size -- so even after you fix the first fault by looping over
    the neighbouring faces too, you get a kink instead of a cut.

Both are avoided by never introducing (u,v) into the operation at all.

WHAT IS DELIBERATELY NOT OPTIMISED

There is no spatial cull. A stroke step tests every texel of all six faces
against the cap. That is 6*res^2 dot products with no transcendental in the
inner test -- the comparison is against cos(radius), not acos of anything.

That is a decision, not an oversight. The last spatial index written in this
project (Phasor's coarse-cubemap packet index) estimated a cell's radius from
a flat-plane diagonal, silently dropped packets, and was caught only because
phasor_agree.py held it to 1e-12 against the python original. A cull here
would be the same shape of bug, in a tool where the symptom is "the brush
sometimes does not reach", which a user would report as flakiness and never
as a bug. brute() below measures what the pass actually costs so the decision
can be revisited against a number rather than a feeling.
"""

import numpy as np

from sculpt import tips

FACES = ["front", "back", "left", "right", "up", "down"]

# The angle from a face's own axis to its furthest corner: acos(1/sqrt(3)).
# Every direction on a face is within this of the face's axis, and a direction
# further than this from an axis is certainly not on that face.
FACE_HALF_ANGLE = np.arccos(1.0 / np.sqrt(3.0))


def face_dirs(face, res):
    """Unit directions for the texel centres of a face.

    THE SAME FORMULA AS gen_planet_maps.face_dirs, and it has to be: an editor
    that disagreed with the generator about where texel (3,7) points would put
    a stroke half a texel away from where the terrain under it is, and the
    error would be invisible until a stroke was compared against the map it
    was drawn on.
    """
    i = (np.arange(res, dtype=np.float64) + 0.5) / res
    s = 2.0 * i - 1.0
    t = 2.0 * i - 1.0
    S, T = np.meshgrid(s, t)
    one = np.ones_like(S)

    if face == "front":    x, y, z = -S, -T, -one
    elif face == "back":   x, y, z = S, -T, one
    elif face == "left":   x, y, z = one, -T, -S
    elif face == "right":  x, y, z = -one, -T, S
    elif face == "up":     x, y, z = -S, one, -T
    elif face == "down":   x, y, z = S, -one, -T
    else: raise ValueError(face)

    v = np.stack([x, y, z], axis=-1)
    v /= np.linalg.norm(v, axis=-1, keepdims=True)
    return v


def dir_at(face, res, col, row):
    """The direction of arbitrary texel indices, one per element, off-face allowed.

    face_dirs walks a whole face; gen_planet_maps.face_dirs_at takes a row list
    and a column list and meshgrids them. This takes MATCHED PAIRS, because the
    erosion brushes need the direction of "the neighbour of that particular
    cell" for a scattered set of cells, and a meshgrid of those would be the
    square of what is wanted.

    Same formula as everywhere else -- s = 2*(k + 0.5)/res - 1 -- and the same
    licence to pass an index off the side of the face, because that is still a
    direction and locate_cube will say which face really owns it.
    """
    s = 2.0 * (np.asarray(col, dtype=np.float64) + 0.5) / res - 1.0
    t = 2.0 * (np.asarray(row, dtype=np.float64) + 0.5) / res - 1.0
    one = np.ones_like(s)
    if face == "front":    x, y, z = -s, -t, -one
    elif face == "back":   x, y, z = s, -t, one
    elif face == "left":   x, y, z = one, -t, -s
    elif face == "right":  x, y, z = -one, -t, s
    elif face == "up":     x, y, z = -s, one, -t
    elif face == "down":   x, y, z = s, -one, -t
    else: raise ValueError(face)
    v = np.stack([x, y, z], axis=-1)
    v /= np.linalg.norm(v, axis=-1, keepdims=True)
    return v


_DIR_CACHE = {}


def dirs(face, res):
    """face_dirs, remembered. A stroke is many steps at one resolution."""
    key = (face, res)
    d = _DIR_CACHE.get(key)
    if d is None:
        d = face_dirs(face, res)
        _DIR_CACHE[key] = d
    return d


FACE_AXIS = {
    "front": np.array([0.0, 0.0, -1.0]),
    "back":  np.array([0.0, 0.0, 1.0]),
    "left":  np.array([1.0, 0.0, 0.0]),
    "right": np.array([-1.0, 0.0, 0.0]),
    "up":    np.array([0.0, 1.0, 0.0]),
    "down":  np.array([0.0, -1.0, 0.0]),
}


def faces_touched(centre, radius):
    """Which faces a cap of this angular radius can possibly reach.

    CONSERVATIVE BY CONSTRUCTION, and that word is doing work. Every direction
    lying on face f is within FACE_HALF_ANGLE of f's axis; so if the cap centre
    is further than radius + FACE_HALF_ANGLE from that axis, no direction can
    be both on the face and in the cap. The converse is not claimed -- this may
    return a face the cap misses, which costs a wasted pass and nothing else.

    A cull that can only over-include cannot drop part of a stroke. The check
    still verifies it against all six faces, because "cannot" is a claim about
    code that has to be true of the code as written.
    """
    c = np.asarray(centre, dtype=np.float64)
    c = c / np.linalg.norm(c)
    lim = np.cos(min(np.pi, radius + FACE_HALF_ANGLE))
    out = []
    for f in FACES:
        if float(np.dot(c, FACE_AXIS[f])) >= lim:
            out.append(f)
    return out


def falloff(u, hardness=2.0):
    """Brush profile over u = angle/radius, 1 at the centre and 0 at the rim.

    (1 - u^2)^hardness. It reaches zero with zero slope, which matters more
    than the exact shape: a profile that arrives at the rim with slope leaves a
    visible circular crease at the edge of every dab, and repeated dabs turn
    that crease into a scale pattern nobody asked for.

    hardness 1 is broad, 2 is Mudbox's default feel, 8 is nearly a chisel.
    """
    u = np.clip(u, 0.0, 1.0)
    return (1.0 - u * u) ** hardness


def cap(centre, radius, res, face):
    """The texels of `face` inside the cap, and their angles from the centre.

    Returns (mask, angle) where angle is only meaningful where mask is set.

    THE TEST IS ON THE COSINE, NOT THE ANGLE. arccos over 6*res^2 texels
    (the count is arithmetic on res, not a measurement [estimate]) is
    the single most expensive thing a naive version of this does, and it is
    pure waste: cos is monotone decreasing on [0, pi], so `dot >= cos(radius)`
    selects exactly the same set as `arccos(dot) <= radius`, without the
    transcendental. arccos is then paid only on the texels that are actually
    in the brush.
    """
    c = np.asarray(centre, dtype=np.float64)
    c = c / np.linalg.norm(c)
    d = dirs(face, res)
    dot = d @ c
    mask = dot >= np.cos(radius)
    ang = np.zeros_like(dot)
    if mask.any():
        # Clipped because dot can exceed 1 by an ulp after normalisation, and
        # arccos of 1+1e-16 is nan, which would poison one texel per stroke.
        ang[mask] = np.arccos(np.clip(dot[mask], -1.0, 1.0))
    return mask, ang


def weights(centre, radius, res, hardness=2.0, only=None,
            tip=None, up=None, twist=0.0, tip_args=None, reach=None):
    """The brush footprint over the whole cube: {face: array of 0..1}.

    This is the one function the seam argument rests on. Note what is absent:
    no face index enters the value, no (u,v) distance, no edge case for a texel
    near a border.

    WITH NO TIP it is the round brush: the weight of a texel is
    falloff(angle/radius) and nothing else, so two texels at the same angle get
    the same weight whether they are on the same face or on opposite sides of a
    cube corner.

    WITH A TIP the texel's position inside the dab is (x, y) in the brush's own
    frame -- see tips.frame and tips.local -- and the tip returns a normalised
    distance u that the same falloff is applied to. The frame is built from the
    centre direction and the caller's up hint. Six faces still do not enter, so
    a square tip is the same square on a cube corner as in the middle of a
    face, which is the property regress/sculpt_check.py measures rather than
    assumes.

    THE ROUND PATH IS KEPT SEPARATE AND IS NOT round_() IN DISGUISE. Routing
    the default through the frame would cost two dot products and an atan2 per
    texel on the most common brush there is, and would make every existing
    number in the checks move by a rounding error for no gain.
    """
    args = dict(tip_args or {})
    fn = None
    if tip is not None:
        fn = tips.TIPS[tip]
        if reach is None:
            reach = tips.reach_of(tip, args)
    grab = radius if tip is None else radius * reach

    look = FACES if only is None else only
    out = {}
    fr = tips.frame(centre, up, twist) if tip is not None else None

    for f in FACES:
        if f not in look:
            out[f] = np.zeros((res, res))
            continue
        # THE SEARCH DISC IS WIDER THAN THE RADIUS FOR ANY TIP THAT IS NOT
        # ROUND, and forgetting that is a specific, plausible bug. cap(radius)
        # is the smallest region that can hold a ROUND tip of that radius; a
        # square tip reaches sqrt(2) radii into its corners and a chisel more
        # than two, so searching only the radius disc would bite a curved
        # crescent out of every square dab -- and it would look like a design
        # choice. tips.reach_of declares how far each shape can throw, and
        # check 12 compares the result against a search three times too wide.
        mask, ang = cap(centre, grab, res, f)
        w = np.zeros((res, res))
        if mask.any():
            if tip is None:
                w[mask] = falloff(ang[mask] / radius, hardness)
            else:
                d = dirs(f, res)[mask]
                x, y = tips.local(d, fr[0], fr[1], fr[2])
                if tip in tips.NEEDS_DIRS:
                    u = fn(x, y, radius, dirs=d, **args)
                else:
                    u = fn(x, y, radius, **args)
                inside = u < 1.0
                ww = np.zeros(u.shape)
                ww[inside] = falloff(u[inside], hardness)
                w[mask] = ww
        out[f] = w
    return out


# ---------------------------------------------------------------- the stack

class Layer(object):
    """One sculpt layer: a height offset per texel, plus how much of it to use.

    MUDBOX'S IDEA, AND THE REASON THIS IS WORTH BUILDING AT ALL. Autodesk's own
    help puts it as layers that "store edits to the mesh and let you create and
    edit sculpted features, keeping the edits separate from one another", with
    a Strength that fades a whole layer non-destructively, values above 1
    amplifying and negative values inverting. (Autodesk, Mudbox 2014 help,
    QuickStart_SculptLayersStencils.)

    What that buys here is specific and large: the procedural archetype stays
    the base and is never overwritten, so a world can be reseeded, re-eroded or
    re-tuned underneath hand work that survives it. Sculpting straight into the
    heightmap would make the generator and the hand pass mutually exclusive,
    and this project's whole terrain pipeline is the generator.
    """

    def __init__(self, name, res, strength=1.0, visible=True):
        self.name = name
        self.res = res
        self.strength = float(strength)
        self.visible = bool(visible)
        self.faces = dict((f, np.zeros((res, res))) for f in FACES)

    def add(self, w, amount):
        """Add a dab, touching only the texels it actually covers.

        THE BOX IS TAKEN FROM THE MASK, NOT FROM GEOMETRY, and that distinction
        is why this is safe. Deriving a bounding box analytically from the cap
        would be a second, weaker copy of the thing cap() already worked out --
        the exact class of mistake that made Phasor's spatial index drop
        packets. Here the box is read off the answer: two boolean reductions
        over the mask the dab already produced, which cannot disagree with it.

        It is worth doing because the naive version does work proportional to
        the world rather than to the brush. A dab of radius 0.08 covers about
        forty thousand texels; adding six full faces at 2048 touches
        twenty-five million. Measured on one machine in one run, the add step
        alone went from 49.6 ms to 14.1 ms at 2048 (7.9 -> 3.1 at 1024,
        1.7 -> 0.7 at 512), and a whole dab -- mask and all -- from 90.9 ms to
        44.6 ms. That is the difference between a tool and a slideshow, and the
        whole reason a python build can be interactive at all.
        [checked: sculpt_bench]

        THE NUMBERS ARE FROM THIS MACHINE AND WILL NOT BE YOURS. What does not
        change is the shape: the box version costs what the brush covers, the
        other costs what the planet is, so the gap widens with every doubling
        of resolution. regress/sculpt_bench.py re-takes them wherever it runs.
        """
        for f in FACES:
            a = w[f]
            if not a.any():
                continue
            rows = a.any(axis=1)
            cols = a.any(axis=0)
            r0 = int(np.argmax(rows))
            r1 = len(rows) - int(np.argmax(rows[::-1]))
            c0 = int(np.argmax(cols))
            c1 = len(cols) - int(np.argmax(cols[::-1]))
            self.faces[f][r0:r1, c0:c1] += a[r0:r1, c0:c1] * amount

    def nonzero(self):
        return sum(int(np.count_nonzero(self.faces[f])) for f in FACES)


class Stack(object):
    """A base heightmap and the layers over it.

    Composite is base + sum(strength * layer) over visible layers. Addition and
    nothing cleverer, because addition is the only blend that commutes with the
    brush being a function of angle: any per-layer clamp, max, or normalisation
    would reintroduce a value that depends on what else is nearby, and "what
    else is nearby" is exactly where a face boundary could get back in.
    """

    def __init__(self, base, span=0.15, sea=0.0):
        self.base = dict((f, np.array(base[f], dtype=np.float64)) for f in FACES)
        self.res = self.base["front"].shape[0]
        self.layers = []

        # SPAN AND SEA TRAVEL WITH THE WORLD, because the erosion brushes need
        # them and there is nowhere else honest to keep them. Height here is
        # normalised 0..1; an angle of repose is a real angle. Converting one to
        # the other needs to know how tall the world is (HillMax - HillMin) and
        # how many texels across, which is exactly what slope.texel_factor
        # wants. A brush that took the span as an argument would let two dabs on
        # one world use two different definitions of 34 degrees.
        self.span = float(span)
        self.sea = float(sea)

    def new_layer(self, name):
        lay = Layer(name, self.res)
        self.layers.append(lay)
        return lay

    def flatten(self):
        out = dict((f, self.base[f].copy()) for f in FACES)
        for lay in self.layers:
            if not lay.visible or lay.strength == 0.0:
                continue
            for f in FACES:
                out[f] += lay.faces[f] * lay.strength
        return out

    def flatten_box(self, face, r0, c0, r1, c1):
        """The composite over one rectangle of one face. Same sum, fewer texels.

        THE SAME ARITHMETIC AS flatten, RESTRICTED, and it must stay that way:
        base plus strength times each visible layer, in that order, with no
        clamp and no blend. If this ever became a cleverer version of the sum
        it would be a second definition of what the world IS, and the window
        would draw a planet the save button does not write.

        WHY IT IS WORTH HAVING. PlanetSculpt refreshes only the patch a dab
        landed on, but it was still calling flatten() to get the values for
        that patch -- six whole faces, twenty-five million texels at 2048, to
        read back about forty thousand. Measured, that one line was most of the
        cost of a dab: 253 ms at 2048, where the stroke itself is 16.
        [checked: sculpt_bench]

        It is on Stack rather than in the window because the layer sum is
        Stack's business, and a caller that reimplemented it would be the
        second definition this docstring is about.
        """
        out = np.array(self.base[face][r0:r1, c0:c1])
        for lay in self.layers:
            if not lay.visible or lay.strength == 0.0:
                continue
            out += lay.faces[face][r0:r1, c0:c1] * lay.strength
        return out


# --------------------------------------------------------------- the brushes

def stroke(centre, radius, res, hardness=2.0, tip=None, up=None, twist=0.0,
           tip_args=None):
    """One dab's footprint, culled to the faces it can reach.

    The cull is over the tip's REACH, not its radius, for the reason weights()
    gives: a chisel throws more than two radii into its corners, and culling on
    the radius would drop the ends of every chisel dab that happened to straddle
    a face boundary -- which is a seam, arriving by a different door.
    """
    r = radius if tip is None else radius * tips.reach_of(tip, tip_args or {})
    return weights(centre, radius, res, hardness,
                   only=faces_touched(centre, r),
                   tip=tip, up=up, twist=twist, tip_args=tip_args)


def raise_(layer, centre, radius, amount, hardness=2.0):
    """Push the surface out along its own normal. The plainest brush there is."""
    layer.add(stroke(centre, radius, layer.res, hardness), amount)


def path(centre_a, centre_b, spacing):
    """Dab centres along a great-circle arc, evenly spaced IN ANGLE.

    Spacing in angle rather than in screen pixels or texels, for the reason
    that governs everything else here: a stroke dragged across a cube corner
    must not bunch up or thin out as it crosses. Screen spacing does that as
    soon as the globe is not flat, and texel spacing does it because texels in
    the middle of a face cover 5.18 times the solid angle of one at its corner
    at res 512. [checked: sculpt_check]
    """
    a = np.asarray(centre_a, float); a = a / np.linalg.norm(a)
    b = np.asarray(centre_b, float); b = b / np.linalg.norm(b)
    ang = float(np.arccos(np.clip(np.dot(a, b), -1.0, 1.0)))
    n = max(1, int(np.ceil(ang / spacing)))
    out = []
    for i in range(n + 1):
        t = i / float(n)
        if ang < 1e-12:
            out.append(a)
            continue
        # Slerp, so the dabs sit on the sphere rather than inside it. A lerp
        # plus normalise would crowd the dabs towards the ends of a long drag.
        s = (np.sin((1 - t) * ang) * a + np.sin(t * ang) * b) / np.sin(ang)
        out.append(s / np.linalg.norm(s))
    return out


def smooth(stack, layer, centre, radius, amount, hardness=2.0, pad_fn=None,
           tip=None, up=None, twist=0.0, tip_args=None):
    """Pull each texel towards the mean of its true neighbours.

    THIS IS THE BRUSH THAT NEEDS THE HALO, and the reason a sculpting tool
    cannot get away with "work in directions" alone. raise_ reads nothing; it
    only writes, so it cannot be wrong about a neighbour. smooth reads the four
    neighbours of every texel it touches, and on a border texel one of those
    neighbours lives on another face.

    Fill the ring with numpy's default edge padding -- repeat the border row --
    and a smoothing brush dragged over a seam pulls both sides towards their
    own edge value instead of towards each other. It leaves a ridge along the
    seam that gets stronger the more you smooth it, which is the exact opposite
    of what the tool is for.

    pad_fn is injected so the check can bait this with edge padding and watch
    the seam measurement move. Default is the real cube halo.
    """
    if pad_fn is None:
        from terrain.gen_planet_maps import pad_face as pad_fn

    res = layer.res
    w = stroke(centre, radius, res, hardness, tip, up, twist, tip_args)
    cur = stack.flatten()
    for f in FACES:
        if not w[f].any():
            continue
        p = pad_fn(cur, f, 1, np.float64)
        mean = 0.25 * (p[0:res, 1:res + 1] + p[2:res + 2, 1:res + 1] +
                       p[1:res + 1, 0:res] + p[1:res + 1, 2:res + 2])
        layer.faces[f] += w[f] * amount * (mean - cur[f])


def flatten_brush(stack, layer, centre, radius, amount, hardness=2.0,
                  tip=None, up=None, twist=0.0, tip_args=None):
    """Pull towards one height: the brush-weighted mean under the footprint.

    THE TARGET IS A CROSS-FACE REDUCTION, which is the other thing a face-at-a-
    time editor gets wrong quietly. Compute the mean per face and a stroke on a
    corner flattens three regions to three different heights, leaving steps
    along the cube edges. One mean over the whole footprint, and there is
    nothing for a step to form between.

    The mean is SOLID-ANGLE WEIGHTED, not texel weighted. Texels are not equal
    area on a gnomonic cube -- 1/r^3, a factor of 5.18 across a face at res
    512 [checked: sculpt_check] -- so a plain average over texels quietly gives
    the middle of a face five times the vote of its corner, and a flatten
    straddling an edge would sit at the wrong height by a little, always in the
    same direction.
    """
    res = layer.res
    w = stroke(centre, radius, res, hardness, tip, up, twist, tip_args)
    cur = stack.flatten()
    num = 0.0
    den = 0.0
    for f in FACES:
        if not w[f].any():
            continue
        a = area_weight(res)
        num += float(np.sum(w[f] * a * cur[f]))
        den += float(np.sum(w[f] * a))
    if den <= 0.0:
        return
    target = num / den
    for f in FACES:
        if w[f].any():
            layer.faces[f] += w[f] * amount * (target - cur[f])


_AREA_CACHE = {}


def area_weight(res):
    """Relative solid angle of each texel of a face: 1 / r^3, r = sqrt(1+s^2+t^2).

    The same on every face by symmetry, so one array serves all six.
    """
    a = _AREA_CACHE.get(res)
    if a is None:
        i = (np.arange(res, dtype=np.float64) + 0.5) / res
        s = 2.0 * i - 1.0
        S, T = np.meshgrid(s, s)
        r = np.sqrt(1.0 + S * S + T * T)
        a = 1.0 / (r ** 3)
        _AREA_CACHE[res] = a
    return a


def brute(res=512, radius=0.08, reps=20):
    """How long an unculled stroke step costs, measured rather than asserted."""
    import time
    c = np.array([0.3, 0.5, -0.8]); c /= np.linalg.norm(c)
    for f in FACES:
        dirs(f, res)
    t0 = time.time()
    for _ in range(reps):
        weights(c, radius, res, only=FACES)
    full = (time.time() - t0) / reps
    t0 = time.time()
    for _ in range(reps):
        stroke(c, radius, res)
    culled = (time.time() - t0) / reps
    return full, culled
