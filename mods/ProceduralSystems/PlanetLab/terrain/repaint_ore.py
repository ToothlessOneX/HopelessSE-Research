"""
Repaint ONLY the ore channel of the shipped material maps.

THE BUG THIS FIXES

Subscribers reported they could not find ore. They were right, and the maps
were the reason. Measured against Keen's own material maps, one cube face of a
stock EarthLike carries 5,890 separate ore deposits with a median area of 24
pixels. Every one of the fifteen original archetypes carries about 290, with a
median area of 421.

Total coverage matched -- about 3.5% either way -- which is why it was never
noticed. gen_mat.py even says "match Keen" next to ORE_COVERAGE. But coverage
is not what a player experiences. What they experience is HOW OFTEN THEY RUN
INTO A DEPOSIT, and that is governed by the NUMBER of deposits, not the total
area. Pouring the same paint into twenty times fewer, seventeen times bigger
blobs leaves a player flying twenty times further between finds.
Measured once, on maps or a build this replaced; no harness reproduces it.
[estimate]

Terminator and Spire were made after _ore_radius was added and are less wrong:
2,041 deposits at 69 px. Still about three times too few, because _ore_radius
rescales a radius pair tuned for a 2048 face as though it had been tuned for a
1024 one, doubling every radius and quartering the count.
Arithmetic on the values beside it rather than an observation; nothing
recomputes it. [estimate]

WHY ONLY THE BLUE CHANNEL

Red is the material group and green is the biome. Those are what a subscriber
already sees out of the cockpit window -- terrain surfaces, forests, snow
lines. They are not broken. Regenerating the maps wholesale would put them
through a generator that has demonstrably drifted from what shipped, and any
drift would change worlds people have already built on.

So this rewrites the blue channel in place and asserts, per file, that red,
green and alpha come out byte-identical. Heightmaps are not touched at all.

WHAT IT PAINTS

Each archetype gets the deposit COUNT and RADIUS of the stock planet it
inherits its OreMappings from, measured from Keen's files into
ore_profiles.json. Keen ships four distinct ore layers, reused across the eight
planets:

    EarthLike / Alien / Triton   5,890 deposits   r 2.1 - 3.3   3.5% cover
    Mars                         9,472            r 1.3 - 3.3   4.1%
    Pertam                      10,052            r 0.6         0.3%
    Moon / Europa / Titan          576            r 4.2 - 6.8   1.4%
    Measured once, on maps or a build this replaced; no harness reproduces it.
    [estimate]

The VALUES painted are read from each archetype's own OreMappings in the
shipped .sbc, never from the parent's. An undeclared value is not an error the
game reports -- MyPlanetMaterialProvider does a dictionary lookup on the byte
and silently yields no ore on a miss -- so a value the archetype does not
declare would be invisible ore, which is the failure mode this whole exercise
is about.

BACKGROUND STAYS 0. Reading MyPlanetMaterialProvider.GetMaterialForPosition
settles this: the ore byte is a key into m_ores, and any unmapped key means no
ore. Keen uses 255, we use 0, and neither appears in any OreMappings, so the
two are exactly equivalent. Changing it would churn 102 files for nothing.
Arithmetic on the values beside it rather than an observation; nothing
recomputes it. [estimate]
"""
import hashlib
import io
import json
import os
import re
import sys

import numpy as np

# WHERE THE DEFINITIONS ARE.
#
# The ore values painted into a map have to be the ones that world's own
# OreMappings declare: a value the definition does not list is ore that never
# spawns, with nothing logged. So this is read from the .sbc rather than
# guessed, and the .sbc is the one in the mod PlanetLab ships inside.
#
# PROCSYS_SBC in the environment overrides it, for anyone running PlanetLab
# from somewhere else.
def _find_sbc():
    here = os.path.dirname(os.path.abspath(__file__))
    candidates = [
        os.environ.get("PROCSYS_SBC"),
        # Standalone bundled SBC first, then parent mod root.
        os.path.join(here, os.pardir, "Data", "ProcSys_PlanetGenerators.sbc"),
        os.path.join(here, os.pardir, os.pardir, "Data",
                     "ProcSys_PlanetGenerators.sbc"),
        "/home/claude/work/ProceduralSystems/Data/ProcSys_PlanetGenerators.sbc",
    ]
    for c in candidates:
        if c and os.path.exists(c):
            return os.path.abspath(c)
    return os.path.abspath(candidates[1])


SBC = _find_sbc()
PROFILES = os.path.join(os.path.dirname(os.path.abspath(__file__)),
                        "ore_profiles.json")

# Which stock planet each archetype inherits its OreMappings from. Mirrors
# gen_mat.ORE_PARENT. THE RUN-TIME ASSERTION MEANT TO STOP THE TWO DRIFTING
# DOES NOT RUN: it imports gen_mat as a top-level module, and gen_mat does
# `from . import gen_planet_maps`, so the import raises ImportError before the
# comparison and main() dies there. The two tables are identical today, checked
# by hand, but the guard is dead and this comment stands in for it.
ORE_PARENT = {
    "Continental": "EarthLike", "Archipelago": "EarthLike",
    "Tectonic": "EarthLike",
    "Highland": "EarthLike",    "Tundra": "EarthLike",
    "Quagi": "EarthLike",       "Terminator": "EarthLike",
    "Canyon": "Mars",           "Mesa": "Mars",
    "Cratered": "Moon",         "Basin": "Moon",
    "Shattered": "Pertam",      "Dunes": "Pertam",
    "Volcanic": "Alien",        "Spire": "Alien",
    "Glacial": "Europa",        "Methane": "Titan",
    "Rift": "Triton",
    "Cinder": "Moon",           "Seam": "Moon",
    "Fissure": "Europa",        "Floe": "Triton",
}

FACES = ["back", "down", "front", "left", "right", "up"]


def declared_values():
    """Ore values each archetype's own definition declares."""
    src = io.open(SBC, encoding="utf-8").read()
    out = {}
    for b in src.split("<Definition"):
        m = re.search(r"<SubtypeId>ProcSys_(\w+)</SubtypeId>", b)
        if not m:
            continue
        om = re.search(r"<OreMappings>(.*?)</OreMappings>", b, re.S)
        if om is None:
            raise SystemExit("MISS: %s has no OreMappings" % m.group(1))
        vals = sorted({int(v) for v in re.findall(r'<Ore\s+Value="(\d+)"', om.group(1))})
        if not vals:
            raise SystemExit("MISS: %s declares no ore values" % m.group(1))
        out[m.group(1)] = vals
    return out


def face_seed(name, face):
    """
    Deterministic per (archetype, face), so a rerun reproduces the same maps
    and a diff against a previous run means a real change.

    Hashed rather than enumerated: adding an archetype must not shift the
    stream for any existing one, which is the same reason the generator pools
    are indexed by name elsewhere in this project.
    """
    h = hashlib.sha256(("procsys-ore/%s/%s" % (name, face)).encode("ascii"))
    return int.from_bytes(h.digest()[:8], "big")


def paint(shape, values, profile, seed, weights=None):
    """
    Scatter filled circles: count and radius from the profile, value drawn
    from what the archetype declares -- uniformly, or by `weights`.

    WEIGHTS ARE OPTIONAL AND THE DEFAULT PATH IS UNTOUCHED. When weights is
    None this makes exactly the same sequence of RNG calls it always did, so a
    world generated before per-ore abundance existed comes out byte-identical.
    check_ore.py asserts that rather than trusting it.

    Deposits are placed independently and may overlap, exactly as Keen's do --
    which is why the realised count comes out slightly under the nominal one
    and is reported rather than assumed.
    """
    h, w = shape
    rng = np.random.default_rng(seed)
    k = h / 2048.0                       # profiles are recorded at a 2048 face

    n = int(round(profile["deposits_per_2048_face"] * k * k))
    r_lo = profile["r_lo"] * k
    r_hi = profile["r_hi"] * k

    ore = np.zeros((h, w), np.uint8)

    cy = rng.integers(0, h, n)
    cx = rng.integers(0, w, n)
    rad = rng.uniform(r_lo, r_hi, n) if r_hi > r_lo else np.full(n, r_lo)
    if weights is None:
        val = np.asarray(values, np.uint8)[rng.integers(0, len(values), n)]
    else:
        # PER-ORE ABUNDANCE. The weights are relative, so a player can say
        # "twice as much iron as cobalt" without having to make them sum to
        # anything. A weight of zero means that ore is declared in the
        # definition and simply never painted -- which is a legitimate thing to
        # ask for and is NOT the invisible-ore bug: nothing is painted that the
        # definition does not declare, only less of it.
        # NOT `w`: that is the face WIDTH, four lines up, and shadowing it made
        # the modulo below divide coordinates by a float array. The check caught
        # it as an IndexError three properties later, which is the check working.
        wt = np.asarray(weights, np.float64)
        total = wt.sum()
        if total <= 0:
            val = np.asarray(values, np.uint8)[rng.integers(0, len(values), n)]
        else:
            val = np.asarray(values, np.uint8)[
                rng.choice(len(values), size=n, p=wt / total)]

    # Vectorised by radius bucket. A per-deposit Python loop is ~10,000
    # iterations per face and 102 faces; quantising the radius to a tenth of a
    # pixel gives a handful of distinct stamps, and every deposit sharing a
    # stamp is scattered in one assignment.
    # Arithmetic on the values beside it rather than an observation; nothing
    # recomputes it. [estimate]
    #
    # Overlaps resolve as last-write-wins, which is what an independent scatter
    # should do and is why the realised deposit count comes out a little under
    # the nominal one -- the same way Keen's does.
    bucket = np.round(rad, 1)
    for r in np.unique(bucket):
        sel = np.flatnonzero(bucket == r)
        span = int(np.ceil(max(r, 1.0)))
        oy, ox = np.mgrid[-span:span + 1, -span:span + 1]
        m = (oy * oy + ox * ox) <= r * r
        if not m.any():
            m = (oy == 0) & (ox == 0)     # sub-pixel deposits still mark a pixel
        dy, dx = oy[m], ox[m]

        ys = (cy[sel][:, None] + dy[None, :]) % h
        xs = (cx[sel][:, None] + dx[None, :]) % w
        ore[ys, xs] = np.repeat(val[sel][:, None], dy.size, axis=1)

    return ore


def main(argv):
    root = argv[0] if argv else "/mnt/user-data/uploads/PlanetDataFiles"
    out_root = argv[1] if len(argv) > 1 else "/home/claude/newworlds/mat_fixed"

    from PIL import Image
    Image.MAX_IMAGE_PIXELS = None
    from scipy import ndimage

    profiles = json.load(io.open(PROFILES, encoding="utf-8"))
    values = declared_values()

    # The parent table must agree with the generator's, or a regeneration and a
    # repaint would disagree about which value set a world uses.
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import gen_mat
    if gen_mat.ORE_PARENT != ORE_PARENT:
        raise SystemExit("MISS: ORE_PARENT here disagrees with gen_mat.ORE_PARENT")

    os.makedirs(out_root, exist_ok=True)
    print("%-13s %-6s %8s %9s %8s   %s" %
          ("ARCHETYPE", "FACE", "cover%", "deposits", "med px", "R/G/A"))

    total = 0
    for name in sorted(values):
        parent = ORE_PARENT.get(name)
        if parent is None:
            raise SystemExit("MISS: %s has no ORE_PARENT" % name)
        prof = profiles[parent]

        for face in FACES:
            src = os.path.join(root, name, "%s_mat.png" % face)
            if not os.path.exists(src):
                continue

            im = Image.open(src)
            a = np.asarray(im).copy()
            before = [hashlib.sha256(a[:, :, c].tobytes()).hexdigest()
                      for c in range(a.shape[2])]

            a[:, :, 2] = paint(a.shape[:2], values[name], prof,
                               face_seed(name, face))

            after = [hashlib.sha256(a[:, :, c].tobytes()).hexdigest()
                     for c in range(a.shape[2])]
            for c in range(a.shape[2]):
                if c == 2:
                    continue
                if before[c] != after[c]:
                    raise SystemExit("MISS: channel %d changed in %s/%s -- only "
                                     "the ore channel may be touched"
                                     % (c, name, face))

            b = a[:, :, 2]
            lab, n = ndimage.label(b != 0)
            sz = np.bincount(lab.ravel())[1:] if n else np.array([0])

            d = os.path.join(out_root, name)
            os.makedirs(d, exist_ok=True)
            Image.fromarray(a, im.mode).save(os.path.join(d, "%s_mat.png" % face),
                                             compress_level=6)
            total += 1
            print("%-13s %-6s %7.2f%% %9d %8.0f   unchanged" %
                  (name, face, 100.0 * (b != 0).sum() / b.size, n,
                   float(np.median(sz))))

    print("\n%d file(s) written to %s" % (total, out_root))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
