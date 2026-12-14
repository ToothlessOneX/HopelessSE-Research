"""
Shallow-ice polar & alpine ice cap accumulation, flow, and snow/ice mask.

Ported to pure Python + NumPy from PlanetwrightEngine's WorldCryosphere.cs:
- Seasonal 12-month positive-degree-day snow accumulation vs ablation driven
  by terrain/climate.py (mean_c, warm_c, rain_m).
- Calving sink on open oceans so oceans do not freeze into flat solid plates.
- Vectorized shallow-ice diffusive flow across the 6-face spherical 8-neighbour
  graph (terrain/rivers._get_graph) with strict outflow budget capping
  (<= 0.22 * thickness) so ice sheets spread smoothly across cube edges and
  never oscillate or go negative.
"""
import math
import numpy as np

from . import gen_planet_maps as G
from . import climate as CL
from . import rivers as RV
from . import tectonics as TC

ICE_DENSITY = 917.0
WATER_DENSITY = 1027.0
FREEZING_C = -1.8
MONTHS = 12


def compute_ice_mask(faces, strength=0.0, hill_span=0.15, sea=0.0,
                     climate=None, plan_res=64, steps=48):
    """Run shallow-ice spinup on the 6-face spherical graph.

    Returns (ice_norm_cube, r) where ice_norm_cube is dict[face -> float32 (r, r)]
    in [0, 1] representing grounded polar/alpine ice coverage & thickness,
    or (None, 0) if strength <= 0.
    """
    s = float(strength or 0.0)
    if s <= 1e-6:
        return None, 0

    src_res = next(iter(faces.values())).shape[0]
    work, r = RV._downsample_cube(faces, min(src_res, int(plan_res)))
    n2 = r * r
    nb, dist, area = RV._get_graph(r)

    if climate is None:
        climate = CL.compute_climate(work, hill_span=hill_span, sea=sea, climate_res=r)

    h_flat = np.concatenate([work[f].ravel() for f in G.FACES]).astype(np.float64)
    if sea > 0.0:
        sea_ref = float(sea)
    else:
        sea_ref = float(climate.get("sea_ref", np.percentile(h_flat, 25.0)))

    ocean = h_flat < sea_ref
    elev_scale_m = max(1500.0, 30000.0 * float(hill_span))
    bed_m = (h_flat - sea_ref) * elev_scale_m

    # Assemble climate fields at working resolution r
    mean_parts, warm_parts, rain_parts = [], [], []
    for f in G.FACES:
        mean_parts.append(CL._upsample_bilinear(climate["mean_c"][f], r).ravel())
        warm_parts.append(CL._upsample_bilinear(climate["warm_c"][f], r).ravel())
        rain_parts.append(CL._upsample_bilinear(climate["rain_m"][f], r).ravel())

    mean_c = np.concatenate(mean_parts).astype(np.float64)
    warm_c = np.concatenate(warm_parts).astype(np.float64)
    rain_m = np.concatenate(rain_parts).astype(np.float64)
    amp = np.maximum(0.0, warm_c - mean_c)

    # 12-month snow fraction & positive-degree-day ablation (WorldCryosphere.cs)
    snow_frac = np.zeros_like(mean_c)
    pdd = np.zeros_like(mean_c)
    days_per_month = 365.25 / float(MONTHS)
    for m in range(MONTHS):
        phase = math.cos(2.0 * math.pi * m / float(MONTHS))
        t_m = mean_c + amp * phase
        snow_frac += np.clip((2.0 - t_m) / 4.0, 0.0, 1.0) / float(MONTHS)
        pdd += np.maximum(0.0, t_m) * days_per_month

    # Scale precipitation slightly by strength so slider smoothly expands/shrinks caps
    accum = np.where(ocean, 0.0, rain_m * snow_frac * (1000.0 / ICE_DENSITY) * (0.65 + 0.70 * s))
    ablation = 0.004 * pdd * (1000.0 / ICE_DENSITY)
    ablation = np.where(ocean, ablation + 0.45 + np.maximum(0.0, mean_c - FREEZING_C) * 0.5, ablation)

    thickness = np.zeros_like(h_flat)
    dt_yr = 120.0
    calve_decay = math.exp(-dt_yr / 600.0)
    # Physical cell step in metres for diffusive spreading
    cell_m = max(120.0, (2.0 * math.pi * 60000.0) / (4.0 * r))
    dist_m = dist.astype(np.float64) * cell_m
    area_f = area.astype(np.float64)

    for _ in range(int(steps)):
        snow = accum * dt_yr
        lost = np.minimum(thickness + snow, ablation * dt_yr)
        rem = thickness + snow - lost
        rem = np.where(ocean, rem * calve_decay, rem)
        thickness = np.maximum(0.0, rem)

        if not np.any(thickness > 0.5):
            continue

        surface = bed_m + thickness
        # Outflow across 8 spherical neighbours where surface slopes downhill
        s_nb = surface[nb]
        slope = np.maximum(0.0, (surface[:, None] - s_nb) / dist_m)
        # Shallow-ice velocity scaling (Glen's law reduced-order proxy)
        vel = np.minimum(600.0, 24.0 * np.power(thickness[:, None] / 500.0, 4.0) * np.power(slope / 0.01, 3.0))
        pot_rate = thickness[:, None] * vel * np.sqrt(area_f[:, None]) * 0.25 * (1.0 / cell_m)
        # Stability cap per direction (prevents surface inversion)
        stable_rate = np.maximum(0.0, surface[:, None] - s_nb) / (8.0 * dt_yr)
        rates = np.minimum(pot_rate, stable_rate)
        rates = np.where(slope > 0.0, rates, 0.0)

        total_rate = rates.sum(axis=1)
        # Hard outflow cap: never move more than 22% of cell thickness in one step
        active = total_rate > 1e-9
        factor = np.zeros_like(total_rate)
        factor[active] = np.minimum(dt_yr, 0.22 * thickness[active] / total_rate[active])

        outflow = rates * factor[:, None]
        next_t = thickness - outflow.sum(axis=1)
        # Conservation-weighted scatter add onto spherical neighbour cells
        vol_moved = outflow * area_f[:, None]
        np.add.at(next_t, nb.ravel(), (vol_moved / area_f[nb]).ravel())
        thickness = np.maximum(0.0, next_t)

    # Keep grounded land/coastal ice caps; suppress open deep-water noise
    grounded = np.where(h_flat >= sea_ref - 0.005, thickness, 0.0)
    ice_norm = np.clip(grounded / 900.0, 0.0, 1.0)

    ice_cube = {}
    for fi, f in enumerate(G.FACES):
        ice_cube[f] = ice_norm[fi * n2:(fi + 1) * n2].reshape(r, r).astype(np.float64)

    # One cube-padded smooth pass feathers glacier termini cleanly across borders
    smoothed = {}
    for f in G.FACES:
        p = G.pad_face(ice_cube, f, pad=1, dtype=np.float64)
        smoothed[f] = (
            p[1:-1, 1:-1] * 0.50
            + (p[:-2, 1:-1] + p[2:, 1:-1] + p[1:-1, :-2] + p[1:-1, 2:]) * 0.08
            + (p[:-2, :-2] + p[:-2, 2:] + p[2:, :-2] + p[2:, 2:]) * 0.045
        ).astype(np.float32)

    return smoothed, r


def apply_ice_caps(faces, strength=0.0, hill_span=0.15, sea=0.0,
                   climate=None, plan_res=64, steps=48):
    """Add shallow-ice polar & alpine ice sheet domes to a 6-face [0, 1] cube.

    Returns (out_faces, ice_norm_cube). If strength <= 0, returns (faces, None).
    """
    s = float(strength or 0.0)
    if s <= 1e-6:
        return faces, None

    ice_cube, r = compute_ice_mask(
        faces, strength=s, hill_span=hill_span, sea=sea,
        climate=climate, plan_res=plan_res, steps=steps)
    if ice_cube is None:
        return faces, None

    src_res = next(iter(faces.values())).shape[0]
    delta_scale = 0.045 * s
    delta_cube = {f: ice_cube[f].astype(np.float64) * delta_scale for f in G.FACES}

    out = {}
    strip = G.STRIP_ROWS
    for f in G.FACES:
        base = np.asarray(faces[f], dtype=np.float64)
        if src_res == r:
            out[f] = np.clip(base + delta_cube[f], 0.0, 1.0)
        else:
            d_full = np.empty((src_res, src_res), dtype=np.float64)
            for y0 in range(0, src_res, strip):
                y1 = min(y0 + strip, src_res)
                dirs_strip = G.face_dirs(f, src_res, y0, y1)
                d_full[y0:y1] = TC.sample_cube_bicubic(delta_cube, dirs_strip)
            out[f] = np.clip(base + d_full, 0.0, 1.0)

    return out, ice_cube
