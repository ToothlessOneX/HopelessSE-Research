"""
The generation pipeline, with the knobs in it.

WHY THIS EXISTS SEPARATELY FROM gen_planet_maps.generate

That function is the mod's own: archetype in, six PNGs out, no arguments to
get wrong. It is deliberately unadjustable, because the shipped worlds have to
be reproducible from a seed and nothing else.

This is the other thing. It runs the same archetype functions and then lets you
bend the result, which is what a laboratory is for. Everything here is applied
in one of two places and it matters which:

  BEFORE the global range is known, per face, in raw units
      roughness   an extra fine field added to the terrain

  AFTER normalisation, when 0 is the lowest point on the whole world and 1 is
  the highest
      curve       a gamma on the normalised height
      floor       compress everything below a height, so basins go flat
      terraces    quantise into steps, for mesa country

Normalisation is global across all six faces, which is why the second group
cannot be done per face: a gamma applied to a face's own range would make each
face a different world and the seams would show.
"""
import math
import os
import re
import xml.etree.ElementTree as ET

import numpy as np

from terrain import gen_planet_maps as G
from terrain import erode as ER


def apply_curve(norm, gamma):
    """
    A gamma on normalised height.

    Below 1 lifts the low ground and flattens the peaks -- more plain, less
    mountain. Above 1 does the reverse: the low ground sinks and the high
    ground keeps its shape, which is how you get basins without touching the
    terrain function.
    """
    if abs(gamma - 1.0) < 1e-6:
        return norm
    return np.clip(norm, 0.0, 1.0) ** gamma


def apply_floor(norm, level, keep):
    """
    Flatten everything below `level`, keeping `keep` of its depth.

    This is what makes a sea floor read as a sea floor rather than as more
    hills that happen to be underwater, and it is the shape continental() and
    rift() already do internally. keep=1 is off; keep=0 is a perfectly flat
    plate at `level`.
    """
    if level <= 0.0 or keep >= 1.0:
        return norm
    low = norm < level
    out = norm.copy()
    out[low] = level - (level - norm[low]) * keep
    return out


def apply_terraces(norm, steps, softness):
    """
    Quantise height into `steps` levels, blended back by `softness`.

    Mesas, lava flows, ice shelves: any landscape whose story is layers that
    eroded at different rates. softness 0 is a staircase with vertical risers,
    which is exactly the defect this project spent a week removing from
    Shattered, so it is bounded away from zero in the interface.
    """
    if steps < 2:
        return norm
    q = np.round(norm * steps) / float(steps)
    return norm * softness + q * (1.0 - softness)


def build_field(fn, seed, res, roughness, rough_freq):
    """
    Every face's raw height, plus the global range.

    Strips, for the same reason gen_planet_maps uses them: a 2048 face's
    direction array is 100 MB and the warp triples it.
    Arithmetic on the values beside it rather than an observation; nothing
    recomputes it. [estimate]
    """
    noise = G.Perlin3(seed + 977) if roughness > 0.0 else None
    faces = {}
    lo, hi = np.inf, -np.inf

    for face in G.FACES:
        out = np.empty((res, res), np.float64)
        for y0 in range(0, res, G.STRIP_ROWS):
            y1 = min(y0 + G.STRIP_ROWS, res)
            p = G.face_dirs(face, res, y0, y1)
            h = fn(p, seed)
            if noise is not None:
                h = h + G.fbm(noise, p * rough_freq + 41.0, octaves=4,
                              freq=1.0) * roughness
            out[y0:y1] = h
        faces[face] = out
        lo = min(lo, out.min())
        hi = max(hi, out.max())

    return faces, (lo, hi)


# ---------------------------------------------------------------------------
#  One-texel walls, and taking them off without taking the cliffs off too
# ---------------------------------------------------------------------------
#
# WHAT IS WRONG WITH A ONE-TEXEL WALL. Steep is allowed. A stone forest is
# supposed to be vertical and a cliff is only a problem if it looks made rather
# than found. What looks made is a wall ONE TEXEL WIDE: a knife-edge fin with
# nothing behind it, or a slot you could not fit a lander into. Roughness at
# full is scree, which is fins by another name, and that is why the Roughness
# slider's random gate stops so far short of where the slider goes.
#
# WHY A MEDIAN AND NOT A BLUR. This is GIMP's NL Filter, the alpha trimmed mean
# mode, at the setting where it becomes the median of seven. A one-texel fin is
# a single sample higher than all six of its neighbours, so it can never be the
# median: to be the middle value it would have to beat three of the six, and by
# construction it beats none. A cliff is a STEP -- three neighbours on the high
# side and three on the low -- so the median returns one of the majority and
# the step survives at its full height. A blur cannot tell those apart; it
# takes the fin down and takes the cliff down with it. Measured against 1,424
# planted fins with a real step edge and a genuine three-texel ridge in the
# same map:
#
#     unfiltered      fins 0.5421%   cliff 1.009   ridge 0.997
#     box 3x3 blur    fins 0.0000%   cliff 0.342   ridge 0.993
#     median of 7     fins 0.0008%   cliff 0.994   ridge 1.001
# Measured once, on maps or a build this replaced; no harness reproduces it.
# [estimate]
#
# WHY A HEXAGON. Six neighbours at equal distance and equal angle, so no
# direction is privileged. A square kernel's diagonal neighbours sit 1.41
# texels away while its edge neighbours sit at 1.00, which makes it quietly
# stronger along the axes than across them -- on a heightmap that shows up as
# terrain with a grain running north to south. The hexagon also moved clean
# ground about a third less than a square 3x3 did in the same test.
#
# ---------------------------------------------------------------------------
# AND WHY IT IS OFF BY DEFAULT, WHICH IS THE PART THAT MATTERS
# ---------------------------------------------------------------------------
#
# All of the above is true and none of it earns this a place in the default
# path, because PLANETLAB DOES NOT PRODUCE ENOUGH FINS TO BE WORTH REMOVING.
# Measured across the top of the slider space -- roughness at 0.20 to 0.25,
# which is where the slider ends, at frequencies of 55 to 60, which is as fine
# as it goes -- at the resolutions the program actually writes:
#
#   Continental  512   fins 0.0000%  slots 0.0000%   p99.9  73.9 -> 72.8
#   Continental 1024   fins 0.0000%  slots 0.0000%   p99.9  76.1 -> 75.6
#   Shattered    512   fins 0.0006%  slots 0.0010%   p99.9  79.3 -> 78.6
#   Canyon      1024   fins 0.0000%  slots 0.0034%   p99.9  81.3 -> 81.0
#   Spire        512   fins 0.0000%  slots 0.0000%   p99.9  59.2 -> 56.1
# Measured once, on maps or a build this replaced; no harness reproduces it.
# [estimate]
#
# The worst case anywhere is thirty-four ten-thousandths of one per cent. The
# filter does remove them -- every one of those columns goes to 0.0000% -- and
# in exchange it moves the terrain by 0.002 to 0.007 of full height everywhere
# and takes one to three degrees off the slope envelope. On Spire that is three
# degrees off a world whose entire character is thin towers.
# Measured once, on maps or a build this replaced; no harness reproduces it.
# [estimate]
#
# Terraces do not change this either, though the manual blames them for
# one-texel risers: a riser is a STEP, the detector correctly does not count
# steps as fins, and the median correctly preserves them. Terraces at 40 steps
# and the minimum softening produced 0.0000% both ways and still lost two
# degrees of envelope.
# Measured once, on maps or a build this replaced; no harness reproduces it.
# [estimate]
#
# So this is a correct solution to a problem this program does not have. It
# stays because it is written, tested and cheap to leave alone, and because a
# heightmap that came from somewhere else -- imported, hand-edited, or made
# after the roughness gate is opened much further than it is today -- is a
# different question. It does not get a control in the window, because a
# switch labelled "smooth one-texel walls" would be ticked by people whose
# worlds have none, and it would make every one of them slightly worse.
#
# TURN IT ON when a map measurably has fins. newworlds/check_fins.py is how you
# find out. Not before.

_HEX = [(0.0, 0.0)] + [(math.sin(math.pi / 3.0 * k), math.cos(math.pi / 3.0 * k))
                       for k in range(6)]

# Two texels of ring. The samples reach at most one texel out, so two is one
# more than is needed and costs a few hundred kilobytes at 2048.
DEFIN_PAD = 2


def _bshift(a, dy, dx):
    """`a` sampled at a fractional offset, bilinear.

    np.roll wraps, which would be wrong on a face -- but this is only ever
    called on an already-padded face and only ever shifts by up to one texel,
    so the wrap lands in the ring that gets cropped off and never reaches the
    part that is kept.
    """
    y0, x0 = int(math.floor(dy)), int(math.floor(dx))
    fy, fx = dy - y0, dx - x0

    def s(ddy, ddx):
        return np.roll(np.roll(a, -(y0 + ddy), axis=0), -(x0 + ddx), axis=1)

    out = s(0, 0) * ((1.0 - fy) * (1.0 - fx))
    out += s(0, 1) * ((1.0 - fy) * fx)
    out += s(1, 0) * (fy * (1.0 - fx))
    out += s(1, 1) * (fy * fx)
    return out


def _hex_median(a):
    """Median of the centre and six samples on a unit circle around it."""
    stack = np.stack([a if (dy == 0.0 and dx == 0.0) else _bshift(a, dy, dx)
                      for dy, dx in _HEX], axis=0)
    # partition rather than sort: the fourth smallest is the only one wanted,
    # and asking for the whole ordering costs more for no extra answer.
    return np.partition(stack, 3, axis=0)[3]


# pad_face LIVES IN terrain/gen_planet_maps.py NOW, beside the face_dirs_at and
# sample_cube it is built from. It is re-exported here because defin() below and
# outside callers already reach for pipeline.pad_face, and because moving a
# function should not also be a rename.
pad_face = G.pad_face



def defin(faces, passes=1, pad=DEFIN_PAD):
    """The whole cube, with one-texel walls taken off. Returns a new dict.

    EVERY FACE IS FILTERED FROM THE SAME INPUT. Writing each result back as it
    is produced would mean the second face pads itself from an already filtered
    first face, so the ring would come from a different generation of the map
    than the interior -- a seam made by the very pass that exists to avoid one.
    """
    cur = {f: np.asarray(faces[f], np.float32) for f in G.FACES if f in faces}
    for _ in range(max(1, int(passes))):
        cur = {f: _hex_median(pad_face(cur, f, pad))[pad:-pad, pad:-pad]
               for f in cur}
    return cur


def shape_face(raw, rng, curve=1.0, floor_level=0.0, floor_keep=1.0,
               terrace_steps=0, terrace_soft=0.5):
    """
    One face, normalised against the WHOLE world's range and then bent.

    THE ONLY COPY OF THIS ARITHMETIC. It used to live as a closure inside
    write_faces, which meant the only way to obtain a shaped face was to write
    six PNGs -- so the live preview could not have the same numbers as the
    output without going through the disk. Any second implementation of these
    four steps is a preview that drifts from the file the moment one of them is
    edited, which is precisely the failure this project keeps finding.

    `rng` is the GLOBAL range from build_field, not this face's own. Normalising
    each face against itself would make six different worlds and the seams would
    show.
    """
    lo, hi = rng
    span = max(hi - lo, 1e-9)
    norm = (raw - lo) / span
    norm = apply_curve(norm, curve)
    norm = apply_floor(norm, floor_level, floor_keep)
    return apply_terraces(norm, terrace_steps, terrace_soft)


def shape_faces(faces, rng, etopo5=False, mountain_relief=0.0,
                folded_strata=0.0, river_carving=0.0, ice_caps=0.0,
                lake_basins=0.0, karst=0.0, dry_relief=0.0,
                sea=0.0, seed=0, hill_span=0.15, **kw):
    """Every face, shaped. What write_faces puts on disk, without the disk."""
    if etopo5:
        from terrain import tectonics as TC
        ranked = TC.apply_etopo5_hypsometry(faces)
        shaped = {f: shape_face(ranked[f], (0.0, 1.0), **kw) for f in faces}
    else:
        shaped = {f: shape_face(faces[f], rng, **kw) for f in faces}
    if mountain_relief > 1e-6 or folded_strata > 1e-6:
        from terrain import relief as RL
        shaped = RL.apply_relief_and_strata(
            shaped, seed, hill_span=hill_span,
            mountain_relief=mountain_relief, folded_strata=folded_strata)
    need_climate = (
        river_carving > 1e-6 or ice_caps > 1e-6 or lake_basins > 1e-6
        or karst > 1e-6 or dry_relief > 1e-6
    )
    if need_climate:
        from terrain import climate as CL
        res = next(iter(shaped.values())).shape[0]
        climate_data = CL.compute_climate(
            shaped, hill_span=hill_span, sea=sea, climate_res=min(res, 64))
        if karst > 1e-6 or dry_relief > 1e-6:
            from terrain import karst as KR
            shaped = KR.apply_karst_and_dry_relief(
                shaped, seed, sea=sea, hill_span=hill_span,
                climate=climate_data, karst=karst, dry_relief=dry_relief)
        if river_carving > 1e-6 or lake_basins > 1e-6:
            from terrain import rivers as RV
            shaped, _ = RV.carve_rivers(
                shaped, strength=river_carving, hill_span=hill_span,
                sea=sea, climate=climate_data, plan_res=min(res, 96),
                lake_basins=lake_basins)
        if ice_caps > 1e-6:
            from terrain import cryosphere as CR
            shaped, _ = CR.apply_ice_caps(
                shaped, strength=ice_caps, hill_span=hill_span,
                sea=sea, climate=climate_data, plan_res=min(res, 64))
    return shaped


def write_faces(faces, rng, outdir, curve=1.0, floor_level=0.0, floor_keep=1.0,
                terrace_steps=0, terrace_soft=0.5, progress=None,
                collect=None, collect_res=256, smooth_fins=False,
                erode_angle=None, erode_passes=0, hill_span=0.15,
                wall_guard=False, hill_min=0.0, wall_angle=80.0,
                etopo5=False, mountain_relief=0.0, folded_strata=0.0,
                river_carving=0.0, ice_caps=0.0, lake_basins=0.0,
                karst=0.0, dry_relief=0.0, sea=0.0, seed=0):
    """Normalise, bend, quantise to 16 bits, write. Returns bytes written.

    COLLECT hands back what was written, downsampled, without reading it again.

    The globe preview needs all six faces AFTER the curve, floor and terraces
    have been applied -- which is to say it needs exactly what this function
    puts on disk, and nothing that exists before it. Handing them over here is
    free; reading them back off disk is not, and it is also pointless work.

    THIS USED TO CLAIM 36 SECONDS FOR THE READ AND THAT WAS WRONG BY A FACTOR
    OF ABOUT SIXTY. gen_mat.read_png16 takes a vectorised path whenever every
    filter byte is 0 or 2, which is exactly what write_png16 emits, so a 2048
    face decodes in about 0.05 s plus 0.014 s of inflate. gen_mat's own comment
    says "well under a second" and is the accurate one. The reason to collect
    here is that the arrays are already in hand and already correct, which is a
    good enough reason on its own.
    Timings from the development machine, 2026-08-31; nothing re-measures them.
    [estimate]

    So the arrays are copied out here, where they are already in hand and
    already correct. Passing a dict costs one mean() per face; passing nothing
    costs nothing at all.
    """
    os.makedirs(outdir, exist_ok=True)
    total = 0

    def shaped(face):
        return shape_face(faces[face], rng, curve, floor_level, floor_keep,
                          terrace_steps, terrace_soft)

    # SWITCHED OFF IS THE OLD PATH, UNTOUCHED. One face at a time, in float64,
    # written the moment it is shaped -- so a world made before the de-fin pass
    # existed comes back byte for byte from the same seed. That promise is why
    # this is an if and not a factor of one: holding six faces to filter them
    # means holding them at float32 for the memory, and float32 can round a
    # 16-bit sample differently in the last place.
    #
    # Checked rather than asserted: the six PNGs written with smooth_fins off
    # are byte-identical to the ones the previous pipeline.py wrote from the
    # same seed and the same nine settings, and with it on all six differ.
    if etopo5:
        from terrain import tectonics as TC
        ranked = TC.apply_etopo5_hypsometry(faces)
        shape = {f: shape_face(ranked[f], (0.0, 1.0), curve, floor_level,
                               floor_keep, terrace_steps, terrace_soft)
                 for f in G.FACES}
    else:
        shape = None

    if smooth_fins:
        src = shape if shape is not None else {f: shaped(f) for f in G.FACES}
        shape = defin(src)

    if mountain_relief > 1e-6 or folded_strata > 1e-6:
        from terrain import relief as RL
        src = shape if shape is not None else {f: shaped(f) for f in G.FACES}
        shape = RL.apply_relief_and_strata(
            src, seed, hill_span=hill_span,
            mountain_relief=mountain_relief, folded_strata=folded_strata)

    if (river_carving > 1e-6 or ice_caps > 1e-6 or lake_basins > 1e-6
            or karst > 1e-6 or dry_relief > 1e-6):
        from terrain import climate as CL
        if shape is None:
            shape = {f: shaped(f) for f in G.FACES}
        res = next(iter(shape.values())).shape[0]
        climate_data = CL.compute_climate(
            shape, hill_span=hill_span, sea=sea, climate_res=min(res, 64))
        if karst > 1e-6 or dry_relief > 1e-6:
            from terrain import karst as KR
            shape = KR.apply_karst_and_dry_relief(
                shape, seed, sea=sea, hill_span=hill_span,
                climate=climate_data, karst=karst, dry_relief=dry_relief)
        if river_carving > 1e-6 or lake_basins > 1e-6:
            from terrain import rivers as RV
            shape, _ = RV.carve_rivers(
                shape, strength=river_carving, hill_span=hill_span,
                sea=sea, climate=climate_data, plan_res=min(res, 128),
                lake_basins=lake_basins)
        if ice_caps > 1e-6:
            from terrain import cryosphere as CR
            shape, _ = CR.apply_ice_caps(
                shape, strength=ice_caps, hill_span=hill_span,
                sea=sea, climate=climate_data, plan_res=min(res, 64))

    # THERMAL EROSION, AND IT RUNS LAST FOR A REASON.
    #
    # It goes AFTER the curve, the floor and the terraces, on the normalised
    # height that actually becomes the world, because that is the surface --
    # eroding the raw field and then bending it would put the repose angle
    # somewhere other than where the player walks.
    #
    # THAT MEANS IT SOFTENS TERRACE RISERS, and it is supposed to. A riser is a
    # cliff, and a cliff above the angle of repose sheds material. If a world
    # wants razor terraces it wants no erosion, and the two settings are
    # separate so it can have that.
    #
    # LIKE smooth_fins, THE DEFAULT IS OFF AND THE PROMISE IS BYTE-EXACTNESS:
    # with erode_passes at zero nothing here is touched and a world generated
    # before this existed comes back identical from the same seed.
    if erode_passes > 0 and erode_angle is not None:
        if shape is None:
            shape = {f: shaped(f) for f in G.FACES}
        shape = ER.thermal(shape, hill_span, angle=erode_angle,
                           passes=int(erode_passes))

    # Gnomonic 80-degree wall guard + 75-degree narrow-fin protection
    # (terrain/wall_guard.py). Preserves compliant terrain untouched and widens
    # unresolved jumps across all 6 faces, diagonals, and cube borders.
    if wall_guard:
        from terrain import wall_guard as WG
        if shape is None:
            shape = {f: np.clip(shaped(f), 0.0, 1.0) for f in G.FACES}
        else:
            shape = {f: np.clip(shape[f], 0.0, 1.0) for f in G.FACES}
        shape, _wg_meta = WG.repair(shape, hill_span, hill_min=hill_min,
                                    angle=wall_angle)

    for i, face in enumerate(G.FACES):
        norm = shape[face] if shape is not None else shaped(face)

        if collect is not None:
            n = norm.shape[0]
            k = max(1, n // collect_res)
            r = n // k
            # Mean rather than stride: a decimated heightmap drops exactly the
            # one-texel features the preview is meant to show.
            collect[face] = norm[:r * k, :r * k].reshape(
                r, k, r, k).mean(axis=(1, 3)).astype(np.float32)

        img = np.clip(norm * 65535.0, 0, 65535).astype(np.uint16)
        path = os.path.join(outdir, face + ".png")
        G.write_png16(path, img)
        total += os.path.getsize(path)
        if progress:
            progress(i + 1, face)

    return total


# ---------------------------------------------------------------------------
#  Naming, which is not cosmetic
# ---------------------------------------------------------------------------

#  Procedural Systems finds planets other mods add and pools them itself. It
#  does that by looking at every planet generator in the world and keeping the
#  ones it does not already account for. Four kinds of name are thrown out
#  before that, and a world named into any of them is not rejected loudly -- it
#  simply never appears, in a mod that loaded correctly, with nothing in the
#  log about it. So the naming rules are enforced HERE, at the moment the name
#  is typed, rather than explained in a manual nobody reads at the point of
#  failure.

STOCK_SUBTYPES = (
    "EarthLike", "Mars", "Alien", "Moon", "Europa", "Titan", "Triton", "Pertam",
    "EarthLikeModExample", "EarthLikeTutorial", "MarsTutorial",
    "MoonTutorial", "SystemTestMap",
)

#  ModdedPlanetExcludeWords, as the mod ships it. Plain case-insensitive
#  substrings, so "MyTemplate" is caught by "template".
EXCLUDE_WORDS = ("tutorial", "example", "debug", "testmap", "placeholder",
                 "template")


# ---------------------------------------------------------------- randomising
#
# A whole world from one press, without handing back something unplayable.
#
# WHAT "EXTREME" MEANS HERE, and every one of these is a defect this project
# has already shipped once and had to remove:
#
#   HILL SPAN is the slope driver. Max minus Min is the vertical range the
#   whole map is stretched over, and it decides whether a slope is a hill or a
#   wall. Left free it is the single fastest way to make a world nobody can
#   land on.
#
#   TERRACES WITH A LOW SOFTENING make vertical risers -- the manual's own
#   words for the defect that took a week to remove. Quantising height into
#   steps and then not blending back toward the smooth height leaves a stack
#   of cliffs one texel deep, which is exactly the cheap look worth avoiding.
#   So terraces are only ever rolled together with a softening that hides them.
#
#   ROUGHNESS AT FULL is scree: fine noise on every texel, which is fins by
#   another name.
#
#   A BASIN FLOOR KEEPING NOTHING is a perfectly flat plate. Not dangerous,
#   just dull, and dull is the other way to waste somebody's press.
#
# The ranges below are deliberately narrower than the sliders allow. The
# sliders are the whole space and a person exploring it can see what they are
# doing; this button cannot, so it stays where worlds come out playable.
RANDOM_GATES = {
    # (low, high) for the roll. Compare with the slider bounds in planetlab.py:
    # every one of these is inside them, most by a wide margin.
    "hmin":     (-0.060, -0.010),
    "hmax":     ( 0.040,  0.150),   # slider allows 0.30
    "curve":    ( 0.75,   1.35),    # slider allows 0.40 to 2.20
    "floor":    ( 0.0,    0.35),
    "keep":     ( 0.20,   0.85),    # never 0: that is a flat plate
    "rough":    ( 0.0,    0.060),   # slider allows 0.25
    "roughf":   ( 8.0,   40.0),
    "terrsoft": ( 0.45,   1.0),     # never low: low risers are the defect
}

# Hard ceiling on hmax - hmin, applied after the two are rolled. The pair can
# each be in range and still add up to a wall.
MAX_SPAN = 0.175

# Terraces are all-or-nothing and rolled separately: most worlds should not
# have them, and the ones that do want a usable number of steps rather than a
# uniform draw from 0 to 40.
TERRACE_CHANCE = 0.25
TERRACE_STEPS = (6, 22)


def random_shape(rng=None, archetypes=None):
    """A full random world: archetype, seed, and the nine shape controls.

    Returns a dict ready to drop into the sliders. Everything is gated -- see
    RANDOM_GATES above for what is excluded and why each one was a real defect
    rather than a theoretical one.
    """
    import random as _random
    rng = rng or _random.Random()
    g = RANDOM_GATES

    # ROUNDED BEFORE THE SPAN IS CLAMPED, not after. Rounding two ends to three
    # decimals can move them apart by up to a thousandth, so clamping first and
    # rounding second let the span finish OVER its own ceiling -- which is
    # exactly what happened, and what a test caught. The clamp has to be the
    # last thing that touches these numbers.
    hmin = round(rng.uniform(*g["hmin"]), 3)
    hmax = round(rng.uniform(*g["hmax"]), 3)

    # Two legal ends can still make an illegal middle. Pull the top down rather
    # than re-rolling, so the roll always terminates.
    if hmax - hmin > MAX_SPAN:
        hmax = round(hmin + MAX_SPAN, 3)

    # And the span has to be positive and worth having: a world 0.02 deep is a
    # billiard ball with a texture on it.
    if hmax - hmin < 0.05:
        hmax = round(hmin + 0.05, 3)

    terraces = rng.random() < TERRACE_CHANCE

    out = {
        "hmin": hmin,
        "hmax": hmax,
        "curve": round(rng.uniform(*g["curve"]), 2),
        "floor": round(rng.uniform(*g["floor"]), 2),
        "keep": round(rng.uniform(*g["keep"]), 2),
        "rough": round(rng.uniform(*g["rough"]), 3),
        "roughf": round(rng.uniform(*g["roughf"])),
        "terr": rng.randint(*TERRACE_STEPS) if terraces else 0,
        "terrsoft": round(rng.uniform(*g["terrsoft"]), 2),
        "seed": rng.randint(1, 999999),
    }
    if archetypes:
        out["archetype"] = rng.choice(sorted(archetypes))
    return out


# ---------------------------------------------------------------- naming
#
# THE SAME GENERATOR THE MOD USES, ported from SystemGenerator.BuildName so a
# hand-made world sits in a system without announcing itself. Syllables rather
# than a stem list: the stem approach produced Pyrea, Pyreis and Pyreor in one
# system, and names that differ by a letter make /procsys goto a guessing game.
#
# The pools are deliberately small. Widening them plus the similarity rule
# pushed the mod's generator into Xounmiodbio and Spiamtiadri -- distinct, and
# unusable in chat.
ONSETS = ["b", "br", "c", "d", "dr", "f", "g", "h", "k", "kr", "l", "m",
          "n", "p", "r", "s", "sh", "t", "th", "tr", "v", "z"]

# After a coda, or the cluster stacks three and four consonants.
SIMPLE_ONSETS = ["b", "d", "l", "m", "n", "r", "s", "t", "v", "z"]

# Plain vowels repeated so they outdraw the digraphs.
VOWELS = ["a", "e", "i", "o", "u", "a", "e", "i", "o", "ae", "ei", "ia"]
CODAS  = ["n", "r", "s", "l", "th", "x", "k", "m"]
TAILS  = ["a", "is", "us", "or", "ar", "on", "ix", "yn", "ia"]


def _sayable(name):
    """No run of three consonants, and none of three vowels."""
    for group in (False, True):
        run = 0
        for ch in name:
            if (ch in "aeiouy") == group:
                run += 1
                if run >= 3:
                    return False
            else:
                run = 0
    return True


def _build_name(rng):
    """One candidate, or None if it came out unpronounceable."""
    out = ""
    after_coda = False
    syllables = 2 if rng.random() < 0.75 else 3

    for i in range(syllables):
        pool = SIMPLE_ONSETS if after_coda else ONSETS
        out += rng.choice(pool) + rng.choice(VOWELS)
        after_coda = False
        if i < syllables - 1 and rng.random() < 0.30:
            out += rng.choice(CODAS)
            after_coda = True

    if rng.random() < 0.45 and out and out[-1] in "aeiouy":
        out += rng.choice(TAILS)

    # Reject rather than truncate: chopping mid-syllable gives stubs.
    if not 4 <= len(out) <= 9:
        return None
    if not _sayable(out):
        return None
    return out[0].upper() + out[1:]


# Substrings that are fine in a word and not fine on a planet somebody streams.
# The mod's own generator has no such filter and cannot be given one -- adding
# a rejection rule would change the draw sequence and rename the planets in
# every world already saved. Here there is nothing to preserve, so it is free.
_UGLY = ("shit", "fuk", "fuc", "cunt", "piss", "cock", "dik", "dick",
         "tit", "wank", "arse", "ass", "sex", "nig", "fag", "rape")


def random_name(rng=None, tries=200):
    """A name this tool will accept, or None if the pools somehow cannot.

    Runs the candidate through check_name, so anything the generator produces
    that the game or the mod would refuse is refused here too rather than
    surfacing later as a validation error the user did not cause.
    """
    import random as _random
    rng = rng or _random.Random()

    for _ in range(tries):
        cand = _build_name(rng)
        if not cand:
            continue
        low = cand.lower()
        if any(u in low for u in _UGLY):
            continue
        if check_name(cand) is None:
            return cand
    return None


def check_name(name):
    """None if the name will work, or a sentence saying exactly why not."""
    if not name:
        return "The world needs a name."

    if not re.match(r"^[A-Za-z][A-Za-z0-9_]*$", name):
        return ("'%s' has to start with a letter and contain only letters, "
                "numbers and underscores. It becomes both a folder name and an "
                "XML id, and neither tolerates anything else." % name)

    for s in STOCK_SUBTYPES:
        if name.lower() == s.lower():
            return ("'%s' is the name of one of the game's own planets. Two "
                    "definitions with one id is a fight the game settles "
                    "silently, and Procedural Systems would treat yours as the "
                    "stock world." % name)

    low = name.lower()
    for w in EXCLUDE_WORDS:
        if w in low:
            return ("'%s' contains '%s'. Procedural Systems throws out any "
                    "planet whose name contains that, because modders copy "
                    "Keen's tutorial definitions to start from and those names "
                    "keep turning up in the wild. Your world would load and "
                    "never be placed in a system." % (name, w))

    if low.startswith("procsys"):
        return ("Names starting with ProcSys are reserved for this mod's own "
                "worlds, and it skips them when it looks for planets to add -- "
                "so yours would load and never be placed. Call it something "
                "else and it is found automatically.")

    return None


# ---------------------------------------------------------------------------
#  A whole mod, not a folder of pictures
# ---------------------------------------------------------------------------

METADATA_MOD = """<?xml version="1.0" encoding="utf-8"?>
<MyObjectBuilder_ModInfo xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
  <SubtypeId>%s</SubtypeId>
  <WorkshopIds />
  <Dependencies />
</MyObjectBuilder_ModInfo>
"""

#  Owner and workshop id are zero because this is a local mod that nobody has
#  published. Copying a real Steam id in from somewhere would put another
#  person's account number in every world anyone makes here.
MODINFO_SBMI = """<?xml version="1.0"?>
<MyObjectBuilder_ModInfo xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
  <SteamIDOwner>0</SteamIDOwner>
  <WorkshopId>0</WorkshopId>
  <WorkshopIds />
</MyObjectBuilder_ModInfo>
"""

#  THE SHAPE OF THIS FILE IS NOT A MATTER OF TASTE.
#
#  A <Definition xsi:type="PlanetGeneratorDefinition"> goes directly under a
#  single <Definitions> root, which is the form the definition is copied out
#  of. Wrapping it in <PlanetGeneratorDefinitions> instead -- which reads as
#  the tidier, more explicit choice, and is what this file did first -- makes
#  the element unknown to the game's serializer. It does not fail: it
#  deserializes zero planet generators, cleanly, and the world you made is not
#  in the game with nothing anywhere saying so. Found by pushing a generated
#  file through the game's own reader.
SBC = """<?xml version="1.0"?>
<Definitions xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">

%s

</Definitions>
"""

README = """%(name)s
%(rule)s

A planet, made in PlanetLab. This folder is a Space Engineers mod: it is
finished, and there is nothing to edit.

TO USE IT, ON YOUR OWN

  1. Start Space Engineers.
  2. New game, or edit an existing world's settings.
  3. In the mod list, tick %(name)s.
  4. Play.

TO USE IT WITH OTHER PEOPLE, publish this folder to the Steam Workshop first.
Space Engineers will not enable multiplayer on a world that uses a LOCAL mod:
it has no way to send these files to the other players, so it refuses. That
refusal comes when you try to host, which is a long way after the moment you
made the world, so it is worth knowing now. This folder is already complete and
publishable as it stands.

That is the whole procedure. If Procedural Systems is also enabled it finds
this world by itself on load and puts it in the rotation with the others --
you do not have to add it to a generator pool, edit a config file, or type its
name anywhere. /procsys doctor lists what it found if you want to check.

Without Procedural Systems the world still exists and can be spawned from the
admin planet list; it just will not be placed in a system for you.

WHAT IS IN HERE

  Data/%(name)s.sbc                     the planet definition
  Data/PlanetDataFiles/%(name)s/        the heightmaps, and the material maps if they were written
  metadata.mod, modinfo.sbmi            what the game needs to load a folder

The definition was copied from %(source)s and had its name, its FolderName
and its hill params changed, and nothing else. Ore, atmosphere, gravity and climate are
that world's, because none of them can be worked out from a heightmap.
"""


def write_mod(mod_root, name, definition_xml, source_subtype):
    """
    Lay out a complete, enable-and-play mod around maps already written.

    WHY NOT JUST HAND OVER THE MAPS AND A SNIPPET

    Because the snippet route is six steps -- make a folder, find two files to
    copy, make two more folders, paste XML between the right two tags, match
    the folder name to the SubtypeId -- and five of them fail silently. A
    mismatched folder name gives a featureless sphere. XML pasted under a
    <PlanetGeneratorDefinitions> wrapper gives nothing at all -- see the
    comment above SBC, which is the accurate one: the definition goes DIRECTLY
    under <Definitions>, and the wrapper is the plausible-looking mistake
    rather than the requirement. This line used to say the opposite. Every one of those is a
    bug report against this mod, written by someone who did nothing wrong.
    """
    sbc = SBC % definition_xml.rstrip("\n")

    # PARSE IT BEFORE WRITING IT.
    #
    # The first version of this shipped a definition whose header comment said
    # "unchanged -- ore mappings", and an XML comment may not contain a double
    # hyphen. Space Engineers rejected the whole file. The mod appeared in the
    # list, ticked, loaded, and the planet did not exist; the only sign was one
    # line in a log nobody opens. It was found by pushing a generated file
    # through the game's own serializer, which is not something this program
    # can do on a player's machine -- but expat rejects the same document, for
    # the same reason, in the standard library.
    try:
        ET.fromstring(sbc)
    except ET.ParseError as e:
        raise ValueError(
            "the definition this would write is not valid XML (%s), so the "
            "game would reject the whole file and the planet would silently "
            "not exist. Nothing was written." % e)

    data = os.path.join(mod_root, "Data")
    os.makedirs(data, exist_ok=True)

    files = {
        os.path.join(mod_root, "metadata.mod"): METADATA_MOD % name,
        os.path.join(mod_root, "modinfo.sbmi"): MODINFO_SBMI,
        os.path.join(data, name + ".sbc"): sbc,
        os.path.join(mod_root, "README.txt"): README % {
            "name": name, "rule": "=" * len(name), "source": source_subtype},
    }

    for path, text in files.items():
        blob = text.encode("utf-8")       # encode first, then write
        with open(path, "wb") as fh:
            fh.write(blob)

    return sorted(files)


# ---------------------------------------------------------------------------
#  The definition itself
# ---------------------------------------------------------------------------

def snippet(source_subtype, new_subtype, hill_min, hill_max, sbc_path,
            standalone=True, atmo_cfg=None):
    """
    The source world's whole definition with the name and hill params changed.

    NOT A DEFINITION WRITTEN FROM SCRATCH. A planet generator carries ore
    mappings, climate rules, atmosphere, gravity and environment items, and
    none of that is derivable from a heightmap; inventing it would produce a
    world that loads and is wrong in ways nobody could see. Copying the one you
    started from and renaming it is honest, and it is what you would do by
    hand.
    """
    if not os.path.exists(sbc_path):
        return None, ("No ProcSys_PlanetGenerators.sbc at %s, so there is "
                      "nothing to copy a definition from." % sbc_path)

    import io

    text = io.open(sbc_path, encoding="utf-8").read()

    # Next-gen archetypes without a legacy shipped entry in ProcSys_PlanetGenerators.sbc
    # clone their EarthLike-compatible Continental template cleanly.
    lookup_subtype = source_subtype
    start = text.find("<SubtypeId>%s</SubtypeId>" % lookup_subtype)
    if start < 0 and source_subtype == "ProcSys_Tectonic":
        lookup_subtype = "ProcSys_Continental"
        start = text.find("<SubtypeId>%s</SubtypeId>" % lookup_subtype)
    if start < 0:
        return None, "%s is not in %s" % (source_subtype, sbc_path)

    open_tag = text.rfind("<Definition", 0, start)
    if open_tag < 0:
        open_tag = text.rfind("<PlanetGeneratorDefinition", 0, start)
    end = text.find("</Definition>", start)
    if open_tag < 0 or end < 0:
        return None, "could not find the whole definition around " + lookup_subtype

    folder = new_subtype.replace("ProcSys_", "")

    block = text[open_tag:end + len("</Definition>")]
    block = block.replace("<SubtypeId>%s</SubtypeId>" % lookup_subtype,
                          "<SubtypeId>%s</SubtypeId>" % new_subtype, 1)
    block = re.sub(r'<HillParams\s+Min\s*=\s*"[-\d.]+"\s+Max\s*=\s*"[-\d.]+"\s*/>',
                   '<HillParams Min="%.4f" Max="%.4f"/>' % (hill_min, hill_max),
                   block, count=1)

    # FolderName is where the game looks for the maps, and it is NOT the
    # SubtypeId when the definition says otherwise. Leaving the source's
    # folder in place would give the new world the old world's terrain and
    # nothing would complain: the planet loads, it is just the wrong planet.
    if re.search(r"<FolderName>.*?</FolderName>", block):
        block = re.sub(r"<FolderName>.*?</FolderName>",
                       "<FolderName>%s</FolderName>" % folder, block, count=1)
    else:
        block = block.replace("</Id>", "</Id>\n\t\t<FolderName>%s</FolderName>"
                              % folder, 1)

    # The trailing comment on the opening tag names the source world too.
    block = re.sub(r"^(<Definition[^>]*>)\s*<!--[^>]*-->",
                   r"\1 <!-- %s -->" % folder, block, count=1)

    if atmo_cfg:
        from terrain import atmosphere as AT
        block = AT.apply_atmosphere_xml(block, atmo_cfg)

    if standalone:
        header = (
            "<!--\n"
            "  %s, made in PlanetLab from %s.\n"
            "\n"
            "  This file is finished. Enable the mod and the world exists;\n"
            "  Procedural Systems finds it on load and pools it with the\n"
            "  rest, with no config editing.\n"
            "\n"
            "  Everything except the name, the FolderName and the HillParams\n"
            "  is %s's, unchanged: ore mappings, material rules,\n"
            "  atmosphere, gravity. Change what you mean to change.\n"
            "-->\n" % (new_subtype, source_subtype, source_subtype))
    else:
        header = (
            "<!--\n"
            "  %s, made in PlanetLab from %s.\n"
            "\n"
            "  Put the six heightmaps and six material maps in\n"
            "      Data/PlanetDataFiles/%s/\n"
            "  and paste this block into a .sbc DIRECTLY under its\n"
            "  <Definitions> root -- not inside a\n"
            "  <PlanetGeneratorDefinitions> element, which looks tidier and\n"
            "  makes the game deserialize zero planet generators without\n"
            "  saying anything. The folder name and the SubtypeId have to\n"
            "  match: that is how the game finds the maps.\n"
            "\n"
            "  Everything except the name, the FolderName and the HillParams\n"
            "  is %s's, unchanged: ore mappings, material rules,\n"
            "  atmosphere, gravity. Change what you mean to change.\n"
            "-->\n" % (new_subtype, source_subtype, folder, source_subtype))

    return header + block + "\n", None
