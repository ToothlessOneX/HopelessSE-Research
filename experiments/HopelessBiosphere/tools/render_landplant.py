# render_landplant.py - preview of BUILT land plant .mwm files (geometry read back by Keen's importer: Tests/KelpModelCheck dumps), with
# the built DDS textures (decoded by Pillow), alpha-tested at 0.5 (ALPHA_MASKED), two-sided, normal map (DirectX green), sun + sky light,
# and the game's own sway: offset = WindScale*10*|wind|*sin(t*WindFrequency + x)*normal (VertexTemplateBase.hlsli), |wind| = 0.3.
# Ground: a dry-grass voxel colour plane (not the game's voxel shader). Shows each model alone (side and top) and a stand of them.
# usage: python3 render_landplant.py <dir with <name>.dump and <tex>_cm/_ng/_alphamask.dds> <tex name> <out.png> <model> [model ...]
import sys, os, struct, math, numpy as np, moderngl
from PIL import Image, ImageDraw
D, TEXN, OUT = sys.argv[1], sys.argv[2], sys.argv[3]; MODELS = sys.argv[4:]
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
ctx = moderngl.create_standalone_context(backend="egl"); Wd, Ht = 900, 700
fbo = ctx.framebuffer(ctx.renderbuffer((Wd, Ht), 4, samples=0), ctx.depth_renderbuffer((Wd, Ht)))
def tex(name, comps):
    im = Image.open(os.path.join(D, name)).convert("RGBA" if comps == 4 else "L")
    t = ctx.texture(im.size, comps, im.tobytes()); t.build_mipmaps(); t.filter = (moderngl.LINEAR_MIPMAP_LINEAR, moderngl.LINEAR); return t
TREE = os.path.exists(os.path.join(D, TEXN + "Leaf_cm.dds"))              # a tree: leaf atlas + bark (bark parts are the ones with no wind)
LN = TEXN + "Leaf" if TREE else TEXN
cm, ng, am = tex(LN + "_cm.dds", 4), tex(LN + "_ng.dds", 4), tex(LN + "_alphamask.dds", 1)
if TREE: bcm, bng = tex(TEXN + "Bark_cm.dds", 4), tex(TEXN + "Bark_ng.dds", 4); white = ctx.texture((1, 1), 1, b"\xff")
IMP = {}                                                                    # far LOD billboards (make_impostor.py): <model>_LOD2 uses <model>Imp_* textures
for k in MODELS:
    if k.endswith("_LOD2"): b = k[:-5] + "Imp"; IMP[k] = (tex(b + "_cm.dds", 4), tex(b + "_ng.dds", 4), tex(b + "_alphamask.dds", 1))
prog = ctx.program(vertex_shader="""
#version 330
uniform mat4 M, VP; uniform float ws, wf, wind, t;
in vec3 p; in vec3 n; in vec2 uv; in vec4 tg; out vec3 wp; out vec3 wn; out vec4 wt; out vec2 vuv;
void main(){ vec3 q = p; if (ws > 0.0) q += ws * 10.0 * wind * sin(t * wf + p.x) * n;
 vec4 w = M * vec4(q, 1.0); wp = w.xyz; wn = mat3(M) * n; wt = vec4(mat3(M) * tg.xyz, tg.w); vuv = uv; gl_Position = VP * w; }""",
 fragment_shader="""
#version 330
uniform sampler2D cm, am, ngt; uniform vec3 cam;
in vec3 wp; in vec3 wn; in vec4 wt; in vec2 vuv; out vec4 o;
void main(){ if (texture(am, vuv).r < 0.5) discard;
 vec4 g = texture(ngt, vuv); vec3 tn = g.xyz * 2.0 - 1.0; tn.y = -tn.y;
 vec3 N0 = normalize(wn); vec3 T = normalize(wt.xyz - N0 * dot(wt.xyz, N0)); vec3 B = cross(N0, T) * wt.w;
 vec3 nn = normalize(T * tn.x + B * tn.y + N0 * tn.z); vec3 V = normalize(cam - wp);
 vec3 c = pow(texture(cm, vuv).rgb, vec3(2.2)); vec3 L = normalize(vec3(0.4, 0.8, 0.3));
 float d = abs(dot(nn, L)) * 0.8 + max(dot(nn, L), 0.0) * 0.2;                       // two-sided foliage, back faces lit with transmission
 vec3 lit = c * (vec3(0.30, 0.34, 0.40) + vec3(1.05, 1.0, 0.92) * d);
 o = vec4(pow(lit, vec3(1.0/2.2)), 1.0); }""")
floor = ctx.program(vertex_shader="""
#version 330
uniform mat4 VP; in vec3 p; out vec3 wp; void main(){ wp = p; gl_Position = VP * vec4(p, 1.0); }""", fragment_shader="""
#version 330
in vec3 wp; out vec4 o;
void main(){ float k = 0.5 + 0.5 * sin(wp.x * 3.1) * sin(wp.z * 2.7); vec3 c = mix(vec3(0.40, 0.34, 0.24), vec3(0.47, 0.41, 0.29), k);
 o = vec4(c, 1.0); }""")
fl = ctx.buffer(np.array([[-60, 0, -60], [60, 0, -60], [60, 0, 60], [-60, 0, -60], [60, 0, 60], [-60, 0, 60]], "f4").tobytes())
fvao = ctx.vertex_array(floor, [(fl, "3f", "p")])
models = {}; info = {}
for k in MODELS:
    P, N, UV, TG, parts = geom(os.path.join(D, k + ".dump"))
    vb = ctx.buffer(np.hstack([P, N, UV, TG]).astype("f4").tobytes())
    models[k] = [(ws, wf, ctx.vertex_array(prog, [(vb, "3f 3f 2f 4f", "p", "n", "uv", "tg")], ctx.buffer(idx.astype("i4").tobytes()))) for ws, wf, idx in parts]
    info[k] = (P[:, 1].max(), sum(len(i) for _, _, i in parts) // 3, max(np.abs(P[:, 0]).max(), np.abs(P[:, 2]).max()))
def persp(f, a, n, fa):
    t = 1 / math.tan(math.radians(f) / 2); return np.array([[t / a, 0, 0, 0], [0, t, 0, 0], [0, 0, (fa + n) / (n - fa), 2 * fa * n / (n - fa)], [0, 0, -1, 0]], "f4")
def look(e, c, u):
    f = c - e; f /= np.linalg.norm(f); s = np.cross(f, u); s /= np.linalg.norm(s); uu = np.cross(s, f)
    m = np.eye(4, dtype="f4"); m[0, :3], m[1, :3], m[2, :3] = s, uu, -f; m[:3, 3] = -m[:3, :3] @ e; return m
def frame(inst, cam, tgt, fov=45):
    fbo.use(); ctx.clear(0.62, 0.74, 0.88); ctx.enable(moderngl.DEPTH_TEST); ctx.disable(moderngl.CULL_FACE)
    VP = persp(fov, Wd / Ht, 0.02, 200) @ look(np.array(cam, float), np.array(tgt, float), np.array([0, 1, 0.0]))
    floor["VP"].write(VP.T.tobytes()); fvao.render()
    prog["VP"].write(VP.T.tobytes()); prog["wind"].value = 0.3; prog["t"].value = 1.0
    cm.use(0); am.use(1); ng.use(2); prog["cm"].value = 0; prog["am"].value = 1; prog["ngt"].value = 2
    for k, x, z, rot, sc in inst:
        c, s = math.cos(rot) * sc, math.sin(rot) * sc; M = np.array([[c, 0, s, x], [0, sc, 0, 0], [-s, 0, c, z], [0, 0, 0, 1]], "f4")
        prog["M"].write(M.T.tobytes())
        for ws, wf, vao in models[k]:
            bark = TREE and ws == 0 and k not in IMP
            if k in IMP: IMP[k][0].use(0); IMP[k][2].use(1); IMP[k][1].use(2)
            else: (bcm if bark else cm).use(0); (white if bark else am).use(1); (bng if bark else ng).use(2)
            prog["ws"].value = ws; prog["wf"].value = wf; vao.render()
    return Image.frombytes("RGB", (Wd, Ht), fbo.read(components=3)).transpose(Image.FLIP_TOP_BOTTOM)
tiles = []
if os.environ.get("LODCMP"):                                                # LODCMP="8,40,200": rows = distances, columns = the given models (LOD0, LOD1, LOD2)
    H0 = info[MODELS[0]][0]; Wd2, Ht2 = Wd, Ht
    for dist in [float(x) for x in os.environ["LODCMP"].split(",")]:
        fov = math.degrees(2 * math.atan(H0 / 0.55 / 2 / dist))             # telephoto: the plant fills ~55 % of the frame at every distance
        for k in MODELS: tiles.append((frame([(k, 0, 0, 0.4, 1.0)], (0, 1.7, dist), (0, H0 * 0.5, 0), fov), "%s at %.0f m, %d tris" % (k, dist, info[k][1])))
    MODELS_STAND = []
else:
    MODELS_STAND = MODELS
for i, k in enumerate(MODELS_STAND):
    h = info[k][0]; e = max(h, info[k][2] * 1.6)                          # frame by height or spread, whichever is larger
    tiles.append((frame([(k, 0, 0, 0.4, 1.0)], (0, h * 0.55, e * 1.6), (0, h * 0.45, 0)), "%s close: %.2f m tall, %d tris" % (k, h, info[k][1])))
rng = np.random.default_rng(3); inst = []
if not MODELS_STAND: pass
elif TREE and max(info[k][0] for k in MODELS) > 2.5:
    for _ in range(14): inst.append((MODELS[rng.integers(0, len(MODELS))], rng.uniform(-40, 40), rng.uniform(-90, -15), rng.uniform(0, 6.28), rng.uniform(0.85, 1.15)))
    tiles.append((frame(inst, (0, 1.7, 8), (0, 4, -40), 55), "a stand of %d trees, eye height 1.7 m" % len(inst)))
else:
    nI, sx, sz = (40, 12, 30) if TREE else (220, 6, 14)                  # shrubs (make_tree.py leaf atlas): fewer, wider apart; grasses: dense
    for _ in range(nI): inst.append((MODELS[rng.integers(0, len(MODELS))], rng.uniform(-sx, sx), rng.uniform(-sz, 2), rng.uniform(0, 6.28), rng.uniform(0.8, 1.2)))
    tiles.append((frame(inst, (0, 1.6, 5), (0, 0.5, -6), 55), "a stand of %d plants, eye height 1.6 m" % len(inst)))
W2, H2 = Wd // 2, Ht // 2; cols = len(MODELS) if os.environ.get("LODCMP") else 2; rows = (len(tiles) + cols - 1) // cols
sheet = Image.new("RGB", (cols * W2, rows * (H2 + 16)), (255, 255, 255)); dr = ImageDraw.Draw(sheet)
for i, (im, lab) in enumerate(tiles):
    x, y = (i % cols) * W2, (i // cols) * (H2 + 16); sheet.paste(im.resize((W2, H2), Image.LANCZOS), (x, y + 16)); dr.text((x + 4, y + 2), lab, fill=(0, 0, 0))
sheet.save(OUT); print("wrote", OUT)
