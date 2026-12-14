"""
3-cell planetary climate, orographic rain shadows, and biome painting on the cube.

Ported to pure NumPy from PlanetwrightEngine's PlanClimate.cs & WorldBiomes.cs
(North et al. 1981 latitude temperature, Hartmann 3-cell surface winds, upwind
ocean moisture + orographic lift rain shadows, Hadley subtropical subsidence,
van der Ent 40% land recycling, and Fu/Budyko runoff).

Outputs map cleanly onto Space Engineers' existing _mat.png channels
(R = Material band from gen_mat.MATERIALS, G = Biome tier from gen_mat.BIOME)
so every PlanetLab world gets polar caps, alpine snowlines, lush windward
coasts, and rain-shadow / subtropical deserts with zero .sbc schema changes.
"""
import math
import numpy as np

from . import gen_planet_maps as G

# Physical constants (matched to PlanClimate.cs)
T0 = 14.97          # global mean sea-level temperature (C)
T2 = -28.0          # equator-to-pole P2 Legendre coefficient (C)
LAPSE = 6.5         # tropospheric lapse rate (C per km above sea level)
SEASON = 12.0       # seasonal amplitude at poles (C)
RECYCLE = 0.40      # fraction of land rain from continental recycling
SUBS = 0.95         # Hadley descending branch subsidence factor (~25 deg)
SUBS_LAT = 25.0
SUBS_HALF = 15.0
LIFT_EFOLD_KM = 3.5 # orographic lift e-folding height (km)
FU_W = 2.6          # Fu/Budyko parameter

# GPCP zonal mean precipitation table (m/yr) vs |latitude| (deg)
_ZONAL_LAT = np.array([0, 10, 20, 25, 30, 40, 47, 55, 65, 75, 90], dtype=np.float32)
_ZONAL_P = np.array([2.10, 1.75, 0.95, 0.65, 0.70, 0.95, 1.10, 0.95, 0.55, 0.25, 0.15], dtype=np.float32)


def _zonal_precip(abs_lat_deg):
    return np.interp(abs_lat_deg, _ZONAL_LAT, _ZONAL_P).astype(np.float32)


def _smoothstep(x):
    t = np.clip(x, 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def _wind_dir(d):
    """Unit tangent surface wind vector on the sphere (+Y = north pole).

    Trades (0-30 deg) and polar easterlies (60-90 deg) blow westward (-east);
    mid-latitude westerlies (30-60 deg) blow eastward (+east).
    """
    sin_lat = np.clip(d[..., 1], -1.0, 1.0)
    abs_lat = np.degrees(np.arcsin(np.abs(sin_lat)))
    # east = normalize(Up x d) = normalize((d.z, 0, -d.x))
    ex = d[..., 2]
    ez = -d[..., 0]
    elen = np.hypot(ex, ez)
    valid = elen > 1e-6
    inv = np.where(valid, 1.0 / np.maximum(elen, 1e-6), 0.0)
    ex = ex * inv
    ez = ez * inv
    sign = np.where((abs_lat < 30.0) | (abs_lat >= 60.0), -1.0, 1.0)
    w = np.zeros_like(d)
    w[..., 0] = ex * sign
    w[..., 2] = ez * sign
    return w, valid


def compute_climate(cube, hill_span=0.15, sea=0.0, planet_radius_km=60.0,
                    trace_steps=28, climate_res=64):
    """Compute vectorized climate fields on all 6 cube faces.

    Parameters
    ----------
    cube : dict[str, np.ndarray]
        Normalized [0, 1] heightmaps for all 6 faces.
    hill_span : float
        HillParams Max - Min (fraction of planet radius).
    sea : float
        Normalized sea level in [0, 1]. If <= 0, the lowest 30% of terrain acts
        as the moisture reference basin for continental drying.
    planet_radius_km : float
        Effective radius for lapse rate (default 60 km SE planet, scaled so
        relief spans ~4.5 km of atmospheric height for Earth-like snowlines).
    trace_steps : int
        Upwind advection steps (default 28 -> ~120 deg of longitude).
    climate_res : int
        Working resolution per face for fast advection (default 64, upsampled
        smoothly by callers as needed).

    Returns
    -------
    dict with keys: 'mean_c', 'warm_c', 'rain_m', 'moist', 'runoff_m',
                    'elev_km', 'res' — each a dict[face -> float32 (R, R)].
    """
    src_res = next(iter(cube.values())).shape[0]
    r = min(src_res, int(climate_res))

    # Downsample cube to climate_res for fast vectorized upwind marching.
    small = {}
    for f in G.FACES:
        a = np.asarray(cube[f], dtype=np.float32)
        if a.shape[0] == r:
            small[f] = a
        else:
            k = max(1, a.shape[0] // r)
            n = a.shape[0] // k
            small[f] = a[:n * k, :n * k].reshape(n, k, n, k).mean(axis=(1, 3)).astype(np.float32)
    r = next(iter(small.values())).shape[0]

    # Effective sea level for moisture sourcing.
    if sea > 0.0:
        sea_ref = float(sea)
    else:
        all_h = np.concatenate([small[f].ravel() for f in G.FACES])
        sea_ref = float(np.percentile(all_h, 25.0))

    # Map normalized relief above sea into atmospheric kilometres (~4.5 km peak
    # at typical hill_span=0.15 so alpine snowlines and rain shadows read clearly).
    elev_scale_km = max(1.5, 30.0 * float(hill_span))

    # Angular step per upwind march iteration (~4 deg per step -> ~112 deg reach).
    dtheta = (2.0 * math.pi * 0.32) / float(max(1, trace_steps))
    cos_dt = math.cos(dtheta)
    sin_dt = math.sin(dtheta)
    land_decay_steps = max(4.0, trace_steps * 0.85)

    out_mean = {}
    out_warm = {}
    out_rain = {}
    out_moist = {}
    out_runoff = {}
    out_elev = {}

    for f in G.FACES:
        d0 = G.face_dirs(f, r).astype(np.float32)
        h0 = small[f]
        sin_lat = np.clip(d0[..., 1], -1.0, 1.0)
        abs_lat = np.degrees(np.arcsin(np.abs(sin_lat)))

        elev_km = np.maximum(0.0, h0 - sea_ref) * elev_scale_km
        mean_c = (T0 + T2 * 0.5 * (3.0 * sin_lat * sin_lat - 1.0) - LAPSE * elev_km).astype(np.float32)
        warm_c = (mean_c + SEASON * np.abs(sin_lat)).astype(np.float32)

        # Subtropical Hadley subsidence (~15-35 deg)
        sub_p = _smoothstep(1.0 - np.abs(abs_lat - SUBS_LAT) / SUBS_HALF)
        decay_steps = land_decay_steps * np.maximum(0.08, 1.0 - SUBS * sub_p)
        recyc = RECYCLE * (1.0 - SUBS * sub_p)

        # March upwind collecting elevation along the air parcel's path.
        p = d0.copy()
        path_h = np.empty((trace_steps, r, r), dtype=np.float32)
        hit_sea = (h0 < sea_ref)
        sea_step = np.where(hit_sea, 0, -1).astype(np.int16)

        for step_idx in range(trace_steps):
            w, valid = _wind_dir(p)
            q = p * cos_dt - w * sin_dt
            q /= np.maximum(np.linalg.norm(q, axis=-1, keepdims=True), 1e-6)
            hq = G.sample_cube(small, q, dtype=np.float32)
            path_h[step_idx] = hq
            newly_sea = (~hit_sea) & (hq < sea_ref) & valid
            sea_step = np.where(newly_sea, step_idx + 1, sea_step)
            hit_sea = hit_sea | newly_sea
            p = np.where(valid[..., None], q, p)

        # Integrate downwind from the coast (or far end of trace) back to cell.
        moist = np.ones((r, r), dtype=np.float32)
        prev_h = np.where(hit_sea, sea_ref, path_h[trace_steps - 1])
        lift_rain = np.zeros((r, r), dtype=np.float32)

        for step_idx in range(trace_steps - 1, -1, -1):
            # Active once we are downwind of the ocean hit (or always if no ocean hit).
            active = (~hit_sea) | (sea_step > step_idx)
            hh = path_h[step_idx] if step_idx > 0 else h0
            rise_km = np.maximum(0.0, (hh - prev_h) * elev_scale_km)
            lifted = np.exp(-rise_km / LIFT_EFOLD_KM)
            step_decay = np.exp(-1.0 / decay_steps)
            if step_idx == 0:
                lift_rain = np.where(active, np.minimum(1.25, moist * (1.0 - lifted) * 4.0), 0.0)
            moist = np.where(active, moist * step_decay * lifted, 1.0)
            prev_h = np.where(active, hh, sea_ref)

        # Deep continental interiors that never hit sea within trace_steps.
        no_sea = (~hit_sea) & (h0 >= sea_ref)
        moist = np.where(no_sea, moist * np.exp(-float(trace_steps) / decay_steps), moist)
        moist = np.clip(moist, 0.0, 1.0).astype(np.float32)

        zon = _zonal_precip(abs_lat)
        is_land = h0 >= sea_ref
        rain_m = np.where(is_land, zon * (recyc + (1.0 - recyc) * (moist + lift_rain)), zon).astype(np.float32)

        # Simplified Budyko/Fu runoff proxy (m/yr)
        pet_m = np.maximum(0.05, 0.055 * np.maximum(0.0, mean_c + 12.0)).astype(np.float32)
        phi = pet_m / np.maximum(rain_m, 1e-4)
        evap_share = np.clip(1.0 + phi - np.power(1.0 + np.power(phi, FU_W), 1.0 / FU_W), 0.0, 1.0)
        runoff_m = np.where(is_land, rain_m * (1.0 - evap_share), 0.0).astype(np.float32)

        out_mean[f] = mean_c
        out_warm[f] = warm_c
        out_rain[f] = rain_m
        out_moist[f] = moist
        out_runoff[f] = runoff_m
        out_elev[f] = elev_km.astype(np.float32)

    return {
        "mean_c": out_mean,
        "warm_c": out_warm,
        "rain_m": out_rain,
        "moist": out_moist,
        "runoff_m": out_runoff,
        "elev_km": out_elev,
        "res": r,
        "sea_ref": sea_ref,
    }


def _upsample_bilinear(a, target_res):
    """Pure-NumPy bilinear upsample of a square float32 array to target_res."""
    src = a.shape[0]
    if src == target_res:
        return a
    coords = (np.arange(target_res, dtype=np.float32) + 0.5) * (src / float(target_res)) - 0.5
    coords = np.clip(coords, 0.0, src - 1.0001)
    i0 = coords.astype(np.intp)
    i1 = np.minimum(i0 + 1, src - 1)
    f = (coords - i0).astype(np.float32)
    # Separable 1D interpolation: rows then cols
    tmp = a[i0, :] * (1.0 - f[:, None]) + a[i1, :] * f[:, None]
    return tmp[:, i0] * (1.0 - f[None, :]) + tmp[:, i1] * f[None, :]


def _snow_band(mat_vals):
    """Pick the planet's snow/ice material band without guessing the last index
    (on EarthLike/Tectonic 130 is Snow while 180 is dark forest)."""
    for cand in (130, 158, 155, 115, 75):
        if cand in mat_vals:
            return cand
    return mat_vals[-1]


def paint_climate_face(h_norm, mat_vals, biome_mode, climate, face,
                       ice_cube=None, river_cube=None, lake_cube=None):
    """Map Whittaker climate (temperature, rain, moisture), solar aspect,
    riparian river corridors, inland lakes, and glaciers onto SE _mat channels.

    Returns (red_u8, green_u8) matching gen_mat.py's R=Material, G=Biome layout:
    - Uses ONLY values from the archetype's `mat_vals` list.
    - Solar aspect cools pole-facing slopes and warms equator-facing slopes.
    - Riparian corridors boost precipitation & floodplain growth along rivers.
    - Whittaker 2D temperature x precipitation curve drives band & tree density.
    - Inland lakes (ice when cold, basin sand/bed when warm) & glacier domes
      override surface vegetation (`G = 0`).
    """
    res = h_norm.shape[0]
    n = len(mat_vals)
    if n <= 1:
        r_ch = np.full((res, res), mat_vals[0] if n == 1 else 0, dtype=np.uint8)
        g_ch = np.full((res, res), 0 if isinstance(biome_mode, str) else int(biome_mode), dtype=np.uint8)
        return r_ch, g_ch

    mean_c = _upsample_bilinear(climate["mean_c"][face], res)
    warm_c = _upsample_bilinear(climate["warm_c"][face], res)
    rain_m = _upsample_bilinear(climate["rain_m"][face], res)

    # Solar slope aspect from small direction grid (minimal memory footprint):
    # slopes tilting toward the pole receive less insolation (cooler, damper).
    grid_r = min(res, 128)
    abs_sin_lat = np.abs(G.face_dirs(face, grid_r)[..., 1]).astype(np.float32)
    if grid_r != res:
        abs_sin_lat = _upsample_bilinear(abs_sin_lat, res)
    dlat_y, dlat_x = np.gradient(abs_sin_lat)
    dh_y, dh_x = np.gradient(h_norm.astype(np.float32))
    grad_lat = dlat_y * dh_y + dlat_x * dh_x
    lat_mag = np.maximum(np.hypot(dlat_y, dlat_x), 1e-5)
    # Normalize tangent tilt into roughly [-1, +1]; negative = downhill toward pole = pole-facing
    aspect_pole = np.clip(-grad_lat / (lat_mag * 0.035), -1.0, 1.0)
    mean_c_eff = mean_c - 2.25 * aspect_pole
    warm_c_eff = warm_c - 2.00 * aspect_pole

    # Riparian corridors: boost moisture & effective rain along D8 rivers
    riv = None
    if river_cube is not None and face in river_cube:
        riv = _upsample_bilinear(river_cube[face], res)
        rain_eff = rain_m + np.float32(1.15) * riv
    else:
        rain_eff = rain_m

    # Continuous Whittaker 2D Temperature x Precipitation regime blending:
    # - cold: polar ice / alpine tundra / boreal transition
    # - arid: hot & cold deserts (subtropical subsidence or deep continental rain-shadow)
    # - lush: warm humid forest & rainforest
    cold = _smoothstep((6.0 - warm_c_eff) / 14.0)
    freezing = _smoothstep((-mean_c_eff) / 8.0)
    arid = _smoothstep((0.55 - rain_eff) / 0.45) * (1.0 - cold)
    wet = _smoothstep((rain_eff - 0.65) / 1.10) * (1.0 - cold)
    warmth = _smoothstep((mean_c_eff - 4.0) / 18.0)

    score = h_norm.astype(np.float32).copy()
    # Whittaker climate offset into the ordered material table:
    score = score * (1.0 - 0.58 * cold) + 0.94 * (0.58 * cold)
    score = score + (0.20 * arid * (0.65 + 0.35 * warmth)) * (1.0 - score)
    score = score - (0.14 * wet * (0.5 + 0.5 * warmth)) * score
    # Slight snowline drop on cold polar-facing shaded slopes
    score = score + 0.06 * np.maximum(0.0, aspect_pole) * freezing * (1.0 - score)
    score = np.clip(score, 0.0, 0.9999)

    band_idx = np.clip((score * n).astype(np.intp), 0, n - 1)
    lut = np.asarray(mat_vals, dtype=np.uint8)
    r_ch = lut[band_idx]

    if biome_mode == "earthlike":
        # Stock EarthLike biome tiers: 0=barren, 85=grass, 113=sparse, 141=medium, 198=dense
        g_ch = np.zeros((res, res), dtype=np.uint8)
        habitable = (warm_c_eff >= 3.5) & (h_norm >= climate["sea_ref"] - 0.01) & (h_norm < 0.88)
        # Whittaker precipitation x temperature brackets:
        # Dry steppe / savanna -> grass tufts (85)
        g_ch = np.where(habitable & (rain_eff >= 0.22), 85, g_ch)
        # Boreal taiga / sub-humid woodland -> sparse forest (113)
        g_ch = np.where(habitable & (rain_eff >= 0.48) & (mean_c_eff >= -3.0), 113, g_ch)
        # Temperate broadleaf / mixed forest -> medium forest (141)
        g_ch = np.where(habitable & (rain_eff >= 0.82) & (mean_c_eff >= 2.0), 141, g_ch)
        # Tropical / temperate rainforest -> dense forest (198)
        g_ch = np.where(habitable & (rain_eff >= 1.32) & (mean_c_eff >= 7.5), 198, g_ch)

        if riv is not None:
            # Riparian floodplains nourish lush green banks even inside deserts
            riparian_bank = (riv > 0.18) & (riv <= 0.55) & (warm_c_eff >= 2.0) & (h_norm < 0.84)
            g_ch = np.where(riparian_bank & (g_ch < 141), np.uint8(141), g_ch)
            lush_bank = riparian_bank & (rain_eff >= 1.15) & (mean_c_eff >= 6.0)
            g_ch = np.where(lush_bank, np.uint8(198), g_ch)
    else:
        g_ch = np.full((res, res), int(biome_mode), dtype=np.uint8)

    if riv is not None:
        # Active stream bed: clear trees and pull onto wet sand/gravel band
        in_channel = riv > 0.55
        if np.any(in_channel):
            bed_band = lut[min(1, n - 1)] if n >= 3 else lut[0]
            r_ch = np.where(in_channel, bed_band, r_ch)
            g_ch = np.where(in_channel, np.uint8(0), g_ch)

    snow_band = np.uint8(_snow_band(mat_vals))

    if lake_cube is not None and face in lake_cube:
        lk = _upsample_bilinear(lake_cube[face], res)
        in_lake = lk > 0.25
        if np.any(in_lake):
            frozen_lake = in_lake & (mean_c_eff < -1.0)
            warm_lake = in_lake & ~frozen_lake
            r_ch = np.where(warm_lake, lut[0], r_ch)
            r_ch = np.where(frozen_lake, snow_band, r_ch)
            g_ch = np.where(in_lake, np.uint8(0), g_ch)

    if ice_cube is not None and face in ice_cube:
        ice_val = _upsample_bilinear(ice_cube[face], res)
        glacier = ice_val > 0.12
        if np.any(glacier):
            r_ch = np.where(glacier, snow_band, r_ch)
            g_ch = np.where(glacier, np.uint8(0), g_ch)

    return r_ch, g_ch
