"""
Thermal erosion: rock does not stand at every angle, so stop pretending it does.

WHAT THIS IS FOR

Every archetype in this mod is shaped by noise, and noise produces slopes at all
angles with roughly equal likelihood. Real ground does not. Loose material has
an angle of repose -- somewhere near 34 degrees for dry scree -- and anything
steeper than that collapses until it is not. What survives above the repose
angle is bedrock, which stands where it is jointed and nowhere else. So a real
landscape is bimodal: cliffs at their structural limit, aprons of fallen debris
at repose, and very little in between.

Imposing that is the cheapest thing that makes generated terrain read as rock
rather than as a height function. It is also the smallest possible first step
into erosion, which is why it is the one built first: it is a purely local
operator, so it needs the cube halo and nothing else. Flow routing and stream
power need a global neighbour graph and are a much larger piece of work.

THIS RUNS IN PlanetLab, OFFLINE, AND BAKES INTO THE PNGs. Nothing in the mod's
Data/Scripts generates or modifies a cubemap while the game is running. See
STATE.md.

HOW IT WORKS

A cell looks at its eight neighbours and works out how far it stands above each
one BEYOND what the repose angle allows at that neighbour's distance. It then
gives away half its largest excess, split between those neighbours in proportion
to how far below it they are. Repeat. That is Musgrave, Kolb and Mace
(SIGGRAPH '89), and the per-cell budget in the middle of that sentence is not
decoration -- without it the operator diverges to NaN. See the comment on it.

    step = tan(repose) / texel_factor(hill_span, res)

`texel_factor` is imported from slope.py rather than written out again, so
"34 degrees" here is the same 34 degrees the slope check measures. Diagonal
neighbours are sqrt(2) further away and get a sqrt(2) larger step, or the
diagonals would quietly erode to a shallower angle than the axes.

THE SEAMS. Every pass runs on `gen_planet_maps.pad_face`, so a texel on the
edge of a face exchanges material with its true neighbour on the next face, not
with the wrong side of its own. That halo already existed for the de-fin filter;
this does not build a second one.

It is not a formality. Running the identical pass with ordinary edge padding
instead takes the seam ratio from 0.88 to 5.24 -- a face boundary five times
noisier than the ground around it, where the mod has none today.
[checked: erode_check]

WHAT IS NOT CONSERVED, AND WHY THAT IS SAID OUT LOUD. Inside a face this moves
material exactly: what leaves one texel arrives in another. Across a face
boundary it does not, quite. The halo is sampled by direction, so a neighbouring
face's value arrives interpolated rather than as an exact texel, and the two
faces therefore compute very slightly different transfers for the same pair.
The error is confined to the twelve edges. `regress/erode_check.py` measures it
rather than assuming it is small: on Continental at 512, over 150 passes, 11,810
units of material moved and 1.3 leaked, which is 0.011% of it.
[checked: erode_check]
"""
import numpy as np

from . import gen_planet_maps as G
from .slope import texel_factor

# Eight neighbours, with the distance to each. Four-neighbour thermal erosion
# produces visible axis-aligned terracing on any slope that is not square to
# the grid; the diagonals cost one more pass over the array and remove it.
NEIGHBOURS = (
    (-1, 0, 1.0), (1, 0, 1.0), (0, -1, 1.0), (0, 1, 1.0),
    (-1, -1, np.sqrt(2.0)), (-1, 1, np.sqrt(2.0)),
    (1, -1, np.sqrt(2.0)), (1, 1, np.sqrt(2.0)),
)

# Two texels of ring, the same as the de-fin filter uses. Every shift below is
# by exactly one texel, so the wrap np.roll performs lands in the outer ring and
# is cropped away before it can reach anything that is kept. One would be
# enough; two is the number already in the tree and matching it is worth more
# than the few hundred kilobytes.
PAD = 2

# Dry scree. Not a tuning knob pulled from nowhere: the angle of repose for
# loose angular rock is conventionally quoted between about 30 and 37 degrees,
# and 34 sits in the middle of that. It is a DEFAULT, not a measurement of
# anything in this project, and any archetype is free to want a different one --
# ice is shallower, blocky basalt is steeper.
REPOSE_DEFAULT = 34.0


# THE ANGLE OF REPOSE, PER ARCHETYPE.
#
# WHAT THESE NUMBERS ARE. The angle of repose is a physical property of loose
# granular material: dry sand is conventionally quoted around 30 to 35 degrees,
# angular scree 34 to 37, gravel higher. The entries below are chosen from each
# archetype's surface character and its parent planet, and NOTHING IN THIS TREE
# MEASURES THEM. They are estimates in the strict sense this project uses the
# word. [estimate]
#
# AND THERE IS A REAL LIMITATION BEHIND THE HIGH ONES, which is worth stating
# rather than hiding in a number. Thermal erosion does not know the difference
# between scree and bedrock: it shaves everything above the angle. But a cliff
# in a stone forest is not loose material waiting to collapse, it is rock
# standing where it is jointed. Setting Spire to 34 degrees would not make it
# more realistic, it would demolish the archetype -- and Spire already measures
# 0.0000% one-texel walls and 0.04% over 75 degrees, so there is nothing wrong
# with it to fix. Those two figures come from newworlds/check_slope.py run
# against the shipped maps. [checked: check_slope]
#
# So a high angle here does not claim the material is unusually stable. It says
# THIS WORLD'S STEEPNESS IS THE POINT, so only the genuinely extreme is touched.
# The low ones are worlds whose steep ground is loose and should not be.
#
# A world absent from this table is not eroded at all.
REPOSE = {
    # Loose and fine. Sand and dust want the shallowest angles there are.
    "Dunes":       32.0,   # Pertam sand, aeolian and well sorted
    "Methane":     30.0,   # Titan: soft organics, and already the flattest world

    # Soil, scree and regolith. The ordinary case, near dry angular rock.
    "Continental": 34.0,
    "Archipelago": 34.0,
    "Tundra":      33.0,   # frozen soil, slumps easily when it goes
    "Quagi":       34.0,   # a Continental variant, same span, same materials
    "Canyon":      34.0,   # Mars: dust over rock
    "Mesa":        35.0,
    "Highland":    35.0,   # mountain scree
    "Basin":       35.0,   # lunar regolith, measured near 35 on the Moon itself
    "Cratered":    35.0,
    "Seam":        35.0,
    "Cinder":      36.0,   # volcanic blocks and ash, more angular than regolith

    # Steepness is the archetype. Only the extreme gets touched.
    "Volcanic":    38.0,   # blocky lava stands steeper than scree
    "Shattered":   38.0,   # the plates and their chasms are the world
    "Rift":        40.0,
    "Terminator":  40.0,   # the ice sheet is structural, not a pile
    "Floe":        42.0,   # nitrogen ice, rigid at this scale
    "Glacial":     45.0,   # ice is not granular; sera stand near vertical
    "Fissure":     45.0,
    "Spire":       45.0,   # towers are jointed rock, not a heap of it
}


def repose_for(archetype, default=None):
    """The repose angle for an archetype, or None if it is not to be eroded."""
    return REPOSE.get(archetype, default)


def talus_step(hill_span, res, angle):
    """The per-texel height difference that IS `angle`, in normalised units."""
    f = texel_factor(hill_span, res)
    if f <= 0:
        return np.inf
    return np.tan(np.radians(angle)) / f


def _pad64(faces, face, pad):
    """pad_face in float64.

    THE RING MUST BE THE SAME PRECISION AS THE INTERIOR. pad_face defaults to
    float32 because the de-fin filter has always worked there and changing it
    would move every shipped map. Erosion works in float64, and a float32 ring
    around a float64 array means the only rounded part of the world is the part
    that crosses a face boundary. Inside python that is invisible; against a C#
    port, where a Grid is double throughout, it is a disagreement at exactly the
    twelve edges the halo exists to get right.
    """
    return G.pad_face(faces, face, pad, dtype=np.float64)


def _shift(a, dy, dx):
    return np.roll(np.roll(a, dy, axis=0), dx, axis=1)


def thermal(faces, hill_span, angle=REPOSE_DEFAULT, passes=8, rate=0.5,
            pad=PAD, pad_fn=None):
    """
    Every face, with material above the repose angle moved downhill.

    `faces`   dict of six float arrays, height normalised to 0..1
    `rate`    share of the excess moved per pass, per neighbour pair. Below 1
              for stability: moving the whole excess at once makes a texel
              overshoot below its neighbour and the pair oscillates.
    `passes`  how many times. More passes reach further, they do not go deeper:
              the operator has a fixed point, which is terrain at or under the
              repose angle everywhere.

    `pad_fn`  how a face gets its ring of neighbours. Defaults to
              gen_planet_maps.pad_face, which fetches the TRUE neighbouring
              texels off the other five faces. It is a parameter only so that
              regress/erode_check.py can substitute ordinary edge padding and
              demonstrate that the seam check can tell the difference -- if the
              wrong padding produced the same answer, the check would be
              proving nothing.

    Returns a new dict. The input is not touched.
    """
    cur = {f: np.asarray(faces[f], np.float64) for f in G.FACES if f in faces}
    if not cur:
        return cur
    res = cur[next(iter(cur))].shape[0]
    step = talus_step(hill_span, res, angle)
    if not np.isfinite(step):
        return cur

    # THE PER-CELL BUDGET IS THE WHOLE STABILITY ARGUMENT, AND THE FIRST
    # VERSION DID NOT HAVE ONE.
    #
    # It moved `rate/2 * excess` to each of the eight neighbours independently,
    # so a peak surrounded by lower ground gave away up to eight times its own
    # excess in a single pass. That undershoots past every neighbour, the pair
    # swaps roles, and the swing grows: measured on Continental at 512, the
    # share of the surface above 34 degrees went UP from 20.3% to 24.5% over 38
    # passes and the array reached float64 overflow and NaN somewhere before
    # 150. It looked like a plausible erosion pass for about a dozen passes,
    # which is the dangerous part. Those figures come from the run that found
    # the bug, on code that no longer exists, and nothing reproduces them.
    # [estimate]
    #
    # What IS reproduced on every run is the opposite of them: this version
    # stays finite, and its p99.9 slope falls monotonically as passes are
    # added. [checked: erode_check]
    #
    # So a cell decides ONCE what it is giving away this pass -- half its
    # largest excess, which is the amount that would bring it level with its
    # steepest neighbour -- and then splits that between its downhill
    # neighbours in proportion to how far each one is below it. Total outflow
    # is bounded by the cell's own excess whatever the terrain looks like.
    give = 0.5 * float(rate)

    for _ in range(max(1, int(passes))):
        deltas = {}
        for f in cur:
            p = (pad_fn or _pad64)(cur, f, pad)
            excess = []
            total = np.zeros_like(p)
            biggest = np.zeros_like(p)
            for dy, dx, dist in NEIGHBOURS:
                # How far this cell stands above that neighbour, beyond what
                # the repose angle allows at that neighbour's distance.
                e = np.maximum((p - _shift(p, -dy, -dx)) - step * dist, 0.0)
                excess.append(e)
                total += e
                biggest = np.maximum(biggest, e)

            if not biggest.any():
                deltas[f] = np.zeros((res, res))
                continue

            budget = give * biggest
            # np.errstate rather than adding an epsilon: where total is zero,
            # every e is zero too, so the share is genuinely undefined and the
            # answer is zero. Hiding that behind a fudge factor would make the
            # arithmetic depend on the size of the fudge.
            with np.errstate(divide="ignore", invalid="ignore"):
                inv = np.where(total > 0.0, 1.0 / total, 0.0)

            d = np.zeros_like(p)
            for e, (dy, dx, _dist) in zip(excess, NEIGHBOURS):
                move = budget * e * inv
                d -= move
                # ...and the same material arrives at that neighbour.
                d += _shift(move, dy, dx)
            deltas[f] = d[pad:res + pad, pad:res + pad]
        for f in cur:
            cur[f] = cur[f] + deltas[f]
    return cur
