#!/usr/bin/env python3
"""people_export.py (2026-11-04, v0.67.0). The city NPCs' GPU stand-ins, from Keen's own astronaut and clips. Saved tool.
Like crowd_export.py (the animals), but the astronaut is MANY parts with their own materials (suit, hood, head, gloves ...): every
part is kept as its own mesh part with Keen's textures, all on one vertex list, so the VAT (vertex order of the BUILT model) covers them
all. Helmet off (the city's rooms are sealed): the parts in DROP (Head = the helmet shell, Headlight) are left out.
LODs: Keen's LOD1/LOD2 files equal LOD0 in size (no real reduction), and the full mesh (20,353 vertices) is wider than a D3D11 texture
(16,384) -- and never needed: within 12 m a stand-in becomes a body. So the crowd uses meshoptimizer reductions made PER PART (25 %, 6 %,
3 % of the indices), and MEASURES each one: the worst distance from a full-detail vertex to the reduced surface over the clip's frames
(point-to-triangle, as tools/vat_lod.py), and the camera distance where that error is under 1 pixel (1080 rows, 70 deg FOV).
For each clip ("species") it writes Mod/Models/HS_Crowd_<Name>.mwm (+ _LOD1, _LOD2), the clip's VAT blocks (crowd_blocks/, codes
species*4 + lod), and repacks Mod/Models/HS_Crowd.vat from every block file (the animals' too).
usage: python3 people_export.py <body.mwm> <mod dir> <first species code> Name=clip.mwm [Name=clip.mwm ...]
env: DROP (default "Head,Headlight"), FRACS (default "0.25,0.06,0.03"), F (frames, default 30)
"""
import sys, os, json, subprocess, struct, math
import numpy as np
sys.path.insert(0, os.environ.get("ASTRORENDER", "/home/claude/astro/astrorender")); sv = sys.argv; sys.argv = [sv[0]]
import astrorender as A
sys.argv = sv
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); from fish_export import write_bin
import meshoptimizer as mo

body_p, mod, code0 = sys.argv[1], sys.argv[2], int(sys.argv[3]); clips = [a.split("=", 1) for a in sys.argv[4:]]
DROP = set(os.environ.get("DROP", "Head,Headlight").split(",")); FR = [float(x) for x in os.environ.get("FRACS", "0.25,0.06,0.03").split(",")]
F = int(os.environ.get("F", "30"))
B = A.Body(body_p); mparts = B.m.mesh_parts
parts = [(mp.material.name, np.array(mp.indices, np.int64), mp.material.textures) for mp in mparts if mp.material.name not in DROP]
models = os.path.join(mod, "Models"); os.makedirs(models, exist_ok=True)
TPL = "/home/claude/seabed/reef/HS_UrchinRock.mwm"; env = dict(os.environ, MONO_PATH="/home/claude/gamebin")
blocks_dir = os.environ.get("BLOCKS", os.path.join(mod, "..", "crowd_blocks")); os.makedirs(blocks_dir, exist_ok=True)

def pt_tri_min(P, T):
    """distance from points P (n,3) to the nearest of triangles T (m,3,3). Ericson 5.1.5 (closest point on a triangle), vectorised."""
    best = np.full(len(P), np.inf, np.float32); A_, B_, C_ = T[:, 0], T[:, 1], T[:, 2]
    ab = B_ - A_; ac = C_ - A_
    for s in range(0, len(P), 128):
        p = P[s:s + 128, None, :]; ap = p - A_; d1 = (ab * ap).sum(-1); d2 = (ac * ap).sum(-1)
        bp = p - B_; d3 = (ab * bp).sum(-1); d4 = (ac * bp).sum(-1); cp = p - C_; d5 = (ab * cp).sum(-1); d6 = (ac * cp).sum(-1)
        va = d3 * d6 - d5 * d4; vb = d5 * d2 - d1 * d6; vc = d1 * d4 - d3 * d2
        den = np.where(np.abs(va + vb + vc) < 1e-12, 1e-12, va + vb + vc); v = vb / den; w = vc / den
        q = A_ + ab * v[..., None] + ac * w[..., None]
        # regions (vertex / edge) by clamping: a sufficient approximation is the min of the face projection (inside) and the 3 edges
        def seg(a, b):
            ab_ = b - a; t = np.clip(((p - a) * ab_).sum(-1) / np.maximum((ab_ * ab_).sum(-1), 1e-12), 0, 1); return a + ab_ * t[..., None]
        inside = (va >= 0) & (vb >= 0) & (vc >= 0)
        d_in = np.where(inside, np.linalg.norm(p - q, axis=-1), np.inf)
        d_e = np.minimum(np.minimum(np.linalg.norm(p - seg(A_, B_), axis=-1), np.linalg.norm(p - seg(B_, C_), axis=-1)), np.linalg.norm(p - seg(A_, C_), axis=-1))
        best[s:s + 128] = np.minimum(d_in, d_e).min(1)
    return best

# reduce one part. The suit has many UV seams (one position, several UV vertices); reduced on the raw vertices the seams lock the mesh
# (Backpack 3336 -> 1439 tris at a 6 % target) and the sloppy fallback then joins UV islands (a dark smear, seen in crowd_preview).
# So: reduce on WELDED positions (the seams are not edges any more), then give each output corner the original vertex, of that
# position, whose UV is nearest the UV centre of the original triangle nearest the output triangle (its island).
from scipy.spatial import cKDTree
_key = np.round(B.pos.astype(np.float64) * 1e5).astype(np.int64)
_, canon_first, canon = np.unique(_key, axis=0, return_index=True, return_inverse=True); canon = canon.reshape(-1); weld = canon_first[canon]
uv0 = np.asarray(B.uv, np.float32)
def reduce_part(idx, frac):
    src = weld[idx].astype(np.uint32); t = max(3, int(len(idx) * frac) // 3 * 3); dst = np.zeros(len(idx), np.uint32)
    n = mo.simplify(dst, src, pos0, target_index_count=t, target_error=1.0)
    if n > t * 1.6: n = mo.simplify_sloppy(dst, src, pos0, target_index_count=t, target_error=1.0)
    out = dst[:n].reshape(-1, 3).astype(np.int64)
    out = out[(out[:, 0] != out[:, 1]) & (out[:, 1] != out[:, 2]) & (out[:, 0] != out[:, 2])]
    T0 = idx.reshape(-1, 3); tree = cKDTree(pos0[T0].mean(1)); _, near = tree.query(pos0[out].mean(1))
    uref = uv0[T0[near]].mean(1)                                   # the island's UV centre, per output triangle
    verts = np.unique(idx); groups = {}
    for v in verts: groups.setdefault(int(weld[v]), []).append(int(v))
    res = np.empty_like(out)
    for i in range(len(out)):
        for c in range(3):
            w = int(weld[out[i, c]]); g = groups.get(w)
            if g is None: g = [int(verts[np.argmin(((pos0[verts] - pos0[w]) ** 2).sum(1))])]   # sloppy may pick a vertex outside this part
            res[i, c] = g[0] if len(g) == 1 else g[int(np.argmin(((uv0[g] - uref[i]) ** 2).sum(1)))]
    return res.reshape(-1)

# the LODs: per part, meshoptimizer indices into the ORIGINAL vertices
pos0 = B.pos.astype(np.float32); lods = []
for k, frac in enumerate(FR):
    li = []
    for name, idx, tex in parts:
        li.append(reduce_part(idx, frac))
    lods.append(li)
report = {"body": body_p, "parts": [p[0] for p in parts], "dropped": sorted(DROP), "fractions": FR, "clips": {}}
allfull = np.concatenate([p[1] for p in parts])
for ci, (cname, cpath) in enumerate(clips):
    C = A.Clip(cpath); T = C.duration; code = code0 + ci
    frames = [B.skin(C.sample(B, f / F * T)) for f in range(F)]
    blocks = {}; rec = {"clip": cpath, "seconds": T, "code": code, "lods": []}; lodspec = ""
    for k in list(range(1, len(lods))) + [0]:          # the coarse LODs first: LOD0 carries the measured chain
        li = lods[k]
        used = np.unique(np.concatenate(li)); remap = -np.ones(len(B.pos), np.int64); remap[used] = np.arange(len(used))
        P = B.pos[used].astype(np.float32); N = B.nrm[used].astype(np.float32); UV = B.uv[used].astype(np.float32)
        vat_code = code * 4 + k; props_common = {"user:WindScale": repr(-(1000.0 + vat_code)), "user:WindFrequency": repr(1.0 / T)}
        bin_parts = []
        for (name, idx, tex), I in zip(parts, li):
            if len(I) == 0: continue
            props = dict({"ColorMetalTexture": tex.get("ColorMetalTexture", ""), "NormalGlossTexture": tex.get("NormalGlossTexture", ""), "AddMapsTexture": "Textures\\Fish\\HS_Fish_add.dds"}, **props_common)
            if tex.get("AlphamaskTexture"): props["AlphamaskTexture"] = tex["AlphamaskTexture"]
            bin_parts.append((np.zeros((0, 3), np.float32), np.zeros((0, 3), np.float32), np.zeros((0, 2), np.float32), remap[I], "HS_Crowd_%s_%s" % (cname, name), "MESH", props))
        # write_bin stacks part vertices; here ALL vertices go in once (first part) and every part indexes them
        first = bin_parts[0]; bin_parts[0] = (P, N, UV) + first[3:]
        mn = "HS_Crowd_%s%s" % (cname, "" if k == 0 else "_LOD%d" % k); binp = os.path.join(models, mn + ".bin"); write_bin(binp, bin_parts, shared=True)
        # error of this LOD, measured over the clip's frames: full-detail vertices to the reduced surface
        err = 0.0
        for f in range(0, F, max(1, F // 6)):
            Pf = frames[f][0].astype(np.float32); Tl = Pf[np.concatenate(li)].reshape(-1, 3, 3); full = Pf[np.unique(allfull)]
            err = max(err, float(np.percentile(pt_tri_min(full[::7], Tl), 99.5)))
        dist = 0 if k == 0 else int(math.ceil(err * 540 / math.tan(math.radians(35))))
        rec["lods"].append({"model": mn, "verts": int(len(used)), "tris": int(sum(len(I) for I in li) // 3), "err99_5_m": round(err, 4), "under_1px_beyond_m": dist})
        r = subprocess.run(["mono", "/home/claude/seabed/mwmtool/MwmTool.exe", "build", TPL, os.path.abspath(binp), os.path.abspath(os.path.join(models, mn + ".mwm"))],
                           env=dict(env, MWM_LODS=lodspec if k == 0 else ""), capture_output=True, text=True)
        os.remove(binp)
        if r.returncode != 0 or "built" not in r.stdout: print("FAIL", mn, r.stdout[-1500:], r.stderr[-1500:]); sys.exit(1)
        Bm = A.Body(os.path.join(models, mn + ".mwm")); Pb = np.array(Bm.pos, np.float32); UVb = np.array(Bm.uv, np.float32)
        key_in = np.concatenate([P, UV * 0.01], 1); key_b = np.concatenate([Pb, UVb * 0.01], 1); order = np.empty(len(Pb), np.int64); worst = 0.0
        for s in range(0, len(Pb), 512):
            d = np.linalg.norm(key_b[s:s + 512, None, :] - key_in[None, :, :], axis=2); j = d.argmin(1); order[s:s + 512] = j; worst = max(worst, float(d.min(1).max()))
        rec["lods"][-1]["readback_match_worst"] = round(worst, 6)
        blocks[k] = (np.stack([fr[0][used][order] for fr in frames]), np.stack([fr[1][used][order] for fr in frames]))
        print(cname, rec["lods"][-1], flush=True)
        if k == len(lods) - 1:   # every coarse LOD measured: the chain (never nearer than 13 m: within 12-16 m a stand-in is a body)
            lodspec = ",".join("Models\\%s:%d" % (l["model"], max(l["under_1px_beyond_m"], 13)) for l in rec["lods"]); rec["lod_chain"] = lodspec
    blocks = [blocks[k] for k in range(len(lods))]
    np.savez_compressed(os.path.join(blocks_dir, "HS_Crowd_%s.vatblk.npz" % cname), codes=np.array([code * 4 + b for b in range(len(blocks))]),
                        **{"pos%d" % b: p.astype(np.float16) for b, (p, n_) in enumerate(blocks)}, **{"nrm%d" % b: n_.astype(np.float16) for b, (p, n_) in enumerate(blocks)})
    report["clips"][cname] = rec
for cname, rec in report["clips"].items():
    print("lod chain", cname, rec["lod_chain"])
json.dump(report, open(os.path.join(models, "HS_Crowd_People.json"), "w"), indent=1)
# repack HS_Crowd.vat from every block file (as crowd_export.py)
allb = []
for fn in sorted(os.listdir(blocks_dir)):
    if not fn.endswith(".vatblk.npz"): continue
    z = np.load(os.path.join(blocks_dir, fn)); allb += [(int(c), z["pos%d" % b], z["nrm%d" % b]) for b, c in enumerate(z["codes"])]
allb.sort(key=lambda x: x[0])
Fs = {b[1].shape[0] for b in allb}; assert len(Fs) == 1, "every block must have the same frame count: %s" % Fs
W = max(b[1].shape[1] for b in allb); place = []; col = 0; row = 0
for c, pos, nrm in allb:
    n = pos.shape[1]
    if col + n > W: col = 0; row += 2 * F
    place.append((c, col, row, n)); col += n
H = row + 2 * F; assert W <= 16384 and H <= 16384, (W, H)
vat = np.zeros((H, W, 4), np.float16)
for (c, x, y, n), (_, pos, nrm) in zip(place, allb): vat[y:y + F, x:x + n, :3] = pos; vat[y + F:y + 2 * F, x:x + n, :3] = nrm
with open(os.path.join(models, "HS_Crowd.vat"), "wb") as f:
    f.write(b"HSVAT1\0\0" + struct.pack("<iiii", W, H, F, len(place)) + b"".join(struct.pack("<iiii", *p) for p in place)); f.write(vat.tobytes())
print(json.dumps({"vat_width": W, "vat_rows": H, "vat_mb": round(vat.nbytes / 1e6, 1), "blocks": len(place)}))
