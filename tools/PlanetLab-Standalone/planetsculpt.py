"""
PLANETSCULPT -- carve a Procedural Systems world by hand.

    python planetsculpt.py                  (or double-click PlanetSculpt.cmd)

WHAT IT IS

A sculpting tool for the six heightmaps a Space Engineers planet is made of.
Eleven brushes, nine tip shapes, non-destructive layers, and seven kinds of
erosion you can paint one stroke at a time. It reads and writes the same folder
of six PNGs that PlanetLab generates, so the two are two ends of one pipeline:
PlanetLab makes a world, PlanetSculpt puts a hand on it.

THE ONE IDEA IT IS BUILT ON

A brush never learns which face it is on.

Every brush here is a function of the ANGLE from the point you clicked -- and,
for a shaped tip, of a position in a frame built from that direction. Nothing
in the falloff reads a face index or a distance in (u, v). That is the whole
reason strokes can cross a cube edge or sit on a corner where three faces meet
without leaving a mark, and it is measured rather than asserted: sculpt_check
puts a stroke on a corner and reads the seam at 1.000 against 11.5 for the
obvious face-at-a-time version of the same brush.

A seam is an artistic choice or it is a bug. This tool exists so it can be the
first one.

WHAT IT NEEDS

Python 3 and numpy. Nothing else -- no Pillow, no scipy, no installer, exactly
like PlanetLab, and for the same reason: anything a subscriber has to install
is something that will stop them using it.

    pip install numpy

THE SAME PROGRAM EXISTS IN C#

The C# PlanetSculpt is faster -- it can start a fresh render on every mouse
movement where this one refreshes only the patch a dab touched. It is not
better. The two share regress/sculpt_agree.py, which draws the same world in
both and compares them: 50 tip comparisons agree to 1.6e-13 and the seven
erosions to 1.1e-14 relative. If they ever disagree, that check fails.

This one ships inside the mod so every subscriber has it. That is the point.

HOW IT FEELS, HONESTLY

Measured, one dab aimed at a cube corner, which is the three-face worst case:

    512 per face      6 ms      comfortable
    1024 per face    29 ms      fine
    2048 per face   153 ms      chunky; the C# build is the one for this size
    [checked: sculpt_bench]

and one globe, coarse rung to exact: 16, 35, 52, 127 ms.
[checked: sculpt_bench]

SO 2048 IS SAID OUT LOUD RATHER THAN QUIETLY TOLERATED. The brush tests every
texel of every face it can reach against the cap -- there is no spatial index,
on purpose, and brush.py's own opening argues that decision at length. C# eats
that; python does not. Sculpt at 512 or 1024 here and it is a real tool. At
2048 it still works and you will not enjoy it.

Those numbers are from one machine on 2026-09-02. regress/sculpt_bench.py
re-takes all of them wherever you run it, which is the only reason to believe
any of them. [checked: sculpt_bench]
"""
import math
import os
import sys
import threading
import time
import traceback

# NO __pycache__, EVER. The same rule as planetlab.py, for the same reason:
# this folder ships inside the mod and a mod folder is published wholesale, so
# bytecode compiled for one machine's interpreter would go out to every
# subscriber on the next update.
sys.dont_write_bytecode = True

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

try:
    import tkinter as tk
    from tkinter import ttk, filedialog, messagebox
except ImportError:
    sys.stderr.write("PlanetSculpt needs tkinter, which ships with "
                     "python.org's Windows and macOS builds. "
                     "On Linux: apt install python3-tk\n")
    raise

try:
    import numpy as np
except ImportError:
    sys.stderr.write("PlanetSculpt needs numpy:  pip install numpy\n")
    raise

# EVERYTHING DRAWN HERE IS DRAWN BY PlanetLab'S OWN RENDERER.
#
# Not a copy of it, and not a simpler one written for a sculpting window. The
# globe, the lighting, the elevation ramp, the sea shelf, the red over 75
# degrees, the PNG writer and the refinement ladder are all imported. Two
# programs that draw the same planet differently is how a user learns not to
# trust either picture -- and this tool's entire job is to be believed about
# what a stroke did.
import planetlab as PL
import water as WATER
import matcolors                                                    # noqa: F401
import ui_modern as UI
from terrain import gen_mat as M
from terrain import gen_planet_maps as G
from terrain.slope import texel_factor

from sculpt import brush as B
from sculpt import erosion as E
from sculpt import tips as T

BG, PANEL, FIELD, INK, DIM, ACCENT = (PL.BG, PL.PANEL, PL.FIELD,
                                      PL.INK, PL.DIM, PL.ACCENT)
WARN = PL.WARN
FACES = B.FACES

# The globe samples a decimated copy of the world, exactly as PlanetLab does.
# A 420 px disc cannot show more than this, and every extra texel is paid for
# on every repaint.
GLOBE_FACE_RES = PL.GLOBE_FACE_RES

# The disc, in pixels. Bigger is a nicer picture and a slower drag; measured on
# the development machine, a full-quality repaint is 94 ms at 320, 149 ms at
# 420 and 235 ms at 520. 420 is the largest that still lands inside a fifth of
# a second, which is roughly where a picture stops feeling attached to the
# mouse. Timings from the development machine, 2026-09-02; sculpt_bench.py
# re-takes them. [estimate]
GLOBE_PX = 420

# HOW A DRAG STAYS ATTACHED TO THE MOUSE.
#
# PlanetLab waits for the controls to be still before it rebuilds, because
# there a control change means rebuilding the world. Here the world already
# exists and only the camera or a patch of terrain moved, so there is nothing
# to wait for -- it renders immediately, coarse first. Step 8 is a 53 by 53
# grid and lands in a couple of milliseconds; the ladder sharpens to exact if
# you stop moving.
#
# The rungs are PlanetLab's own RENDER_LADDER, not a second list, so the two
# windows cannot end up refining differently.
LADDER = PL.RENDER_LADDER

# While the mouse is down, only the coarse rungs run. Finishing a full-quality
# render mid-drag would spend a tenth of a second on a picture that is already
# out of date, and the drag would stutter once per dab. The exact pass runs on
# mouse-up.
DRAG_LADDER = (8, 4)

TOOLS = ["raise", "lower", "smooth", "flatten",
         "thermal", "hydraulic", "aeolian", "coastal",
         "glacial", "karst", "slump"]

# WHAT EACH ONE IS FOR, IN ONE LINE, ON SCREEN. Seven erosion buttons with no
# explanation is a menu nobody can choose from, and "erosion" is precisely the
# word that makes seven different processes sound like one setting.
TOOL_NOTE = {
    "raise":     "Push the ground out along its own normal.",
    "lower":     "Pull it in. The same brush, negative.",
    "smooth":    "Pull each texel towards its true neighbours, across faces.",
    "flatten":   "Pull the footprint towards one height, weighted by area.",
    "thermal":   "Scree. Anything over the angle of repose slides downhill.",
    "hydraulic": "Rivers. Cuts by flow and slope, deposits where flow slows.",
    "aeolian":   "Wind. Lifts the windward side, drops it in the lee.",
    "coastal":   "Waves. Cuts a notch at sea level and fills the shallows.",
    "glacial":   "Ice. Grinds a V-shaped valley towards a U-shaped floor.",
    "karst":     "Limestone. Sinks pits where water already collects.",
    "slump":     "One landslide. Over the trigger angle, it lets go at once.",
}

# Every tip except `stamp`, which needs an image to stamp and has no meaning
# from a dropdown. It is in the engine and reachable from a script.
TIP_ORDER = ["round", "square", "diamond", "chisel", "ring", "star",
             "crescent", "speckle"]

TIP_NOTE = {
    "round":    "The plain one. Weight depends on angle and nothing else.",
    "square":   "A square in the brush's own frame. Square on a cube corner too.",
    "diamond":  "A square turned 45 degrees. Good for ridges that meet.",
    "chisel":   "Long and narrow. Aspect sets how long. Cuts terraces.",
    "ring":     "An annulus. Crater rims, calderas, impact walls.",
    "star":     "Points radiating out. Erosion fans, splash patterns.",
    "crescent": "A bitten disc. Barchan dunes, cirques, blowouts.",
    "speckle":  "Value noise inside the disc. Breaks up a stroke's edge.",
}

# EVERY SLIDER, ONCE.
#
# THIS IS A TABLE AND NOT EIGHT CONSTRUCTOR CALLS BECAUSE THE MANUAL READS IT.
# PLANETSCULPT.txt ships in this folder and documents every control by name,
# range, default and note; written by hand it would be correct on the day it
# was written and wrong on the first day somebody widened a slider. So the
# manual is generated from here, and a range that moves moves in the manual
# too, without anybody remembering.
#
# The order is the order they appear on screen, because the manual walks them
# in the order a reader sees them.
#
#   name: (low, high, default, format, note)
SLIDERS = {
    "radius": (0.01, 0.40, 0.09, "%.3f",
               "In radians on the sphere, not pixels. A brush measured in "
               "screen pixels would cover more ground near the limb than at "
               "the centre."),
    "hardness": (0.5, 6.0, 2.0, "%.2f",
                 "How fast the weight falls off from the centre. Low is a "
                 "soft airbrush, high is nearly a cookie cutter."),
    "strength": (0.05, 1.50, 0.50, "%.2f",
                 "How much one dab does. The erosion brushes also answer to "
                 "the ground: the same stroke does far more on a steep face "
                 "than on a flat one, and a drag lays a dab every quarter "
                 "radius, so a stroke does much more than a click. Start low."),
    "twist": (-180.0, 180.0, 0.0, "%.0f",
              "Turns a shaped tip in its own frame. Also the wind direction "
              "for the aeolian brush. No effect on a round tip."),
    "aspect": (1.0, 8.0, 1.0, "%.2f",
               "How long a shaped tip is against how wide. A chisel at 4 is "
               "four times longer than it is thick."),
    "repose": (20.0, 60.0, 34.0, "%.0f",
               "The angle loose material stands at, in degrees. Thermal and "
               "slump shave the ground back to it; slump lets go at "
               "repose + 18."),
    "sea level": (0.0, 1.0, 0.0, "%.3f",
                  "Normalised height, the same scale PlanetLab uses. Above "
                  "zero it draws a shoreline, feeds the coastal brush, and "
                  "writes a Data/WaterConfig.xml on save for Water Mod. It "
                  "adds no dependency: without Water Mod that file is simply "
                  "never read."),
    "layer strength": (-2.0, 2.0, 1.0, "%.2f",
                       "Fades the whole selected layer without touching what "
                       "is in it. Negative inverts it."),
}

# The order they are built in, which is the order the manual walks them.
SLIDER_ORDER = ["radius", "hardness", "strength", "twist", "aspect", "repose",
                "sea level", "layer strength"]

# Which of them belong to the tool rather than to the world or to a layer.
# Only used to group them in the manual.
TOOL_SLIDERS = ["radius", "hardness", "strength", "twist", "aspect", "repose"]



# ---------------------------------------------------------------------------
#  The picture
# ---------------------------------------------------------------------------

class Preview(object):
    """The decimated cube the globe is drawn from, kept up to date in patches.

    THIS CLASS IS THE WHOLE PERFORMANCE ARGUMENT, so it is worth being precise
    about what it avoids. The world is up to 2048 per face: twenty-five million
    texels over six faces. The globe samples a 256 copy. Re-decimating the
    whole thing after every dab is about seventy milliseconds of pure waste,
    because a dab of radius 0.08 at 2048 touches roughly forty thousand texels
    -- about a six-hundredth of the world.

    So a dab reports the boxes it dirtied and only those boxes are recomputed,
    which is the same thing Globe.RefreshBox does in the C# build.

    THE SLOPE HALO IS NOT AN OPTIMISATION DETAIL, IT IS A CORRECTNESS ONE.
    Slope is a gradient, so the slope of a texel depends on its neighbours. A
    box recomputed without a one-texel margin gets a wrong gradient all the way
    around its own border -- a rectangle of false red, outlining every stroke,
    in the exact colour that means "you cannot land here". The box is grown by
    one before the gradient and the grown ring is thrown away after.
    """

    def __init__(self, flat, span, target=GLOBE_FACE_RES):
        self.span = float(span)
        self.res = flat["front"].shape[0]
        self.k = max(1, self.res // target)
        self.n = self.res // self.k
        self.cube = {}
        self.slopes = {}
        for f in FACES:
            self.cube[f] = self._decimate(flat[f])
        for f in FACES:
            self.slopes[f] = self._slope(self.cube[f])


    def _decimate(self, a):
        k, n = self.k, self.n
        a = a[:n * k, :n * k]
        return a.reshape(n, k, n, k).mean(axis=(1, 3)).astype(np.float32)

    def _slope(self, h):
        """Ground angle per texel, in degrees.

        THE RESOLUTION IS self.n AND NOT h.shape[0], AND THAT COST AN HOUR.
        texel_factor converts a per-texel height step into a slope, and it
        needs to know how many texels span the face -- because a texel of a
        192-across face covers a different arc than a texel of a 2048 one.
        Reading it off the array works for a whole face and is silently wrong
        for the slices refresh_box hands in: a five-row slice was being told
        the world was five texels across, and reported slopes off by 45
        degrees. Heights matched to the last bit the whole time, which is why
        it read as a shading fault rather than an arithmetic one.
        """
        gy, gx = np.gradient(h.astype(np.float64))
        return np.degrees(np.arctan(
            np.hypot(gx, gy) * texel_factor(self.span, self.n)
        )).astype(np.float32)

    def refresh_box(self, stack, face, r0, c0, r1, c1):
        """Redraw the decimated cube where a dab landed. Full-res coordinates.

        IT TAKES THE STACK AND NOT A FLATTENED CUBE, and that is the point of
        the whole class. Handing it `stack.flatten()` was the obvious shape and
        it threw the saving away: the caller then paid twenty-five million
        texels of layer arithmetic to hand over the forty thousand this reads.
        Stack.flatten_box does the same sum over the rectangle instead.
        """
        k, n = self.k, self.n
        # To decimated blocks, outward.
        br0 = max(0, r0 // k)
        bc0 = max(0, c0 // k)
        br1 = min(n, (r1 + k - 1) // k)
        bc1 = min(n, (c1 + k - 1) // k)
        if br1 <= br0 or bc1 <= bc0:
            return

        blk = stack.flatten_box(face, br0 * k, bc0 * k, br1 * k, bc1 * k)
        blk = blk.reshape(br1 - br0, k, bc1 - bc0, k).mean(axis=(1, 3))
        self.cube[face][br0:br1, bc0:bc1] = blk.astype(np.float32)

        # THE SLOPE BOX IS ONE WIDER THAN THE HEIGHT BOX, AND THEN THE
        # GRADIENT'S BOX IS ONE WIDER AGAIN. Two different rings, for two
        # different reasons, and conflating them is a bug that got as far as
        # the smoke test reading 35 degrees of drift with the heights matching
        # to the last bit.
        #
        # The FIRST ring exists because slope is a property of a neighbourhood,
        # not of a texel. Changing a texel changes the slope of the texels
        # AROUND it too, so the box whose slope must be rewritten is one wider
        # than the box whose height changed. Rewriting only the height box
        # leaves a stale outline one texel thick around every stroke -- in the
        # colour that means "you cannot land here".
        #
        # The SECOND ring exists because np.gradient falls back to a one-sided
        # difference at the edge of whatever array it is handed. To write a
        # correct central difference at the edge of the first ring, it has to
        # be computed on a slice one wider still, and that outer ring thrown
        # away. At a real face edge there is nothing wider, and a one-sided
        # difference there is exactly what a full-face gradient would give.
        sr0, sc0 = max(0, br0 - 1), max(0, bc0 - 1)
        sr1, sc1 = min(n, br1 + 1), min(n, bc1 + 1)
        gr0, gc0 = max(0, sr0 - 1), max(0, sc0 - 1)
        gr1, gc1 = min(n, sr1 + 1), min(n, sc1 + 1)
        sl = self._slope(self.cube[face][gr0:gr1, gc0:gc1])
        kr0, kc0 = sr0 - gr0, sc0 - gc0
        self.slopes[face][sr0:sr1, sc0:sc1] = \
            sl[kr0:kr0 + (sr1 - sr0), kc0:kc0 + (sc1 - sc0)]


# ---------------------------------------------------------------------------
#  The window
# ---------------------------------------------------------------------------

class PlanetSculpt(tk.Tk):
    """PlanetSculpt: the window.

    THE SAME DESIGN DECISIONS AS PlanetLab, DELIBERATELY. Same palette, same
    Slider widget with its value printed beside it, same scrolling side panel,
    same rule that only the UI thread touches a widget, same refinement ladder,
    same "no dependency you have to install". Two tools that came out of one
    project should feel like one tool.

    THE THREE MOUSE BUTTONS, WHICH IS THE ONE THING TO READ BEFORE STARTING.
    Left sculpts. Right (or middle) spins the globe. The wheel resizes the
    brush. That split is not arbitrary: a tool where the same gesture might
    rotate the world or might carve it is a tool people are afraid to touch,
    and there is no pixel-level undo here -- undo is a stack of layers.
    """

    def __init__(self, open_folder=None):
        tk.Tk.__init__(self)
        self.title("PlanetSculpt Studio")
        self.configure(bg=UI.BG)
        self.geometry("1220x820")
        self.minsize(1040, 680)
        PL.apply_style(self)
        UI.apply_modern_ttk(self)

        # ---- world
        self._res = 512
        self._span = 0.15
        self._name = "untitled"
        self._loaded_from = ""
        self._stack = None
        self._layer = None
        self._prev = None

        # ---- camera
        self._spin = 0.0
        self._tilt = 0.35
        self._spin_from = None

        # ---- render plumbing
        self._seq = 0
        self._busy = False
        self._painting = False
        self._last_dab = None
        self._photo = None

        self._new_world()
        self._build()
        UI.enable_dark_titlebar(self)
        self._render()
        self._warm()

        if open_folder:
            try:
                self._load_folder(open_folder)
            except Exception as exc:
                self._say("Could not open it: %s" % exc)

    def _warm(self):
        """Build the direction caches before the first click needs them.

        MEASURED, AND THE MEASUREMENT IS WHY IT DOES WHAT IT DOES. The first
        dab of a session took 169 ms against 11 ms for every one after it --
        a program that feels broken for exactly one stroke, which is the stroke
        where somebody decides whether the tool works. sculpt_bench prints the
        cold and the warm dab side by side, so this stays honest wherever it
        runs. [checked: sculpt_bench]

        THE OBVIOUS FIX WAS NOT ENOUGH, AND THAT IS THE INTERESTING PART.
        brush.dirs caches the unit direction of every texel of a face, so
        filling that cache looked like the whole answer. Filling it cost 120 ms
        and the first dab afterwards was still 68 ms; it took four dabs to
        settle to 5 ms [checked: sculpt_bench]:

            stroke 68.3   add 3.1   flatten 68.7 ms
            stroke 57.7   add 2.4   flatten 12.4 ms
            stroke 13.0   add 2.4   flatten  3.8 ms
            stroke  5.2   add 1.5   flatten  3.3 ms
            [checked: sculpt_bench]

        The cache was not the cost. Most of it is the first touch of arrays
        this size -- the allocator asking the operating system for pages it has
        never had. Nothing warms that except doing the work, so this does the
        work: one real stroke and one real flatten, thrown away.

        It runs on a worker so the window is up first, and it costs nothing if
        the user is slower than it is, which they will be.
        """
        res = self._res
        stack = self._stack

        def work():
            try:
                for f in FACES:
                    B.dirs(f, res)
                B.area_weight(res)
                # A REAL DAB'S WORTH OF ALLOCATION, ON NOBODY'S LAYER. stroke
                # returns six res-by-res arrays and flatten builds six more;
                # neither is written anywhere, so the world cannot be changed
                # by warming up. Aimed at a cube corner because that is the
                # three-face case, the most any dab will ask for.
                c = np.array([1.0, 1.0, 1.0])
                B.stroke(c / np.linalg.norm(c), 0.09, res, 2.0)
                stack.flatten()
            except Exception:
                pass                    # a cache that did not warm is not a fault

        threading.Thread(target=work, daemon=True).start()

    # ------------------------------------------------------------ the world

    def _new_world(self):
        """A featureless ball to start on.

        NOT AN EMPTY WINDOW AND NOT A GENERATED WORLD. An empty window makes
        you guess what the program does; generating one here would make
        PlanetSculpt a second copy of PlanetLab, which is exactly what it is
        not. A smooth sphere is the honest starting point for a tool whose
        subject is what you do to it, and Open is one button away.
        """
        base = dict((f, np.full((self._res, self._res), 0.5)) for f in FACES)
        self._stack = B.Stack(base, self._span, 0.0)
        self._layer = self._stack.new_layer("hand 1")
        self._prev = Preview(self._stack.flatten(), self._span)
        self._name = "untitled"
        self._loaded_from = ""

    def _load_folder(self, folder):
        faces = {}
        for f in FACES:
            p = os.path.join(folder, f + ".png")
            if not os.path.exists(p):
                raise IOError(
                    "no %s.png in that folder. PlanetSculpt reads the six face "
                    "maps a Space Engineers planet ships: front, back, left, "
                    "right, up and down." % f)
            faces[f] = M.read_png16(p).astype(np.float64) / 65535.0

        res = faces["front"].shape[0]
        for f in FACES:
            if faces[f].shape[0] != res:
                raise IOError(
                    "the six faces are not all the same size (%s is %d, front "
                    "is %d)." % (f, faces[f].shape[0], res))

        sea = self._stack.sea if self._stack else 0.0
        self._res = res
        self._stack = B.Stack(faces, self._span, sea)
        self._layer = self._stack.new_layer("hand 1")
        self._prev = Preview(self._stack.flatten(), self._span)
        self._name = os.path.basename(os.path.normpath(folder)) or "untitled"
        self._loaded_from = folder
        self._sync_layers()
        self._say("Loaded %s at %d per face." % (self._name, res))
        if res >= 2048:
            self._say("At %d a dab takes a moment. The C# PlanetSculpt is the "
                      "one for this size; this build is comfortable at 512 "
                      "and 1024." % res, append=True)
        self._render()
        self._warm()

    def _save_folder(self, folder):
        if not os.path.isdir(folder):
            os.makedirs(folder)
        flat = self._stack.flatten()
        for f in FACES:
            # CLAMPED, NOT WRAPPED. A stroke can push a texel past the top of
            # the range, and 16-bit wraparound turns a mountain into a pit --
            # one texel deep, one texel wide, and the game meshes it as a spike
            # you can stand inside.
            a = np.clip(flat[f], 0.0, 1.0)
            G.write_png16(os.path.join(folder, f + ".png"),
                          (a * 65535.0 + 0.5).astype(np.uint16))

        wrote_water = False
        if self._stack.sea > 0.0:
            # WATER MOD SUPPORT, THE SAME WAY PlanetLab DOES IT AND FOR THE
            # SAME REASON. A sea level slider that only moves a shoreline in
            # the preview is a lie: the game floods a planet only if some mod
            # in the world carries a Data/WaterConfig.xml naming that planet's
            # generator.
            #
            # AND IT CREATES NO DEPENDENCY, which is the standing rule here.
            # Water Mod finds the file by scanning, so without Water Mod
            # installed this is an unread XML file; the game itself only parses
            # *.sbc out of Data/, so it cannot collide with a definition
            # either. Nothing is added to metadata.mod.
            hmin, hmax = -self._span / 3.0, self._span * 2.0 / 3.0
            WATER.write(folder, self._name, self._stack.sea,
                        hmin, hmax, "Continental")
            wrote_water = True

        self._say("Wrote six faces%s to %s"
                  % (" and Data/WaterConfig.xml" if wrote_water else "",
                     folder))

    # ------------------------------------------------------------ the chrome

    def _build(self):
        outer = tk.Frame(self, bg=UI.BG, padx=14, pady=14)
        outer.pack(fill="both", expand=True)

        # ---- Left 3D Sculpt Stage ----------------------------------------
        left_stage = tk.Frame(outer, bg=UI.CANVAS_BG, highlightbackground=UI.BORDER,
                              highlightthickness=1, padx=8, pady=8)
        left_stage.pack(side="left", fill="both", expand=True, padx=(0, 12))

        self._canvas = tk.Canvas(left_stage, bg=UI.CANVAS_BG, highlightthickness=0, bd=0)
        self._canvas.pack(fill="both", expand=True)
        self._canvas.bind("<ButtonPress-1>", self._press)
        self._canvas.bind("<B1-Motion>", self._drag)
        self._canvas.bind("<ButtonRelease-1>", self._release)
        for b in (2, 3):
            self._canvas.bind("<ButtonPress-%d>" % b, self._spin_press)
            self._canvas.bind("<B%d-Motion>" % b, self._spin_drag)
        self._canvas.bind("<MouseWheel>", self._wheel)
        self._canvas.bind("<Button-4>", self._wheel)
        self._canvas.bind("<Button-5>", self._wheel)

        status_bar = tk.Frame(left_stage, bg=UI.SURFACE, padx=10, pady=6)
        status_bar.pack(fill="x", pady=(8, 0))
        self._status = tk.Label(
            status_bar,
            text="Left drag sculpts   ·   Right drag spins   ·   Wheel resizes brush",
            bg=UI.SURFACE, fg=UI.MUTED, font=(UI.FONT_UI, 8))
        self._status.pack(anchor="w")

        # ---- Right Obsidian Inspector Dock -------------------------------
        right_card = tk.Frame(outer, bg=UI.SURFACE, highlightbackground=UI.BORDER,
                              highlightthickness=1, padx=14, pady=14, width=348)
        right_card.pack(side="right", fill="y")
        right_card.pack_propagate(False)

        brand = tk.Frame(right_card, bg=UI.SURFACE)
        brand.pack(fill="x", pady=(0, 4))
        tk.Label(brand, text="PLANETSCULPT", bg=UI.SURFACE, fg=UI.TEXT,
                 font=(UI.FONT_UI, 14, "bold")).pack(side="left")
        tk.Label(brand, text="2026", bg=UI.ACCENT_DIM, fg=UI.ACCENT,
                 font=(UI.FONT_MONO, 8, "bold"), padx=6, pady=2).pack(side="left", padx=(8, 0), pady=(2, 0))
        tk.Label(right_card, text="a brush never learns which face it is on",
                 bg=UI.SURFACE, fg=UI.MUTED, font=(UI.FONT_UI, 8)).pack(anchor="w", pady=(0, 10))
        tk.Frame(right_card, bg=UI.BORDER, height=1).pack(fill="x", pady=(0, 8))

        panel = PL.Scrollable(right_card, width=316)
        panel.pack(fill="both", expand=True)
        body = panel.body

        self._head(body, "the world")
        row = tk.Frame(body, bg=UI.SURFACE)
        row.pack(fill="x", pady=(0, 6))
        UI.PillButton(row, text="Open", command=self._on_open,
                      variant="secondary", height=30, bg=UI.SURFACE).pack(
            side="left", expand=True, fill="x", padx=(0, 4))
        UI.PillButton(row, text="Save", command=self._on_save,
                      variant="primary", height=30, bg=UI.SURFACE).pack(
            side="left", expand=True, fill="x", padx=(4, 0))
        UI.PillButton(body, text="New smooth ball", command=self._on_new,
                      variant="ghost", height=28, bg=UI.SURFACE).pack(fill="x", pady=(0, 4))
        self._world_lbl = tk.Label(body, text="", bg=UI.SURFACE, fg=UI.MUTED,
                                   font=(UI.FONT_MONO, 8), wraplength=286, justify="left")
        self._world_lbl.pack(anchor="w", pady=(4, 0))

        self._head(body, "the tool")
        self._tool = tk.StringVar(value="raise")
        cb = ttk.Combobox(body, textvariable=self._tool, values=TOOLS,
                          state="readonly")
        cb.pack(fill="x")
        cb.bind("<<ComboboxSelected>>", lambda e: self._tool_changed())
        self._tool_lbl = tk.Label(body, text=TOOL_NOTE["raise"], bg=UI.SURFACE,
                                  fg=UI.MUTED, font=(UI.FONT_UI, 8),
                                  wraplength=286, justify="left")
        self._tool_lbl.pack(anchor="w", pady=(4, 8))

        self._tip = tk.StringVar(value="round")
        cbt = ttk.Combobox(body, textvariable=self._tip, values=TIP_ORDER,
                           state="readonly")
        cbt.pack(fill="x")
        cbt.bind("<<ComboboxSelected>>", lambda e: self._tip_changed())
        self._tip_lbl = tk.Label(body, text=TIP_NOTE["round"], bg=UI.SURFACE,
                                 fg=UI.MUTED, font=(UI.FONT_UI, 8),
                                 wraplength=286, justify="left")
        self._tip_lbl.pack(anchor="w", pady=(4, 8))

        self._radius = PL.Slider(body, "radius", *SLIDERS["radius"])
        self._radius.pack(fill="x", pady=(0, 6))

        self._hardness = PL.Slider(body, "hardness", *SLIDERS["hardness"])
        self._hardness.pack(fill="x", pady=(0, 6))

        self._strength = PL.Slider(body, "strength", *SLIDERS["strength"])
        self._strength.pack(fill="x", pady=(0, 6))

        self._twist = PL.Slider(body, "twist", *SLIDERS["twist"])
        self._twist.pack(fill="x", pady=(0, 6))

        self._aspect = PL.Slider(body, "aspect", *SLIDERS["aspect"])
        self._aspect.pack(fill="x", pady=(0, 6))

        self._repose = PL.Slider(body, "repose", *SLIDERS["repose"])
        self._repose.pack(fill="x", pady=(0, 6))

        self._head(body, "the water")
        self._sea = PL.Slider(body, "sea level", *SLIDERS["sea level"], on_change=self._sea_changed)
        self._sea.pack(fill="x", pady=(0, 6))

        self._head(body, "layers")
        tk.Label(body,
                 text="Layers are the undo. Each holds its own offsets over "
                      "the world underneath, so the base survives and a layer "
                      "can be faded, hidden or thrown away whole.",
                 bg=UI.SURFACE, fg=UI.MUTED, font=(UI.FONT_UI, 8),
                 wraplength=286, justify="left").pack(anchor="w", pady=(0, 6))

        self._layer_list = tk.Listbox(
            body, height=6, bg=UI.FIELD, fg=UI.TEXT, highlightthickness=1,
            highlightbackground=UI.BORDER, selectbackground=UI.ACCENT_DIM,
            selectforeground=UI.ACCENT, borderwidth=0, activestyle="none",
            font=(UI.FONT_MONO, 9))
        self._layer_list.pack(fill="x")
        self._layer_list.bind("<<ListboxSelect>>",
                              lambda e: self._layer_picked())

        row = tk.Frame(body, bg=UI.SURFACE)
        row.pack(fill="x", pady=(6, 4))
        UI.PillButton(row, text="Add", command=self._on_add_layer,
                      variant="secondary", height=26, bg=UI.SURFACE).pack(
            side="left", expand=True, fill="x", padx=(0, 3))
        UI.PillButton(row, text="Clear", command=self._on_clear_layer,
                      variant="ghost", height=26, bg=UI.SURFACE).pack(
            side="left", expand=True, fill="x", padx=3)
        UI.PillButton(row, text="Delete", command=self._on_del_layer,
                      variant="ghost", height=26, bg=UI.SURFACE).pack(
            side="left", expand=True, fill="x", padx=(3, 0))

        self._layer_strength = PL.Slider(
            body, "layer strength", *SLIDERS["layer strength"],
            on_change=self._layer_strength_changed)
        self._layer_strength.pack(fill="x", pady=(4, 6))

        self._visible = tk.BooleanVar(value=True)
        UI.ToggleSwitch(body, "Layer visible", self._visible,
                        command=self._layer_visible_changed, bg=UI.SURFACE).pack(
            fill="x", pady=(0, 6))

        self._head(body, "the picture")
        self._steep = tk.BooleanVar(value=True)
        UI.ToggleSwitch(body, "Mark ground over 75° slope", self._steep,
                        command=self._render, bg=UI.SURFACE).pack(fill="x", pady=(0, 4))
        tk.Label(body,
                 text="The same red PlanetLab uses, measured from slope at "
                      "the world's own vertical scale. Two shipped worlds "
                      "went out with ground nobody could land on because "
                      "nothing measured an angle.",
                 bg=UI.SURFACE, fg=UI.MUTED, font=(UI.FONT_UI, 8),
                 wraplength=286, justify="left").pack(anchor="w", pady=(2, 8))

        self._log = tk.Text(body, height=7, bg=UI.CARD, fg=UI.MUTED, wrap="word",
                            highlightthickness=1, highlightbackground=UI.BORDER,
                            borderwidth=0, padx=8, pady=6,
                            font=(UI.FONT_MONO, 8))
        self._log.pack(fill="x", pady=(4, 10))

        self._sync_layers()
        self._sync_world_label()

    def _head(self, parent, text):
        tk.Frame(parent, bg=UI.BORDER, height=1).pack(fill="x", pady=(10, 6))
        tk.Label(parent, text=text.upper(), bg=UI.SURFACE, fg=UI.MUTED,
                 font=(UI.FONT_UI, 8, "bold")).pack(anchor="w", pady=(0, 6))

    def _say(self, text, append=False):
        if not append:
            self._log.delete("1.0", "end")
        self._log.insert("end", text.rstrip() + "\n")
        self._log.see("end")

    def _sync_world_label(self):
        self._world_lbl.configure(
            text="%s  ·  %d per face  ·  span %.3f"
                 % (self._name, self._res, self._span))

    # ------------------------------------------------------------- the tool

    def _tool_changed(self):
        self._tool_lbl.configure(text=TOOL_NOTE[self._tool.get()])

    def _tip_changed(self):
        self._tip_lbl.configure(text=TIP_NOTE[self._tip.get()])

    def _sea_changed(self):
        if self._stack is not None:
            self._stack.sea = self._sea.get()
            self._render()

    def _current_tip(self):
        """None means the round path, which is not round_() in disguise.

        weights() keeps a separate branch for the plain brush because routing
        it through the tip frame would cost two dot products and an atan2 per
        texel on the most common brush there is. Returning None here is what
        selects it, so "round with aspect 1" has to mean None or the default
        brush would quietly become the slow one.
        """
        tip = self._tip.get()
        if tip == "round" and abs(self._aspect.get() - 1.0) < 1e-9:
            return None
        return tip

    def _tip_args(self):
        tip = self._tip.get()
        if tip in ("square", "diamond", "chisel", "round"):
            return {"aspect": self._aspect.get()}
        return {}

    def _camera_up(self):
        """Which way is up on screen, so a shaped tip is aimed where it looks.

        A square brush whose orientation came from the world axes would spin
        under the cursor as the globe turns -- the same complaint as a tip
        aligned to face rows, one level up. The camera's up is what a person
        means by up, and it comes out of pick_dir's own rotation rather than a
        second copy of it: two points one pixel apart vertically, subtracted.
        """
        half = GLOBE_PX / 2.0
        a = PL.pick_dir(GLOBE_PX, self._spin, self._tilt, half, half)
        b = PL.pick_dir(GLOBE_PX, self._spin, self._tilt, half, half - 8.0)
        if a is None or b is None:
            return None
        up = b - a
        n = float(np.linalg.norm(up))
        return up / n if n > 1e-9 else None

    def _dab(self, centre):
        """One dab, and the boxes of the preview it dirtied."""
        st, lay = self._stack, self._layer
        r = self._radius.get()
        hard = self._hardness.get()
        amt = self._strength.get()
        tip = self._current_tip()
        args = self._tip_args()
        up = self._camera_up()
        twist = math.radians(self._twist.get())
        repose = self._repose.get()
        tool = self._tool.get()

        # The footprint is computed once here rather than inside each brush, so
        # the boxes reported below are the boxes the brush actually used.
        w = B.stroke(centre, r, self._res, hard, tip=tip, up=up,
                     twist=twist, tip_args=args)

        # WHAT THE STRENGTH SLIDER MEANS, PER FAMILY OF TOOL.
        #
        # raise and lower have always been scaled by 0.05: the slider is a
        # feel, and the engine takes a height. The erosion brushes were passed
        # the slider RAW, and that was wrong by more than an order of
        # magnitude. Measured, one dab at amount 1.0 aimed at the same point of
        # Highland at 512:
        #
        #     thermal 0.017   hydraulic 0.383   aeolian 0.464   coastal 0.002
        #     glacial 0.023   karst 0.056       slump 0.046
        #
        # against a world one unit tall. At the slider's default of 0.5, one
        # click of the hydraulic brush moved a fifth of the height range.
        #
        # THERE IS NO PER-BRUSH TABLE HERE AND THAT IS A DELIBERATE REFUSAL. It
        # was the obvious fix and the measurement killed it: the same seven
        # brushes on worlds.rough instead of Highland come out at thermal
        # 0.003, hydraulic 0.254, slump 0.000 -- slump does nothing at all
        # there, because no ground on that world is over its trigger angle. A
        # scale factor fitted to one world is off by a factor of five on the
        # next and by everything on the third. These brushes respond to the
        # GROUND, and no constant can normalise that away; a table pretending
        # otherwise would be a number with nothing behind it.
        #
        # So one honest factor for the whole family, chosen so the default
        # slider is a visible change rather than a demolition, and a note on
        # the slider that says the rest out loud.
        amt = amt * (0.15 if tool in E.BRUSHES else 1.0)

        kw = dict(hardness=hard, tip=tip, up=up, twist=twist, tip_args=args)
        if tool == "raise":
            lay.add(w, amt * 0.05)
        elif tool == "lower":
            lay.add(w, -amt * 0.05)
        elif tool == "smooth":
            B.smooth(st, lay, centre, r, amt, **kw)
        elif tool == "flatten":
            B.flatten_brush(st, lay, centre, r, amt, **kw)
        elif tool == "thermal":
            E.thermal(st, lay, centre, r, amt, repose=repose, **kw)
        elif tool == "hydraulic":
            E.hydraulic(st, lay, centre, r, amt, **kw)
        elif tool == "aeolian":
            E.aeolian(st, lay, centre, r, amt, **kw)
        elif tool == "coastal":
            E.coastal(st, lay, centre, r, amt, **kw)
        elif tool == "glacial":
            E.glacial(st, lay, centre, r, amt, **kw)
        elif tool == "karst":
            E.karst(st, lay, centre, r, amt, **kw)
        elif tool == "slump":
            E.slump(st, lay, centre, r, amt, repose=repose,
                    trigger=repose + 18.0, **kw)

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
            # A TRANSFERRING BRUSH LANDS MATERIAL OUTSIDE ITS OWN FOOTPRINT.
            # Thermal, hydraulic and the rest move what they take to a
            # neighbouring texel, which can be one step past the edge of the
            # mask. Refreshing exactly the mask would leave a one-texel rim of
            # stale preview around every erosion stroke -- faint, and exactly
            # the sort of thing that reads as a rendering artefact rather than
            # a bug.
            self._prev.refresh_box(st, f, max(0, r0 - 1), max(0, c0 - 1),
                                   min(self._res, r1 + 1),
                                   min(self._res, c1 + 1))

    # ------------------------------------------------------------ the mouse

    def _centre_at(self, ev):
        x0, y0 = self._disc_origin()
        return PL.pick_dir(GLOBE_PX, self._spin, self._tilt,
                           ev.x - x0, ev.y - y0)

    def _disc_origin(self):
        w = max(1, self._canvas.winfo_width())
        h = max(1, self._canvas.winfo_height())
        return (w - GLOBE_PX) // 2, (h - GLOBE_PX) // 2

    def _press(self, ev):
        c = self._centre_at(ev)
        if c is None:
            return
        self._painting = True
        self._last_dab = c
        self._dab(c)
        self._render(drag=True)

    def _drag(self, ev):
        if not self._painting:
            return
        c = self._centre_at(ev)
        if c is None:
            return
        # DABS ALONG THE PATH, NOT ONE PER MOUSE EVENT. Tk delivers motion
        # events at whatever rate it feels like, so a fast drag would otherwise
        # leave a dotted line of separate dabs. path() walks the great circle
        # between the last centre and this one at a fixed angular spacing, so
        # a stroke is the same stroke whether it was drawn fast or slow.
        spacing = max(self._radius.get() * 0.25, 0.004)
        for c2 in B.path(self._last_dab, c, spacing):
            self._dab(c2)
        self._last_dab = c
        self._render(drag=True)

    def _release(self, _ev):
        if not self._painting:
            return
        self._painting = False
        self._last_dab = None
        self._render()

    def _spin_press(self, ev):
        self._spin_from = (ev.x, ev.y, self._spin, self._tilt)

    def _spin_drag(self, ev):
        if self._spin_from is None:
            return
        x0, y0, s0, t0 = self._spin_from
        self._spin = s0 + (ev.x - x0) * 0.008
        self._tilt = max(-1.4, min(1.4, t0 + (ev.y - y0) * 0.006))
        self._render(drag=True)

    def _wheel(self, ev):
        if getattr(ev, "num", 0) == 4:
            k = 1.1
        elif getattr(ev, "num", 0) == 5:
            k = 1 / 1.1
        else:
            k = 1.1 if ev.delta > 0 else 1 / 1.1
        self._radius.set(max(0.01, min(0.40, self._radius.get() * k)))

    # ----------------------------------------------------------- the layers

    def _sync_layers(self):
        self._layer_list.delete(0, "end")
        for lay in self._stack.layers:
            mark = " " if lay.visible else "-"
            self._layer_list.insert(
                "end", "%s %-14s x%.2f" % (mark, lay.name[:14], lay.strength))
        if self._layer in self._stack.layers:
            i = self._stack.layers.index(self._layer)
            self._layer_list.selection_clear(0, "end")
            self._layer_list.selection_set(i)

    def _layer_picked(self):
        sel = self._layer_list.curselection()
        if not sel:
            return
        self._layer = self._stack.layers[sel[0]]
        self._layer_strength.set(self._layer.strength)
        self._visible.set(self._layer.visible)

    def _layer_strength_changed(self):
        if self._layer is None:
            return
        self._layer.strength = self._layer_strength.get()
        self._sync_layers()
        self._reprev()

    def _layer_visible_changed(self):
        if self._layer is None:
            return
        self._layer.visible = bool(self._visible.get())
        self._sync_layers()
        self._reprev()

    def _on_add_layer(self):
        self._layer = self._stack.new_layer("hand %d"
                                            % (len(self._stack.layers) + 1))
        self._layer_strength.set(1.0)
        self._visible.set(True)
        self._sync_layers()

    def _on_clear_layer(self):
        if self._layer is None:
            return
        for f in FACES:
            self._layer.faces[f][:] = 0.0
        self._reprev()
        self._say("Cleared %s." % self._layer.name)

    def _on_del_layer(self):
        if self._layer is None or len(self._stack.layers) <= 1:
            self._say("The last layer stays. Clear it instead.")
            return
        self._stack.layers.remove(self._layer)
        self._layer = self._stack.layers[-1]
        self._layer_strength.set(self._layer.strength)
        self._visible.set(self._layer.visible)
        self._sync_layers()
        self._reprev()

    def _reprev(self):
        """A whole-world preview rebuild, for the changes that are not local.

        Fading a layer, hiding one or deleting one changes every texel it ever
        touched, and those are scattered across the cube with no box to name.
        This is the slow path on purpose: it is the price of the operations
        that are rare, so the one that is not -- a dab -- can stay cheap.
        """
        self._prev = Preview(self._stack.flatten(), self._span)
        self._render()

    # -------------------------------------------------------------- drawing

    def _render(self, drag=False):
        """Draw the globe, coarse first, on a worker thread.

        THE SEQUENCE NUMBER IS THE WHOLE GUARD AGAINST A LAGGING PICTURE. A
        drag asks for a new frame while the last one is still drawing, and an
        older frame landing after a newer one is how a globe ends up a quarter
        turn behind the cursor and never catches up. Every frame carries the
        sequence it was asked at and is thrown away if it is not the current
        one.
        """
        self._seq += 1
        seq = self._seq
        cube = dict(self._prev.cube)
        slopes = dict(self._prev.slopes)
        span = self._span
        sea = self._sea.get() if self._sea.get() > 0 else None
        spin, tilt = self._spin, self._tilt
        steep = bool(self._steep.get())
        ladder = DRAG_LADDER if drag else LADDER

        def work():
            try:
                for step in ladder:
                    if seq != self._seq:
                        return
                    png = PL.globe_png(cube, slopes if steep else _flat(slopes),
                                       span, size=GLOBE_PX, sea=sea,
                                       spin=spin, tilt=tilt, step=step)
                    if seq != self._seq:
                        return
                    self._post(lambda p=png: self._show(seq, p))
            except Exception:
                tb = traceback.format_exc()
                self._post(lambda: self._say("draw failed:\n" + tb))

        threading.Thread(target=work, daemon=True).start()

    def _post(self, fn):
        try:
            self.after(0, fn)
        except Exception:
            sys.stderr.write("the picture could not reach the window:\n"
                             + traceback.format_exc())

    def _show(self, seq, png):
        if seq != self._seq:
            return
        try:
            import base64
            self._photo = tk.PhotoImage(data=base64.b64encode(png))
            self._canvas.delete("all")
            x0, y0 = self._disc_origin()
            self._canvas.create_image(x0, y0, image=self._photo, anchor="nw")
        except Exception:
            self._say("the picture failed:\n" + traceback.format_exc())

    # -------------------------------------------------------------- buttons

    def _on_new(self):
        if not messagebox.askokcancel(
                "New world",
                "This throws away everything, including every layer. "
                "There is no undo for it."):
            return
        self._res = 512
        self._new_world()
        self._sync_layers()
        self._sync_world_label()
        self._say("A smooth ball at 512 per face.")
        self._render()
        self._warm()

    def _on_open(self):
        d = filedialog.askdirectory(
            title="A folder of six face PNGs",
            initialdir=self._loaded_from or _default_dir())
        if not d:
            return
        try:
            self._load_folder(d)
            self._sync_world_label()
        except Exception as exc:
            messagebox.showerror("Could not open it", str(exc))

    def _on_save(self):
        d = filedialog.askdirectory(
            title="Where the six faces go",
            initialdir=self._loaded_from or _default_dir())
        if not d:
            return
        try:
            self._save_folder(d)
        except Exception as exc:
            messagebox.showerror("Could not save it", str(exc))


def _flat(slopes):
    """A slope cube of zeroes, for when the steep marker is off.

    Passing zeroes rather than adding a branch inside the renderer: globe_rgb
    is PlanetLab's and this program does not get to grow a second code path
    through it. Nothing is over 75 degrees in an array of zeroes, so the red
    never fires and the picture is otherwise identical.
    """
    return dict((f, np.zeros_like(a)) for f, a in slopes.items())


def _default_dir():
    for p in (os.path.join(os.path.expanduser("~"), "Documents"),
              os.path.expanduser("~")):
        if os.path.isdir(p):
            return p
    return "."


def main():
    UI.enable_dpi_awareness()
    folder = sys.argv[1] if len(sys.argv) > 1 else None
    PlanetSculpt(folder).mainloop()


if __name__ == "__main__":
    main()
