"""
How steep is the ground, and is that a world anybody can land on?

THE MEASUREMENT

Slope per texel is independent of planet diameter: the height span scales with
the radius and so does the arc length per pixel, so the radius cancels.

    slope = atan( |grad h| * hill_span * 2 * resolution / pi )

hill_span is HillParams Max minus Min from the planet's definition. It is the
one number you have to get right: it converts a normalised heightmap into real
ground angles, and a map measured against the wrong span tells you nothing.

THE ENVELOPE comes from Keen's own eight planets, measured the same way, over
all six faces of each: [checked: claims_envelope]

    p99      32.2 to 66.1 degrees
    p99.9    48.1 to 82.2 degrees
    over 75  never more than 0.2487% of the surface, which is Pertam
    Re-measured from Keen's own files by [checked: claims_envelope]

THOSE ARE NOT THE NUMBERS THIS FILE USED TO GIVE. It said 28 to 64, 39 to 76
and 0.113%, in five other places as well, and nothing in the tree produced any
of them -- they were a measurement somebody took once with a script that is no
longer here. regress/claims_envelope.py now takes that measurement from Keen's
own PlanetGeneratorDefinitions.sbc and PlanetDataFiles every time it runs, and
it could not reproduce the old figures under any reading: not over six faces,
not over front faces alone, and not at any hill span or fin angle in the range
those files work in. The old ones are recorded in that harness rather than
deleted, because a number that changed for reasons nobody can reconstruct is
worth more as a warning than as a gap.
Both the replacement figures and the finding that the old ones cannot be
reproduced come from [checked: claims_envelope]

A world outside it is not automatically wrong. Spire is a stone forest and is
meant to be steep. It is a world somebody has to look at and argue for, which
is exactly what did not happen the first time: two of the shipped worlds had
ground nobody could land on and every other check passed, because a picture of
a sphere cannot show a cliff and nothing measured an angle.

AND STEEPNESS IS NOT THE GATE. THIS FILE USED TO IMPLY THAT IT WAS.

Everything above was measured and is worth printing, but the project settled
some time ago that failing a world on steepness alone was the wrong call: it
throws away good worlds, because a stone forest is SUPPOSED to be vertical.
What actually reads as cheap is a wall ONE TEXEL WIDE -- a knife edge with
nothing behind it, or a slot too narrow to land in -- and that is a different
measurement. newworlds/check_slope.py says so in as many words and gates the
release on fins instead.

PlanetLab did not know that. It printed "OUTSIDE the envelope" as a flat
verdict on a number the project does not fail on, and it never measured a fin
at all -- so it was strict about the thing that does not matter and silent
about the thing that does. A world could be comfortably inside this envelope
and covered in knife edges, which is precisely how the two unlandable worlds
got out.

THE CENTRAL DIFFERENCE CANNOT SEE A FIN. np.gradient at texel i is
(h[i+1] - h[i-1]) / 2, so a fin that rises for one texel and falls again has
equal neighbours and reports as flat ground. Fins need their own one-sided
pass, which is what fins() below is.
"""
import os

import numpy as np

from . import gen_planet_maps as g
from . import gen_mat

# THE TOP OF KEEN'S OWN RANGE, so that "steeper than any of Keen's eight" is a
# true sentence when PlanetLab says it. These were 64.0, 76.0 and 0.113, which
# excluded three of Keen's own planets: Moon reaches p99 66.1, Pertam reaches
# p99.9 82.2 and puts 0.2487% of itself over 75 degrees. A world at p99 65 was
# being told it was steeper than anything Keen ships, which was false.
# [checked: claims_envelope]
P99_HI, P999_HI, OVER75_HI = 66.1, 82.2, 0.2487

# THE ACTUAL GATE, IN PER CENT -- fins() returns 100 * fraction and verdict()
# compares against this directly, so 0.030 means 0.030%, not 3%.
# The units and the headroom are asserted by [checked: claims_envelope]
#
# Keen's worst map for one-texel walls is Pertam at 0.0079% over its six faces,
# so this allows 3.8 times the worst terrain Keen themselves ship.
# [checked: claims_envelope]
#
# IT USED TO SAY IT ALLOWED HALF AGAIN, over a Pertam figure of 0.0216%. That
# figure cannot be reproduced from Keen's files by the fins() below, so the
# ratio it justified was not real either. THE CONSTANT HAS NOT BEEN MOVED: it
# decides which worlds ship, and tightening it now would retroactively fail
# worlds that already passed on it. What was wrong was the sentence describing
# it, and that is what changed. Whether 0.030 is still the right gate against a
# worst case of 0.0079 is a decision, not a correction.
# The headroom this leaves is asserted by [checked: claims_envelope]
#
# Same constant as the C# PlanetLab's Checks.FinHi, deliberately.
FIN_HI = 0.030

# What Keen's worst map actually measures, so that nothing which wants to print
# it has to type it. PlanetLab's report line reads this rather than carrying its
# own copy, which is how the old 0.0216% survived in six places at once.
# [checked: claims_envelope]
KEEN_WORST_WALLS = 0.0079


def texel_factor(hill_span, res):
    """
    Converts a per-texel height difference into the tangent of a ground angle.

    ONE COPY, THREE CALLERS. This expression was written out separately in
    slope_degrees and in fins, and terrain/erode.py needs the same one to decide
    what "34 degrees of repose" means as a height step. Three copies of a
    conversion is three chances for a degree to mean three different things, and
    the erosion pass would then be shaving the terrain to an angle the slope
    check does not measure.

    A texel spans (pi/2)/res radians of arc near a face centre, and the map is
    `hill_span` of the radius tall, so rise over run is dh * hill_span * 2 *
    res / pi. The radius cancels, which is why none of this needs to know how
    big the planet is.
    """
    return hill_span * 2.0 * res / np.pi


def slope_degrees(height16, hill_span):
    """Ground angle per texel of one face, from a uint16 heightmap."""
    res = height16.shape[0]
    gy, gx = np.gradient(height16.astype(np.float64) / 65535.0)
    factor = texel_factor(hill_span, res)
    return np.degrees(np.arctan(np.hypot(gx, gy) * factor))


def fins(height16, hill_span, angle=75.0):
    """
    (per cent one-texel ridges, per cent one-texel slots) for one face.

    ONE-SIDED, AND NO AVERAGING, which is the whole point: the step to the left
    neighbour and the step to the right neighbour, each on its own. A texel
    higher than BOTH by more than the threshold is a fin; lower than both is a
    slot.

    The threshold is an angle converted into a per-texel height step with the
    same factor slope_degrees uses, so "a 75 degree fin" means the same thing
    in both measurements.

    This is check_fins.py's arithmetic, moved here so PlanetLab measures what
    the release gates on rather than only what is easy to see.
    """
    h = height16.astype(np.float64) / 65535.0
    res = h.shape[0]
    factor = texel_factor(hill_span, res)
    if factor <= 0:
        return 0.0, 0.0
    step = np.tan(np.radians(angle)) / factor

    fin = np.zeros(h.shape, dtype=bool)
    slot = np.zeros(h.shape, dtype=bool)
    for axis in (0, 1):
        a = np.moveaxis(h, axis, 0)
        f = np.moveaxis(fin, axis, 0)
        s = np.moveaxis(slot, axis, 0)
        up = a[1:-1] - a[:-2]
        down = a[1:-1] - a[2:]
        f[1:-1] |= (up > step) & (down > step)
        s[1:-1] |= (up < -step) & (down < -step)

    n = float(h.size)
    return 100.0 * fin.sum() / n, 100.0 * slot.sum() / n


def measure(folder, hill_span, step=5):
    """
    (p50, p99, p99.9, percent over 75) over every face in a folder.

    `step` subsamples for speed; the percentiles move by hundredths.
    """
    parts = []
    fin_t = slot_t = 0.0
    faces = 0
    for face in g.FACES:
        path = os.path.join(folder, face + ".png")
        if not os.path.exists(path):
            continue
        h = gen_mat.read_png16(path)
        parts.append(slope_degrees(h, hill_span).ravel()[::step])
        # NOT SUBSAMPLED. A fin is one texel wide; taking every fifth texel is
        # exactly how you stop being able to see one.
        f, sl = fins(h, hill_span)
        fin_t += f
        slot_t += sl
        faces += 1

    if not parts:
        return None

    s = np.concatenate(parts)
    return (float(np.percentile(s, 50)), float(np.percentile(s, 99)),
            float(np.percentile(s, 99.9)), 100.0 * float((s > 75.0).mean()),
            fin_t / faces, slot_t / faces)


def verdict(stats):
    """
    What this measurement means, in the project's own terms.

    TWO SENTENCES, AND ONLY ONE OF THEM IS A GATE. The fin count decides
    whether the ground is cheap; the slope numbers describe how steep it is,
    which is a thing to look at rather than a thing to fail. This used to
    return a single flat "OUTSIDE the envelope" for a steep world, which read
    as a failure, sent people tuning a span they did not need to tune, and said
    nothing at all about the measurement that actually matters.
    """
    if stats is None:
        return "no faces to measure"
    _p50, p99, p999, over, fin, slot = stats

    # NO NUMBERS REPEATED. The table this sits under has already printed every
    # one of them; saying them twice is what pushed the verdict off the bottom
    # of the pane, which is where a verdict stops being read.
    cheap = fin + slot
    steep = p99 > P99_HI or p999 > P999_HI or over > OVER75_HI

    if cheap > FIN_HI:
        return ("CHEAP GROUND. Those walls read as an artifact of the "
                "heightmap rather than as terrain, and that is the one thing "
                "here worth failing a world for.")
    if not steep:
        return ("Good ground, and no steeper than Keen's own eight. Nothing "
                "here to argue about.")
    return ("Good ground: no one-texel walls, which is the gate. Steeper than "
            "any of Keen's eight, which is not -- Canyon and Continental both "
            "ship steeper than this. Worth a look, not a fix.")
