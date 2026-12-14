# make_reef.py - HopelessBiosphere small sea-floor objects: purple urchins on coralline-crusted rock, boulders, and cockle-shell beds.
# References looked at FIRST (owner's rule, 2026-10-31), in the browser, Wikimedia Commons:
#  - "Strongylocentrotus purpuratus 1.jpg", "...P1160330.jpg": dense straight spines, strong purple, flattened test
#  - "Leather Star And Purple Sea Urchins (40176629520).jpg": urchins in crevices of reef rock under kelp; the rock carries pink-mauve
#    coralline crust with small red algae tufts
#  - "Kina barrens Shaun Lee 52065449.jpg": urchins in groups on pale crusted rock
#  - Ifremer 00737-84910-41299: a shell-gravel bed - many valves and fragments, half sunk, dull in the green water
# Published values:
#  - S. purpuratus: test "not over 10 cm (usually 5 cm or smaller)", spines "rarely over 2.5 cm", adults strong purple, juveniles
#    partly pale green; lower intertidal to 160 m (Walla Walla University invertebrate key)
#  - Cerastoderma edule: to about 5 cm, 22-28 radiating ribs crossed by concentric ridges, off-white/yellowish/brownish outside,
#    dull white inside with a brownish or light purple stain; thick, strongly convex (MarLIN species 1384)
# usage: python3 make_reef.py <out dir> <texture folder in game paths, e.g. Textures\Kelp>
import sys, os, math, struct, random, json
import numpy as np
from PIL import Image
OUT = sys.argv[1]; TEXDIR = sys.argv[2]; os.makedirs(OUT, exist_ok=True)
sys.argv = [sys.argv[0], os.path.join(OUT, "_unused"), TEXDIR]
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K
S = 1024
# atlas (u,v in 0..1): rock crust [0,0.5]x[0,1] (tiles in u only within its half), urchin test [0.5,0.75]x[0,0.25],
# spine [0.75,1]x[0,0.5] (v = base->tip), shell outside [0.5,0.75]x[0.25,0.75], shell inside [0.75,1]x[0.5,1]
R_ROCK = (0.0, 0.0, 0.5, 1.0); R_TEST = (0.5, 0.0, 0.75, 0.25); R_SPINE = (0.75, 0.0, 1.0, 0.5); R_SOUT = (0.5, 0.25, 0.75, 0.75); R_SIN = (0.75, 0.5, 1.0, 1.0)
def sub(r, u, v): return (r[0] + (r[2] - r[0]) * u, r[1] + (r[3] - r[1]) * v)
def textures():
    rng = np.random.default_rng(31); col = np.zeros((S, S, 3), np.float32); hh = np.zeros((S, S), np.float32); gl = np.full((S, S), 0.3, np.float32)
    def box(r): return slice(int(r[1] * S), int(r[3] * S)), slice(int(r[0] * S), int(r[2] * S))
    # rock: grey-brown stone under mottled pink-mauve coralline crust, green-brown film, pale spots (photos)
    rock_c = np.zeros((S, S, 3), np.float32); rock_h = np.zeros((S, S), np.float32)
    h, w = S, S
    n1 = K._noise((h, w), 120, rng, 5); n2 = K._noise((h, w), 30, rng, 4); n3 = K._noise((h, w), 8, rng, 3)
    stone = np.array([0.22, 0.21, 0.19]) * (0.7 + 0.4 * n2)[..., None]
    crust = np.clip((n1 + 0.05) * 3.0, 0, 1)[..., None]
    pink = np.array([0.50, 0.30, 0.36]) * (0.75 + 0.35 * n3)[..., None]
    c = stone * (1 - crust) + pink * crust
    film = np.clip((n2 - 0.4) * 2, 0, 1)[..., None] * 0.35; c = c * (1 - film) + np.array([0.24, 0.26, 0.14]) * film
    spots = np.clip((n3 - 1.0) * 3, 0, 1)[..., None] * 0.5; c = c * (1 - spots) + np.array([0.75, 0.70, 0.66]) * spots
    n4 = K._noise((h, w), 2.5, rng, 2); c = c * (0.85 + 0.25 * n4)[..., None]          # fine grain of the crust
    rock_c[:] = c; rock_h[:] = 0.4 * n1 + 0.25 * n2 + 0.2 * n3 + 0.15 * n4
    # urchin test: dark purple with small paler tubercle dots
    ys, xs = box(R_TEST); h, w = ys.stop - ys.start, xs.stop - xs.start; n = K._noise((h, w), 6, rng, 2)
    col[ys, xs] = np.array([0.16, 0.05, 0.18]) * (0.85 + 0.25 * (n > 0.8))[..., None]; hh[ys, xs] = (n > 0.8) * 0.6; gl[ys, xs] = 0.15
    # spine: v from base (0) to tip (1): deep purple base, brighter violet, paler tip; a little green at the very base (juvenile tint)
    ys, xs = box(R_SPINE); h, w = ys.stop - ys.start, xs.stop - xs.start; t = np.linspace(0, 1, h)[:, None] * np.ones((1, w))
    base = np.array([0.22, 0.20, 0.10]); mid = np.array([0.36, 0.12, 0.42]); tip = np.array([0.62, 0.45, 0.70])
    c = np.where((t < 0.08)[..., None], base + (mid - base) * (t / 0.08)[..., None], mid + (tip - mid) * np.clip((t - 0.08) / 0.92, 0, 1)[..., None] ** 1.5)
    col[ys, xs] = c * (0.9 + 0.2 * K._noise((h, w), 4, rng, 2))[..., None]; hh[ys, xs] = 0.3; gl[ys, xs] = 0.55
    # shell outside: u = around the margin (24 ribs, published 22-28), v = umbo (0) -> margin (1); concentric growth ridges
    ys, xs = box(R_SOUT); h, w = ys.stop - ys.start, xs.stop - xs.start
    uu = np.linspace(0, 1, w)[None, :] * np.ones((h, 1)); vv = np.linspace(0, 1, h)[:, None] * np.ones((1, w))
    rib = 0.5 + 0.5 * np.cos(uu * math.pi * 2 * 24); ring = 0.5 + 0.5 * np.cos(vv * math.pi * 2 * 14 + 2 * K._noise((h, w), 40, rng, 2))
    tone = np.array([0.80, 0.72, 0.55]) * (0.75 + 0.25 * K._noise((h, w), 60, rng, 3))[..., None]
    band = np.clip(ring - 0.85, 0, 1)[..., None] * 3; tone = tone * (1 - 0.35 * band) + np.array([0.45, 0.34, 0.22]) * 0.35 * band
    col[ys, xs] = tone * (0.85 + 0.2 * rib)[..., None]; hh[ys, xs] = 0.7 * rib + 0.3 * ring; gl[ys, xs] = 0.2
    # shell inside: dull white, a light purple stain toward one side (published)
    ys, xs = box(R_SIN); h, w = ys.stop - ys.start, xs.stop - xs.start
    uu = np.linspace(0, 1, w)[None, :] * np.ones((h, 1)); vv = np.linspace(0, 1, h)[:, None] * np.ones((1, w))
    stain = np.exp(-(((uu - 0.75) / 0.12) ** 2 + ((vv - 0.6) / 0.2) ** 2))[..., None] * 0.6
    col[ys, xs] = np.array([0.86, 0.84, 0.80]) * (1 - stain) + np.array([0.60, 0.48, 0.62]) * stain; hh[ys, xs] = 0.2; gl[ys, xs] = 0.5
    def pack(col, hh, gl):
        gx = np.gradient(hh, axis=1) * 4; gy = np.gradient(hh, axis=0) * 4
        nn = np.dstack([-gx, gy, np.ones_like(hh)]); nn /= np.linalg.norm(nn, axis=2, keepdims=True)
        return np.dstack([col, np.zeros((S, S), np.float32)]), np.dstack([nn * 0.5 + 0.5, gl])
    return pack(col, hh, gl), pack(rock_c, rock_h, np.full((S, S), 0.10, np.float32))
# ---------------------------------------------------------------- geometry (opaque MESH, one part, no sway)
class M:
    def __init__(s): s.P, s.N, s.T, s.UV, s.I, s.R = [], [], [], [], [], []      # I: atlas part, R: rock part
    def v(s, p, n, t, uv): s.P.append(list(p)); s.N.append(list(n)); s.T.append(list(t) + [1.0]); s.UV.append(list(uv)); return len(s.P) - 1
    def tri(s, a, b, c, part=0): (s.R if part else s.I).extend([a, c, b])         # wound against the normal (the game's convention, as the kelp)
def norm(x): l = np.linalg.norm(x); return x / l if l > 1e-12 else x
def rock(m, c, size, flat, rng, sink=0.15):
    """A displaced, flattened icosphere-like lump (lat-long grid), crust texture."""
    nu, nv = 40, 20; idx = {}
    off = rng.uniform(0, 100, (6, 3)); fr = [2.3, 4.7, 9.1, 17.0, 31.0, 55.0]
    def disp(d):                                                                 # ridged noise: angular faces and cracks (reef rock in the photos)
        v = 0.0; amp = 0.55
        for o in range(6):
            q = d * fr[o] + off[o]
            n = math.sin(q[0]) * math.sin(q[1] * 1.13 + q[2] * 0.7) * math.cos(q[2] * 0.91 - q[0] * 0.3)
            v += amp * (0.5 - abs(n)) ; amp *= 0.5
        return 1 + v
    pts = {}
    for j in range(nv + 1):
        th = math.pi * j / nv
        for i in range(nu + 1):
            ph = 2 * math.pi * i / nu; d = np.array([math.sin(th) * math.cos(ph), math.cos(th), math.sin(th) * math.sin(ph)])
            p = d * disp(d) * size; p[1] *= flat; p = p + c - np.array([0, size * flat * sink, 0]); pts[(i, j)] = p
    for j in range(nv + 1):
        for i in range(nu + 1):
            p = pts[(i, j)]; a = pts[((i + 1) % (nu + 1), j)] - pts[((i - 1) % (nu + 1), j)]; b = pts[(i, min(nv, j + 1))] - pts[(i, max(0, j - 1))]
            n = norm(np.cross(b, a)) if np.linalg.norm(np.cross(b, a)) > 1e-9 else norm(p - c)
            if np.dot(n, p - c) < 0: n = -n
            idx[(i, j)] = m.v(p, n, norm(a) if np.linalg.norm(a) > 1e-9 else np.array([1, 0, 0]), (i / nu, j / nv))   # its own texture (Reef_rock)
    for j in range(nv):
        for i in range(nu):
            a, b, cc, d = idx[(i, j)], idx[(i + 1, j)], idx[(i + 1, j + 1)], idx[(i, j + 1)]
            m.tri(a, cc, b, 1); m.tri(a, d, cc, 1)
    return pts
def urchin(m, c, up, rng):
    """S. purpuratus: test 3-8 cm across (published usually <= 5, to 10), flattened; ~170 spines 1.2-2.5 cm (published <= 2.5)."""
    d = rng.uniform(0.035, 0.075); r = d / 2; hgt = 0.6
    side = norm(np.cross(up, [0.3, 0.1, 0.9])); fwd = np.cross(side, up)
    def world(p): return c + side * p[0] + up * p[1] + fwd * p[2]
    nu, nv = 10, 5; ids = {}
    for j in range(nv + 1):
        th = math.pi * 0.5 * j / nv                                             # upper half dome only (the flat oral side sits on the rock)
        for i in range(nu + 1):
            ph = 2 * math.pi * i / nu; dd = np.array([math.sin(th) * math.cos(ph), math.cos(th), math.sin(th) * math.sin(ph)])
            p = dd * r; p[1] *= hgt; nn = norm(np.array([dd[0], dd[1] / hgt, dd[2]]))
            ids[(i, j)] = m.v(world(p), side * nn[0] + up * nn[1] + fwd * nn[2], side, sub(R_TEST, i / nu, j / nv))
    for j in range(nv):
        for i in range(nu):
            a, b, cc, e = ids[(i, j)], ids[(i + 1, j)], ids[(i + 1, j + 1)], ids[(i, j + 1)]
            m.tri(a, cc, b); m.tri(a, e, cc)
    n_sp = 170; ga = math.pi * (3 - math.sqrt(5))
    for k in range(n_sp):                                                       # spines: golden-spiral over the dome, 3-sided cones
        y = 1 - (k + 0.5) / n_sp * 0.95; rr = math.sqrt(max(0, 1 - y * y)); ph = k * ga
        dd = np.array([rr * math.cos(ph), y, rr * math.sin(ph)])
        base = dd * r * 0.92; base[1] *= hgt; nn = norm(np.array([dd[0], dd[1] / hgt, dd[2]]))
        nn = norm(nn + np.array([0, 0.15, 0]) + rng.normal(0, 0.08, 3))
        L = rng.uniform(0.012, 0.025); br = 0.0011
        b0 = world(base); tip = b0 + (side * nn[0] + up * nn[1] + fwd * nn[2]) * L
        ax = norm(tip - b0); s1 = norm(np.cross(ax, [0.31, 0.83, 0.47])); s2 = np.cross(ax, s1)
        ring = [b0 + (s1 * math.cos(a) + s2 * math.sin(a)) * br for a in (0, 2.094, 4.189)]
        for q in range(3):
            p0, p1 = ring[q], ring[(q + 1) % 3]; fn = norm(np.cross(p1 - p0, tip - p0))
            if np.dot(fn, (p0 + p1) / 2 - b0) < 0: fn = -fn
            a_ = m.v(p0, fn, ax, sub(R_SPINE, 0.2, 0.0)); b_ = m.v(p1, fn, ax, sub(R_SPINE, 0.8, 0.0)); t_ = m.v(tip, fn, ax, sub(R_SPINE, 0.5, 1.0))
            m.tri(a_, t_, b_)
def shell(m, c, rng, flip):
    """Cockle valve: wide oval, strongly convex (published to ~5 cm); flip=True lies concave-up (white inside shows)."""
    Lx = rng.uniform(0.025, 0.05); Lz = Lx * rng.uniform(0.85, 0.95); hgt = Lx * rng.uniform(0.35, 0.45)
    yaw = rng.uniform(0, 2 * math.pi); tilt = rng.normal(0, 0.25); cy, sy = math.cos(yaw), math.sin(yaw)
    frag = rng.random() < 0.3; amax = 2 * math.pi * (rng.uniform(0.4, 0.7) if frag else 1.0)
    nr, ns = 3, 8; ids = {}
    for j in range(nr + 1):
        t = j / nr
        for i in range(ns + 1):
            a = amax * i / ns; x, z = math.cos(a) * Lx / 2 * t, math.sin(a) * Lz / 2 * t + Lz * 0.08 * (1 - t)
            y = hgt * (1 - t * t) - hgt * 0.35                                  # domed valve, lower third in the sand
            if flip: y = hgt * 0.9 * t * t + 0.002                              # bowl lying open side up: the white inside shows
            p = np.array([x * cy - z * sy, y + x * tilt * 0.3, x * sy + z * cy]) + c
            g = np.array([2 * x / (Lx / 2) ** 2 * hgt * 0.5, 1.0, 2 * z / (Lz / 2) ** 2 * hgt * 0.5]); g = norm(np.array([g[0] * cy - g[2] * sy, g[1], g[0] * sy + g[2] * cy]))
            if flip: g = norm(np.array([-g[0], g[1], -g[2]]))
            ids[(i, j)] = m.v(p, g, np.array([cy, 0, sy]), sub(R_SIN if flip else R_SOUT, i / ns, t))
    for j in range(nr):
        for i in range(ns):
            a, b, cc, e = ids[(i, j)], ids[(i + 1, j)], ids[(i + 1, j + 1)], ids[(i, j + 1)]
            if flip: m.tri(a, b, cc); m.tri(a, cc, e)
            else: m.tri(a, cc, b); m.tri(a, e, cc)
def urchin_rock(seed):
    rng = np.random.default_rng(seed); m = M(); up = np.array([0, 1.0, 0])
    size = rng.uniform(0.25, 0.4); pts = rock(m, np.zeros(3), size, 0.55, rng)
    tops = sorted(pts.values(), key=lambda p: -p[1])
    n = int(rng.integers(9, 16)); used = []
    for p in tops[::2]:                                                         # urchins on the upper rock, not touching each other
        if len(used) >= n: break
        if any(np.linalg.norm(p - q) < 0.075 for q in used): continue
        used.append(p); urchin(m, p - up * 0.005, norm(p * np.array([0.6, 1.6, 0.6]) + up * 0.4), rng)
    for _ in range(int(rng.integers(2, 4))):                                    # a few on the ground beside it
        a = rng.uniform(0, 2 * math.pi); rr = size * rng.uniform(1.1, 1.6); urchin(m, np.array([math.cos(a) * rr, 0.0, math.sin(a) * rr]), up, rng)
    return m
def boulders(seed):
    rng = np.random.default_rng(seed); m = M()
    for k in range(int(rng.integers(3, 6))):
        a = rng.uniform(0, 2 * math.pi); rr = rng.uniform(0, 1.2); s = rng.uniform(0.25, 0.9)
        rock(m, np.array([math.cos(a) * rr, 0, math.sin(a) * rr]), s, rng.uniform(0.45, 0.8), rng, sink=0.3)
    return m
def shell_bed(seed, n, radius):
    rng = np.random.default_rng(seed); m = M()
    for _ in range(n):
        a = rng.uniform(0, 2 * math.pi); rr = radius * math.sqrt(rng.random()) ** 0.8
        shell(m, np.array([math.cos(a) * rr, 0, math.sin(a) * rr]), rng, rng.random() < 0.4)
    return m
def write_meshbin(m, path, prefix):
    n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    parts = [(prefix + "_M", "Reef", m.I), (prefix + "_Rock", "Reef_rock", m.R)]; parts = [p for p in parts if p[2]]
    out.append(struct.pack("<i", len(parts)))
    for nm, tx, ind in parts:
        props = {"ColorMetalTexture": TEXDIR + "\\" + tx + "_cm.dds", "NormalGlossTexture": TEXDIR + "\\" + tx + "_ng.dds"}
        out += [s(nm), s("MESH"), struct.pack("<i", len(props))] + [s(k) + s(v) for k, v in props.items()]
        out += [s(""), s(""), struct.pack("<i", len(ind)), np.array(ind, "<i4").tobytes()]
    open(path, "wb").write(b"".join(out)); return {"verts": n, "tris": (len(m.I) + len(m.R)) // 3, "parts": len(parts)}
if __name__ == "__main__":
    (cm, ng), (rcm, rng_) = textures()
    for base, a, b in (("Reef", cm, ng), ("Reef_rock", rcm, rng_)):
        for nm, img in (("cm", a), ("ng", b)):
            Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "%s_%s_preview.png" % (base, nm)))
            K.write_dds(os.path.join(OUT, "%s_%s.dds" % (base, nm)), img, nm)
    info = {}
    for name, mk in (("HS_UrchinRock", lambda: urchin_rock(41)), ("HS_Boulders", lambda: boulders(42)), ("HS_ShellBed", lambda: shell_bed(43, 110, 0.9)), ("HS_ShellScatter", lambda: shell_bed(44, 40, 0.6))):
        info[name] = write_meshbin(mk(), os.path.join(OUT, name + ".bin"), name); print(name, info[name])
    json.dump(info, open(os.path.join(OUT, "reef_info.json"), "w"), indent=1)
