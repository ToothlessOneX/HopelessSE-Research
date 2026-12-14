# rock_cover.py - paint the living cover of subtidal rock onto a photo-scanned rock, with the cover fractions of a published biotope and
# colours measured from underwater photos. Writes a map set <Id>_{Color,NormalGL,Roughness,AmbientOcclusion}.png that
# tools/scan_material.py turns into game textures. (saved tool, 2026-11-01)
# Why: owner 2026-11-01 "I wont be happy untill our seabed looks freal"; real rock at kelp depths is almost never bare.
# Cover fractions: JNCC Marine Habitat Classification biotopes (mhc.jncc.gov.uk), SACFOR typical abundance -> percent cover with the SACFOR
#   scale (crusts: A 40-79, C 20-39, F 10-19, O 5-9 %; turf/massive forms one class lower: A 20-39, C 10-19, F 5-9, O 1-5 %), midpoints:
#   kelp  = IR.MIR.KR.Lhyp.GzFt (grazed kelp forest: Corallinaceae A, red turf Phycodrys F + Plocamium F + Delesseria O + Cutleria C,
#           fauna sparse in crevices) with IR.HIR.KFaR.LhypR.Loch (Corallinaceae C, dense foliose reds: 8 species F)
#   circ  = CR.MCR.EcCr.FaAlCr (faunal and algal crusts, 10-50 m: Corallinaceae C, Spirobranchus triqueter C, Parasmittina O; sponges rare)
# Colours: k-means (7 clusters, 160 px) of flash-lit photos on Wikimedia Commons, measured in the browser 2026-11-01:
#   coralline crust 222,126,105 / 239,178,159 (Three Kings Islands, P. Southwood, CC BY-SA 3.0); red algae 165,38,23 / 194,83,62 / 107,17,8
#   (same photo); olive turf 78,89,38 / 105,123,80 / 118,109,34 (Sickle Reef, Windtoy South Reef, False Bay); worm tubes / pale fauna
#   222,222,192 and bryozoan crust 171,141,88 / 182,173,142 (Tafelberg Reef); sponges 236,131,33 / 241,178,30 / 164,88,28 (Buffels Bay,
#   Rambler Rock). GAME CHOICE: a flash-lit photo pixel is used as the albedo (no colour chart in the photos).
# Placement (ecology, from the biotope texts): crusts on open upper faces (grazed), turf and fauna in crevices and hollows; patches at
#   5-20 cm (GAME CHOICE from the photos). Fractions are met exactly (quantiles) and printed.
# usage: python3 -I rock_cover.py <rock scan dir> <out dir> <Id> kelp|circ
import sys, os, math
import numpy as np
from PIL import Image
from scipy.ndimage import gaussian_filter
SCAN, OUT, ID, MIX = sys.argv[1:5]
sid = os.path.basename(os.path.normpath(SCAN)); N = 2048; TILE = 4.0; PX_MM = TILE * 1000 / N
rng = np.random.default_rng(7 if MIX == "kelp" else 11)
def L(m, mode): return np.asarray(Image.open(os.path.join(SCAN, "%s_2K-JPG_%s.jpg" % (sid, m))).convert(mode)).astype(np.float32) / 255
col = L("Color", "RGB"); nrm = L("NormalGL", "RGB") * 2 - 1; rough = L("Roughness", "L"); ao = L("AmbientOcclusion", "L"); H = L("Displacement", "L")
f2 = np.fft.fftfreq(N)[:, None] ** 2 + np.fft.fftfreq(N)[None, :] ** 2
def noise(scale_px):
    a = np.real(np.fft.ifft2(np.fft.fft2(rng.standard_normal((N, N))) * np.exp(-f2 * (math.pi * scale_px) ** 2 / 2))); return (a - a.mean()) / (a.std() + 1e-9)
cav = gaussian_filter(H, 25, mode="wrap") - H; cav = (cav - cav.mean()) / cav.std()       # + in crevices and hollows
up = -cav                                                                                 # + on raised faces
S = lambda *c: np.array(c, np.float32) / 255
# layer: name, target fraction, where (crevice|face|any), patch scale (px), colours, extra height (mm), roughness, texture
LAYERS = {
  "kelp": [("red turf", 0.25, "crevice", 40, [S(165,38,23), S(194,83,62), S(107,17,8)], 4.0, 0.85, "fibre"),
           ("olive turf", 0.08, "crevice", 30, [S(78,89,38), S(105,123,80), S(118,109,34)], 3.0, 0.85, "fibre"),
           ("worm tubes and fauna", 0.04, "crevice", 12, [S(222,222,192), S(182,173,142)], 2.0, 0.6, "speck"),
           ("coralline crust", 0.48, "face", 60, [S(222,126,105), S(239,178,159)], 0.8, 0.55, "crust")],
  "circ": [("worm tubes (Spirobranchus)", 0.30, "any", 18, [S(222,222,192), S(182,173,142)], 2.0, 0.6, "speck"),
           ("bryozoan crust", 0.07, "crevice", 25, [S(171,141,88), S(182,173,142)], 1.0, 0.7, "crust"),
           ("sponges (rare)", 0.02, "crevice", 15, [S(236,131,33), S(241,178,30), S(164,88,28)], 12.0, 0.7, "blob"),
           ("coralline crust", 0.30, "face", 60, [S(222,126,105), S(239,178,159)], 0.8, 0.55, "crust")],
}[MIX]
luma = col @ np.array([0.2126, 0.7152, 0.0722], np.float32); shade = np.clip((luma / luma.mean()) ** 0.8, 0.3, 1.8)   # v2: keep the scan's light and shade under the cover
free = np.ones((N, N), bool); out = col.copy(); dh = np.zeros((N, N), np.float32); rgh = rough.copy(); got = {}
for name, frac, where, sc, cols, hmm, r, tex in LAYERS:
    # v2: the rock's shape leads (sheets of crust over the faces, turf filling the cracks), large patches (sc x 3) with small edge noise
    topo = gaussian_filter(cav if where == "crevice" else up if where == "face" else np.zeros_like(cav), 3, mode="wrap")
    score = (1.6 if where != "any" else 0) * topo + 0.7 * noise(sc * 3) + 0.35 * noise(sc / 2)
    score = np.where(free, score, -1e9)
    thr = np.quantile(score[free], 1 - frac / free.mean()) if frac < free.mean() else -1e8
    m = (score >= thr) & free
    soft = np.clip((score - thr) / 0.6, 0, 1) * m                                          # soft inner edge (v2: wider)
    t = np.clip(0.5 + 0.5 * noise(sc / 3), 0, 1)
    c = cols[0][None, None, :] * (1 - t[..., None]) + cols[1][None, None, :] * t[..., None]
    if len(cols) > 2: c = np.where((noise(sc / 2) > 1.0)[..., None], cols[2][None, None, :], c)
    if tex == "fibre": v = 0.75 + 0.25 * np.clip(noise(1.2), -2, 2) / 2; h = hmm * (0.6 + 0.4 * np.clip(noise(1.5), -2, 2) / 2)
    elif tex == "speck": v = 0.85 + 0.15 * np.clip(noise(2), -2, 2) / 2; h = hmm * np.clip(noise(3) - 0.3, 0, 2)
    elif tex == "blob": v = 0.9 + 0.1 * np.clip(noise(4), -2, 2) / 2; h = hmm * np.sqrt(soft)
    else:   # crust: smooth, paler growth margins (photo: pale pink margins)
        edge = np.clip(1 - soft * 4, 0, 1); c = c * (1 - edge[..., None] * 0.5) + cols[-1][None, None, :] * (edge[..., None] * 0.5); v = 0.95 + 0.05 * np.clip(noise(6), -2, 2) / 2; h = hmm * np.ones((N, N))
    w = np.where(m, 0.35 + 0.65 * soft, 0)[..., None]
    out = out * (1 - w) + (c * v[..., None] * shade[..., None]) * w; dh += np.where(m, h, 0); rgh = np.where(m, r, rgh)
    free &= ~m; got[name] = m.mean()
got["bare rock (the scan)"] = free.mean()
# normals: the scan's normal with the cover's own relief added (PX_MM per pixel)
gx = (np.roll(dh, -1, 1) - np.roll(dh, 1, 1)) / (2 * PX_MM); gy = (np.roll(dh, -1, 0) - np.roll(dh, 1, 0)) / (2 * PX_MM)
n2 = nrm / np.maximum(nrm[..., 2:3], 0.2); n2[..., 0] -= gx; n2[..., 1] += gy; n2 /= np.linalg.norm(n2, axis=2, keepdims=True)
ao2 = ao * np.clip(1 - 0.004 * np.clip(gaussian_filter(dh, 6, mode="wrap") - dh, 0, None), 0.6, 1)
os.makedirs(OUT, exist_ok=True)
for nm, a in (("Color", out), ("NormalGL", n2 * 0.5 + 0.5), ("Roughness", rgh), ("AmbientOcclusion", ao2)):
    Image.fromarray((np.clip(a, 0, 1) * 255 + 0.5).astype(np.uint8)).save(os.path.join(OUT, "%s_%s.png" % (ID, nm)))
print(ID, MIX, "cover measured on the map:", ", ".join("%s %.1f %%" % (k, v * 100) for k, v in got.items()))
