"""
Water that flows: a shallow-water solver on the cube, for PlanetLab, offline.

WHAT THIS IS AND IS NOT

It is the virtual-pipes shallow-water model -- Mei, Decaudin and Hu (2007), and
the same family Cities: Skylines 1 has been running in a shipping game since
2015. Per cell a column of water; per pipe a one-way flux driven by the
difference in hydraulic head; a scaling step that stops a cell giving away more
than it has.

It is NOT anything the game renders. Space Engineers has no water of its own,
and the Water Mod holds a Dictionary<MyPlanet, WaterComponent> -- one body per
planet, a sphere of a single radius. A lake at altitude cannot be expressed
there at all. So this runs offline and what ships is what the water DID: the
terrain it carved, and a depth field saying where it stood. See
GITHUB_RESEARCH.md pass 4.

THE MODEL, IN THE ORDER THE STEPS RUN

  1. rain      d += rain * dt, everywhere or from a source field
  2. flux      f = max(0, f * damping + dt * gravity * area * dhead / length)
  3. scale     if the four outflows exceed the column, scale all four down
  4. deliver   every pipe's flux is added to the cell it points at
  5. depth     d += dt * (inflow - outflow) / area
  6. evaporate d *= (1 - evaporation * dt)

Step 3 is what makes it stable and it is not optional: without it a shallow
cell surrounded by deeper ones goes negative, the head inverts, and the pair
oscillates. It is the same shape of guard as the per-cell budget in erode.py,
and for the same reason -- the thermal pass reached NaN before a hundred and
fifty passes without one.

THE CUBE IS NOT A UNIFORM GRID, AND THAT MATTERS MORE HERE THAN FOR EROSION

A gnomonic face is stretched: for face coordinates (u, v) the area element goes
as 1/r^3 with r = sqrt(1 + u^2 + v^2), and r^3 reaches about 5.196 at a corner.
A corner cell subtends roughly a fifth of the solid angle of a centre cell.
Thermal erosion could ignore that, because it moves a height difference and the
answer is a slope either way. Water cannot: depth is volume over AREA, and
drainage accumulates. Treating every cell as the same size makes every basin
near a face centre collect several times too much water and produces an
artefact that is not even at the seam -- it is a face-centred bloom.

So each cell carries its own area, and the edge length is the square root of it.
THAT IS AN APPROXIMATION AND IT IS AN ISOTROPIC ONE: the real metric is
anisotropic, stretched more along one axis than the other away from the face
centre. regress/water_check.py measures what the metric is worth rather than
asserting it is enough -- see the with-and-without comparison there.


SEAMS: FOUR ATTEMPTS, AND WHY THE FOURTH ASKS A DIFFERENT QUESTION
=================================================================

Depth crosses faces on gen_planet_maps.pad_face, and that part was always
exact. FLUX was the hard part, because a flux is directional and pad_face
carries values, not vectors: "the pipe to my left" on one face is some other
pipe on the next.

The first three attempts kept one architecture: every face computes a flux for
its halo as well as its interior, and the problem is to make face A's copy of a
boundary pipe agree with face B's. Measured on the same world, seam p99 on the
depth field:

    flux stored padded, ring keeps its own history          148.8
    ring zeroed each step (boundary pipes lose momentum)     14.0
    flux_halo_map, built from the halo's side                37.7
    flux_halo_map, built from the OWNER's side                8.3

The second looks best on that column and was the worst of the four in practice:
water arriving at a face edge lost its momentum and STOPPED there, so depth
piled along all twelve seams and kept growing with the step count. A number is
not a verdict.

THE OWNER-SIDE MAP RESOLVED 83.3% OF THE FIRST RING AND 69.9% OF THE HALO, and
the rest would not close. Those two figures were taken from the mapping code
that this file no longer contains, so nothing here reproduces them. [estimate]

THE REASON IT WOULD NOT CLOSE IS GEOMETRY, NOT EFFORT, and that part is still
checkable from gen_planet_maps alone. At 32 per face:

    front's halo row -1 lands on up's row 31, and the COLUMN agrees for all
    32 of 32 cells.
    front's halo row -2 lands on up's row 30, and the column agrees for
    12 of 32. It slips at both ends of the edge. [estimate]

Two gnomonic faces share an edge exactly and diverge immediately away from it.
So "which of the owner's four pipes is my halo cell's pipe k" has an answer
only for the pipes that stay on the edge, and no answer at all for the one
pointing away from it. That question was never going to close.

SO IT IS NOT ASKED ANY MORE. There is no halo flux. Every pipe belongs to
exactly one cell on exactly one face, keeps its own momentum between steps like
any other, and DELIVERS to whichever cell it points at -- which may be on
another face, and nothing in the solver treats that as a special case. Inflow
is a scatter-add over that delivery list rather than a neighbour's flux
re-derived from our side.

  * EVERY pipe carries momentum. Not 83%. There is no boundary pipe, because
    there is no boundary -- a pipe is a pipe.
  * Conservation is EXACT by construction. What leaves a cell is added to the
    cell it was aimed at, once. It used to leak; on a rough world the old
    solver lost 1.8e-4 of the total over 1000 steps and this one loses 0.0,
    at every step count and on every world tested. [checked: water_check]
  * The two faces sharing a pipe can no longer disagree about it, because only
    one of them has it.
  * It is also about 2.3x faster, because six padded (res+4)^2 flux arrays per
    step were most of the work.

THE EIGHT CORNERS ARE NOT A PROBLEM HERE, AND THE RECEIVED STORY THAT THEY ARE
WAS ABOUT A DIFFERENT STENCIL. A cube corner cell has seven neighbours instead
of eight -- which matters to erode.py, whose stencil is eight. THIS stencil is
four, and counted rather than assumed, every cell on the cube has exactly four
pipes out and exactly four pipes in, at every resolution from 2 to 256 per
face, with the delivery map fully reciprocal. `pipe_census` is that count and
regress/water_check.py runs it. [checked: water_check]

The delivery target of a pipe is `locate_cube` of the direction one index off
the cell -- exactly the direction `pad_face` samples for that pipe's head
difference. So the head a pipe is driven by and the cell it delivers into are
the same cell everywhere on the cube, bit for bit, and the check asserts that
rather than trusting it. [checked: water_check]

WHAT DID NOT CHANGE, WHICH IS THE PART WORTH READING. The missing momentum
could only bite where step 3's outflow cap is active, and on a smooth sheet it
never is. So the defect was real, was worth removing, and was invisible in
every test that existed -- which is the useful lesson, not the fix.

Against a copy of the previous solver kept outside this tree: the two agree to
3e-16 on smooth worlds; on rough terrain the cap fires on 58% of boundary
cell-steps, the two differ by up to 1.6e-3 in depth, and only one conserves
water. Nothing in this tree reproduces those three figures, because the code
they were taken from is not in it -- they are history, not findings. What IS
re-taken every run is the consequence: on the same rough world, this solver's
conservation error is exactly zero. [estimate]

AND THERE IS STILL AN ARTEFACT NEAR FACE EDGES. It is NOT this one. On a
perfectly symmetric world -- flat terrain, one blob of water, where depth must
depend on angular distance alone -- cells within two texels of a face edge sit
about 4x further off the radial profile than interior cells do while the front
is still moving. It is identical in the old solver and this one, so it is not
the flux topology; it is the isotropic `length = sqrt(area)` standing in for a
metric that is anisotropic, which makes the wave speed vary with position, most
strongly where the stretch is worst -- at the edges and corners.

IT DECAYS. By equilibrium the same measurement reads 0.86x -- face boundaries
QUIETER than the interior -- and a flat world with one blob of water levels to
0.00000% of its own mean depth, seams and all. Both are re-taken every run.
[checked: water_check]

Replacing sqrt(area) with the true per-direction width/length was tried and is
NOT in here, because it did not clearly win: on the flat blob it improved the
ratio at 1000 and 3000 steps (2.5x and 3.0x against 4.7x and 4.4x) and made it
much worse at 300 (7.8x against 1.4x). A physics change that trades one
transient for another is not an improvement until something says which
transient matters, and nothing does yet. The measurement is in the check so the
next attempt starts from a number.
"""
import numpy as np

from . import gen_planet_maps as G

# Four neighbours, not eight. THE PIPE MODEL IS A FOUR-NEIGHBOUR STENCIL and
# adding diagonals is not a free improvement: the flux scaling in step 3 assumes
# the outflows it scales are the complete set for a cell, and a diagonal pipe
# on a square grid double-counts the area it drains. Thermal erosion uses eight
# because it moves a height difference, which has no such bookkeeping.
NEIGHBOURS = ((-1, 0), (1, 0), (0, -1), (0, 1))

# ONE TEXEL, NOT TWO. The de-fin filter and the erosion pass need two because
# their stencils reach that far. This needs the head of a cell's four immediate
# neighbours and nothing else, and the second ring was only ever there to hold
# a halo flux that no longer exists.
PAD = 1

# Defaults. All of these are dimensionless in a normalised world where height
# runs 0..1 and a cell is about one unit across, so they are tuning constants
# rather than physics, and they are marked as such. What makes them defensible
# is not their provenance but the checks: the solver must pool level, conserve
# what it is given, and never go negative, at these values.
GRAVITY = 9.81
# Flux carried between steps. CS1's water is famously "gelatinous" and this is
# where that comes from.
#
# IT WAS 0.9, AND THE REASON GIVEN FOR 0.9 NO LONGER EXISTS. It was buying off
# a momentum leak at the twelve face edges; there is no leak now. So the choice
# goes back to convergence, and the pond in regress/water_check.py levels to
# 0.02% of its own depth in 2000 steps at this value. [checked: water_check]
#
# AND 0.9 IS NOT QUIETER AT THE EDGES EITHER, WHICH IS WHAT IT WOULD HAVE TAKEN
# TO KEEP IT. On the symmetric worlds the edge-versus-interior ratio at 0.9 runs
# 0.10x, 6.23x, 7.79x at 600, 2000 and 6000 steps, and at 0.995 it runs 9.67x,
# 4.76x, 4.41x. Low damping does not remove the artefact; it arrives later and
# then stays, while high damping peaks sooner and decays. The check re-takes the
# 0.995 column only, so the 0.9 one is history. [estimate]
DAMPING = 0.995
DT = 0.02
EVAPORATION = 0.0    # off by default: it is a choice, not a fact
RAIN = 0.0


def cell_area(face, res):
    """
    Relative solid angle per texel of a face, mean 1.

    THE 1/r^3 IS THE WHOLE POINT. Normalised so the mean over a face is one,
    which keeps the tuning constants above meaning the same thing at any
    resolution and makes "area" read as "how much bigger than average".
    """
    i = (np.arange(res, dtype=np.float64) + 0.5) / res
    s = 2.0 * i - 1.0
    S, T = np.meshgrid(s, s)
    r = np.sqrt(1.0 + S * S + T * T)
    a = 1.0 / (r ** 3)
    return a / a.mean()


# Cached per res: where every pipe on the cube delivers.
_PIPE_GRAPH = {}


def cell_id(face, row, col, res):
    """A cell's index in the flattened six-face world."""
    return (G.FACES.index(face) * res + row) * res + col


def pipe_graph(res):
    """
    For every cell of every face and every one of its four pipes: the flat id
    of the cell that pipe delivers to.

    THIS REPLACES flux_halo_map AND IS A SMALLER QUESTION, WHICH IS THE POINT.
    The old map asked "which of the owner's pipes is the same pipe as mine",
    which needs the two faces' grids to correspond away from their shared edge,
    and they do not. This asks "where does MY pipe go", which every pipe has an
    answer to because it is just a direction: index one off the cell, and
    locate_cube says which cell owns that direction.

    It is the same direction pad_face samples for that pipe's head difference,
    so the cell a pipe is driven towards and the cell it delivers into are the
    same cell by construction rather than by agreement.
    """
    if res in _PIPE_GRAPH:
        return _PIPE_GRAPH[res]

    wide = np.arange(-1, res + 1)
    out = {}
    for f in G.FACES:
        v = G.face_dirs_at(f, res, wide, wide)
        gf, gr, gc = G.locate_cube(v, res)
        flat = (gf.astype(np.int64) * res + gr) * res + gc
        per = []
        for dy, dx in NEIGHBOURS:
            per.append(flat[1 + dy:1 + dy + res, 1 + dx:1 + dx + res].copy())
        out[f] = np.stack(per)
    _PIPE_GRAPH[res] = out
    return out


def pipe_census(res, faces=None, graph=None):
    """
    How well connected the cube is, counted rather than asserted.

    Returns a dict with the number of pipes, how many are blocked and why, and
    the distribution of how many pipes deliver INTO each cell. The received
    wisdom was that the eight cube corners cannot have four; that is true of an
    eight-neighbour stencil and false of this one, and this is what settles it
    rather than a comment either way.

    `graph` overrides the real map, and exists for exactly one caller:
    regress/water_check.py hands it a deliberately corrupted one to prove this
    function can report a cube that is NOT four-regular. A census that only
    ever sees a correct map has never been shown to be able to fail.
    """
    names = list(faces) if faces else list(G.FACES)
    graph = pipe_graph(res) if graph is None else graph
    present = np.zeros(6, bool)
    for f in names:
        present[G.FACES.index(f)] = True

    r, c = np.mgrid[0:res, 0:res]
    total = self_ = absent = 0
    inflow = np.zeros(6 * res * res, np.int64)
    for f in names:
        own = (G.FACES.index(f) * res + r) * res + c
        dst = graph[f]
        loop = dst == own[None]
        gone = ~present[dst // (res * res)]
        live = ~(loop | gone)
        total += dst.size
        self_ += int(loop.sum())
        absent += int(gone.sum())
        inflow += np.bincount(dst[live].ravel(), minlength=6 * res * res)

    keep = np.zeros(6 * res * res, bool)
    for f in names:
        fi = G.FACES.index(f)
        keep[fi * res * res:(fi + 1) * res * res] = True
    degrees = np.bincount(inflow[keep], minlength=9)
    return {"pipes": total, "self": self_, "off_world": absent,
            "in_degree": degrees}


def _pad64(faces, face, pad):
    return G.pad_face(faces, face, pad, dtype=np.float64)


def simulate(terrain, water=None, steps=200, dt=DT, gravity=GRAVITY,
             damping=DAMPING, rain=RAIN, evaporation=EVAPORATION,
             pad=PAD, use_metric=True, pad_fn=None):
    """
    Run the solver. Returns (water, flux) with water a dict of six faces.

    `terrain`     dict of six float arrays, height normalised 0..1
    `water`       starting depth per cell; None means dry
    `rain`        depth added per unit time, everywhere
    `evaporation` fraction of the column removed per unit time
    `use_metric`  weight cells by their true solid angle. Off is WRONG and is
                  a parameter only so regress/water_check.py can measure how
                  wrong -- a correction nobody has measured is a correction
                  nobody should trust.

    Fewer than six faces is allowed and behaves as a WALL, not as a hole: a
    pipe pointing at a face that is not here is blocked, so nothing drains into
    nowhere and the total is still conserved. That is a test convenience; a
    real world has six.

    The terrain is not modified. This stage moves water only; coupling it to
    erosion and sediment is the next piece and is deliberately not here yet.
    """
    faces = [f for f in G.FACES if f in terrain]
    if not faces:
        return {}, {}
    res = terrain[faces[0]].shape[0]
    padder = pad_fn or _pad64

    h = {f: np.asarray(terrain[f], np.float64) for f in faces}
    d = ({f: np.zeros((res, res)) for f in faces} if water is None
         else {f: np.asarray(water[f], np.float64).copy() for f in faces})

    if use_metric:
        area = cell_area(faces[0], res)
    else:
        area = np.ones((res, res))
    length = np.sqrt(area)

    # ---- the delivery list, built once -----------------------------------
    #
    # EVERY PIPE IS OWNED BY ONE CELL AND KEEPS ITS OWN MOMENTUM. There is no
    # halo flux and no boundary case: a pipe that happens to point off the side
    # of a face delivers to a cell on another face, and nothing else about it
    # is different. That is why conservation here is exact rather than measured
    # -- each flux value is subtracted from one cell and added to one cell, and
    # `np.bincount` over the delivery ids is that addition.
    graph = pipe_graph(res)
    present = np.zeros(6, bool)
    for f in faces:
        present[G.FACES.index(f)] = True

    r, c = np.mgrid[0:res, 0:res]
    live = {}
    for f in faces:
        own = (G.FACES.index(f) * res + r) * res + c
        dst = graph[f]
        live[f] = ~((dst == own[None]) | (~present[dst // (res * res)]))
    ids = np.concatenate([graph[f][live[f]] for f in faces])
    ncells = 6 * res * res

    flux = {f: np.zeros((4, res, res)) for f in faces}
    surf = {}
    inner = (slice(pad, res + pad), slice(pad, res + pad))

    for _ in range(max(0, int(steps))):
        if rain:
            for f in faces:
                d[f] = d[f] + rain * dt

        # PHASE 1: every face computes its own pipes, from the previous depth.
        # No face reads another face's flux, so there is no update-order
        # question left to get wrong -- this is a clean Jacobi step whatever
        # order G.FACES happens to be in.
        for f in faces:
            surf[f] = h[f] + d[f]
        for f in faces:
            ph = padder(surf, f, pad)
            here = ph[inner]
            fl = flux[f]
            total_out = np.zeros((res, res))
            for k, (dy, dx) in enumerate(NEIGHBOURS):
                there = ph[pad + dy:pad + dy + res, pad + dx:pad + dx + res]
                acc = dt * gravity * area * (here - there) / length
                v = np.maximum(0.0, fl[k] * damping + acc)
                v *= live[f][k]
                fl[k] = v
                total_out += v

            # A cell cannot send away more water than it has. The factor is
            # applied to all four pipes at once so their proportions are
            # preserved -- scaling them one at a time would quietly turn the
            # flow direction towards whichever pipe was scaled last.
            volume = d[f] * area
            with np.errstate(divide="ignore", invalid="ignore"):
                sc = np.where(total_out * dt > volume,
                              np.where(total_out > 0.0,
                                       volume / (total_out * dt), 0.0),
                              1.0)
            fl *= sc

        # PHASE 2: deliver. One scatter-add over the whole cube.
        vals = np.concatenate([flux[f][live[f]] for f in faces])
        inflow = np.bincount(ids, weights=vals, minlength=ncells)

        for f in faces:
            fi = G.FACES.index(f)
            got = inflow[fi * res * res:(fi + 1) * res * res].reshape(res, res)
            sent = flux[f].sum(axis=0)
            nd = d[f] + dt * (got - sent) / area
            # Clamped at zero: the scaling above makes this exact in theory and
            # rounding can still put a cell a few ulps under.
            d[f] = np.maximum(nd, 0.0)
            if evaporation:
                d[f] *= max(0.0, 1.0 - evaporation * dt)

    return d, flux
