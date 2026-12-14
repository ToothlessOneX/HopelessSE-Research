"""
Material/ore/biome cubemap generator.

_mat.png channel assignment. GetPlanetMaps pairs channels 0/1/2 with map flags
1/2/4, and MyPlanetMapTypeSet is Material=1, Biome=2, Ore=4 -- so:
Arithmetic on the values beside it rather than an observation; nothing
recomputes it. [estimate]

    R = Material  -> selects a row of the definition's CustomMaterialTable by Value
    G = Biome     -> selects which <EnvironmentItems><Item> rules may apply
    B = Ore       -> 0 (ore comes from the inherited OreMappings)

Note the order: Biome is GREEN and Ore is BLUE. The MyPlanetMaps struct lists its
fields as Material, Ores, Biome, which reads as if ore came second -- it does not.
Putting biome in blue writes it to the ore channel, leaves biome at 0, and the
planet grows nothing at all, because every EarthLike environment entry filters on
a non-zero biome. Mars and Moon use biome 0, so worlds derived from those look
fine and hide the mistake.

Biome matters more than it looks. Every EarthLike environment entry declares a
<Biomes> filter, so a biome channel of all zeros matches NOTHING and the planet
grows nothing at all -- surface texture only. Stock EarthLike uses:

    85  foliage (grass tufts, no trees)
    113 forest edge      (sparse trees)
    141 forest medium
    198 forest large

Mars and Moon use biome 0, so their derived worlds want a zero channel.
Pertam uses 153/255 and only recognises its own materials.

The Values in MATERIALS below MUST match each definition's CustomMaterialTable
in ProcSys_PlanetGenerators.sbc.
"""
import os, sys, zlib, struct
import io
import numpy as np
from . import gen_planet_maps as g

FACES = g.FACES

# material rule Values, low elevation -> high
MATERIALS = {
    "Continental": [10, 40, 70, 100, 130, 160, 180],
    "Archipelago": [10, 40, 70, 100, 130, 160, 180],
    "Highland":    [10, 40, 70, 100, 130, 160, 180],
    "Canyon":      [30, 60, 90, 120, 150, 180],
    "Cratered":    [158, 174, 190],
    "Shattered":   [30, 60, 90, 120, 150, 180],
    # --- second wave ---
    "Volcanic":    [10, 40, 70, 100, 130, 160, 180],   # Alien table
    "Glacial":     [142, 158, 174, 190],               # Europa table
    "Dunes":       [30, 60, 90, 120, 150, 180],        # Pertam materials
    "Mesa":        [30, 60, 90, 120, 150, 180],        # Mars materials
    "Tundra":      [10, 40, 70, 100, 130, 160, 180],   # EarthLike table
    "Basin":       [158, 174, 190],                    # Moon table
    # Titan and Triton define no CustomMaterialTable at all -- they band by
    # MaterialGroup instead, so these are group values, not table rows.
    "Methane":     [255, 48, 0],                       # Titan: sea, shore, upland
    "Rift":        [0],                                # Triton: one group, bands by SLOPE
    # --- third wave ---
    # Both use their parent's own table values, which wire_new.py then turns
    # into MaterialGroups of the same values in the .sbc. Terminator does NOT
    # band by elevation like every other archetype -- see LONGITUDE below.
    "Terminator":  [10, 40, 70, 100, 130, 160, 180],   # EarthLike values
    "Spire":       [10, 40, 70, 100, 130, 160, 180],   # Alien values
    # --- fourth wave: the moons ---
    # These four declare their OWN MaterialGroups in the .sbc (wire_moons.py
    # emits one per value), so the values are ours to choose and do not have to
    # borrow a parent's set. They are spread out rather than packed so that a
    # band is legible in the map itself when something goes wrong.
    "Cinder":      [20, 60, 100, 140, 180],
    # SEVEN, not five: three for the dark hemisphere, three for the bright one,
    # and one for the ridge that crosses both. See HEMISPHERE below.
    "Seam":        [20, 55, 90, 120, 155, 190, 225],
    "Fissure":     [25, 70, 115, 160, 205],
    "Floe":        [30, 75, 120, 165, 210],
    # --- next-gen plate tectonics ---
    "Tectonic":    [10, 40, 70, 100, 130, 160, 180],   # EarthLike table
}


# Archetypes banded by STAR ANGLE instead of elevation.
#
# Every other archetype picks its surface material from height:
#     band = height * n >> 16
# That is the right model for a world lit evenly all the way round, and the
# wrong one for a tidally locked world, where what decides whether ground is
# scorched rock or a kilometre of ice is which way it faces.
#
# WHY THIS IS PAINTED RATHER THAN RULED: Space Engineers material rules bound
# by Height, Latitude and Slope. There is no longitude bound, so a day/night
# split cannot be expressed as a rule at all -- it has to be in the map.
# Checked against the game's own PlanetGeneratorDefinitions, not assumed.
#
# Values run from the substellar point outwards to the antistellar one.
LONGITUDE = {
    #              s>0.55  0.15   -0.15  -0.55   else
    "Terminator": [ 180,    160,    70,    40,    10 ],
}

# Archetypes whose material also depends on WHICH SIDE of the world it is on.
#
# Iapetus is two-tone: one hemisphere is about as dark as coal and the other
# about as bright as snow, because the leading face sweeps up dark dust as it
# orbits. That is a real, famous, and completely unmissable feature, and no
# amount of elevation banding can express it -- elevation is the same on both
# sides.
#
# LONGITUDE (above) could not do it either. That mode REPLACES elevation
# banding entirely, which is right for Terminator, where what you are standing
# on is decided by which way you face and nothing else. Here elevation still
# has to work -- the ridge is the whole point of the world -- so this mode
# bands by height WITHIN each hemisphere's own value list.
#
#   axis    the direction the dark hemisphere faces, as a unit vector
#   dark    the value list used where p . axis > 0, low to high
#   bright  the value list used on the other side, low to high
#   crest   a single value that overrides both above `crest_at` of the height
#           range, so the ridge reads as one continuous feature crossing the
#           albedo boundary rather than changing material at it
#
# The boundary is deliberately ragged: a clean great circle reads as a paint
# error, and the real one is smeared by the same dust that draws it.
HEMISPHERE = {
    "Seam": dict(axis=(0.0, 0.0, 1.0),
                 dark=[20, 55, 90],
                 bright=[120, 155, 190],
                 crest=225, crest_at=0.88),
}

# biome model per archetype: "earthlike" tiers, or a constant value
BIOME = {
    "Continental": "earthlike",
    "Archipelago": "earthlike",
    "Highland":    "earthlike",
    "Canyon":      0,
    "Cratered":    0,
    "Shattered":   255,
    # Alien shares EarthLike's biome tiers, so alien forests work the same way.
    "Volcanic":    "earthlike",
    "Glacial":     0,
    "Dunes":       255,
    "Mesa":        0,
    "Tundra":      "earthlike",
    "Basin":       0,
    "Methane":     0,
    "Rift":        0,
    # Terminator's night side is under ice and its day side is baked: nothing
    # grows on either. The twilight band is the only place anything could, and
    # a biome value that applied to the whole globe would put forest on both.
    "Terminator":  0,
    "Spire":       0,
    # Airless moons. Nothing grows on any of them.
    "Cinder":      0,
    "Seam":        0,
    "Fissure":     0,
    "Floe":        0,
    "Tectonic":    "earthlike",
}

# Forest tiers and their share of the surface. Large forest is deliberately
# rare -- a planet that is uniformly dense forest reads as a texture error.
TIERS = [(85, 0.42), (113, 0.28), (141, 0.20), (198, 0.10)]


def read_png16(path):
    """
    A 16-bit grey PNG as a uint16 array.

    IT UNDOES THE FILTERS NOW, AND IT HAS TO.

    This used to take each scanline's bytes and reinterpret them, ignoring the
    filter byte in front of them entirely. That was correct for exactly one
    input -- a PNG written by our own write_png16, which used filter type 0 on
    every row -- and silent garbage for any other, including Keen's own maps,
    which is a mistake this project has already made once and measured
    nonsense from.

    Then write_png16 learned to filter, to get a third off the download, and
    this reader became wrong about ITS OWN WRITER's output. Nothing would have
    thrown: the material painter would have banded a map of noise, and the
    first sign would have been a world that looked wrong in the game.

    So it decodes all five filter types the format defines. The loop is per
    scanline because that is what the format is -- each row's filter refers to
    the row above it, already reconstructed.
    """
    d = open(path, 'rb').read()
    pos, idat, w, h, depth, colour = 8, b'', None, None, None, None
    while pos < len(d):
        ln = struct.unpack_from('>I', d, pos)[0]
        typ = d[pos+4:pos+8]
        if typ == b'IHDR':
            w, h = struct.unpack_from('>II', d, pos+8)
            depth = d[pos+16]
            colour = d[pos+17]
        elif typ == b'IDAT':
            idat += d[pos+8:pos+8+ln]
        pos += 12 + ln

    if depth != 16 or colour != 0:
        raise ValueError("%s is %d-bit colour type %d; this reads 16-bit grey"
                         % (path, depth, colour))

    raw = zlib.decompress(idat)
    stride = w * 2
    bpp = 2

    rows = np.frombuffer(raw, np.uint8, count=h * (stride + 1)).reshape(h, stride + 1)
    ftypes = rows[:, 0]
    data = rows[:, 1:].astype(np.uint8)

    # THE FAST PATH IS THE ONLY ONE THAT RUNS ON OUR OWN FILES.
    #
    # write_png16 emits None and Up and nothing else, precisely so this stays a
    # pair of whole-array operations: Up is a running sum down the columns, and
    # None is no work at all. A 2048 face decodes in well under a second.
    # Timings from the development machine, 2026-08-31; nothing re-measures
    # them. [estimate]
    if not np.isin(ftypes, (0, 2)).all():
        return _read_png16_slow(path, raw, w, h, stride, bpp)

    out = np.empty((h, stride), np.uint8)
    prev = np.zeros(stride, np.uint8)
    up_runs = ftypes == 2
    for y in range(h):
        cur = data[y] + prev if up_runs[y] else data[y]   # uint8 wraps, as PNG says
        out[y] = cur
        prev = cur

    return out.view(">u2").reshape(h, w).astype(np.uint16)


def _read_png16_slow(path, raw, w, h, stride, bpp):
    """
    Every filter type, one byte at a time.

    Only for files this program did not write: the maps that shipped before
    write_png16 was restricted to None and Up carry Paeth rows, and so does any
    PNG from an ordinary encoder. It is about seven seconds for a 2048 face,
    which is fine for a one-off and is why the writer does not produce them.
    Timings from the development machine, 2026-08-31; nothing re-measures them.
    [estimate]
    """
    out = np.empty((h, stride), np.uint8)
    prev = np.zeros(stride, np.int32)
    for y in range(h):
        base = y * (stride + 1)
        ftype = raw[base]
        cur = np.frombuffer(raw, np.uint8, count=stride,
                            offset=base + 1).astype(np.int32).copy()

        if ftype == 0:
            pass
        elif ftype == 1:                       # Sub
            for i in range(bpp, stride):
                cur[i] = (cur[i] + cur[i - bpp]) & 0xFF
        elif ftype == 2:                       # Up
            cur = (cur + prev) & 0xFF
        elif ftype == 3:                       # Average
            for i in range(stride):
                left = cur[i - bpp] if i >= bpp else 0
                cur[i] = (cur[i] + ((left + prev[i]) >> 1)) & 0xFF
        elif ftype == 4:                       # Paeth
            for i in range(stride):
                left = cur[i - bpp] if i >= bpp else 0
                up = prev[i]
                upleft = prev[i - bpp] if i >= bpp else 0
                p = left + up - upleft
                pa, pb, pc = abs(p - left), abs(p - up), abs(p - upleft)
                pred = left if (pa <= pb and pa <= pc) else (up if pb <= pc else upleft)
                cur[i] = (cur[i] + pred) & 0xFF
        else:
            raise ValueError("%s row %d has filter type %d" % (path, y, ftype))

        out[y] = cur.astype(np.uint8)
        prev = cur

    return out.view(">u2").reshape(h, w).astype(np.uint16)


def read_png_rgb(path):
    """
    An 8-bit RGB or RGBA PNG as a uint8 array of shape (h, w, channels).

    THE COUNTERPART TO write_png_rgb, and deliberately narrow: it reads what
    that function writes -- colour type 6, eight bits, filter 0 on every row --
    plus type 2 and the Up filter, because a file that came from somewhere else
    might use them. Anything beyond that raises rather than guessing, and the
    caller shows height instead of colour.

    That refusal matters more than the coverage. A material map decoded wrongly
    does not look broken; it looks like a planet with the wrong ground, and the
    first person to notice is standing on it.
    """
    d = open(path, 'rb').read()
    pos, idat, w, h, depth, colour = 8, b'', None, None, None, None
    while pos < len(d):
        ln = struct.unpack_from('>I', d, pos)[0]
        typ = d[pos + 4:pos + 8]
        if typ == b'IHDR':
            w, h = struct.unpack_from('>II', d, pos + 8)
            depth = d[pos + 16]
            colour = d[pos + 17]
        elif typ == b'IDAT':
            idat += d[pos + 8:pos + 8 + ln]
        pos += 12 + ln

    if depth != 8 or colour not in (2, 6):
        raise ValueError("%s is %d-bit colour type %d; this reads 8-bit RGB/RGBA"
                         % (path, depth, colour))

    chans = 3 if colour == 2 else 4
    stride = w * chans
    raw = zlib.decompress(idat)

    rows = np.frombuffer(raw, np.uint8, count=h * (stride + 1)).reshape(h, stride + 1)
    ftypes = rows[:, 0]
    data = rows[:, 1:]

    if not np.isin(ftypes, (0, 2)).all():
        raise ValueError("%s uses PNG filters this reader does not decode" % path)

    out = np.empty((h, stride), np.uint8)
    prev = np.zeros(stride, np.uint8)
    for y in range(h):
        cur = data[y] + prev if ftypes[y] == 2 else data[y]   # uint8 wraps, as PNG says
        out[y] = cur
        prev = cur

    return out.reshape(h, w, chans)


def write_png_rgb(path, arr):
    """
    Writes 32-bit RGBA, not 24-bit RGB.

    The loader reads these into MyImage<uint> -- one 32-bit word per pixel --
    and then slices bytes 0/1/2 out of that word. A 24-bit PNG has no alpha and
    depends on the decoder to widen each pixel to 32 bits, which is an
    assumption with no evidence behind it. RGBA with a full alpha byte is the
    layout the consumer actually expects.
    """
    h, w, _ = arr.shape
    rgba = np.empty((h, w, 4), np.uint8)
    rgba[:, :, :3] = arr.astype(np.uint8)
    rgba[:, :, 3] = 255
    arr = rgba
    raw = bytearray()
    b = arr.astype(np.uint8).tobytes()
    stride = w*4
    for y in range(h):
        raw.append(0)
        raw += b[y*stride:(y+1)*stride]
    def ch(t, d):
        return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t+d) & 0xffffffff)
    out = (b"\x89PNG\r\n\x1a\n"
           + ch(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
           + ch(b"IDAT", zlib.compress(bytes(raw), 9))
           + ch(b"IEND", b""))
    open(path, "wb").write(out)


def biome_face(face, res, seed):
    """Forest density from 3D noise on the sphere, so faces stay seamless."""
    n = g.Perlin3(seed)
    p = g.face_dirs(face, res)
    q = g.warp(n, p * 1.1, 0.30, 0.9)
    f = g.fbm(n, q, octaves=5, freq=1.0)
    # Map through the tier quantiles so the shares above actually hold.
    flat = np.sort(f.ravel())
    out = np.full(f.shape, TIERS[0][0], np.uint8)
    acc = 0.0
    for value, share in TIERS[:-1]:
        acc += share
        thr = flat[min(int(acc * (flat.size - 1)), flat.size - 1)]
        out[f > thr] = TIERS[[t[0] for t in TIERS].index(value) + 1][0]
    return out


# Ice lakes.
#
# Painted as a MaterialGroup value from the inherited ComplexMaterials, not as
# a CustomMaterialTable row -- that is how Keen does it. EarthLike and Alien
# both define group 82 "Lake areas" (Ice_03, 20 deep, Slope 0-5); Pertam
# defines 38 "OasisIce" (Soil over Ice_03, Slope 0-3). Reusing those means the
# game's own slope guard applies on top of ours, so ice never ends up on a
# cliff face.
#
# Mars and Moon define no lake group, so Canyon, Mesa, Cratered and Basin get
# none. They are dry bodies and should look it. Europa is ice already.
#
# Placement is by LOCAL depression, not global elevation. Thresholding on
# absolute height finds the lowest ground on the planet, which on a world with
# ocean basins is the entire sea floor -- you get one frozen ocean, not lakes.
# Comparing each pixel against the mean of its neighbourhood finds ground that
# sits lower than what surrounds it, which is where water actually collects,
# and it works at any altitude: mountain tarns and lowland lakes both.
#
# Slope is an ABSOLUTE ANGLE, not a percentile.
#
# The material groups carry their own slope rules and simply do not apply
# outside them: EarthLike's "Lake areas" is Slope 0-5, Pertam's "OasisIce" is
# 0-3 for ice (with a second 3-35 rule that lays grass over it). A percentile
# threshold is relative to whatever terrain the archetype happens to have, so
# on a rugged world the "flattest 45%" is still 7 degrees and the game rejects
# most of what we paint -- measured on Continental: median 6.9 deg, only 31%
# passing, and the survivors are fragments inside each basin rather than whole
# lakes.
# Measured once, on maps or a build this replaced; no harness reproduces it.
# [estimate]
#
# The angle is independent of planet diameter. Height span scales with radius
# and so does the arc length per pixel, so the radius cancels:
#     slope = atan( grad_normalised * hill_span * 2 * resolution / pi )
#
#   name: (group value, depression percentile, max slope degrees)
# Depression percentiles are lower than they look because the slope gate does
# most of the filtering: only 22% of Continental sits under 4.5 degrees at all,
# so the two conditions together are far more selective than either alone.
# Measured once, on maps or a build this replaced; no harness reproduces it.
# [estimate]
LAKES = {
    "Continental": (82, 62, 4.5),
    "Tectonic":    (82, 62, 4.5),
    "Tundra":      (82, 75, 4.5),   # the lake district
    "Volcanic":    (82, 66, 4.5),   # crater lakes
    "Dunes":       (38, 82, 2.5),   # rare desert oases; ice rule is 0-3
    "Shattered":   (38, 25, 2.5),   # tiny pockets on a harsh world
    "Archipelago": (82, 70, 4.5),   # inland lakes on the larger islands
}
# Highland is deliberately absent. Only 1.5% of its surface sits under 4.5
# degrees -- it is ridged mountain end to end, with no flat basins for water to
# collect in. Every threshold tried yielded 0.01% coverage, i.e. a scatter of
# pixels nobody would ever find. A mountain world with no lakes is the correct
# result, not a missing feature.
# Measured once, on maps or a build this replaced; no harness reproduces it.
# [estimate]

# HillParams span (Max - Min) per archetype. MUST match the sbc: it converts
# normalised heightmap gradients into real surface angles.
HILL_SPAN = {
    "Continental": 0.12 - (-0.03),
    "Tectonic":    0.135 - (-0.045),
    # QUAGI WAS MISSING FROM THIS TABLE UNTIL 2026-09-01, and that was not a
    # cosmetic gap. newworlds/check_slope.py skips any world it does not find
    # here -- `if name not in GM.HILL_SPAN: continue` -- so Quagi was the one
    # shipped archetype that had never had its ground measured, silently, by
    # the very apparatus built because two worlds shipped unlandable. It is in
    # the sbc, it has a map folder, it is in ORE_PARENT; only this table missed
    # it. The span is read straight from its own definition, which carries
    # HillParams Min="-0.030" Max="0.120" -- the same 0.15 as Continental, which
    # it is a variant of. The silent skip is fixed in check_slope.py too: an
    # unknown world now fails rather than vanishing.
    "Quagi":       0.120 - (-0.030),
    "Archipelago": 0.08 - (-0.02),
    "Highland":    0.18 - (-0.02),
    "Canyon":      0.14 - (-0.06),
    "Shattered":   0.16 - (-0.04),
    "Cratered":    0.05 - (-0.05),
    "Volcanic":    0.16 - (-0.03),
    "Glacial":     0.06 - (-0.04),
    "Dunes":       0.05 - (-0.02),
    "Mesa":        0.13 - (-0.05),
    "Tundra":      0.09 - (-0.03),
    "Basin":       0.04 - (-0.04),
    "Methane":     0.03 - (-0.02),
    "Rift":        0.20 - (-0.05),
    # Terminator carries an ice sheet on one side, so its span is the biggest
    # in the mod. Spire's towers are about six times as tall as they are wide,
    # which is the proportion of a real stone forest.
    "Terminator":  0.22 - (-0.06),
    # 0.025, not 0.13. A stone forest whose towers are a kilometre tall needs a
    # kilometre and a half of vertical range, not eight; at 0.13 the same
    # heightmap put four kilometres of rock on top of three of rolling hills,
    # which is why the towers came out as needles no matter what shape they
    # were given. See newarch.spire.
    "Spire":       0.020 - (-0.005),
    # Moons. Seam and Floe carry real relief -- a ridge and a mountain ring --
    # while Fissure is a flat world -- ninth of twenty by span, at 0.14; Spire, Methane,
# Dunes, Basin, Archipelago, Cratered, Glacial and Tundra are all flatter.
    "Cinder":      0.12 - (-0.06),
    "Seam":        0.18 - (-0.05),
    "Fissure":     0.07 - (-0.07),
    "Floe":        0.16 - (-0.05),
}


def _slope_degrees(hm, key):
    """True surface angle per pixel, independent of planet diameter."""
    res = hm.shape[0]
    gy, gx = np.gradient(hm.astype(np.float64) / 65535.0)
    factor = HILL_SPAN[key] * 2.0 * res / np.pi
    return np.degrees(np.arctan(np.hypot(gx, gy) * factor))


# ---------------------------------------------------------------- ore
#
# Blue channel. Keen's own EarthLike map is 255 across 96% of the surface with
# scattered specific values marking deposits -- 5,890 of them per face at 2048,
# 14-35 px each, 3.46% coverage.
# Re-measured from Keen's own file by [checked: claims_maps]
#
# 0 IS NOT A VALID ORE VALUE. The mappings run 1..250 -- Pertam's list ends
# 240, 250 -- and neither 0 nor 255
# appears among them, so a blue channel of zeros means no surface ore anywhere
# on the planet. Earlier versions of these maps shipped exactly that.
#
# Values come from each parent's inherited OreMappings, so the ore types match
# what the planet is supposed to have.
ORE_VALUES = {
    "EarthLike": [
        1,
        4,
        8,
        12,
        16,
        20,
        24,
        28,
        32,
        36,
        40,
        44,
        48,
        52,
        56,
        60,
        64,
        68,
        72,
        76,
        80,
        84,
        88,
        92,
        96,
        100,
        104,
        108,
        112,
        116,
        120,
        124,
        128,
        132,
        136,
        140,
        144,
        148,
        152,
        156,
        160,
        164,
        168,
        172,
        176,
        180,
        184,
        188,
        200,
        220,
        240
    ],
    "Alien": [
        1,
        4,
        8,
        12,
        16,
        20,
        24,
        28,
        32,
        36,
        40,
        44,
        48,
        52,
        56,
        60,
        64,
        68,
        72,
        76,
        80,
        84,
        88,
        92,
        96,
        100,
        104,
        108,
        112,
        116,
        120,
        124,
        128,
        132,
        136,
        140,
        144,
        148,
        152,
        156,
        160,
        164,
        168,
        172,
        176,
        180,
        184,
        188
    ],
    "Mars": [
        1,
        4,
        8,
        12,
        16,
        20,
        24,
        28,
        32,
        36,
        40,
        44,
        48,
        50,
        52,
        56,
        60,
        64,
        68,
        72,
        76,
        80,
        84,
        88,
        92,
        96,
        100,
        104,
        108,
        112,
        116,
        120,
        124,
        128,
        132,
        136,
        140,
        144,
        148,
        152,
        156,
        160,
        164,
        168,
        172,
        176,
        180,
        184,
        188,
        200,
        220,
        240
    ],
    "Moon": [
        1,
        4,
        8,
        12,
        16,
        20,
        24,
        28,
        32,
        36,
        40,
        44,
        48,
        52,
        56,
        60,
        64,
        68,
        72,
        76,
        80,
        84,
        88,
        92,
        96,
        100,
        104,
        108,
        112,
        116,
        120,
        124,
        128,
        132,
        136,
        140,
        144,
        148,
        152,
        156,
        160,
        164,
        168,
        172,
        176,
        180,
        184,
        188,
        192,
        196,
        200,
        208,
        212,
        217,
        220,
        222,
        240
    ],
    "Europa": [
        1,
        4,
        8,
        12,
        16,
        20,
        24,
        28,
        32,
        36,
        40,
        44,
        48,
        52,
        56,
        60,
        64,
        68,
        72,
        76,
        80,
        84,
        88,
        92,
        96,
        100,
        104,
        108,
        112,
        116,
        120,
        124,
        128,
        132,
        136,
        140,
        144,
        148,
        152,
        156,
        160,
        164,
        168,
        172,
        176,
        180,
        184,
        188,
        192,
        196,
        208,
        212,
        217,
        222
    ],
    "Titan": [
        1,
        4,
        8,
        12,
        16,
        20,
        24,
        28,
        32,
        36,
        40,
        44,
        48,
        52,
        56,
        60,
        64,
        68,
        72,
        76,
        80,
        84,
        88,
        92,
        96,
        100,
        104,
        108,
        112,
        116,
        120,
        124,
        128,
        132,
        136,
        140,
        144,
        148,
        152,
        156,
        160,
        164,
        168,
        172,
        176,
        180,
        184,
        188,
        192,
        196,
        208,
        212,
        217,
        222
    ],
    "Triton": [
        1,
        4,
        8,
        12,
        16,
        20,
        24,
        28,
        32,
        36,
        40,
        44,
        48,
        52,
        56,
        60,
        64,
        68,
        72,
        76,
        80,
        84,
        88,
        92,
        96,
        100,
        104,
        108,
        112,
        116,
        120,
        124,
        128,
        132,
        136,
        140,
        144,
        148,
        152,
        156,
        160,
        164,
        168,
        172,
        176,
        180,
        184,
        188,
        200,
        220,
        240
    ],
    "Pertam": [
        1,
        4,
        8,
        12,
        16,
        20,
        24,
        28,
        32,
        36,
        40,
        44,
        48,
        52,
        56,
        60,
        64,
        68,
        72,
        76,
        80,
        84,
        88,
        92,
        96,
        100,
        104,
        108,
        112,
        116,
        120,
        124,
        128,
        132,
        136,
        140,
        144,
        148,
        152,
        156,
        160,
        164,
        168,
        172,
        176,
        180,
        184,
        188,
        200,
        220,
        240,
        250
    ]
}

# EVERY archetype must appear here. _paint_ore used to fall back to EarthLike
# for anything missing, and Quagi, Methane and Rift were all missing -- which
# would have painted Titan's and Triton's worlds with EarthLike's value set and
# left most of their ore referencing mappings that do not exist. The shipped
# maps were made before that gap opened and are correct; this table is what
# keeps a regeneration correct too.
ORE_PARENT = {
    "Continental": "EarthLike", "Archipelago": "EarthLike",
    "Tectonic": "EarthLike",
    "Highland": "EarthLike",    "Tundra": "EarthLike",
    "Quagi": "EarthLike",
    "Canyon": "Mars",           "Mesa": "Mars",
    "Cratered": "Moon",         "Basin": "Moon",
    "Shattered": "Pertam",      "Dunes": "Pertam",
    "Volcanic": "Alien",        "Glacial": "Europa",
    "Methane": "Titan",         "Rift": "Triton",
    "Terminator": "EarthLike",  "Spire": "Alien",
    "Cinder": "Moon",           "Seam": "Moon",
    "Fissure": "Europa",        "Floe": "Triton",
}

# ---------------------------------------------------------------------------
#  ORE DENSITY: MATCH KEEN'S DEPOSIT COUNT, NOT ITS COVERAGE
#
#  This used to be ORE_COVERAGE = 0.035 with the comment "match Keen", plus a
#  radius pair and a rescaler. The coverage did match. The gameplay did not,
#  and subscribers reported they could not find ore.
#
#  Coverage is the wrong target. What a player experiences is how often they
#  run into a deposit, which is set by the NUMBER of deposits. A stock
#  EarthLike face carries 5,890 of them; the fifteen archetypes generated by
#  the old constants carried about 290 -- the same paint in twenty times fewer,
#  seventeen times bigger blobs.
#
#  _ore_radius made it worse rather than better. It treated ORE_RADIUS_AT_1024
#  as a pair tuned on a 1024 face and doubled it for a 2048 one; measured
#  against Keen, those numbers were already right for 2048, so every deposit
#  came out twice the radius and a quarter the count. Terminator and Spire were
#  generated after it landed and are the two least-wrong maps in the mod.
# Measured once, on maps or a build this replaced; no harness reproduces it.
# [estimate]
#
#  So the profile is now MEASURED from Keen's own material maps, per parent,
#  into ore_profiles.json -- count, radius range and coverage together. Keen
#  ships four distinct ore layers reused across the eight planets, and each
#  archetype gets the one belonging to the planet it inherits OreMappings from,
#  so a moon reads as ore-poor and a Mars-like reads as ore-rich because that
#  is how the parent reads.
#
#  Do not reintroduce a coverage constant here. If the density needs changing,
#  change the measured profile and say why.
# ---------------------------------------------------------------------------


def _paint_ore(rgb, name, rng, spec=None):
    """
    Scatter deposits matching the parent planet's measured ore profile.

    BACKGROUND IS 0. Keen uses 255. Both are equivalent and this is settled
    rather than assumed: MyPlanetMaterialProvider.GetMaterialForPosition looks
    the ore byte up in m_ores and yields no ore on a miss, and no definition
    anywhere declares 0 or 255, so either value means "nothing here".

    The values painted come from THIS archetype's own OreMappings, never the
    parent's. A value the archetype does not declare is invisible ore: the
    lookup misses, nothing spawns, and nothing is logged.
    """
    import json
    from . import repaint_ore as RO

    h, w, _ = rgb.shape
    rgb[:, :, 2] = 0

    if name not in ORE_PARENT:
        raise SystemExit(
            "%s has no ORE_PARENT entry. Add it. Falling back to EarthLike would "
            "paint values this archetype's OreMappings do not declare, and the ore "
            "would simply never spawn -- with nothing logged." % name)

    profiles = json.load(io.open(RO.PROFILES, encoding="utf-8"))
    prof = profiles.get(ORE_PARENT[name])
    if prof is None:
        raise SystemExit("no measured ore profile for parent %r (archetype %s)"
                         % (ORE_PARENT[name], name))

    declared = RO.declared_values()
    values = declared.get(name)
    if not values and name == "Tectonic":
        values = declared.get("Continental")
    if not values:
        raise SystemExit("%s declares no ore values in the .sbc" % name)

    # PER-WORLD ORE, PASSED IN RATHER THAN PATCHED INTO A FILE.
    #
    # The density knob used to be applied by rewriting ore_profiles.json on
    # disk before this ran and restoring it afterwards -- a shipped data file
    # mutated for the duration of a render, unsafe against two worlds at once
    # and permanently wrong if the process died in between. The spec carries
    # the same intent as an argument, and scales SIZE as well as COUNT.
    #
    # values_for is what keeps the two halves of ore honest: whatever it
    # returns is both what gets painted and what the definition declares. A
    # byte painted but not declared is ore that never spawns, with nothing
    # logged anywhere.
    if spec is not None and not spec.is_default:
        prof = spec.scaled(prof)
        values, weights = spec.values_for(values)
    else:
        weights = None

    seed = int(rng.integers(0, 2 ** 62))
    rgb[:, :, 2] = RO.paint((h, w), values, prof, seed, weights)


def _clean_mask(m):
    """
    Open then close.

    A raw threshold on depression and slope produces thousands of single-pixel
    hits -- measured 2565 bodies on one face with a median size of ONE pixel.
    That is speckle: it renders as scattered ice pixels, not lakes. Averaging
    the mask and re-thresholding high removes anything without a solid core,
    then averaging again and re-thresholding low regrows the survivors' edges.
    Result on the same face: 74 bodies, median 324 px, largest about 3km across.
    """
    m = _box_mean(m.astype(np.float64), 3) > 0.42   # open: kill speckle
    m = _box_mean(m.astype(np.float64), 3) > 0.18   # close: regrow edges
    return m


def _box_mean(a, r):
    """Mean over a (2r+1) square, via an integral image. No scipy needed."""
    a = a.astype(np.float64)
    h, w = a.shape
    pad = np.pad(a, r, mode="edge")
    ii = pad.cumsum(0).cumsum(1)
    ii = np.pad(ii, ((1, 0), (1, 0)))
    y0 = np.arange(h)[:, None]
    x0 = np.arange(w)[None, :]
    y1 = y0 + 2 * r + 1
    x1 = x0 + 2 * r + 1
    total = ii[y1, x1] - ii[y0, x1] - ii[y1, x0] + ii[y0, x0]
    return total / ((2 * r + 1) ** 2)


def _depression(hm, radius):
    """How far each pixel sits below its surroundings. Negative = a rise."""
    return _box_mean(hm, radius) - hm.astype(np.float64)

# DIAGNOSTIC. Set to an archetype name to give it uniform, known-good values
# instead of painted ones: a single material that appears in the parent's
# environment entries, and a single forest biome. If that planet grows forest
# everywhere while the painted ones stay bare, the mechanism works and the
# fault is in the painting. If it stays bare too, the fault is upstream of the
# maps entirely and no amount of repainting will help.
# RESOLVED: a uniform (Rocks_grass, forest-medium) Archipelago rendered rocky
# green ground with trees across the whole planet, which proved material,
# biome and the environment items all work. The real fault was 24-bit RGB
# output -- see write_png_rgb. Left in place because it is the fastest way to
# isolate "maps not reaching the game" from "maps wrong" if this ever recurs.
DIAGNOSTIC = {}


# Neighbourhood radius in pixels for the depression test. At 1024 per face on
# a ~90km planet this is roughly a 4km window, so it finds basins of lake scale
# rather than whole continents.
def _lake_radius(res):
    """~4km window regardless of map resolution. Was a fixed 36px, which only
    meant 4km at 1024 and would silently double the lake scale at 2048."""
    return max(4, int(round(res / 28.4)))


LAKE_RADIUS = 36  # overridden per-face via _lake_radius(res)


def _lake_thresholds(d, cfg):
    """
    Thresholds come from the whole cube, not per face.

    Per-face percentiles would put lakes on every face in equal proportion,
    including faces that are entirely mountain -- the flattest 45% of a
    mountain range is still mountain. Pooling all six faces means a face with
    no low ground correctly gets no lakes.
    Measured once, on maps or a build this replaced; no harness reproduces it.
    [estimate]
    """
    _, depr_pct, _ = cfg
    deps = []
    for face in FACES:
        hm = read_png16(os.path.join(d, face + ".png")).astype(np.float32)
        deps.append(_depression(hm, _lake_radius(hm.shape[0])).ravel())
    return np.percentile(np.concatenate(deps), depr_pct), None


# ---------------------------------------------------------------- banding
#
# THE SHIPPED SURFACE SHARE PER MATERIAL BAND, low elevation -> high.
#
# WHY THIS EXISTS
#
# Bands are normally equal slices of the 16-bit range: band = h * nb >> 16.
# That is fine while a world's terrain never changes, and it is a trap the
# moment one does. Regenerating Shattered to take the vertical walls out of it
# moved the height DISTRIBUTION as well as the shape: the plates now sit in the
# upper middle of the range with the cracks alone occupying the bottom. The
# equal slices did not move, so the top band went from 0.78% of the surface to
# 8.2% and a pale desert world grew green highlands. Nothing in the .sbc had
# changed and nothing was wrong with the ore, the rules or the seed. The world
# simply repainted itself.
# Measured once, on maps or a build this replaced; no harness reproduces it.
# [estimate]
#
# So for a world whose terrain has been regenerated, the band edges are placed
# at the height QUANTILES that reproduce the share each material had on the
# maps the mod shipped. The shape is the new one; the paint is the old one.
#
# Numbers are measured off the shipped maps, all six faces, unweighted pixel
# counts, renormalised over the six bands only -- the lake value is painted
# over the top afterwards and is not a band.
SHIPPED_BANDS = {
    "Shattered": [0.12777, 0.20193, 0.37528, 0.19782, 0.08933, 0.00786],
    # Spire's ladder is nothing like an even one and that is correct: two
    # thirds of the world is pavement, and the top band -- the frost the
    # gallery card calls "the only band on the world that is not rock" -- is
    # one pixel in a hundred thousand. Preserved as measured rather than
    # rounded up, because the alternative is deciding by accident that a world
    # should have more frost on it than it shipped with.
    "Spire":     [0.67237, 0.29085, 0.02351, 0.00888, 0.00375, 0.00063, 0.00001],
    # METHANE'S FIRST BAND IS ITS SEA, AND IT IS TIED TO THE SEA LEVEL.
    #
    # This is the one entry here that is not a measurement of what shipped. The
    # others preserve shares; this one SETS one, deliberately, and the reason is
    # that band 0 selects the MaterialGroup literally called "Methane sea"
    # (Value 255 in ProcSys_PlanetGenerators.sbc). Left on the default even
    # thirds it covered 48.8% of the surface while the sea floods 26.7%, so the
    # seabed group was painted over half a world of dry upland. 0.267 is that
    # flooded fraction at the designed level, h = 0.1200, as
    # newworlds/water_level.py measures it -- if the sea level moves, this
    # moves with it, because they are the same number wearing different
    # clothes. [checked: water_level]
    #
    # The remaining 0.733 is split so the shore group gets the coastal strip
    # and the upland group the bulk. Under the old world the split was
    # 72/25/3, which is what a world with almost no relief looks like; this one
    # has uplands worth naming.
    "Methane":   [0.267, 0.233, 0.500],
}


def _band_edges(d, key):
    """
    Height thresholds that give each band its shipped share of the surface.

    Pooled over all six faces, for the same reason _lake_thresholds pools:
    per-face quantiles would force every face to carry the same proportion of
    every material, so a face that is all crack floor would still be given a
    highland band.
    """
    hist = np.zeros(65536, np.int64)
    for face in FACES:
        hm = read_png16(os.path.join(d, face + ".png"))
        hist += np.bincount(hm.ravel(), minlength=65536)
    cum = np.cumsum(hist) / float(hist.sum())
    shares = np.asarray(SHIPPED_BANDS[key], np.float64)
    shares = shares / shares.sum()
    targets = np.cumsum(shares)[:-1]
    # searchsorted on the cumulative gives the first level at or above each
    # target share, which is the level the band must END at.
    return np.searchsorted(cum, targets).astype(np.int32)


def _base(name):
    """'Continental_B' -> 'Continental'. Variants share all configuration."""
    return name.split("_")[0]


def fbm_face(face, res, seed):
    """
    A smooth [0,1] field over one face, seamless across face edges because it
    is evaluated on the sphere rather than on the image.

    Only the hemisphere painter needs this. Everything else bands from the
    heightmap, which is already seamless by construction.
    """
    p = g.face_dirs(face, res)
    n = g.Perlin3(seed)
    v = g.fbm(n, p * 2.4, octaves=4, freq=1.0)
    return np.clip(v * 1.8 + 0.5, 0.0, 1.0)


def build(root, name, seed, spec=None, climate_paint=False, hill_span=0.15,
          sea=0.0, ice_caps=0.0, river_carving=0.0, lake_basins=0.0):
    name = name  # folder name, may carry a variant suffix
    key = _base(name)
    mats = MATERIALS[key]
    nb = len(mats)
    lut = np.array(mats, np.uint8)
    mode = BIOME[key]
    d = os.path.join(root, name)
    use_climate = (bool(climate_paint) and name not in DIAGNOSTIC
                   and key not in LONGITUDE and key not in HEMISPHERE)
    climate_data = None
    ice_cube = None
    river_cube = None
    lake_cube = None
    if use_climate:
        from . import climate as CL
        cube = {f: read_png16(os.path.join(d, f + ".png")).astype(np.float32) / 65535.0
                for f in FACES}
        src_res = next(iter(cube.values())).shape[0]
        climate_data = CL.compute_climate(cube, hill_span=hill_span, sea=sea)
        if river_carving > 1e-6 or lake_basins > 1e-6:
            from . import rivers as RV
            rc, lc = RV.compute_hydrology_masks(
                cube, sea=sea, climate=climate_data, plan_res=min(src_res, 96))
            if river_carving > 1e-6:
                river_cube = rc
            if lake_basins > 1e-6:
                lake_cube = lc
        if ice_caps > 1e-6:
            from . import cryosphere as CR
            ice_cube, _ = CR.compute_ice_mask(
                cube, strength=ice_caps, hill_span=hill_span, sea=sea,
                climate=climate_data)
    edges = None
    if not use_climate and key in SHIPPED_BANDS and name not in DIAGNOSTIC:
        if len(SHIPPED_BANDS[key]) != nb:
            raise SystemExit("%s: SHIPPED_BANDS has %d shares for %d material bands"
                             % (key, len(SHIPPED_BANDS[key]), nb))
        edges = _band_edges(d, key)
    lake_cfg = LAKES.get(key) if key not in DIAGNOSTIC else None
    if lake_cfg:
        h_thr, s_thr = _lake_thresholds(d, lake_cfg)
    for face in FACES:
        hm = read_png16(os.path.join(d, face + ".png"))
        h, w = hm.shape
        if key in LONGITUDE:
            # Star angle, not elevation. +X is the substellar direction, the
            # same convention the heightmap was generated with.
            sdir = g.face_dirs(face, w)[..., 0]
            # A little elevation mixed in so the zone edges are ragged.
            wobble = (hm.astype(np.float64) / 65535.0 - 0.5) * 0.10
            sv = sdir + wobble
            # LONGITUDE lists MATERIAL VALUES; lut is indexed by band, so
            # translate through the archetype's own value list.
            idx = np.asarray([mats.index(v) for v in LONGITUDE[key]], np.int32)
            band = np.full(sv.shape, idx[4], np.int32)
            band[sv <= -0.15] = idx[3]
            band[sv <= -0.55] = idx[4]
            band[(sv > -0.15) & (sv <= 0.15)] = idx[2]
            band[(sv > 0.15) & (sv <= 0.55)] = idx[1]
            band[sv > 0.55] = idx[0]
        elif key in HEMISPHERE:
            # Elevation banding INSIDE each hemisphere's own value list, then
            # one crest value laid over the top of both.
            cfg = HEMISPHERE[key]
            ax = np.asarray(cfg["axis"], np.float64)
            ax /= np.linalg.norm(ax)
            side = g.face_dirs(face, w) @ ax

            hn = hm.astype(np.float64) / 65535.0

            # A ragged boundary. Without this the two hemispheres meet on an
            # exact great circle, which reads as a paint error rather than as
            # dust swept up over four billion years.
            # 0.09, not 0.28. At 0.28 the noise is comparable to the dot
            # product itself over most of the globe, so instead of a ragged
            # great circle the two hemispheres interleave into patches and the
            # world reads as camouflage. The boundary wants roughening, not
            # dissolving.
            edge = (fbm_face(face, w, seed + 7717) - 0.5) * 0.09
            dark_side = (side + edge) > 0.0

            dark_idx = np.asarray([mats.index(v) for v in cfg["dark"]], np.int32)
            bright_idx = np.asarray([mats.index(v) for v in cfg["bright"]], np.int32)

            sub = ((hm.astype(np.uint32) * len(cfg["dark"])) >> 16)
            np.clip(sub, 0, len(cfg["dark"]) - 1, out=sub)

            band = np.where(dark_side, dark_idx[sub], bright_idx[sub]).astype(np.int32)
            band[hn >= cfg["crest_at"]] = mats.index(cfg["crest"])
        elif key in SHIPPED_BANDS:
            band = np.searchsorted(edges, hm.ravel(), side="right").reshape(hm.shape)
            band = band.astype(np.int32)
        else:
            band = (hm.astype(np.uint32) * nb) >> 16
        np.clip(band, 0, nb-1, out=band)
        rgb = np.zeros((h, w, 3), np.uint8)
        if name in DIAGNOSTIC:
            mat_const, bio_const = DIAGNOSTIC[name]
            rgb[:, :, 0] = mat_const
            rgb[:, :, 1] = bio_const
            write_png_rgb(os.path.join(d, face + "_mat.png"), rgb)
            continue
        # ---- ore channel ------------------------------------------------
        #
        # THIS USED TO BE `rgb[:, :, 2] = 0`, AND THAT WAS A LANDMINE.
        #
        # The shipped maps DO carry ore, and every value in them resolves
        # against the archetype's OreMappings. They were produced by an earlier
        # build that still called _paint_ore. Zeroing the channel here meant
        # re-running this script would silently strip ore off every planet in
        # the mod. [checked: claims_maps]
        #
        # THIS USED TO SAY "across all fifteen archetypes, roughly 3% of every
        # face". Two things were wrong with that. The mod ships twenty-one
        # archetypes, not fifteen. And coverage is not roughly 3% of every face
        # -- measured, it falls into groups that follow the parent planet:
        # about 3.33% for Continental, Floe and Spire, about 1.33% for Cinder,
        # Fissure and Seam, and 0.239% for Shattered. That is repaint_ore.py
        # working as designed, a moon carrying less than an earthlike world,
        # and describing it as one number hid the very thing it does.
        # The corrected figures come from [checked: claims_maps]
        #
        # The distinct-value count, 48 to 57 per archetype, did hold up.
        #
        # The two objections in the old comment have both been answered:
        #
        #   "the radius was calibrated in PIXELS at 1024, so every deposit
        #    halved in physical size at 2048" -- true, and now fixed: the radius
        #    scales with face resolution, so a deposit is the same number of
        #    METRES across whatever the map size.
        #
        #   "its values were never checked against the parents' real
        #    OreMappings" -- they have been now, on all fifteen archetypes and
        #    every value. Zero orphans. See regress/Ore.cs.
        #
        # Each archetype now declares its OWN OreMappings over exactly the value
        # set it is painted with, so ORE_VALUES must keep naming the value set of
        # the archetype's PARENT -- that is the set the definitions were
        # generated against. Change one and you must regenerate the other.
        # THE RNG THAT WAS NOT THERE.
        #
        # This line read `_paint_ore(rgb, name, rng)` against an `rng` that is
        # not assigned anywhere in this file, at module level or in this
        # function. The script could not reach its first face without raising
        # NameError, which is why the shipped maps came from an earlier build.
        #
        # Seeded per face so deposits differ between faces and are identical on
        # every re-run: an ore map that moved each time it was generated would
        # make the OreMappings in the .sbc unreproducible.
        rng = np.random.default_rng(seed + FACES.index(face) * 7919)
        _paint_ore(rgb, name, rng, spec)
        if climate_data is not None:
            from . import climate as CL
            r_ch, g_ch = CL.paint_climate_face(
                hm.astype(np.float32) / 65535.0, mats, mode, climate_data, face,
                ice_cube=ice_cube, river_cube=river_cube, lake_cube=lake_cube)
            rgb[:, :, 0] = r_ch
            rgb[:, :, 1] = g_ch
        else:
            rgb[:, :, 0] = lut[band]
            if mode == "earthlike":
                rgb[:, :, 1] = biome_face(face, w, seed)
            else:
                rgb[:, :, 1] = mode

        if lake_cfg:
            gy, gx = np.gradient(hm.astype(np.float32))
            slope_deg = _slope_degrees(hm, key)
            flat = slope_deg <= lake_cfg[2]
            # Slope is applied TWICE on purpose. Once before the morphology to
            # find the basins, and again after -- because the closing step
            # regrows each body's edge outward, and that regrowth can climb
            # onto ground the material group's own slope rule will reject.
            # Measured without this second pass: 35% of painted pixels failed,
            # some at 58 degrees.
            # Measured once, on maps or a build this replaced; no harness
            # reproduces it. [estimate]
            lake = _clean_mask((_depression(hm, _lake_radius(hm.shape[0])) >= h_thr) & flat) & flat
            rgb[:, :, 0][lake] = lake_cfg[0]
            # No vegetation on a frozen lake. Biome 0 matches no environment
            # entry on any of these parents, which is exactly what we want.
            rgb[:, :, 1][lake] = 0
        write_png_rgb(os.path.join(d, face + "_mat.png"), rgb)
    return nb


if __name__ == "__main__":
    root = sys.argv[1]
    only = sys.argv[2] if len(sys.argv) > 2 else None
    seed = int(sys.argv[3]) if len(sys.argv) > 3 else 20260815
    for i, name in enumerate(sorted(os.listdir(root))):
        if only and name != only:
            continue
        if _base(name) not in MATERIALS:
            continue
        nb = build(root, name, seed + i*104729)
        print(f"{name}: {nb} material bands, biome={BIOME[_base(name)]}")
