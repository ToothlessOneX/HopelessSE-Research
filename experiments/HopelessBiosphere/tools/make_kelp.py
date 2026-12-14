# make_kelp.py - HopelessBiosphere giant kelp models: textures (cm/ng/alphamask, formats copied from vanilla PineBranches: 2048x1024
# BC7 sRGB / BC7 UNORM / BC4, 12/12/5 mips -- here 1024x512 with the same formats) and geometry as mesh.bin for MwmTool build.
# Shape (Macrocystis pyrifera): a holdfast, several stipes, blades along each stipe with a gas bladder (pneumatocyst) at each base.
# SWAY: the game's model vertex shader moves a vertex by WindScale*10*|wind|*sin(t*WindFrequency + x)*normal (VertexTemplateBase.hlsli),
# |wind| = 0.3 x the weather's FoliageWindModifier (MyRenderSettings default, MySectorWeatherComponent) -- measured. So the model is cut
# into height bands, each its own material with its own user:WindScale: the base does not move, the tip moves most. Stipes are two
# crossed flat strips with one normal each, so a stipe segment moves sideways as a whole instead of swelling.
# One copy of each face (no flipped duplicate): the game draws ALPHA_MASKED without culling and its pixel shader does not flip back-face normals.
# usage: python3 make_kelp.py <out dir> <texture folder name in the game paths>
import sys, os, math, struct, subprocess, tempfile, random, json
import numpy as np
from PIL import Image, ImageDraw, ImageFilter
OUT = sys.argv[1]; TEXDIR = sys.argv[2]; os.makedirs(OUT, exist_ok=True)
BC = "/home/claude/suit/ref/bc7enc_rdo/build/bc7enc"
W, H = 2048, 1024; BLADE_U = 0.75                     # atlas: 4 blade variants in a 2x2 grid in u 0..0.75; stipe (cord) in u 0.8..1
# Look (Macrocystis pyrifera blades): long lanceolate blades, olive-brown at the base to golden amber at the thin translucent tip,
# a rugose (wrinkled) surface with lengthwise ridges, small spines along the margins, a glossy pear-shaped pneumatocyst on a short
# stalk at the base; pale bryozoan crusts are common on older blades. Stipes: olive-brown cords.
def _noise(shape, scale, rng, octaves=4):
    h, w = shape; out = np.zeros(shape, np.float32); amp = 1.0; tot = 0
    for o in range(octaves):
        sy, sx = max(2, int(h / scale * 2 ** o)), max(2, int(w / scale * 2 ** o))
        g = rng.standard_normal((sy + 1, sx + 1)).astype(np.float32)
        out += amp * np.asarray(Image.fromarray(g).resize((w, h), Image.BICUBIC)); tot += amp; amp *= 0.5
    return out / tot
def _blade(cw, ch, seed):
    """One blade in a cw x ch cell: blade along x (base at x=0). Returns colour (h,w,3), alpha, height."""
    rng = np.random.default_rng(seed); r = random.Random(seed)
    ys, xs = np.mgrid[0:ch, 0:cw].astype(np.float32); t = xs / (cw - 1); cy = ch / 2 + r.uniform(-0.03, 0.03) * ch
    widthf = r.uniform(0.40, 0.47); tipsharp = r.uniform(0.65, 0.85)
    half = ch * widthf * np.clip(np.sin(np.pi * np.clip(t * 1.08, 0, 1)), 0, 1) ** tipsharp * (1 - 0.18 * t)
    half *= np.clip(t / 0.10, 0, 1) ** 0.5                                     # narrow neck into the bladder
    edge = 1 + 0.025 * np.sin(t * r.uniform(60, 90)) + 0.015 * _noise((ch, cw), 40, rng)  # gently wavy margin
    d = np.abs(ys - cy) / np.maximum(half * edge, 1e-3)                          # 0 midline .. 1 margin
    teeth = np.clip(np.sin(t * r.uniform(520, 640)), 0, 1) ** 6 * 0.012 * np.clip(t / 0.2, 0, 1)   # small marginal spines (fine, low)
    alpha = np.clip((1 + teeth - d) * 40, 0, 1)
    # colour: base olive-brown -> golden amber -> paler thin tip; darker midline, lighter margins; mottling
    base = np.array([0.30, 0.21, 0.07]); mid = np.array([0.62, 0.45, 0.14]); tip = np.array([0.74, 0.58, 0.22])
    tt = t[..., None]; col = np.where(tt < 0.45, base + (mid - base) * (tt / 0.45), mid + (tip - mid) * ((tt - 0.45) / 0.55))
    col = col * (0.85 + 0.25 * np.clip(d, 0, 1)[..., None]) * (1 - 0.12 * np.exp(-((ys - cy) / (ch * 0.025)) ** 2))[..., None]
    mott = _noise((ch, cw), 24, rng); col = col * (1 + 0.10 * mott[..., None])
    hue = _noise((ch, cw), 80, rng)[..., None]; col = col + 0.035 * hue * np.array([-0.3, 0.4, 0.2])     # slight olive/green drift
    # rugose surface: oblique wrinkles + lengthwise ridges + fine bumps (height field for the normal map)
    ang = r.uniform(0.5, 0.8)
    wr = np.sin((xs * np.cos(ang) + (ys - cy) * np.sin(ang) * np.sign(ys - cy)) / (cw * 0.016) + 1.2 * _noise((ch, cw), 50, rng))
    ridge = np.sin((ys - cy) / (ch * 0.045)) * 0.4
    height = 0.5 + 0.28 * wr + 0.10 * ridge + 0.07 * _noise((ch, cw), 6, rng)
    height *= np.clip(1 - d, 0, 1) ** 0.3
    col = col * (0.88 + 0.22 * (height[..., None] - 0.5))                        # cavity shading from the wrinkles
    # a few pale bryozoan crusts on some blades
    if r.random() < 0.6:
        for _ in range(r.randint(1, 3)):
            bx, by, br = r.uniform(0.35, 0.85) * cw, cy + r.uniform(-0.25, 0.25) * ch, r.uniform(0.02, 0.05) * cw
            m = np.exp(-(((xs - bx) / br) ** 2 + ((ys - by) / (br * 0.7)) ** 2) ** 2) * (_noise((ch, cw), 10, rng) > -0.2)
            col = col * (1 - 0.7 * m[..., None]) + np.array([0.78, 0.74, 0.62]) * 0.7 * m[..., None]; height += 0.15 * m
    # pneumatocyst: a glossy pear on a short stalk at the base
    bx0 = cw * 0.055; brx, bry = cw * 0.05, ch * 0.16
    pd = ((xs - bx0) / brx) ** 2 + ((ys - cy) / (bry * (0.75 + 0.35 * np.clip((xs - bx0) / brx, -1, 1)))) ** 2
    pear = pd < 1; alpha = np.maximum(alpha, pear * 1.0)
    sh = np.sqrt(np.clip(1 - pd, 0, 1)); pc = np.array([0.50, 0.38, 0.13]) * (0.6 + 0.6 * sh[..., None])
    col = np.where(pear[..., None], pc, col); height = np.where(pear, 0.4 + 0.6 * sh, height)
    stalk = (xs < bx0 - brx * 0.6) & (np.abs(ys - cy) < ch * 0.035); alpha = np.maximum(alpha, stalk * 1.0)
    col = np.where(stalk[..., None], np.array([0.30, 0.22, 0.08]), col)
    gloss = np.where(pear, 0.6, 0.28)                                           # wet blade; the bladder shinier
    return np.clip(col, 0, 1), alpha, np.clip(height, 0, 1), gloss
def textures():
    cw, ch = int(W * BLADE_U / 2), H // 2
    col = np.zeros((H, W, 3), np.float32); al = np.zeros((H, W), np.float32); hh = np.zeros((H, W), np.float32); gl = np.full((H, W), 0.4, np.float32)
    for v in range(4):
        c, a, h, g = _blade(cw, ch, 100 + v); x0, y0 = (v % 2) * cw, (v // 2) * ch
        col[y0:y0 + ch, x0:x0 + cw] = c; al[y0:y0 + ch, x0:x0 + cw] = a; hh[y0:y0 + ch, x0:x0 + cw] = h; gl[y0:y0 + ch, x0:x0 + cw] = g
    rng = np.random.default_rng(9); x0 = int(W * 0.8); sw = W - x0                 # the stipe: an olive-brown cord with fibres
    fib = np.sin(np.arange(sw) / sw * np.pi * 22 + 0.6 * _noise((H, sw), 60, rng)) * 0.5 + 0.5
    col[:, x0:] = np.array([0.46, 0.35, 0.14]) * (0.75 + 0.35 * fib[..., None]) * (1 + 0.1 * _noise((H, sw), 20, rng)[..., None])
    al[:, x0:] = 1; hh[:, x0:] = 0.3 + 0.4 * fib; gl[:, x0:] = 0.3
    # colour bleeds past the mask so mips do not darken the edges
    m = al > 0.5; acc = col.copy(); mm = m.copy()
    for _ in range(16):
        s_ = np.zeros_like(acc); n_ = np.zeros(mm.shape, np.float32)
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0)):
            r_ = np.roll(mm, (dy, dx), (0, 1)); s_ += np.roll(acc, (dy, dx), (0, 1)) * r_[..., None]; n_ += r_
        new = (~mm) & (n_ > 0); acc[new] = s_[new] / n_[new][:, None]; mm |= new
    col = acc
    gx = np.gradient(hh, axis=1) * 6; gy = np.gradient(hh, axis=0) * 6
    n = np.dstack([-gx, gy, np.ones_like(hh)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    cm = np.dstack([col, np.zeros_like(al)])
    ng = np.dstack([n[..., 0] * 0.5 + 0.5, n[..., 1] * 0.5 + 0.5, n[..., 2] * 0.5 + 0.5, gl])
    am = np.dstack([al, al, al, np.ones_like(al)])
    return cm, ng, am
def mips(img, count):
    out = [img]
    while len(out) < count and out[-1].shape[0] > 1 and out[-1].shape[1] > 1:
        x = out[-1]; hh, ww = x.shape[0] // 2, x.shape[1] // 2; out.append(x[:hh * 2, :ww * 2].reshape(hh, 2, ww, 2, -1).mean((1, 3)))
    return out
def enc(rgba8, flags):
    if rgba8.shape[0] < 4 or rgba8.shape[1] < 4: rgba8 = np.pad(rgba8, ((0, max(0, 4 - rgba8.shape[0])), (0, max(0, 4 - rgba8.shape[1])), (0, 0)), mode="edge")
    with tempfile.TemporaryDirectory() as td:
        p = os.path.join(td, "l.png"); Image.fromarray(rgba8, "RGBA").save(p)
        subprocess.run([BC] + flags + ["-q", "-g", p, os.path.join(td, "l.dds")], check=True, capture_output=True, cwd=td)
        raw = open(os.path.join(td, "l.dds"), "rb").read()
    return raw[148:] if raw[84:88] == b"DX10" else raw[128:]
def write_dds(path, img, kind):
    if kind == "bc4": lv = mips(img, 5); flags = ["-4"]; fourcc = b"BC4U"; bpb = 8
    else: lv = mips(img, 11); flags = ["-u4"]; fourcc = b"DX10"; bpb = 16
    data = b"".join(enc((np.clip(l, 0, 1) * 255 + 0.5).astype(np.uint8), flags) for l in lv)
    h, w = img.shape[:2]
    hdr = struct.pack("<4sIIIIIII44s", b"DDS ", 124, 0xA1007, h, w, (w // 4) * (h // 4) * bpb, 0, len(lv), b"\0" * 44)
    hdr += struct.pack("<IIIIIIII", 32, 0x4, struct.unpack("<I", fourcc)[0], 0, 0, 0, 0, 0) + struct.pack("<IIIII", 0x401008, 0, 0, 0, 0)
    if fourcc == b"DX10": hdr += struct.pack("<IIIII", 99 if kind == "cm" else 98, 3, 0, 1, 0)
    open(path, "wb").write(hdr + data)
# ---------------------------------------------------------------- geometry
BANDS = [(0.0, 0.0), (0.02, 0.7), (0.05, 0.7), (0.10, 0.7)]       # (WindScale, WindFrequency rad/s ~ a 9 s swell) per height band
class Mesh:
    def __init__(s): s.P, s.N, s.T, s.UV = [], [], [], []; s.tri = {b: [] for b in range(len(BANDS))}
    def quad(s, a, b, c, d, n, t, uva, uvb, uvc, uvd, band, two=False):   # one copy: ALPHA_MASKED is drawn double-sided (ALPHA_MASKED_SINGLE_SIDED exists beside it); a flipped duplicate would sway the opposite way
        i = len(s.P)
        for p, uv in ((a, uva), (b, uvb), (c, uvc), (d, uvd)): s.P.append(p); s.N.append(n); s.T.append(list(t) + [1.0]); s.UV.append(uv)
        s.tri[band] += [i, i + 2, i + 1, i, i + 3, i + 2]                      # wound against the normal (the game's convention)
        if two:
            j = len(s.P); nn = [-x for x in n]
            for p, uv in ((a, uva), (b, uvb), (c, uvc), (d, uvd)): s.P.append(p); s.N.append(nn); s.T.append(list(t) + [-1.0]); s.UV.append(uv)
            s.tri[band] += [j, j + 1, j + 2, j, j + 2, j + 3]
def band_of(y, H):
    return 0 if y < 0.8 else 1 if y < H * 0.35 else 2 if y < H * 0.7 else 3
def v(*a): return np.array(a, float)
def norm(x): return x / np.linalg.norm(x)
def kelp(H, stipes, seed):
    r = random.Random(seed); m = Mesh()
    for s in range(stipes):
        az = 2 * math.pi * s / stipes + r.uniform(-0.3, 0.3); lean = r.uniform(0.04, 0.12); top = H * r.uniform(0.8, 1.0)
        base = v(math.cos(az) * 0.12, 0, math.sin(az) * 0.12); dirh = v(math.cos(az), 0, math.sin(az))
        pts = [base + dirh * lean * y * (y / top) + v(0, y, 0) for y in np.linspace(0, top, max(4, int(top / 0.5)) + 1)]
        for k in range(len(pts) - 1):                                          # two crossed strips per segment
            p0, p1 = pts[k], pts[k + 1]; b = band_of((p0[1] + p1[1]) / 2, H)
            for side in (v(1, 0, 0), v(0, 0, 1)):
                w = side * 0.025; n = norm(np.cross(p1 - p0, side)); t = norm(side)
                m.quad(p0 - w, p0 + w, p1 + w, p1 - w, list(n), list(t), (0.8, 1), (1, 1), (1, 0), (0.8, 0), b)
        y = 0.5; k = 0
        while y < top - 0.2:                                                   # blades: golden-angle spread, rising 30-50 deg from vertical
            idx = min(len(pts) - 2, int(y / top * (len(pts) - 1))); f = y / top * (len(pts) - 1) - idx
            at = pts[idx] * (1 - f) + pts[idx + 1] * f
            ang = az + k * 2.39996; d = v(math.cos(ang), 0, math.sin(ang)); up = math.radians(r.uniform(30, 50))
            L = r.uniform(0.9, 1.25) * min(1, 0.55 + y / 2); wid = L * 0.32          # blades up to 1.25 m (giant kelp blades are long and broad)
            axis = norm(d * math.sin(up) + v(0, math.cos(up), 0)); side = norm(np.cross(axis, v(0, 1, 0)) if abs(axis[1]) < 0.99 else v(1, 0, 0))
            n = list(norm(np.cross(side, axis))); seg = 4
            var = r.randrange(4); cwu = BLADE_U / 2; cu, cv = (var % 2) * cwu, (var // 2) * 0.5      # one of the 4 blade variants
            for q in range(seg):                                               # a gently drooping strip
                t0, t1 = q / seg, (q + 1) / seg
                c0 = at + axis * L * t0 - v(0, 0.12 * L * t0 * t0, 0); c1 = at + axis * L * t1 - v(0, 0.12 * L * t1 * t1, 0)
                b = band_of((c0[1] + c1[1]) / 2, H)
                m.quad(c0 - side * wid / 2, c0 + side * wid / 2, c1 + side * wid / 2, c1 - side * wid / 2, n, list(axis),
                       (cu + t0 * cwu, cv), (cu + t0 * cwu, cv + 0.5), (cu + t1 * cwu, cv + 0.5), (cu + t1 * cwu, cv), b)
            y += r.uniform(0.22, 0.32); k += 1
    for q in range(8):                                                         # holdfast: a low ring of root strips, never moves
        a0 = 2 * math.pi * q / 8; a1 = a0 + 2 * math.pi / 8
        p0 = v(math.cos(a0) * 0.35, 0, math.sin(a0) * 0.35); p1 = v(math.cos(a1) * 0.35, 0, math.sin(a1) * 0.35)
        n = list(norm(v(math.cos((a0 + a1) / 2), 0.6, math.sin((a0 + a1) / 2))))
        m.quad(p0, p1, v(0, 0.25, 0) + (p1 - p0) * 0, v(0, 0.25, 0), n, list(norm(p1 - p0)), (0.8, 1), (1, 1), (1, 0), (0.8, 0), 0)
    return m
def write_meshbin(m, path, prefix):
    n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    use = [b for b in range(len(BANDS)) if m.tri[b]]
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    out.append(struct.pack("<i", len(use)))
    tx = {"ColorMetalTexture": TEXDIR + "\\Kelp_cm.dds", "NormalGlossTexture": TEXDIR + "\\Kelp_ng.dds", "AlphamaskTexture": TEXDIR + "\\Kelp_alphamask.dds"}
    for b in use:
        props = dict(tx)
        if BANDS[b][0] > 0: props["user:WindScale"] = repr(BANDS[b][0]); props["user:WindFrequency"] = repr(BANDS[b][1])
        out += [s("%s_B%d" % (prefix, b)), s("ALPHA_MASKED"), struct.pack("<i", len(props))] + [s(k) + s(vv) for k, vv in props.items()]
        out += [s(""), s(""), struct.pack("<i", len(m.tri[b])), np.array(m.tri[b], "<i4").tobytes()]
    open(path, "wb").write(b"".join(out))
    return {"verts": n, "tris": sum(len(m.tri[b]) for b in use) // 3, "bands": {b: len(m.tri[b]) // 3 for b in use}}
if __name__ == "__main__":
    cm, ng, am = textures()
    for nm, img, k in (("cm", cm, "cm"), ("ng", ng, "ng"), ("alphamask", am, "bc4")):
        Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "Kelp_%s_preview.png" % nm))
        write_dds(os.path.join(OUT, "Kelp_%s.dds" % nm), img, k)
    info = {}
    for name, H, st, seed in (("HS_KelpShort", 3.0, 4, 11), ("HS_KelpMid", 6.0, 6, 12), ("HS_KelpTall", 12.0, 8, 13)):
        info[name] = write_meshbin(kelp(H, st, seed), os.path.join(OUT, name + ".bin"), name)
        print(name, info[name])
    json.dump(info, open(os.path.join(OUT, "kelp_info.json"), "w"), indent=1)
