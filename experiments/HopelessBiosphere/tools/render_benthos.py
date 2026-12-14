# render_benthos.py - preview of the bottom-animal models (tools/make_benthos.py), from the BUILT .mwm read back with Keen's importer
# (.geom dumps by Tests/KelpModelCheck) or, while modelling, straight from the .bin the exporter takes; with the built DDS textures.
# Simple sun + underwater fog, sand floor (preview only). (saved tool, 2026-11-02)
# usage: python3 render_benthos.py <dir> <out.png> <model>[,<model>...] [geom|bin] [close]
import sys, os, struct, math, numpy as np, moderngl
from PIL import Image
D, OUT, NAMES = sys.argv[1], sys.argv[2], sys.argv[3].split(","); SRC = sys.argv[4] if len(sys.argv) > 4 else "bin"; CLOSE = len(sys.argv) > 5
def read_bin(path):
    b = open(path, "rb").read(); n = struct.unpack_from("<i", b, 0)[0]; o = 4
    P = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12; N = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12
    T = np.frombuffer(b, "<f4", n * 4, o).reshape(n, 4); o += n * 16; UV = np.frombuffer(b, "<f4", n * 2, o).reshape(n, 2); o += n * 8 + n * 32
    npart = struct.unpack_from("<i", b, o)[0]; o += 4; idx = []
    for _ in range(npart):
        for _ in range(2): l = struct.unpack_from("<i", b, o)[0]; o += 4 + l
        nprop = struct.unpack_from("<i", b, o)[0]; o += 4
        for _ in range(2 * nprop): l = struct.unpack_from("<i", b, o)[0]; o += 4 + l
        for _ in range(2): l = struct.unpack_from("<i", b, o)[0]; o += 4 + l
        ni = struct.unpack_from("<i", b, o)[0]; o += 4; idx.append(np.frombuffer(b, "<i4", ni, o)); o += ni * 4
    return P, N, UV, T, np.concatenate(idx)
def read_geom(path):
    b = open(path, "rb").read(); o = 0; n = struct.unpack_from("<i", b, o)[0]; o += 4
    P = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12; N = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12
    UV = np.frombuffer(b, "<f4", n * 2, o).reshape(n, 2); o += n * 8; T = np.frombuffer(b, "<f4", n * 4, o).reshape(n, 4); o += n * 16
    np_ = struct.unpack_from("<i", b, o)[0]; o += 4; idx = []
    for _ in range(np_): o += 8; ni = struct.unpack_from("<i", b, o)[0]; o += 4; idx.append(np.frombuffer(b, "<i4", ni, o)); o += ni * 4
    return P, N, UV, T, np.concatenate(idx)
ctx = moderngl.create_standalone_context(backend="egl"); Wd, Ht = 1280, 720
fbo = ctx.framebuffer(ctx.renderbuffer((Wd, Ht), 4), ctx.depth_renderbuffer((Wd, Ht)))
def tex(name):
    im = Image.open(os.path.join(D, name)).convert("RGBA"); t = ctx.texture(im.size, 4, im.tobytes()); t.build_mipmaps()
    t.filter = (moderngl.LINEAR_MIPMAP_LINEAR, moderngl.LINEAR); return t
cm, ng = tex("Benthos_cm.dds"), tex("Benthos_ng.dds")
ATL2 = os.path.exists(os.path.join(D, "Benthos2_cm.dds")) and (tex("Benthos2_cm.dds"), tex("Benthos2_ng.dds"))
ATL3 = os.path.exists(os.path.join(D, "Benthos3_cm.dds")) and (tex("Benthos3_cm.dds"), tex("Benthos3_ng.dds"))
ATL4 = os.path.exists(os.path.join(D, "Benthos4_cm.dds")) and (tex("Benthos4_cm.dds"), tex("Benthos4_ng.dds"))
ATL5 = os.path.exists(os.path.join(D, "Benthos5_cm.dds")) and (tex("Benthos5_cm.dds"), tex("Benthos5_ng.dds"))
ATL9 = os.path.exists(os.path.join(D, "Benthos9_cm.dds")) and (tex("Benthos9_cm.dds"), tex("Benthos9_ng.dds"))
ATL8 = os.path.exists(os.path.join(D, "Benthos8_cm.dds")) and (tex("Benthos8_cm.dds"), tex("Benthos8_ng.dds"))
ATL7 = os.path.exists(os.path.join(D, "Benthos7_cm.dds")) and (tex("Benthos7_cm.dds"), tex("Benthos7_ng.dds"))
ATL6 = os.path.exists(os.path.join(D, "Benthos6_cm.dds")) and (tex("Benthos6_cm.dds"), tex("Benthos6_ng.dds"))
ATL10 = os.path.exists(os.path.join(D, "Benthos10_cm.dds")) and (tex("Benthos10_cm.dds"), tex("Benthos10_ng.dds"))
DEEP10 = ("bamboo_isidella", "anemone_arachnanthus", "anemone_cerianthus", "seastar_hymenodiscus", "seacucumber_mesothuria", "seapen_kophobelemnon", "seapen_funiculina")
def atlas(nm):   # = the ORDER lists of make_benthos2/3/4/5/6.py
    if any(w in nm for w in DEEP10): return ATL10   # v0.37.0 deep floor (make_benthos10)
    if "stony_" in nm or nm.startswith("HS_Coral"): return ATL6   # v0.31.0 rebuilt reef patches use the Benthos6 atlas
    if "ophiura_" in nm: return ATL8
    if any(w in nm for w in ("urchin_sterechinus", "seastar_odontaster")): return ATL7
    if any(w in nm for w in ("urchin_heterocentrotus", "urchin_tripneustesg", "urchin_echinothrix")): return ATL5
    if "gorgonian_eunicella" in nm: return ATL9
    if any(w in nm for w in ("coral_", "gorgonian_", "sponge_")): return ATL4
    if any(w in nm for w in ("urchin_diadema", "lobster", "snail", "mussel", "basketstar", "featherstar")): return ATL3
    return ATL2 if any(w in nm for w in ("seacucumber", "crab", "shrimp")) else (cm, ng)
prog = ctx.program(vertex_shader="""
#version 330
uniform mat4 M, VP; in vec3 p; in vec3 n; in vec2 uv; in vec4 tg; out vec3 wp; out vec3 wn; out vec4 wt; out vec2 vuv;
void main(){ vec4 w = M * vec4(p, 1.0); wp = w.xyz; wn = mat3(M) * n; wt = vec4(mat3(M) * tg.xyz, tg.w); vuv = uv; gl_Position = VP * w; }""",
 fragment_shader="""
#version 330
uniform sampler2D cm, ngt; uniform vec3 cam; uniform float fogd;
in vec3 wp; in vec3 wn; in vec4 wt; in vec2 vuv; out vec4 o;
void main(){ vec4 g = texture(ngt, vuv); vec3 tn = g.xyz * 2.0 - 1.0; tn.y = -tn.y;
 vec3 N0 = normalize(wn); /* no flip: a wrong normal must show */ vec3 T = normalize(wt.xyz - N0 * dot(wt.xyz, N0) + 1e-5); vec3 B = cross(N0, T) * wt.w;
 vec3 nn = normalize(T * tn.x + B * tn.y + N0 * tn.z); vec3 V = normalize(cam - wp);
 vec3 c = pow(texture(cm, vuv).rgb, vec3(2.2)); vec3 L = normalize(vec3(0.3, 1.0, 0.2));
 float d = max(dot(nn, L), 0.0); float spec = pow(max(dot(nn, normalize(L + V)), 0.0), 8.0 + 120.0 * g.a) * g.a * 0.5;
 vec3 lit = (c * (0.25 + 0.95 * d) + spec) * vec3(0.8, 0.95, 1.0);
 float f = exp(-length(wp - cam) / fogd); o = vec4(pow(mix(vec3(0.10, 0.42, 0.42), lit, f), vec3(1.0/2.2)), 1.0); }""")
floor = ctx.program(vertex_shader="""
#version 330
uniform mat4 VP; in vec3 p; out vec3 wp; void main(){ wp = p; gl_Position = VP * vec4(p, 1.0); }""", fragment_shader="""
#version 330
uniform vec3 cam; uniform float fogd; in vec3 wp; out vec4 o;
float h(vec2 p){ return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float n2(vec2 p){ vec2 i = floor(p), f = fract(p); f = f * f * (3.0 - 2.0 * f); return mix(mix(h(i), h(i + vec2(1, 0)), f.x), mix(h(i + vec2(0, 1)), h(i + vec2(1, 1)), f.x), f.y); }
void main(){ float g = n2(wp.xz * 200.0) * 0.4 + n2(wp.xz * 40.0) * 0.35 + n2(wp.xz * 6.0) * 0.25;
 vec3 c = mix(vec3(0.33, 0.31, 0.26), vec3(0.52, 0.49, 0.40), g); float f = exp(-length(wp - cam) / fogd);
 o = vec4(pow(mix(vec3(0.10, 0.42, 0.42), c * 0.8, f), vec3(1.0/2.2)), 1.0); }""")
fl = ctx.buffer(np.array([[-50, 0, -50], [50, 0, -50], [50, 0, 50], [-50, 0, -50], [50, 0, 50], [-50, 0, 50]], "f4").tobytes()); fvao = ctx.vertex_array(floor, [(fl, "3f", "p")])
items = []
for k, nm in enumerate(NAMES):
    P, N, UV, T, I = (read_geom if SRC == "geom" else read_bin)(os.path.join(D, nm + (".geom" if SRC == "geom" else ".bin")))
    vb = ctx.buffer(np.hstack([P, N, UV, T]).astype("f4").tobytes())
    items.append((atlas(nm), ctx.vertex_array(prog, [(vb, "3f 3f 2f 4f", "p", "n", "uv", "tg")], ctx.buffer(I.astype("i4").tobytes())), P))
def persp(f, a, n, fa): t = 1 / math.tan(math.radians(f) / 2); return np.array([[t / a, 0, 0, 0], [0, t, 0, 0], [0, 0, (fa + n) / (n - fa), 2 * fa * n / (n - fa)], [0, 0, -1, 0]], "f4")
def look(e, c, u):
    f = c - e; f /= np.linalg.norm(f); s = np.cross(f, u); s /= np.linalg.norm(s); uu = np.cross(s, f)
    m = np.eye(4, dtype="f4"); m[0, :3], m[1, :3], m[2, :3] = s, uu, -f; m[:3, 3] = -m[:3, :3] @ e; return m
def shot(sel, cam, tgt, xs):
    fbo.use(); ctx.clear(0.10, 0.42, 0.42); ctx.enable(moderngl.DEPTH_TEST); ctx.disable(moderngl.CULL_FACE)
    VP = persp(50, Wd / Ht, 0.002, 200) @ look(cam, tgt, np.array([0, 1, 0.0]))
    floor["VP"].write(VP.T.tobytes()); floor["cam"].value = tuple(cam); floor["fogd"].value = 22.0; fvao.render()
    ctx.enable(moderngl.CULL_FACE); ctx.front_face = "ccw"   # back faces culled as in game (stored order along the normal = front; make_benthos.orient)
    prog["VP"].write(VP.T.tobytes()); prog["cam"].value = tuple(cam); prog["fogd"].value = 22.0; cm.use(0); ng.use(1); prog["cm"].value = 0; prog["ngt"].value = 1
    for (tx, vao, P), x in zip(sel, xs):
        tx[0].use(0); tx[1].use(1); M = np.eye(4, dtype="f4"); M[0, 3] = x; prog["M"].write(M.T.tobytes()); vao.render()
    return Image.frombytes("RGB", (Wd, Ht), fbo.read(components=3)).transpose(Image.FLIP_TOP_BOTTOM)
ext = [max(0.05, float(np.ptp(P[:, 0])), float(np.ptp(P[:, 2])), 1.3 * float(np.ptp(P[:, 1]))) for _, _, P in items]
if os.environ.get("DIVER"):   # v0.31.0: a diver inside each model (reef patches ~21 m across): 1.8 m up, 3 m from the centre, looking out
    ims = [shot([it], np.array([0, 1.8, 3.0]), np.array([0, 0.2, -8.0]), [0]).resize((640, 360), Image.LANCZOS) for it in items]
    sheet = Image.new("RGB", (640, 360 * len(ims)))
    for k, im in enumerate(ims): sheet.paste(im, (0, 360 * k))
    sheet.save(OUT)
elif CLOSE:   # one close frame per model (camera 30 deg down at 1.6 x its width), tiled 3 across
    ims = [shot([it], np.array([0, e * 0.85, e * 1.45]), np.array([0, e * 0.08, 0]), [0]).resize((640, 360), Image.LANCZOS) for it, e in zip(items, ext)]
    cols = min(3, len(ims)); rows = (len(ims) + cols - 1) // cols; sheet = Image.new("RGB", (640 * cols, 360 * rows))
    for k, im in enumerate(ims): sheet.paste(im, ((k % cols) * 640, (k // cols) * 360))
    sheet.save(OUT)
else:       # all in a row, diver at 1.2 m
    xs = np.cumsum([0] + [(a + b) / 2 + 0.15 for a, b in zip(ext[:-1], ext[1:])]); xs -= xs[-1] / 2
    shot(items, np.array([0, 1.2, 1.9]), np.array([0, 0.0, 0]), xs).save(OUT)
print("wrote", OUT)
