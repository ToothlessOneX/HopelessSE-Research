"""
Geologically gated mountain relief and dipping/folded sedimentary strata.

Ported to pure Python + NumPy from PlanetwrightEngine's MountainRelief.cs and
build_surface_features.py:
- Folded ridge / spur / flank bedrock relief is gated strictly to elevated
  highlands and dissected foothills, leaving plains, valley floors, and ocean
  basins smooth and buildable.
- Dipping, gently folded rock strata are gated strictly to steep rock outcrops,
  giving realistic stratified cliffs without turning lowlands into staircases.
- All gradients use cube-padded neighbours and all noise is evaluated on 3D
  unit-sphere directions, keeping all 6 cubemap faces seamless.
"""
import math
import numpy as np

from . import gen_planet_maps as G
from .slope import texel_factor


def _smoothstep(lo, hi, x):
    t = np.clip((x - lo) / max(hi - lo, 1e-9), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def _eval3(noise, pts):
    return noise(pts[..., 0], pts[..., 1], pts[..., 2])


def _ridge3(noise, pts):
    """Sharp folded ridge: (1 - min(1, |1.6 * noise|))^3, from MountainRelief.cs."""
    v = np.clip(np.abs(1.6 * _eval3(noise, pts)), 0.0, 1.0)
    r = 1.0 - v
    return r * r * r


def apply_relief_and_strata(faces, seed, hill_span=0.15, mountain_relief=0.0,
                            folded_strata=0.0):
    """Apply gated mountain relief and/or folded outcrop strata to a 6-face [0, 1] cube.

    Returns a new dict[face -> float64] clamped to [0, 1]. If both parameters
    are <= 0, returns `faces` untouched (preserving byte-exact legacy paths).
    """
    m_str = float(mountain_relief or 0.0)
    s_str = float(folded_strata or 0.0)
    if m_str <= 1e-6 and s_str <= 1e-6:
        return faces

    rock_noise = G.Perlin3(int(seed) * 397 + 131)
    res = next(iter(faces.values())).shape[0]
    tf = texel_factor(max(float(hill_span), 1e-4), res)
    strip = G.STRIP_ROWS

    # Precompute cube-padded slopes from the unperturbed cube so all 6 faces
    # share identical boundary gradients.
    out = {}
    for face in G.FACES:
        a = np.asarray(faces[face], dtype=np.float64)
        padded = G.pad_face(faces, face, pad=1, dtype=np.float64)
        # Central differences over the true cube-padded halo -> tangent of slope
        gy = (padded[2:, 1:-1] - padded[:-2, 1:-1]) * 0.5
        gx = (padded[1:-1, 2:] - padded[1:-1, :-2]) * 0.5
        slope_tan = np.hypot(gx, gy) * tf

        delta = np.zeros_like(a)
        for y0 in range(0, res, strip):
            y1 = min(y0 + strip, res)
            p = G.face_dirs(face, res, y0, y1)
            h_s = a[y0:y1]
            sl_s = slope_tan[y0:y1]

            if m_str > 1e-6:
                # MountainRelief.Strength + FoothillStrength gates:
                # Highlands & dissected slopes get primary ridges/spurs;
                # lowlands & flat plains remain untouched.
                highland = _smoothstep(0.42, 0.78, h_s)
                dissected = _smoothstep(0.08, 0.38, sl_s)
                foothill = (
                    _smoothstep(0.26, 0.44, h_s)
                    * (1.0 - _smoothstep(0.56, 0.76, h_s))
                    * _smoothstep(0.07, 0.25, sl_s)
                )
                gate = highland * np.maximum(0.32, dissected) + 0.35 * foothill

                if np.any(gate > 1e-5):
                    # Harmonic wavelengths matching MountainRelief.BedrockRelief
                    q = p * 5.6
                    fold = _eval3(rock_noise, q * 0.43 + np.array([5.1, -3.2, 0.9]))
                    q_fold = np.stack([
                        q[..., 0] + 0.83 * fold,
                        q[..., 1] - 0.64 * fold,
                        q[..., 2] + 0.48 * fold,
                    ], axis=-1)
                    ridge = _ridge3(rock_noise, q_fold)
                    spur = _ridge3(rock_noise, q * 2.6 + np.array([4.1, -2.7, 9.7]))
                    flank = _eval3(rock_noise, q * 6.4 + np.array([-2.8, 5.5, 1.2]))

                    # Amplitude scaled gently to normalized [0, 1] height space
                    bedrock = 0.085 * (ridge - 0.42) + 0.036 * (spur - 0.40) + 0.015 * flank
                    delta[y0:y1] += m_str * gate * bedrock

            if s_str > 1e-6:
                # Dipping, folded sedimentary rock beds gated strictly to steep outcrops.
                outcrop = _smoothstep(0.18, 0.52, sl_s) * _smoothstep(0.22, 0.40, h_s)
                if np.any(outcrop > 1e-5):
                    # Continuous 3D dipping bedding plane + gentle anticline fold
                    dip = 0.075 * p[..., 0] - 0.045 * p[..., 2] + 0.045 * np.sin(p[..., 1] * 9.0)
                    strata_h = h_s + dip
                    # Smooth multi-band rock benches (no 1-texel vertical steps)
                    bedding = (
                        0.014 * np.sin(strata_h * (2.0 * math.pi * 10.0))
                        + 0.008 * np.sin(strata_h * (2.0 * math.pi * 22.0) + 1.1)
                    )
                    delta[y0:y1] += s_str * outcrop * bedding

        out[face] = np.clip(a + delta, 0.0, 1.0)
    return out
