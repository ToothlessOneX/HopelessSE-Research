# render_marsh.py (from render_lake.py) - preview of the BUILT salt-marsh cordgrass .mwm files on the BUILT marsh mud texture, in air (geometry read back by Keen's importer: Tests/KelpModelCheck dumps), with the
# built DDS textures (decoded), alpha-tested at 0.5, and the game's own sway: offset = WindScale*10*|wind|*sin(t*WindFrequency + x)*normal
# (VertexTemplateBase.hlsli), |wind| = 0.3 (MyRenderSettings default x FoliageWindModifier 1). Simple sun + underwater fog. (saved tool)
# usage: python3 render_kelp.py <kelp dir> <out prefix> [seconds]
import sys, os, struct, math, numpy as np, moderngl, subprocess
from PIL import Image
D, OUT = sys.argv[1], sys.argv[2]; SECS = float(sys.argv[3]) if len(sys.argv) > 3 else 6
def geom(path):
    b = open(path, "rb").read(); o = 0
    n = struct.unpack_from("<i", b, o)[0]; o += 4
    P = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12
    N = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12
    UV = np.frombuffer(b, "<f4", n * 2, o).reshape(n, 2); o += n * 8
    TG = np.frombuffer(b, "<f4", n * 4, o).reshape(n, 4); o += n * 16
    np_ = struct.unpack_from("<i", b, o)[0]; o += 4; parts = []
    for _ in range(np_):
        ws, wf = struct.unpack_from("<ff", b, o); o += 8; ni = struct.unpack_from("<i", b, o)[0]; o += 4
        idx = np.frombuffer(b, "<i4", ni, o); o += ni * 4; parts.append((ws, wf, idx))
    return P, N, UV, TG, parts
ctx = moderngl.create_standalone_context(backend="egl")
Wd, Ht = 1280, 720
fbo = ctx.framebuffer(ctx.renderbuffer((Wd, Ht), 4), ctx.depth_renderbuffer((Wd, Ht)))
def tex(name, comps):
    im = Image.open(os.path.join(D, name)).convert("RGBA" if comps == 4 else "L")
    t = ctx.texture(im.size, comps, im.tobytes()); t.build_mipmaps(); t.filter = (moderngl.LINEAR_MIPMAP_LINEAR, moderngl.LINEAR); return t
cm, ng, am = tex("Cordgrass_cm.dds", 4), tex("Cordgrass_ng.dds", 4), tex("Cordgrass_alphamask.dds", 1)
mud = tex("Marsh_ForAxisXZ_cm.dds", 4); mud.repeat_x = mud.repeat_y = True
prog = ctx.program(vertex_shader="""
#version 330
uniform mat4 M, VP; uniform float ws, wf, wind, t;
in vec3 p; in vec3 n; in vec2 uv; in vec4 tg; out vec3 wp; out vec3 wn; out vec4 wt; out vec2 vuv;
void main(){ vec3 q = p; if (ws > 0.0) q += ws * 10.0 * wind * sin(t * wf + p.x) * n;   // the game's formula (position_instance.x)
 vec4 w = M * vec4(q, 1.0); wp = w.xyz; wn = mat3(M) * n; wt = vec4(mat3(M) * tg.xyz, tg.w); vuv = uv; gl_Position = VP * w; }""",
 fragment_shader="""
#version 330
uniform sampler2D cm, am, ngt; uniform vec3 cam;
in vec3 wp; in vec3 wn; in vec4 wt; in vec2 vuv; out vec4 o;
void main(){ if (texture(am, vuv).r < 0.5) discard;
 vec4 g = texture(ngt, vuv); vec3 tn = g.xyz * 2.0 - 1.0; tn.y = -tn.y;                 // DirectX normal map (green flipped)
 vec3 N0 = normalize(wn); vec3 T = normalize(wt.xyz - N0 * dot(wt.xyz, N0)); vec3 B = cross(N0, T) * wt.w;
 vec3 nn = normalize(T * tn.x + B * tn.y + N0 * tn.z); vec3 V = normalize(cam - wp);   // no back-face flip: the game's pixel shader does not flip (measured for the kelp)
 vec3 c = pow(texture(cm, vuv).rgb, vec3(2.2)); vec3 L = normalize(vec3(0.3, 1.0, 0.2));
 float d = max(dot(nn, L), 0.0); float spec = pow(max(dot(nn, normalize(L + V)), 0.0), 8.0 + 120.0 * g.a) * g.a * 0.6;
 vec3 lit = (c * (0.30 + 0.95 * d) + spec) * vec3(1.0, 0.98, 0.95);   // daylight
 float dist = length(wp - cam); float f = exp(-dist / 400.0);                        // light air haze (preview only)
 vec3 fog = vec3(0.55, 0.65, 0.78); o = vec4(pow(mix(fog, lit, f), vec3(1.0/2.2)), 1.0); }""")
floor = ctx.program(vertex_shader="""
#version 330
uniform mat4 VP; in vec3 p; out vec3 wp; void main(){ wp = p; gl_Position = VP * vec4(p, 1.0); }""", fragment_shader="""
#version 330
uniform vec3 cam; uniform sampler2D mud; in vec3 wp; out vec4 o;
float h(vec2 p){ return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float n2(vec2 p){ vec2 i = floor(p), f = fract(p); f = f * f * (3.0 - 2.0 * f);
 return mix(mix(h(i), h(i + vec2(1, 0)), f.x), mix(h(i + vec2(0, 1)), h(i + vec2(1, 1)), f.x), f.y); }
void main(){ // the BUILT marsh mud texture (tools/make_marshmud.py), 2048 px = 2.05 m, lit like the plants
 vec3 c = pow(texture(mud, wp.xz / 2.048).rgb, vec3(2.2)) * (0.30 + 0.95 * 0.82);
 float f = exp(-length(wp - cam) / 400.0); o = vec4(pow(mix(vec3(0.55,0.65,0.78), c, f), vec3(1.0/2.2)), 1.0); }""")
fl = ctx.buffer(np.array([[-80, 0, -80], [80, 0, -80], [80, 0, 80], [-80, 0, -80], [80, 0, 80], [-80, 0, 80]], "f4").tobytes())
fvao = ctx.vertex_array(floor, [(fl, "3f", "p")])
models = {}
for k in ("HS_CordgrassShort", "HS_CordgrassTall"):
    P, N, UV, TG, parts = geom(os.path.join(D, k + ".geom"))
    vb = ctx.buffer(np.hstack([P, N, UV, TG]).astype("f4").tobytes())
    models[k] = [(ws, wf, ctx.vertex_array(prog, [(vb, "3f 3f 2f 4f", "p", "n", "uv", "tg")], ctx.buffer(idx.astype("i4").tobytes()))) for ws, wf, idx in parts]
SCENE = os.environ.get("SCENE", "mix"); rng = np.random.default_rng(5)
if SCENE == "mix":   # tall form at the water's edge (front), short form behind it on higher ground (Chesapeake Bay Program)
    inst = [("HS_CordgrassTall", rng.uniform(-6, 6), rng.uniform(-3, -1), rng.uniform(0, 6.28)) for _ in range(10)]
    inst += [("HS_CordgrassShort", rng.uniform(-14, 14), rng.uniform(-30, -3), rng.uniform(0, 6.28)) for _ in range(90)]
else:
    inst = [(SCENE, 0.0, 0.0, 0.0)] + [(SCENE, rng.uniform(-5, 5), rng.uniform(-9, -1.5), rng.uniform(0, 6.28)) for _ in range(10)]

# Voxel foliage (the HS_SaltMarsh material's grass cards, BAKED by tools/bake_cards.py): drawn here as vertical cards with random
# yaw at a fixed spacing -- an approximation of the game's own foliage pass (its exact density and orientation are not modelled).
def card_atlas(names):
    ims = [Image.open(os.path.join(os.environ.get("CARDS", "/home/claude/seabed/cards"), n + "_cm.png")).convert("RGBA") for n in names]
    at = Image.new("RGBA", (512 * len(ims), 512)); [at.paste(im, (512 * i, 0)) for i, im in enumerate(ims)]
    t = ctx.texture(at.size, 4, at.tobytes()); t.build_mipmaps(); t.filter = (moderngl.LINEAR_MIPMAP_LINEAR, moderngl.LINEAR); return t
cprog = ctx.program(vertex_shader="""
#version 330
uniform mat4 VP; in vec3 p; in vec2 uv; out vec2 vuv; out vec3 wp; void main(){ vuv = uv; wp = p; gl_Position = VP * vec4(p, 1.0); }""", fragment_shader="""
#version 330
uniform sampler2D ct; uniform vec3 cam; in vec2 vuv; in vec3 wp; out vec4 o;
void main(){ vec4 c = texture(ct, vuv); if (c.a < 0.5) discard; vec3 l = pow(c.rgb, vec3(2.2)) * (0.30 + 0.95 * 0.75);
 float f = exp(-length(wp - cam) / 400.0); o = vec4(pow(mix(vec3(0.55,0.65,0.78), l, f), vec3(1.0/2.2)), 1.0); }""")
def card_field(xr, zr, spacing, w, hgt, nvar, seed):
    r = np.random.default_rng(seed); q = []
    for x in np.arange(xr[0], xr[1], spacing):
        for z in np.arange(zr[0], zr[1], spacing):
            cx, cz = x + r.uniform(0, spacing), z + r.uniform(0, spacing); a = r.uniform(0, math.pi); k = r.integers(0, nvar); s = r.uniform(0.8, 1.2)
            dx, dz = math.cos(a) * w * s / 2, math.sin(a) * w * s / 2; u0, u1 = k / nvar, (k + 1) / nvar; H = hgt * s
            q += [(cx - dx, 0, cz - dz, u0, 1), (cx + dx, 0, cz + dz, u1, 1), (cx + dx, H, cz + dz, u1, 0), (cx - dx, 0, cz - dz, u0, 1), (cx + dx, H, cz + dz, u1, 0), (cx - dx, H, cz - dz, u0, 0)]   # image row 0 = card top
    b = ctx.buffer(np.array(q, "f4").tobytes()); return ctx.vertex_array(cprog, [(b, "3f 2f", "p", "uv")])
FOL = []
if os.environ.get("FOLIAGE", "1") == "1":
    FOL.append((card_atlas(["Cordgrass_%02d" % i for i in range(1, 5)]), card_field((-25, 25), (-45, 0.8), 0.33, 0.5, 0.5, 4, 1)))     # high marsh (behind)
    FOL.append((card_atlas(["CordgrassTall_%02d" % i for i in range(1, 5)]), card_field((-25, 25), (0.8, 3.5), 0.6, 0.9, 1.3, 4, 2)))   # low marsh at the water line (front)
def persp(f, a, n, fa):
    t = 1 / math.tan(math.radians(f) / 2); return np.array([[t / a, 0, 0, 0], [0, t, 0, 0], [0, 0, (fa + n) / (n - fa), 2 * fa * n / (n - fa)], [0, 0, -1, 0]], "f4")
def look(e, c, u):
    f = c - e; f /= np.linalg.norm(f); s = np.cross(f, u); s /= np.linalg.norm(s); uu = np.cross(s, f)
    m = np.eye(4, dtype="f4"); m[0, :3], m[1, :3], m[2, :3] = s, uu, -f; m[:3, 3] = -m[:3, :3] @ e; return m
def frame(t, cam, tgt):
    fbo.use(); ctx.clear(0.62, 0.74, 0.88); ctx.enable(moderngl.DEPTH_TEST); ctx.disable(moderngl.CULL_FACE)
    VP = persp(55, Wd / Ht, 0.1, 300) @ look(cam, tgt, np.array([0, 1, 0.0]))
    floor["VP"].write(VP.T.tobytes()); floor["cam"].value = tuple(cam); mud.use(3); floor["mud"].value = 3; fvao.render()
    for ct, cv in FOL: cprog["VP"].write(VP.T.tobytes()); cprog["cam"].value = tuple(cam); ct.use(4); cprog["ct"].value = 4; cv.render()
    prog["VP"].write(VP.T.tobytes()); prog["cam"].value = tuple(cam); prog["wind"].value = float(os.environ.get("WIND", "0.3")); prog["t"].value = t
    cm.use(0); am.use(1); ng.use(2); prog["cm"].value = 0; prog["am"].value = 1; prog["ngt"].value = 2
    for k, x, z, rot in inst:
        c, s = math.cos(rot), math.sin(rot); M = np.array([[c, 0, s, x], [0, 1, 0, 0], [-s, 0, c, z], [0, 0, 0, 1]], "f4")
        prog["M"].write(M.T.tobytes())
        for ws, wf, vao in models[k]: prog["ws"].value = ws; prog["wf"].value = wf; vao.render()
    return Image.frombytes("RGB", (Wd, Ht), fbo.read(components=3)).transpose(Image.FLIP_TOP_BOTTOM)
cam, tgt = np.array([0.0, 1.7, 6.5]), np.array([0.0, 0.5, -3.0])   # eye height, standing at the water's edge
frame(1.0, cam, tgt).save(OUT + "_still.png")
frame(1.0, np.array([0.8, 0.5, 1.6]), np.array([0.0, 0.5, 0.0])).save(OUT + "_close.png")
fr = os.path.join(os.path.dirname(OUT) or ".", "mkframes"); os.makedirs(fr, exist_ok=True)
for i in range(int(SECS * 30)): frame(i / 30.0, cam, tgt).save(os.path.join(fr, "f%04d.png" % i))
subprocess.run(["ffmpeg", "-loglevel", "error", "-y", "-framerate", "30", "-i", os.path.join(fr, "f%04d.png"), "-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p", OUT + ".mp4"], check=True)
print("rendered", OUT)
