# make_cards.py - draw HopelessBiosphere foliage cards (seagrass, kelp) and write them as game DDS (saved tool).
# Layout and formats copied from vanilla Grass_01 (measured): 512x512, base of the plant on the bottom edge,
# _cm DXT5 (DX9 header) colour + alpha mask, _ng BC7_UNORM (DX10, 98) tangent normal RGB (B ~252) + gloss in A (~9).
# Morphology: Zostera marina strap leaves with rounded tips; kelp = stipe, wavy blades, small gas bladders.
# usage: python3 make_cards.py <out dir>
import sys, os, math, struct, subprocess, tempfile, random
import numpy as np
from PIL import Image, ImageDraw, ImageFilter
OUT = sys.argv[1]; os.makedirs(OUT, exist_ok=True)
BC = "/home/claude/suit/ref/bc7enc_rdo/build/bc7enc"
S = 512; SS = 2                                   # draw at 2x, then downsample (soft edges for the alpha test)

def ribbon(draw, pts, w0, w1, col):
    """A leaf strip along pts, width w0 at the base to w1 at the tip, with a rounded tip."""
    n = len(pts); L, R = [], []
    for i, (x, y) in enumerate(pts):
        a = pts[min(i + 1, n - 1)]; b = pts[max(i - 1, 0)]
        dx, dy = a[0] - b[0], a[1] - b[1]; d = math.hypot(dx, dy) or 1
        nx, ny = -dy / d, dx / d; w = (w0 + (w1 - w0) * i / (n - 1)) / 2
        L.append((x + nx * w, y + ny * w)); R.append((x - nx * w, y - ny * w))
    draw.polygon(L + R[::-1], fill=col)
    x, y = pts[-1]; r = w1 / 2; draw.ellipse([x - r, y - r, x + r, y + r], fill=col)

def curve(x0, y0, length, lean, sway, steps=40, waves=0.0, amp=0.0, rnd=None):
    pts = []
    for i in range(steps):
        t = i / (steps - 1); y = y0 - length * t
        x = x0 + lean * length * t * t + sway * math.sin(t * math.pi * 0.5) + amp * math.sin(t * math.pi * 2 * waves + (rnd or 0))
        pts.append((x, y))
    return pts

def shade(base, k):
    return tuple(int(max(0, min(255, c * k))) for c in base) + (255,)

def seagrass(seed):
    r = random.Random(seed); W = S * SS
    img = Image.new("RGBA", (W, W), (0, 0, 0, 0)); d = ImageDraw.Draw(img)
    hm = Image.new("L", (W, W), 0); dh = ImageDraw.Draw(hm)       # height field for the normal map
    green = (52, 92, 38)                                            # eelgrass green
    for _ in range(r.randint(14, 20)):
        x0 = r.uniform(0.15, 0.85) * W; L = r.uniform(0.55, 0.95) * W
        pts = curve(x0, W - 2, L, r.uniform(-0.25, 0.25), r.uniform(-40, 40) * SS)
        w = r.uniform(5, 9) * SS                                    # ~5-9 mm on a 0.8 m card (Zostera 2-12 mm)
        col = shade(green, r.uniform(0.7, 1.25))
        ribbon(d, pts, w, w * 0.9, col); ribbon(dh, pts, w, w * 0.9, 200)
        mid = [(x, y) for x, y in pts]; dh.line(mid, fill=255, width=max(1, int(w * 0.25)))
    return img, hm

def kelp(seed):
    r = random.Random(seed); W = S * SS
    img = Image.new("RGBA", (W, W), (0, 0, 0, 0)); d = ImageDraw.Draw(img)
    hm = Image.new("L", (W, W), 0); dh = ImageDraw.Draw(hm)
    brown = (108, 84, 34)                                           # kelp golden brown (fucoxanthin)
    for _ in range(r.randint(2, 3)):
        x0 = r.uniform(0.3, 0.7) * W; L = r.uniform(0.85, 0.98) * W
        stipe = curve(x0, W - 2, L, r.uniform(-0.1, 0.1), r.uniform(-30, 30) * SS)
        ribbon(d, stipe, 7 * SS, 4 * SS, shade(brown, 0.6)); ribbon(dh, stipe, 7 * SS, 4 * SS, 230)
        side = 1
        for i in range(5, len(stipe) - 3, 3):                       # alternate blades up the stipe, pointing up (buoyant)
            x, y = stipe[i]; side = -side; bl = r.uniform(0.22, 0.34) * W
            ang = math.radians(r.uniform(20, 38)) * side
            wmax = r.uniform(30, 46) * SS; ph = r.uniform(0, 6)
            Lp, Rp, mid = [], [], []
            for k in range(30):
                t = k / 29.0
                cx = x + math.sin(ang) * bl * t + side * bl * 0.12 * t * t
                cy = y - math.cos(ang) * bl * t
                w = wmax * (math.sin(math.pi * min(1, t * 1.15)) ** 0.7) * (1 - 0.15 * t)
                w *= 1 + 0.12 * math.sin(t * 40 + ph)                  # wavy (corrugated) edge
                nx, ny = math.cos(ang), math.sin(ang)
                Lp.append((cx + nx * w / 2, cy + ny * w / 2)); Rp.append((cx - nx * w / 2, cy - ny * w / 2)); mid.append((cx, cy))
            col = shade(brown, r.uniform(0.85, 1.3))
            d.polygon(Lp + Rp[::-1], fill=col); dh.polygon(Lp + Rp[::-1], fill=150)
            dh.line(mid, fill=200, width=2 * SS)
            for q in range(4, 26, 4):                                # surface bullations (bumps) across the blade
                a0, b0 = Lp[q], Rp[q]; dh.line([a0, b0], fill=175, width=3 * SS)
            bx, by = mid[1]; rb = 6 * SS                             # gas bladder (pneumatocyst) at the blade base
            d.ellipse([bx - rb, by - rb * 1.3, bx + rb, by + rb * 1.3], fill=shade(brown, 1.15)); dh.ellipse([bx - rb, by - rb * 1.3, bx + rb, by + rb * 1.3], fill=255)
    return img, hm

def finish(img, hm):
    img = img.resize((S, S), Image.LANCZOS); hm = hm.filter(ImageFilter.GaussianBlur(3)).resize((S, S), Image.LANCZOS)
    a = np.asarray(img).astype(np.float32) / 255.0
    h = np.asarray(hm).astype(np.float32) / 255.0
    gx = np.gradient(h, axis=1) * 6; gy = np.gradient(h, axis=0) * 6
    n = np.dstack([-gx, gy, np.ones_like(h)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    ng = np.dstack([n[..., 0] * 0.5 + 0.5, n[..., 1] * 0.5 + 0.5, n[..., 2] * 0.5 + 0.5, np.full_like(h, 0.12)])   # wet leaves: a little glossier than grass
    rgb = a[..., :3]; al = a[..., 3]
    rgb = np.where(al[..., None] > 0.02, rgb / np.maximum(al[..., None], 1e-3), 0)   # un-premultiply edge colour
    rgb = dilate(rgb, al)                                            # colour bleeds past the mask so mips do not go dark
    return np.dstack([np.clip(rgb, 0, 1), al]), ng

def dilate(rgb, al, it=24):
    m = al > 0.02; out = rgb.copy()
    for _ in range(it):
        acc = np.zeros_like(out); cnt = np.zeros(m.shape, np.float32)
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0)):
            mm = np.roll(m, (dy, dx), (0, 1)); acc += np.roll(out, (dy, dx), (0, 1)) * mm[..., None]; cnt += mm
        new = (~m) & (cnt > 0); out[new] = acc[new] / cnt[new][:, None]; m = m | new
    return out

def mips(img):
    out = [img]
    while out[-1].shape[0] > 1:
        a = out[-1]; h = a.shape[0] // 2; out.append(a.reshape(h, 2, h, 2, -1).mean((1, 3)))
    return out[:10]                                                  # vanilla Grass_01 has 10 levels

def enc(rgba8, flag):
    if rgba8.shape[0] < 4: rgba8 = np.pad(rgba8, ((0, 4 - rgba8.shape[0]), (0, 4 - rgba8.shape[1]), (0, 0)), mode="edge")
    with tempfile.TemporaryDirectory() as td:
        p = os.path.join(td, "l.png"); Image.fromarray(rgba8, "RGBA").save(p)
        subprocess.run([BC] + flag + ["-q", "-g", p, os.path.join(td, "l.dds")], check=True, capture_output=True, cwd=td)
        raw = open(os.path.join(td, "l.dds"), "rb").read()
    return raw[148:] if raw[84:88] == b"DX10" else raw[128:]

def write_dds(path, img, bc3):
    lv = mips(img); data = b"".join(enc((np.clip(l, 0, 1) * 255 + 0.5).astype(np.uint8), ["-3"] if bc3 else ["-u4"]) for l in lv)
    lin = (S // 4) * (S // 4) * 16
    hdr = struct.pack("<4sIIIIIII44s", b"DDS ", 124, 0xA1007, S, S, lin, 0, len(lv), b"\0" * 44)
    if bc3: hdr += struct.pack("<IIIIIIII", 32, 0x4, 0x35545844, 0, 0, 0, 0, 0) + struct.pack("<IIIII", 0x401008, 0, 0, 0, 0)   # 'DXT5'
    else:   hdr += struct.pack("<IIIIIIII", 32, 0x4, 0x30315844, 0, 0, 0, 0, 0) + struct.pack("<IIIII", 0x401008, 0, 0, 0, 0) + struct.pack("<IIIII", 98, 3, 0, 1, 0)
    open(path, "wb").write(hdr + data)

for kind, fn in (("Seagrass", seagrass), ("Kelp", kelp)):
    for v in range(4):
        cm, ng = finish(*fn(1000 * (kind == "Kelp") + v))
        base = os.path.join(OUT, "%s_%02d" % (kind, v + 1))
        Image.fromarray((cm * 255).astype(np.uint8), "RGBA").save(base + "_cm.png")
        write_dds(base + "_cm.dds", cm, True); write_dds(base + "_ng.dds", ng, False)
        print("wrote", base, os.path.getsize(base + "_cm.dds"), os.path.getsize(base + "_ng.dds"))
