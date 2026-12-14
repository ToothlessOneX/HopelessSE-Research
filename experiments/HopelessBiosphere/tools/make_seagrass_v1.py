# make_seagrass.py - HopelessBiosphere 3D eelgrass (Zostera marina) patches: textures + geometry (mesh.bin for MwmTool build).
# Plant values (published):
#  - leaves 20-50 cm long, occasionally to 110 cm; 5-10 mm wide; rounded tips (seaweed.ie, Zostera marina);
#    up to 1.2 m long, 2-12 mm wide (USDA NRCS plant fact sheet, Zostera marina)
#  - 4.0 leaves per shoot on average (Ibarra-Obando et al. 1997, Aquatic Botany)
# Method (foliage-asset-pipeline research, 2026-10-10 and 2026-10-31): grass is CARDS that carry several blades each (not one quad per
# leaf), each card bent so it is not flat, trimmed alpha, very low triangle count; ground-cover normals point UP. Space Engineers moves a
# model vertex along its NORMAL for wind (VertexTemplateBase.hlsli, measured for the kelp), so straight-up normals would make the grass
# bob up and down: our normals are the card normal tilted 45 deg toward up -- lit mostly from above, swaying sideways.
# usage: python3 make_seagrass.py <out dir> <texture folder in game paths, e.g. Textures\Kelp>
import sys, os, math, struct, random, json
import numpy as np
from PIL import Image
OUT = sys.argv[1]; TEXDIR = sys.argv[2]; os.makedirs(OUT, exist_ok=True)
sys.argv = [sys.argv[0], os.path.join(OUT, "_unused"), TEXDIR]
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K                                          # shared: noise, DDS writer (bc7enc), mips
W, H = 1024, 1024; CELLS = 4                                   # 4 card variants side by side; one cell = 0.20 m wide x 1.0 m tall
CARD_W = 0.20
def card_texture(seed):
    rng = np.random.default_rng(seed); r = random.Random(seed); cw = W // CELLS
    col = np.zeros((H, cw, 3), np.float32); al = np.zeros((H, cw), np.float32); hh = np.zeros((H, cw), np.float32)
    ys, xs = np.mgrid[0:H, 0:cw].astype(np.float32)
    shoots = r.randint(4, 5)                                    # 4-5 shoots a card, 4 leaves each (Ibarra-Obando 1997: 4.0)
    for s_ in range(shoots):
        x0 = cw * r.uniform(0.25, 0.75); fan = r.uniform(-0.08, 0.08) * cw
        for l in range(4):
            L = r.uniform(0.35, 0.95)                           # fraction of the 1 m card: 35-95 cm (published 20-50, to 110-120 cm)
            wid = r.uniform(0.006, 0.010) / CARD_W * cw / 2     # half width in px: 6-10 mm leaves (published 5-10 mm)
            lean = fan + r.uniform(-0.10, 0.10) * cw; bend = r.uniform(-0.25, 0.25) * cw   # flexible ribbons: they curve and droop
            wav = r.uniform(0.02, 0.05) * cw; wf = r.uniform(4, 8); wp = r.uniform(0, 6.28)
            t = 1 - ys / (H - 1)                                # 0 at the card bottom .. 1 at the top
            cx = x0 + lean * t + bend * t * t + wav * t * np.sin(t * wf + wp)
            inside = (t <= L)
            tipw = np.where(t > L - 0.02, np.sqrt(np.clip((L - t) / 0.02, 0, 1)), 1.0)   # rounded tip (published)
            d = np.abs(xs - cx) / np.maximum(wid * tipw, 0.3)
            a = np.clip((1 - d) * 3, 0, 1) * inside
            # colour: fresh green at the base, older yellow-brown toward the tip; a pale midrib; epiphyte specks on older parts
            u = np.clip(t / L, 0, 1)[..., None]
            c = np.array([0.10, 0.30, 0.08]) * (1 - u) + np.array([0.30, 0.36, 0.10]) * u
            c = np.where(u > 0.8, c * 0.8 + np.array([0.36, 0.30, 0.12]) * 0.2, c)
            c = c * (0.9 + 0.2 * np.exp(-(d / 0.25) ** 2))[..., None]
            spk = (K._noise((H, cw), 6, rng, 2) > 1.1) & (u[..., 0] > 0.5)
            c = np.where(spk[..., None], c * 0.6 + np.array([0.5, 0.45, 0.35]) * 0.4, c)
            m = a > al; col[m] = c[m]; al = np.maximum(al, a); hh = np.maximum(hh, a * (1 - d) * 0.6)
    return col, al, hh
def textures():
    col = np.zeros((H, W, 3), np.float32); al = np.zeros((H, W), np.float32); hh = np.zeros((H, W), np.float32)
    cw = W // CELLS
    for v in range(CELLS):
        c, a, h = card_texture(300 + v); col[:, v * cw:(v + 1) * cw] = c; al[:, v * cw:(v + 1) * cw] = a; hh[:, v * cw:(v + 1) * cw] = h
    m = al > 0.5; acc = col.copy(); mm = m.copy()                               # colour bleed past the mask (mips)
    for _ in range(12):
        s_ = np.zeros_like(acc); n_ = np.zeros(mm.shape, np.float32)
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0)):
            r_ = np.roll(mm, (dy, dx), (0, 1)); s_ += np.roll(acc, (dy, dx), (0, 1)) * r_[..., None]; n_ += r_
        new = (~mm) & (n_ > 0); acc[new] = s_[new] / n_[new][:, None]; mm |= new
    gx = np.gradient(hh, axis=1) * 4; gy = np.gradient(hh, axis=0) * 4
    n = np.dstack([-gx, gy, np.ones_like(hh)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    cm = np.dstack([acc, np.zeros_like(al)])
    ng = np.dstack([n[..., 0] * 0.5 + 0.5, n[..., 1] * 0.5 + 0.5, n[..., 2] * 0.5 + 0.5, np.full_like(al, 0.30)])   # wet leaf, low gloss
    am = np.dstack([al, al, al, np.ones_like(al)])
    return cm, ng, am, al
# geometry: wind bands by height (m)
# The game's wind scale is per MATERIAL, so a card is cut into 10 height segments of 0.1 m, each in its own band; neighbouring bands
# differ by 0.0083, so a seam opens at most 0.0083 x 10 x 0.3 = 2.5 cm at the peak of the sway (the tip moves 22 cm). Each segment
# overlaps the next by 3 cm (same texture rows, alpha-tested), so the seam never shows a gap.
BANDS = [(0.0083 * k, 1.1 if k else 0.0) for k in range(10)]
def band_of(y): return max(0, min(9, int(y / 0.1)))
OVERLAP = 0.03
def patch(radius, cards, seed):
    r = random.Random(seed); m = K.Mesh(); m.tri = {b: [] for b in range(len(BANDS))}
    up = np.array([0, 1.0, 0])
    for c in range(cards):
        a = r.uniform(0, 2 * math.pi); rr = radius * math.sqrt(r.random()); base = np.array([math.cos(a) * rr, -0.03, math.sin(a) * rr])
        yaw = r.uniform(0, math.pi); side = np.array([math.cos(yaw), 0, math.sin(yaw)]); face = np.cross(side, up)
        hgt = r.uniform(0.7, 1.0); leanv = face * r.uniform(-0.15, 0.15); var = r.randrange(CELLS)
        u0, u1 = var / CELLS, (var + 1) / CELLS; seg = 10
        pts = [base + up * hgt * (k / seg) + leanv * (k / seg) ** 2 for k in range(seg + 1)]   # bent card (not flat)
        for k in range(seg):
            p0, p1 = pts[k], pts[k + 1]; w = side * CARD_W / 2
            ext = OVERLAP / max(1e-6, np.linalg.norm(p1 - p0)) if k < seg - 1 else 0.0          # reach 3 cm into the next segment
            p1 = p1 + (p1 - p0) * ext
            n = K.norm(K.norm(np.cross(p1 - p0, side)) + up)                  # card normal tilted 45 deg toward up
            v0, v1 = 1 - k / seg * hgt, 1 - (k + 1 + ext) / seg * hgt          # texture: card bottom at v=1, the card's height of the 1 m cell
            m.quad(p0 - w, p0 + w, p1 + w, p1 - w, list(n), list(K.norm(side)), (u0, v0), (u1, v0), (u1, v1), (u0, v1), band_of(pts[k][1] + 0.5 * (pts[k + 1][1] - pts[k][1])))
    return m
def write_meshbin(m, path, prefix):
    n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    use = [b for b in range(len(BANDS)) if m.tri[b]]
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    out.append(struct.pack("<i", len(use)))
    tx = {"ColorMetalTexture": TEXDIR + "\\Seagrass3D_cm.dds", "NormalGlossTexture": TEXDIR + "\\Seagrass3D_ng.dds", "AlphamaskTexture": TEXDIR + "\\Seagrass3D_alphamask.dds"}
    for b in use:
        props = dict(tx)
        if BANDS[b][0] > 0: props["user:WindScale"] = repr(BANDS[b][0]); props["user:WindFrequency"] = repr(BANDS[b][1])
        out += [s("%s_B%d" % (prefix, b)), s("ALPHA_MASKED"), struct.pack("<i", len(props))] + [s(k) + s(vv) for k, vv in props.items()]
        out += [s(""), s(""), struct.pack("<i", len(m.tri[b])), np.array(m.tri[b], "<i4").tobytes()]
    open(path, "wb").write(b"".join(out))
    return {"verts": n, "tris": sum(len(m.tri[b]) for b in use) // 3}
if __name__ == "__main__":
    cm, ng, am, al = textures()
    for nm, img, k in (("cm", cm, "cm"), ("ng", ng, "ng"), ("alphamask", am, "bc4")):
        Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "Seagrass3D_%s_preview.png" % nm))
        K.write_dds(os.path.join(OUT, "Seagrass3D_%s.dds" % nm), img, k)
    info = {"alpha_coverage": float((al > 0.5).mean())}
    for name, rad, cards, seed in (("HS_SeagrassPatch", 0.8, 12, 21), ("HS_SeagrassMeadow", 1.5, 30, 22)):
        info[name] = write_meshbin(patch(rad, cards, seed), os.path.join(OUT, name + ".bin"), name); print(name, info[name])
    print("alpha coverage of the atlas", round(info["alpha_coverage"], 3))
    json.dump(info, open(os.path.join(OUT, "seagrass_info.json"), "w"), indent=1)
