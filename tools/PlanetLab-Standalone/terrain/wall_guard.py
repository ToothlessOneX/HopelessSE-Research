"""Cube-aware limits for unresolved heightmap walls.

Copyright (c) 2026 David Mulkey, Hopeless Engineering.
Measure actual cubemap sample spacing, including diagonals and face borders.
The repair averages lower/upper Lipschitz envelopes: compliant terrain stays
unchanged; excessive jumps acquire a finite-width ramp. No global renormalizing.
"""
import numpy as np
from . import gen_planet_maps as G

__author__ = "David Mulkey, Hopeless Engineering"
OFFSETS = ((0, 1), (0, -1), (1, 0), (-1, 0),
           (1, 1), (1, -1), (-1, 1), (-1, -1))
QUANTUM = 1.0 / 65535.0


def validate(faces):
    if set(faces) != set(G.FACES):
        raise ValueError("Wall validation requires all six cube faces")
    shape = faces[G.FACES[0]].shape
    if len(shape) != 2 or shape[0] != shape[1] or shape[0] < 2:
        raise ValueError("Heightmaps must be square")
    for a in faces.values():
        if a.shape != shape or not np.isfinite(a).all():
            raise ValueError("Heightmaps must have matching sizes and finite values")
        if a.min() < 0 or a.max() > 1:
            raise ValueError("Heightmaps must be normalized to [0, 1]")
    return shape[0]


def limits(res, hill_span, hill_min=0.0, angle=80.0):
    if (not np.isfinite([hill_span, hill_min, angle]).all() or
            hill_span <= 0 or hill_min <= -1 or not 0 < angle < 90):
        raise ValueError("Invalid terrain range or wall angle")
    # A cube face is not an equiangular grid. Its corners have shorter steps.
    u = (2.0 * (np.arange(res) + 0.5) / res - 1.0)
    s, t = u[None, :], u[:, None]
    scale = np.tan(np.radians(angle)) * (1.0 + hill_min) / hill_span
    out = []
    for dy, dx in OFFSETS:
        ds, dt = 2.0 * dx / res, 2.0 * dy / res
        cross = np.sqrt(ds * ds + dt * dt + (s * dt - t * ds) ** 2)
        dot = 1.0 + s * s + t * t + s * ds + t * dt
        out.append((scale * np.arctan2(cross, dot)).astype(np.float32))
    return out


def neighbor(padded, res, dy, dx):
    return padded[1 + dy:1 + dy + res, 1 + dx:1 + dx + res]


def fin_masks(faces, hill_span):
    """Find isolated steep ridges/slots, including diagonals and cube borders.

    Retain the older detector's 75-degree scale as a separate stricter check
    for thin features. Broad cliffs still use the 80-degree geometric limit.
    """
    res = faces[G.FACES[0]].shape[0]
    step = np.tan(np.radians(75.0)) / (hill_span * 2.0 * res / np.pi)
    masks = {}
    for f in G.FACES:
        p = G.pad_face(faces, f, 1, dtype=np.float64)
        mask = np.zeros((res, res), bool)
        for dy, dx in ((1, 0), (0, 1), (1, 1), (1, -1)):
            a = faces[f] - neighbor(p, res, dy, dx)
            b = faces[f] - neighbor(p, res, -dy, -dx)
            threshold = step * np.hypot(dy, dx)
            mask |= ((a > threshold) & (b > threshold)) | ((a < -threshold) & (b < -threshold))
        masks[f] = mask
    return masks, step


def audit(faces, hill_span, hill_min=0.0, angle=80.0):
    res = validate(faces)
    bounds = limits(res, hill_span, hill_min, angle)
    count = seam_count = 0
    worst = {"excess": 0.0}
    max_jump = 0.0
    for f in G.FACES:
        a = faces[f]
        p = G.pad_face(faces, f, 1, dtype=np.float64)
        bad = np.zeros(a.shape, bool)
        for (dy, dx), bound in zip(OFFSETS, bounds):
            jump = np.abs(a - neighbor(p, res, dy, dx))
            excess = jump - bound
            bad |= excess > 2 * QUANTUM
            max_jump = max(max_jump, float(jump.max()))
            flat = int(excess.argmax())
            val = float(excess.flat[flat])
            if val > worst["excess"]:
                y, x = np.unravel_index(flat, a.shape)
                worst = dict(excess=val, face=f, row=int(y), col=int(x),
                             dy=dy, dx=dx, jump=float(jump[y, x]))
        count += int(bad.sum())
        seam_count += int(bad[0].sum() + bad[-1].sum() +
                          bad[1:-1, 0].sum() + bad[1:-1, -1].sum())
    masks, _ = fin_masks(faces, hill_span)
    return dict(resolution=res, angle=angle, bad_pixels=count,
                fin_pixels=sum(int(m.sum()) for m in masks.values()),
                bad_percent=100.0 * count / (6 * res * res),
                seam_bad_pixels=seam_count, max_neighbor_jump=max_jump,
                worst=worst)


def repair(faces, hill_span, hill_min=0.0, angle=80.0, max_passes=256,
           progress=None, smooth_passes=2):
    res = validate(faces)
    # Leave room for uint16 rounding and float32 envelope arithmetic.
    bounds = [np.maximum(b - 4 * QUANTUM, QUANTUM)
              for b in limits(res, hill_span, hill_min, angle)]
    masks, fin_step = fin_masks(faces, hill_span)
    mask_cube = {f: masks[f].astype(np.float32) for f in G.FACES}
    mask_halos = {f: G.pad_face(mask_cube, f, 1) for f in G.FACES}
    edge_a, edge_b, edge_cost = _border_edges(res, bounds)
    flat_mask = np.stack([masks[f] for f in G.FACES]).ravel()
    # Cardinal bound is conservative for diagonal border connections too.
    edge_cost = np.where(flat_mask[edge_a] | flat_mask[edge_b],
                         np.minimum(edge_cost, fin_step - 4 * QUANTUM), edge_cost)
    low = np.stack([faces[f] for f in G.FACES]).astype(np.float32)
    high = low.copy()
    for iteration in range(max_passes):
        next_low, next_high = np.empty_like(low), np.empty_like(high)
        low_cube = dict(zip(G.FACES, low))
        high_cube = dict(zip(G.FACES, high))
        for k, f in enumerate(G.FACES):
            lp = G.pad_face(low_cube, f, 1)
            hp = G.pad_face(high_cube, f, 1)
            lo, hi = low[k].copy(), high[k].copy()
            for (dy, dx), b in zip(OFFSETS, bounds):
                flagged = masks[f] | (neighbor(mask_halos[f], res, dy, dx) > 0)
                limit = np.where(flagged, np.minimum(b, fin_step * np.hypot(dy, dx) - 4 * QUANTUM), b)
                np.minimum(lo, neighbor(lp, res, dy, dx) + limit, out=lo)
                np.maximum(hi, neighbor(hp, res, dy, dx) - limit, out=hi)
            next_low[k], next_high[k] = lo, hi
        # Nearest-neighbor lookup across rotated face borders is directed.
        # Add the reverse edge explicitly so BOTH endpoints satisfy the same
        # constraint. Otherwise averaging the two envelopes can leave seams.
        np.minimum.at(next_low.ravel(), edge_b, low.ravel()[edge_a] + edge_cost)
        np.maximum.at(next_high.ravel(), edge_b, high.ravel()[edge_a] - edge_cost)
        change = max(float(np.max(low - next_low)), float(np.max(next_high - high)))
        low, high = next_low, next_high
        if progress:
            progress(iteration + 1, change)
        if change < QUANTUM / 16:
            result = {f: (low[k].astype(np.float64) + high[k]) * 0.5
                      for k, f in enumerate(G.FACES)}
            if smooth_passes:
                result = smooth_repairs(result, faces, passes=smooth_passes)
                result, extra = repair(result, hill_span, hill_min, angle,
                                       max_passes, progress, smooth_passes=0)
                return result, iteration + 1 + extra
            return result, iteration + 1
    raise RuntimeError("Wall repair did not converge; do not publish these maps")


def _border_edges(res, bounds):
    # Encode pixel IDs as float64 to use the exact same mapping as pad_face.
    # Integers through 6 * 8192**2 are represented exactly in float64.
    ids = np.arange(6 * res * res, dtype=np.float64).reshape(6, res, res)
    cube = dict(zip(G.FACES, ids))
    sources, targets, costs = [], [], []
    for k, f in enumerate(G.FACES):
        p = G.pad_face(cube, f, 1, dtype=np.float64)
        for (dy, dx), b in zip(OFFSETS, bounds):
            mask = np.zeros((res, res), bool)
            if dy: mask[0 if dy < 0 else -1, :] = True
            if dx: mask[:, 0 if dx < 0 else -1] = True
            sources.append(ids[k][mask].astype(np.intp))
            targets.append(neighbor(p, res, dy, dx)[mask].astype(np.intp))
            costs.append(b[mask])
    return np.concatenate(sources), np.concatenate(targets), np.concatenate(costs)


def _binomial(cube):
    """One-pixel Gaussian approximation using neighbors across cube faces."""
    n = cube[G.FACES[0]].shape[0]
    out = {}
    for f in G.FACES:
        p = G.pad_face(cube, f, 1, dtype=np.float64)
        a = p[1:n + 1, 1:n + 1] * 4.0
        for dy, dx in OFFSETS:
            a += neighbor(p, n, dy, dx) * (2.0 if dy == 0 or dx == 0 else 1.0)
        out[f] = a / 16.0
    return out


def smooth_repairs(repaired, original, passes=2):
    """Remove grid faceting only in and immediately around corrected pixels.

    The soft mask gives a continuous transition back to untouched terrain.
    Call repair(..., smooth_passes=0) afterwards to reassert the slope bounds.
    """
    mask = {f: (np.abs(repaired[f] - original[f]) > QUANTUM / 2).astype(np.float64)
            for f in G.FACES}
    cur = repaired
    for _ in range(passes):
        weight = _binomial(mask)
        blurred = _binomial(cur)
        cur = {f: cur[f] + weight[f] * (blurred[f] - cur[f]) for f in G.FACES}
    return cur
