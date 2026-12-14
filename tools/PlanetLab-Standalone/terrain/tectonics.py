"""
Plate tectonics, ETOPO5 hypsometry, and seamless bicubic cubemap sampling.

Ported to pure Python + NumPy from PlanetwrightEngine's PlanetPlan.cs
(Cortial et al. 2019 simplified spherical plates + NOAA NGDC ETOPO5 hypsometry
+ 3-face corner-blended Catmull-Rom cubemap sampling).

Evaluates continuously on the 3D unit sphere so all 6 Space Engineers cubemap
faces match seamlessly across every edge and corner by construction.
"""
import math
import numpy as np

from . import gen_planet_maps as G

N_PLATES = 12
CONT_SHARE = 0.41  # Earth continental crust share incl. shelves (Cogley 1984)

# ETOPO5 hypsometry (NOAA NGDC 1988): cumulative share of Earth's surface
# below each elevation in metres (from PlanetPlan.cs).
HYPSO_M = np.array([
    -9000, -7000, -6500, -6000, -5500, -5000, -4500, -4000, -3500, -3000,
    -2500, -2000, -1500, -1000, -500, 0, 500, 1000, 1500, 2000, 2500, 3000,
    3500, 4000, 4500, 5000, 5500
], dtype=np.float64)
HYPSO_CUM = np.array([
    0.000, 0.001, 0.001, 0.005, 0.045, 0.140, 0.258, 0.373, 0.470, 0.531,
    0.567, 0.588, 0.605, 0.617, 0.631, 0.703, 0.861, 0.919, 0.950, 0.965,
    0.976, 0.985, 0.991, 0.995, 0.996, 0.998, 1.000
], dtype=np.float64)


def _smoothstep(edge0, edge1, x):
    t = np.clip((x - edge0) / max(edge1 - edge0, 1e-9), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def _make_plates(seed, n_plates=N_PLATES):
    """Deterministic spherical plates: centres, continental flags, Euler poles."""
    rng = np.random.default_rng(int(seed) & 0xFFFFFFFF)

    # Fibonacci sphere base + organic jitter so plates cover the globe evenly
    # without huge gaps or collapsed slivers.
    idx = np.arange(n_plates, dtype=np.float64) + 0.5
    phi = np.arccos(1.0 - 2.0 * idx / n_plates)
    theta = math.pi * (1.0 + math.sqrt(5.0)) * idx
    centres = np.stack([
        np.sin(phi) * np.cos(theta),
        np.cos(phi),
        np.sin(phi) * np.sin(theta),
    ], axis=-1)
    centres += rng.normal(0.0, 0.24, size=centres.shape)
    centres /= np.maximum(np.linalg.norm(centres, axis=-1, keepdims=True), 1e-9)

    # Assign ~41% of plates as continental crust (minimum 3, maximum n_plates - 3).
    n_cont = max(3, min(n_plates - 3, int(round(n_plates * CONT_SHARE))))
    is_cont = np.zeros(n_plates, dtype=bool)
    cont_idx = rng.choice(n_plates, size=n_cont, replace=False)
    is_cont[cont_idx] = True

    # Per-plate Euler angular velocity vector omega (v = omega x p).
    poles = rng.normal(0.0, 1.0, size=(n_plates, 3))
    poles /= np.maximum(np.linalg.norm(poles, axis=-1, keepdims=True), 1e-9)
    rates = rng.uniform(0.35, 1.0, size=(n_plates, 1))
    omega = poles * rates

    # Slight per-plate baseline elevation offset (older/denser oceanic vs craton).
    base_elev = np.where(is_cont, rng.uniform(0.18, 0.34, size=n_plates),
                         rng.uniform(-0.46, -0.28, size=n_plates))
    return centres, is_cont, omega, base_elev


def evaluate_tectonics(p, seed):
    """Evaluate tectonic elevation and rock uplift on unit direction array p (..., 3).

    Returns (height, uplift) float64 arrays matching p.shape[:-1].
    """
    orig_shape = p.shape[:-1]
    pf = p.reshape(-1, 3)

    centres, is_cont, omega, base_elev = _make_plates(seed)
    n = G.Perlin3(int(seed) + 31337)

    # Organic domain warp of query directions so plate boundaries curve naturally.
    wx = G.fbm(n, p * 2.1 + np.array([11.3, 4.7, -8.2]), octaves=4, freq=1.0)
    wy = G.fbm(n, p * 2.1 + np.array([-5.1, 17.9, 3.4]), octaves=4, freq=1.0)
    wz = G.fbm(n, p * 2.1 + np.array([8.6, -13.2, 19.1]), octaves=4, freq=1.0)
    w = np.stack([wx, wy, wz], axis=-1).reshape(-1, 3)
    qw = pf + w * 0.28
    qw /= np.maximum(np.linalg.norm(qw, axis=-1, keepdims=True), 1e-9)

    # Spherical chord-distance proxy: 1 - dot(q, centre_k) in [0, 2].
    dots = np.clip(qw @ centres.T, -1.0, 1.0)
    dist = 1.0 - dots

    # Find 1st and 2nd nearest plates per point via argpartition (O(N * K)).
    part = np.argpartition(dist, 1, axis=1)
    i0 = part[:, 0]
    i1 = part[:, 1]
    rows = np.arange(pf.shape[0])
    d0 = dist[rows, i0]
    d1 = dist[rows, i1]
    swap = d1 < d0
    p0 = np.where(swap, i1, i0)
    p1 = np.where(swap, i0, i1)
    dist0 = np.where(swap, d1, d0)
    dist1 = np.where(swap, d0, d1)

    # Distance to the nearest plate boundary in chord-proxy units (0 at boundary).
    gap = np.maximum(0.0, dist1 - dist0)

    c0 = is_cont[p0]
    c1 = is_cont[p1]

    # Relative plate velocity v0 - v1 at point pf: v_k = omega_k x pf.
    v0 = np.cross(omega[p0], pf)
    v1 = np.cross(omega[p1], pf)
    vrel = v0 - v1

    # Boundary normal pointing from plate 0 toward plate 1, tangent to sphere.
    n_dir = centres[p1] - centres[p0]
    n_dir = n_dir - np.sum(n_dir * pf, axis=-1, keepdims=True) * pf
    n_dir /= np.maximum(np.linalg.norm(n_dir, axis=-1, keepdims=True), 1e-9)

    # Convergence > 0 = plates closing; < 0 = plates pulling apart.
    conv = np.sum(vrel * n_dir, axis=-1)

    # Smooth continental crust weight in [0, 1], C1-continuous across every boundary
    # (equals 0.5 at gap=0 from both sides when continent meets ocean).
    base0 = base_elev[p0]
    base1 = base_elev[p1]
    blend = _smoothstep(0.0, 0.075, gap)
    crust = base0 * (0.5 + 0.5 * blend) + base1 * (0.5 - 0.5 * blend)
    c0_f = c0.astype(np.float64)
    c1_f = c1.astype(np.float64)
    cont_w = c0_f * (0.5 + 0.5 * blend) + c1_f * (0.5 - 0.5 * blend)

    # Continental interior craton & shelf modulation (smooth across margins)
    craton = G.fbm(n, p * 2.8 + 23.0, octaves=5, freq=1.0).reshape(-1)
    h = crust + craton * (0.07 + 0.07 * cont_w)

    # ---- Convergent boundaries (conv > 0) --------------------------------
    conv_pos = np.clip(conv, 0.0, 1.5)
    # 1. Continent-Continent: Himalaya / Tibet broad orogeny
    cc = c0 & c1
    belt_cc = np.exp(-((gap / 0.11) ** 2))
    h += np.where(cc, conv_pos * belt_cc * 0.56, 0.0)

    # 2. Ocean-Continent: Andes coastal range inland + subduction trench offshore,
    # expressed in signed distance s_gap (>0 continent, <0 ocean) so it is
    # C-infinity continuous right across the boundary (s_gap = 0).
    oc = c0 ^ c1
    s_gap = np.where(c0, gap, -gap)
    belt_andes = np.exp(-(((s_gap - 0.048) / 0.042) ** 2))
    trench_oc = np.exp(-(((s_gap + 0.036) / 0.024) ** 2))
    h += np.where(oc, conv_pos * (belt_andes * 0.48 - trench_oc * 0.30), 0.0)

    # 3. Ocean-Ocean: Volcanic island arc + subduction trench
    oo = (~c0) & (~c1)
    arc = np.exp(-(((gap - 0.032) / 0.030) ** 2))
    trench_oo = np.exp(-((gap / 0.026) ** 2))
    h += np.where(oo, conv_pos * (arc * 0.34 - trench_oo * 0.24), 0.0)

    # ---- Divergent boundaries (conv < 0) ---------------------------------
    div_pos = np.clip(-conv, 0.0, 1.5)
    # Mid-ocean ridge swell
    mor = np.exp(-((gap / 0.075) ** 2))
    h += np.where(oo, div_pos * mor * 0.24, 0.0)
    # Continental rift valley: central graben + raised shoulders
    rift_cut = np.exp(-((gap / 0.028) ** 2))
    rift_sh = np.exp(-(((gap - 0.055) / 0.040) ** 2))
    h += np.where(cc, div_pos * (rift_sh * 0.16 - rift_cut * 0.24), 0.0)

    # Fine tectonic mountain ridge detail along convergent belts
    uplift = np.zeros_like(h)
    uplift += np.where(cc, conv_pos * belt_cc, 0.0)
    uplift += np.where(oc, conv_pos * belt_andes * 0.9, 0.0)
    uplift += np.where(oo, conv_pos * arc * 0.55, 0.0)
    uplift += np.where(cc, div_pos * rift_sh * 0.35, 0.0)
    uplift = np.clip(uplift, 0.0, 1.5)

    ridge_detail = G.ridged(n, p * 5.2 + 71.0, octaves=6, freq=1.0).reshape(-1)
    h += uplift * (ridge_detail - 0.35) * 0.22

    # Subtle abyssal / lowland texture
    micro = G.fbm(n, p * 9.0 - 17.0, octaves=4, freq=1.0).reshape(-1)
    h += micro * (0.025 + 0.020 * cont_w)

    return h.reshape(orig_shape), uplift.reshape(orig_shape)


def tectonic(p, seed):
    """Tectonic planet archetype: 12 warped plates, convergent ranges, rifts, shelves."""
    h, _ = evaluate_tectonics(p, seed)
    return h


def apply_etopo5_hypsometry(faces):
    """Rank all 6 faces globally onto Earth's ETOPO5 hypsometric curve.

    Maps raw tectonic heights to realistic oceanic abyssal plains, continental
    slopes, shallow shelves, lowland plains, and mountain ranges, normalized
    cleanly to [0, 1].
    """
    shapes = {f: faces[f].shape for f in G.FACES}
    flat = np.concatenate([faces[f].ravel() for f in G.FACES])
    n = flat.size
    order = np.argsort(flat, kind="mergesort")
    ranks = np.empty(n, dtype=np.float64)
    ranks[order] = np.linspace(0.0, 1.0, n, dtype=np.float64)

    metres = np.interp(ranks, HYPSO_CUM, HYPSO_M)
    lo, hi = float(HYPSO_M[0]), float(HYPSO_M[-1])
    norm = (metres - lo) / max(hi - lo, 1e-9)

    out = {}
    pos = 0
    for f in G.FACES:
        sz = shapes[f][0] * shapes[f][1]
        out[f] = norm[pos:pos + sz].reshape(shapes[f])
        pos += sz
    return out


# ---- Seamless bicubic Catmull-Rom + 3-face corner-blended sampler --------

def _cr_weights(t):
    t2 = t * t
    t3 = t2 * t
    return (
        0.5 * (-t3 + 2.0 * t2 - t),
        0.5 * (3.0 * t3 - 5.0 * t2 + 2.0),
        0.5 * (-3.0 * t3 + 4.0 * t2 + t),
        0.5 * (t3 - t2),
    )


def _sample_face_cubic(arr, tx, ty):
    """Catmull-Rom bicubic read on one face given tx, ty in [-1, 1]."""
    n = arr.shape[0]
    x = np.clip((tx + 1.0) * 0.5 * n - 0.5, 0.0, n - 1.0001)
    y = np.clip((ty + 1.0) * 0.5 * n - 0.5, 0.0, n - 1.0001)
    i1 = np.minimum(n - 2, np.floor(x).astype(np.intp))
    j1 = np.minimum(n - 2, np.floor(y).astype(np.intp))
    fx = x - i1
    fy = y - j1
    wx = _cr_weights(fx)
    wy = _cr_weights(fy)

    acc = np.zeros_like(fx, dtype=np.float64)
    for jj, wyj in zip((-1, 0, 1, 2), wy):
        j = np.clip(j1 + jj, 0, n - 1)
        row = np.zeros_like(fx, dtype=np.float64)
        for ii, wxi in zip((-1, 0, 1, 2), wx):
            i = np.clip(i1 + ii, 0, n - 1)
            row += arr[j, i] * wxi
        acc += row * wyj
    return acc


def sample_cube_bicubic(cube, v, seam_cells=1.5):
    """Seamless Catmull-Rom bicubic sample across all 6 faces (PlanGrid.Seamless).

    Blends 2 or 3 adjacent faces smoothly within `seam_cells` of any cube edge
    or corner so upsampled fields never show seams or straight-faced pyramids.
    """
    res = next(iter(cube.values())).shape[0]
    x, y, z = v[..., 0], v[..., 1], v[..., 2]
    ax, ay, az = np.abs(x), np.abs(y), np.abs(z)
    peak = np.maximum(ax, np.maximum(ay, az))
    band = seam_cells * (math.pi * 0.5) / float(res)
    floor = peak * math.tan(math.pi * 0.25 - band)

    def face_weight(axis):
        t = np.clip((np.arctan2(peak, np.maximum(axis, 1e-12)) - math.pi * 0.25) / max(band, 1e-9), 0.0, 1.0)
        inf = 1.0 - t * t * (3.0 - 2.0 * t)
        return np.where(axis <= floor, 0.0, inf / np.maximum(2.0 - inf, 1e-9))

    wx = face_weight(ax)
    wy = face_weight(ay)
    wz = face_weight(az)

    num = np.zeros(x.shape, dtype=np.float64)
    den = np.zeros(x.shape, dtype=np.float64)

    # Match gen_planet_maps face convention exactly:
    # left (+X): tx=-z/|x|, ty=-y/|x|; right (-X): tx=+z/|x|, ty=-y/|x|
    # up   (+Y): tx=-x/|y|, ty=-z/|y|; down  (-Y): tx=+x/|y|, ty=-z/|y|
    # back (+Z): tx=+x/|z|, ty=-y/|z|; front (-Z): tx=-x/|z|, ty=-y/|z|
    specs = (
        (wx, x > 0,  "left",  -z, -y, ax),
        (wx, x <= 0, "right",  z, -y, ax),
        (wy, y > 0,  "up",    -x, -z, ay),
        (wy, y <= 0, "down",   x, -z, ay),
        (wz, z > 0,  "back",   x, -y, az),
        (wz, z <= 0, "front", -x, -y, az),
    )
    for w_axis, side_mask, fname, ux, uy, denom in specs:
        m = side_mask & (w_axis > 0.0)
        if not m.any():
            continue
        d = np.maximum(denom[m], 1e-9)
        tx = np.clip(ux[m] / d, -1.0, 1.0)
        ty = np.clip(uy[m] / d, -1.0, 1.0)
        val = _sample_face_cubic(cube[fname], tx, ty)
        wm = w_axis[m]
        num[m] += wm * val
        den[m] += wm

    return num / np.maximum(den, 1e-12)


ARCHETYPES = {
    "Tectonic": tectonic,
}
