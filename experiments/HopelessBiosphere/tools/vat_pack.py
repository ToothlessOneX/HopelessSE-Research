#!/usr/bin/env python3
"""vat_pack.py (2026-11-04). Shared steps of every crowd export (saved tool module; tools/animal_body.py uses it):
  build_model  write one single-part model with MwmTool (the urchin template), read it back and give the VAT order (the built file's
               vertex order, matched by position + UV, as crowd_export.py / people_export.py do);
  lod_error    the 99.5th percentile distance from full-detail vertices to a reduced surface (Ericson 5.1.5, as people_export.py),
               and the camera distance where it is under one pixel (1080 rows, 70 deg FOV);
  save_blocks  one species' VAT blocks (crowd_blocks/HS_Crowd_<Name>.vatblk.npz, codes species*4 + lod);
  repack       HS_Crowd.vat from every block file (shelf packing; header: magic, W, H, F, n, then per block code, column, row, count).
"""
import os, sys, struct, json, math, subprocess
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); from fish_export import write_bin
sys.path.insert(0, os.environ.get("ASTRORENDER", "/home/claude/astro/astrorender")); sv = sys.argv; sys.argv = [sv[0]]
import astrorender as A
sys.argv = sv
TPL = "/home/claude/seabed/reef/HS_UrchinRock.mwm"; MWMTOOL = "/home/claude/seabed/mwmtool/MwmTool.exe"

def build_model(models, mn, P, N, UV, I, part, props, lodspec=""):
    binp = os.path.join(models, mn + ".bin"); write_bin(binp, [(P, N, UV, I, part, "MESH", props)])
    r = subprocess.run(["mono", MWMTOOL, "build", TPL, os.path.abspath(binp), os.path.abspath(os.path.join(models, mn + ".mwm"))],
                       env=dict(os.environ, MONO_PATH="/home/claude/gamebin", MWM_LODS=lodspec), capture_output=True, text=True)
    os.remove(binp)
    if r.returncode != 0 or "built" not in r.stdout: raise RuntimeError("MwmTool failed for %s: %s %s" % (mn, r.stdout[-1500:], r.stderr[-1500:]))
    Bm = A.Body(os.path.join(models, mn + ".mwm")); Pb = np.array(Bm.pos, np.float32); UVb = np.array(Bm.uv, np.float32)
    key_in = np.concatenate([P, UV * 0.01], 1); key_b = np.concatenate([Pb, UVb * 0.01], 1); order = np.empty(len(Pb), np.int64); worst = 0.0
    for s in range(0, len(Pb), 512):
        d = np.linalg.norm(key_b[s:s + 512, None, :] - key_in[None, :, :], axis=2); j = d.argmin(1); order[s:s + 512] = j; worst = max(worst, float(d.min(1).max()))
    return order, worst

def pt_tri_min(P, T):
    best = np.full(len(P), np.inf, np.float32); A_, B_, C_ = T[:, 0], T[:, 1], T[:, 2]; ab = B_ - A_; ac = C_ - A_
    for s in range(0, len(P), 128):
        p = P[s:s + 128, None, :]; ap = p - A_; d1 = (ab * ap).sum(-1); d2 = (ac * ap).sum(-1); bp = p - B_; d3 = (ab * bp).sum(-1); d4 = (ac * bp).sum(-1)
        cp = p - C_; d5 = (ab * cp).sum(-1); d6 = (ac * cp).sum(-1); va = d3 * d6 - d5 * d4; vb = d5 * d2 - d1 * d6; vc = d1 * d4 - d3 * d2
        den = np.where(np.abs(va + vb + vc) < 1e-12, 1e-12, va + vb + vc); v = vb / den; w = vc / den; q = A_ + ab * v[..., None] + ac * w[..., None]
        def seg(a, b):
            ab_ = b - a; t = np.clip(((p - a) * ab_).sum(-1) / np.maximum((ab_ * ab_).sum(-1), 1e-12), 0, 1); return a + ab_ * t[..., None]
        inside = (va >= 0) & (vb >= 0) & (vc >= 0); d_in = np.where(inside, np.linalg.norm(p - q, axis=-1), np.inf)
        d_e = np.minimum(np.minimum(np.linalg.norm(p - seg(A_, B_), axis=-1), np.linalg.norm(p - seg(B_, C_), axis=-1)), np.linalg.norm(p - seg(A_, C_), axis=-1))
        best[s:s + 128] = np.minimum(d_in, d_e).min(1)
    return best

def lod_error(full_frames, I_lod, sample=7):
    """full_frames: list of (n,3) positions over a clip; I_lod: index list into the same vertices. -> (err m, distance m)."""
    err = 0.0; used = np.unique(I_lod)
    for Pf in full_frames[::max(1, len(full_frames) // 6)]:
        Pf = np.asarray(Pf, np.float32); err = max(err, float(np.percentile(pt_tri_min(Pf[::sample], Pf[I_lod].reshape(-1, 3, 3)), 99.5)))
    return err, int(math.ceil(err * 540 / math.tan(math.radians(35))))

def save_blocks(blocks_dir, name, codes, blocks):
    os.makedirs(blocks_dir, exist_ok=True)
    np.savez_compressed(os.path.join(blocks_dir, "HS_Crowd_%s.vatblk.npz" % name), codes=np.array(codes),
                        **{"pos%d" % b: p.astype(np.float16) for b, (p, n) in enumerate(blocks)}, **{"nrm%d" % b: n.astype(np.float16) for b, (p, n) in enumerate(blocks)})

def repack(models, blocks_dir):
    allb = []
    for fn in sorted(os.listdir(blocks_dir)):
        if not fn.endswith(".vatblk.npz"): continue
        z = np.load(os.path.join(blocks_dir, fn)); allb += [(int(c), z["pos%d" % b], z["nrm%d" % b]) for b, c in enumerate(z["codes"])]
    allb.sort(key=lambda x: x[0]); codes = [b[0] for b in allb]; assert len(codes) == len(set(codes)), "a VAT code is used twice"
    Fs = {b[1].shape[0] for b in allb}; assert len(Fs) == 1, "every block must have the same frame count: %s" % Fs; F = Fs.pop()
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
    return {"vat_width": W, "vat_rows": H, "vat_mb": round(vat.nbytes / 1e6, 1), "blocks": len(place)}
