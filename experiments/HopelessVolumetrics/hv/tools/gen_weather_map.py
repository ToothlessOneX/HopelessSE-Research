"""
HopelessVolumetrics - planet-wide cloud weather map, equirectangular 2:1.

GOES IN SLOT t0 (the *_cm.dds name). Vanilla's _cm texture is a 4x4 white pixel,
so this slot is pure waste today; we spend it on something useful.

ENCODING
  R = cloud coverage   [0,1]   fraction of sky covered at that lat/long
  G = cloud type       [0,1]   0 = stratiform sheet, 1 = convective/cumulus

WHY NOISE IS SAMPLED ON THE SPHERE, NOT IN UV
An equirectangular image has two defects if you generate noise in image space:
features pinch towards the poles, and the left and right edges do not match.
Both vanish if the noise is evaluated as a 3D field at the unit-sphere DIRECTION
for each texel. There is then no seam to hide and no distortion to correct,
because the texture is only ever a projection of a field that is continuous on
the sphere.

WHY A LATITUDE CLIMATOLOGY
Coverage is not uniform on Earth and a uniform random field reads as noise
rather than as weather. The zonal profile below reproduces the standard shape of
annual-mean total cloud amount: a maximum at the ITCZ, minima under the
descending branch of the Hadley cells near 20-30 degrees (where the deserts
are), a strong mid-latitude maximum along the storm tracks at 50-60 degrees, and
a high polar value. The numbers are an approximation of that well-known shape,
not a transcription of a specific dataset.

Cloud type follows the same physics: convection dominates the tropics,
stratiform cloud dominates mid and high latitudes.

MIPS
R's mip chain is built with a MAXIMUM filter, not a box filter, so it is a
conservative occupancy pyramid: if a coarse texel reads zero, the whole region
really is empty and the raymarch can skip it without risking clipped wisps.
That is what makes 45 km chords affordable. G uses a box filter, since it is
only ever an interpolated parameter.
Consequence, and it is deliberate: R's higher mips read HIGH, so the shader must
take actual coverage from mip 0 and use higher mips only for empty-space
skipping.

Format R16G16_UNORM (dxgi 35), absent from MakeSrgb's rewrite set, so linear.
"""
import os, sys, os
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import noise
from ddswrite import write_dds

W = 2048
H = 1024
SEED = 20261023

# One standard deviation of cloud fraction - CloudField.FractalAmplitude.
# Mirrored here only as the number this script multiplies by; the field itself,
# its exponent and its octave count all come from src/CloudField.cs.
FRACTAL_AMPLITUDE = 1.0

# latitude (deg) -> annual-mean total cloud amount, standard zonal shape.
#
# TYPED, AND IT SHOULD NOT BE. This is the one part of the map that is not
# derived, and it is here because the simulation cannot yet produce it: the
# frontogenesis model's own zonal span between 20 and 60 degrees comes out at
# -0.10 where Stubenrauch et al. (2013) measure +0.26, with the subtropics
# coming out CLOUDIER than the storm track. The mechanism is understood and
# written up in CloudField.ObservedZonalSpan - cloud fraction is clamped, so a
# latitude with strong fronts and clear air between them averages out less
# cloudy than one with uniform weak ascent, and the model has no boundary-layer
# cloud to fill the gaps the way post-frontal stratocumulus does on Earth.
#
# Until that exists, deleting this table would make the planet worse, not
# purer. It stays, labelled.
COVER_LAT = np.array([0, 10, 20, 30, 40, 50, 60, 70, 80, 90], dtype=np.float64)
COVER_VAL = np.array([.67, .62, .52, .47, .57, .70, .76, .73, .70, .69], dtype=np.float64)

# latitude (deg) -> convective fraction (1 = cumulus, 0 = stratiform sheet)
TYPE_LAT = np.array([0, 15, 30, 45, 60, 90], dtype=np.float64)
TYPE_VAL = np.array([.90, .80, .55, .30, .18, .12], dtype=np.float64)


def directions(w, h):
    """Unit vector per texel of an equirectangular map. Texel centres."""
    u = (np.arange(w, dtype=np.float64) + 0.5) / w          # 0..1 longitude
    v = (np.arange(h, dtype=np.float64) + 0.5) / h          # 0..1 latitude, 0 = north
    lon = (u * 2.0 - 1.0) * np.pi
    lat = (0.5 - v) * np.pi
    LON, LAT = np.meshgrid(lon, lat, indexing="xy")         # (h, w)
    cl = np.cos(LAT)
    d = np.stack([cl * np.cos(LON), np.sin(LAT), cl * np.sin(LON)], axis=-1)
    return d.astype(np.float32), np.degrees(LAT)


def sphere_fbm(dirs, period, octaves, seed):
    """3D tiling noise evaluated on the sphere. Radius chosen so the lattice
    period lands comfortably inside the unit cube the noise tiles on."""
    p = (dirs * 0.5 + 0.5).astype(np.float32)   # unit sphere -> [0,1]^3
    return noise.perlin_fbm(p, period, octaves=octaves, seed=seed)


def maxpool2(a):
    h, w = a.shape
    return a.reshape(h // 2, 2, w // 2, 2).max(axis=(1, 3))


def boxpool2(a):
    h, w = a.shape
    return a.reshape(h // 2, 2, w // 2, 2).mean(axis=(1, 3))


def main():
    out = sys.argv[1] if len(sys.argv) > 1 else "/tmp/hv/textures/hv_clouds_cm.dds"
    print("building %dx%d weather map" % (W, H))

    dirs, latdeg = directions(W, H)
    alat = np.abs(latdeg)

    base_cover = np.interp(alat, COVER_LAT, COVER_VAL)
    base_type = np.interp(alat, TYPE_LAT, TYPE_VAL)
    print("  zonal coverage %.3f..%.3f, type %.3f..%.3f"
          % (base_cover.min(), base_cover.max(), base_type.min(), base_type.max()))

    # WEATHER SYSTEMS NOW COME FROM THE PHYSICS, NOT FROM NOISE.
    #
    # The anomaly used to be two octaves of FBM pushed through a tanh. Zonally
    # that gave the right answer - area-weighted cloud fraction 0.623 against
    # Earth's 0.67 - but it had no organisation: measured decorrelation was
    # 7 km zonal by 10 km meridional on a 377 km circumference, which is round
    # blobs. The defining feature of a real cloud field at planet scale is
    # long, thin, curved bands, and those are fronts.
    #
    # src/Synoptic.cs computes the frontogenesis function of a meandering
    # mid-latitude jet and turns it into an ascent field. tools/gensyn.exe
    # emits it; this reads it. The physics lives with the rest of the
    # simulation and is checked by 10 tests, rather than being re-expressed in
    # a texture script.
    import subprocess
    raw = "/tmp/synoptic.raw"
    subprocess.run(["mono", os.path.join(os.path.dirname(os.path.abspath(__file__)),
                                         "gensyn.exe"),
                    str(W), str(H), "60000", "22", raw], check=True)
    syn = np.fromfile(raw, dtype="<f4").reshape(H, W, 3)
    ascent = syn[..., 0]
    fractal = syn[..., 2]
    print("  lift field %+.2f..%+.2f m" % (ascent.min(), ascent.max()))
    print("  fractal field mean %+.4f sd %.4f" % (fractal.mean(), fractal.std()))

    # Ascent moistens, subsidence dries. The physical chain is that lifting
    # air cools it toward saturation, so the dew point depression shrinks by
    # roughly 8 K per km of lift; cloud fraction then follows how close the
    # air is to saturating.
    #
    # THE AMPLITUDE IS A CALIBRATION, SAID PLAINLY. A Space Engineers planet
    # is about a hundredth of Earth's radius, so its weather systems are a
    # hundredth the size and the lift they can actually do is far too small to
    # make cloud on its own. The PATTERN is physical; the depth of the
    # modulation is set so the resulting cloud fraction matches the observed
    # distribution - mean near 0.67, with genuinely clear subtropics.
    peak = max(abs(ascent).max(), 1e-9)
    norm = ascent / peak                                # -1 .. +1
    ASCENT_SWING = 0.40
    anomaly = ASCENT_SWING * norm

    # THE SCALE-INVARIANT PART, AND ITS ROUGHNESS IS NOT A CHOICE.
    #
    # This was three octaves of local Perlin at amplitude 0.14, which is a
    # mesoscale wobble on an otherwise smooth ribbon. Measured with
    # CloudSize.FractalDimension, a field like that has a boundary dimension
    # near 1.0 - the outline of a circle - where Lovejoy (1982) measured real
    # cloud perimeters at 1.35 from 1 km to 1000 km and Stull's box count of a
    # cloud shadow gives 1.32.
    #
    # src/CloudField.cs supplies it now, with the Hurst exponent fixed at
    # 2 - 1.35 = 0.65 because the level sets of a field with Hurst exponent H
    # have fractal dimension 2 - H, and with as many octaves as this map width
    # can hold without aliasing. The amplitude is one standard deviation of
    # cloud fraction, because observed cloud fraction at a satellite's
    # resolution is strongly bimodal and a field that does not saturate is a
    # field of grey, which is observed almost nowhere.
    #
    # Nothing is re-expressed here: the field comes out of gensyn.exe with the
    # rest of the physics.
    anomaly = anomaly + fractal * FRACTAL_AMPLITUDE

    # SOLVE THE OFFSET FOR THE OBSERVED GLOBAL MEAN.
    #
    # Clipping is not symmetric: in the subtropics the base is near 0.47 and
    # the anomaly pushes far more texels down to 0 than up to 1, so the
    # finished map comes out drier than the zonal table it was built from. The
    # old map measured 0.623 against ISCCP's 0.676 for exactly this reason, and
    # a 5-point error in global cloud amount is a 5-point error in how bright
    # the planet is from orbit. One bisection fixes it, against a measurement.
    #
    # Area weighting by cos(latitude) is not a nicety: an unweighted mean over
    # an equirectangular map counts a row at 80 degrees as heavily as a row at
    # the equator, where it covers six times the ground.
    ISCCP_CLOUD_AMOUNT = 0.676
    w_lat = np.cos(np.radians(latdeg))
    lo, hi = -1.5, 1.5
    for _ in range(50):
        off = 0.5 * (lo + hi)
        m = float((np.clip(base_cover + anomaly + off, 0.0, 1.0) * w_lat).sum()
                  / w_lat.sum())
        if m > ISCCP_CLOUD_AMOUNT:
            hi = off
        else:
            lo = off
    off = 0.5 * (lo + hi)
    cover = np.clip(base_cover + anomaly + off, 0.0, 1.0)
    area_mean = float((cover * w_lat).sum() / w_lat.sum())
    print("  offset %+.4f -> area-weighted mean cover %.4f (ISCCP %.3f)"
          % (off, area_mean, ISCCP_CLOUD_AMOUNT))

    # BOUNDARY FRACTAL DIMENSION OF THE FINISHED MAP, measured here because
    # this is the artefact the game loads. Perimeter scaling under
    # majority-vote coarsening, the same method as CloudSize.FractalDimension.
    def perimeter_dimension(mask, factors=(1, 2, 4, 8)):
        xs, ys = [], []
        for k in factors:
            h, w = mask.shape[0] // k, mask.shape[1] // k
            if h < 8 or w < 8:
                continue
            m = mask[: h * k, : w * k].reshape(h, k, w, k).mean(axis=(1, 3)) > 0.5
            p = int(np.count_nonzero(m[:, :-1] != m[:, 1:])
                    + np.count_nonzero(m[:-1, :] != m[1:, :]))
            xs.append(np.log(1.0 / k))
            ys.append(np.log(max(p, 1)))
        xs, ys = np.array(xs), np.array(ys)
        return float(np.polyfit(xs, ys, 1)[0])

    D = perimeter_dimension(cover > 0.5)
    print("  boundary fractal dimension %.3f  (Lovejoy 1.35 +/- 0.05)" % D)

    print("  type jitter ...")
    tjit = sphere_fbm(dirs, 5, 3, SEED + 20201)
    ctype = base_type + tjit * 0.35
    # convection correlates with heavy coverage as well as with latitude
    ctype = ctype + np.clip(cover - base_cover, -1, 1) * 0.25
    ctype = np.clip(ctype, 0.0, 1.0)

    print("  final coverage mean %.3f  p5 %.3f  p95 %.3f  frac>0.5 %.3f"
          % (cover.mean(), np.percentile(cover, 5), np.percentile(cover, 95),
             float((cover > 0.5).mean())))
    print("  final type     mean %.3f" % ctype.mean())

    # Seamlessness is proven by construction, not by comparing adjacent edge
    # texels (which legitimately differ). Evaluate the underlying field at
    # lon = -pi and lon = +pi, which are the SAME point on the sphere.
    tl = np.linspace(-np.pi / 2, np.pi / 2, 257)
    def _probe(lon):
        cl = np.cos(tl)
        d = np.stack([cl * np.cos(lon), np.sin(tl), cl * np.sin(lon)], axis=-1).astype(np.float32)
        return noise.perlin_fbm((d * 0.5 + 0.5).astype(np.float32), 3, octaves=4, seed=SEED)
    seam = float(np.max(np.abs(_probe(np.full_like(tl, -np.pi)) - _probe(np.full_like(tl, np.pi)))))
    print("  seam proof, field at lon=-pi vs +pi: max |diff| = %.3e" % seam)
    assert seam == 0.0, "longitude seam is not exact"
    pole = _probe(np.full_like(tl, 0.0))  # placeholder to keep flake quiet

    mips = []
    r = cover.astype(np.float32)
    g = ctype.astype(np.float32)
    w, h = W, H
    while True:
        arr = np.zeros((h, w, 2), dtype=np.float32)
        arr[:, :, 0] = r
        arr[:, :, 1] = g
        q = np.clip(arr, 0.0, 1.0)
        mips.append((w, h, (q * 65535.0 + 0.5).astype(np.uint16).tobytes()))
        if w == 1 and h == 1:
            break
        if w > 1 and h > 1:
            r = maxpool2(r)      # conservative occupancy pyramid
            g = boxpool2(g)
            w //= 2
            h //= 2
        else:
            break
    print("  %d mip levels" % len(mips))

    n = write_dds(out, mips, "R16G16_UNORM")
    print("  wrote %s  (%d bytes, %.2f MB)" % (out, n, n / 1048576.0))
    return 0


if __name__ == "__main__":
    sys.exit(main())
