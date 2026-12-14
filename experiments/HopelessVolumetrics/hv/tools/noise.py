"""
Tiling 3D noise: Perlin, Worley, and the Perlin-Worley mix used for cloud base
shape (Schneider's formulation, as used in Horizon Zero Dawn / Nubis).

Everything here tiles exactly on a given integer period in all three axes,
because the lattice hash and the Worley feature-point jitter are both indexed
modulo that period. A cloud volume that does not tile shows visible repeats as
seams rather than as repetition, which is far worse.
"""
import numpy as np


def _hash3(ix, iy, iz, seed):
    """Integer hash -> uint32. Vectorised, wrap-safe."""
    h = (ix.astype(np.uint32) * np.uint32(0x9E3779B1))
    h ^= (iy.astype(np.uint32) * np.uint32(0x85EBCA77))
    h ^= (iz.astype(np.uint32) * np.uint32(0xC2B2AE3D))
    h ^= np.uint32((int(seed) * 0x27D4EB2F) & 0xFFFFFFFF)
    h ^= h >> np.uint32(15)
    h = h * np.uint32(0x2545F491)
    h ^= h >> np.uint32(13)
    h = h * np.uint32(0x3D4E51C3)
    h ^= h >> np.uint32(16)
    return h


def _grad3(ix, iy, iz, seed):
    """One of 16 evenly spread unit-ish gradients per lattice point."""
    h = _hash3(ix, iy, iz, seed) & np.uint32(15)
    # Ken Perlin's improved-noise gradient set (12 edge vectors, 16 slots)
    gx = np.select(
        [h < 4, h < 8, h < 12],
        [np.where((h & 1) == 0, 1.0, -1.0),
         np.zeros_like(h, dtype=np.float32),
         np.where((h & 1) == 0, 1.0, -1.0)],
        default=np.where((h & 1) == 0, 1.0, -1.0)).astype(np.float32)
    gy = np.select(
        [h < 4, h < 8, h < 12],
        [np.where((h & 2) == 0, 1.0, -1.0),
         np.where((h & 1) == 0, 1.0, -1.0),
         np.zeros_like(h, dtype=np.float32)],
        default=np.where((h & 2) == 0, 1.0, -1.0)).astype(np.float32)
    gz = np.select(
        [h < 4, h < 8, h < 12],
        [np.zeros_like(h, dtype=np.float32),
         np.where((h & 2) == 0, 1.0, -1.0),
         np.where((h & 2) == 0, 1.0, -1.0)],
        default=np.zeros_like(h, dtype=np.float32)).astype(np.float32)
    return gx, gy, gz


def _fade(t):
    return t * t * t * (t * (t * 6.0 - 15.0) + 10.0)


def perlin3_tiling(p, period, seed=0):
    """
    p: (..., 3) float array of positions in [0,1).
    period: integer lattice period; the result tiles on 1.0.
    Returns values in roughly [-1, 1].
    """
    q = p * period
    i0 = np.floor(q).astype(np.int64)
    f = (q - i0).astype(np.float32)
    u = _fade(f)

    acc = np.zeros(p.shape[:-1], dtype=np.float32)
    for cz in (0, 1):
        for cy in (0, 1):
            for cx in (0, 1):
                ix = (i0[..., 0] + cx) % period
                iy = (i0[..., 1] + cy) % period
                iz = (i0[..., 2] + cz) % period
                gx, gy, gz = _grad3(ix, iy, iz, seed)
                dx = f[..., 0] - cx
                dy = f[..., 1] - cy
                dz = f[..., 2] - cz
                dot = gx * dx + gy * dy + gz * dz
                wx = u[..., 0] if cx else (1.0 - u[..., 0])
                wy = u[..., 1] if cy else (1.0 - u[..., 1])
                wz = u[..., 2] if cz else (1.0 - u[..., 2])
                acc += dot * wx * wy * wz
    return acc


def worley3_tiling(p, cells, seed=0):
    """
    Inverted Worley (1 - nearest distance), in [0,1], tiling on 1.0.
    One jittered feature point per cell; searches the 27 neighbouring cells.
    Jitter is indexed modulo `cells`, which is what makes it tile.
    """
    q = p * cells
    base = np.floor(q).astype(np.int64)
    best = np.full(p.shape[:-1], 1e9, dtype=np.float32)

    for dz in (-1, 0, 1):
        for dy in (-1, 0, 1):
            for dx in (-1, 0, 1):
                cxi = base[..., 0] + dx
                cyi = base[..., 1] + dy
                czi = base[..., 2] + dz
                # jitter looked up on the WRAPPED cell, position built from the
                # UNWRAPPED cell - that pairing is what tiles.
                h1 = _hash3(cxi % cells, cyi % cells, czi % cells, seed)
                h2 = _hash3(cxi % cells, cyi % cells, czi % cells, seed + 7919)
                h3 = _hash3(cxi % cells, cyi % cells, czi % cells, seed + 104729)
                jx = (h1 & np.uint32(0xFFFF)).astype(np.float32) / 65535.0
                jy = (h2 & np.uint32(0xFFFF)).astype(np.float32) / 65535.0
                jz = (h3 & np.uint32(0xFFFF)).astype(np.float32) / 65535.0
                fx = cxi.astype(np.float32) + jx
                fy = cyi.astype(np.float32) + jy
                fz = czi.astype(np.float32) + jz
                d = ((q[..., 0] - fx) ** 2 +
                     (q[..., 1] - fy) ** 2 +
                     (q[..., 2] - fz) ** 2)
                np.minimum(best, d, out=best)

    d = np.sqrt(best)
    return np.clip(1.0 - d, 0.0, 1.0)


def worley_fbm(p, cells, octaves=3, seed=0):
    """Worley FBM. Each octave doubles `cells`, so every octave still tiles."""
    total = np.zeros(p.shape[:-1], dtype=np.float32)
    amp = 0.5
    norm = 0.0
    c = cells
    for o in range(octaves):
        total += amp * worley3_tiling(p, c, seed + o * 1013)
        norm += amp
        amp *= 0.5
        c *= 2
    return total / norm


def perlin_fbm(p, period, octaves=4, seed=0):
    total = np.zeros(p.shape[:-1], dtype=np.float32)
    amp = 0.5
    norm = 0.0
    per = period
    for o in range(octaves):
        total += amp * perlin3_tiling(p, per, seed + o * 2749)
        norm += amp
        amp *= 0.5
        per *= 2
    return total / norm


def remap(v, lo_in, hi_in, lo_out, hi_out):
    return lo_out + (v - lo_in) * (hi_out - lo_out) / (hi_in - lo_in)


def perlin_worley(p, perlin_period, worley_cells, seed=0):
    """
    Schneider's Perlin-Worley: take Perlin FBM and remap it by the Worley FBM
    so the result keeps Perlin's connected, billowy structure but gains Worley's
    rounded cauliflower edges. This is the channel that makes clouds look like
    clouds rather than like fog.
    """
    pf = perlin_fbm(p, perlin_period, octaves=4, seed=seed)
    pf = np.clip(pf * 0.5 + 0.5, 0.0, 1.0)          # to [0,1]
    wf = worley_fbm(p, worley_cells, octaves=3, seed=seed + 331)
    out = remap(pf, (1.0 - wf) - 1.0, 1.0, 0.0, 1.0)
    return np.clip(out, 0.0, 1.0)
