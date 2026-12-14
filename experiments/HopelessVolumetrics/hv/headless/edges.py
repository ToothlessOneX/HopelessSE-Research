"""Measure how hard the cloud edges are, so 'it looks jagged' becomes a number.

A soft cloud edge spreads its opacity change over several pixels. A hard one
jumps in a single pixel. The fraction of neighbouring pixel pairs whose
luminance differs by more than half the image's range is a direct measure of
that, and it does not care what the clouds look like otherwise.
"""
import numpy as np


def hardness(px):
    lum = px.mean(-1)
    rng = max(lum.max() - lum.min(), 1e-6)
    dx = np.abs(np.diff(lum, axis=1)) / rng
    dy = np.abs(np.diff(lum, axis=0)) / rng
    d = np.concatenate([dx.ravel(), dy.ravel()])
    return {"hard>0.5": float((d > 0.5).mean()),
            "hard>0.25": float((d > 0.25).mean()),
            "mean step": float(d.mean()),
            "p99 step": float(np.percentile(d, 99))}
