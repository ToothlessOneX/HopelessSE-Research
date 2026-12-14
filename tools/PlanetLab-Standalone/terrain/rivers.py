"""
Spherical D8 drainage routing, Priority-Flood depression filling, and
stream-power river valley carving on the 6-face Space Engineers cubemap.

Ported to pure Python + NumPy from PlanetwrightEngine's PlanRivers.cs,
drainage_grid.py, and WorldRiverBake.cs:
- True 6-face spherical 8-neighbour graph (cached by resolution) so rivers flow
  freely across every cube edge and corner without artificial sinks.
- Barnes (2014) Priority-Flood from ocean/coast cells guarantees every land cell
  drains continuously downhill to sea level or the lowest basin.
- Optional climate runoff weighting (terrain/climate.py) feeds major trunk
  rivers on humid windward slopes while keeping rain-shadow deserts dry.
- Stream-power incision (Q^0.45 * S^0.72) with gentle floodplain widening carves
  natural connected valleys without creating 1-texel knife-edge slots.
"""
import heapq
import math
import numpy as np

from . import gen_planet_maps as G
from . import tectonics as TC

# 8-neighbour offsets (dy, dx)
_OFFSETS = (
    (-1,  0), ( 1,  0), ( 0, -1), ( 0,  1),
    (-1, -1), (-1,  1), ( 1, -1), ( 1,  1),
)

# Cache spherical connectivity graph per planning resolution:
# res -> (nb_idx [C, 8] int32, edge_len [C, 8] float32, cell_area [C] float32)
_GRAPH_CACHE = {}


def _smoothstep(lo, hi, x):
    t = np.clip((x - lo) / max(hi - lo, 1e-9), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def _get_graph(res):
    """Build (or reuse) the 6-face spherical 8-neighbour connectivity graph."""
    cached = _GRAPH_CACHE.get(res)
    if cached is not None:
        return cached

    n2 = res * res
    total = 6 * n2
    dirs = np.empty((total, 3), dtype=np.float64)
    area = np.empty(total, dtype=np.float32)

    # Gnomonic area weight: 1 / (1 + s^2 + t^2)^(3/2)
    u = (2.0 * (np.arange(res, dtype=np.float64) + 0.5) / res) - 1.0
    S, T = np.meshgrid(u, u)
    face_area = np.power(1.0 + S * S + T * T, -1.5).astype(np.float32)
    face_area /= float(face_area.mean())

    for fi, face in enumerate(G.FACES):
        d = G.face_dirs(face, res)
        dirs[fi * n2:(fi + 1) * n2] = d.reshape(-1, 3)
        area[fi * n2:(fi + 1) * n2] = face_area.ravel()

    nb = np.empty((total, 8), dtype=np.int32)
    dist = np.empty((total, 8), dtype=np.float32)

    rows_base = np.arange(res)
    cols_base = np.arange(res)

    for fi, face in enumerate(G.FACES):
        base = fi * n2
        d_self = dirs[base:base + n2]
        for k, (dy, dx) in enumerate(_OFFSETS):
            d_nb = G.face_dirs_at(face, res, rows_base + dy, cols_base + dx)
            n_fi, n_row, n_col = G.locate_cube(d_nb, res)
            idx_nb = (n_fi.astype(np.int32) * n2 +
                      n_row.astype(np.int32) * res +
                      n_col.astype(np.int32)).ravel()
            nb[base:base + n2, k] = idx_nb

            dot = np.clip(np.sum(d_self * dirs[idx_nb], axis=-1), -1.0, 1.0)
            ang = np.arccos(dot)
            dist[base:base + n2, k] = np.maximum(ang, 1e-5).astype(np.float32)

    # Normalize edge lengths so mean cardinal step = 1.0
    dist /= float(dist[:, :4].mean())

    result = (nb, dist, area)
    _GRAPH_CACHE[res] = result
    return result


def _downsample_cube(faces, target_res):
    src = next(iter(faces.values())).shape[0]
    if src <= target_res:
        return {f: np.asarray(faces[f], dtype=np.float32) for f in G.FACES}, src
    k = max(1, src // target_res)
    r = src // k
    out = {}
    for f in G.FACES:
        a = np.asarray(faces[f], dtype=np.float32)
        out[f] = a[:r * k, :r * k].reshape(r, k, r, k).mean(axis=(1, 3)).astype(np.float32)
    return out, r


def _priority_flood(h_flat, sea_mask, nb, eps=2e-5):
    """Barnes (2014) Priority-Flood depression filling on the 6-face spherical graph.

    Starts from coastal/outlet cells and propagates inland in ascending elevation
    order so every land cell receives a monotonically sloping path to an outlet.
    """
    n = h_flat.size
    filled = h_flat.astype(np.float64).copy()
    visited = np.zeros(n, dtype=bool)
    heap = []

    seeds = np.nonzero(sea_mask)[0]
    if seeds.size == 0:
        thresh = float(np.percentile(filled, 1.0))
        seeds = np.nonzero(filled <= thresh)[0]

    visited[seeds] = True
    # Vectorized coastal check: ocean cell with at least one unvisited neighbour
    nb_visited = visited[nb[seeds]]
    coastal = seeds[~np.all(nb_visited, axis=1)]

    heappush = heapq.heappush
    heappop = heapq.heappop
    for c in coastal.tolist():
        heappush(heap, (float(filled[c]), c))

    nb_list = nb.tolist()
    filled_list = filled.tolist()
    visited_list = visited.tolist()

    while heap:
        elev, c = heappop(heap)
        for nxt in nb_list[c]:
            if visited_list[nxt]:
                continue
            visited_list[nxt] = True
            nh = filled_list[nxt]
            if nh <= elev + eps:
                nh = elev + eps
                filled_list[nxt] = nh
            heappush(heap, (nh, nxt))

    return np.asarray(filled_list, dtype=np.float64)


def _route_and_accumulate(filled, sea_mask, nb, dist, runoff_flat):
    """Vectorized steepest-descent D8 routing + topological flow accumulation."""
    n = filled.size
    nb_h = filled[nb]
    slopes = (filled[:, None] - nb_h) / dist
    best_k = np.argmax(slopes, axis=1)
    best_slope = slopes[np.arange(n), best_k]
    receiver = np.where((~sea_mask) & (best_slope > 0.0),
                        nb[np.arange(n), best_k], -1).astype(np.int32)
    slope_out = np.where(receiver >= 0, best_slope, 0.0).astype(np.float32)

    order = np.argsort(filled)[::-1]
    acc = runoff_flat.astype(np.float64).copy()
    acc[sea_mask] = 0.0
    acc_list = acc.tolist()
    rec_list = receiver.tolist()
    for c in order.tolist():
        r = rec_list[c]
        if r >= 0:
            acc_list[r] += acc_list[c]

    return receiver, np.asarray(acc_list, dtype=np.float32), slope_out


def _smooth_cube_1(cube, dtype=np.float32):
    """Single cube-padded 3x3 smoothing pass across all 6 faces."""
    out = {}
    for f in G.FACES:
        p = G.pad_face(cube, f, pad=1, dtype=dtype)
        out[f] = (
            p[1:-1, 1:-1] * 0.40
            + (p[:-2, 1:-1] + p[2:, 1:-1] + p[1:-1, :-2] + p[1:-1, 2:]) * 0.10
            + (p[:-2, :-2] + p[:-2, 2:] + p[2:, :-2] + p[2:, 2:]) * 0.05
        ).astype(dtype)
    return out


def _hydrology_solve(faces, sea=0.0, climate=None, plan_res=128):
    """Run Priority-Flood + climate-weighted D8 routing at plan_res."""
    src_res = next(iter(faces.values())).shape[0]
    work, r = _downsample_cube(faces, min(src_res, int(plan_res)))
    n2 = r * r
    nb, dist, area = _get_graph(r)

    h_flat = np.concatenate([work[f].ravel() for f in G.FACES]).astype(np.float64)
    if sea > 0.0:
        sea_ref = float(sea)
    else:
        sea_ref = float(np.percentile(h_flat, 18.0))
    sea_mask = h_flat <= sea_ref

    if climate is not None and "runoff_m" in climate:
        from .climate import _upsample_bilinear
        runoff_parts = []
        for f in G.FACES:
            rf = _upsample_bilinear(climate["runoff_m"][f], r)
            runoff_parts.append(np.maximum(0.04, rf).ravel())
        runoff_flat = np.concatenate(runoff_parts).astype(np.float32) * area
    else:
        runoff_flat = area.copy()

    filled = _priority_flood(h_flat, sea_mask, nb, eps=2e-5)
    lake_depth = np.maximum(0.0, filled - h_flat)
    _, acc, slope = _route_and_accumulate(filled, sea_mask, nb, dist, runoff_flat)

    land = ~sea_mask
    q_norm = acc / max(1.0, (r / 64.0) ** 2)
    channel_gate = _smoothstep(3.5, 22.0, q_norm)

    # River corridor strength at plan_res
    q_ref = float(np.percentile(q_norm[land], 99.0)) if np.any(land) else 1.0
    q_viz = np.clip(np.log1p(q_norm) / max(math.log1p(q_ref), 1e-6), 0.0, 1.0)
    q_viz *= channel_gate * land.astype(np.float32)

    # Inland lake mask from Priority-Flood depression depth, gated away from
    # coastal shelves and hyper-arid sinks.
    above_shore = h_flat > (sea_ref + 0.015)
    wet_basin = _smoothstep(0.02, 0.14, runoff_flat / np.maximum(area, 1e-6))
    lake_sig = _smoothstep(0.0025, 0.022, lake_depth) * wet_basin * above_shore.astype(np.float32)

    river_cube = {}
    lake_cube = {}
    for fi, f in enumerate(G.FACES):
        river_cube[f] = q_viz[fi * n2:(fi + 1) * n2].reshape(r, r).astype(np.float32)
        lake_cube[f] = lake_sig[fi * n2:(fi + 1) * n2].reshape(r, r).astype(np.float32)

    # Extend riparian floodplain corridor & smooth lake shorelines seamlessly across cube edges
    riv_blur = _smooth_cube_1(river_cube, dtype=np.float32)
    for f in G.FACES:
        river_cube[f] = np.clip(np.maximum(river_cube[f], 0.55 * riv_blur[f]), 0.0, 1.0)
    lake_cube = _smooth_cube_1(lake_cube, dtype=np.float32)

    return {
        "src_res": src_res,
        "r": r,
        "work": work,
        "sea_ref": sea_ref,
        "h_flat": h_flat,
        "lake_depth": lake_depth,
        "land": land,
        "q_norm": q_norm,
        "channel_gate": channel_gate,
        "slope": slope,
        "river_cube": river_cube,
        "lake_cube": lake_cube,
    }


def compute_hydrology_masks(faces, sea=0.0, climate=None, plan_res=96):
    """Compute (river_cube, lake_cube) normalized float32 masks without modifying `faces`."""
    sol = _hydrology_solve(faces, sea=sea, climate=climate, plan_res=plan_res)
    return sol["river_cube"], sol["lake_cube"]


def carve_rivers(faces, strength=0.0, hill_span=0.15, sea=0.0,
                 climate=None, plan_res=128, lake_basins=0.0,
                 return_lakes=False):
    """Carve connected dendritic river valleys and optional inland lake basins across all 6 faces.

    Returns (carved_faces, river_mask) by default, or
    (carved_faces, river_mask, lake_mask) when `return_lakes=True`.
    """
    s = float(strength or 0.0)
    lb = float(lake_basins or 0.0)
    if s <= 1e-6 and lb <= 1e-6:
        return (faces, None, None) if return_lakes else (faces, None)

    sol = _hydrology_solve(faces, sea=sea, climate=climate, plan_res=plan_res)
    src_res = sol["src_res"]
    r = sol["r"]
    n2 = r * r
    work = sol["work"]
    sea_ref = sol["sea_ref"]
    h_flat = sol["h_flat"]
    lake_depth = sol["lake_depth"]
    land = sol["land"]
    q_norm = sol["q_norm"]
    channel_gate = sol["channel_gate"]
    slope = sol["slope"]
    river_cube = sol["river_cube"]
    lake_cube = sol["lake_cube"]

    if not np.any(land):
        return (faces, None, None) if return_lakes else (faces, None)

    above_sea = np.maximum(0.0, h_flat - sea_ref)
    delta_flat = np.zeros_like(h_flat, dtype=np.float64)

    if s > 1e-6:
        coast_taper = _smoothstep(0.0, 0.045, above_sea)
        sp = np.power(np.maximum(q_norm, 0.0), 0.45) * np.power(np.maximum(slope, 1e-4), 0.72)
        sp *= channel_gate * coast_taper * land.astype(np.float32)

        active = sp[sp > 1e-6]
        if active.size > 0:
            sp_scale = float(np.percentile(active, 99.0))
            incision_raw = np.clip(sp / max(sp_scale, 1e-6), 0.0, 1.35)
            max_cut = np.minimum(above_sea * 0.65, 0.085 * s)
            delta_flat += -np.minimum(incision_raw * (0.068 * s), max_cut)
            # Gentle alluvial smoothing in valley bottoms only when carving rivers
            if lb <= 1e-6:
                delta_flat += np.minimum(lake_depth * 0.15, 0.008 * s) * land

    delta_cube = {}
    for fi, f in enumerate(G.FACES):
        d_arr = delta_flat[fi * n2:(fi + 1) * n2].reshape(r, r).astype(np.float64)
        if lb > 1e-6:
            # Carve a gentle flat-bottomed basin shelf where inland depressions sit
            lk = lake_cube[f].astype(np.float64)
            above_loc = np.maximum(0.0, work[f] - sea_ref)
            basin_cut = np.minimum(above_loc * 0.35, 0.022 * lb) * lk
            d_arr -= basin_cut
        delta_cube[f] = d_arr

    # 2 cube-padded 3x3 smoothing passes widen channels & soften lake shelves
    for _ in range(2):
        delta_cube = _smooth_cube_1(delta_cube, dtype=np.float64)

    # Keep ocean floor strictly untouched while tapering river mouths smoothly at sea_ref.
    for f in G.FACES:
        delta_cube[f] *= _smoothstep(0.0, 0.025, np.maximum(0.0, work[f] - sea_ref))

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
            d_full *= _smoothstep(0.0, 0.020, np.maximum(0.0, base - sea_ref))
            out[f] = np.clip(base + d_full, 0.0, 1.0)

    if return_lakes:
        return out, river_cube, lake_cube
    return out, river_cube
