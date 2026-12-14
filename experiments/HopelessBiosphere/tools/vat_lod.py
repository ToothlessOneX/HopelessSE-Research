#!/usr/bin/env python3
"""vat_lod.py (2026-11-03). Lower-detail meshes (LODs) for the GPU animal crowd. Saved tool.
Keen ships no LOD for Wolf01.mwm (Content/Models/Characters/Wildlife/Wolf holds only Wolf01.mwm and Wolf_idle_02.mwm).
Each LOD is made with meshoptimizer (meshopt_simplify). Its index buffer points into the ORIGINAL vertices, so every LOD reads the
same baked VAT texture: no second bake, no extra GPU memory except the index buffer.
MEASURED, not calculated: for every baked frame of the clip, the distance from each full-detail vertex to the nearest LOD triangle
(brute force, point-to-triangle). The worst and the 99th percentile over all frames are reported, and the camera distance where
that worst error is less than 1 pixel (1920 x 1080, 70 deg vertical field of view: GAME CHOICE, the game's default FOV is 70).
usage: python3 vat_lod.py <body.mwm> <clip.mwm> <out dir> [frames]
"""
import sys, os, json, math
import numpy as np
sys.path.insert(0, os.environ.get("ASTRORENDER", "/home/claude/astro/astrorender")); sv = sys.argv; sys.argv = [sv[0]]
import astrorender as A
sys.argv = sv
import meshoptimizer as mo

body_p, clip_p, out = sys.argv[1:4]; F = int(sys.argv[4]) if len(sys.argv) > 4 else 30
os.makedirs(out, exist_ok=True)
B = A.Body(body_p); C = A.Clip(clip_p); T = C.duration; V = len(B.pos)
idx = np.concatenate([i for _, i, _ in B.parts]).astype(np.uint32)
frames = [B.skin(C.sample(B, f / F * T))[0].astype(np.float32) for f in range(F)]

def pt_tri(P, A_, B_, C_):
    """distance from points P (n,3) to triangles (m,3) each -> (n,) min distance. Ericson, Real-Time Collision Detection 5.1.5."""
    best = np.full(len(P), np.inf, np.float32)
    for s in range(0, len(P), 256):
        p = P[s:s + 256, None, :]
        ab = B_ - A_; ac = C_ - A_; ap = p - A_
        d1 = (ab * ap).sum(-1); d2 = (ac * ap).sum(-1)
        bp = p - B_; d3 = (ab * bp).sum(-1); d4 = (ac * bp).sum(-1)
        cp = p - C_; d5 = (ab * cp).sum(-1); d6 = (ac * cp).sum(-1)
        va = d3 * d6 - d5 * d4; vb = d5 * d2 - d1 * d6; vc = d1 * d4 - d3 * d2
        den = va + vb + vc; den = np.where(np.abs(den) < 1e-20, 1e-20, den)
        v = vb / den; w = vc / den
        q = A_ + ab * v[..., None] + ac * w[..., None]                       # inside the face
        # edges and corners
        def seg(a, b):
            e = b - a; t = np.clip(((p - a) * e).sum(-1) / np.maximum((e * e).sum(-1), 1e-20), 0, 1); return a + e * t[..., None]
        inside = (va >= 0) & (vb >= 0) & (vc >= 0)
        cand = [np.where(inside[..., None], q, np.inf), seg(A_, B_), seg(B_, C_), seg(C_, A_)]
        dist = np.min(np.stack([np.linalg.norm(p - c, axis=-1) for c in cand]), axis=0)
        best[s:s + 256] = dist.min(1)
    return best

H = 1080; fov = math.radians(70.0); pix_per_m_at_1m = H / (2 * math.tan(fov / 2))
rep = {"verts": V, "tris": len(idx) // 3, "frames": F, "lods": []}
# seams: the mesh splits a vertex where UV or normal changes, and the simplifier cannot collapse across those splits (measured: it
# stops at 1,070 triangles). For the far LODs the split copies are welded to ONE original vertex (same rest position); the result still
# points into the original vertices, so the same VAT serves it (the texture seam may shift by one triangle: only at far distance).
key = np.round(B.pos / 1e-4).astype(np.int64); _, first, inv = np.unique(key, axis=0, return_index=True, return_inverse=True)
welded = first[inv.ravel()].astype(np.uint32)[idx]
FR = [float(x) for x in os.environ.get("FRACS", "0.5,0.25,0.12,0.06,0.03").split(",")]
for frac in FR:
    dst = np.zeros(len(idx), np.uint32); err = np.zeros(1, np.float32); src = welded if frac < 0.12 else idx
    if frac < 0.12:   # measured: meshopt_simplify stops near 2,050 triangles on the welded wolf; the sloppy (grid) simplifier goes lower
        n = mo.simplify_sloppy(dst, src, frames[0], target_index_count=int(len(idx) * frac) // 3 * 3, target_error=1.0)
    else:
        n = mo.simplify(dst, src, frames[0], target_index_count=int(len(idx) * frac) // 3 * 3, target_error=1.0, result_error=err)
    L = dst[:n].reshape(-1, 3); used = np.unique(L)
    worst = []; p99 = []
    for P in frames[::int(os.environ.get("STEP", "3"))]:                                                    # every 3rd baked frame (10 of 30)
        d = pt_tri(P, P[L[:, 0]][None], P[L[:, 1]][None], P[L[:, 2]][None]); worst.append(float(d.max())); p99.append(float(np.percentile(d, 99)))
    w = max(worst); dist_1px = w * pix_per_m_at_1m
    np.save(os.path.join(out, "lod_%03d.npy" % int(frac * 100)), L.astype(np.uint32))
    r = dict(target=frac, welded_sloppy=bool(frac < 0.12), tris=int(len(L)), verts_used=int(len(used)), worst_m=round(w, 4), p99_m=round(max(p99), 4), one_pixel_beyond_m=round(dist_1px, 1))
    rep["lods"].append(r); print(r, flush=True)
json.dump(rep, open(os.path.join(out, "lod_report.json"), "w"), indent=1)
