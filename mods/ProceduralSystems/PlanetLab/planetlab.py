"""
PLANETLAB -- make Procedural Systems worlds on your own machine.

    python planetlab.py

WHAT IT IS

The mod's twenty terrain functions, with the knobs exposed. Pick a world, bend
it, press Generate, and it writes the six heightmaps and six material maps a
Space Engineers planet needs, measures the ground it just made against the
envelope Keen's own eight planets set, and hands you a definition you can
paste.

WHAT IT NEEDS

Python 3 and numpy. Nothing else: no Pillow, no scipy, no installer. The
preview is a PNG written in memory and handed to Tk, which has understood PNG
since 8.6.

    pip install numpy

WHY THE SLOPE METER IS NOT DECORATION

Two of the shipped worlds went out with ground nobody could land on. Every
check passed -- the maps were seamless, the definitions loaded, the ore was
right, the gallery looked wonderful -- because a picture of a sphere cannot
show a cliff and nothing in the project measured an angle. It took a
subscriber flying to one. The number in the corner of this window is that
lesson, and it is why it is on the same screen as the Generate button rather
than in a report somewhere.
"""
import math
import os
import sys
import threading
import time
import traceback

# NO __pycache__, EVER.
#
# PlanetLab ships inside the mod folder, and a mod folder is published
# wholesale: everything in it is downloaded by every subscriber on every
# update. Running this program once would otherwise leave 132 KB of bytecode
# compiled for one machine's interpreter version sitting in the tree, and the
# next publish would send it to nine hundred people. It cost a second of
# startup and it is worth it.
# Arithmetic on the values beside it rather than an observation; nothing
# recomputes it. [estimate]
sys.dont_write_bytecode = True

try:
    import tkinter as tk
    from tkinter import ttk, filedialog, messagebox
except ImportError:
    sys.stderr.write("PlanetLab needs tkinter, which ships with python.org's "
                     "Windows and macOS builds. On Linux: apt install python3-tk\n")
    raise

try:
    import numpy as np
except ImportError:
    sys.stderr.write("PlanetLab needs numpy:  pip install numpy\n")
    raise

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from terrain import gen_planet_maps as G
from terrain import gen_mat as M
from terrain import slope as S
from terrain import atmosphere as AT
import card_export as CE
import pipeline as PL
import matcolors
import logbook as LOG
import water as WATER
import ui_modern as UI


# 2026 Obsidian / Cyan Studio Palette (shared with ui_modern.py and PlanetSculpt).
BG, PANEL, FIELD, INK, DIM, ACCENT = (UI.BG, UI.SURFACE, UI.FIELD,
                                      UI.TEXT, UI.MUTED, UI.ACCENT)
STROKE, ACCENT_INK, DANGER = (UI.BORDER, UI.ACCENT_INK, UI.DANGER)
CANVAS = UI.CANVAS_BG
WARN = UI.WARN


# ---------------------------------------------------------------------------
#  Drawing a preview without an image library
# ---------------------------------------------------------------------------

# Faces are downsampled to this before the globe samples them. A 360 px
# disc cannot show more, and the load is what a spin waits on.
GLOBE_FACE_RES = 256

# THE LIVE PREVIEW'S SAMPLING, and the delay before it starts.
#
# Moving a control changes the world, so the picture has to change with it or
# the picture is a lie. The only question is how finely and how soon.
#
# 48 per face is what a full build costs about a fifth of a second at, measured
# across the six most expensive archetypes:
#
#     res 48    Canyon 428 ms   Cratered 322 ms   Continental 204 ms
#     res 64    Cratered 442 ms                   Continental 315 ms
#     res 96    Cratered 779 ms                   Continental 642 ms
# Timings from the development machine, 2026-08-31; nothing re-measures them.
# [estimate]
#
# That is far too slow to run on every pixel of a drag -- numpy is fast per
# call and this is six faces of it -- so it does NOT run per movement. It runs
# once the controls have been still for PREVIEW_IDLE_MS, and any movement in
# the meantime cancels the pending build and starts the clock again. Dragging
# therefore costs nothing at all, and the picture arrives a moment after you
# let go.
#
# The C# PlanetLab does the same thing with a refinement ladder instead,
# because it lands its coarse pass in 82 ms and can afford to start one on
# every movement. Python cannot, so it waits for a pause rather than pretending
# to keep up.
# Timings from the development machine, 2026-08-31; nothing re-measures them.
# [estimate]
PREVIEW_FACE_RES = 48
PREVIEW_IDLE_MS = 260

# THE BUILD LADDER, which is the render ladder one level down: not how finely
# the globe is DRAWN, but how finely the world it draws is BUILT.
#
# Measured on this machine, worst archetype of the six most expensive:
#
#     48 per face    about 0.2 to 0.4 s
#     96 per face    about 0.7 to 0.8 s
#    192 per face    about 2.5 s
#
# So the first rung arrives while you are still letting go of the slider and
# the last one is there if you pause to look. Any change abandons the rest of
# the ladder and starts again, so holding a drag never queues work up.
#
# The C# PlanetLab uses 48, 96, 192 as well. It can afford to start its ladder
# on every mouse movement because its coarse rung is 82 ms; python waits for a
# pause instead. Same shape, different budget.
# Timings from the development machine, 2026-08-31; nothing re-measures them.
# [estimate]
BUILD_LADDER = (48, 96, 192)

# Room under the picture for what the picture is. Two lines of the caption
# font plus the gap; the caption is positioned from the image's ACTUAL height
# rather than from a constant, so this only has to be big enough.
CAPTION_H = 48


def _norm(v):
    """Unit vectors, in place of writing the same three lines six times."""
    return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-9)


# How many threads draw the globe. numpy releases the interpreter lock inside
# its array operations, so bands of rows genuinely run at the same time rather
# than taking turns -- this is one of the few places in a python program where
# threads buy real speed rather than only responsiveness.
#
# Capped at 4. Past that the bands get short enough that the per-band setup
# costs more than the arithmetic saved, and a preview window has no business
# taking every core on a machine that is probably also running the game.
GLOBE_THREADS = max(1, min(4, (os.cpu_count() or 1)))


def in_parallel(fn, items):
    """Run fn(item) for every item, on daemon threads, and re-raise failures.

    NOT a ThreadPoolExecutor, and the reason is worth the twenty lines. A
    pool's threads are not daemons, and concurrent.futures registers an atexit
    hook that joins every worker of every pool ever created. Closing PlanetLab
    while the first globe of a 2048 world is loading therefore left the process
    running with no window for the full forty seconds of the decode -- measured
    at 44.8 s against a close at 3 s. Making only the outer worker a daemon did
    not help, because it was stuck inside a pool of its own.
    Timings from the development machine, 2026-08-31; nothing re-measures them.
    [estimate]

    Daemon threads are abandoned at exit instead of joined, so closing the
    window closes the program. Creating them per call costs about a fifth of a
    millisecond against renders of tens of milliseconds, which is not worth a
    thread pool's lifecycle to avoid. (The "decodes of tens of seconds" this
    used to cite are not real -- see _load_cube.)

    Exceptions are collected and re-raised on the caller's thread. A worker
    that throws into the void is how a threaded renderer comes to draw a black
    stripe and say nothing about it.
    """
    items = list(items)
    if len(items) == 1:
        fn(items[0])
        return
    errors = []

    def run(it):
        try:
            fn(it)
        except BaseException as exc:          # noqa: BLE001 - re-raised below
            errors.append(exc)

    threads = [threading.Thread(target=run, args=(it,), daemon=True)
               for it in items]
    for t in threads:
        t.start()
    for t in threads:
        t.join()
    if errors:
        raise errors[0]


def _run_bands(fn, rows):
    """Call fn(y0, y1) over contiguous row bands, in parallel where it pays.

    Serial below 96 rows, where the thread hand-off costs more than the rows
    it would carry.

    NOT, as this used to say, so that the comparison view runs serially:
    compare_png draws at 176 px, and 176 is comfortably over 96, so those
    globes take the threaded path -- the exact case the old comment claimed
    the threshold avoided. It would have had to be above 176 to do that.
    """
    n = GLOBE_THREADS
    if n < 2 or rows < 96:
        fn(0, rows)
        return
    step = (rows + n - 1) // n
    cuts = [(y, min(y + step, rows)) for y in range(0, rows, step)]
    in_parallel(lambda c: fn(c[0], c[1]), cuts)


def _sample_cube(cube, v):
    """Direction vectors to values. One line, because there is one copy.

    The implementation lives in terrain/gen_planet_maps.py next to face_dirs,
    the mapping it inverts, so the preview and the cube-aware filter in
    pipeline.py cannot come to disagree about where the edge of a face is. It
    used to live here, and a second hand-written copy of a mapping this fiddly
    is exactly how two halves of a program end up drawing different worlds.
    """
    return G.sample_cube(cube, v)


def compare_png(now, before, sea=None, spin=0.0, tilt=0.35, size=176):
    """This world and the one before it, side by side.

    BOTH ARE DRAWN AT THE SAME ANGLE, and that is the whole point. Two globes
    at different rotations compare their rotations as much as their terrain, so
    they turn together and only the world differs. Older on the left, newer on
    the right, which is the order the two were made in.

    Captions are not drawn here. They are Canvas text under each globe, where
    they can use a real font instead of pixels pushed into the image.
    """
    cube_a, slopes_a, span_a = now
    cube_b, slopes_b, span_b = before

    gap = 12
    out = np.zeros((size, size * 2 + gap, 3), np.float32)
    for i, (cube, slopes, span) in enumerate(((cube_b, slopes_b, span_b),
                                              (cube_a, slopes_a, span_a))):
        tile = globe_rgb(cube, slopes, span, size=size, sea=sea,
                         spin=spin, tilt=tilt)
        out[:, i * (size + gap):i * (size + gap) + size] = tile

    return _png_rgb(np.clip(out * 255.0, 0, 255).astype(np.uint8))


def _material_rgb(band, band_colours, t):
    """Band values to colour, by nearest declared band.

    NEAREST RATHER THAN EXACT.

    NOT because the preview averages the material map -- it does not, and the
    comment that said so was wrong: _load_mat_cube takes every k-th texel
    precisely so no value between two declared bands can be invented, and
    sample_cube is nearest-neighbour too. The real reason is that a material
    map can carry a band this table does not list at all, from a world painted
    by a gen_mat table that has moved on, and a hard lookup would then colour
    nothing. The stray > 24 fallback below is the guard against matching
    something far away and calling it a match.

    Historic note kept because the old reason was plausible. The material map is written at full resolution
    and then averaged down for the preview, so a texel on a boundary lands
    between two declared values and would match neither. Snapping to the
    closest declared band keeps the boundary sharp instead of punching holes
    through it.

    Any band with no colour falls back to the elevation ramp at that texel, so
    a partial table degrades in patches rather than failing whole.
    """
    values = sorted(band_colours)
    lut = np.array([band_colours[v] for v in values], np.float32) / 255.0
    vals = np.array(values, np.float32)

    idx = np.abs(band[..., None] - vals[None, None, :]).argmin(axis=-1)
    rgb = lut[idx]

    # A texel far from every declared band is not this planet's material map --
    # an empty channel, or somebody else's file. Show height there instead of
    # asserting a colour.
    nearest = np.abs(band - vals[idx])
    stray = nearest > 24.0
    if stray.any():
        rgb[stray] = _elevation_ramp(t)[stray]
    return rgb


def _grey_ramp(t):
    """The old neutral relief. Kept for anyone who wants shape without colour."""
    rgb = np.empty(t.shape + (3,), np.float32)
    rgb[..., 0] = 0.40 + 0.52 * t
    rgb[..., 1] = 0.44 + 0.48 * t
    rgb[..., 2] = 0.50 + 0.40 * t
    return rgb


# Elevation ramp, low to high. THIS IS ELEVATION AND NOT MATERIAL, and the
# distinction matters enough to say twice: it will paint green on a world whose
# material table is nothing but rock and ice, because it is reading height and
# has never seen the material map. It is here because a grey ball reads as a
# moon whatever it is, and shape is easier to judge in colour than in grey.
# Where the real material table exists, it replaces this.
_RAMP = [
    (0.00, (0.22, 0.31, 0.42)),   # low basin
    (0.22, (0.36, 0.46, 0.32)),   # lowland
    (0.45, (0.57, 0.56, 0.37)),   # midland
    (0.68, (0.62, 0.53, 0.42)),   # upland rock
    (0.86, (0.70, 0.69, 0.67)),   # bare stone
    (1.00, (0.96, 0.97, 0.99)),   # peaks
]


def _elevation_ramp(t):
    rgb = np.zeros(t.shape + (3,), np.float32)
    for i in range(len(_RAMP) - 1):
        a, ca = _RAMP[i]
        b, cb = _RAMP[i + 1]
        m = (t >= a) & (t <= b)
        if not m.any():
            continue
        f = ((t[m] - a) / max(b - a, 1e-9))[:, None]
        rgb[m] = np.array(ca, np.float32) * (1.0 - f) + np.array(cb, np.float32) * f
    return rgb


# ---------------------------------------------------------------------------
#  THE LIGHT RIG
#
# Blender's solid viewport is driven by five text files of about 1.2 KB each,
# and each one is nothing but an ambient colour plus up to four lights, where a
# light is a direction, a diffuse colour, a specular colour and a wrap term.
# Four dot products against a normal, no raytracing and no shadows. That is the
# budget a 1990 space sim had and it is the right budget for this window.
# Blender's own files, on the machine this was written on, not in this tree.
# [estimate]
#
# THE NUMBERS BELOW ARE NOT BLENDER'S. Blender is GPL and this program is not,
# so what is taken is the shape of the model, which is a design and not an
# expression. The values are ours and were chosen for a planet rather than for
# a clay bust on a turntable.
#
# WRAP is standard wrap diffuse, max(0, (N.L + w) / (1 + w)), which predates
# both programs. At w = 0 it is Lambert and the day/night line is hard. As w
# rises the light bends round the limb and the line softens. The key light
# wants a small w so the terminator stays a terminator; the fills want a large
# one so they lift the night side without inventing a second sun.
#
# THE RIG IS BUDGETED. The first version of this was WORSE than the screen
# gradient it replaced: four lights each contributing their full colour sum to
# well over 1 on the lit side, so the tone curve then had to crush the whole
# image to fit, and a tone curve cannot crush a highlight without draining the
# colour out of the ocean with it. These four sum to about 1 where they all
# agree. If you brighten one, darken another.
#
# AND IT IS A TOOL BEFORE IT IS A PICTURE. A real planet's night side is black,
# and the first budgeted version of this rig drew one -- which cost a third of
# the globe for anybody spinning it to look at terrain. The fills and the
# ambient are deliberately brighter than a renderer would set them so the dark
# side stays readable: dim enough that the terminator is still obvious, light
# enough that you can see what is on the ground behind it.
_RIG = (
    # direction                 diffuse                  specular            wrap
    ((-0.62,  0.30,  0.72), (0.800, 0.762, 0.697), (0.90, 0.90, 0.85), 0.02),
    (( 0.80,  0.05,  0.60), (0.088, 0.112, 0.168), (0.0,  0.0,  0.0),  0.60),
    (( 0.05, -0.90,  0.30), (0.042, 0.036, 0.029), (0.0,  0.0,  0.0),  0.55),
    (( 0.45,  0.20, -0.86), (0.112, 0.142, 0.195), (0.0,  0.0,  0.0),  0.15),
)
_AMBIENT = (0.040, 0.045, 0.061)

# HOW MUCH TALLER THAN LIFE. Physically the relief on a 60 km world is a few
# hundred metres, which at 360 pixels is invisible: run the rig at true scale
# and every world is a smooth ball. So the preview exaggerates, as every globe
# ever drawn has. The point of naming it is that the old code hid a factor of
# 14 inside a magic multiply and nobody could be told what they were looking
# at. Turn this down to 1 and you get the truth, which is a marble.
# Arithmetic on the values beside it rather than an observation; nothing
# recomputes it. [estimate]
GLOBE_RELIEF = 26.0

# Where the tone curve starts bending. Below the knee the rig's values reach
# the screen unchanged, which is what keeps the sea blue; above it a highlight
# is pulled in rather than clipped flat.
_KNEE = 0.80


def _unit(v):
    return np.asarray(v, np.float32) / float(np.linalg.norm(v))


def _shade_rig(n, wet):
    """Diffuse and specular for unit normals `n`, viewed down -Z.

    Returns two (H, W, 3) arrays in LINEAR light, not screen values. The caller
    owes them a tone curve and a gamma encode.
    """
    view = np.zeros(n.shape, np.float32)
    view[..., 2] = 1.0

    diff = np.zeros(n.shape, np.float32) + np.asarray(_AMBIENT, np.float32)
    spec = np.zeros(n.shape, np.float32)

    for vec, col, sp, w in _RIG:
        l = _unit(vec)
        ndl = np.einsum("...i,...i->...", n, l)
        diff += np.clip((ndl + w) / (1.0 + w), 0.0, 1.0)[..., None] * \
            np.asarray(col, np.float32)

        if not any(sp):
            continue
        # Blinn-Phong: the half vector rather than the reflection vector, one
        # add and a normalise instead of a reflect.
        hv = l + view
        hv /= np.maximum(np.linalg.norm(hv, axis=-1, keepdims=True), 1e-9)
        ndh = np.clip(np.einsum("...i,...i->...", n, hv), 0.0, 1.0)
        # Water is smooth and gets a tight bright highlight, ground is rough
        # and gets a broad dim one. Gated on ndl as well as ndh or the
        # highlight bleeds through the night side, which is most of what was
        # wrong with the first version of this.
        e = np.where(wet, 900.0, 26.0)
        k = np.where(wet, 0.55, 0.06)
        spec += (k * ndh ** e * np.clip(ndl * 3.0, 0.0, 1.0))[..., None] * \
            np.asarray(sp, np.float32)

    return diff, spec


def _screen_dirs(nx, ny, spin, tilt):
    """Screen coordinates in [-1, 1] to world directions, and the disc mask.

    THE CAMERA ITSELF, AND THE ONLY COPY OF IT. Three callers need this
    arithmetic: the render, the tone-range grid, and PlanetSculpt's picking. It
    is written once and takes arrays of any shape, so a single scalar pixel and
    a whole grid of them go through the same lines rather than through two
    versions of the same rotation that can drift apart.

    Splitting it out is the same move already made in the C# build, where the
    comment on Globe.Pick reads: factored out of Shade, which now calls it, for
    exactly the reason Cube.Locate was factored out of Cube.Sample. Shade
    answers "what colour is there"; a sculpting tool needs "which point IS
    that", and the second question must be answered by the first one's maths or
    the brush lands somewhere the eye did not click.
    """
    r2 = nx * nx + ny * ny
    disc = r2 <= 1.0
    nz = np.sqrt(np.clip(1.0 - r2, 0.0, 1.0))

    # Screen normal, tilted then spun. Tilt first so spinning does not walk the
    # pole around the screen.
    v = np.stack([nx, -ny, nz], axis=-1)
    ct, st = math.cos(tilt), math.sin(tilt)
    vy = v[..., 1] * ct - v[..., 2] * st
    vz = v[..., 1] * st + v[..., 2] * ct
    cs, ss = math.cos(spin), math.sin(spin)
    d = np.stack([v[..., 0] * cs + vz * ss, vy, -v[..., 0] * ss + vz * cs],
                 axis=-1)
    d /= np.maximum(np.linalg.norm(d, axis=-1, keepdims=True), 1e-9)
    return d, disc


def _screen_norm(px, py, size):
    """Pixel coordinates to the [-1, 1] screen square the globe is drawn in.

    THE 0.97 IS A MARGIN, not a fudge: the sphere is drawn at 97% of the half
    width so it does not touch the edge of its own image. Picking has to use
    the identical figure, and it does because this is where both get it -- the
    per-pixel agreement between pick_dir and the render is measured rather than
    argued. [checked: sculpt_smoke]
    """
    half = size / 2.0
    return (px - half) / (half * 0.97), (py - half) / (half * 0.97)


def _disc_dirs(size, step, spin, tilt):
    """
    World directions for the sampled pixels of the globe, and the disc mask.

    ONE COPY OF THE CAMERA. The tone-range grid and the render itself both need
    these, and two copies of a rotation is two things to get out of step.
    """
    step = max(1, int(step))
    n = (size + step - 1) // step
    # AN INTEGER PIXEL, NOT THE GEOMETRIC CENTRE OF THE BLOCK. Sampling at
    # x + (step-1)/2 lands on 3.5 for step 8, which is not a pixel the exact
    # pass ever computes -- so the two could never be compared, let alone be
    # equal. step//2 lands on a real pixel that step 1 also renders, which is
    # what makes "the same picture sampled sparsely" a checkable statement.
    ix = np.arange(n) * step + step // 2
    ix = np.minimum(ix, size - 1)
    yy, xx = np.meshgrid(ix, ix, indexing="ij")
    nx, ny = _screen_norm(xx, yy, size)
    d, disc = _screen_dirs(nx, ny, spin, tilt)
    return d, disc, n


def pick_dir(size, spin, tilt, px, py):
    """Which point on the globe is under this pixel? None if it is off the ball.

    WHAT PlanetSculpt IS BUILT ON. A click is a screen position; a brush needs
    a direction on the sphere, and nothing else -- no face index, no (u, v).
    That is not a convenience, it is the load-bearing decision of the whole
    tool: a brush that never learns which face it is on cannot open a seam at
    the edge of one.

    IT RETURNS None OFF THE DISC RATHER THAN THE NEAREST RIM POINT. Clamping
    would make every click outside the ball land on the horizon and quietly
    carve a ring around the world's edge -- the sort of thing you notice three
    strokes later and cannot undo. Refusing is the honest answer to "there is
    no ground there".

    Near the rim the answer is also nearly meaningless: the surface is edge-on,
    so a pixel spans a huge arc. That is a fact about a sphere seen flat, not
    something to correct here; the caller can spin the globe.
    """
    nx, ny = _screen_norm(float(px), float(py), size)
    if nx * nx + ny * ny > 1.0:
        return None
    d, disc = _screen_dirs(np.array(nx), np.array(ny), spin, tilt)
    if not bool(disc):
        return None
    return np.asarray(d, np.float64).reshape(3)


# How finely the tone range is sampled. Fixed, so it cannot depend on which
# rung of the ladder is being drawn.
TONE_GRID = 64


def _tone_range(cube, size, spin, tilt):
    """The visible height range, at a sampling that does not depend on the pass."""
    d, disc, _ = _disc_dirs(TONE_GRID, 1, spin, tilt)
    h = _sample_cube(cube, d)
    if not disc.any():
        return 0.0, 1.0
    return float(h[disc].min()), float(h[disc].max())


# THE REFINEMENT LADDER. Each entry is how many screen pixels one rendered
# sample covers, coarsest first.
#
# 8 is a thumbnail: at 360 across it is 45 by 45 samples, a sixty-fourth of the
# work, and it lands in a couple of milliseconds. That is what makes dragging
# the globe feel attached to the mouse. 1 is exact. Nothing past 1, because
# supersampling a preview buys less than another archetype would.
# Arithmetic on the values beside it rather than an observation; nothing
# recomputes it. [estimate]
#
# The same ladder the C# PlanetLab uses, and for the same reason: a picture
# that arrives instantly and sharpens beats a better picture that arrives late.
# Modo's preview renderer is where the idea comes from.
RENDER_LADDER = (8, 4, 2, 1)


_ORE_PALETTE = np.array([
    [1.00, 0.56, 0.14],
    [0.20, 0.88, 0.98],
    [0.98, 0.84, 0.22],
    [0.78, 0.46, 0.98],
    [0.28, 0.92, 0.52],
    [0.98, 0.38, 0.42],
], dtype=np.float32)

ORE_FAMILIES = (
    "Iron", "Nickel", "Silicon", "Cobalt", "Magnesium",
    "Silver", "Gold", "Platinum", "Uranium", "Ice",
)

ORE_MIX_PRESETS = {
    "Archetype Default": {k: 1.0 for k in ORE_FAMILIES},
    "Rich Industrial": {
        "Iron": 1.8, "Nickel": 1.6, "Silicon": 1.6, "Cobalt": 1.4,
        "Magnesium": 1.2, "Silver": 1.0, "Gold": 0.9, "Platinum": 0.7,
        "Uranium": 0.6, "Ice": 1.4,
    },
    "Scarce Survival": {
        "Iron": 0.7, "Nickel": 0.7, "Silicon": 0.8, "Cobalt": 0.5,
        "Magnesium": 0.6, "Silver": 0.4, "Gold": 0.3, "Platinum": 0.2,
        "Uranium": 0.2, "Ice": 0.8,
    },
    "Precious / Endgame": {
        "Iron": 0.8, "Nickel": 0.8, "Silicon": 0.8, "Cobalt": 1.3,
        "Magnesium": 1.0, "Silver": 1.8, "Gold": 2.0, "Platinum": 2.2,
        "Uranium": 2.2, "Ice": 1.0,
    },
    "Fuel & Ice Heavy": {
        "Iron": 1.0, "Nickel": 1.0, "Silicon": 1.0, "Cobalt": 1.0,
        "Magnesium": 1.4, "Silver": 1.0, "Gold": 0.8, "Platinum": 0.8,
        "Uranium": 1.8, "Ice": 2.5,
    },
}


def _overlay_albedo(overlay, overlay_data, d, t, slope_deg, sea, cube_res):
    """Compute inspection overlay sRGB albedo + mask for luminous highlights."""
    base = (0.16 + 0.26 * np.clip(t, 0.0, 1.0))[..., None]
    rgb = np.repeat(base, 3, axis=-1).astype(np.float32)
    glow_mask = None

    if overlay == "slope":
        s = slope_deg
        c_teal = np.array([0.11, 0.58, 0.46], np.float32)
        c_lime = np.array([0.52, 0.80, 0.24], np.float32)
        c_amber = np.array([0.94, 0.70, 0.18], np.float32)
        c_orange = np.array([0.95, 0.38, 0.18], np.float32)
        c_mag = np.array([0.96, 0.20, 0.62], np.float32)

        rgb[:] = c_teal
        w1 = np.clip((s - 15.0) / 18.0, 0.0, 1.0)[..., None]
        rgb = rgb * (1.0 - w1) + c_lime * w1
        m2 = s >= 33.0
        w2 = np.clip((s - 33.0) / 17.0, 0.0, 1.0)[..., None]
        rgb = np.where(m2[..., None], c_lime * (1.0 - w2) + c_amber * w2, rgb)
        m3 = s >= 50.0
        w3 = np.clip((s - 50.0) / 18.0, 0.0, 1.0)[..., None]
        rgb = np.where(m3[..., None], c_amber * (1.0 - w3) + c_orange * w3, rgb)
        m4 = s >= 75.0
        if np.any(m4):
            rgb[m4] = c_mag
            glow_mask = m4
        return rgb, glow_mask

    if overlay == "hydrology":
        if overlay_data:
            lakes_c = overlay_data.get("lakes")
            if lakes_c is not None:
                lk = _sample_cube(lakes_c, d)
                hit_lk = lk > 0.15
                if np.any(hit_lk):
                    col_lk = np.array([0.12, 0.82, 0.94], np.float32)
                    a = np.clip((lk - 0.15) / 0.45, 0.0, 1.0)[..., None]
                    rgb = np.where(hit_lk[..., None], rgb * (1.0 - a) + col_lk * a, rgb)
            riv_c = overlay_data.get("rivers")
            if riv_c is not None:
                rv = _sample_cube(riv_c, d)
                hit_rv = rv > 0.08
                if np.any(hit_rv):
                    col_rv = np.array([0.24, 0.74, 0.98], np.float32)
                    a = np.clip((rv - 0.08) / 0.35, 0.0, 1.0)[..., None]
                    rgb = np.where(hit_rv[..., None], rgb * (1.0 - a) + col_rv * a, rgb)
                    glow_mask = rv > 0.25
            ice_c = overlay_data.get("ice")
            if ice_c is not None:
                ic = _sample_cube(ice_c, d)
                hit_ic = ic > 0.10
                if np.any(hit_ic):
                    col_ic = np.array([0.92, 0.96, 1.00], np.float32)
                    a = np.clip((ic - 0.10) / 0.40, 0.0, 1.0)[..., None]
                    rgb = np.where(hit_ic[..., None], rgb * (1.0 - a) + col_ic * a, rgb)
        return rgb, glow_mask

    if overlay == "climate":
        cl = (overlay_data or {}).get("climate")
        if cl is not None:
            mc = _sample_cube(cl["mean_c"], d)
            wc = _sample_cube(cl["warm_c"], d)
            rm = _sample_cube(cl["rain_m"], d)
            rgb[:] = np.array([0.22, 0.56, 0.30], np.float32)     # temperate forest
            rgb[rm >= 1.25] = np.array([0.09, 0.44, 0.25], np.float32)  # rainforest
            rgb[rm < 0.65] = np.array([0.66, 0.70, 0.32], np.float32)   # savanna
            rgb[rm < 0.35] = np.array([0.84, 0.56, 0.30], np.float32)   # desert
            rgb[mc < 2.0] = np.array([0.36, 0.50, 0.54], np.float32)    # boreal/tundra
            rgb[wc < 3.5] = np.array([0.92, 0.95, 0.98], np.float32)    # polar/alpine ice
        return rgb, None

    if overlay == "ore":
        ore_c = (overlay_data or {}).get("ore")
        if ore_c is not None:
            ov = _sample_cube(ore_c, d)
            hit = ov > 0.5
            if np.any(hit):
                idx = np.clip(ov.astype(np.int32) // 4, 0, 1024) % len(_ORE_PALETTE)
                rgb[hit] = _ORE_PALETTE[idx[hit]]
                glow_mask = hit
        return rgb, glow_mask

    return rgb, None


def globe_rgb(cube, slopes, hill_span, size=360, sea=None, spin=0.0, tilt=0.35,
              ramp=True, mats=None, band_colours=None, step=1,
              overlay="surface", overlay_data=None):
    """The whole world as a sphere, from the six faces already on disk.

    WHY A GLOBE AND NOT SIX SQUARES. A face is a square picture of a curved
    thing, and the curvature is where the seams are. Looking at one face at a
    time is how a world ships with a continent that stops at the edge of
    +X and never resumes on +Z.

    THE RED IS STILL HONEST. It marks ground over 75 degrees, the same as the
    flat view, and it is sampled from slope computed PER FACE at the world's
    own vertical scale -- not from the gradient of this little screen image.
    Shading a sphere from its own picture would make the red depend on how far
    the globe happened to be zoomed, which is how a marker stops meaning
    anything.

    AND NEITHER IS THE SHADING ANY MORE. It used to be np.gradient of THIS
    PICTURE, which had three consequences and all of them were visible. The
    light was glued to the screen, so spinning the world turned the terrain
    under a light that never moved relative to it and nothing on the surface
    ever changed which side of it was lit. It was a screen-space derivative on
    a sphere, so one pixel near the limb covers an enormous arc of ground and
    relief was silently exaggerated toward the edge. And the limb was darkened
    evenly the whole way round, which is a vignette and not a terminator: a
    ball lit evenly from every side is a disc.

    Now the normal is built on the sphere, from two tangents and the height
    slope along each, and the lights live in world space. The terminator stays
    where the sun is and the world turns under it.
    """
    # A PASS AT STEP N IS THE FULL PICTURE SAMPLED SPARSELY, NOT A DIFFERENT
    # PICTURE. Every Nth pixel is computed, at the centre of the N by N block
    # it stands for, and the block is filled with it at the end. So a coarse
    # pass and the exact pass agree EXACTLY wherever they are both defined --
    # there is one shading path, not a fast one and a slow one that drift.
    # regress/planetlab_ladder.py checks that rather than trusting it.
    step = max(1, int(step))
    d, disc, n = _disc_dirs(size, step, spin, tilt)

    h = _sample_cube(cube, d)

    # THE TONE RANGE IS TAKEN AT A FIXED SAMPLING, NOT AT THIS PASS'S.
    #
    # t is height normalised across the visible disc, so it needs a min and a
    # max over the whole disc rather than per row. The obvious way is to take
    # them from `h` -- and that was wrong the moment the refinement ladder
    # arrived, because a coarse pass sees fewer texels, finds a narrower range,
    # and shades every pixel differently. Measured: step 8 disagreed with the
    # exact pass by up to 0.38 of full brightness. The globe would have visibly
    # shifted tone as it sharpened, which is a preview disagreeing with itself.
    #
    # Sampled on its own small grid instead, the range depends on the world and
    # the camera and nothing else, so every rung of the ladder shades
    # identically. 64 by 64 is about four thousand samples, which is noise next
    # to the cheapest pass.
    lo, hi = _tone_range(cube, size, spin, tilt)
    t = (h - lo) / max(hi - lo, 1e-6)

    out = np.empty(t.shape + (3,), np.float32)
    _run_bands(lambda y0, y1: _globe_band(
        out, y0, y1, cube, slopes, d, h, t, disc, hill_span, sea,
        ramp, mats, band_colours, overlay, overlay_data), n)

    if step > 1:
        # Fill each block with the sample that stands for it, then crop: the
        # last block can overhang when size is not a multiple of the step.
        out = np.repeat(np.repeat(out, step, axis=0), step, axis=1)
        out = out[:size, :size]
    return out


def _globe_band(out, y0, y1, cube, slopes, d, h, t, disc, hill_span, sea,
                ramp, mats, band_colours, overlay="surface", overlay_data=None):
    """Rows y0:y1 of the globe, written into `out`.

    Split out of globe_rgb so it can be run on several threads at once. Each
    band reads shared arrays and writes only its own slice of `out`, so there
    is nothing to lock -- and numpy drops the GIL inside the array operations,
    which is the only reason threads help a pure-python program here at all.
    """
    d = d[y0:y1]
    h = h[y0:y1]
    t = t[y0:y1]
    disc = disc[y0:y1]

    slope_deg = _sample_cube(slopes, d)

    glow_mask = None
    if overlay and overlay != "surface":
        res_c = next(iter(cube.values())).shape[0]
        rgb, glow_mask = _overlay_albedo(overlay, overlay_data, d, t, slope_deg, sea, res_c)
    elif mats is not None and band_colours:
        band = _sample_cube(mats, d)
        rgb = _material_rgb(band, band_colours, t)
    else:
        rgb = _elevation_ramp(t) if ramp else _grey_ramp(t)

    wet = np.zeros(h.shape, bool)
    if sea is not None and sea > 0.0 and overlay != "slope":
        # SEA IS MEASURED ON THE SAME NORMALISED HEIGHT the slider uses, so the
        # shoreline on the globe is the shoreline on the face and on the
        # numbers. Two depths rather than one flat blue: without the shelf the
        # ocean is a silhouette and you cannot tell a flooded basin from an
        # abyss, which is most of what the question "is this mostly ocean" is
        # actually asking.
        wet = (h < sea) & disc
        depth = np.clip((sea - h) / max(sea, 1e-6), 0.0, 1.0)
        deep = np.array([0.05, 0.13, 0.26], np.float32)
        shallow = np.array([0.20, 0.42, 0.55], np.float32)
        water = shallow[None, None, :] * (1.0 - depth[..., None]) + \
                deep[None, None, :] * depth[..., None]
        rgb[wet] = water[wet]

    # THE SURFACE NORMAL, ON THE SPHERE. d is already the normal of a smooth
    # ball; the terrain tilts it. Two tangents, the height slope along each,
    # and the tilted normal falls out. This is a normal map built on the fly,
    # and unlike a screen derivative it does not care how big the window is or
    # where on the disc a texel happens to sit.
    #
    # eps is two cube texels. Smaller and the nearest-neighbour sampling below
    # returns the same texel on both sides for most of the picture, so the
    # slope reads zero everywhere except at texel boundaries where it spikes --
    # a normal map made of static.
    res = next(iter(cube.values())).shape[0]
    eps = 2.0 / res

    up = np.where(np.abs(d[..., 1:2]) > 0.9,
                  np.array([1.0, 0.0, 0.0], np.float32),
                  np.array([0.0, 1.0, 0.0], np.float32))
    tx = np.cross(up, d)
    tx /= np.maximum(np.linalg.norm(tx, axis=-1, keepdims=True), 1e-9)
    ty = np.cross(d, tx)

    scale = float(hill_span) * GLOBE_RELIEF
    hx = (_sample_cube(cube, _norm(d + tx * eps)) -
          _sample_cube(cube, _norm(d - tx * eps))) / (2.0 * eps)
    hy = (_sample_cube(cube, _norm(d + ty * eps)) -
          _sample_cube(cube, _norm(d - ty * eps))) / (2.0 * eps)
    n = d - (tx * (hx * scale)[..., None] + ty * (hy * scale)[..., None])
    n /= np.maximum(np.linalg.norm(n, axis=-1, keepdims=True), 1e-9)
    n[wet] = d[wet]        # water is a mirror, not terrain

    diff, spec = _shade_rig(n, wet)

    # ALBEDO IS sRGB AND LIGHT IS NOT. The ramp colours were picked by eye on a
    # screen and the material colours come out of the game's Far3Color after an
    # sRGB encode, so both are already gamma encoded. Multiplying an encoded
    # colour by a linear light term and showing the product applies the curve
    # twice, which is why lit ground used to go chalky. Decode, light, encode.
    px = (rgb ** 2.2) * diff + spec

    # A knee rather than a full Reinhard. x/(1+x) touches every value including
    # the midtones, which drains the sea; this is linear below the knee and
    # compresses only above it, so only a blowing highlight gets pulled in.
    hot = px > _KNEE
    px[hot] = _KNEE + (1.0 - _KNEE) * (
        1.0 - np.exp(-(px[hot] - _KNEE) / (1.0 - _KNEE)))
    px = np.clip(px, 0.0, 1.0) ** (1.0 / 2.2)

    if glow_mask is not None:
        gm = glow_mask & disc
        if np.any(gm):
            px[gm] = np.maximum(px[gm], rgb[gm] * 0.72)

    # THE MARKER GOES ON LAST AND KEEPS A FLOOR. Ground over 75 degrees is the
    # number that decides whether a world is a place, so it has to survive the
    # lighting -- on the night side a shaded marker is black and marks nothing.
    # It still carries the shading, at 45 per cent, so the shape reads.
    if (not overlay) or overlay == "surface":
        steep = (slope_deg > 75.0) & disc
        if steep.any():
            lum = px[..., 0] * 0.30 + px[..., 1] * 0.59 + px[..., 2] * 0.11
            flag = np.array([0.95, 0.35, 0.30], np.float32)
            px[steep] = (flag[None, :] * (0.55 + 0.45 * lum[steep])[:, None])

    px[~disc] = np.array([0.06, 0.07, 0.10], np.float32)
    out[y0:y1] = np.clip(px, 0.0, 1.0)


def globe_png(*a, **k):
    """The globe as PNG bytes.

    Separate from globe_rgb so the comparison view can composite two globes
    as arrays, rather than encoding each one to PNG and decoding it again
    just to paste it next to the other.
    """
    return _png_rgb(np.clip(globe_rgb(*a, **k) * 255.0, 0, 255).astype(np.uint8))


def hillshade_png(height16, hill_span, size=360, sea=None):
    """
    Shaded relief of one face, at the world's OWN vertical scale.

    A fixed exaggeration makes every world look like the same cliff country,
    which is how a heightmap full of vertical walls got all the way to a
    subscriber. This shades at hill_span, so a gentle world looks gentle and a
    steep one looks like what you will land on.
    """
    h = height16.astype(np.float32) / 65535.0
    full = h.shape[0]

    # IT USED TO SHOW HALF THE FACE AND CALL IT THE FACE.
    #
    # The old line was `k = n // size` with size 360, and at the default
    # resolution of 512 that is integer division giving k = 1 -- so h[:360,
    # :360] was a CROP of the top-left corner. 70 per cent of each axis, 49 per
    # cent of the area, and the missing half was not marked, captioned or
    # hinted at. At 2048 it discarded the outer 12 per cent of each axis before
    # downsampling; at 8192, 3 per cent.
    #
    # Whole face or nothing. `k` is chosen so the WHOLE face divides by it,
    # which means the picture is sometimes a little larger or smaller than 360
    # -- and a picture of the whole thing at the wrong size beats a picture of
    # part of it at the right one.
    # The smallest whole-number step that divides the face exactly AND brings
    # it inside `size`. Every shipped resolution is a power of two, so this
    # always lands on 256 or under and the whole face is always in the picture.
    k = 1
    while full // k > size or full % k:
        k += 1
        if k > full:
            k = 1
            break
    if k > 1:
        r = full // k
        h = h[:r * k, :r * k].reshape(r, k, r, k).mean(axis=(1, 3))
    res = h.shape[0]

    gy, gx = np.gradient(h)
    # AND THE SLOPE FACTOR IS THE FULL RESOLUTION, NOT THE DOWNSAMPLED ONE.
    #
    # This is a real number on screen and it was wrong. np.gradient here is a
    # difference between neighbouring SAMPLES, and the angle those samples
    # subtend depends on how many samples cover the face -- but the samples now
    # sit `k` texels apart, so the rise per unit of arc is `full`, not `res`.
    # At 512 into 360 that was a factor of 1.42, which made every angle 42 per
    # cent too shallow: ground at a true 78 degrees was drawn as ordinary
    # terrain while the caption said red means over 75.
    #
    # Averaging still hides a one-texel fin -- nothing drawn at 360 pixels can
    # show one -- which is why the report measures the files at full
    # resolution and the picture is not asked to.
    # Arithmetic on the values beside it rather than an observation; nothing
    # recomputes it. [estimate]
    factor = hill_span * 2.0 * full / np.pi
    slope = np.arctan(np.hypot(gx, gy) * factor)
    aspect = np.arctan2(-gy, gx)

    az, alt = np.radians(315.0), np.radians(35.0)
    v = np.clip(np.sin(alt) * np.cos(slope) +
                np.cos(alt) * np.sin(slope) * np.cos(az - aspect), 0.0, 1.0) ** 0.85

    lo, hi = float(h.min()), float(h.max())
    t = (h - lo) / max(hi - lo, 1e-6)
    rgb = np.empty((res, res, 3), np.float32)
    rgb[..., 0] = 0.40 + 0.52 * t
    rgb[..., 1] = 0.44 + 0.48 * t
    rgb[..., 2] = 0.50 + 0.40 * t

    # Ground over 75 degrees, marked. It is the number that decides whether a
    # world is a place, so it belongs in the picture and not only in a table.
    steep = np.degrees(slope) > 75.0
    rgb[steep] = np.array([0.95, 0.35, 0.30], np.float32)

    if sea is not None and sea > 0.0:
        wet = h < sea
        rgb[wet] = np.array([0.16, 0.30, 0.46], np.float32)
        v = np.where(wet, np.clip(v * 0.6 + 0.45, 0, 1), v)

    rgb *= v[..., None]
    return _png_rgb(np.clip(rgb * 255.0, 0, 255).astype(np.uint8))


def _png_rgb(arr):
    """8-bit RGB PNG as bytes. None/Up filters only, like the heightmap writer."""
    import zlib
    import struct

    h, w, _ = arr.shape
    stride = w * 3
    flat = arr.tobytes()

    raw = bytearray()
    prev = np.zeros(stride, np.int16)
    for y in range(h):
        cur = np.frombuffer(flat, np.uint8, count=stride,
                            offset=y * stride).astype(np.int16)
        up = (cur - prev) & 0xFF
        none = cur & 0xFF
        if int(np.abs(up.astype(np.int8).astype(np.int32)).sum()) < \
           int(np.abs(none.astype(np.int8).astype(np.int32)).sum()):
            raw.append(2)
            raw += up.astype(np.uint8).tobytes()
        else:
            raw.append(0)
            raw += none.astype(np.uint8).tobytes()
        prev = cur

    def chunk(tag, data):
        c = struct.pack(">I", len(data)) + tag + data
        return c + struct.pack(">I", zlib.crc32(tag + data) & 0xffffffff)

    return (b"\x89PNG\r\n\x1a\n" +
            chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)) +
            chunk(b"IDAT", zlib.compress(bytes(raw), 6)) +
            chunk(b"IEND", b""))


# ---------------------------------------------------------------------------

def apply_style(root):
    """The whole look of both programs, in one place.

    IT IS A MODULE FUNCTION AND NOT A METHOD BECAUSE THERE ARE TWO WINDOWS NOW.
    PlanetSculpt is a separate program with the same theme, and the way that
    goes wrong is the ordinary way: someone tunes a colour here, the other
    window keeps the old one, and two tools that are meant to look like one
    tool slowly stop matching. ttk styles are per-interpreter anyway, so
    sharing the function costs nothing.
    """
    st = ttk.Style(root)
    try:
        st.theme_use("clam")
    except tk.TclError:
        pass

    st.configure(".", background=BG, foreground=INK, fieldbackground=FIELD)
    st.configure("TFrame", background=BG)
    st.configure("Panel.TFrame", background=PANEL)
    st.configure("TLabel", background=BG, foreground=INK)
    # 20 rather than 16, and a section heading style to go with it: the C# side
    # runs a 23pt title over an 11pt bold section head, and the old single
    # 16pt heading left the window with no middle voice at all.
    st.configure("Head.TLabel", font=("Segoe UI", 20, "bold"), foreground=INK)
    st.configure("Section.TLabel", font=("Segoe UI", 11, "bold"), foreground=INK)
    st.configure("Sub.TLabel", foreground=DIM)
    st.configure("Note.TLabel", foreground=DIM, font=("Segoe UI", 8))
    st.configure("Val.TLabel", foreground=ACCENT)
    st.configure("Panel.TLabel", background=PANEL, foreground=INK)
    # A TICKBOX HAS TWO COLOUR OPTIONS AND CLAM USES THE OTHER ONE.
    # `indicatorcolor` alone left the box drawing clam's default near-white
    # square on a black window -- the brightest thing on screen, for a
    # checkbox nobody was looking at. `indicatorbackground` is the one clam
    # fills with; both are set because which one bites has changed between
    # Tk releases and the cost of setting both is nothing.
    st.configure("TCheckbutton", background=BG, foreground=INK,
                 indicatorbackground=FIELD, indicatorcolor=FIELD,
                 indicatorforeground=ACCENT_INK, bordercolor=STROKE,
                 focuscolor=ACCENT, padding=2)
    st.map("TCheckbutton", background=[("active", BG)],
           indicatorbackground=[("selected", ACCENT), ("active", STROKE),
                                ("!selected", FIELD)],
           indicatorcolor=[("selected", ACCENT), ("!selected", FIELD)],
           bordercolor=[("active", ACCENT), ("selected", ACCENT)],
           foreground=[("disabled", "#5d6a7a")])
    # FLAT FIELDS WITH A BORDER, which is what the Studio controls draw: a
    # surface a shade above the card, outlined in Stroke, lifting on hover.
    st.configure("TButton", padding=7, background=FIELD, foreground=INK,
                 borderwidth=1, relief="flat", bordercolor=STROKE,
                 lightcolor=STROKE, darkcolor=STROKE, focuscolor=ACCENT)
    st.map("TButton", background=[("active", "#243244"),
                                  ("disabled", PANEL)],
           bordercolor=[("active", ACCENT)],
           foreground=[("disabled", "#5d6a7a")])
    st.configure("Go.TButton", padding=10, background=ACCENT,
                 foreground=ACCENT_INK, borderwidth=0,
                 font=("Segoe UI", 10, "bold"))
    st.map("Go.TButton", background=[("active", "#7ee3f2"),
                                     ("disabled", FIELD)],
           foreground=[("disabled", "#5d6a7a")])
    st.configure("TEntry", fieldbackground=FIELD, foreground=INK,
                 insertcolor=ACCENT, borderwidth=1, relief="flat",
                 bordercolor=STROKE, lightcolor=STROKE, darkcolor=STROKE)
    st.map("TEntry", bordercolor=[("focus", ACCENT)])

    # A readonly combobox keeps its own state map: setting fieldbackground
    # alone leaves it drawing the theme's light default, so the world you
    # picked is grey on grey. It is the first control anyone looks at.
    st.configure("TCombobox", fieldbackground=FIELD, background=FIELD,
                 foreground=INK, arrowcolor=DIM, borderwidth=1, relief="flat",
                 bordercolor=STROKE, lightcolor=STROKE, darkcolor=STROKE)
    st.map("TCombobox",
           fieldbackground=[("readonly", FIELD), ("disabled", PANEL)],
           background=[("readonly", FIELD)],
           bordercolor=[("focus", ACCENT), ("hover", ACCENT)],
           arrowcolor=[("hover", ACCENT)],
           foreground=[("readonly", INK), ("disabled", "#5d6a7a")],
           selectbackground=[("readonly", FIELD)],
           selectforeground=[("readonly", INK)])
    root.option_add("*TCombobox*Listbox.background", PANEL)
    root.option_add("*TCombobox*Listbox.foreground", INK)
    root.option_add("*TCombobox*Listbox.selectBackground", ACCENT)
    root.option_add("*TCombobox*Listbox.selectForeground", ACCENT_INK)

    # Named in full as well as short: clam resolves the bar from
    # Horizontal.TProgressbar, and the bare name left the trough drawing its
    # own sunken 3-D border -- an empty grey box under the Generate button.
    for bar in ("TProgressbar", "Horizontal.TProgressbar"):
        st.configure(bar, background=ACCENT, troughcolor=FIELD,
                     bordercolor=STROKE, lightcolor=ACCENT, darkcolor=ACCENT,
                     borderwidth=0, troughrelief="flat", thickness=6)
    # clam frames the PAGE as well as the tabs, in its own light grey, which
    # drew a pale box around the whole left column. The three colour options
    # are all of them: bordercolor is the line, light and dark are the two
    # halves of clam's bevel.
    st.configure("TNotebook", background=BG, borderwidth=0, tabmargins=0,
                 bordercolor=BG, lightcolor=BG, darkcolor=BG)
    # The selected tab is the CARD colour, so the tab and the page under it read
    # as one surface -- which is what the Studio tabs do and is the single
    # biggest reason that window looks modern rather than themed.
    st.configure("TNotebook.Tab", background=BG, foreground=DIM,
                 padding=(16, 8), borderwidth=0, bordercolor=BG,
                 lightcolor=BG, darkcolor=BG, focuscolor=BG,
                 font=("Segoe UI", 9))
    st.map("TNotebook.Tab",
           background=[("selected", PANEL)],
           foreground=[("selected", INK), ("active", INK)],
           # BOTH OF THESE UNDO SOMETHING CLAM DOES BEHIND THE CONFIGURE
           # ABOVE, AND EACH WAS VISIBLE IN A SCREENSHOT.
           #
           # padding: clam maps the selected tab to `6 4 6 2` -- so the tab
           # you picked ignored the 16x8 set above, came out smaller than its
           # neighbours and sat a couple of pixels lower. The Studio strip
           # does not move when you click it; neither does this one now.
           #
           # lightcolor: clam maps it to near-white on select, which drew a
           # bright outline around the chosen tab -- the tab that is supposed
           # to disappear INTO the page under it.
           padding=[("selected", (16, 8))],
           lightcolor=[("selected", PANEL)],
           darkcolor=[("selected", PANEL)],
           bordercolor=[("selected", PANEL)])

    # THE ACCENT RULE UNDER THE SELECTED TAB is the one piece of the Studio
    # strip ttk has no option for: clam will colour a tab but it will not draw
    # a two-pixel line along the bottom of it. An image element will, and an
    # image element is a PhotoImage and a layout -- so it costs two 8x2
    # pixmaps.
    #
    # They are parked on the function because ttk keeps images BY NAME and
    # holds no reference: let Python collect them and the element draws
    # nothing at all, which is the classic way this trick fails.
    try:
        if getattr(apply_style, "_tabline", None) is None:
            lit = tk.PhotoImage(master=root, width=8, height=2)
            lit.put(ACCENT, to=(0, 0, 8, 2))
            dark = tk.PhotoImage(master=root, width=8, height=2)
            dark.put(BG, to=(0, 0, 8, 2))
            apply_style._tabline = (lit, dark)
            st.element_create("Tab.underline", "image", dark,
                              ("selected", lit), border=0, sticky="we",
                              height=2)
        st.layout("TNotebook.Tab", [
            ("Notebook.tab", {"sticky": "nswe", "children": [
                ("Tab.underline", {"side": "bottom", "sticky": "we"}),
                ("Notebook.padding", {"side": "top", "sticky": "nswe",
                                      "children": [
                    ("Notebook.label", {"side": "top", "sticky": ""})]})]})])
    except tk.TclError:
        pass  # an underline is never worth a window that will not open
    # THE HANDLE IS `background`, NOT the widget's backdrop, which is why it
    # came out as clam's default light grey block with grip lines across it:
    # the one control in the window that still looked like 1998. Accent
    # handle, no grip, and the same lift on hover the buttons use.
    for axis in ("TScale", "Horizontal.TScale", "Vertical.TScale"):
        st.configure(axis, background=ACCENT, troughcolor=FIELD,
                     bordercolor=STROKE, lightcolor=ACCENT, darkcolor=ACCENT,
                     borderwidth=0, troughrelief="flat", gripcount=0,
                     sliderthickness=14, sliderlength=16)
        st.map(axis, background=[("active", "#7ee3f2"), ("disabled", STROKE)],
               lightcolor=[("active", "#7ee3f2"), ("disabled", STROKE)],
               darkcolor=[("active", "#7ee3f2"), ("disabled", STROKE)])
    # Same bevel, same fix: without the three colours a scrollbar keeps a
    # light outline round its thumb and both arrow boxes.
    for bar in ("Vertical.TScrollbar", "Horizontal.TScrollbar"):
        st.configure(bar, background=FIELD, troughcolor=BG, arrowcolor=DIM,
                     bordercolor=BG, lightcolor=FIELD, darkcolor=FIELD,
                     borderwidth=0, relief="flat", troughrelief="flat")
        st.map(bar, background=[("active", STROKE)],
               lightcolor=[("active", STROKE)], darkcolor=[("active", STROKE)],
               arrowcolor=[("active", ACCENT)])



class Scrollable(tk.Frame):
    """A modern dark-surface scrollable panel for inspector tabs."""

    def __init__(self, parent, width=308):
        tk.Frame.__init__(self, parent, bg=UI.SURFACE)
        self._cv = tk.Canvas(self, bg=UI.SURFACE, highlightthickness=0,
                             width=width, borderwidth=0)
        bar = ttk.Scrollbar(self, orient="vertical", command=self._cv.yview)
        self._cv.configure(yscrollcommand=bar.set)
        bar.pack(side="right", fill="y")
        self._cv.pack(side="left", fill="both", expand=True)

        self.body = tk.Frame(self._cv, bg=UI.SURFACE, padx=10, pady=8)
        self._win = self._cv.create_window((0, 0), window=self.body, anchor="nw")
        self.body.bind("<Configure>", lambda e: self._cv.configure(
            scrollregion=self._cv.bbox("all")))
        self._cv.bind("<Configure>", lambda e: self._cv.itemconfigure(
            self._win, width=e.width))

        self.bind("<Enter>", self._grab)
        self.bind("<Leave>", self._release)

    def _grab(self, _e):
        self._cv.bind_all("<MouseWheel>", self._wheel)
        self._cv.bind_all("<Button-4>", self._wheel)
        self._cv.bind_all("<Button-5>", self._wheel)

    def _release(self, _e):
        for seq in ("<MouseWheel>", "<Button-4>", "<Button-5>"):
            self._cv.unbind_all(seq)

    def _wheel(self, e):
        if getattr(e, "num", 0) == 4:
            step = -1
        elif getattr(e, "num", 0) == 5:
            step = 1
        else:
            step = -1 if e.delta > 0 else 1
        self._cv.yview_scroll(step, "units")


# Modern canvas-drawn studio slider (same .get/.set/.var API as legacy Slider).
Slider = UI.ModernSlider


class PlanetLab(tk.Tk):

    def __init__(self):
        tk.Tk.__init__(self)
        self.title("PlanetLab Studio")
        self.minsize(1180, 760)
        self.geometry("1260x820")
        self.configure(bg=UI.BG)

        self._worker = None
        self._preview = None
        self._faces = None            # last generated, for re-previewing
        self._span = 0.15

        self._world = tk.StringVar(value="Continental")
        self._name = tk.StringVar(value="")
        self._seed = tk.StringVar(value="20260827")
        self._res = tk.StringVar(value="512")
        self._outdir = tk.StringVar(value=_default_outdir())
        self._face = tk.StringVar(value="globe")
        self._overlay = tk.StringVar(value="surface")
        self._overlay_data = {}       # lazy cached climate/rivers/lakes/ice/ore for globe overlays
        self._overlay_sig = None
        self._probe_ts = 0.0
        self._ore_map_cache = {}
        self._ore_mix_syncing = False
        self._ore_mix_preset = tk.StringVar(value="Archetype Default")
        self._ore_family_vars = {fam: tk.DoubleVar(value=1.0) for fam in ORE_FAMILIES}
        self._spin = 0.0              # globe rotation, radians
        self._tilt = 0.35             # globe pitch, radians
        self._drag = None             # (x, y, spin, tilt) at press
        self._globe_pending = False   # a redraw is already queued
        self._prev = None             # the world before this one, kept to compare
        self._prev_label = ""         # its name and slope, for the caption
        self._compare = tk.BooleanVar(value=False)
        self._cube = None             # six faces, downsampled
        self._slopes = None           # their slopes, in degrees
        self._cube_for = None         # the folder those came from
        self._matcube = None          # material bands, for globe colour

        # WHAT THE PICTURE ON SCREEN IS OF. Not what the controls say, not what
        # was last generated -- what was actually drawn. Everything the caption
        # claims comes out of this dict, so a caption cannot describe a
        # different world from the pixels above it.
        #
        #   cfg        the settings the picture was built from
        #   res        samples per face it was built at
        #   materials  True if the colours are the game's, False for the ramp
        #   written    True if these are files on disk, False for a preview
        self._shown = None
        self._generated_cfg = None    # the settings of the last world WRITTEN
        self._preview_after = None    # the debounce timer id
        self._preview_seq = 0         # cancels a build that has been overtaken
        self._report_is_stale = False # the report describes other settings
        self._stale_banner = False    # ...and the banner saying so is up
        self._build_lock = threading.Lock()
        self._build_slot = None
        self._build_wake = threading.Event()
        threading.Thread(target=self._build_loop, daemon=True,
                         name="preview-build").start()

        # ONE WORKER, AND IT IS A DAEMON, which is the whole reason this is a
        # hand-rolled thread rather than a ThreadPoolExecutor. A pool's threads
        # are not daemons and the interpreter joins them at exit, so closing
        # the window during a render leaves the process alive with no window
        # until the render finishes. Measured at 8 seconds for an 8 second job;
        # the first globe on a 2048 world costs about forty.
        # Timings from the development machine, 2026-08-31; nothing re-measures
        # them. [estimate]
        #
        # A SLOT, NOT A QUEUE. Only the newest request matters -- a drag that
        # outruns the renderer wants the frame the cursor is on now, not the
        # six it passed on the way. Putting the job in a one-deep slot drops
        # the intermediate frames instead of working through them.
        self._render_seq = 0
        self._render_slot = None
        self._render_lock = threading.Lock()
        self._render_wake = threading.Event()
        threading.Thread(target=self._render_loop, daemon=True,
                         name="preview").start()

        self._mats = tk.BooleanVar(value=True)
        self._lakes = tk.BooleanVar(value=True)
        self._wall_guard = tk.BooleanVar(value=True)
        self._climate = tk.BooleanVar(value=True)
        self._etopo5 = tk.BooleanVar(value=False)
        self._snippet = tk.BooleanVar(value=True)
        # It adds a file to the folder, so the report's account of what was
        # written stops being true when it moves. Found by the smoke test
        # enumerating the controls from the program instead of from a list.
        self._snippet.trace_add("write", self._output_only_changed)
        self._install = tk.BooleanVar(value=_mods_dir() is not None)

        self._atmo_override = tk.BooleanVar(value=False)
        self._atmo_preset = tk.StringVar(value="Default (Archetype)")
        self._has_atmo = tk.BooleanVar(value=True)
        self._breathable = tk.BooleanVar(value=True)
        self._atmo_temp = tk.StringVar(value="Default")
        for _av in (self._atmo_override, self._has_atmo, self._breathable):
            _av.trace_add("write", self._output_only_changed)

        UI.apply_modern_ttk(self)
        self._build()
        UI.enable_dark_titlebar(self)
        self._describe()

        # THE LOG SAYS WHERE IT IS, OR SAYS IT IS NOT THERE. A program that
        # keeps a log nobody can find keeps it for nobody, and one that
        # silently failed to open one lets you believe there is a record when
        # there is not.
        if LOG.path():
            self._say("\nEverything this session does is recorded in\n  %s\n"
                      "Send that file with any bug: it carries the settings, "
                      "the measurements and the failure." % LOG.path(),
                      append=True)
        else:
            self._say("\nNOTE: the log could not be opened (%s), so this "
                      "session leaves no record behind. Everything else "
                      "works." % LOG.why(), append=True)
        LOG.info("window built, %d archetypes, tk %s"
                 % (len(G.ARCHETYPES), tk.TkVersion))

        # The globe starts as the settings the window opened on, rather than
        # empty with a "press Generate". It costs a fifth of a second.
        self.after(60, self._rebuild_preview)

    # -- chrome ------------------------------------------------------------

    def _build(self):
        self.columnconfigure(1, weight=1)
        self.rowconfigure(0, weight=1)

        # ---- Left Inspector Dock (elevated studio card) ------------------
        left_wrap = tk.Frame(self, bg=UI.BG, padx=14, pady=14)
        left_wrap.grid(row=0, column=0, sticky="nsw")
        left = tk.Frame(left_wrap, bg=UI.SURFACE, highlightbackground=UI.BORDER,
                        highlightthickness=1, padx=14, pady=14, width=376)
        left.pack(fill="both", expand=True)
        left.pack_propagate(False)

        # Brand header
        brand = tk.Frame(left, bg=UI.SURFACE)
        brand.pack(fill="x", pady=(0, 12))
        tk.Label(brand, text="PLANETLAB", bg=UI.SURFACE, fg=UI.TEXT,
                 font=(UI.FONT_UI, 15, "bold")).pack(side="left")
        tk.Label(brand, text="2026", bg=UI.ACCENT_DIM, fg=UI.ACCENT,
                 font=(UI.FONT_MONO, 8, "bold"), padx=6, pady=2).pack(side="left", padx=(8, 0), pady=(3, 0))
        tk.Label(left, text="Procedural Systems World Studio · David & Clara", bg=UI.SURFACE,
                 fg=UI.MUTED, font=(UI.FONT_UI, 8)).pack(anchor="w", pady=(0, 12))

        # Bottom action dock (packed before tabs so it never clips)
        dock = tk.Frame(left, bg=UI.SURFACE)
        dock.pack(side="bottom", fill="x", pady=(10, 0))
        tk.Frame(dock, bg=UI.BORDER, height=1).pack(fill="x", pady=(0, 10))

        self._status = tk.Label(dock, text="Ready", bg=UI.SURFACE, fg=UI.MUTED,
                                font=(UI.FONT_UI, 8), wraplength=340, justify="left")
        self._status.pack(side="bottom", anchor="w", pady=(6, 0))
        self._bar = UI.ModernProgress(dock, height=6, bg=UI.SURFACE)
        self._bar.pack(side="bottom", fill="x", pady=(8, 0))

        self._go = UI.PillButton(dock, text="Generate Planet", command=self._start,
                                 variant="primary", height=38, bg=UI.SURFACE)
        self._go.pack(side="bottom", fill="x", pady=(8, 0))

        UI.PillButton(dock, text="Surprise Me", command=self._surprise,
                      variant="secondary", height=32, bg=UI.SURFACE).pack(
            side="bottom", fill="x")

        self._nb = tabs = UI.SegmentedTabs(left, bg=UI.SURFACE)
        tabs.pack(side="top", fill="both", expand=True)
        tabs.add(self._tab_world(tabs), text="World")
        tabs.add(self._tab_shape(tabs), text="Shape")
        tabs.add(self._tab_surface(tabs), text="Surface")
        tabs.add(self._tab_atmosphere(tabs), text="Atmo")
        tabs.add(self._tab_output(tabs), text="Output")

        # ---- Right Hero Viewport & Telemetry -----------------------------
        right = tk.Frame(self, bg=UI.BG, padx=0, pady=14)
        right.grid(row=0, column=1, sticky="nsew", padx=(0, 14))
        right.rowconfigure(2, weight=0)
        right.rowconfigure(3, weight=1)
        right.columnconfigure(0, weight=1)

        # Floating top toolbar card
        top = tk.Frame(right, bg=UI.SURFACE, highlightbackground=UI.BORDER,
                       highlightthickness=1, padx=12, pady=8)
        top.grid(row=0, column=0, sticky="ew")
        tk.Label(top, text="VIEW", bg=UI.SURFACE, fg=UI.MUTED,
                 font=(UI.FONT_UI, 8, "bold")).pack(side="left")
        fb = ttk.Combobox(top, textvariable=self._face,
                          values=["globe"] + list(G.FACES),
                          state="readonly", width=9)
        fb.pack(side="left", padx=(8, 8))
        fb.bind("<<ComboboxSelected>>", lambda e: self._repreview())

        UI.PillButton(top, text="Spin", command=self._spin_globe,
                      variant="ghost", height=28, width=60, bg=UI.SURFACE).pack(side="left", padx=(0, 8))
        UI.ToggleSwitch(top, "Compare", self._compare,
                        note="Show the previous generated world beside the current one at the same camera angle.",
                        command=self._repreview, bg=UI.SURFACE).pack(side="left")
        self._hint_lbl = tk.Label(top, text="Drag to orbit  ·  Red > 75° slope",
                                  bg=UI.SURFACE, fg=UI.MUTED, font=(UI.FONT_UI, 8))
        self._hint_lbl.pack(side="right")

        # Hero 3D Globe Stage + Inspection Overlay Pills
        stage = tk.Frame(right, bg=UI.CANVAS_BG, highlightbackground=UI.BORDER,
                         highlightthickness=1, pady=6)
        stage.grid(row=1, column=0, sticky="ew", pady=(10, 0))

        ov_bar = tk.Frame(stage, bg=UI.CANVAS_BG)
        ov_bar.pack(fill="x", padx=12, pady=(2, 4))
        tk.Label(ov_bar, text="INSPECT", bg=UI.CANVAS_BG, fg=UI.MUTED,
                 font=(UI.FONT_UI, 7, "bold")).pack(side="left", padx=(0, 8))
        self._ov_pills = {}
        for key, lbl in (("surface", "Surface"), ("slope", "Slope"),
                         ("hydrology", "Hydro"), ("climate", "Climate"), ("ore", "Ore")):
            pill = tk.Label(ov_bar, text=lbl, bg=UI.BG, fg=UI.MUTED,
                            font=(UI.FONT_UI, 8, "bold"), padx=9, pady=2, cursor="hand2")
            pill.pack(side="left", padx=2)
            pill.bind("<Button-1>", lambda _e, k=key: self._set_overlay(k))
            self._ov_pills[key] = pill
        self._sync_overlay_pills()

        self._canvas = tk.Canvas(stage, width=440, height=404 + CAPTION_H,
                                 bg=UI.CANVAS_BG, highlightthickness=0, bd=0)
        self._canvas.pack(anchor="center")

        self._canvas.bind("<Button-1>", self._globe_press)
        self._canvas.bind("<B1-Motion>", self._globe_drag)
        self._canvas.bind("<ButtonRelease-1>", self._globe_release)
        self._canvas.bind("<Motion>", self._globe_hover)
        self._canvas.bind("<Leave>", self._globe_leave)

        self._probe_lbl = tk.Label(
            stage,
            text="Hover globe to inspect lat/lon, elevation, slope, climate & ore",
            bg=UI.CANVAS_BG, fg=UI.MUTED, font=(UI.FONT_MONO, 8),
            anchor="w", padx=12, pady=3)
        self._probe_lbl.pack(fill="x")

        # Live KPI Telemetry Strip
        kpi = tk.Frame(right, bg=UI.BG)
        kpi.grid(row=2, column=0, sticky="ew", pady=(10, 0))
        for col in range(4):
            kpi.columnconfigure(col, weight=1, uniform="kpi")
        self._kpi_walls = UI.MetricCard(kpi, "Wall Guard", "ON (80°)", UI.SUCCESS)
        self._kpi_walls.grid(row=0, column=0, sticky="ew", padx=(0, 6))
        self._kpi_p99 = UI.MetricCard(kpi, "Slope p99", "—", UI.TEXT)
        self._kpi_p99.grid(row=0, column=1, sticky="ew", padx=(0, 6))
        self._kpi_over75 = UI.MetricCard(kpi, "Over 75°", "—", UI.TEXT)
        self._kpi_over75.grid(row=0, column=2, sticky="ew", padx=(0, 6))
        self._kpi_biome = UI.MetricCard(kpi, "Biomes", "3-Cell Climate", UI.ACCENT)
        self._kpi_biome.grid(row=0, column=3, sticky="ew")

        # Console / Build Log Card
        rep = tk.Frame(right, bg=UI.SURFACE, highlightbackground=UI.BORDER,
                       highlightthickness=1)
        rep.grid(row=3, column=0, sticky="nsew", pady=(10, 0))
        rep.rowconfigure(1, weight=1)
        rep.columnconfigure(0, weight=1)

        rep_head = tk.Frame(rep, bg=UI.CARD, padx=10, pady=5)
        rep_head.grid(row=0, column=0, columnspan=2, sticky="ew")
        tk.Label(rep_head, text="BUILD LOG & TELEMETRY", bg=UI.CARD, fg=UI.MUTED,
                 font=(UI.FONT_UI, 8, "bold")).pack(side="left")

        self._report = tk.Text(rep, height=8, wrap="word", bg=UI.SURFACE,
                               fg=UI.TEXT, relief="flat", padx=12, pady=8,
                               highlightthickness=0, insertbackground=UI.ACCENT,
                               selectbackground=UI.BORDER_HI, selectforeground=UI.TEXT,
                               font=(UI.FONT_MONO, 9))
        self._report.grid(row=1, column=0, sticky="nsew")
        rbar = ttk.Scrollbar(rep, orient="vertical", command=self._report.yview)
        rbar.grid(row=1, column=1, sticky="ns")
        self._report.configure(yscrollcommand=rbar.set)
        self._report.tag_configure("stale", foreground=UI.WARN,
                                   font=(UI.FONT_MONO, 9, "bold"))

    # -- tabs --------------------------------------------------------------

    def _tab_world(self, parent):
        sc = Scrollable(parent)
        f = sc.body

        tk.Label(f, text="ARCHETYPE", bg=UI.SURFACE, fg=UI.MUTED,
                 font=(UI.FONT_UI, 8, "bold")).pack(anchor="w")
        box = ttk.Combobox(f, textvariable=self._world, state="readonly",
                           values=sorted(G.ARCHETYPES))
        box.pack(fill="x", pady=(3, 12))
        self._world.trace_add("write",
                              lambda *a: (self._describe(),
                                          self._settings_changed()))

        hdr_name = tk.Frame(f, bg=UI.SURFACE)
        hdr_name.pack(fill="x")
        tk.Label(hdr_name, text="WORLD NAME", bg=UI.SURFACE, fg=UI.MUTED,
                 font=(UI.FONT_UI, 8, "bold")).pack(side="left")
        UI.HelpBadge(hdr_name,
                     "Blank uses the archetype's own name. Becomes the mod folder, "
                     "planet SubtypeId, and map folder. Invalid/excluded names are "
                     "caught before generation.", bg=UI.SURFACE).pack(side="right")

        namerow = tk.Frame(f, bg=UI.SURFACE)
        namerow.pack(fill="x", pady=(3, 12))
        ttk.Entry(namerow, textvariable=self._name).pack(
            side="left", fill="x", expand=True)
        self._name.trace_add("write", self._settings_changed)
        UI.PillButton(namerow, text="Roll", command=self._roll_name,
                      variant="ghost", height=28, width=54, bg=UI.SURFACE).pack(side="left", padx=(6, 0))

        tk.Label(f, text="SEED", bg=UI.SURFACE, fg=UI.MUTED,
                 font=(UI.FONT_UI, 8, "bold")).pack(anchor="w")
        row = tk.Frame(f, bg=UI.SURFACE)
        row.pack(fill="x", pady=(3, 12))
        ttk.Entry(row, textvariable=self._seed).pack(side="left", fill="x",
                                                     expand=True)
        self._seed.trace_add("write", self._settings_changed)
        UI.PillButton(row, text="Roll", command=self._roll,
                      variant="ghost", height=28, width=54, bg=UI.SURFACE).pack(side="left", padx=(6, 0))

        hdr_res = tk.Frame(f, bg=UI.SURFACE)
        hdr_res.pack(fill="x")
        tk.Label(hdr_res, text="RESOLUTION PER FACE", bg=UI.SURFACE, fg=UI.MUTED,
                 font=(UI.FONT_UI, 8, "bold")).pack(side="left")
        UI.HelpBadge(hdr_res,
                     "512 for fast iteration; 2048 matches shipped worlds and adds an "
                     "extra detail octave. 1024 is omitted because SE disables voxel "
                     "pruning trees at 1024.", bg=UI.SURFACE).pack(side="right")
        ttk.Combobox(f, textvariable=self._res, state="readonly",
                     values=[str(v) for v in G.VALID_RES]).pack(fill="x", pady=(3, 14))
        self._res.trace_add("write", self._settings_changed)

        tk.Frame(f, bg=UI.BORDER, height=1).pack(fill="x", pady=(0, 12))
        UI.ToggleSwitch(
            f, "Wall Guard (80° + fin protection)", self._wall_guard,
            note="Runs the gnomonic 80-degree Lipschitz wall guard & 75-degree "
                 "narrow-fin check across all 6 faces, diagonals, and cube borders "
                 "before export. Compliant terrain stays untouched.",
            command=self._update_kpi_toggles, bg=UI.SURFACE
        ).pack(fill="x", pady=(0, 8))
        self._wall_guard.trace_add("write", self._settings_changed)
        return sc

    def _tab_shape(self, parent):
        sc = Scrollable(parent)
        f = sc.body

        self._hmin = Slider(f, "Hill min", -0.20, 0.0, -0.03, "%+.3f",
                            "HillParams. The lowest point, as a fraction of "
                            "the planet radius.",
                            on_change=self._settings_changed)
        self._hmin.pack(fill="x", pady=(0, 8))
        self._hmax = Slider(f, "Hill max", 0.01, 0.30, 0.12, "%+.3f",
                            "The highest. Max minus Min is the vertical range "
                            "the whole map is stretched over, and it is what "
                            "decides whether a slope is a hill or a wall.",
                            on_change=self._settings_changed)
        self._hmax.pack(fill="x", pady=(0, 8))

        self._curve = Slider(f, "Height curve", 0.40, 2.20, 1.00, "%.2f",
                             "A gamma on height. Under 1 lifts the low ground "
                             "and flattens the peaks; over 1 sinks the "
                             "basins and keeps the mountains.",
                            on_change=self._settings_changed)
        self._curve.pack(fill="x", pady=(0, 8))

        self._floor = Slider(f, "Basin floor", 0.0, 0.60, 0.0, "%.2f",
                             "Flatten everything below this height. 0 is off.",
                            on_change=self._settings_changed)
        self._floor.pack(fill="x", pady=(0, 8))
        self._keep = Slider(f, "  ...keeping", 0.0, 1.0, 0.30, "%.2f",
                            "How much of the depth below the floor survives. "
                            "0 is a perfectly flat plate.",
                            on_change=self._settings_changed)
        self._keep.pack(fill="x", pady=(0, 8))

        self._rough = Slider(f, "Roughness", 0.0, 0.25, 0.0, "%.3f",
                             "Extra fine noise added before normalising. A "
                             "little stops big smooth primitives looking "
                             "glassy; a lot is scree.",
                            on_change=self._settings_changed)
        self._rough.pack(fill="x", pady=(0, 8))
        self._roughf = Slider(f, "  ...at frequency", 4.0, 60.0, 22.0, "%.0f",
                              "Higher is finer.",
                            on_change=self._settings_changed)
        self._roughf.pack(fill="x", pady=(0, 8))

        self._terr = Slider(f, "Terraces", 0, 40, 0, "%.0f",
                            "Quantise height into steps: mesas, lava flows, "
                            "ice shelves. 0 is off.",
                            on_change=self._settings_changed)
        self._terr.pack(fill="x", pady=(0, 8))
        self._terrsoft = Slider(f, "  ...softened by", 0.15, 1.0, 0.55, "%.2f",
                                "Blend back toward the smooth height. Low "
                                "numbers make vertical risers, which is the "
                                "defect this project spent a week removing.",
                            on_change=self._settings_changed)
        self._terrsoft.pack(fill="x", pady=(0, 12))

        tk.Frame(f, bg=UI.BORDER, height=1).pack(fill="x", pady=(0, 10))
        tk.Label(f, text="GEOLOGICAL RELIEF", bg=UI.SURFACE, fg=UI.MUTED,
                 font=(UI.FONT_UI, 8, "bold")).pack(anchor="w", pady=(0, 6))

        self._mtn_relief = Slider(
            f, "Mountain relief", 0.0, 1.0, 0.0, "%.2f",
            "Geologically gated folded ridge/spur/flank bedrock relief. "
            "Applies strictly to elevated highlands and dissected foothills, "
            "keeping lowlands and floodplains smooth and rover-friendly.",
            on_change=self._settings_changed)
        self._mtn_relief.pack(fill="x", pady=(0, 8))

        self._strata = Slider(
            f, "Folded strata", 0.0, 1.0, 0.0, "%.2f",
            "Dipping, gently folded sedimentary rock ledges gated strictly to "
            "steep rock outcrops and canyon walls.",
            on_change=self._settings_changed)
        self._strata.pack(fill="x", pady=(0, 8))

        self._karst = Slider(
            f, "Karst sinkholes", 0.0, 1.0, 0.0, "%.2f",
            "Carbonate terrain doline sinkholes & weathered limestone benches "
            "gated to humid mid-elevation plateaus.",
            on_change=self._settings_changed)
        self._karst.pack(fill="x", pady=(0, 8))

        self._dry_relief = Slider(
            f, "Dry-slope relief", 0.0, 1.0, 0.0, "%.2f",
            "Climate-gated ridged badlands & talus ribs confined to arid "
            "slopes while leaving wet lowlands smooth.",
            on_change=self._settings_changed)
        self._dry_relief.pack(fill="x", pady=(0, 10))

        UI.ToggleSwitch(
            f, "ETOPO5 Earth hypsometry", self._etopo5,
            note="Ranks the world onto Earth's real ETOPO5 hypsometric curve "
                 "(abyssal plains, 4-degree continental slopes, shallow shelves, "
                 "lowlands, and alpine peaks). Auto-enabled for Tectonic.",
            bg=UI.SURFACE
        ).pack(fill="x", pady=(0, 12))
        self._etopo5.trace_add("write", self._settings_changed)

        tk.Frame(f, bg=UI.BORDER, height=1).pack(fill="x", pady=(0, 10))
        tk.Label(f, text="WATERSHEDS & ICE", bg=UI.SURFACE, fg=UI.MUTED,
                 font=(UI.FONT_UI, 8, "bold")).pack(anchor="w", pady=(0, 6))

        self._rivers = Slider(
            f, "River carving", 0.0, 1.0, 0.0, "%.2f",
            "Spherical D8 drainage routing with climate runoff weighting and "
            "stream-power valley carving across all 6 cube faces.",
            on_change=self._settings_changed)
        self._rivers.pack(fill="x", pady=(0, 8))

        self._lake_basins = Slider(
            f, "Inland lakes", 0.0, 1.0, 0.0, "%.2f",
            "Preserves natural Priority-Flood upland basins & caldera lakes "
            "and paints riparian shores / frozen winter ice.",
            on_change=self._settings_changed)
        self._lake_basins.pack(fill="x", pady=(0, 8))

        self._ice_caps = Slider(
            f, "Polar ice caps", 0.0, 1.0, 0.0, "%.2f",
            "Shallow-ice polar & alpine glacier sheet accumulation. Also paints "
            "grounded snow/ice sheets when Climate Biomes is on.",
            on_change=self._settings_changed)
        self._ice_caps.pack(fill="x")
        return sc

    def _tab_surface(self, parent):
        sc = Scrollable(parent)
        f = sc.body

        UI.ToggleSwitch(
            f, "Write material maps (_mat.png)", self._mats,
            note="The _mat.png files: material in red, biome in green, ore in blue. "
                 "Without them the planet is one material all over.",
            bg=UI.SURFACE
        ).pack(fill="x", pady=(0, 8))
        self._mats.trace_add("write", self._settings_changed)

        UI.ToggleSwitch(
            f, "3-Cell climate & rain-shadow biomes", self._climate,
            note="Paints materials & biomes from latitude temperature, 3-cell winds, "
                 "upwind ocean moisture, orographic rain shadows, and subtropical "
                 "deserts instead of pure elevation bands.",
            command=self._update_kpi_toggles, bg=UI.SURFACE
        ).pack(fill="x", pady=(0, 8))
        self._climate.trace_add("write", self._settings_changed)

        UI.ToggleSwitch(
            f, "Lakes and oases", self._lakes,
            note="Only the six archetypes authored with standing water. Turning it "
                 "off leaves the basins dry.",
            bg=UI.SURFACE
        ).pack(fill="x", pady=(0, 12))
        self._lakes.trace_add("write", self._settings_changed)

        tk.Frame(f, bg=UI.BORDER, height=1).pack(fill="x", pady=(0, 12))

        self._ore = Slider(f, "Ore patches", 0.25, 3.0, 1.0, "%.2f",
                           "How MANY deposits. 1 matches the stock planet this "
                           "world inherits its ore table from.",
                           on_change=self._settings_changed)
        self._ore.pack(fill="x", pady=(0, 10))

        self._ore_size = Slider(f, "Ore patch size", 0.25, 3.0, 1.0, "%.2f",
                                "How BIG each deposit is. Total ore moves as the "
                                "square of this, so small changes go a long way.",
                                on_change=self._settings_changed)
        self._ore_size.pack(fill="x", pady=(0, 10))

        tk.Frame(f, bg=UI.BORDER, height=1).pack(fill="x", pady=(0, 10))
        tk.Label(f, text="ORE MIX DESIGNER", bg=UI.SURFACE, fg=UI.MUTED,
                 font=(UI.FONT_UI, 8, "bold")).pack(anchor="w")
        mix_cb = ttk.Combobox(f, textvariable=self._ore_mix_preset, state="readonly",
                              values=list(ORE_MIX_PRESETS.keys()) + ["Custom"])
        mix_cb.pack(fill="x", pady=(4, 6))
        mix_cb.bind("<<ComboboxSelected>>", lambda _e: self._on_ore_mix_preset())

        mix_grid = tk.Frame(f, bg=UI.SURFACE)
        mix_grid.pack(fill="x", pady=(0, 10))
        mix_grid.columnconfigure(0, weight=1)
        mix_grid.columnconfigure(1, weight=1)
        self._ore_mix_labels = {}
        self._ore_mix_val_labels = {}
        for idx, fam in enumerate(ORE_FAMILIES):
            row, col = divmod(idx, 2)
            cell = tk.Frame(mix_grid, bg=UI.SURFACE)
            cell.grid(row=row, column=col, sticky="ew",
                      padx=(0, 8) if col == 0 else (0, 0), pady=2)
            hdr = tk.Frame(cell, bg=UI.SURFACE)
            hdr.pack(fill="x")
            nlbl = tk.Label(hdr, text=fam, bg=UI.SURFACE, fg=UI.TEXT,
                            font=(UI.FONT_UI, 8))
            nlbl.pack(side="left")
            vlbl = tk.Label(hdr, text="1.0x", bg=UI.SURFACE, fg=UI.MUTED,
                            font=(UI.FONT_MONO, 8))
            vlbl.pack(side="right")
            sc_w = tk.Scale(
                cell, from_=0.0, to=3.0, resolution=0.1, orient="horizontal",
                variable=self._ore_family_vars[fam], showvalue=False,
                bg=UI.SURFACE, fg=UI.TEXT, troughcolor=UI.BG,
                activebackground=UI.ACCENT, highlightthickness=0, bd=0,
                sliderlength=12, width=8,
                command=lambda _v, fm=fam: self._on_ore_family_changed(fm),
            )
            sc_w.pack(fill="x")
            self._ore_mix_labels[fam] = nlbl
            self._ore_mix_val_labels[fam] = vlbl

        tk.Frame(f, bg=UI.BORDER, height=1).pack(fill="x", pady=(0, 10))

        self._sea = Slider(f, "Sea level (Water Mod)", 0.0, 0.9, 0.0, "%.2f",
                           "Draws water on the preview at this height and writes "
                           "Data/WaterConfig.xml for Water Mod. 0 = dry world.",
                           on_change=self._render_only_changed)
        self._sea.pack(fill="x")
        return sc

    def _tab_atmosphere(self, parent):
        sc = Scrollable(parent)
        f = sc.body

        UI.ToggleSwitch(
            f, "Override archetype atmosphere", self._atmo_override,
            note="When OFF and using Default preset, the exported .sbc keeps "
                 "the archetype's stock gravity and sky intact. Enable or pick "
                 "a sky preset below to customize directly in the .sbc.",
            bg=UI.SURFACE
        ).pack(fill="x", pady=(0, 10))

        tk.Label(f, text="SKY & SCATTER PRESET", bg=UI.SURFACE, fg=UI.MUTED,
                 font=(UI.FONT_UI, 8, "bold")).pack(anchor="w")
        prow = tk.Frame(f, bg=UI.SURFACE)
        prow.pack(fill="x", pady=(4, 6))
        self._atmo_swatch = tk.Canvas(prow, width=24, height=24, bg=UI.SURFACE,
                                      highlightthickness=1, highlightbackground=UI.BORDER)
        self._atmo_swatch.pack(side="left", padx=(0, 8))
        cb = ttk.Combobox(prow, textvariable=self._atmo_preset, state="readonly",
                          values=AT.PRESET_ORDER)
        cb.pack(side="left", fill="x", expand=True)
        cb.bind("<<ComboboxSelected>>", lambda _e: self._on_atmo_preset())

        self._atmo_desc = tk.Label(f, text="", bg=UI.SURFACE, fg=UI.MUTED,
                                   font=(UI.FONT_UI, 8), wraplength=320, justify="left")
        self._atmo_desc.pack(anchor="w", pady=(2, 12))

        tk.Frame(f, bg=UI.BORDER, height=1).pack(fill="x", pady=(0, 10))
        tk.Label(f, text="PLANETARY ENVIRONMENT", bg=UI.SURFACE, fg=UI.MUTED,
                 font=(UI.FONT_UI, 8, "bold")).pack(anchor="w", pady=(0, 8))

        self._grav_slider = Slider(
            f, "Surface gravity (g)", 0.10, 2.50, 1.00, "%.2f",
            "Space Engineers SurfaceGravity multiplier written into the .sbc.",
            on_change=self._output_only_changed)
        self._grav_slider.pack(fill="x", pady=(0, 10))

        UI.ToggleSwitch(
            f, "Has atmosphere", self._has_atmo,
            note="Enables sky scattering, wind turbines, and atmospheric thrusters.",
            bg=UI.SURFACE
        ).pack(fill="x", pady=(0, 8))

        UI.ToggleSwitch(
            f, "Breathable oxygen", self._breathable,
            note="Allows engineers to open visor and breathe without tanks.",
            bg=UI.SURFACE
        ).pack(fill="x", pady=(0, 10))

        self._atmo_density_slider = Slider(
            f, "Atmosphere density", 0.05, 2.00, 1.00, "%.2f",
            "Controls atmospheric thruster lift, parachute drag, and fog weight.",
            on_change=self._output_only_changed)
        self._atmo_density_slider.pack(fill="x", pady=(0, 10))

        tk.Label(f, text="SURFACE TEMPERATURE", bg=UI.SURFACE, fg=UI.MUTED,
                 font=(UI.FONT_UI, 8, "bold")).pack(anchor="w")
        tcb = ttk.Combobox(f, textvariable=self._atmo_temp, state="readonly",
                           values=list(AT.TEMPERATURES))
        tcb.pack(fill="x", pady=(4, 8))
        tcb.bind("<<ComboboxSelected>>", lambda _e: self._output_only_changed())

        self._refresh_atmo_swatch()
        return sc

    def _tab_output(self, parent):
        sc = Scrollable(parent)
        f = sc.body

        mods = _mods_dir()

        cb = UI.ToggleSwitch(
            f, "Install directly as playable SE mod", self._install,
            note="Writes straight into Space Engineers' local Mods folder so you "
                 "can tick it in-game immediately.",
            command=self._install_note, bg=UI.SURFACE
        )
        cb.pack(fill="x", pady=(0, 6))
        if mods is None:
            cb.configure(state="disabled")

        self._instnote = tk.Label(f, text="", bg=UI.SURFACE, fg=UI.MUTED,
                                  font=(UI.FONT_UI, 8), wraplength=320,
                                  justify="left")
        self._instnote.pack(anchor="w", pady=(0, 10))

        tk.Label(f, text="PRESETS & SHARE CODES", bg=UI.SURFACE, fg=UI.MUTED,
                 font=(UI.FONT_UI, 8, "bold")).pack(anchor="w")
        prow = tk.Frame(f, bg=UI.SURFACE)
        prow.pack(fill="x", pady=(4, 6))
        UI.PillButton(prow, text="Save JSON", command=self._save_preset,
                      variant="secondary", height=30, bg=UI.SURFACE).pack(
            side="left", fill="x", expand=True, padx=(0, 4))
        UI.PillButton(prow, text="Load JSON", command=self._load_preset,
                      variant="secondary", height=30, bg=UI.SURFACE).pack(
            side="left", fill="x", expand=True, padx=(4, 0))

        srow = tk.Frame(f, bg=UI.SURFACE)
        srow.pack(fill="x", pady=(0, 12))
        UI.PillButton(srow, text="Copy Share Code", command=self._copy_share_code,
                      variant="ghost", height=28, bg=UI.SURFACE).pack(
            side="left", fill="x", expand=True, padx=(0, 4))
        UI.PillButton(srow, text="Paste Share Code", command=self._paste_share_code,
                      variant="ghost", height=28, bg=UI.SURFACE).pack(
            side="left", fill="x", expand=True, padx=(4, 0))

        tk.Label(f, text="STUDIO TOOLS", bg=UI.SURFACE, fg=UI.MUTED,
                 font=(UI.FONT_UI, 8, "bold")).pack(anchor="w")
        trow = tk.Frame(f, bg=UI.SURFACE)
        trow.pack(fill="x", pady=(4, 12))
        UI.PillButton(trow, text="Export Card PNG", command=self._export_card,
                      variant="secondary", height=30, bg=UI.SURFACE).pack(
            side="left", fill="x", expand=True, padx=(0, 4))
        UI.PillButton(trow, text="Open in PlanetSculpt", command=self._open_in_sculpt,
                      variant="secondary", height=30, bg=UI.SURFACE).pack(
            side="left", fill="x", expand=True, padx=(4, 0))

        tk.Label(f, text="OUTPUT FOLDER", bg=UI.SURFACE, fg=UI.MUTED,
                 font=(UI.FONT_UI, 8, "bold")).pack(anchor="w")
        self._outentry = ttk.Entry(f, textvariable=self._outdir)
        self._outentry.pack(fill="x", pady=(4, 6))
        self._outbtn = UI.PillButton(f, text="Choose Folder...", command=self._choose,
                                     variant="ghost", height=30, bg=UI.SURFACE)
        self._outbtn.pack(fill="x", pady=(0, 12))

        UI.ToggleSwitch(
            f, "Also write standalone .sbc snippet", self._snippet,
            note="Writes definition_snippet.sbc.txt for pasting into another mod. "
                 "The installed mod already carries the full Data/*.sbc.",
            bg=UI.SURFACE
        ).pack(fill="x", pady=(0, 12))

        UI.PillButton(f, text="Open Output Folder", command=self._open_folder,
                      variant="secondary", height=32, bg=UI.SURFACE).pack(fill="x")

        self._install_note()
        return sc

    def _refresh_atmo_swatch(self):
        try:
            p = AT.ATMOSPHERE_PRESETS.get(self._atmo_preset.get()) or AT.ATMOSPHERE_PRESETS["Default (Archetype)"]
            r, g, b = p["swatch"]
            self._atmo_swatch.configure(bg="#%02x%02x%02x" % (r, g, b))
            self._atmo_desc.configure(text=p["desc"])
        except Exception:
            pass

    def _on_atmo_preset(self):
        name = self._atmo_preset.get()
        p = AT.ATMOSPHERE_PRESETS.get(name)
        if p:
            self._has_atmo.set(bool(p["has_atmo"]))
            self._breathable.set(bool(p["breathable"]))
            self._atmo_density_slider.set(float(p["density"]))
            self._atmo_temp.set(p["temp"])
            if name != "Default (Archetype)":
                self._atmo_override.set(True)
        self._refresh_atmo_swatch()
        self._output_only_changed()

    def _sync_overlay_pills(self):
        cur = self._overlay.get()
        hints = {
            "surface":   "Drag to orbit  ·  Red > 75° slope",
            "slope":     "Slope heatmap: Teal <25° · Amber 45° · Magenta >75°",
            "hydrology": "Cyan = Inland lakes · Sky = Rivers · White = Ice",
            "climate":   "Whittaker biomes: Emerald = Forest · Ochre = Desert · White = Ice",
            "ore":       "Color-coded ore veins over shaded terrain",
        }
        for k, pill in getattr(self, "_ov_pills", {}).items():
            if k == cur:
                pill.configure(bg=UI.ACCENT_DIM, fg=UI.ACCENT)
            else:
                pill.configure(bg=UI.BG, fg=UI.MUTED)
        if hasattr(self, "_hint_lbl"):
            self._hint_lbl.configure(text=hints.get(cur, hints["surface"]))

    def _set_overlay(self, key):
        if self._overlay.get() == key:
            return
        self._overlay.set(key)
        self._sync_overlay_pills()
        self._repreview()

    def _update_kpi_toggles(self):
        try:
            wg_on = bool(self._wall_guard.get())
            self._kpi_walls.set("ON (80°)" if wg_on else "OFF",
                                UI.SUCCESS if wg_on else UI.WARN)
            cl_on = bool(self._climate.get())
            self._kpi_biome.set("3-Cell Climate" if cl_on else "Elevation",
                                UI.ACCENT if cl_on else UI.MUTED)
        except Exception:
            pass

    # -- small actions -----------------------------------------------------

    def _roll(self):
        import random
        self._seed.set(str(random.randint(1, 2 ** 31 - 1)))

    def _install_note(self):
        """Keep the folder field and the explanation agreeing with the box."""
        mods = _mods_dir()
        if self._install.get() and mods:
            self._outdir.set(mods)
            state = "disabled"
            text = ("The world becomes a Space Engineers mod in that folder. "
                    "Tick it in the world's mod list and it is there. With "
                    "Procedural Systems also on, it finds the world by itself "
                    "on load and pools it with the others: no config editing, "
                    "nothing to type.")
        else:
            state = "normal"
            text = ("Off: the mod folder is written wherever you point it, and "
                    "you move it into the game's Mods folder yourself."
                    if mods else
                    "Space Engineers was not found on this machine, so the mod "
                    "folder is written where you point it and you copy it over "
                    "yourself.")
        try:
            self._outentry.configure(state=state)
            self._outbtn.configure(state=state)
            self._instnote.configure(text=text)
        except (AttributeError, tk.TclError):
            pass

    def _choose(self):
        d = filedialog.askdirectory(initialdir=self._outdir.get() or ".")
        if d:
            self._outdir.set(d)

    def _open_folder(self):
        path = os.path.abspath(self._outdir.get())
        if not os.path.isdir(path):
            messagebox.showinfo("PlanetLab", "Nothing there yet.")
            return
        try:
            if sys.platform.startswith("win"):
                os.startfile(path)                       # noqa
            elif sys.platform == "darwin":
                os.system("open '%s'" % path)
            else:
                os.system("xdg-open '%s'" % path)
        except Exception:
            messagebox.showinfo("PlanetLab", path)

    def _say(self, text, append=False):
        self._report.configure(state="normal")
        if not append:
            self._report.delete("1.0", "end")
            # A fresh report took the banner with it, so the flag has to go
            # too or the banner can never come back.
            self._stale_banner = False
        self._report.insert("end", text + "\n")
        self._report.see("end")
        self._report.configure(state="disabled")

    def _roll_name(self):
        """Fill the name box with one the mod itself might have produced.

        Same syllable generator Procedural Systems uses for its own planets, so
        a hand-made world reads as part of the system rather than as the one
        somebody typed. Every candidate is put through check_name first, so the
        button can never hand the user a name this tool would then reject.
        """
        name = PL.random_name()
        if name:
            self._name.set(name)
        else:
            # Cannot happen with the shipped pools; if it ever does, say so
            # rather than silently leaving the box as it was.
            self._say("Could not find a usable name. Type one instead.",
                      append=True)

    def _describe(self):
        name = self._world.get()
        span = M.HILL_SPAN.get(name, 0.15)
        parent = M.ORE_PARENT.get(name, "?")
        bands = len(M.MATERIALS.get(name, []))

        # THE SPAN IS THE ARCHETYPE'S. THE SPLIT IS NOT.
        #
        # gen_mat.HILL_SPAN stores only the DIFFERENCE between the shipped
        # world's min and max, so the shipped pair cannot be recovered from it.
        # A generic quarter-below, three-quarters-above split is applied
        # instead, which for Continental gives -0.038 / +0.112 where the
        # shipped world is -0.03 / +0.12. This used to claim the sliders
        # started where the shipped world does; they start with its RANGE.
        lo = -round(span * 0.25, 3)
        self._hmin.set(lo)
        self._hmax.set(round(span + lo, 3))
        if name == "Tectonic":
            self._etopo5.set(True)
            if hasattr(self, "_mtn_relief") and self._mtn_relief.get() < 0.01:
                self._mtn_relief.set(0.45)
            if hasattr(self, "_dry_relief") and self._dry_relief.get() < 0.01:
                self._dry_relief.set(0.30)
            if hasattr(self, "_rivers") and self._rivers.get() < 0.01:
                self._rivers.set(0.40)
            if hasattr(self, "_lake_basins") and self._lake_basins.get() < 0.01:
                self._lake_basins.set(0.35)
            if hasattr(self, "_ice_caps") and self._ice_caps.get() < 0.01:
                self._ice_caps.set(0.35)
            if hasattr(self, "_sea") and self._sea.get() < 0.01:
                self._sea.set(0.62)
        else:
            self._etopo5.set(False)
        self._refresh_ore_mix_availability(name)

        self._say(
            "%s\n"
            "  inherits        %s\n"
            "  shipped span    %.3f\n"
            "  bands           %d elevation materials, biome %s\n"
            "\n"
            "The sliders start with the shipped world's vertical RANGE. Where "
            "that range sits is a generic split, because only the range is "
            "recorded. Move them and the world stops being that world, which "
            "is the point.\n"
            "\n"
            "Quagi is not in the list: it has no terrain function. Its maps "
            "were already in the mod folder when it was found, which is the "
            "whole story of that world."
            % (name, parent, span, bands, M.BIOME.get(name, 0)))

    # -- generation --------------------------------------------------------

    def _read_settings(self):
        """
        Every control, read ONCE, on the UI thread, into a plain dict.

        THIS IS THE ONLY PLACE THE GENERATION PATH TOUCHES A WIDGET. It used to
        read them from the worker thread as it went along -- the archetype and
        the name at the start, the curve and the terraces after the field was
        built, the ore density minutes later -- so a control moved during a run
        changed the world halfway through. The overwrite dialog would name one
        folder and the maps would land in another; worse, the name typed after
        the run started never went through check_name at all, which is the one
        guard that stops a world being silently ignored by the mod.

        It is also undefined behaviour: reading a tkinter variable from another
        thread usually works, which is the worst kind there is.

        One dict, taken at the press, is also exactly what the log wants.
        """
        arch = self._world.get()
        hmin, hmax = self._hmin.get(), self._hmax.get()
        return {
            "archetype": arch,
            "name": (self._name.get().strip() or arch).replace(" ", "_"),
            "seed": self._seed.get().strip(),
            "res": int(self._res.get()),
            "hill_min": hmin,
            "hill_max": hmax,
            "span": hmax - hmin,
            "curve": self._curve.get(),
            "floor": self._floor.get(),
            "keep": self._keep.get(),
            "rough": self._rough.get(),
            "rough_freq": self._roughf.get(),
            "terraces": int(round(self._terr.get())),
            "terrace_soft": self._terrsoft.get(),
            "mountain_relief": self._mtn_relief.get(),
            "folded_strata": self._strata.get(),
            "karst": self._karst.get(),
            "dry_relief": self._dry_relief.get(),
            "etopo5": bool(self._etopo5.get()),
            "river_carving": self._rivers.get(),
            "lake_basins": self._lake_basins.get(),
            "ice_caps": self._ice_caps.get(),
            "sea": self._sea.get(),
            "materials": bool(self._mats.get()),
            "climate": bool(self._climate.get()),
            "wall_guard": bool(self._wall_guard.get()),
            "lakes": bool(self._lakes.get()),
            "snippet": bool(self._snippet.get()),
            "ore": self._ore.get(),
            "ore_size": self._ore_size.get(),
            "ore_weights": self._compute_ore_weights(arch),
            "atmo_cfg": {
                "override": bool(self._atmo_override.get()),
                "preset": self._atmo_preset.get(),
                "gravity": self._grav_slider.get(),
                "has_atmo": bool(self._has_atmo.get()),
                "breathable": bool(self._breathable.get()),
                "density": self._atmo_density_slider.get(),
                "temperature": self._atmo_temp.get(),
            },
            "out": os.path.abspath(self._outdir.get().strip() or _default_outdir()),
        }

    def _start(self):
        if self._worker and self._worker.is_alive():
            return
        cfg = self._read_settings()
        try:
            seed = int(cfg["seed"])
        except ValueError:
            messagebox.showerror("PlanetLab", "The seed has to be a whole number.")
            return
        cfg["seed"] = seed
        if cfg["hill_max"] <= cfg["hill_min"]:
            messagebox.showerror("PlanetLab", "Hill max has to be above hill min.")
            return

        out = cfg["out"]
        name = cfg["name"]

        # The name is checked BEFORE seven minutes of generation, not after,
        # and against the rules the mod's own discovery applies. A world named
        # into one of those rules is not rejected loudly: it loads, and never
        # appears in a system, and nothing says why.
        why = PL.check_name(name)
        if why:
            messagebox.showerror("PlanetLab", why)
            return

        if not self._confirm_overwrite(self._map_folder(out, name), name):
            return

        self._go.configure(state="disabled")
        self._bar.configure(value=0)
        # The settings, before the work. This is the one place the log records
        # an intention rather than a result, and it is deliberate: if the next
        # thing in the file is a crash, these are the settings that caused it.
        LOG.settings("generate requested", cfg)
        self._worker = threading.Thread(target=self._run, args=(cfg,), daemon=True)
        self._worker.start()

    def _map_folder(self, out, name):
        """
        Where the twelve maps go.

        A mod, always: <out>/<Name>/Data/PlanetDataFiles/<Name>/. The old
        layout put the maps loose in <out>/<Name> and left the person holding
        them to build a mod around it by hand -- six steps, five of which fail
        without saying anything.
        """
        return os.path.join(out, name, "Data", "PlanetDataFiles", name)

    def _confirm_overwrite(self, folder, name):
        """
        Ask before replacing maps that are already there.

        Generation writes six fixed filenames. Point the output at a folder
        that already holds a world and it is gone, with no undo and no copy.
        That is a nuisance in your own scratch folder and it is something else
        entirely inside a mod's Data/PlanetDataFiles: the maps of a world
        people are already playing on, replaced, with nothing in the game
        saying anything is different.
        """
        if not os.path.isdir(folder):
            return True

        have = [f for f in G.FACES
                if os.path.exists(os.path.join(folder, f + ".png"))]
        if not have:
            return True

        msg = ("%s\n\nalready holds %d heightmap%s. Generating replaces them, "
               "and there is no undo."
               % (folder, len(have), "" if len(have) == 1 else "s"))

        if "planetdatafiles" in folder.replace("\\", "/").lower():
            msg += ("\n\nTHIS IS A MOD'S OWN MAP FOLDER. If %s is a world that "
                    "mod ships, replacing its maps changes that world in every "
                    "save using it, and nothing in the game will report it."
                    % name)

        return messagebox.askyesno("PlanetLab", msg + "\n\nGo ahead?")

    def _progress(self, pct, text):
        self.after(0, lambda: (self._bar.configure(value=pct),
                               self._status.configure(text=text)))

    def _run(self, cfg):
        """
        Build and write one world from a SNAPSHOT.

        Not a single widget is read below this line. See _read_settings for why
        that matters; the short version is that the world this writes is the
        world the button was pressed on, whatever anybody types while it runs.
        """
        began = time.perf_counter()
        try:
            arch = cfg["archetype"]
            name = cfg["name"]
            seed = cfg["seed"]
            res = cfg["res"]
            out = cfg["out"]
            hmin, hmax = cfg["hill_min"], cfg["hill_max"]
            span = cfg["span"]

            # THE OUTGOING WORLD'S OWN SPAN AND CAPTION, taken before either is
            # overwritten. Both used to be read at the END of the run, by which
            # point self._span held THIS world's span and self._prev_label held
            # THIS world's name and slope numbers -- so the comparison view drew
            # the older globe at the newer world's vertical scale and captioned
            # it with the newer world's measurements. Two different globes, the
            # same caption under both, and the left one's relief exaggerated by
            # a number that was never its own.
            prev_span = self._span
            prev_label = self._prev_label

            self._say("%s from %s, seed %d, %d per face\n"
                      "  hill params   %+.3f .. %+.3f   (span %.3f)"
                      % (name, arch, seed, res, hmin, hmax, span))

            G.DETAIL_BOOST = 1 if res >= 2048 else 0

            self._progress(5, "computing six faces...")
            faces, rng = PL.build_field(G.ARCHETYPES[arch], seed, res,
                                        cfg["rough"], cfg["rough_freq"])
            self._say("  raw range     %+.3f .. %+.3f" % rng, append=True)

            folder = self._map_folder(out, name)
            self._progress(45, "writing heightmaps...")
            collected = {}
            total = PL.write_faces(
                faces, rng, folder,
                collect=collected, collect_res=GLOBE_FACE_RES,
                curve=cfg["curve"],
                floor_level=cfg["floor"], floor_keep=cfg["keep"],
                terrace_steps=cfg["terraces"],
                terrace_soft=cfg["terrace_soft"],
                hill_span=span,
                wall_guard=cfg.get("wall_guard", False),
                hill_min=hmin,
                etopo5=cfg.get("etopo5", False),
                mountain_relief=cfg.get("mountain_relief", 0.0),
                folded_strata=cfg.get("folded_strata", 0.0),
                karst=cfg.get("karst", 0.0),
                dry_relief=cfg.get("dry_relief", 0.0),
                river_carving=cfg.get("river_carving", 0.0),
                lake_basins=cfg.get("lake_basins", 0.0),
                ice_caps=cfg.get("ice_caps", 0.0),
                sea=cfg["sea"],
                seed=seed,
                progress=lambda i, f: self._progress(45 + i * 3, "wrote " + f))
            self._say("  heightmaps    %.1f MB for six faces"
                      % (total / 1048576.0), append=True)
            self._overlay_data = {}

            if cfg["materials"]:
                self._progress(66, "painting material maps...")
                self._materials(os.path.dirname(folder), name, arch, seed, cfg)
                # THE GLOBE'S COLOUR COMES FROM THESE. Read back at preview size
                # only -- the material map is the one thing the writer above does
                # not hand over, because it is painted by a separate pass.
                self._matcube = self._load_mat_cube(folder)
                ore_cube = self._load_ore_cube(folder)
                if ore_cube is not None:
                    self._overlay_data["ore"] = ore_cube
            else:
                self._matcube = None

            self._progress(84, "measuring the ground...")
            stats = S.measure(folder, span)
            if stats:
                p50, p99, p999, over, fin, slot = stats
                walls_tot = fin + slot
                w_ok = walls_tot <= S.FIN_HI
                self._post(lambda wt=walls_tot, ok=w_ok, s99=p99, ov=over: (
                    self._kpi_walls.set(
                        ("PASS · %.4f%%" % wt) if ok else ("HIGH · %.4f%%" % wt),
                        UI.SUCCESS if ok else UI.DANGER),
                    self._kpi_p99.set("%.1f°" % s99,
                                      UI.TEXT if s99 <= S.P99_HI else UI.WARN),
                    self._kpi_over75.set("%.3f%%" % ov,
                                         UI.TEXT if ov <= S.OVER75_HI else UI.WARN),
                ))
                # The caption the comparison view puts under this globe. Held
                # now rather than recomputed later: measuring costs a pass over
                # six faces and the numbers are already in hand.
                self._prev_label = "%s  p99 %.0f  walls %.3f%%" % (
                    name, p99, fin + slot)
                LOG.info("measured  median %.1f  p99 %.1f  p99.9 %.1f  "
                         "over75 %.3f%%  fins %.4f%%  slots %.4f%%"
                         % (p50, p99, p999, over, fin, slot))
                LOG.info("verdict  " + S.verdict(stats).replace("\n", " | "))
                self._say(
                    "\nONE-TEXEL WALLS -- this is the gate\n"
                    "  fins          %8.4f%%\n"
                    "  slots         %8.4f%%\n"
                    # Keen's worst is not typed in here. S.KEEN_WORST_WALLS is
                    # the number regress/claims_envelope.py re-measures from
                    # Keen's own files, so this line cannot drift away from it.
                    "  total         %8.4f%%   (allowed %.3f%%, "
                    "Keen's worst %.4f%%)\n"
                    "\nSLOPE -- this describes the world, it does not gate it\n"
                    "  median        %5.1f deg\n"
                    "  p99           %5.1f deg    (their worst: %.0f)\n"
                    "  p99.9         %5.1f deg    (their worst: %.0f)\n"
                    "  over 75 deg   %6.3f%%     (their worst: %.3f%%)\n"
                    "\n  %s"
                    % (fin, slot, fin + slot, S.FIN_HI, S.KEEN_WORST_WALLS,
                       p50, p99, S.P99_HI, p999, S.P999_HI, over,
                       S.OVER75_HI, S.verdict(stats)), append=True)

            self._progress(92, "writing the definition...")
            # What the status line will say at the end. It is set from what each
            # step actually managed, never assumed.
            outcome = "done: " + name
            source = "ProcSys_" + arch
            text, err = PL.snippet(source, name, hmin, hmax, _sbc_path(),
                                   standalone=True, atmo_cfg=cfg.get("atmo_cfg"))

            # THE DEFINITION AND THE MAP HAVE TO DECLARE THE SAME ORE.
            #
            # The blue channel was painted a few steps ago from this same spec.
            # If the spec supplies its own <Ore> rows they must land here too:
            # a byte painted into the map that the definition does not declare
            # is ore that never spawns, because MyPlanetMaterialProvider looks
            # the byte up in m_ores and yields nothing on a miss -- no error and
            # no log line. One spec feeds both halves so they cannot drift.
            if not err:
                from terrain import ore_spec as OS
                ore = self._ore_spec(cfg)
                if ore.rows:
                    try:
                        text = OS.replace_ore_mappings(text, ore)
                        self._say("  ore           %d rows written into the definition"
                                  % len(ore.rows), append=True)
                    except ValueError as bad:
                        err = ("the definition has no OreMappings to replace (%s), so the "
                               "ore you chose would have been painted and never spawned"
                               % bad)

            if err:
                self._say("\n  definition    NOT WRITTEN: " + err +
                          "\n                The maps are fine, but without a "
                          "definition the game has no world to attach them to.",
                          append=True)
                LOG.fault("no definition written for %s: %s" % (name, err))
                # AND THEN IT SAID "done". Execution falls through from here to
                # the end of the run, which is right -- the maps exist and the
                # globe should show them -- but the status line used to read
                # "done: Aria" for a run that produced twelve maps and no
                # planet, which is nothing that can be flown to. The finish
                # says what actually happened instead.
                outcome = "maps written, no definition"
            else:
                mod_root = os.path.join(out, name)
                try:
                    PL.write_mod(mod_root, name, text, source)
                except ValueError as bad:
                    self._say("\n  mod           NOT WRITTEN: %s" % bad,
                              append=True)
                    self._progress(100, "maps written, mod not")
                    return
                self._say("\n  mod           %s" % mod_root, append=True)

                # WATER, IF THIS WORLD HAS A SEA.
                #
                # Water Mod matches on the generator's SubtypeId, and a
                # PlanetLab world has a brand new one, so it matches nothing in
                # Procedural Systems' own WaterConfig and gets no water at all
                # however wet the archetype was. This gives the world its own
                # entry, keyed to its own subtype.
                #
                # It adds no dependency: without Water Mod the file is never
                # read, and the game itself only parses *.sbc out of Data/.
                try:
                    wpath = WATER.write(mod_root, name, cfg["sea"],
                                        hmin, hmax, arch)
                except Exception as bad:
                    # Reported, never swallowed. A world whose water config
                    # failed to write looks exactly like a world without Water
                    # Mod installed, which is the worst way to fail.
                    wpath = None
                    LOG.crash("writing WaterConfig.xml for " + name, bad)
                    self._say("\n  water         NOT WRITTEN: %s\n"
                              "                The world is fine; it just will "
                              "not flood." % bad, append=True)
                else:
                    if wpath:
                        prof = WATER.profile_for(arch)
                        r = WATER.radius(cfg["sea"], hmin, hmax)
                        self._say("\n  water         %s at radius %.5f\n"
                                  "                Needs Water Mod (2200451495) "
                                  "to appear; inert without it, and no "
                                  "dependency is added." % (prof, r),
                                  append=True)
                        LOG.did("wrote %s  (%s, radius %.5f, sea %.4f)"
                                % (wpath, prof, r, cfg["sea"]))
                    else:
                        LOG.info("no sea level set, so no WaterConfig.xml")

                if cfg["snippet"]:
                    p = os.path.join(mod_root, "definition_snippet.sbc.txt")
                    loose, _ = PL.snippet(source, name, hmin, hmax,
                                          _sbc_path(), standalone=False,
                                          atmo_cfg=cfg.get("atmo_cfg"))
                    blob = (loose or text).encode("utf-8")
                    with open(p, "wb") as fh:
                        fh.write(blob)

                self._say(
                    "\nTO PLAY IT, ON YOUR OWN\n"
                    "  1. Start Space Engineers.\n"
                    "  2. New game, or edit a world's settings.\n"
                    "  3. Tick %s in the mod list.\n"
                    "\nTO PLAY IT WITH OTHER PEOPLE, publish the mod folder to\n"
                    "the Steam Workshop first. Space Engineers refuses to enable\n"
                    "multiplayer on a world that uses a LOCAL mod, because it has\n"
                    "no way to send the files to anybody else.\n"
                    "\nThat is all of it. With Procedural Systems also enabled "
                    "the world is found on load and pooled with the rest -- no "
                    "config editing, nothing to type. /procsys doctor lists "
                    "what it found." % name, append=True)

            self._progress(96, "drawing the preview...")
            # KEEP THE OUTGOING WORLD before anything overwrites it. This is
            # the whole comparison feature: the previous globe cannot be
            # rebuilt afterwards, because its maps have already been written
            # over by this run when the name has not changed.
            if self._cube:
                self._prev = {
                    "cube": self._cube, "slopes": self._slopes,
                    "span": prev_span, "label": prev_label,
                }

            self._faces = folder
            # Straight from the writer, so the globe needs no disk read at all
            # on the path that matters: the press that just made the world.
            # Slopes are derived here rather than in the writer, because they
            # depend on the hill span and the writer has no business knowing it.
            self._cube = collected
            self._slopes = {}
            for f, a in collected.items():
                gy, gx = np.gradient(a)
                self._slopes[f] = np.degrees(np.arctan(
                    np.hypot(gx, gy) * (span * 2.0 * a.shape[0] / np.pi)
                )).astype(np.float32)
            self._cube_for = folder
            # WHAT THE PICTURE IS NOW OF: files on disk, at the resolution they
            # were written at, coloured by the game's own materials if they
            # were painted. The caption reads this and nothing else.
            self._shown = {"cfg": cfg, "res": res,
                           "materials": self._matcube is not None,
                           "written": True}
            self._generated_cfg = dict(cfg)
            self.after(0, self._clear_stale)
            self.after(0, self._repreview)

            self._progress(100, outcome)
            LOG.did("%s: %s  %.1f MB of heightmaps  in %.1f s  -> %s"
                    % (outcome, name, total / 1048576.0,
                       time.perf_counter() - began, folder))
            self._say("\nMaps in %s" % folder, append=True)

            # Back to the top of the report now the run is over. It follows the
            # tail while work is arriving, which is right for a progress log
            # and wrong the moment it stops: a finished report read from the
            # bottom shows its own trailing blank line, and the thing you
            # actually want -- what was made, and what the slope came to -- is
            # at the top.
            self.after(0, lambda: self._report.yview_moveto(0.0))

        except Exception:
            # The settings are already a few lines above this in the log, so
            # the failure and what caused it are one scroll apart.
            LOG.crash("generating " + str(cfg.get("name")))
            where = ("\n\nThe details are in " + LOG.path()) if LOG.path() else ""
            self._say("It failed:\n\n" + traceback.format_exc() + where)
            self._progress(0, "failed")
        finally:
            self.after(0, lambda: self._go.configure(state="normal"))

    def _ore_spec(self, cfg):
        """
        The world's ore settings as a spec the generator can be handed.

        Backwards compatible on purpose: a preset saved before per-ore control
        existed carries only "ore", and that keeps meaning what it meant -- a
        multiplier on the number of deposits.
        """
        from terrain import ore_spec as OS
        return OS.OreSpec(count_scale=cfg.get("ore", 1.0),
                          size_scale=cfg.get("ore_size", 1.0),
                          weights=cfg.get("ore_weights") or None,
                          rows=cfg.get("ore_rows") or None)

    @staticmethod
    def _ore_note(spec):
        """What the log line says about ore, or nothing when nothing was changed."""
        if spec is None or spec.is_default:
            return ""
        bits = []
        if abs(spec.count_scale - 1.0) > 1e-3:
            bits.append("count x%.2f" % spec.count_scale)
        if abs(spec.size_scale - 1.0) > 1e-3:
            bits.append("size x%.2f" % spec.size_scale)
        if spec.weights:
            bits.append("%d weighted" % len(spec.weights))
        if spec.rows:
            bits.append("%d ore rows" % len(spec.rows))
        return ", ore " + " ".join(bits) if bits else ""

    def _materials(self, out, name, arch, seed, cfg):
        """
        Paint the material maps for a world that may have been renamed.

        gen_mat keys everything off the archetype name -- which materials,
        which biome, whether it has lakes -- so a world called Foo made from
        Shattered has to be painted as Shattered. _base() already strips a
        suffix after an underscore for exactly this, so the map folder is
        temporarily seen under a name it understands.
        """
        key = M._base(name)
        if key not in M.MATERIALS:
            # A renamed world: paint it as its archetype by handing gen_mat a
            # name it knows, then keep the files where they are.
            key = arch

        lakes_backup = None
        if not cfg["lakes"]:
            lakes_backup = dict(M.LAKES)
            M.LAKES.clear()

        # ORE IS PASSED IN, NOT PATCHED INTO A SHIPPED FILE.
        #
        # This used to rewrite terrain/ore_profiles.json on disk, generate, and
        # restore it from a string in the finally block. A shipped data table
        # mutated for the duration of a render: two worlds at once would race
        # it, and a crash between the write and the restore left the profile
        # permanently scaled for every world made afterwards, with nothing to
        # say so. It also only moved the deposit COUNT, which is half of what
        # people ask for -- "bigger patches" and "more patches" are different
        # questions and a player feels the second one far more.
        #
        # See terrain/ore_spec.py, and terrain/check_ore.py for the assertion
        # that a default spec still paints byte-identically to the old path.
        spec = self._ore_spec(cfg)

        try:
            folder = os.path.join(out, name)
            if name != key:
                # gen_mat joins root and name itself, so give it a root whose
                # child is the folder we actually wrote.
                import shutil
                staged = os.path.join(out, "__planetlab_tmp__")
                target = os.path.join(staged, key)
                if os.path.isdir(staged):
                    shutil.rmtree(staged)
                os.makedirs(staged, exist_ok=True)
                shutil.move(folder, target)
                bands = M.build(staged, key, seed, spec,
                                climate_paint=cfg.get("climate", False),
                                hill_span=cfg.get("span", 0.15),
                                sea=cfg.get("sea", 0.0),
                                ice_caps=cfg.get("ice_caps", 0.0),
                                river_carving=cfg.get("river_carving", 0.0),
                                lake_basins=cfg.get("lake_basins", 0.0))
                shutil.move(target, folder)
                shutil.rmtree(staged, ignore_errors=True)
            else:
                bands = M.build(out, key, seed, spec,
                                climate_paint=cfg.get("climate", False),
                                hill_span=cfg.get("span", 0.15),
                                sea=cfg.get("sea", 0.0),
                                ice_caps=cfg.get("ice_caps", 0.0),
                                river_carving=cfg.get("river_carving", 0.0),
                                lake_basins=cfg.get("lake_basins", 0.0))

            mode_tag = "3-cell climate" if cfg.get("climate", False) else "elevation"
            self._say("  materials     %d bands (%s), biome %s%s"
                      % (bands, mode_tag, M.BIOME[key], self._ore_note(spec)), append=True)
        finally:
            if lakes_backup is not None:
                M.LAKES.update(lakes_backup)

    # -- preview -----------------------------------------------------------

    def _surprise(self):
        """A whole random world in every control, gated to stay playable.

        THE GATES ARE MEASURED, NOT ASSERTED. Twenty-four gated draws against
        twenty-four uniform draws from the full slider ranges, every one
        generated at 256 and measured:

                        over 75 deg worst   1-texel walls worst   p99 worst
            gated             1.25%              0.1564%            76.1
            ungated          14.53%              2.0622%            83.8
            Measured once, on maps or a build this replaced; no harness
            reproduces it. [estimate]

        An order of magnitude on both of the numbers that decide whether a
        world is somewhere you can stand. See RANDOM_GATES in pipeline.py for
        which knob causes which failure.

        It does not press Generate. Rolling is cheap and generating is not, and
        a button that spends a minute of somebody's time without being asked
        twice is a button they learn not to press.
        """
        p = PL.random_shape(archetypes=G.ARCHETYPES)
        self._world.set(p["archetype"])
        self._seed.set(str(p["seed"]))

        # DESCRIBE FIRST. _describe resets Hill min and Hill max to the
        # archetype's SHIPPED span, so calling it after the roll silently threw
        # the rolled shape away and left the defaults -- which is how this
        # button appeared to work while doing nothing but change the archetype.
        # Setting _world above already runs it through the trace; this call is
        # kept because the ordering is the thing that matters and relying on a
        # trace firing synchronously is the kind of assumption that breaks
        # quietly.
        self._describe()

        self._hmin.set(p["hmin"]);      self._hmax.set(p["hmax"])
        self._curve.set(p["curve"])
        self._floor.set(p["floor"]);    self._keep.set(p["keep"])
        self._rough.set(p["rough"]);    self._roughf.set(p["roughf"])
        self._terr.set(p["terr"]);      self._terrsoft.set(p["terrsoft"])

        name = PL.random_name()
        if name:
            self._name.set(name)
        rolled = p["hmax"] - p["hmin"]
        shipped = M.HILL_SPAN.get(p["archetype"], rolled)
        # SAY WHEN THE ROLL DISAGREES WITH THE LINE ABOVE IT. _describe has
        # just printed the archetype's shipped span, and the roll caps at
        # MAX_SPAN -- so on Canyon and Shattered, which ship 0.200, the report
        # read "shipped span 0.200" with the sliders at 0.175 and nothing
        # explaining the difference.
        note = ""
        if abs(rolled - shipped) > 5e-4:
            note = ("\n  The shipped span above is %.3f; the roll caps at %.3f "
                    "to keep the ground landable." % (shipped, PL.MAX_SPAN))
        self._say("Rolled %s: %s, seed %d, span %.3f%s.%s\n"
                  "Press Generate to see it."
                  % (name or "a world", p["archetype"], p["seed"], rolled,
                     ", %d terraces" % p["terr"] if p["terr"] else "", note),
                  append=True)

    # -- presets -----------------------------------------------------------
    #
    # WHAT IS AND IS NOT IN ONE. The world: archetype, seed, and every control
    # that changes the terrain. NOT the name, the output folder, or whether to
    # install -- those are facts about one run rather than about the world, and
    # a preset that carried them would quietly retarget somebody's folder when
    # they loaded a shape they liked.
    PRESET_FIELDS = (
        ("archetype", "_world"), ("seed", "_seed"), ("resolution", "_res"),
        ("hill_min", "_hmin"), ("hill_max", "_hmax"), ("curve", "_curve"),
        ("basin_floor", "_floor"), ("basin_keep", "_keep"),
        ("roughness", "_rough"), ("roughness_freq", "_roughf"),
        ("terraces", "_terr"), ("terrace_soft", "_terrsoft"),
        ("mountain_relief", "_mtn_relief"), ("folded_strata", "_strata"),
        ("karst", "_karst"), ("dry_relief", "_dry_relief"),
        ("etopo5", "_etopo5"),
        ("river_carving", "_rivers"), ("lake_basins", "_lake_basins"),
        ("ice_caps", "_ice_caps"),
        ("ore_density", "_ore"), ("ore_size", "_ore_size"),
        ("preview_sea", "_sea"),
        ("wall_guard", "_wall_guard"), ("climate_biomes", "_climate"),
        ("atmo_override", "_atmo_override"), ("atmo_preset", "_atmo_preset"),
        ("gravity", "_grav_slider"), ("has_atmo", "_has_atmo"),
        ("breathable", "_breathable"), ("atmo_density", "_atmo_density_slider"),
        ("atmo_temp", "_atmo_temp"),
    )

    def _collect_preset_dict(self):
        data = {"planetlab_preset": 1}
        for key, attr in self.PRESET_FIELDS:
            data[key] = getattr(self, attr).get()
        mix = {
            fam: round(float(self._ore_family_vars[fam].get()), 2)
            for fam in ORE_FAMILIES
            if abs(float(self._ore_family_vars[fam].get()) - 1.0) > 1e-3
        }
        if mix:
            data["ore_mix"] = mix
        return data

    def _apply_preset_dict(self, data, source_label="preset"):
        if not isinstance(data, dict) or "planetlab_preset" not in data:
            self._say("That is not a PlanetLab preset. Nothing changed.", append=True)
            return False
        if "archetype" in data:
            try:
                self._world.set(data["archetype"])
            except Exception:
                pass
        self._describe()

        missing = []
        for key, attr in self.PRESET_FIELDS:
            if key == "archetype":
                if key not in data:
                    missing.append(key)
                continue
            if key in data:
                try:
                    getattr(self, attr).set(data[key])
                except Exception:
                    missing.append(key)
            else:
                missing.append(key)

        mix = data.get("ore_mix") or {}
        self._ore_mix_syncing = True
        try:
            for fam in ORE_FAMILIES:
                val = max(0.0, min(3.0, float(mix.get(fam, 1.0))))
                self._ore_family_vars[fam].set(val)
                if fam in getattr(self, "_ore_mix_val_labels", {}):
                    self._ore_mix_val_labels[fam].configure(text="%.1fx" % val)
            matched = "Custom"
            for pname, pvals in ORE_MIX_PRESETS.items():
                if all(abs(float(self._ore_family_vars[k].get()) - pvals[k]) < 1e-3 for k in ORE_FAMILIES):
                    matched = pname
                    break
            self._ore_mix_preset.set(matched)
        finally:
            self._ore_mix_syncing = False
        self._overlay_data.pop("ore", None)

        self._refresh_atmo_swatch()
        self._update_kpi_toggles()
        self._say("Loaded recipe from %s" % source_label, append=True)
        if missing:
            self._say("  not in that recipe, kept current: " + ", ".join(missing),
                      append=True)
        return True

    def _save_preset(self):
        import json
        path = filedialog.asksaveasfilename(
            title="Save preset", defaultextension=".json",
            initialfile=(self._name.get().strip() or self._world.get()) + ".json",
            filetypes=[("PlanetLab preset", "*.json"), ("All files", "*.*")])
        if not path:
            return
        data = self._collect_preset_dict()
        try:
            blob = json.dumps(data, indent=2).encode("utf-8")
            with open(path, "wb") as fh:
                fh.write(blob)
            self._say("Preset saved to %s" % path, append=True)
        except Exception:
            self._say("Could not save the preset:\n" + traceback.format_exc(),
                      append=True)

    def _load_preset(self):
        import json
        path = filedialog.askopenfilename(
            title="Load preset",
            filetypes=[("PlanetLab preset", "*.json"), ("All files", "*.*")])
        if not path:
            return
        try:
            with open(path, "rb") as fh:
                data = json.loads(fh.read().decode("utf-8"))
        except Exception:
            self._say("Could not read that preset:\n" + traceback.format_exc(),
                      append=True)
            return
        self._apply_preset_dict(data, path)

    def _copy_share_code(self):
        try:
            code = CE.encode_share_code(self._collect_preset_dict())
            self.clipboard_clear()
            self.clipboard_append(code)
            self.update()
            self._say("Share code copied to clipboard:\n  %s" % code, append=True)
            self._status.configure(text="Share code copied to clipboard")
        except Exception:
            self._say("Could not encode share code:\n" + traceback.format_exc(),
                      append=True)

    def _paste_share_code(self):
        prefill = ""
        try:
            clip = self.clipboard_get().strip()
            if clip.startswith("PL1:"):
                prefill = clip
        except Exception:
            pass

        dlg = tk.Toplevel(self)
        dlg.title("Paste PlanetLab Share Code")
        dlg.configure(bg=UI.SURFACE)
        dlg.resizable(False, False)
        dlg.transient(self)
        dlg.grab_set()
        UI.enable_dark_titlebar(dlg)

        tk.Label(dlg, text="PASTE RECIPE CODE (PL1:...)", bg=UI.SURFACE,
                 fg=UI.MUTED, font=(UI.FONT_UI, 8, "bold")).pack(
            anchor="w", padx=16, pady=(14, 6))
        var = tk.StringVar(value=prefill)
        ent = ttk.Entry(dlg, textvariable=var, width=62)
        ent.pack(padx=16, pady=(0, 12), fill="x")
        ent.focus_set()

        def apply_code():
            try:
                data = CE.decode_share_code(var.get())
                dlg.destroy()
                self._apply_preset_dict(data, "share code")
            except Exception as exc:
                messagebox.showerror("Share Code", str(exc), parent=dlg)

        row = tk.Frame(dlg, bg=UI.SURFACE)
        row.pack(fill="x", padx=16, pady=(0, 14))
        UI.PillButton(row, text="Apply Code", command=apply_code,
                      variant="primary", height=30, width=110, bg=UI.SURFACE).pack(side="right")
        UI.PillButton(row, text="Cancel", command=dlg.destroy,
                      variant="ghost", height=30, width=80, bg=UI.SURFACE).pack(side="right", padx=(0, 8))
        ent.bind("<Return>", lambda _e: apply_code())

    def _export_card(self):
        cube, slopes = self._cube, self._slopes
        if not cube or not slopes:
            messagebox.showinfo("PlanetLab", "Wait for the preview globe to finish rendering first.")
            return
        cfg = self._read_settings()
        default_dir = os.path.join(cfg["out"], cfg["name"])
        os.makedirs(default_dir, exist_ok=True)
        path = filedialog.asksaveasfilename(
            title="Export Studio Card PNG",
            defaultextension=".png",
            initialdir=default_dir,
            initialfile=cfg["name"] + "_studio_card.png",
            filetypes=[("PNG image", "*.png")])
        if not path:
            return
        try:
            bands = matcolors.BAND_COLOURS.get(cfg["archetype"])
            globe = globe_rgb(
                cube, slopes, self._span, size=440, sea=cfg["sea"],
                spin=self._spin, tilt=self._tilt, mats=self._matcube,
                band_colours=bands, step=1)
            atmo = cfg.get("atmo_cfg") or {}
            atmo_lbl = (atmo.get("preset") or "Default").split(" (")[0]
            if not atmo.get("has_atmo", True):
                atmo_lbl = "VACUUM"
            feats = []
            if cfg["etopo5"]: feats.append("ETOPO5")
            if cfg["mountain_relief"] > 1e-3: feats.append("RELIEF")
            if cfg["karst"] > 1e-3: feats.append("KARST")
            if cfg["river_carving"] > 1e-3: feats.append("RIVERS")
            if cfg["lake_basins"] > 1e-3: feats.append("LAKES")
            if cfg["ice_caps"] > 1e-3: feats.append("ICE")
            if cfg["climate"]: feats.append("CLIMATE")
            code = CE.encode_share_code(self._collect_preset_dict())
            png = CE.render_studio_card_png(
                globe, cfg["name"], cfg["archetype"], cfg["seed"], cfg["res"],
                cfg["span"], sea=cfg["sea"], gravity=atmo.get("gravity", 1.0),
                atmo_label=atmo_lbl, features=feats, share_code=code)
            with open(path, "wb") as fh:
                fh.write(png)
            self._say("Exported 1024x512 studio card -> %s" % path, append=True)
            self._status.configure(text="Exported Workshop Card PNG")
        except Exception:
            self._say("Could not export studio card:\n" + traceback.format_exc(),
                      append=True)

    def _open_in_sculpt(self):
        import subprocess
        here = os.path.dirname(os.path.abspath(__file__))
        sculpt_py = os.path.join(here, "planetsculpt.py")
        if not os.path.exists(sculpt_py):
            messagebox.showerror("PlanetLab", "planetsculpt.py was not found next to planetlab.py.")
            return
        cmd = [sys.executable, "-B", sculpt_py]
        if self._faces and os.path.isdir(self._faces) and os.path.exists(os.path.join(self._faces, "front.png")):
            cmd.append(self._faces)
        try:
            subprocess.Popen(cmd, cwd=here)
            self._say("Launched PlanetSculpt%s" % (
                (" on " + self._faces) if len(cmd) > 3 else ""), append=True)
        except Exception as exc:
            messagebox.showerror("PlanetLab", "Could not launch PlanetSculpt: %s" % exc)

    def _archetype_ore_map(self, arch):
        """Return {byte_value: family_name} parsed from this archetype's <OreMappings>."""
        if arch in self._ore_map_cache:
            return self._ore_map_cache[arch]
        out = {}
        try:
            import re as _re
            from terrain import ore_spec as OS
            sbc = _sbc_path()
            if os.path.exists(sbc):
                src = open(sbc, "r", encoding="utf-8", errors="ignore").read()
                target = "ProcSys_" + arch
                hit = None
                for blk in src.split("<Definition"):
                    m = _re.search(r"<SubtypeId>([^<]+)</SubtypeId>", blk)
                    if m and m.group(1) == target:
                        hit = blk
                        break
                    if hit is None and m and m.group(1) == "ProcSys_Continental":
                        fallback_blk = blk
                blk_use = hit if hit is not None else locals().get("fallback_blk", "")
                om = _re.search(r"<OreMappings>(.*?)</OreMappings>", blk_use, _re.S)
                if om:
                    for val, typ, _s, _d, _inf in OS.rows_from_xml(om.group(1)):
                        fam = typ.split("_", 1)[0]
                        out[int(val)] = fam
        except Exception:
            pass
        self._ore_map_cache[arch] = out
        return out

    def _compute_ore_weights(self, arch):
        """Convert per-family multipliers to {byte_val: weight}, or None when all 1.0."""
        weights_by_fam = {
            fam: max(0.0, float(self._ore_family_vars[fam].get()))
            for fam in ORE_FAMILIES
        }
        omap = self._archetype_ore_map(arch)
        if not omap:
            return None
        mapped = {val: weights_by_fam.get(fam, 1.0) for val, fam in omap.items()}
        if all(abs(w - 1.0) < 1e-3 for w in mapped.values()):
            return None
        return mapped

    def _refresh_ore_mix_availability(self, arch):
        """Dim ore families absent from the chosen archetype's <OreMappings>."""
        try:
            present = set(self._archetype_ore_map(arch).values())
            for fam, lbl in getattr(self, "_ore_mix_labels", {}).items():
                if not present or fam in present:
                    lbl.configure(text=fam, fg=UI.TEXT)
                else:
                    lbl.configure(text=fam + " (n/a)", fg=UI.MUTED)
        except Exception:
            pass

    def _on_ore_mix_preset(self):
        preset = ORE_MIX_PRESETS.get(self._ore_mix_preset.get())
        if not preset:
            return
        self._ore_mix_syncing = True
        try:
            for fam in ORE_FAMILIES:
                val = float(preset[fam])
                self._ore_family_vars[fam].set(val)
                if fam in getattr(self, "_ore_mix_val_labels", {}):
                    self._ore_mix_val_labels[fam].configure(text="%.1fx" % val)
        finally:
            self._ore_mix_syncing = False
        self._overlay_data.pop("ore", None)
        self._settings_changed()

    def _on_ore_family_changed(self, fam):
        val = float(self._ore_family_vars[fam].get())
        if fam in getattr(self, "_ore_mix_val_labels", {}):
            self._ore_mix_val_labels[fam].configure(text="%.1fx" % val)
        if self._ore_mix_syncing:
            return
        self._ore_mix_preset.set("Custom")
        self._overlay_data.pop("ore", None)
        self._settings_changed()

    def _globe_leave(self, _ev):
        try:
            self._probe_lbl.configure(
                text="Hover globe to inspect lat/lon, elevation, slope, climate & ore",
                fg=UI.MUTED)
        except Exception:
            pass

    def _probe_text_at(self, px, py):
        """Compute live globe telemetry string at image-local (px, py), or None off-disc."""
        cube = self._cube
        if not cube:
            return None, False
        if px < 0 or px >= 400 or py < 0 or py >= 400:
            return None, False
        d = pick_dir(400, self._spin, self._tilt, px, py)
        if d is None:
            return None, False

        lat = math.degrees(math.asin(max(-1.0, min(1.0, float(d[1])))))
        lon = math.degrees(math.atan2(float(d[2]), float(d[0])))
        lat_s = "%.1f°%s" % (abs(lat), "N" if lat >= 0.0 else "S")
        lon_s = "%.1f°%s" % (abs(lon), "E" if lon >= 0.0 else "W")

        dv = d.reshape(1, 1, 3)
        hv = float(_sample_cube(cube, dv)[0, 0])
        sea = float(self._sea.get())
        zone = "SEA" if (sea > 0.0 and hv < sea) else "LAND"
        parts = ["LAT %s %s" % (lat_s, lon_s), "ELEV %.2f %s" % (hv, zone)]

        slopes = self._slopes
        if slopes:
            sl = float(_sample_cube(slopes, dv)[0, 0])
            parts.append("SLOPE %.1f°" % sl)

        ov_snap = dict(self._overlay_data)
        clim = ov_snap.get("climate")
        if isinstance(clim, dict) and "mean_c" in clim and "rain_m" in clim:
            tc = float(_sample_cube(clim["mean_c"], dv)[0, 0])
            rm = float(_sample_cube(clim["rain_m"], dv)[0, 0])
            parts.append("%+.0f°C %.1fm/yr" % (tc, rm))

        has_ore = False
        ore_c = ov_snap.get("ore")
        if ore_c is not None:
            ov = int(round(float(_sample_cube(ore_c, dv)[0, 0])))
            if ov > 0:
                arch = ((self._shown or {}).get("cfg") or {}).get("archetype") or self._world.get()
                fam = self._archetype_ore_map(arch).get(ov, "byte %d" % ov)
                parts.append("ORE %s" % fam)
                has_ore = True
            else:
                parts.append("ORE —")
        return "  ·  ".join(parts), has_ore

    def _globe_hover(self, ev):
        if self._drag is not None or self._face.get() != "globe" or self._compare.get():
            return
        now = time.monotonic()
        if now - self._probe_ts < 0.04:
            return
        self._probe_ts = now
        try:
            cx = max(220, self._canvas.winfo_width() // 2)
            txt, has_ore = self._probe_text_at(ev.x - (cx - 200), ev.y)
            if txt is None:
                self._globe_leave(ev)
            else:
                self._probe_lbl.configure(text=txt, fg=UI.ACCENT if has_ore else UI.TEXT)
        except Exception:
            pass

    def _globe_press(self, ev):
        if self._face.get() != "globe":
            return
        self._drag = (ev.x, ev.y, self._spin, self._tilt)
        self._canvas.configure(cursor="fleur")

    def _globe_drag(self, ev):
        """Turn and pitch the globe under the cursor.

        Angles are taken from the ORIGINAL press, not from the last event, so a
        slow drag and a fast one covering the same distance end in the same
        place. Accumulating per-event deltas makes the globe's speed depend on
        how many motion events the machine happened to deliver.
        """
        if self._drag is None or self._face.get() != "globe":
            return
        x0, y0, spin0, tilt0 = self._drag
        self._spin = (spin0 - (ev.x - x0) * 0.011) % (2.0 * math.pi)
        # Stop short of the poles: past vertical the globe appears to reverse,
        # which reads as a bug rather than as a rotation.
        self._tilt = max(-1.25, min(1.25, tilt0 + (ev.y - y0) * 0.009))
        self._queue_globe()

    def _globe_release(self, _ev):
        self._drag = None
        self._canvas.configure(cursor="")

    def _queue_globe(self):
        """Coalesce redraws to one per frame.

        Motion events arrive far faster than a 60 ms render, and drawing one
        per event builds a backlog that keeps rendering after the mouse has
        stopped. One pending redraw at a time means the globe always ends up
        where the cursor actually is.
        Timings from the development machine, 2026-08-31; nothing re-measures
        them. [estimate]
        """
        if self._globe_pending:
            return
        self._globe_pending = True
        self.after(16, self._draw_queued_globe)

    def _draw_queued_globe(self):
        self._globe_pending = False
        if self._face.get() == "globe":
            self._repreview()

    def _spin_globe(self):
        """Turn the globe a fifth of a turn. Also switches to it from a face.

        A sixth of a turn would put the same meridian back under the cursor
        every six presses, which reads as the button not working.
        """
        if self._face.get() != "globe":
            self._face.set("globe")
        else:
            self._spin = (self._spin + 1.257) % (2.0 * math.pi)
        self._repreview()

    def _load_mat_cube(self, folder):
        """The six material maps at preview size, or None.

        Only the RED channel matters -- material is red, biome green, ore blue,
        and getting that order wrong is how a planet grows nothing at all. See
        the header of terrain/gen_mat.py.
        """
        cube = {}
        for face in G.FACES:
            path = os.path.join(folder, face + "_mat.png")
            if not os.path.exists(path):
                return None
            try:
                a = M.read_png_rgb(path)
            except Exception:
                return None
            r = a[..., 0].astype(np.float32)
            n = r.shape[0]
            k = max(1, n // GLOBE_FACE_RES)
            res = n // k
            # NEAREST, not mean. Averaging band values invents bands that do not
            # exist -- halfway between 10 and 40 is 25, which is nothing.
            cube[face] = r[:res * k:k, :res * k:k]
        return cube

    def _load_ore_cube(self, folder):
        """Read the BLUE ore channel from generated *_mat.png maps at preview size."""
        cube = {}
        for face in G.FACES:
            path = os.path.join(folder, face + "_mat.png")
            if not os.path.exists(path):
                return None
            try:
                a = M.read_png_rgb(path)
            except Exception:
                return None
            b = a[..., 2].astype(np.float32)
            n = b.shape[0]
            k = max(1, n // GLOBE_FACE_RES)
            res = n // k
            cube[face] = b[:res * k:k, :res * k:k]
        return cube

    def _load_cube(self):
        """The six faces and their slopes, downsampled once and kept.

        THIS PATH IS NOT CURRENTLY REACHABLE, AND SAYING SO IS THE POINT.
        Generation hands the arrays over directly and self._faces is only ever
        assigned in the same breath as self._cube, so the cache test above
        always hits. It is kept for the folder-from-an-earlier-session feature
        this program does not have yet; it is not load-bearing today.

        AND IT IS NOT FORTY SECONDS. This used to say six faces cost about half
        a minute to decode, that the threads were therefore decorative, and
        that the window was starved for the duration. All three followed from a
        measurement of a reader that does not run on this program's own files:
        read_png16 takes a vectorised path whenever every filter byte is 0 or
        2, which is exactly what write_png16 emits, and a 2048 face decodes in
        about 0.05 s. gen_mat's own comment says "well under a second" and was
        the accurate one all along.
        Timings from the development machine, 2026-08-31; nothing re-measures
        them. [estimate]

        Loaded in parallel and cached on the folder path regardless, so a spin
        re-renders from arrays and never touches the disk twice.
        """
        if self._cube_for == self._faces and self._cube:
            return self._cube, self._slopes

        cube, slopes = {}, {}
        lock = threading.Lock()

        def one(face):
            path = os.path.join(self._faces, face + ".png")
            if not os.path.exists(path):
                return
            h = M.read_png16(path).astype(np.float32) / 65535.0
            n = h.shape[0]
            k = max(1, n // GLOBE_FACE_RES)
            r = n // k
            h = h[:r * k, :r * k].reshape(r, k, r, k).mean(axis=(1, 3))
            gy, gx = np.gradient(h)
            sl = np.degrees(np.arctan(
                np.hypot(gx, gy) * (self._span * 2.0 * h.shape[0] / np.pi)))
            with lock:
                cube[face] = h
                slopes[face] = sl.astype(np.float32)

        # in_parallel, not a pool: this is the forty-second call, and a pool
        # here is what kept the process alive after the window closed.
        in_parallel(one, G.FACES)

        self._cube, self._slopes, self._cube_for = cube, slopes, self._faces
        return cube, slopes

    # ------------------------------------------------------------------
    #  The picture is the settings. Keeping it that way.
    # ------------------------------------------------------------------

    def _settings_changed(self, *_a):
        """
        A control that changes the world has moved.

        TWO THINGS HAPPEN, AND THE ORDER MATTERS. First, everything on screen
        that describes a world stops claiming to describe THIS one -- instantly,
        because the claim is false the moment the control moves and staying
        true for a fifth of a second is not a defence. Then a rebuild is
        scheduled.

        THIS DID NOT USED TO EXIST AT ALL. Slider had an on_change hook and not
        one call site ever passed it, so dragging Hill max from 0.12 to 0.30
        left the globe exactly as it was, showing the previous world, with the
        sliders describing a different one and nothing on screen to say so. The
        worst of them was "Preview sea level", whose entire stated purpose is
        to change the preview.

        HOW MANY CONTROLS THAT IS is not written down here on purpose: a count
        in a comment goes stale the first time somebody adds a slider.
        regress/planetlab_smoke.py drives every one of them and fails if any
        change to the world goes unnoticed, which is the fact worth having.
        """
        self._report_is_stale = True
        self._mark_stale()
        if self._preview_after is not None:
            try:
                self.after_cancel(self._preview_after)
            except Exception:
                pass
        self._preview_after = self.after(PREVIEW_IDLE_MS, self._rebuild_preview)

    # WHICH SETTINGS DESCRIBE THE WORLD, as opposed to describing this run.
    #
    # Everything _read_settings returns is needed to DO a run; not all of it
    # says anything about the world that comes out. Writing the same world to a
    # different folder is still the same world, so the output folder is not
    # here -- a stale banner that appeared because you browsed somewhere else
    # would be noise, and noise is how a warning stops being read.
    #
    # The C# PlanetLab draws the same line in Settings.SameWorldAs, for the
    # same reason, and the two lists should stay in step.
    NOT_THE_WORLD = ("out",)

    def _world_of(self, cfg):
        """The part of a settings snapshot that describes the world itself."""
        return dict((k, v) for k, v in cfg.items()
                    if k not in self.NOT_THE_WORLD)

    def _output_only_changed(self, *_a):
        """
        A control that changes what gets WRITTEN but not what it looks like.

        The definition snippet is the only one: ticking it adds a file to the
        folder. Nothing to rebuild and nothing to redraw, but the report
        describes a folder that no longer matches, so it goes stale.
        """
        self._report_is_stale = True
        self._mark_stale()

    def _render_only_changed(self, *_a):
        """
        A control that changes the OUTPUT but not the TERRAIN has moved.

        Sea level is normally render-only, EXCEPT when river carving, inland
        lakes, polar ice caps, or karst/dry relief are active — then sea level
        sets outlets and climate zones, so moving it triggers a rebuild.
        """
        if ((hasattr(self, "_rivers") and self._rivers.get() > 1e-6) or
                (hasattr(self, "_lake_basins") and self._lake_basins.get() > 1e-6) or
                (hasattr(self, "_ice_caps") and self._ice_caps.get() > 1e-6) or
                (hasattr(self, "_karst") and self._karst.get() > 1e-6) or
                (hasattr(self, "_dry_relief") and self._dry_relief.get() > 1e-6)):
            self._settings_changed()
            return
        self._report_is_stale = True
        self._mark_stale()
        self._overlay_data.pop("climate", None)
        self._overlay_data.pop("rivers", None)
        self._overlay_data.pop("lakes", None)
        self._overlay_data.pop("ice", None)
        self._repreview()

    def _mark_stale(self):
        """
        Say, on screen, that the numbers describe different settings.

        THE SLOPE REPORT IS THE DANGEROUS ONE. It ends with a verdict -- the
        literal words "inside the envelope Keen's own planets set" -- and that
        verdict was left standing when a slider moved. Drag Hill max from 0.12
        to 0.30, which the slider allows, and the screen still said the world
        was landable for a span two and a half times larger. That is the single
        number this whole program exists to produce, describing settings that
        are no longer in the widgets.

        Slope is not resolution independent either, so the honest thing is not
        to recompute it for the preview -- one world measures p99 33.6 degrees
        at 48 samples per face and 42.7 at 512. Preview numbers would be a
        second lie standing in for the first. It says the settings have not
        been measured, and that is all it says.
        Measured once, on maps or a build this replaced; no harness reproduces
        it. [estimate]
        """
        try:
            if self._stale_banner:
                return
            self._report.configure(state="normal")
            self._report.insert(
                "1.0",
                "  THESE SETTINGS HAVE NOT BEEN MEASURED. The numbers below "
                "describe the last world that was generated, not the one the "
                "controls now describe. Press Generate to measure this one.\n\n",
                "stale")
            self._report.configure(state="disabled")
            self._stale_banner = True
            self._status.configure(text="settings changed since the last Generate")
        except Exception:
            pass

    def _clear_stale(self):
        """The report describes the settings again. Take the banner off."""
        self._report_is_stale = False
        self._stale_banner = False

    def _preview_cfg(self):
        """The current settings, at preview resolution and nothing else different."""
        cfg = self._read_settings()
        try:
            cfg["seed"] = int(cfg["seed"])
        except (TypeError, ValueError):
            cfg["seed"] = 0
        return cfg

    def _rebuild_preview(self):
        """
        Build the world the controls now describe, coarsely, and show it.

        THE ONLY DIFFERENCE BETWEEN THIS AND THE OUTPUT IS SAMPLING. The same
        build_field and the same pipeline.shape_face, with the same nine
        settings; only `res` differs, and the caption says so. shape_face was
        pulled out of write_faces for exactly this -- a second copy of the
        curve, floor and terrace arithmetic would drift from the file the first
        time one of them was edited.
        """
        self._preview_after = None
        cfg = self._preview_cfg()
        self._preview_seq += 1
        # ONE BUILDER AND A ONE-DEEP SLOT, exactly like the renderer below it,
        # and for the same reason. Starting a thread per request meant a run of
        # changes left a dozen builds racing each other on a machine that is
        # probably also running the game -- all but one of them destined to be
        # thrown away at the end for being out of date. Only the newest request
        # matters, so it replaces whatever was waiting.
        with self._build_lock:
            self._build_slot = (self._preview_seq, cfg)
        self._build_wake.set()

    def _build_loop(self):
        """Take the newest build request and run it, forever. Daemon."""
        while True:
            self._build_wake.wait()
            self._build_wake.clear()
            with self._build_lock:
                item, self._build_slot = self._build_slot, None
            if item is not None:
                self._preview_build(item[0], item[1])

    def _preview_build(self, seq, cfg):
        """
        Build the world up the ladder, showing each rung. Worker thread only.

        COARSE FIRST, AND EVERY RUNG IS THE SAME WORLD. Each one runs the same
        build_field and the same pipeline.shape_faces with the same settings;
        only the sampling differs, which is the identical promise the render
        ladder makes one level up. So the globe gains detail and never becomes
        a different planet.

        The sequence is checked before and after every expensive step. A
        control moved halfway up the ladder abandons the rest of it, which is
        what stops a run of changes queueing minutes of work.
        """
        try:
            if cfg["archetype"] not in G.ARCHETYPES:
                return
            fn = G.ARCHETYPES[cfg["archetype"]]
            span = cfg["span"]

            for res in BUILD_LADDER:
                if seq != self._preview_seq:
                    return
                faces, rng = PL.build_field(fn, cfg["seed"], res,
                                            cfg["rough"], cfg["rough_freq"])
                if seq != self._preview_seq:
                    return
                cube = PL.shape_faces(
                    faces, rng,
                    etopo5=cfg.get("etopo5", False),
                    mountain_relief=cfg.get("mountain_relief", 0.0),
                    folded_strata=cfg.get("folded_strata", 0.0),
                    karst=cfg.get("karst", 0.0),
                    dry_relief=cfg.get("dry_relief", 0.0),
                    river_carving=cfg.get("river_carving", 0.0),
                    lake_basins=cfg.get("lake_basins", 0.0),
                    ice_caps=cfg.get("ice_caps", 0.0),
                    sea=cfg["sea"],
                    seed=cfg["seed"],
                    hill_span=span,
                    curve=cfg["curve"], floor_level=cfg["floor"],
                    floor_keep=cfg["keep"], terrace_steps=cfg["terraces"],
                    terrace_soft=cfg["terrace_soft"])
                cube = {f: a.astype(np.float32) for f, a in cube.items()}
                slopes = {}
                for f, a in cube.items():
                    gy, gx = np.gradient(a)
                    slopes[f] = np.degrees(np.arctan(
                        np.hypot(gx, gy) * (span * 2.0 * a.shape[0] / np.pi)
                    )).astype(np.float32)
                if seq != self._preview_seq:
                    return
                self._post(lambda c=cube, s=slopes, r=res:
                           self._preview_ready(seq, cfg, c, s, r))
        except Exception:
            LOG.crash("building the live preview")
            tb = traceback.format_exc()
            self._post(lambda: self._say("preview failed:\n" + tb, append=True))

    def _preview_ready(self, seq, cfg, cube, slopes, res):
        """Adopt the freshly built world as what the picture is of. UI thread."""
        if seq != self._preview_seq:
            return
        self._cube = cube
        self._slopes = slopes
        self._span = cfg["span"]
        self._cube_for = None          # not from a folder
        self._faces = self._faces or "(preview)"
        # THE COLOURS. A preview has no material maps -- painting those needs
        # gen_mat over full-resolution files -- so it falls back to the
        # elevation ramp, and _shown records that so the caption can say it
        # rather than letting a green ramp be mistaken for grassland.
        self._matcube = None
        self._overlay_data = {}
        self._shown = {"cfg": cfg, "res": res, "materials": False,
                       "written": False}
        self._repreview()

    def _repreview(self):
        """Decide what to draw here; draw it somewhere else.

        WHY THIS IS NOT ONE FUNCTION ANY MORE. It used to render on the UI
        thread, so for the length of a render the window was frozen -- no
        redraw, no cursor, nothing. That was survivable when a globe cost about
        60 ms and stopped being survivable when the light rig arrived. The
        pixels now go to a worker and only the finished image comes back.
        Timings from the development machine, 2026-08-31; nothing re-measures
        them. [estimate]

        EVERY TK READ HAPPENS IN THIS FUNCTION, on the UI thread, and the
        results travel to the worker in a plain dict. Reading a tkinter
        variable from another thread is undefined behaviour that usually works,
        which is the worst kind there is.
        """
        if not self._faces:
            return

        globe = self._face.get() == "globe"
        path = os.path.join(self._faces, self._face.get() + ".png")
        if not globe and not os.path.exists(path):
            return

        shown = self._shown or {}
        # THE PALETTE FOLLOWS THE PICTURE, NOT THE COMBOBOX. This used to read
        # self._world.get() live, so opening the archetype box to read a
        # description and then nudging the globe recoloured the world you had
        # generated with a different archetype's material table -- confidently,
        # with no fallback and nothing on screen to say so, because the two
        # tables happen to share their band keys.
        world_for_colour = (shown.get("cfg") or {}).get("archetype") \
            or self._world.get()
        job = {
            "globe": globe,
            "path": path,
            "sea": self._sea.get(),
            "span": self._span,
            "spin": self._spin,
            "tilt": self._tilt,
            "compare": bool(self._compare.get()) and bool(self._prev),
            "overlay": self._overlay.get(),
            "overlay_data": dict(self._overlay_data),
            "world": world_for_colour,
            "prev": self._prev,
            "prev_label": self._prev_label,
            "mats": self._matcube,
            "shown": shown,
            "out_res": self._res.get(),
        }
        self._render_seq += 1
        with self._render_lock:
            self._render_slot = (self._render_seq, job)
        self._render_wake.set()

    def _render_loop(self):
        """Take the newest job and draw it, forever. Daemon, so exit is free."""
        while True:
            self._render_wake.wait()
            self._render_wake.clear()
            with self._render_lock:
                item, self._render_slot = self._render_slot, None
            if item is not None:
                self._render_job(item[0], item[1])

    def _ensure_overlay_data(self, cube, job):
        """Lazily compute and cache climate/hydrology/ore overlay masks on the render thread."""
        ov_name = job.get("overlay") or "surface"
        ov = job.get("overlay_data")
        if ov is None:
            ov = {}
            job["overlay_data"] = ov
        if ov_name in ("surface", "slope"):
            return ov

        r = next(iter(cube.values())).shape[0]
        cfg = (job.get("shown") or {}).get("cfg") or {}

        if ov_name in ("climate", "hydrology") and "climate" not in ov:
            from terrain import climate as CL
            ov["climate"] = CL.compute_climate(
                cube, hill_span=job["span"], sea=job["sea"],
                climate_res=min(64, r))

        if ov_name == "hydrology":
            if "rivers" not in ov or "lakes" not in ov:
                from terrain import rivers as RV
                rv, lk = RV.compute_hydrology_masks(
                    cube, sea=job["sea"], climate=ov["climate"],
                    plan_res=min(64, r))
                ov["rivers"] = rv
                ov["lakes"] = lk
            ice_str = float(cfg.get("ice_caps", 0.0) or 0.0)
            if ice_str > 1e-6 and "ice" not in ov:
                from terrain import cryosphere as CR
                ic, _ = CR.compute_ice_mask(
                    cube, strength=ice_str, hill_span=job["span"],
                    sea=job["sea"], climate=ov["climate"], plan_res=min(48, r))
                ov["ice"] = ic

        if ov_name == "ore" and "ore" not in ov:
            arch = job.get("world") or "Continental"
            seed = int(cfg.get("seed", 20260827) or 20260827)
            spec = self._ore_spec(cfg) if cfg else None
            ore_res = 96
            ore_cube = {}
            for face in G.FACES:
                rgb = np.zeros((ore_res, ore_res, 3), dtype=np.uint8)
                rng = np.random.default_rng(seed + G.FACES.index(face) * 7919)
                try:
                    M._paint_ore(rgb, arch, rng, spec)
                except Exception:
                    pass
                ore_cube[face] = rgb[:, :, 2].astype(np.float32)
            ov["ore"] = ore_cube

        # Share back to UI cache so subsequent drag frames are instant
        self._overlay_data.update(ov)
        return ov

    def _render_job(self, seq, job):
        """
        The pixels. Runs on a worker and touches no widget.

        THE GLOBE IS DRAWN FOUR TIMES, COARSE TO EXACT, and each pass replaces
        the last on screen. The first lands in about seven milliseconds, which
        is what makes dragging feel attached to the mouse; the exact one costs
        about a hundred and forty and arrives when you stop moving.

        Every pass is the SAME picture sampled more finely -- proven, not
        asserted: regress/planetlab_ladder.py renders all four and checks that
        each agrees with the exact one, pixel for pixel, at every point it
        samples. So refining sharpens the globe and never changes it.

        A pass is thrown away rather than shown if anything has asked for a
        newer frame in the meantime, so a drag costs the coarse pass and
        nothing else.
        """
        try:
            if job["globe"]:
                cube, slopes = self._load_cube()
                if not cube:
                    return
                if job["compare"]:
                    # Two 176 px globes are already cheap; laddering them would
                    # cost more in bookkeeping than it saves in pixels.
                    png = compare_png(
                        (cube, slopes, job["span"]),
                        (job["prev"]["cube"], job["prev"]["slopes"],
                         job["prev"]["span"]),
                        sea=job["sea"], spin=job["spin"], tilt=job["tilt"],
                        size=204)
                    self._post(lambda: self._show_preview(seq, job, png))
                    return

                ov_name = job.get("overlay") or "surface"
                ov_data = self._ensure_overlay_data(cube, job)
                bands = matcolors.BAND_COLOURS.get(job["world"])
                for step in RENDER_LADDER:
                    if seq != self._render_seq:
                        return              # overtaken: this frame is history
                    png = globe_png(
                        cube, slopes, job["span"], size=400, sea=job["sea"],
                        spin=job["spin"], tilt=job["tilt"], mats=job["mats"],
                        band_colours=bands, step=step,
                        overlay=ov_name, overlay_data=ov_data)
                    if seq != self._render_seq:
                        return
                    self._post(lambda p=png: self._show_preview(seq, job, p))
                return
            else:
                png = hillshade_png(M.read_png16(job["path"]), job["span"],
                                    size=400, sea=job["sea"])
        except Exception:
            tb = traceback.format_exc()
            self._post(lambda: self._say("preview failed:\n" + tb, append=True))
            return
        self._post(lambda: self._show_preview(seq, job, png))

    def _post(self, fn):
        """Run fn on the UI thread.

        Wrapped because a worker's exceptions go into a Future nobody reads,
        and a Future nobody reads is a window that goes black and says nothing.
        after() itself can raise here -- it needs the main thread to be sitting
        in mainloop(), which it is in the running program but is not while the
        window is closing. Printing is the last resort, but a line on stderr
        beats losing the only account of what went wrong.
        """
        try:
            self.after(0, fn)
        except Exception:
            sys.stderr.write("preview could not reach the window:\n" +
                             traceback.format_exc())

    def _show_preview(self, seq, job, png):
        """Put the finished image on the canvas. UI thread only.

        STALE FRAMES ARE DROPPED. A drag can ask for a new globe while the last
        one is still drawing, and an older frame landing after a newer one is
        how a globe ends up lagging a quarter turn behind the cursor and never
        catching up. The sequence number is the whole guard.
        """
        if seq != self._render_seq:
            return
        try:
            import base64
            self._preview = tk.PhotoImage(data=base64.b64encode(png))
            self._canvas.delete("all")
            cx = max(220, self._canvas.winfo_width() // 2)
            self._canvas.create_image(cx, 0, image=self._preview, anchor="n")
            below = self._preview.height() + 8

            if job["globe"] and job["compare"]:
                for x, text in ((cx - 108, job["prev"]["label"] or "the one before"),
                                (cx + 108, job["prev_label"] or "this one")):
                    self._canvas.create_text(
                        x, below, text=text, fill=UI.TEXT,
                        font=(UI.FONT_MONO, 8), width=204, justify="center")
                self._canvas.create_text(
                    cx, below + 26,
                    text="older left, newer right   \u00b7   "
                         "elevation ramp, not the game's materials",
                    fill=UI.MUTED, font=(UI.FONT_MONO, 8), width=424,
                    justify="center")
            else:
                self._caption(job, below, cx)
        except Exception:
            self._say("preview failed:\n" + traceback.format_exc(), append=True)

    def _caption(self, job, below, cx=220):
        """
        Say what this picture is, every time it is drawn.

        A PICTURE THAT DOES NOT SAY HOW FINELY IT WAS SAMPLED invites you to
        read detail into it that the written world may not have -- and, worse,
        to read the ABSENCE of detail as smooth ground. The live preview is 48
        samples per face against an output of 512 or 2048, which is a factor of
        forty in area, so this is not a footnote.

        IT ALSO SAYS WHEN THE COLOURS ARE INVENTED. The globe paints from the
        game's own Far3Color values when a world has been generated and its
        material maps painted. A live preview has none, so it falls back to an
        elevation ramp -- which the ramp's own comment warns "will paint green
        on a world whose material table is nothing but rock and ice". Green
        that means height, unlabelled beside green that means grass, is the
        same class of lie as a stale number.
        """
        shown = job.get("shown") or {}
        if not shown:
            return
        bits = []
        res = shown.get("res")
        try:
            out = int(job.get("out_res") or 0)
        except (TypeError, ValueError):
            out = 0
        # SHORT ENOUGH FOR ONE LINE. At Consolas 8 in a 372-pixel box that is
        # about sixty characters; the first wording ran to two and orphaned
        # "at * materials" on the second, which is how a caption stops being
        # read at all.
        if res and out and res < out:
            bits.append("preview %d/face, writes %d" % (res, out))
        elif res:
            bits.append("%d/face, as written" % res)
        ov_name = job.get("overlay") or "surface"
        if ov_name != "surface" and job.get("globe"):
            bits.append("%s overlay" % ov_name)
        else:
            bits.append("materials" if shown.get("materials")
                        else "elevation ramp, not materials")
        # WHAT THE PICTURE IS, AND NOTHING ELSE. No interaction hints and no
        # repetition of the standing label above the view: about forty-six
        # characters fit on one line here, and a caption that wraps orphans its
        # last word and stops being read.
        self._canvas.create_text(
            cx, below, text="   \u00b7   ".join(bits),
            fill=UI.MUTED, font=(UI.FONT_MONO, 8), width=424, justify="center")


def _mods_dir():
    """
    Where Space Engineers looks for local mods, if it is installed here.

    A mod folder dropped in there appears in the in-game mod list by folder
    name, with no publishing and no Steam involvement. That is the shortest
    path from "I made a world" to "I am standing on it", and it is why this is
    looked up rather than asked for.
    """
    home = os.path.expanduser("~")
    for c in (os.path.join(os.environ.get("APPDATA", ""), "SpaceEngineers", "Mods")
              if os.environ.get("APPDATA") else None,
              os.path.join(home, "AppData", "Roaming", "SpaceEngineers", "Mods"),
              os.path.join(home, ".local", "share", "SpaceEngineers", "Mods")):
        if c and os.path.isdir(c):
            return c
    return None


def _default_outdir():
    """
    Where a world lands when you have not said otherwise.

    NOT NEXT TO THE PROGRAM, which is where it used to be and which was wrong
    twice over. PlanetLab ships inside the mod folder, and a mod folder is
    published wholesale: a world at 2048 is about 35 MB, and the old default
    put it three directories inside the thing you upload.
    Arithmetic on the values beside it rather than an observation; nothing
    recomputes it. [estimate]

    NOT Data/PlanetDataFiles EITHER, tempting as that is. The default world
    NAME is the archetype's own name, so a default that wrote there would make
    "press Generate twice" a way to silently replace a shipped world's terrain
    in every save that uses it. Generated maps have to be copied in
    deliberately, and MANUAL.txt section 10 is that deliberate step.
    """
    home = os.path.expanduser("~")
    docs = os.path.join(home, "Documents")
    return os.path.join(docs if os.path.isdir(docs) else home, "PlanetLab worlds")


def _sbc_path():
    here = os.path.dirname(os.path.abspath(__file__))
    for c in (os.environ.get("PROCSYS_SBC"),
              os.path.join(here, "Data", "ProcSys_PlanetGenerators.sbc"),
              os.path.join(here, os.pardir, "Data", "ProcSys_PlanetGenerators.sbc")):
        if c and os.path.exists(c):
            return os.path.abspath(c)
    return os.path.join(here, "Data", "ProcSys_PlanetGenerators.sbc")


def main():
    """
    NOTHING GETS TO DIE QUIETLY, AND NOTHING GETS TO DIE WITHOUT A FILE.

    Python prints an unhandled exception to stderr, and this program is
    normally launched by double-clicking PlanetLab.cmd, where stderr is a
    console window that closes with the process. Both hooks are installed
    before the window exists, because a failure while BUILDING the window is
    exactly the kind this is for -- and threading's hook is separate from the
    interpreter's, which matters here because generation and rendering both
    live on worker threads.
    """
    UI.enable_dpi_awareness()
    LOG.start("planetlab.py, the window")
    LOG.install_excepthook()
    LOG.info("starting")
    try:
        app = PlanetLab()
    except Exception:
        LOG.crash("building the window")
        raise
    try:
        app.mainloop()
        LOG.info("closed normally")
    except Exception:
        LOG.crash("running the window")
        raise


if __name__ == "__main__":
    main()
