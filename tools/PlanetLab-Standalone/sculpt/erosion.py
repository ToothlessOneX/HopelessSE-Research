#!/usr/bin/env python3
"""
Erosion, one process per brush.

WHY SEVEN BRUSHES AND NOT ONE SLIDER

"Erosion" is not a thing, it is a family of unrelated processes that happen to
all remove rock, and they leave DIFFERENT SHAPES. A river cuts a V and a
dendritic network; a glacier cuts a U and truncates spurs; wind sorts material
and piles it downwind; the sea cuts a flat bench at one exact altitude;
dissolution makes closed holes with no outlet at all; a landslide moves a block
and stops. Rolling those into one "erosion amount" slider gives a landscape that
is generically weathered and specifically nothing, which is what almost every
terrain tool does and what makes generated worlds read as generated.

So each process is its own brush, and each one earns its place by having a
SIGNATURE A CHECK CAN MEASURE -- not "it looks eroded" but a property of the
result that the other six do not produce. regress/erosion_check.py asserts one
per brush, and each of those assertions is baited with a plausible wrong
implementation. Any brush that cannot be told apart from thermal by measurement
does not deserve a separate button, and if one of these ever fails that way it
should be deleted rather than kept for the menu.

    thermal    material above the angle of repose slides. Conserves mass.
    hydraulic  stream power incision. Cuts a connected dendritic network.
    aeolian    wind moves material from stoss to lee. Conserves, and moves the
               centre of mass downwind.
    coastal    wave attack at one altitude. Builds a bench: a spike in the
               height histogram at sea level.
    glacial    ice slides and plucks the walls. Widens a valley without
               shallowing it, which is exactly what thermal cannot do.
    karst      dissolution. LOSES mass -- it goes underground -- and makes
               closed depressions with no outlet.
    slump      one failure above a trigger angle. Discrete: exactly nothing
               happens below the trigger, which no continuous process does.

WHAT IS SHARED WITH THE REST OF THE PROJECT, AND WHAT IS NOT

The angle of repose, the eight neighbours, the distance to each and the
conversion from an angle to a per-texel height step all come from
PlanetLab/terrain/erode.py and slope.py by import, never by copy. Those are
shipping code with a cross-language agreement harness behind them, and the one
thing worse than two erosion implementations is two erosion implementations that
agree about everything except the constant.

The operators themselves are NOT erode.py. erode.py runs over a whole world
offline, in passes, to a fixed point. These run under a brush, once per dab,
weighted by how much brush is on each texel. The weighting is applied to the
BUDGET a cell gives away, not to the delta afterwards, and that distinction is
what keeps mass conserved: scale a cell's outflow and the same scaled amount
still arrives at its neighbour, whereas scaling a finished delta field would
create material on one side of the brush edge and destroy it on the other.

SEAMS, AS EVERYWHERE ELSE. Every neighbourhood read goes through
gen_planet_maps.pad_face, so a texel on a face edge exchanges material with its
true neighbour on the next face. `pad_fn` is a parameter on every brush purely
so the checks can substitute ordinary edge padding and watch the seam
measurement move; if the wrong halo produced the same answer the check would be
proving nothing.
"""

import numpy as np

from terrain.erode import NEIGHBOURS, talus_step, _shift
from terrain.gen_planet_maps import locate_cube, pad_face
from terrain.slope import texel_factor
from sculpt import brush as B
from sculpt import tips

FACES = B.FACES
MARGIN = 2


# EVERY SLOPE IN THIS FILE IS A TANGENT, NOT A HEIGHT DIFFERENCE.
#
# A per-texel height step means nothing on its own: the same step is a cliff at
# 2048 and a ramp at 128, and it is a different angle again on a world with a
# different hill span. texel_factor turns one into the other, and it is the SAME
# function slope.py uses to report "how much of this world is over 75 degrees"
# and erode.py uses to decide what 34 degrees of repose costs. Three copies of
# that conversion would be three slightly different definitions of a degree, and
# the erosion brushes would then be shaving terrain to an angle the slope check
# does not measure.
#
# The consequence worth knowing: these brushes behave the same at every
# resolution. A dab at 512 and the same dab at 2048 cut the same shape, because
# the law is written in angles and the angle of a hillside does not depend on
# how finely it is stored.


# HOW HARD IS amount = 1?
#
# Each law below is written in physical terms -- a tangent, a drainage fraction,
# an ice depth -- and those come out at wildly different magnitudes. Left alone,
# a strength slider would need to sit at 0.002 for one brush and 400 for
# another, which is not a tool, it is a quiz.
#
# So each brush carries a gain, chosen so that `amount` means roughly the same
# thing everywhere: at amount = 1 a single dab moves of order two per cent of
# the world's height range at its strongest texel, on a world with a hill span
# of 0.15. That is a strong dab; the editor's default sits well below it.
#
# THESE ARE TUNING CONSTANTS AND NOTHING MEASURES THEM. They were set by running
# every brush at amount = 1 on the check's own test world and rounding. A
# different world gives different numbers, which is exactly why the checks
# assert that response is LINEAR in amount and that each brush leaves its own
# signature, and assert nothing at all about these values. [estimate]
# WHERE WIND TRANSPORT SATURATES, in degrees. The same conventional angle of
# repose for loose angular rock that terrain/erode.py uses and for the same
# reason: it is a measured property of a pile of sand, not a knob. The aeolian
# brush stops responding to slope past it, because a face steeper than this
# avalanches rather than accepting sand faster.
REPOSE_CAP = 34.0

GAIN = {
    "thermal": 1.0,        # already a rate: the share of the excess moved
    "hydraulic": 7.0,
    "aeolian": 0.7,
    "coastal": 0.35,
    "glacial": 0.5,
    "karst": 0.15,
    "slump": 1.0,          # also a rate: the share of the failure that moves
}


# --------------------------------------------------------------- the plumbing

def _pad64(cur, face, pad):
    return pad_face(cur, face, pad, dtype=np.float64)


def _cells(stack, w, pad_fn=None, margin=MARGIN):
    """Per touched face: the padded height and weight over the dab's box.

    The box is CLAMPED TO THE FACE, so every cell in it is a cell this face
    really owns and no texel appears in two faces' boxes. That matters because
    the transferring brushes below give material away by scattering it at the
    direction of the neighbour, and a cell that appeared twice would give twice.

    Around the box sits `margin` texels of halo, fetched by direction through
    pad_face, so a cell on the very edge of a face can still read its true
    neighbour on the next face. Reading the halo is always safe; only GIVING
    from it would double-count, and the interior block is what gives.

    Returns (face, h, ww, r0, c0, rows, cols) where h and ww are
    (rows + 2*margin) by (cols + 2*margin) and their [margin:-margin] interior
    is exactly face[r0:r0+rows, c0:c0+cols].
    """
    cur = stack.flatten()
    pf = pad_fn or _pad64
    out = []
    for f in FACES:
        m = w[f] > 0.0
        if not m.any():
            continue
        res = cur[f].shape[0]
        ys, xs = np.nonzero(m)
        r0, r1 = int(ys.min()), int(ys.max()) + 1
        c0, c1 = int(xs.min()), int(xs.max()) + 1
        ph = pf(cur, f, margin)
        pw = pf(w, f, margin)
        out.append((f, ph[r0:r1 + 2 * margin, c0:c1 + 2 * margin].copy(),
                    pw[r0:r1 + 2 * margin, c0:c1 + 2 * margin].copy(),
                    r0, c0, r1 - r0, c1 - c0))
    return out


def _inner(d, rows, cols, margin=MARGIN):
    """The on-face block of a window."""
    return d[margin:margin + rows, margin:margin + cols]


def _take(layer, f, amt, r0, c0, rows, cols):
    """Remove material from the on-face block."""
    layer.faces[f][r0:r0 + rows, c0:c0 + cols] -= amt


def _deposit(layer, f, amt, r0, c0, rows, cols, dy, dx):
    """Put material one texel away, ON WHICHEVER FACE OWNS THAT TEXEL.

    THIS IS WHY THE TRANSFERRING BRUSHES CONSERVE EXACTLY, and the reason it is
    a scatter rather than a shift. The obvious way to move material downhill is
    to roll the array by one and add -- which is right in the middle of a face
    and silently wrong at its edge, because the neighbour of the last column is
    not the first column, it is a texel on a different face at a different
    orientation.

    erode.py, which runs offline over the whole world, lives with that: it lets
    both faces compute the same cross-boundary transfer from their own halos
    and keeps its own half, and it measures the resulting leak at 0.011% over
    150 passes. [checked: erode_check] A brush cannot live with it. A dab aimed at a cube corner puts
    almost all of its transfers across a boundary rather than almost none, and
    the first version of this file leaked 16% of everything thermal erosion
    moved -- material that simply ceased to exist, in a tool whose whole promise
    is that a stroke does not know where the seams are.

    So the destination is worked out the same way everything else in this
    project works out a destination: the neighbour's INDEX may be off the side
    of the face, an index off the side is still a direction, and locate_cube
    says which face and which texel that direction is. Each giver gives once,
    each receiver receives once, and the total is unchanged to the last bit.
    """
    res = layer.res
    if not np.any(amt):
        return
    rr, cc = np.meshgrid(np.arange(r0, r0 + rows), np.arange(c0, c0 + cols),
                         indexing="ij")
    tr, tc = rr + dy, cc + dx
    on = (tr >= 0) & (tr < res) & (tc >= 0) & (tc < res)

    if on.any():
        np.add.at(layer.faces[f], (tr[on], tc[on]), amt[on])

    off = ~on
    if off.any():
        v = B.dir_at(f, res, tc[off], tr[off])
        fi, row, col = locate_cube(v, res)
        a = amt[off]
        for k, name in enumerate(FACES):
            sel = fi == k
            if sel.any():
                np.add.at(layer.faces[name], (row[sel], col[sel]), a[sel])


def _grad(h):
    """Central differences in texels. Same stencil the slope check uses."""
    gy = (_shift(h, -1, 0) - _shift(h, 1, 0)) * 0.5
    gx = (_shift(h, 0, -1) - _shift(h, 0, 1)) * 0.5
    return gx, gy


def _dilate(h, k):
    """The highest value within k texels, separably. The ice surface's ceiling."""
    out = h
    for axis in (0, 1):
        acc = out
        for d in range(1, k + 1):
            acc = np.maximum(acc, _shift(out, d if axis == 0 else 0,
                                         0 if axis == 0 else d))
            acc = np.maximum(acc, _shift(out, -d if axis == 0 else 0,
                                         0 if axis == 0 else -d))
        out = acc
    return out


def _blur(h, k):
    """A separable box blur of half-width k, by repeated shifts.

    Written with shifts rather than a convolution so it needs no library and
    ports to C# as a loop. k is small -- a glacial brush wants a few texels, not
    a few hundred -- so the O(k) cost is not worth a summed-area table.
    """
    out = h
    for _ in range(2):          # two box passes: near enough to a Gaussian
        acc = np.zeros_like(out)
        for d in range(-k, k + 1):
            acc = acc + _shift(out, d, 0)
        out = acc / (2 * k + 1)
        acc = np.zeros_like(out)
        for d in range(-k, k + 1):
            acc = acc + _shift(out, 0, d)
        out = acc / (2 * k + 1)
    return out


# ------------------------------------------------------------------- 1 thermal

def thermal(stack, layer, centre, radius, amount, repose=34.0, hardness=2.0,
            tip=None, tip_args=None, up=None, twist=0.0, pad_fn=None):
    """Material above the angle of repose slides downhill. Mass is conserved.

    THE OPERATOR IS erode.py's, WITH THE BUDGET SCALED BY THE BRUSH. A cell
    decides once what it gives away this pass -- half its largest excess over
    repose -- and splits that between its downhill neighbours in proportion to
    how far below it they are. Scaling that decision by the brush weight is
    what makes it a brush; scaling the finished delta instead would create
    material along one edge of the footprint and destroy it along the other,
    because a delta is the difference of two flows and only one of them would
    have been scaled.

    The per-cell budget is not decoration. erode.py's own comment records what
    happened without it: a peak gave away up to eight times its excess in one
    pass, the surface above 34 degrees went UP, and the array reached NaN. Do
    not "simplify" it back here either.
    """
    res = layer.res
    w = B.stroke(centre, radius, res, hardness, tip, up, twist, tip_args)
    step = talus_step(stack.span, res, repose)
    if not np.isfinite(step):
        return
    for f, h, ww, r0, c0, rows, cols in _cells(stack, w, pad_fn):
        excess, total, biggest = [], np.zeros_like(h), np.zeros_like(h)
        for dy, dx, dist in NEIGHBOURS:
            e = np.maximum((h - _shift(h, -dy, -dx)) - step * dist, 0.0)
            excess.append(e)
            total += e
            biggest = np.maximum(biggest, e)
        if not biggest.any():
            continue
        budget = 0.5 * float(amount) * biggest * ww
        with np.errstate(divide="ignore", invalid="ignore"):
            inv = np.where(total > 0.0, 1.0 / total, 0.0)
        out = np.zeros((rows, cols))
        for e, (dy, dx, _dist) in zip(excess, NEIGHBOURS):
            move = _inner(budget * e * inv, rows, cols)
            out += move
            _deposit(layer, f, move, r0, c0, rows, cols, dy, dx)
        _take(layer, f, out, r0, c0, rows, cols)


# ----------------------------------------------------------------- 2 hydraulic

def hydraulic(stack, layer, centre, radius, amount, m=0.5, n=1.0,
              hardness=2.0, tip=None, tip_args=None, up=None, twist=0.0,
              pad_fn=None, stable=True):
    """Stream power incision: E = K * A^m * S^n.

    A IS DRAINAGE AREA AND THAT IS THE WHOLE DIFFERENCE. Thermal erosion is
    local, so it shaves every steep place equally and leaves a landscape of
    uniform roughness. A river is not local: what makes a channel is that water
    from a whole hillside passes through it, so erosion there is hundreds of
    times what it is one texel to the side. The result is a connected,
    branching network -- the thing that reads as "a landscape has drainage" --
    and no local operator produces it at any setting.

    A is accumulated by walking the cells from high to low and pushing each
    one's total into its steepest downhill neighbour. Sorting is what makes that
    a single pass: a cell's own inflow is complete by the time its turn comes,
    because everything that drains into it is higher than it.

    THE BOUNDARY IS AN APPROXIMATION AND IS SAID SO. Cells at the edge of the
    window start with unit area, because the water arriving from outside the
    dab is not known without routing the whole planet. So a dab placed in the
    middle of a large catchment under-cuts its channels compared with a full
    offline run. That is a real limitation of erosion-as-a-brush, not a bug to
    be tuned away; the fix, if it is ever wanted, is to route the whole world
    once and cache the accumulation.

    MASS IS NOT CONSERVED, deliberately. Incised material is carried out of the
    reach as suspended load. Modelling deposition needs a sediment field and a
    transport capacity, which is a bigger piece of work than a brush.
    """
    res = layer.res
    w = B.stroke(centre, radius, res, hardness, tip, up, twist, tip_args)
    for f, h, ww, r0, c0, rows, cols in _cells(stack, w, pad_fn):
        ny, nx = h.shape
        # Steepest descent, D8, with the diagonal distance counted properly --
        # otherwise flow prefers diagonals for being longer.
        best = np.zeros_like(h)
        bk = np.full(h.shape, -1, dtype=np.int8)
        for k, (dy, dx, dist) in enumerate(NEIGHBOURS):
            drop = (h - _shift(h, -dy, -dx)) / dist
            take = drop > best
            best = np.where(take, drop, best)
            bk = np.where(take, np.int8(k), bk)

        acc = np.ones_like(h)
        order = np.argsort(-h, axis=None, kind="stable")
        flat = acc.ravel()
        kflat = bk.ravel()
        for idx in order:
            k = kflat[idx]
            if k < 0:
                continue                      # a pit: everything stops here
            dy, dx, _d = NEIGHBOURS[k]
            y, x = divmod(int(idx), nx)
            # THE NEIGHBOUR AT (dy, dx) IS AT (y + dy, x + dx), and the first
            # version subtracted. _shift(h, -dy, -dx)[y, x] is h[y+dy, x+dx] --
            # the double negative is easy to get backwards, and getting it
            # backwards pushes every cell's water to the opposite neighbour, so
            # accumulation never builds along anything. The symptom was that
            # erosion did not grow downstream at all: measured 0.77 with the
            # drainage term and 0.77 with it switched off, which is the clearest
            # possible statement that the term was doing nothing.
            ty, tx = y + dy, x + dx
            if 0 <= ty < ny and 0 <= tx < nx:
                flat[ty * nx + tx] += flat[idx]

        # A AS A FRACTION OF THE DAB, S AS A REAL TANGENT. Neither is a texel
        # count, so neither changes when the same dab is drawn at a different
        # resolution: acc is divided by how many texels the brush covers, and
        # best is multiplied by texel_factor, which is the same conversion the
        # slope report and erode.py use.
        cells = max(1.0, float(np.count_nonzero(ww)))
        area = acc / cells
        slope = np.maximum(best, 0.0) * texel_factor(stack.span, res)

        # THE SLOPE IS CAPPED AT THE ANGLE OF REPOSE, AND WITHOUT IT THIS
        # DIVERGES ON THE SECOND DAB.
        #
        # THE BUG WAS SHIPPING-GRADE AND EVERY CHECK PASSED OVER IT, for one
        # reason: all ten of the erosion checks apply a SINGLE dab. Nobody
        # clicks once. PlanetSculpt lays a dab every quarter radius along a
        # drag, and stream power's rate rises with slope while incision
        # steepens the channel it is cutting -- so each dab cuts more than the
        # last, in the same place. Measured on Highland at 512, a ten-dab drag
        # reached a peak offset of 118 height units on a world one unit tall.
        # A subscriber would have found that in their first minute.
        #
        # WHY THIS CAP AND NOT A CLAMP ON THE CUT. The obvious limiter -- cut
        # no more than half the drop to the downstream cell, the standard
        # explicit-scheme condition -- was written first and was wrong here. It
        # binds on ordinary single dabs too, and it took three checks down with
        # it: the drainage signal flattened to exactly 1.00 because every cell
        # was capped at the same constant on a constant slope, and linearity in
        # `amount` went with it, because a clamp is not linear in anything.
        #
        # Capping the SLOPE keeps both. The cut stays exactly proportional to
        # amount, the drainage area term is untouched, and below repose nothing
        # changes at all. It is also the more honest statement: a channel wall
        # steeper than the material stands at does not incise faster, it
        # collapses -- and collapsing is what the thermal and slump brushes are
        # for.
        slope = np.minimum(slope, np.tan(np.radians(REPOSE_CAP)))

        cut = (GAIN["hydraulic"] * float(amount) *
               (area ** m) * (slope ** n) * ww)
        if not stable:
            # The bug, on request, so check 11 can be shown failing. Nothing in
            # the program passes stable=False; erosion_check does.
            cut = (GAIN["hydraulic"] * float(amount) * (area ** m) *
                   (np.maximum(best, 0.0) * texel_factor(stack.span, res)) ** n
                   * ww)
        _take(layer, f, _inner(cut, rows, cols), r0, c0, rows, cols)


# ------------------------------------------------------------------- 3 aeolian

def aeolian(stack, layer, centre, radius, amount, wind=(1.0, 0.0), lift=1.0,
            hardness=2.0, tip=None, tip_args=None, up=None, twist=0.0,
            pad_fn=None):
    """Wind takes material off the windward face and drops it in the lee.

    `wind` is a direction in the brush's own frame, so it is the same wind
    wherever the dab lands -- see tips.frame. Giving it in world coordinates
    would be more physical and much less useful: a user aiming a wind brush is
    aiming it at the screen.

    MASS IS CONSERVED, because the operator is a transport: what is lifted from
    a cell is deposited one texel downwind, not deleted and re-created. That is
    also what makes the signature measurable -- the centre of mass of the dab's
    change moves downwind, which no symmetric process does.
    """
    res = layer.res
    w = B.stroke(centre, radius, res, hardness, tip, up, twist, tip_args)
    wx, wy = float(wind[0]), float(wind[1])
    if np.hypot(wx, wy) < 1e-12:
        return
    c, e1, e2 = tips.frame(centre, up, twist)

    # THE WIND IS A DIRECTION IN SPACE, AND EACH FACE MUST WORK OUT ITS OWN
    # (dy, dx) FOR IT.
    #
    # The first version took the wind as (1, 0) in the brush's frame and then
    # deposited at column + 1, which is a completely unrelated direction: a
    # face's columns run whichever way that face happens to be laid out, and
    # nothing ties that to the frame the user aimed in. It measured a centre of
    # mass drifting the WRONG WAY, which is the useful kind of failure -- a
    # wind brush that blows roughly sideways looks like a wind brush.
    #
    # So the wind is turned into a real 3D tangent vector once, and then each
    # touched face asks which of its own eight neighbours points most nearly
    # along it. Different faces legitimately get different answers, and the
    # deposit resolves its destination by direction anyway, so material still
    # lands on the right texel of the right face when a dune crosses an edge.
    wdir = e1 * wx + e2 * wy
    wdir = wdir / np.linalg.norm(wdir)

    for f, h, ww, r0, c0, rows, cols in _cells(stack, w, pad_fn):
        mid_r = r0 + rows // 2
        mid_c = c0 + cols // 2
        here = B.dir_at(f, res, mid_c, mid_r)
        best, dy, dx = -2.0, 0, 1
        for ny, nx, _dist in NEIGHBOURS:
            step = B.dir_at(f, res, mid_c + nx, mid_r + ny) - here
            nrm = float(np.linalg.norm(step))
            if nrm < 1e-15:
                continue
            score = float(np.dot(step / nrm, wdir))
            if score > best:
                best, dy, dx = score, ny, nx

        # The along-wind slope, in the same index space the transport uses, as
        # a real tangent rather than a per-texel step.
        gx, gy = _grad(h)
        ln = np.hypot(dx, dy)
        ux, uy = dx / ln, dy / ln
        tf = texel_factor(stack.span, res)
        stoss = np.maximum((gx * ux + gy * uy) * tf, 0.0)

        # THE SLOPE IS CAPPED AT THE ANGLE OF REPOSE, AND THAT IS WHAT KEEPS
        # THIS BOUNDED.
        #
        # Wind here moves material UP the windward face -- that is how a dune
        # migrates, and it is the intended behaviour, not an error. But it
        # means transport steepens the very slope that sets the transport rate,
        # so a second dab in the same place lifts more than the first. Measured
        # on Highland at 512, a ten-dab drag reached a peak offset of 15,635 on
        # a world one unit tall. Every erosion check applies a single dab, so
        # none of them could see it.
        #
        # A CAP RATHER THAN A DAMPING FACTOR, and it is a fact about sand
        # rather than about arithmetic: a face of loose material does not stand
        # steeper than its angle of repose. Past that it avalanches, which is
        # what the thermal and slump brushes are for -- it does not go on
        # accepting more sand faster. So the rate saturates there, the feedback
        # loop is cut, and a stroke does more than a dab in proportion to its
        # length instead of exponentially.
        stoss = np.minimum(stoss, np.tan(np.radians(REPOSE_CAP)))

        lifted = _inner(GAIN["aeolian"] * float(amount) * lift * stoss * ww,
                        rows, cols)
        _take(layer, f, lifted, r0, c0, rows, cols)
        _deposit(layer, f, lifted, r0, c0, rows, cols, dy, dx)


# ------------------------------------------------------------------- 4 coastal

def coastal(stack, layer, centre, radius, amount, band=None, sea=None,
            hardness=2.0, tip=None, tip_args=None, up=None, twist=0.0,
            pad_fn=None):
    """Wave attack at one altitude: a notch cut in, a bench built out.

    THE SIGNATURE IS AN ALTITUDE, NOT A SHAPE. Every other process here cares
    about slope or flow; this one cares about how far a cell is from sea level
    and about nothing else. What it leaves is a wave-cut platform -- a flat
    bench at exactly the waterline -- which shows up as a spike in the height
    histogram at the sea level and is unmistakable.

    Above the waterline material is removed; below it, the same material is put
    back, so the bench builds out from the cliff foot rather than appearing from
    nowhere. Mass is conserved to the extent that there is somewhere below the
    waterline inside the dab to put it.
    """
    res = layer.res
    lvl = stack.sea if sea is None else float(sea)
    if lvl <= 0.0:
        return
    # A WAVE ZONE IS A CHOICE, NOT A MEASUREMENT. Real wave attack works over
    # a few tens of metres, which on a 60 km world is well under one part in a
    # thousand of the height range -- invisible, and useless as a brush. This
    # is an artistic width: 4 per cent of the height range by default, wide
    # enough to see and narrow enough that the bench still reads as one
    # altitude. [estimate]
    bw = 0.04 if band is None else float(band)
    w = B.stroke(centre, radius, res, hardness, tip, up, twist, tip_args)

    # TWO PASSES, AND THE FIRST ONE IS A CROSS-FACE REDUCTION. How much debris
    # a cliff sheds and how much room there is below the waterline to put it
    # are both totals over the WHOLE dab, not per face. Work them out per face
    # and a dab straddling a cube edge balances each side against itself: the
    # side with the cliff has nowhere to put its debris and the side with the
    # bay receives none, so a step appears along the boundary that is nothing
    # to do with the coastline. flatten_brush has the same shape of problem and
    # the same answer.
    work = _cells(stack, w, pad_fn)
    tot_cut = 0.0
    tot_room = 0.0
    parts = []
    for f, h, ww, r0, c0, rows, cols in work:
        z = (h - lvl) / bw
        # Attack falls off with height above the waterline and with depth below
        # it, sharply: waves do their work in a narrow band and the band is the
        # point.
        env = np.exp(-z * z)
        cut = _inner(np.where(h > lvl,
                              GAIN["coastal"] * float(amount) * env * ww *
                              np.minimum(h - lvl, bw), 0.0), rows, cols)
        room = _inner(np.where(h < lvl, env * ww, 0.0), rows, cols)
        cap = _inner(GAIN["coastal"] * float(amount) * env * ww * bw,
                     rows, cols)
        parts.append((f, cut, room, cap, r0, c0, rows, cols))
        tot_cut += float(np.sum(cut))
        tot_room += float(np.sum(room))

    if tot_cut <= 0.0:
        return
    share = (tot_cut / tot_room) if tot_room > 0.0 else 0.0
    for f, cut, room, cap, r0, c0, rows, cols in parts:
        # CAPPED AT THE SAME PER-CELL SCALE AS THE CUT, and the first version
        # was not. A dab on a cliff with only a handful of texels below the
        # waterline divided the whole cliff's worth of debris between them and
        # built a spike half the height of the world -- peak 0.49 where the cut
        # was 0.014. What a cap means physically is that the surplus is carried
        # offshore instead of piling up at the cliff foot, which is also what
        # actually happens, and it is why this brush is not in CONSERVES.
        fill = np.minimum(room * share, cap)
        layer.faces[f][r0:r0 + rows, c0:c0 + cols] += fill - cut


# ------------------------------------------------------------------- 5 glacial

def glacial(stack, layer, centre, radius, amount, thickness=14, hardness=2.0,
            tip=None, tip_args=None, up=None, twist=0.0, pad_fn=None):
    """Ice slides over its bed and plucks the walls, not the floor.

    THE LAW IS E proportional to H * S -- ice thickness times bed slope -- and
    that product is the entire reason a glacier makes a U where a river makes a
    V. Basal shear stress goes as ice thickness; sliding, and therefore
    erosion, goes as shear stress. On the axis of a valley the bed slope across
    the valley is ZERO, so the floor is barely touched. On the walls the slope
    is steep and the ice is still deep, so the walls are cut back. Run that and
    a V widens into a U at very nearly constant depth.

    A river does the opposite: stream power goes as A^m S^n and A is largest at
    the axis, so it deepens the axis and leaves the walls. The two brushes are
    not two settings of one process, they are opposites, and the check measures
    exactly that -- glacial widens without shallowing, thermal shallows.

    `thickness` is the ice's reach in texels: how far above the bed the ice
    surface is taken to be, via a wide blur of the terrain. Bigger ice fills
    more of the valley and cuts a wider U.
    """
    res = layer.res
    w = B.stroke(centre, radius, res, hardness, tip, up, twist, tip_args)
    k = max(1, int(thickness))
    # THE HALO HAS TO COVER EVERYTHING THE FILTERS REACH, and k + 2 did not.
    # The ice surface is a dilation of radius k followed by a blur that makes
    # TWO box passes of radius k, so a texel's answer depends on ground up to
    # 3k away. With a margin of k + 2 the outer third of every dab was reading
    # whatever the window's edge rule happened to be -- numpy wraps, the C# port
    # clamps -- and the two produced answers 22 per cent apart on the same
    # world. regress/sculpt_agree.py found it, and the fix is not to pick the
    # same edge rule but to make the edge unreachable.
    margin = 3 * k + 2
    for f, h, ww, r0, c0, rows, cols in _cells(stack, w, pad_fn, margin=margin):
        # THE ICE SURFACE IS A DILATION, THEN A BLUR. A glacier fills its
        # valley up to the level of the ground on either side, so the ceiling
        # is the local maximum, smoothed -- not a blur of the bed, which sits
        # halfway down the valley it is supposed to be filling.
        env = _blur(_dilate(h, k), k)
        ice = np.maximum(env - h, 0.0)

        # AND THE CUT IS TOWARDS THE FLOOR, NOT PROPORTIONAL TO ICE TIMES BED
        # SLOPE. That textbook law -- erosion goes as basal shear stress, which
        # goes as ice thickness times slope -- was what this brush had first,
        # and it is worth recording what happened, because it sounds right:
        #
        #   IT DEEPENED THE VALLEY INSTEAD OF WIDENING IT. Measured on a V
        #   groove cut 0.117 deep: depth went to 0.164 and the width at half
        #   depth did not move at all. The reason is plain once seen. On a V
        #   with straight walls the bed slope is the same everywhere on both
        #   walls, so the product is largest wherever the ice is deepest --
        #   and the ice is deepest on the axis. H*S is a law for how fast ice
        #   slides, and fast-sliding ice is exactly what a river also has.
        #
        # What actually distinguishes a glaciated valley is its SHAPE: a broad
        # floor, walls cut back, spurs truncated. So the operator says that
        # directly. Under ice, ground standing above the local floor is removed
        # in proportion to how far above it stands. The floor itself is at the
        # floor, so it receives nothing and the depth is kept; the walls are
        # far above it and are cut back, so the section widens.
        #
        # THAT IS A SHAPING RULE AND NOT A DERIVATION, and it is labelled as
        # one rather than dressed up: it reproduces the observed outcome, it is
        # not a sliding law. [estimate]
        floor = -_dilate(-h, k)
        above = np.maximum(h - floor, 0.0)
        # Normalised over the dab's own block rather than the window, for the
        # reason karst records above: a window's halo width is an
        # implementation choice and must not reach the answer.
        peak = float(np.max(_inner(ice, rows, cols, margin)))
        deep = np.minimum(ice / max(peak, 1e-12), 1.0)
        cut = GAIN["glacial"] * float(amount) * deep * above * ww
        _take(layer, f, _inner(cut, rows, cols, margin), r0, c0, rows, cols)


# --------------------------------------------------------------------- 6 karst

def karst(stack, layer, centre, radius, amount, focus=6.0, hardness=2.0,
          tip=None, tip_args=None, up=None, twist=0.0, pad_fn=None):
    """Dissolution. The rock goes underground, and what is left has no outlet.

    THE TWO THINGS THAT MAKE IT KARST are both measurable and both unusual.

    IT LOSES MASS. Every other brush here either conserves material or carries
    it out as suspended load; limestone dissolves and leaves in solution,
    through the rock. A conserving implementation of this would be wrong, and
    the check asserts the loss rather than tolerating it.

    IT MAKES CLOSED DEPRESSIONS. Water pools in a hollow, sits there, and
    dissolves the floor -- so hollows get deeper and the number of pits with no
    downhill escape goes UP. Every flow-driven process does the opposite,
    because flow fills pits on its way past. That is the discriminator: after a
    karst dab there are more local minima inside the footprint than before, and
    after a hydraulic dab there are not.
    """
    res = layer.res
    w = B.stroke(centre, radius, res, hardness, tip, up, twist, tip_args)
    for f, h, ww, r0, c0, rows, cols in _cells(stack, w, pad_fn):
        mean = np.zeros_like(h)
        for dy, dx, _d in NEIGHBOURS:
            mean = mean + _shift(h, -dy, -dx)
        mean = mean / len(NEIGHBOURS)
        # How far this cell sits below the ground around it, in units of the
        # local relief, so the answer does not depend on how tall the world is.
        #
        # THE MAXIMUM IS TAKEN OVER THE DAB'S OWN BLOCK, NOT THE WINDOW, and
        # that is a correctness fix rather than a tidy-up. The window carries a
        # halo whose width is an implementation choice, and the C# port chose a
        # square window where this one is rectangular -- so the two normalised
        # against different sets and their answers differed by 39 per cent on
        # the same world. regress/sculpt_agree.py found it. A reduction inside a
        # brush has to be over something the caller could name.
        rel = np.max(np.abs(_inner(h - mean, rows, cols)))
        pooled = np.clip((mean - h) / max(rel, 1e-12), 0.0, 1.0)
        # Divided by (1 + focus) so `focus` changes WHERE the rock goes and
        # not how much of it: turning the pooling up should sharpen the
        # depressions, not silently make the whole brush stronger.
        _take(layer, f,
              _inner(GAIN["karst"] * float(amount) * ww *
                     (1.0 + focus * pooled) / (1.0 + focus), rows, cols),
              r0, c0, rows, cols)


# --------------------------------------------------------------------- 7 slump

def slump(stack, layer, centre, radius, amount, repose=34.0, trigger=52.0,
          hardness=2.0, tip=None, tip_args=None, up=None, twist=0.0,
          pad_fn=None):
    """One failure, above a trigger angle. Nothing at all below it.

    THIS IS THE DISCRETE ONE AND THAT IS ITS WHOLE POINT. Thermal erosion is
    continuous: a slope one degree over repose moves a little, two degrees moves
    twice as much, and any terrain at all is always creeping somewhere. A
    hillside does not behave like that. It stands, and stands, and then a piece
    of it goes at once, down to the angle it can hold, and stops.

    So there are two angles here, not one. Below `trigger` the brush does
    EXACTLY NOTHING -- not a small amount, nothing, and the check asserts a
    residue of exactly zero rather than a tolerance. Above it, the cell drops to
    `repose` in one move and the material goes to its single steepest
    neighbour, as a block rather than spread over eight.

    Mass is conserved: this is a landslide, not dissolution.
    """
    res = layer.res
    w = B.stroke(centre, radius, res, hardness, tip, up, twist, tip_args)
    trip = talus_step(stack.span, res, trigger)
    rest = talus_step(stack.span, res, repose)
    if not (np.isfinite(trip) and np.isfinite(rest)):
        return
    for f, h, ww, r0, c0, rows, cols in _cells(stack, w, pad_fn):
        best = np.zeros_like(h)
        bk = np.full(h.shape, -1, dtype=np.int8)
        for k, (dy, dx, dist) in enumerate(NEIGHBOURS):
            drop = (h - _shift(h, -dy, -dx)) / dist
            take = drop > best
            best = np.where(take, drop, best)
            bk = np.where(take, np.int8(k), bk)

        # The failure test is on the ANGLE, and the amount that moves is what it
        # takes to get to repose -- not a fraction of the exceedance. A slope at
        # 52.001 degrees and one at 70 both fail; they just move different
        # amounts of rock.
        fails = (best > trip) & (ww > 0.0)
        if not fails.any():
            continue
        move = np.maximum(np.where(fails, (best - rest) * float(amount) * ww,
                                   0.0), 0.0)
        inner = _inner(move, rows, cols)
        _take(layer, f, inner, r0, c0, rows, cols)
        kin = _inner(bk, rows, cols)
        for k, (dy, dx, _dist) in enumerate(NEIGHBOURS):
            part = np.where(kin == np.int8(k), inner, 0.0)
            _deposit(layer, f, part, r0, c0, rows, cols, dy, dx)


BRUSHES = {
    "thermal": thermal,
    "hydraulic": hydraulic,
    "aeolian": aeolian,
    "coastal": coastal,
    "glacial": glacial,
    "karst": karst,
    "slump": slump,
}

# Which brushes are supposed to conserve material, and which are not. This is
# not documentation -- regress/erosion_check.py reads it and asserts the right
# one for each, so a brush that quietly starts creating rock is caught by the
# same table that says it should not.
CONSERVES = {
    "thermal": True,
    "hydraulic": False,     # suspended load leaves the reach
    "aeolian": True,
    "coastal": False,    # the surplus is carried offshore, see the cap
    "glacial": False,       # the ice carries it to the terminus, off the dab
    "karst": False,         # it dissolves and goes underground
    "slump": True,
}
