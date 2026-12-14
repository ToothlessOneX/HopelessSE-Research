"""
Four moon-class archetypes, written against gen_planet_maps.py's idiom: a
function of unit-sphere direction vectors and a seed, evaluated in strips,
seamless by construction because nothing is ever computed per face.

WHY MOONS, AND WHY THESE FOUR

The moon pool had four entries and a system averages ten moons, so nine
moons in every system were a repeat of something and a quarter of all
two-moon planets held the same world twice. Doubling the pool halves the
arithmetic part of that; the variety re-roll takes care of the rest.

Which four is the interesting question. The existing moons are Cratered and
Basin (both Moon-parent, both grey and pocked), Glacial (Europa) and Rift
(Triton). Adding four more of the same kind would have doubled the count
without doubling the variety, so each of these is a moon the solar system
actually has and the set does not:

  CINDER    Io. A moon with NO CRATERS AT ALL, because tidal heating
            resurfaces it faster than anything can hit it. Broad flat-floored
            volcanic depressions and isolated mountains that have nothing to
            do with the volcanism. The one dry world in the moon pool.

  SEAM      Iapetus. An equatorial ridge thirteen kilometres high running
            most of the way round the world, and hemispheres of completely
            different albedo. The ridge is the best landmark in the mod: you
            can navigate by it from orbit.

  FISSURE   Enceladus. Fresh ice, almost no craters over one pole, and four
            long parallel fractures cut deep into it. The other pole is old
            and cratered, so the two halves are legibly different ages.

  FLOE      Sputnik Planitia on Pluto. A convecting nitrogen-ice plain that
            tessellates into polygonal cells twenty to forty kilometres
            across, each bounded by a trough, ringed by chaotic water-ice
            mountains. Nothing else in the set has a tessellation, and the
            cellular primitive Spire needed is exactly the tool for it.

Every one of these is a real thing about a real body, not a texture idea.
"""
import numpy as np

from . import gen_planet_maps as g
from .gen_planet_maps import Perlin3, fbm, ridged, warp, craters
from .newarch import _cell_hash


# ---------------------------------------------------------------------------
#  A cellular TESSELLATION, as opposed to Spire's cellular TOWERS
# ---------------------------------------------------------------------------

def worley_cells(p, freq, seed):
    """
    Distance to the nearest cell centre, and the gap to the second nearest.

    Spire wanted the first of those: distance to a point makes isolated
    towers. A convection plain wants the SECOND. F2-F1 is small exactly on
    the boundary between two cells and large in the middle of one, so
    thresholding it draws the boundary NETWORK -- a closed tessellation of
    polygons rather than a field of blobs.

    Returns (f1, f2 - f1).
    """
    x = p[..., 0] * freq
    y = p[..., 1] * freq
    z = p[..., 2] * freq
    xi = np.floor(x).astype(np.int64)
    yi = np.floor(y).astype(np.int64)
    zi = np.floor(z).astype(np.int64)

    best = np.full(x.shape, 1e18)
    second = np.full(x.shape, 1e18)

    for dx in (-1, 0, 1):
        for dy in (-1, 0, 1):
            for dz in (-1, 0, 1):
                cx, cy, cz = xi + dx, yi + dy, zi + dz
                jx, jy, jz = _cell_hash(cx, cy, cz, seed)
                d = ((x - (cx + jx)) ** 2 +
                     (y - (cy + jy)) ** 2 +
                     (z - (cz + jz)) ** 2)
                # Keep the two smallest. Order matters: push the old best down
                # into second before overwriting it.
                closer = d < best
                second = np.where(closer, best, np.minimum(second, d))
                best = np.where(closer, d, best)

    f1 = np.sqrt(best)
    f2 = np.sqrt(second)
    return f1, f2 - f1


# ---------------------------------------------------------------------------
#  CINDER -- Io
# ---------------------------------------------------------------------------

def cinder(p, seed):
    """
    A tidally heated volcanic moon. NO CRATERS: the surface is younger than
    anything that could have hit it.

    Three things make it read as Io rather than as generic volcanic ground:

      PATERAE, not cones. Io's volcanoes are collapse depressions with flat
      floors and steep scalloped walls -- the opposite of a shield volcano.
      They are cut into the plain, so they are subtracted, and their floors
      are clamped flat rather than allowed to come to a point.

      MOUNTAINS THAT ARE NOT VOLCANOES. Io's peaks are crustal blocks tilted
      up by compression, isolated and steep, and they have no spatial
      relationship to the paterae at all. So they come from an independent
      field with an independent seed -- deliberately NOT masked against the
      volcanic one, which is the shortcut that would make them look like
      cones.

      PLAINS THAT ARE ACTUALLY FLAT. Repeated resurfacing buries relief.
      The base field is compressed hard so the ground between features reads
      as a floodplain and the features stand out of it.
    """
    n = Perlin3(seed)
    q = warp(n, p * 1.1, 0.20, 0.8)

    # Flood plains: low relief, gently lobed by successive flows.
    base = fbm(n, q, octaves=7, freq=1.0, gain=0.44)
    plain = np.sign(base) * np.abs(base) ** 1.6 * 0.30

    # Paterae. Cut in, flat-floored, with a scalloped rather than circular
    # edge -- the radius is perturbed by a high-frequency field so the walls
    # break into arcs the way a collapse scarp does.
    rng = np.random.default_rng(seed + 501)
    centres = rng.normal(size=(46, 3))
    centres /= np.linalg.norm(centres, axis=1, keepdims=True)
    radii = 0.055 * (0.26 / 0.055) ** rng.random(46)

    scallop = fbm(n, p * 9.0 + 71.0, octaves=3, freq=1.0)
    pat = np.zeros(p.shape[:-1])
    for k in range(len(centres)):
        # Bound the work by the DOT PRODUCT before taking any arccos. Forty-six
        # full-array arccos calls per strip was the single slowest thing in the
        # whole map pipeline -- eight minutes a world against forty seconds for
        # the next worst -- and all but a few percent of it was spent on points
        # nowhere near the patera.
        cosang = p @ centres[k]
        reach = min(radii[k] * 1.45, 3.10)
        near = cosang > np.cos(reach)
        if not near.any():
            continue

        ang = np.arccos(np.clip(cosang[near], -1.0, 1.0))
        r = radii[k] * (1.0 + scallop[near] * 0.35)
        d = ang / np.maximum(r, 1e-6)

        # Flat floor across the middle, steep wall over the last fifth.
        wall = np.clip((1.0 - d) / 0.20, 0.0, 1.0)
        depth = -wall * 0.42 * (radii[k] / 0.26) ** 0.30

        # DEEPEST WINS; THEY DO NOT ADD. Two overlapping calderas are not twice
        # as deep as one -- the second collapse happened into the floor the
        # first one left. Summing them made a handful of stacked pits nearly
        # twice as deep as anything else on the world, and since the whole map
        # is normalised to its own range those few pits were squeezing every
        # other feature into six percent of the sixteen bits available.
        pat[near] = np.minimum(pat[near], depth)

    # Tectonic massifs: isolated, steep, unrelated to the volcanism.
    mtn_field = ridged(n, warp(n, p * 2.3 + 311.0, 0.30, 1.2), octaves=7, freq=1.0)
    where = fbm(n, p * 1.7 + 907.0, octaves=4, freq=1.0)
    stands = np.clip((where - 0.16) * 7.0, 0.0, 1.0)
    massif = np.maximum(mtn_field, 0.0) ** 2.2 * stands * 0.95

    return plain + pat + massif


# ---------------------------------------------------------------------------
#  SEAM -- Iapetus
# ---------------------------------------------------------------------------

def seam(p, seed):
    """
    A heavily cratered moon carrying a continuous ridge along its equator.

    THE RIDGE IS THE POINT and it is placed by construction, not hoped for
    out of noise: Iapetus's runs within a couple of degrees of the equator
    for well over a thousand kilometres, which no noise field will ever do
    by accident. Its height is modulated along its length and it fades out
    over one stretch, because a ridge of constant height all the way round
    reads as a manufactured object rather than as terrain.

    The cratering is applied UNDER the ridge and then suppressed on top of
    it, since the ridge is younger than most of the surface.
    """
    n = Perlin3(seed)

    base = fbm(n, p * 1.2, octaves=7, freq=1.0) * 0.30
    big = craters(p, seed + 31, 20, 0.14, 0.40, depth=1.05)
    mid = craters(p, seed + 32, 170, 0.04, 0.14, depth=0.65)
    small = craters(p, seed + 33, 800, 0.011, 0.04, depth=0.40)
    ground = base + big * 0.85 + mid * 0.55 + small * 0.38

    # Latitude from the equator, in radians.
    lat = np.arcsin(np.clip(p[..., 1], -1.0, 1.0))

    # Longitude, so the ridge can vary along its length and stop somewhere.
    lon = np.arctan2(p[..., 2], p[..., 0])

    # Cross-section: a narrow crest with shoulders. The exponent on the
    # gaussian gives it a flatter top and steeper flanks than a plain bell,
    # which is what the profile actually looks like.
    width = 0.070 + 0.026 * np.sin(lon * 3.0 + 1.1)
    crest = np.exp(-np.abs(lat / width) ** 1.6)

    # Along-length modulation: height varies, and one arc is missing.
    along = 0.62 + 0.38 * (0.5 + 0.5 * np.sin(lon * 2.0 + 0.4))
    gap = 1.0 - np.exp(-((np.cos(lon - 2.2) - 1.0) / 0.55) ** 2)
    rough = 1.0 + fbm(n, p * 4.0 + 53.0, octaves=4, freq=1.0) * 0.30

    ridge = crest * along * gap * rough * 0.88

    # The ridge is younger: flatten the craters it sits on.
    return ground * (1.0 - np.clip(crest * gap, 0.0, 0.9)) + ridge


# ---------------------------------------------------------------------------
#  FISSURE -- Enceladus
# ---------------------------------------------------------------------------

def fissure(p, seed):
    """
    Fresh ice over one pole, old cratered ice over the other, and four long
    parallel fractures cut deep into the fresh half.

    THE TWO HALVES MUST BE LEGIBLY DIFFERENT AGES. That is the thing about
    Enceladus worth putting in a game: you can see, standing on it, which
    end of the world is new. So the crater fields are weighted by latitude
    rather than scattered evenly, and the fresh half is smoothed rather than
    merely less cratered.

    The fractures are placed as four parallel arcs -- small circles, not great ones: a non-zero level set of
    a linear function on a sphere is a small circle, and none of the four
    offsets is zero. Two great circles cannot be parallel in any case, not found in
    noise, for the same reason as Seam's ridge: parallel is not something a
    noise field does.
    """
    n = Perlin3(seed)
    q = warp(n, p * 1.3, 0.18, 0.9)

    s = p[..., 1]                     # +1 north pole, -1 south
    old = np.clip((s + 0.15) / 0.55, 0.0, 1.0)      # 1 over the old pole

    base = fbm(n, q, octaves=7, freq=1.0) * 0.22
    pits = (craters(p, seed + 41, 24, 0.10, 0.30, depth=0.95) * 0.8 +
            craters(p, seed + 42, 220, 0.03, 0.10, depth=0.6) * 0.5)
    ground = base + pits * old

    # Fresh plains: smoothed, with the fine ridges of a resurfaced sheet.
    fresh = (1.0 - old)
    plains = fbm(n, q * 2.6 + 13.0, octaves=5, freq=1.0, gain=0.40) * 0.06
    ground = ground * (1.0 - fresh * 0.75) + plains * fresh

    # Four parallel fractures over the fresh pole. Each is a great circle
    # offset from a common axis, so they stay parallel the whole way.
    axis = np.array([0.32, -0.90, 0.30])
    axis /= np.linalg.norm(axis)
    perp = np.cross(axis, np.array([0.0, 0.0, 1.0]))
    perp /= np.linalg.norm(perp)

    proj = p @ perp
    wander = fbm(n, p * 2.2 + 401.0, octaves=3, freq=1.0) * 0.030

    cut = np.zeros(p.shape[:-1])
    for k, offset in enumerate((-0.105, -0.035, 0.035, 0.105)):
        d = proj - offset + wander
        cut += np.exp(-((d / 0.017) ** 2)) * (0.85 - 0.06 * abs(k - 1.5))

    # Only over the fresh half, and only near the pole they radiate from.
    reach = np.clip((-s - 0.10) / 0.45, 0.0, 1.0)
    h = ground - cut * reach * 0.30

    # Flat-floored, like a graben rather than a V.
    floor = h < -0.16
    h[floor] = -0.16 + (h[floor] + 0.16) * 0.18
    return h


# ---------------------------------------------------------------------------
#  FLOE -- Sputnik Planitia
# ---------------------------------------------------------------------------

def floe(p, seed):
    """
    A convecting ice plain that tessellates into polygonal cells, ringed by
    chaotic mountains.

    THE CELLS ARE THE WHOLE POINT and they need the SECOND nearest cell
    centre, not the first. Distance to one point gives blobs; the gap between
    the two nearest distances is near zero exactly along the line equidistant
    from both, so it draws the boundary NETWORK and the polygons close.

    Each cell is very slightly domed, because that is what a convection cell
    does -- it rises in the middle -- and the boundary is a trough. Getting
    that the wrong way round gives a waffle, not a plain.

    The plain sits in a basin. Outside it the ground is chaotic ice massif,
    and the transition is a scarp rather than a fade.
    """
    n = Perlin3(seed)

    # Where the basin is: one broad low region, not centred on an axis.
    axis = np.array([0.45, 0.28, -0.85])
    axis /= np.linalg.norm(axis)
    ang = np.arccos(np.clip(p @ axis, -1.0, 1.0))
    edge = fbm(n, p * 1.9 + 77.0, octaves=4, freq=1.0) * 0.22
    inside = np.clip((0.95 + edge - ang) / 0.13, 0.0, 1.0)

    # Chaotic ice highlands outside.
    q = warp(n, p * 1.5, 0.32, 1.1)
    massif = ridged(n, q, octaves=8, freq=1.0) * 0.50 + \
        fbm(n, q * 0.9 + 5.0, octaves=6, freq=1.0) * 0.30

    # The plain: cells, each domed, troughs on the boundaries.
    f1, gap = worley_cells(p, 17.0, seed + 61)
    trough = np.exp(-((gap / 0.070) ** 2))
    dome = np.clip(gap / 0.35, 0.0, 1.0) ** 0.7
    plain = dome * 0.045 - trough * 0.075

    # A little large-scale relief so the plain is not a perfect disc, and the
    # fine granular texture of sublimating ice.
    plain += fbm(n, p * 2.2 + 131.0, octaves=4, freq=1.0) * 0.030
    plain += fbm(n, p * 12.0 + 211.0, octaves=3, freq=1.0) * 0.008

    # The basin floor sits well below the highlands.
    return massif * (1.0 - inside) + (plain - 0.30) * inside


ARCHETYPES = {
    "Cinder":  cinder,
    "Seam":    seam,
    "Fissure": fissure,
    "Floe":    floe,
}
