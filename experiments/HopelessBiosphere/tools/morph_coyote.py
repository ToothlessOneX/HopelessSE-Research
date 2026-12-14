#!/usr/bin/env python3
"""morph_coyote.py (2026-11-03). The COYOTE body for the GPU crowd, made from Keen's wolf (the nearest rig in the game) by measured
proportions, and its coat recoloured from photos. Saved tool; imported by crowd_export.py (env MORPH=coyote) and run directly for the coat.
MEASURED (Gese & Bekoff 2004, IUCN Canid Action Plan, Table 4.1.1, Maine column = Richens & Hugie 1974, the eastern coyote):
  head-body 888 mm male / 836 mm female, tail 363 / 343 mm, hind foot 209 / 197 mm, mass 15.8 / 13.7 kg. Means: 862, 353, 203 mm, 14.8 kg.
  -> uniform scale S = 0.862 / (the wolf model's nose-to-tail-base length); legs below the elbow and knee lengthened so the hind foot
     is 0.203 m (the scaled wolf's is shorter: coyotes are leggier).
  "longer ears ... thinner frame, face, and muzzle", "carries its tail downwards when walking" (Wikipedia, Coyote, Description; Bekoff).
  GAME CHOICE (no number found): ears x 1.25, muzzle and jaw 0.85 wide, tail 35 deg down (the angle in the reference photo below).
COAT: the wolf's own fur texture, recoloured per body region with colour RATIOS measured from a public-domain side photo
  (commons.wikimedia.org File:Canis_latrans_walking.jpg, sampled in the browser 2026-11-03): saddle (116,92,76), legs (151,117,89),
  throat (154,132,126), ears (124,101,93), tail (133,104,88); "the tip of the tail is usually black", "belly and throat paler"
  (Gese & Bekoff 2004). Regions come from the bone each triangle is skinned to. The wolf's brightness detail is kept.
usage: python3 morph_coyote.py <wolf.mwm> <out png>      (writes the coat; then fish_dds-style BC7 via write_dds)
"""
import sys, os, math
import numpy as np
sys.path.insert(0, os.environ.get("ASTRORENDER", "/home/claude/astro/astrorender"))
_sv = sys.argv; sys.argv = [_sv[0]]
import astrorender as A
sys.argv = _sv

HEAD_BODY, HIND_FOOT = 0.862, 0.203
EARS, MUZZLE_W = 1.25, 0.85
# v3 (second side-by-side): the tail is set so its base-to-tip line hangs TAIL_ANGLE below the horizontal, the angle MEASURED in the
# reference photo (base (195,280) -> tip (118,402) in the 800 px view: 58 deg); the wolf's rest tail already droops, so a fixed turn
# made it vertical. The trunk is slimmer ("thinner frame"): width x 0.88, and the belly line raised (trunk depth x 0.85 below the spine):
# both GAME CHOICE from the photo's outline, where the coyote's legs show longer under a shallower chest than the scaled wolf's.
TAIL_ANGLE, TRUNK_W, TRUNK_DEPTH = math.radians(58), 0.88, 0.85
# v2 (after the first side-by-side with the photo): only the METAPODIALS lengthen (the Digit bone's offset from the Palm joint = the
# cannon/metatarsal); stretching the shins too gave long thin gangly legs unlike the photo.
LOWER_LEG = ("Wolf_L_FrontLeg_Digit01", "Wolf_R__FrontLeg_Digit01", "Wolf_L_Leg_Digit01", "Wolf_R_Leg_Digit01")

def _rotx(a):
    c, s = math.cos(a), math.sin(a); R = np.eye(4); R[1, 1], R[1, 2], R[2, 1], R[2, 2] = c, s, -s, c; return R

class Morph:
    def __init__(self, B, clip=None):
        self.B = B; ab = B.rest_abs; ix = B.index
        nose = float(B.pos[:, 2].min()); tail0 = float(ab[ix["Wolf_Tail_1"]][3, 2])
        self.S = HEAD_BODY / (tail0 - nose)
        # the wolf's hind foot: hock (Leg_Palm joint) to the toe tip (the most forward vertex of the hind digits)
        w = B.bw; hb = [ix[n] for n in ("Wolf_L_Leg_Digit01",)]
        toe = B.pos[(np.isin(B.bi, hb) & (w > 0.3)).any(1)]
        hock = ab[ix["Wolf_L_Leg_Palm"]][3, :3]
        foot = float(np.linalg.norm((toe[toe[:, 2].argmin()] - hock)[1:])) if len(toe) else 0.2
        # the measured foot = metatarsal (Palm joint -> Digit joint) x k + toes (Digit joint -> toe tip); k makes it HIND_FOOT after scaling
        dig = ab[ix["Wolf_L_Leg_Digit01"]][3, :3]; meta = float(np.linalg.norm((dig - hock)[1:]))
        toe_len = float(np.linalg.norm((toe[toe[:, 2].argmin()] - dig)[1:])) if len(toe) else 0.05
        self.leg = (HIND_FOOT / self.S - toe_len) / meta
        self.report = dict(scale=round(self.S, 4), wolf_head_body_m=round(tail0 - nose, 3), wolf_hind_foot_m=round(foot, 3), lower_leg_factor=round(self.leg, 3))
        self.lowleg = set(ix[n] for n in LOWER_LEG if n in ix)
        self.ears = set(i for i, n in enumerate(B.names) if "Ear" in n)
        self.muzzle = set(i for i, n in enumerate(B.names) if n in ("Wolf_Jaw", "Wolf_HeadBone007"))
        self.tail = [ix[n] for n in ("Wolf_Tail_1", "Wolf_Tail_2", "Wolf_Tail_3")]
        tb = ab[self.tail[0]][3, :3]; tv = B.pos[(np.isin(B.bi, [self.tail[2]]) & (B.bw > 0.3)).any(1)]
        tip = tv[tv[:, 2].argmax()] if len(tv) else tb + np.array([0, 0, 0.5])
        rest_ang = math.atan2(-(tip[1] - tb[1]), tip[2] - tb[2])                     # below the horizontal, + down
        if clip is not None:                                                          # the clip's own tail carriage, averaged over the cycle
            tip_i = int(np.where((np.isin(B.bi, [self.tail[2]]) & (B.bw > 0.3)).any(1))[0][np.argmax(tv[:, 2])]) if len(tv) else None
            angs = []
            for t in np.linspace(0, clip.duration, 12, endpoint=False):
                P, _, abt = B.skin(clip.sample(B, t)); b0 = abt[self.tail[0]][3, :3]; tp = P[tip_i]
                angs.append(math.atan2(-(tp[1] - b0[1]), tp[2] - b0[2]))
            rest_ang = float(np.mean(angs))
        self.tail_turn = TAIL_ANGLE - rest_ang; self.tail_clip_deg = math.degrees(rest_ang)
        self.trunk = set(i for i, n in enumerate(B.names) if any(k in n for k in ("Spine", "Ribcage", "Pelvis")))
        self.spine_y = float(np.mean([ab[i][3, 1] for i in self.trunk]))
        self.lift = 0.0; P0, _, _ = self.skin(B.rest_local); self.lift = -float(P0[:, 1].min())   # longer legs: lift the body so the feet stand on y = 0
        self.report["lift_m"] = round(self.lift, 3); self.report["tail_clip_deg"] = round(math.degrees(rest_ang), 1)

    def absolute(self, local):
        L = []
        for i, m in enumerate(local):
            m = m.copy()
            if i in self.lowleg: m[3, :3] = m[3, :3] * self.leg                     # the joint below moves out: a longer bone above it
            L.append(m)
        ab = self.B.absolute(L)
        o = ab[self.tail[0]][3, :3]; T1 = np.eye(4); T1[3, :3] = -o; T2 = np.eye(4); T2[3, :3] = o; M = T1 @ _rotx(self.tail_turn) @ T2   # + turns the tail tip down
        tails = set(self.tail)
        for b in self.B.bones:                                                        # the tail and everything under it turn down
            if b.index in tails: ab[b.index] = ab[b.index] @ M
        out = []
        for i, a in enumerate(ab):
            if i in self.ears: Sc = np.diag([EARS, EARS, EARS, 1.0]); a = Sc @ a
            elif i in self.muzzle: Sc = np.diag([MUZZLE_W, 1.0, 1.0, 1.0]); a = Sc @ a
            elif i in self.trunk:                                                 # slimmer, shallower trunk: WORLD axes, about the spine line
                o = np.array([0.0, self.spine_y, 0.0]); Ta = np.eye(4); Ta[3, :3] = -o; Tb = np.eye(4); Tb[3, :3] = o
                a = a @ (Ta @ np.diag([TRUNK_W, TRUNK_DEPTH, 1.0, 1.0]) @ Tb)
            out.append(a)
        return out

    def skin(self, local):
        B = self.B; ab = self.absolute(local)
        Sm = np.stack([B.inv_rest[i] @ ab[i] for i in range(len(ab))])
        p4 = np.concatenate([B.pos, np.ones((len(B.pos), 1), np.float32)], 1); P = np.zeros((len(B.pos), 3)); N = np.zeros((len(B.pos), 3))
        for k in range(4):
            wk = B.bw[:, k:k + 1]; Mk = Sm[B.bi[:, k]]
            P += wk * np.einsum('vi,vij->vj', p4, Mk)[:, :3]; N += wk * np.einsum('vi,vij->vj', B.nrm, Mk[:, :3, :3])
        N /= np.maximum(np.linalg.norm(N, axis=1, keepdims=True), 1e-6)
        P *= self.S; P[:, 1] += self.lift
        return P.astype(np.float32), N.astype(np.float32), ab

    def rest(self):
        P, N, _ = self.skin(self.B.rest_local); return P, N

# ---------------------------------------------------------------- the coat
PHOTO = {"body": (116, 92, 76), "leg": (151, 117, 89), "throat": (154, 132, 126), "ear": (124, 101, 93), "tail": (133, 104, 88)}
def coat(B, size=1024):
    img = A.load_texture(B.parts[0][2], size).astype(np.float32)
    if img.max() > 1.5: img /= 255.0
    H, W = img.shape[:2]; idx = np.concatenate([i for _, i, _ in B.parts]).reshape(-1, 3)
    region = np.full((H, W), -1, np.int8); names = ["body", "leg", "throat", "ear", "tail", "tailtip"]
    dom = B.bi[np.arange(len(B.pos)), B.bw.argmax(1)]
    def cls(t):
        b = [B.names[dom[v]] for v in t]; n0 = max(set(b), key=b.count)
        if "Tail_3" in n0: return 5
        if "Tail" in n0: return 4
        if "Ear" in n0: return 3
        if any(k in n0 for k in ("_2", "Palm", "Digit")) and "Leg" in n0: return 1
        ny = B.nrm[t, 1].mean()
        if ny < -0.45 or (("Neck" in n0 or "Jaw" in n0 or "Head" in n0) and ny < 0.0): return 2
        return 0
    for t in idx:
        uv = B.uv[t] * [W, H]; c = cls(t)
        x0, y0 = np.floor(uv.min(0)).astype(int); x1, y1 = np.ceil(uv.max(0)).astype(int)
        x0, y0 = max(x0, 0), max(y0, 0); x1, y1 = min(x1, W - 1), min(y1, H - 1)
        if x1 < x0 or y1 < y0: continue
        xs, ys = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
        a, b, cc = uv; d = (b[1] - cc[1]) * (a[0] - cc[0]) + (cc[0] - b[0]) * (a[1] - cc[1])
        if abs(d) < 1e-9: continue
        l1 = ((b[1] - cc[1]) * (xs - cc[0]) + (cc[0] - b[0]) * (ys - cc[1])) / d; l2 = ((cc[1] - a[1]) * (xs - cc[0]) + (a[0] - cc[0]) * (ys - cc[1])) / d
        inside = (l1 >= -0.01) & (l2 >= -0.01) & (1 - l1 - l2 >= -0.01)
        region[y0:y1 + 1, x0:x1 + 1][inside] = c
    out = img.copy(); lum = img[..., :3].mean(2)
    # v2: each region's mean brightness follows the photo's brightness RATIOS (throat = 1) with the wolf's detail kept at 70 % contrast:
    # the first build kept the wolf's deep grey saddle, darker than the photo's grizzled brown back.
    ref = np.mean(PHOTO["throat"]); wolf_ref = float(lum[region == 2].mean()) if (region == 2).any() else float(lum.mean())
    for r, nm in enumerate(names):
        m = region == r
        if not m.any() or nm == "tailtip": continue
        target = wolf_ref * np.mean(PHOTO[nm]) / ref; mu = float(lum[m].mean()); lum[m] = target + (lum[m] - mu) * 0.7
    for r, nm in enumerate(names):
        m = region == r
        if nm == "tailtip": tint = np.array(PHOTO["tail"]) / np.mean(PHOTO["tail"]); dark = 0.35
        else: tint = (np.array(PHOTO[nm]) / np.mean(PHOTO[nm])) ** 1.6; dark = 1.0   # v3: the overcast photo mutes colour: ratios x1.6 in log
        out[m, :3] = np.clip(lum[m, None] * tint[None, :] * dark, 0, 1)
    m = region < 0; tint = np.array(PHOTO["body"]) / np.mean(PHOTO["body"]); out[m, :3] = np.clip(lum[m, None] * tint, 0, 1)
    counts = {nm: int((region == r).sum()) for r, nm in enumerate(names)}
    return out, counts

if __name__ == "__main__":
    B = A.Body(sys.argv[1]); m = Morph(B); print(m.report)
    out, counts = coat(B); print("texels by region", counts)
    from PIL import Image
    Image.fromarray((np.clip(out, 0, 1) * 255 + 0.5).astype(np.uint8), "RGBA").save(sys.argv[2])
