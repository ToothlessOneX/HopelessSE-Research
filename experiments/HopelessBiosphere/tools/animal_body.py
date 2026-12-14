#!/usr/bin/env python3
"""animal_body.py (2026-11-04). AN ANIMAL FOR THE GPU CROWD, MADE FROM MEASUREMENTS, for species the game has no model of. Saved tool.
Owner rules: no model of an animal -> make it; natural objects are built from real photos, every value from published data.
A species is a spec module tools/animals/<name>.py (sizes from field measurements, proportions measured off a reference photo, coat
colours sampled from that photo, gait numbers from published locomotion studies). This engine turns it into the crowd's files:
  1. SHAPE: the body is a smooth union of simple solids (ellipsoids, tapered capsules) placed on the measured outline; marching cubes
     (skimage) on a 2.5 mm grid gives the surface.
  2. SKELETON: bones with their joint positions; each solid belongs to a bone; skin weights fall off with the distance to each bone's
     solids (exp(-d / 8 mm), best 3) -- weights follow the shape, so joints bend where the body bends.
  3. CLIPS: the spec poses the skeleton per phase (forward kinematics; legs by 2-bone inverse kinematics on foot paths, the planted foot
     moving back at exactly the clip's ground speed: no foot slide unless a target is out of reach, which is MEASURED and reported).
  4. LODS: meshoptimizer reductions; each its own UV atlas (xatlas: no two surfaces share texels) and its own coat texture, baked from
     the spec's colour function at each texel's 3D point; error of each LOD measured over the clip (vat_pack.lod_error).
  5. FILES: Mod/Models/HS_Crowd_<Clip>[_LODn].mwm, Mod/Textures/Crowd/HS_<Species>[_LODn]_cm/_ng.dds, the VAT blocks, HS_Crowd.vat.
Conventions (as Keen's crowd models, measured): the body faces -Z, Y up, feet at y = 0; the triangle cross product points AGAINST the
outward normal (Keen's wolf: 99.6 % of triangles).
usage: python3 animal_body.py <species> <mod dir> <first species code>      env F (frames, 30), OUT (preview png dir)
"""
import sys, os, math, json, importlib
import numpy as np
from skimage import measure
import meshoptimizer as mo
import xatlas, cv2
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import vat_pack as VP
from fish_dds import write_dds

# ------------------------------------------------------------------ solids and their distances
def d_ellipsoid(p, c, r, rot=None):
    q = p - c
    if rot is not None: q = q @ rot          # into the solid's frame (rot: columns = its axes)
    k0 = np.linalg.norm(q / r, axis=-1); return (k0 - 1) * min(r)
def d_capsule(p, a, b, ra, rb):
    ab = b - a; t = np.clip(((p - a) @ ab) / (ab @ ab), 0, 1); return np.linalg.norm(p - (a + t[..., None] * ab), axis=-1) - (ra + (rb - ra) * t)
def dist(p, s):
    if s["kind"] == "ell": return d_ellipsoid(p, np.array(s["c"]), np.array(s["r"]), s.get("rot"))
    return d_capsule(p, np.array(s["a"]), np.array(s["b"]), s["ra"], s["rb"])
def smin(a, b, k):
    h = np.maximum(k - np.abs(a - b), 0) / k; return np.minimum(a, b) - h ** 3 * k / 6
def rot_x(a): c, s = math.cos(a), math.sin(a); return np.array([[1, 0, 0], [0, c, -s], [0, s, c]])
def rot_y(a): c, s = math.cos(a), math.sin(a); return np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])
def rot_z(a): c, s = math.cos(a), math.sin(a); return np.array([[c, -s, 0], [s, c, 0], [0, 0, 1]])

def field(P, solids):
    d = None
    for s in solids:
        ds = dist(P, s); d = ds if d is None else smin(d, ds, s.get("k", 0.012))
    return d

# ------------------------------------------------------------------ skeleton
class Rig:
    def __init__(self, bones):
        self.names = [b[0] for b in bones]; self.parent = [self.names.index(b[1]) if b[1] else -1 for b in bones]
        self.head = np.array([b[2] for b in bones], float); self.i = {n: k for k, n in enumerate(self.names)}
    def world(self, local):
        """local: {bone: (R 3x3, t 3)} rotation about the bone's head, t a shift of the head in the parent's frame -> (R_w, T_w) per bone:
        a rest point v of bone b goes to R_w[b] @ (v - head_b) + T_w[b]."""
        n = len(self.names); Rw = [None] * n; Tw = [None] * n
        for b in range(n):
            R, t = local.get(self.names[b], (np.eye(3), np.zeros(3)))
            if self.parent[b] < 0: Rw[b] = R; Tw[b] = self.head[b] + t
            else:
                p = self.parent[b]; Rw[b] = Rw[p] @ R; Tw[b] = Rw[p] @ (self.head[b] - self.head[p] + t) + Tw[p]
        return Rw, Tw

def ik2(hip, target, a, b, bend):
    """2-bone IK in the y-z plane: hip and target (y, z); returns (knee (y, z), reached). bend = +1: the joint lies toward -z (forward,
    a knee), -1: toward +z (backward, an elbow)."""
    dy, dz = target[0] - hip[0], target[1] - hip[1]; L = math.hypot(dy, dz); reached = True
    if L > a + b - 1e-6: L2 = a + b - 1e-6; reached = False
    elif L < abs(a - b) + 1e-6: L2 = abs(a - b) + 1e-6; reached = False
    else: L2 = L
    # angles in the (z, y) plane from +z: a downward chain is near -90 deg; ang - A_ turns the joint toward -z (forward) for bend +1
    ang = math.atan2(dy, dz); cosA = (a * a + L2 * L2 - b * b) / (2 * a * L2); A_ = math.acos(max(-1, min(1, cosA)))
    k = ang - bend * A_
    knee = (hip[0] + a * math.sin(k), hip[1] + a * math.cos(k))
    return knee, reached

# ------------------------------------------------------------------ build
def build(spec, mod, code0, F=30, out=None):
    S = spec; rng = np.random.default_rng(7)
    lo = np.array(S.BOX[0]); hi = np.array(S.BOX[1]); step = S.GRID
    xs = np.arange(lo[0], hi[0] + step, step); ys = np.arange(lo[1], hi[1] + step, step); zs = np.arange(lo[2], hi[2] + step, step)
    G = np.stack(np.meshgrid(xs, ys, zs, indexing="ij"), -1).reshape(-1, 3)
    vol = np.concatenate([field(G[i:i + 400000], S.SOLIDS) for i in range(0, len(G), 400000)]).reshape(len(xs), len(ys), len(zs))
    V, Fc, Nm, _ = measure.marching_cubes(vol, 0.0, spacing=(step, step, step)); V = V + lo
    # outward normal from the field's gradient (marching-cubes normals point down the gradient: flip)
    Nm = -Nm / np.maximum(np.linalg.norm(Nm, axis=1, keepdims=True), 1e-9)
    # winding: the cross product AGAINST the outward normal (Keen's convention)
    c = np.cross(V[Fc[:, 1]] - V[Fc[:, 0]], V[Fc[:, 2]] - V[Fc[:, 0]]); s = (c * Nm[Fc].mean(1)).sum(1); Fc[s > 0] = Fc[s > 0][:, ::-1]
    print("surface: %d vertices, %d triangles (grid %.1f mm)" % (len(V), len(Fc), step * 1000), flush=True)
    rig = Rig(S.BONES)
    # skin weights: per bone the nearest of its solids; w = exp(-max(d,0)/sigma), best 3
    nb = len(rig.names); D = np.full((len(V), nb), np.inf)
    for s in S.SOLIDS: b = rig.i[s["bone"]]; D[:, b] = np.minimum(D[:, b], dist(V, s))
    # the main bone: the one whose solid makes the surface there (least distance); it blends only with its parent and children (a belly
    # vertex never follows a foot lying under it), w = exp(-(d_b - d_main) / sigma), best 3
    main = np.argmin(D, axis=1); adj = np.zeros((nb, nb), bool)
    for b in range(nb):
        adj[b, b] = True
        if rig.parent[b] >= 0: adj[b, rig.parent[b]] = adj[rig.parent[b], b] = True
    W = np.exp(-(D - D[np.arange(len(V)), main][:, None]) / S.SKIN_SIGMA); W[~np.isfinite(D)] = 0; W[~adj[main]] = 0
    top = np.argsort(-W, axis=1)[:, :3]; Wt = np.take_along_axis(W, top, 1); Wt /= np.maximum(Wt.sum(1, keepdims=True), 1e-12)
    def skin(local):
        Rw, Tw = rig.world(local); Rs = np.stack(Rw); Ts = np.stack(Tw)
        P = np.zeros_like(V); N = np.zeros_like(Nm)
        for j in range(3):
            b = top[:, j]; w = Wt[:, j:j + 1]
            P += w * (np.einsum("nij,nj->ni", Rs[b], V - rig.head[b]) + Ts[b]); N += w * np.einsum("nij,nj->ni", Rs[b], Nm)
        return P, N / np.maximum(np.linalg.norm(N, axis=1, keepdims=True), 1e-9)
    # clips: frames of the whole surface
    clips = {}; miss = {}
    for cname, clip in S.CLIPS.items():
        fr = []; worst = 0.0
        for f in range(F):
            local, m = clip["pose"](f / F, rig); worst = max(worst, m); fr.append(skin(local))
        clips[cname] = fr; miss[cname] = worst
        print("clip %s: %.3f s, %s, worst IK miss %.1f mm" % (cname, clip["seconds"], clip.get("note", ""), worst * 1000), flush=True)
    # LODs: reductions of the welded surface (indices into V)
    lods = []
    src = Fc.astype(np.uint32).reshape(-1)
    for k, tris in enumerate(S.LOD_TRIS):
        dst = np.zeros(len(src), np.uint32); n = mo.simplify(dst, src, V.astype(np.float32), target_index_count=tris * 3, target_error=0.05)
        if n > tris * 3 * 1.5: n = mo.simplify_sloppy(dst, src, V.astype(np.float32), target_index_count=tris * 3, target_error=0.05)
        lods.append(dst[:n].astype(np.int64).reshape(-1, 3)); print("LOD%d: %d triangles" % (k, n // 3), flush=True)
    models = os.path.join(mod, "Models"); texd = os.path.join(mod, "Textures", "Crowd"); os.makedirs(models, exist_ok=True); os.makedirs(texd, exist_ok=True)
    blocks_dir = os.environ.get("BLOCKS", os.path.join(mod, "..", "crowd_blocks"))
    report = {"species": S.NAME, "sources": S.SOURCES, "ik_miss_mm": {k: round(v * 1000, 1) for k, v in miss.items()}, "lods": []}
    # per LOD: UV atlas, coat texture, model per clip, VAT block per clip
    lod_data = []
    for k, T in enumerate(lods):
        used = np.unique(T); remap = -np.ones(len(V), np.int64); remap[used] = np.arange(len(used)); Tl = remap[T]
        vmap, Ia, UVa = xatlas.parametrize(V[used].astype(np.float32), Tl.astype(np.uint32))
        verts = used[vmap]                                          # LOD vertex -> surface vertex
        size = S.TEX[k]; cm, ng = bake(S, V, Nm, verts, Ia, UVa, size)
        tname = "HS_%s%s" % (S.NAME, "" if k == 0 else "_LOD%d" % k)
        write_dds(os.path.join(texd, tname + "_cm.dds"), cm, "cm"); write_dds(os.path.join(texd, tname + "_ng.dds"), ng, "ng")
        if out: cv2.imwrite(os.path.join(out, tname + "_cm.png"), (cm[..., 2::-1] * 255).astype(np.uint8))
        lod_data.append((verts, Ia.astype(np.int64), UVa.astype(np.float32), tname))
    for ci, (cname, clip) in enumerate(S.CLIPS.items()):
        code = code0 + ci; mname = S.NAME + clip["suffix"]; blocks = []; lodrec = []; lodspec = ""
        order_k = list(range(1, len(lods))) + [0]
        errs = {}
        for k in order_k:
            verts, Ia, UVa, tname = lod_data[k]
            P = V[verts].astype(np.float32); N = Nm[verts].astype(np.float32); UV = UVa.copy(); UV[:, 1] = 1 - UV[:, 1]
            props = {"ColorMetalTexture": "Textures\\Crowd\\%s_cm.dds" % tname, "NormalGlossTexture": "Textures\\Crowd\\%s_ng.dds" % tname,
                     "AddMapsTexture": "Textures\\Fish\\HS_Fish_add.dds", "user:WindScale": repr(-(1000.0 + code * 4 + k)), "user:WindFrequency": repr(1.0 / clip["seconds"])}
            mn = "HS_Crowd_%s%s" % (mname, "" if k == 0 else "_LOD%d" % k)
            if k > 0:
                err, d = VP.lod_error([fr[0] for fr in clips[cname]], verts[Ia.reshape(-1)]); errs[k] = (err, d)
            order, worst = VP.build_model(models, mn, P, N, UV, Ia.reshape(-1), mn, props, lodspec if k == 0 else "")
            pos = np.stack([fr[0][verts][order] for fr in clips[cname]]); nrm = np.stack([fr[1][verts][order] for fr in clips[cname]])
            blocks.append((k, pos, nrm)); lodrec.append({"model": mn, "verts": int(len(order)), "tris": int(len(Ia)), "readback_worst": round(worst, 6)})
            if k == len(lods) - 1:
                lodspec = ",".join("Models\\HS_Crowd_%s_LOD%d:%d" % (mname, j, max(errs[j][1], S.LOD_MIN_M)) for j in range(1, len(lods)))
        blocks.sort(key=lambda x: x[0])
        VP.save_blocks(blocks_dir, mname, [code * 4 + k for k, _, _ in blocks], [(p, n) for _, p, n in blocks])
        report["lods"].append({"clip": mname, "code": code, "seconds": clip["seconds"], "lod_chain": lodspec, "models": lodrec,
                               "lod_error_m": {str(k): round(e[0], 4) for k, e in errs.items()}})
        print(mname, lodspec, flush=True)
    report["vat"] = VP.repack(models, blocks_dir); print(json.dumps(report["vat"]))
    json.dump(report, open(os.path.join(models, "HS_Crowd_%s.json" % S.NAME), "w"), indent=1)
    return report

# ------------------------------------------------------------------ coat texture
def bake(S, V, Nm, verts, I, UV, size):
    """Rasterise each atlas triangle; every texel gets its 3D rest point (barycentric of the surface vertices) and the spec's colour there."""
    H = Wd = size; Pmap = np.zeros((H, Wd, 3), np.float32); Nmap = np.zeros((H, Wd, 3), np.float32); have = np.zeros((H, Wd), bool)
    P3 = V[verts]; N3 = Nm[verts]; uv = UV * np.array([Wd - 1, H - 1])
    for t in I:
        a, b, c = uv[t[0]], uv[t[1]], uv[t[2]]
        x0, x1 = int(max(0, math.floor(min(a[0], b[0], c[0])))), int(min(Wd - 1, math.ceil(max(a[0], b[0], c[0]))))
        y0, y1 = int(max(0, math.floor(min(a[1], b[1], c[1])))), int(min(H - 1, math.ceil(max(a[1], b[1], c[1]))))
        if x1 < x0 or y1 < y0: continue
        gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + 0.0, np.arange(y0, y1 + 1) + 0.0)
        den = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
        if abs(den) < 1e-12: continue
        l1 = ((b[1] - c[1]) * (gx - c[0]) + (c[0] - b[0]) * (gy - c[1])) / den; l2 = ((c[1] - a[1]) * (gx - c[0]) + (a[0] - c[0]) * (gy - c[1])) / den; l3 = 1 - l1 - l2
        m = (l1 >= -0.02) & (l2 >= -0.02) & (l3 >= -0.02)
        if not m.any(): continue
        p = l1[..., None] * P3[t[0]] + l2[..., None] * P3[t[1]] + l3[..., None] * P3[t[2]]
        n = l1[..., None] * N3[t[0]] + l2[..., None] * N3[t[1]] + l3[..., None] * N3[t[2]]
        yy, xx = gy[m].astype(int), gx[m].astype(int); Pmap[yy, xx] = p[m]; Nmap[yy, xx] = n[m]; have[yy, xx] = True
    col = np.zeros((H, Wd, 3), np.float32); idx = np.nonzero(have)
    col[idx] = S.colour(Pmap[idx], Nmap[idx] / np.maximum(np.linalg.norm(Nmap[idx], axis=1, keepdims=True), 1e-9))
    # pad charts outward (no dark seams in the mips)
    c8 = (np.clip(col, 0, 1) * 255).astype(np.uint8); mask = (~have).astype(np.uint8) * 255
    c8 = cv2.inpaint(c8, mask, 3, cv2.INPAINT_TELEA)
    cm = np.concatenate([c8.astype(np.float32) / 255, np.zeros((H, Wd, 1), np.float32)], -1)                  # alpha = metalness 0
    ng = np.zeros((H, Wd, 4), np.float32); ng[..., 0] = 0.5; ng[..., 1] = 0.5; ng[..., 2] = 1.0; ng[..., 3] = S.GLOSS   # flat normal, fur gloss
    return np.flipud(cm).copy(), ng

if __name__ == "__main__":
    name, mod, code0 = sys.argv[1], sys.argv[2], int(sys.argv[3])
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "animals")); spec = importlib.import_module(name)
    out = os.environ.get("OUT");
    if out: os.makedirs(out, exist_ok=True)
    build(spec, mod, code0, int(os.environ.get("F", "30")), out)
