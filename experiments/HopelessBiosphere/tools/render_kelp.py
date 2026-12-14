# render_kelp.py - preview of the BUILT kelp .mwm files (geometry read back by Keen's importer: Tests/KelpModelCheck dumps), with the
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
cm, ng, am = tex("Kelp_cm.dds", 4), tex("Kelp_ng.dds", 4), tex("Kelp_alphamask.dds", 1)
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
 vec3 nn = normalize(T * tn.x + B * tn.y + N0 * tn.z); vec3 V = normalize(cam - wp); if (dot(nn, V) < 0.0) nn = -nn;
 vec3 c = pow(texture(cm, vuv).rgb, vec3(2.2)); vec3 L = normalize(vec3(0.3, 1.0, 0.2));
 float d = max(dot(nn, L), 0.0); float spec = pow(max(dot(nn, normalize(L + V)), 0.0), 8.0 + 120.0 * g.a) * g.a * 0.6;
 vec3 lit = (c * (0.22 + 0.95 * d) + spec) * vec3(0.75, 0.95, 1.0);
 float dist = length(wp - cam); float f = exp(-dist / 22.0);                         // underwater fog (preview only)
 vec3 fog = vec3(0.05, 0.28, 0.33); o = vec4(pow(mix(fog, lit, f), vec3(1.0/2.2)), 1.0); }""")
floor = ctx.program(vertex_shader="""
#version 330
uniform mat4 VP; in vec3 p; out vec3 wp; void main(){ wp = p; gl_Position = VP * vec4(p, 1.0); }""", fragment_shader="""
#version 330
uniform vec3 cam; in vec3 wp; out vec4 o;
void main(){ float k = 0.5 + 0.5 * sin(wp.x * 0.7) * sin(wp.z * 0.9); vec3 c = mix(vec3(0.33, 0.30, 0.22), vec3(0.42, 0.38, 0.27), k);
 float f = exp(-length(wp - cam) / 22.0); o = vec4(pow(mix(vec3(0.05,0.28,0.33), c * 0.8, f), vec3(1.0/2.2)), 1.0); }""")
fl = ctx.buffer(np.array([[-80, 0, -80], [80, 0, -80], [80, 0, 80], [-80, 0, -80], [80, 0, 80], [-80, 0, 80]], "f4").tobytes())
fvao = ctx.vertex_array(floor, [(fl, "3f", "p")])
models = {}
for k in ("HS_KelpShort", "HS_KelpMid", "HS_KelpTall"):
    P, N, UV, TG, parts = geom(os.path.join(D, k + ".geom"))
    vb = ctx.buffer(np.hstack([P, N, UV, TG]).astype("f4").tobytes())
    models[k] = [(ws, wf, ctx.vertex_array(prog, [(vb, "3f 3f 2f 4f", "p", "n", "uv", "tg")], ctx.buffer(idx.astype("i4").tobytes()))) for ws, wf, idx in parts]
rng = np.random.default_rng(5); inst = [("HS_KelpShort", -3.5, 2.0, 0.3), ("HS_KelpMid", 0.0, 1.0, 1.1), ("HS_KelpTall", 4.0, -1.0, 2.0)]
for _ in range(40):
    x, z = rng.uniform(-30, 30), rng.uniform(-40, -8); inst.append((["HS_KelpShort", "HS_KelpMid", "HS_KelpTall"][rng.integers(0, 3)], x, z, rng.uniform(0, 6.28)))
def persp(f, a, n, fa):
    t = 1 / math.tan(math.radians(f) / 2); return np.array([[t / a, 0, 0, 0], [0, t, 0, 0], [0, 0, (fa + n) / (n - fa), 2 * fa * n / (n - fa)], [0, 0, -1, 0]], "f4")
def look(e, c, u):
    f = c - e; f /= np.linalg.norm(f); s = np.cross(f, u); s /= np.linalg.norm(s); uu = np.cross(s, f)
    m = np.eye(4, dtype="f4"); m[0, :3], m[1, :3], m[2, :3] = s, uu, -f; m[:3, 3] = -m[:3, :3] @ e; return m
def frame(t, cam, tgt):
    fbo.use(); ctx.clear(0.05, 0.28, 0.33); ctx.enable(moderngl.DEPTH_TEST); ctx.disable(moderngl.CULL_FACE)
    VP = persp(55, Wd / Ht, 0.1, 300) @ look(cam, tgt, np.array([0, 1, 0.0]))
    floor["VP"].write(VP.T.tobytes()); floor["cam"].value = tuple(cam); fvao.render()
    prog["VP"].write(VP.T.tobytes()); prog["cam"].value = tuple(cam); prog["wind"].value = 0.3; prog["t"].value = t
    cm.use(0); am.use(1); ng.use(2); prog["cm"].value = 0; prog["am"].value = 1; prog["ngt"].value = 2
    for k, x, z, rot in inst:
        c, s = math.cos(rot), math.sin(rot); M = np.array([[c, 0, s, x], [0, 1, 0, 0], [-s, 0, c, z], [0, 0, 0, 1]], "f4")
        prog["M"].write(M.T.tobytes())
        for ws, wf, vao in models[k]: prog["ws"].value = ws; prog["wf"].value = wf; vao.render()
    return Image.frombytes("RGB", (Wd, Ht), fbo.read(components=3)).transpose(Image.FLIP_TOP_BOTTOM)
cam, tgt = np.array([0.5, 3.0, 11.0]), np.array([0.5, 4.0, 0.0])
frame(1.0, cam, tgt).save(OUT + "_still.png")
frame(1.0, np.array([2.6, 5.0, 1.0]), np.array([4.0, 5.6, -1.0])).save(OUT + "_close.png")   # close to the tall kelp
fr = os.path.join(os.path.dirname(OUT) or ".", "kelpframes"); os.makedirs(fr, exist_ok=True)
for i in range(int(SECS * 30)): frame(i / 30.0, cam, tgt).save(os.path.join(fr, "f%04d.png" % i))
subprocess.run(["ffmpeg", "-loglevel", "error", "-y", "-framerate", "30", "-i", os.path.join(fr, "f%04d.png"), "-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p", OUT + ".mp4"], check=True)
# measured sway at the tallest model's tip (the formula above), for the report
P, N, UV, TG, parts = geom(os.path.join(D, "HS_KelpTall.geom")); top = P[:, 1].max()
print("tall kelp height %.2f m; tip sway amplitude %.2f m (WindScale 0.1 x 10 x 0.3)" % (top, 0.1 * 10 * 0.3))
