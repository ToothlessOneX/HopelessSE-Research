"""
Karst limestone sinkholes & arid dry-slope micro-relief on the 6-face cube.

Ported to pure Python + NumPy from PlanetwrightEngine's WorldKarstBake.cs and
DrySlopeRelief.cs:
- Karst: carbonate sediment noise gated to humid mid-elevation plateaus
  (sufficient climate runoff and below alpine freeze), carving smooth-rimmed
  doline sinkhole pits alongside weathered limestone benches/towers.
- Dry-slope relief: climate-gated to arid slopes above sea level, adding crisp
  two-scale ridged talus ribs and desert badland dissection without touching
  wet lowlands or ocean basins.
"""
import numpy as np

from . import gen_planet_maps as G
from .slope import texel_factor


def _smoothstep(lo, hi, x):
    t = np.clip((x - lo) / max(hi - lo, 1e-9), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def _eval3(noise, pts):
    return noise(pts[..., 0], pts[..., 1], pts[..., 2])


def _ridge_sq(noise, q, offset):
    v = 1.0 - np.clip(
        np.abs(_eval3(noise, q + np.asarray(offset, dtype=np.float64))),
        0.0, 1.0,
    )
    return v * v


def apply_karst_and_dry_relief(faces, seed, sea=0.0, hill_span=0.15,
                               climate=None, karst=0.0, dry_relief=0.0):
    """Apply climate-gated karst sinkholes and arid dry-slope relief to [0, 1] cube.

    Returns `faces` untouched when both `karst` and `dry_relief` are <= 1e-6.
    """
    k_str = float(karst or 0.0)
    d_str = float(dry_relief or 0.0)
    if k_str <= 1e-6 and d_str <= 1e-6:
        return faces

    karst_noise = G.Perlin3(int(seed) * 1729 + 71) if k_str > 1e-6 else None
    detail_noise = G.Perlin3(int(seed) * 31 + 719) if d_str > 1e-6 else None

    if sea > 0.0:
        sea_ref = float(sea)
    elif climate is not None and "sea_ref" in climate:
        sea_ref = float(climate["sea_ref"])
    else:
        sea_ref = float(np.percentile(
            np.concatenate([np.asarray(faces[f], dtype=np.float32).ravel()
                            for f in G.FACES]),
            20.0,
        ))

    res = next(iter(faces.values())).shape[0]
    tf = texel_factor(max(float(hill_span), 1e-4), res)
    strip = G.STRIP_ROWS

    if climate is not None:
        from .climate import _upsample_bilinear
    else:
        _upsample_bilinear = None

    out = {}
    for face in G.FACES:
        a = np.asarray(faces[face], dtype=np.float64)
        padded = G.pad_face(faces, face, pad=1, dtype=np.float64)
        gy = (padded[2:, 1:-1] - padded[:-2, 1:-1]) * 0.5
        gx = (padded[1:-1, 2:] - padded[1:-1, :-2]) * 0.5
        slope_tan = np.hypot(gx, gy) * tf

        if _upsample_bilinear is not None and "runoff_m" in climate:
            runoff = _upsample_bilinear(climate["runoff_m"][face], res).astype(np.float64)
            moist = _upsample_bilinear(climate["moist"][face], res).astype(np.float64)
        else:
            runoff = np.full((res, res), 0.25, dtype=np.float64)
            moist = np.full((res, res), 0.50, dtype=np.float64)

        delta = np.zeros_like(a, dtype=np.float64)
        above = np.maximum(0.0, a - sea_ref)

        for y0 in range(0, res, strip):
            y1 = min(y0 + strip, res)
            p = G.face_dirs(face, res, y0, y1)
            h_s = a[y0:y1]
            ab_s = above[y0:y1]
            sl_s = slope_tan[y0:y1]
            ro_s = runoff[y0:y1]
            mo_s = moist[y0:y1]

            if k_str > 1e-6:
                lat_ok = 1.0 - _smoothstep(0.76, 0.89, np.abs(p[..., 1]))
                elev_ok = _smoothstep(0.03, 0.14, ab_s) * (1.0 - _smoothstep(0.62, 0.85, h_s))
                run_ok = _smoothstep(0.055, 0.28, ro_s)
                carb = _eval3(karst_noise, p * 4.2 + np.array([1.7, -2.3, 0.8]))
                sediment_mask = _smoothstep(0.02, 0.34, carb) * lat_ok * elev_ok * run_ok
                # Favor gentler plateaus over sheer cliffs
                plateau_ok = 1.0 - _smoothstep(0.22, 0.55, sl_s)
                k_gate = sediment_mask * plateau_ok

                if np.any(k_gate > 1e-5):
                    # Doline sinkhole pits + weathered limestone tower benches
                    doline_field = _eval3(karst_noise, p * 18.0 + np.array([6.4, 3.1, -4.7]))
                    doline_pits = np.power(np.clip((0.18 - doline_field) / 0.55, 0.0, 1.0), 2.1)
                    sub_pits = np.power(
                        np.clip((0.12 - _eval3(karst_noise, p * 34.0 - np.array([2.9, 5.2, 1.3]))) / 0.45,
                                0.0, 1.0),
                        2.0,
                    )
                    towers = _ridge_sq(karst_noise, p * 11.5, (11.2, -7.4, 4.1))
                    karst_raw = -0.020 * doline_pits - 0.008 * sub_pits + 0.018 * (towers - 0.28)
                    karst_raw = np.clip(karst_raw, -0.028, 0.018)
                    delta[y0:y1] += k_str * k_gate * karst_raw

            if d_str > 1e-6:
                dry = 1.0 - _smoothstep(0.12, 0.55, mo_s)
                exposure = _smoothstep(0.08, 0.30, sl_s) * dry
                if np.any(exposure > 1e-5):
                    highland = _smoothstep(0.08, 0.45, ab_s)
                    # Coarse + fine ridged badland/talus ribs matching DrySlopeRelief.cs
                    coarse = _ridge_sq(detail_noise, p * 22.0, (5.0, -19.1, 5.7))
                    mid_c = _ridge_sq(detail_noise, p * 10.5, (9.0, -19.1, 5.7))
                    mid_f = _ridge_sq(detail_noise, p * 21.0, (20.0, -19.1, 5.7))
                    mtn_ridge = (mid_c + 0.5 * mid_f) / 1.5
                    dry_raw = (
                        exposure * 0.012 * (coarse - 0.38)
                        + exposure * highland * 0.022 * (mtn_ridge - 0.34)
                    )
                    dry_raw = np.clip(dry_raw, -0.022, 0.024)
                    delta[y0:y1] += d_str * dry_raw

        # Keep ocean floor strictly untouched while tapering cleanly above shoreline
        delta *= _smoothstep(0.0, 0.025, above)
        out[face] = np.clip(a + delta, 0.0, 1.0)

    return out
