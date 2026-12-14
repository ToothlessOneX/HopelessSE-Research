# render_iceshore.py (from render_reef.py) - preview of the ice shore: the BUILT HS_IceShore voxel textures (cm + ng, lit) tiled at their
# game size (3.28 m), with the BUILT HS_Boulders models on it, in daylight air. (saved tool)
# usage: python3 render_iceshore.py <iceshore dir> <out prefix>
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
cm, ng = tex("IceRock_cm.dds", 4), tex("IceRock_ng.dds", 4); rcm, rng_t = cm, ng
am = ctx.texture((1, 1), 1, bytes([255])); am.build_mipmaps()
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
 vec3 nn = normalize(T * tn.x + B * tn.y + N0 * tn.z); vec3 V = normalize(cam - wp);
 vec3 c = pow(texture(cm, vuv).rgb, vec3(2.2)); vec3 L = normalize(vec3(0.3, 1.0, 0.2));
 float d = max(dot(nn, L), 0.0); float spec = pow(max(dot(nn, normalize(L + V)), 0.0), 8.0 + 120.0 * g.a) * g.a * 0.6;
 vec3 lit = (c * (0.30 + 0.95 * d) + spec) * vec3(1.0, 0.98, 0.95);
 float dist = length(wp - cam); float f = exp(-dist / 600.0);                        // air haze (preview only)
 vec3 fog = vec3(0.60, 0.68, 0.78); o = vec4(pow(mix(fog, lit, f), vec3(1.0/2.2)), 1.0); }""")
floor = ctx.program(vertex_shader="""
#version 330
uniform mat4 VP; in vec3 p; out vec3 wp; void main(){ wp = p; gl_Position = VP * vec4(p, 1.0); }""", fragment_shader="""
#version 330
uniform vec3 cam; uniform sampler2D fcm, fng; in vec3 wp; out vec4 o;
void main(){ vec2 uv = wp.xz / 3.277;                                                   // the texture's game tile (InitialScale 1.638 x 2)
 vec3 c = pow(texture(fcm, uv).rgb, vec3(2.2)); vec4 g = texture(fng, uv); vec3 tn = g.xyz * 2.0 - 1.0;
 vec3 nn = normalize(vec3(tn.x, tn.z, tn.y)); vec3 L = normalize(vec3(0.3, 1.0, 0.2)); vec3 V = normalize(cam - wp);
 float d = max(dot(nn, L), 0.0); float spec = pow(max(dot(nn, normalize(L + V)), 0.0), 8.0 + 120.0 * g.a) * g.a * 0.6;
 vec3 lit = (c * (0.30 + 0.95 * d) + spec) * vec3(1.0, 0.98, 0.95);
 float f = exp(-length(wp - cam) / 600.0); o = vec4(pow(mix(vec3(0.60,0.68,0.78), lit, f), vec3(1.0/2.2)), 1.0); }""")
def ftex(fn):
    im = Image.open(fn).convert("RGBA"); t = ctx.texture(im.size, 4, im.tobytes()); t.build_mipmaps(); t.filter = (moderngl.LINEAR_MIPMAP_LINEAR, moderngl.LINEAR); t.repeat_x = t.repeat_y = True; return t
FD = os.environ.get("ICE_DIR", "/home/claude/seabed/iceshore"); fcm, fng = ftex(os.path.join(FD, "IceShore_ForAxisXZ_cm.dds")), ftex(os.path.join(FD, "IceShore_ForAxisXZ_ng.dds"))
fl = ctx.buffer(np.array([[-300, 0, -300], [300, 0, -300], [300, 0, 300], [-300, 0, -300], [300, 0, 300], [-300, 0, 300]], "f4").tobytes())
fvao = ctx.vertex_array(floor, [(fl, "3f", "p")])
models = {}
for k in ("HS_IceBoulderGroup", "HS_IceErratic"):
    P, N, UV, TG, parts = geom(os.path.join(D, k + ".geom"))
    vb = ctx.buffer(np.hstack([P, N, UV, TG]).astype("f4").tobytes())
    kinds = [1]
    models[k] = [(kinds[q], wf, ctx.vertex_array(prog, [(vb, "3f 3f 2f 4f", "p", "n", "uv", "tg")], ctx.buffer(idx.astype("i4").tobytes()))) for q, (ws, wf, idx) in enumerate(parts)]
r_ = np.random.default_rng(3); inst = [("HS_IceBoulderGroup", -1.6, -1.2, 1.0), ("HS_IceErratic", 4.0, -9.0, 0.5)] + [(["HS_IceBoulderGroup", "HS_IceErratic"][int(r_.random() < 0.25)], r_.uniform(-25, 25), r_.uniform(-60, -2), r_.uniform(0, 6.28)) for _ in range(14)]   # density 0.3 of item spots is sparser; here closer, to judge
def persp(f, a, n, fa):
    t = 1 / math.tan(math.radians(f) / 2); return np.array([[t / a, 0, 0, 0], [0, t, 0, 0], [0, 0, (fa + n) / (n - fa), 2 * fa * n / (n - fa)], [0, 0, -1, 0]], "f4")
def look(e, c, u):
    f = c - e; f /= np.linalg.norm(f); s = np.cross(f, u); s /= np.linalg.norm(s); uu = np.cross(s, f)
    m = np.eye(4, dtype="f4"); m[0, :3], m[1, :3], m[2, :3] = s, uu, -f; m[:3, 3] = -m[:3, :3] @ e; return m
def frame(t, cam, tgt):
    fbo.use(); ctx.clear(0.62, 0.72, 0.84); ctx.enable(moderngl.DEPTH_TEST); ctx.disable(moderngl.CULL_FACE)
    VP = persp(55, Wd / Ht, 0.02, 300) @ look(cam, tgt, np.array([0, 1, 0.0]))
    floor["VP"].write(VP.T.tobytes()); floor["cam"].value = tuple(cam); fcm.use(5); fng.use(6); floor["fcm"].value = 5; floor["fng"].value = 6; fvao.render()
    prog["VP"].write(VP.T.tobytes()); prog["cam"].value = tuple(cam); prog["wind"].value = float(os.environ.get("WIND", "0.3")); prog["t"].value = t
    cm.use(0); am.use(1); ng.use(2); prog["cm"].value = 0; prog["am"].value = 1; prog["ngt"].value = 2
    for k, x, z, rot in inst:
        c, s = math.cos(rot), math.sin(rot); M = np.array([[c, 0, s, x], [0, 1, 0, 0], [-s, 0, c, z], [0, 0, 0, 1]], "f4")
        prog["M"].write(M.T.tobytes())
        for rk, wf, vao in models[k]:
            prog["ws"].value = 0.0; prog["wf"].value = 0.0
            (rcm if rk else cm).use(0); (rng_t if rk else ng).use(2); vao.render()
    return Image.frombytes("RGB", (Wd, Ht), fbo.read(components=3)).transpose(Image.FLIP_TOP_BOTTOM)
frame(1.0, np.array([0.0, 1.7, 4.0]), np.array([0.0, 0.0, -6.0])).save(OUT + "_scene.png")
frame(1.0, np.array([0.3, 1.2, 0.8]), np.array([0.0, 0.0, -0.8])).save(OUT + "_close.png")
