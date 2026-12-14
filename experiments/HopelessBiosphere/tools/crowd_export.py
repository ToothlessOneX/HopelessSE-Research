#!/usr/bin/env python3
"""crowd_export.py (2026-11-03). The GPU animal crowd's game files, from Keen's own body and clip. Saved tool.
For one species it writes, into <mod dir>/Models:
  HS_Crowd_<Name>.mwm (+ _LOD1.._LOD3): the body in its bind pose, ONE part, its material carrying
      WindScale = -(1000 + code)   code = species * 4 + lod: the VAT block the vertex shader reads (Game/FishShader.cs, crowd branch)
      WindFrequency = 1 / clip length (cycles per second at the clip's own speed)
      the game's own Color/NormalGloss textures, and HS_Fish_add.dds (add-map alpha 0, so the per-animal key colour, which carries
      the walk phase, never tints the body; PixelUtilsMaterials.FeedOutputInternal: ColorizeGray(..., coloring = add.a)).
  HS_Crowd.vat: the vertex-animation texture of every block, fp16 RGBA, width = the largest vertex count; for each block F rows of
      positions then F rows of normals, in the vertex order of the BUILT .mwm (read back here, matched to the input by position + UV).
LODs: the index sets of tools/vat_lod.py (lod_025, lod_006, lod_003 .npy), each made compact (only the vertices it uses).
usage: python3 crowd_export.py <name> <species code> <body.mwm> <clip.mwm> <lod dir> <mod dir> [frames]
"""
import sys, os, struct, subprocess, json
import numpy as np
sys.path.insert(0, os.environ.get("ASTRORENDER", "/home/claude/astro/astrorender")); sv = sys.argv; sys.argv = [sv[0]]
import astrorender as A
sys.argv = sv
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); from fish_export import write_bin

name, code, body_p, clip_p, lod_dir, mod = sys.argv[1:7]; code = int(code); F = int(sys.argv[7]) if len(sys.argv) > 7 else 30
B = A.Body(body_p); C = A.Clip(clip_p); T = C.duration
mat = B.m.mesh_parts[0].material; tex = mat.textures
idx0 = np.concatenate([i for _, i, _ in B.parts]).astype(np.int64)
# LOD chain: env LODS="lod_025:31,lod_006:54,lod_003:213" (index files from vat_lod.py : distance where the coarser one is under 1 pixel);
# the default is the wolf's measured chain (2026-11-03). At most 3 LODs (codes species*4 + 0..3).
spec = os.environ.get("LODS", "lod_025:31,lod_006:54,lod_003:213")
LODS = [("", idx0, 0)] + [("_LOD%d" % (k + 1), np.load(os.path.join(lod_dir, f + ".npy")).ravel(), int(d)) for k, (f, d) in enumerate(x.split(":") for x in spec.split(",") if x)]
# env MORPH=<module>: a species made from another rig by measured proportions (tools/morph_coyote.py); its rest pose and every frame
# come from the morph's own skinning. env CM=<texture path in the mod> replaces the colour texture (e.g. the coyote's coat).
if os.environ.get("MORPH"):
    import importlib; MM = importlib.import_module("morph_" + os.environ["MORPH"]); morph = MM.Morph(B, C); REST_P, REST_N = morph.rest()
    frames = [morph.skin(C.sample(B, f / F * T)) for f in range(F)]
else:
    REST_P, REST_N = B.pos, B.nrm
    frames = [B.skin(C.sample(B, f / F * T)) for f in range(F)]                                   # (pos, nrm, _) in the full vertex order
models = os.path.join(mod, "Models"); os.makedirs(models, exist_ok=True)
TPL = "/home/claude/seabed/reef/HS_UrchinRock.mwm"; env = dict(os.environ, MONO_PATH="/home/claude/gamebin")
blocks = []; rep = {"name": name, "clip_s": T, "frames": F, "lods": []}
for k, (suf, I, dist) in enumerate(LODS):
    used = np.unique(I); remap = -np.ones(len(B.pos), np.int64); remap[used] = np.arange(len(used))
    P = REST_P[used].astype(np.float32); N = REST_N[used].astype(np.float32); UV = B.uv[used].astype(np.float32); Il = remap[I]
    vat_code = code * 4 + k
    props = {"ColorMetalTexture": os.environ.get("CM", tex["ColorMetalTexture"]), "NormalGlossTexture": tex["NormalGlossTexture"], "AddMapsTexture": "Textures\\Fish\\HS_Fish_add.dds",
             "user:WindScale": repr(-(1000.0 + vat_code)), "user:WindFrequency": repr(1.0 / T)}
    mn = "HS_Crowd_%s%s" % (name, suf); binp = os.path.join(models, mn + ".bin")
    write_bin(binp, [(P, N, UV, Il, "HS_Crowd_%s" % name, "MESH", props)])
    lods = "" if k else ",".join("Models\\HS_Crowd_%s%s:%d" % (name, s, d) for s, _, d in LODS[1:])
    r = subprocess.run(["mono", "/home/claude/seabed/mwmtool/MwmTool.exe", "build", TPL, os.path.abspath(binp), os.path.abspath(os.path.join(models, mn + ".mwm"))],
                       env=dict(env, MWM_LODS=lods), capture_output=True, text=True)
    os.remove(binp)
    if r.returncode != 0 or "built" not in r.stdout: print("FAIL", mn, r.stdout[-400:], r.stderr[-400:]); sys.exit(1)
    # read the BUILT model back and match its vertices to ours (position + UV): the VAT must follow the file's order
    Bm = A.Body(os.path.join(models, mn + ".mwm")); Pb = np.array(Bm.pos, np.float32); UVb = np.array(Bm.uv, np.float32)
    key_in = np.concatenate([P, UV * 0.01], 1); key_b = np.concatenate([Pb, UVb * 0.01], 1)
    order = np.empty(len(Pb), np.int64); worst = 0.0
    for s in range(0, len(Pb), 512):
        d = np.linalg.norm(key_b[s:s + 512, None, :] - key_in[None, :, :], axis=2); j = d.argmin(1); order[s:s + 512] = j; worst = max(worst, float(d.min(1).max()))
    same_order = bool((order == np.arange(len(order))).all())
    pos = np.stack([fr[0][used][order] for fr in frames]); nrm = np.stack([fr[1][used][order] for fr in frames])
    blocks.append((pos, nrm))
    rep["lods"].append(dict(model=mn, verts=int(len(Pb)), tris=int(len(Il) // 3), vat_code=vat_code, distance_m=dist, readback_match_worst=round(worst, 5), file_order_same_as_input=same_order))
    print(rep["lods"][-1], flush=True)
# this species' blocks are kept as <mod>/../crowd_blocks/HS_Crowd_<name>.vatblk.npz (env BLOCKS); HS_Crowd.vat is then packed from EVERY species' block file
blocks_dir = os.environ.get("BLOCKS", os.path.join(mod, "..", "crowd_blocks")); os.makedirs(blocks_dir, exist_ok=True)   # build inputs, not game files
np.savez_compressed(os.path.join(blocks_dir, "HS_Crowd_%s.vatblk.npz" % name), codes=np.array([code * 4 + b for b in range(len(blocks))]),
                    **{"pos%d" % b: p.astype(np.float16) for b, (p, n_) in enumerate(blocks)}, **{"nrm%d" % b: n_.astype(np.float16) for b, (p, n_) in enumerate(blocks)})
allb = []
for fn in sorted(os.listdir(blocks_dir)):
    if not fn.endswith(".vatblk.npz"): continue
    z = np.load(os.path.join(blocks_dir, fn)); allb += [(int(c), z["pos%d" % b], z["nrm%d" % b]) for b, c in enumerate(z["codes"])]
allb.sort(key=lambda x: x[0])
# shelf packing (each shelf 2F rows): a block goes right of the last one on the current shelf if it fits the widest block's width, else on
# a new shelf. Header: magic, W, H, F, n, then per block (code, column, row, vertex count). The shader gets the same table (FishShader).
W = max(b[1].shape[1] for b in allb); place = []; col = 0; row = 0
for c, pos, nrm in allb:
    n = pos.shape[1]
    if col + n > W: col = 0; row += 2 * F
    place.append((c, col, row, n)); col += n
H = row + 2 * F
vat = np.zeros((H, W, 4), np.float16)
for (c, x, y, n), (_, pos, nrm) in zip(place, allb):
    vat[y:y + F, x:x + n, :3] = pos; vat[y + F:y + 2 * F, x:x + n, :3] = nrm
mine = next(p for p in place if p[0] == code * 4)
err = float(np.abs(vat[mine[2]:mine[2] + F, mine[1]:mine[1] + mine[3], :3].astype(np.float32) - blocks[0][0]).max())
with open(os.path.join(models, "HS_Crowd.vat"), "wb") as f:
    f.write(b"HSVAT1\0\0" + struct.pack("<iiii", W, H, F, len(place)) + b"".join(struct.pack("<iiii", *p) for p in place)); f.write(vat.tobytes())
rep["blocks"] = place
rep.update(vat_width=W, vat_rows=H, vat_bytes=int(vat.nbytes), fp16_position_error_m=round(err, 5))
json.dump(rep, open(os.path.join(models, "HS_Crowd_%s.json" % name), "w"), indent=1); print(json.dumps({k: v for k, v in rep.items() if k != "lods"}))
