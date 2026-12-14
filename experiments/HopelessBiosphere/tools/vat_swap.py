#!/usr/bin/env python3
"""vat_swap.py (2026-11-03). Offline SWAP CHECK for the GPU animal layer: how far does an animal jump when its drawn (VAT) copy is
replaced by a physical body, or back? Saved tool.
1. POSE. The body plays the true clip (CPU skin, as the game skins); the drawn copy blends two baked frames. At 2,000 random clip
   times: the vertex distance between them (max, p99). Also the jump if the body does NOT get the drawn copy's phase (starts at t = 0):
   this is why the phase must be handed over.
2. GROUND. The drawn copy stands on a cached height grid; the body stands on the game's ground. The reference here is the 1 m ground
   mesh model from the stand simulator (Keen's EarthLike surface; MODEL of the game's voxel mesh, not the game's own mesh). Cache
   spacings 1, 2, 4, 8, 16 m are read by bilinear lookup and compared at 200,000 random points with the 1 m mesh triangles.
3. LOD MIX. The crowd scene of vat_crowd.py (same seed, same camera): vertices per frame with the LOD chain from vat_lod.py.
usage: python3 vat_swap.py <body.mwm> <clip.mwm> <ground.f32> <lod dir> <out json>
"""
import sys, os, json
import numpy as np
sys.path.insert(0, os.environ.get("ASTRORENDER", "/home/claude/astro/astrorender")); sv = sys.argv; sys.argv = [sv[0]]
import astrorender as A
sys.argv = sv
body_p, clip_p, ground_p, lod_dir, out = sys.argv[1:6]
B = A.Body(body_p); C = A.Clip(clip_p); T = C.duration; F = 30; rep = {}
P = np.stack([B.skin(C.sample(B, f / F * T))[0] for f in range(F)])
rng = np.random.default_rng(11); d_vat = []; d_nophase = []
for t in rng.uniform(0, T, 2000):
    true = B.skin(C.sample(B, t))[0]; ph = t / T * F; f0 = int(ph) % F; a = ph - int(ph)
    d_vat.append(np.linalg.norm(true - ((1 - a) * P[f0] + a * P[(f0 + 1) % F]), axis=1).max())
    d_nophase.append(np.linalg.norm(true - P[0], axis=1).max())
d_vat = np.array(d_vat); d_nophase = np.array(d_nophase)
rep["pose_jump_phase_handed_over_m"] = dict(max=round(float(d_vat.max()), 4), p99=round(float(np.percentile(d_vat, 99)), 4), median=round(float(np.median(d_vat)), 4))
rep["pose_jump_no_phase_m"] = dict(max=round(float(d_nophase.max()), 4), median=round(float(np.median(d_nophase)), 4))

HG = np.fromfile(ground_p, "<f4").reshape(201, 201)
def mesh_h(x, z):                       # the 1 m mesh: two triangles a cell (same split as the crowd renderer)
    i = np.floor(x).astype(int); j = np.floor(z).astype(int); tx = x - i; tz = z - j
    h00, h10, h01, h11 = HG[j, i], HG[j, i + 1], HG[j + 1, i], HG[j + 1, i + 1]
    up = tx >= tz                       # triangle (00, 10, 11) when tx >= tz, else (00, 11, 01)
    return np.where(up, h00 + (h10 - h00) * tx + (h11 - h10) * tz, h00 + (h11 - h01) * tx + (h01 - h00) * tz)
def cache_h(x, z, s):
    G = HG[::s, ::s]; fx = x / s; fz = z / s; i = np.minimum(np.floor(fx).astype(int), G.shape[1] - 2); j = np.minimum(np.floor(fz).astype(int), G.shape[0] - 2)
    tx = fx - i; tz = fz - j
    return (G[j, i] * (1 - tx) + G[j, i + 1] * tx) * (1 - tz) + (G[j + 1, i] * (1 - tx) + G[j + 1, i + 1] * tx) * tz
x = rng.uniform(0, 192, 200000); z = rng.uniform(0, 192, 200000); ref = mesh_h(x, z)
rep["ground_jump_m"] = {}
for s in (1, 2, 4, 8, 16):
    d = np.abs(cache_h(x, z, s) - ref); rep["ground_jump_m"]["%d m cache" % s] = dict(max=round(float(d.max()), 3), p99=round(float(np.percentile(d, 99)), 3), median=round(float(np.median(d)), 3), cache_kb_per_km2=round((1000 / s + 1) ** 2 * 4 / 1024, 1))

# LOD mix in the crowd scene (vat_crowd.py: rng seed 3, positions uniform -90..90, camera at z = 95, 25 m over the ground)
# LOD chain from vat_lod.py (each LOD is used from the distance where the NEXT finer one... is under 1 pixel):
# full mesh to 30.8 m, 25 % (2,304 verts) to 54.2 m, 6 % sloppy (305 verts) to 212.7 m, 3 % sloppy (123 verts) beyond.
chain = [(0.0, 30.8, len(B.pos), 11496), (30.8, 54.2, 2304, 2872), (54.2, 212.7, 305, 650), (212.7, 1e9, 123, 283)]
r3 = np.random.default_rng(3); X = r3.uniform(-90, 90, 1000); Z = r3.uniform(-90, 90, 1000)
def hat(x, z):
    fx, fz = np.clip(x + 100, 0, 199.999), np.clip(z + 100, 0, 199.999); i, j = fx.astype(int), fz.astype(int); tx, tz = fx - i, fz - j
    return (HG[j, i] * (1 - tx) + HG[j, i + 1] * tx) * (1 - tz) + (HG[j + 1, i] * (1 - tx) + HG[j + 1, i + 1] * tx) * tz
cam = np.array([0.0, float(hat(np.array(0.0), np.array(95.0))) + 25.0, 95.0])
dist = np.sqrt(X ** 2 + (hat(X, Z) - cam[1]) ** 2 + (Z - 95.0) ** 2)
vt = sum(((dist >= a) & (dist < b)).sum() * v for a, b, v, _ in chain); tt = sum(((dist >= a) & (dist < b)).sum() * t for a, b, _, t in chain)
rep["crowd_lod"] = dict(per_band=[int(((dist >= a) & (dist < b)).sum()) for a, b, _, _ in chain], verts_per_frame=int(vt), tris_per_frame=int(tt),
                        verts_full_detail=int(1000 * len(B.pos)), tris_full_detail=1000 * 11496)
rep["crowd_distance_m"] = dict(min=round(float(dist.min()), 1), median=round(float(np.median(dist)), 1), max=round(float(dist.max()), 1))
json.dump(rep, open(out, "w"), indent=1); print(json.dumps(rep, indent=1))
