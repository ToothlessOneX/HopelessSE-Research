# make_impostor.py - far LOD ("billboard") for HopelessBiosphere land plants, made the way Keen's own far tree LODs are made (measured 2026-11-03:
# DesertTree_LOD3 = 24+3 tris "AcaciaTop", LeafTree_LOD3 = 12 tris; switch at 300-450 m, LOD2 ~0.9k tris at 65-150 m):
# a few crossed planes textured with views of the real model. The views are rendered here from the BUILT model (its .dump read back by Keen's
# importer, and its own DDS textures), orthographic, alpha-tested at 0.5 as the game does.
#   3 vertical planes 60 deg apart (+ 1 horizontal plane through the crown for trees), atlas 2x2 cells of 256.
#   colour = albedo, a little darker deeper in the plant (baked self-shadow, GAME CHOICE 12 %); normal map = the model's own normals in each
#   plane's tangent frame, so the game lights the billboard like the crown. Colour bleeds into the cut-out (no dark fringe in the mips).
# usage: python3 make_impostor.py <dir with dumps + dds> <texture name> <texture folder in game paths> <model> [model ...]
#   writes <model>_LOD2.bin (mesh.bin for MwmTool) and <model>Imp_cm/_ng/_alphamask.dds for each model.
import sys, os, struct, math, numpy as np, moderngl
from PIL import Image
from scipy import ndimage
D, TEXN, TEXDIR = sys.argv[1], sys.argv[2], sys.argv[3]; MODELS = sys.argv[4:]
sys.argv = [sys.argv[0], os.path.join(D, "_unused"), TEXDIR]; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K
CELL = 256                                                                  # 2x2 cells -> a 512 atlas (~0.9 MB a model with mips; the billboard shows from 40-200 m)
def geom(path):
    b = open(path, "rb").read(); o = 0; n = struct.unpack_from("<i", b, o)[0]; o += 4
    P = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12; N = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12
    UV = np.frombuffer(b, "<f4", n * 2, o).reshape(n, 2); o += n * 8; o += n * 16
    np_ = struct.unpack_from("<i", b, o)[0]; o += 4; parts = []
    for _ in range(np_):
        ws, wf = struct.unpack_from("<ff", b, o); o += 8; ni = struct.unpack_from("<i", b, o)[0]; o += 4
        parts.append((ws, np.frombuffer(b, "<i4", ni, o))); o += ni * 4
    return P, N, UV, parts
ctx = moderngl.create_standalone_context(backend="egl")
fbo = ctx.framebuffer([ctx.texture((CELL, CELL), 4, dtype="f4"), ctx.texture((CELL, CELL), 4, dtype="f4")], ctx.depth_renderbuffer((CELL, CELL)))
def tex(name, comps):
    im = Image.open(os.path.join(D, name)).convert("RGBA" if comps == 4 else "L")
    t = ctx.texture(im.size, comps, im.tobytes()); t.build_mipmaps(); t.filter = (moderngl.LINEAR_MIPMAP_LINEAR, moderngl.LINEAR); return t
TREE = os.path.exists(os.path.join(D, TEXN + "Leaf_cm.dds")); LN = TEXN + "Leaf" if TREE else TEXN
cm, am = tex(LN + "_cm.dds", 4), tex(LN + "_alphamask.dds", 1)
if TREE: bcm = tex(TEXN + "Bark_cm.dds", 4); white = ctx.texture((1, 1), 1, b"\xff")
prog = ctx.program(vertex_shader="""
#version 330
uniform mat4 VP; in vec3 p; in vec3 n; in vec2 uv; out vec3 wn; out vec2 vuv; out float dep;
void main(){ wn = n; vuv = uv; vec4 c = VP * vec4(p, 1.0); dep = c.z; gl_Position = c; }""", fragment_shader="""
#version 330
uniform sampler2D cm, am; uniform vec3 T, B, Nv; in vec3 wn; in vec2 vuv; in float dep; layout(location=0) out vec4 o0; layout(location=1) out vec4 o1;
void main(){ if (texture(am, vuv).r < 0.5) discard;
 vec3 n = normalize(wn); if (dot(n, Nv) < 0.0 && abs(dot(n, Nv)) > 0.0) n = n;                 // crown normals already face out
 float shade = 1.0 - 0.12 * clamp(dep * 0.5 + 0.5, 0.0, 1.0);                                   // deeper = darker (baked self-shadow)
 o0 = vec4(texture(cm, vuv).rgb * shade, 1.0);
 o1 = vec4(dot(n, T), -dot(n, B), dot(n, Nv), 1.0); }   // green stored DirectX-style (down), as the game reads it""")
def ortho(l, r, b, t, n, f):
    return np.array([[2 / (r - l), 0, 0, -(r + l) / (r - l)], [0, 2 / (t - b), 0, -(t + b) / (t - b)], [0, 0, -2 / (f - n), -(f + n) / (f - n)], [0, 0, 0, 1]], "f4")
def view(T, B, Nv, origin):
    m = np.eye(4, dtype="f4"); m[0, :3], m[1, :3], m[2, :3] = T, B, Nv; m[:3, 3] = -m[:3, :3] @ origin; return m
def render(vaos, VP, T, B, Nv):
    fbo.use(); fbo.clear(0, 0, 0, 0); ctx.enable(moderngl.DEPTH_TEST); ctx.disable(moderngl.CULL_FACE)
    prog["VP"].write(VP.T.tobytes()); prog["T"].value = tuple(T); prog["B"].value = tuple(B); prog["Nv"].value = tuple(Nv)
    prog["cm"].value = 0; prog["am"].value = 1
    for ws, vao in vaos:
        bark = TREE and ws == 0; (bcm if bark else cm).use(0); (white if bark else am).use(1); vao.render()
    c = np.frombuffer(fbo.color_attachments[0].read(), "f4").reshape(CELL, CELL, 4)[::-1]; nn = np.frombuffer(fbo.color_attachments[1].read(), "f4").reshape(CELL, CELL, 4)[::-1]
    return c.copy(), nn.copy()
def bleed(rgb, a):
    """Colour into the cut-out: each empty pixel takes its nearest covered pixel's colour (no dark fringe when the game mips the texture)."""
    if a.max() == 0: return rgb
    idx = ndimage.distance_transform_edt(a < 0.5, return_distances=False, return_indices=True)
    return rgb[idx[0], idx[1]]
def write_bin(path, prefix, quads, tex):
    m = K.Mesh()
    for q in quads: m.quad(*q, 0)
    n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    props = {"ColorMetalTexture": TEXDIR + "\\%s_cm.dds" % tex, "NormalGlossTexture": TEXDIR + "\\%s_ng.dds" % tex, "AlphamaskTexture": TEXDIR + "\\%s_alphamask.dds" % tex}
    out += [struct.pack("<i", 1), s(prefix + "_Far"), s("ALPHA_MASKED"), struct.pack("<i", len(props))] + [s(a) + s(b) for a, b in props.items()]
    out += [s(""), s(""), struct.pack("<i", len(m.tri[0])), np.array(m.tri[0], "<i4").tobytes()]
    open(path, "wb").write(b"".join(out)); return len(m.tri[0]) // 3
for name in MODELS:
    P, N, UV, parts = geom(os.path.join(D, name + ".dump"))
    vb = ctx.buffer(np.hstack([P, N, UV]).astype("f4").tobytes())
    vaos = [(ws, ctx.vertex_array(prog, [(vb, "3f 3f 2f", "p", "n", "uv")], ctx.buffer(idx.astype("i4").tobytes()))) for ws, idx in parts]
    R = float(np.hypot(P[:, 0], P[:, 2]).max()) * 1.02; y0 = max(0.0, float(P[:, 1].min())); y1 = float(P[:, 1].max()) * 1.01
    atlas_c = np.zeros((2 * CELL, 2 * CELL, 3), "f4"); atlas_n = np.zeros((2 * CELL, 2 * CELL, 3), "f4"); atlas_a = np.zeros((2 * CELL, 2 * CELL), "f4"); quads = []
    UP = np.array([0, 1.0, 0])
    views = [("side", th) for th in (0.0, math.pi / 3, 2 * math.pi / 3)] + ([("top", 0.0)] if TREE and y1 > 2.5 else [])   # top plane: trees only (crowns seen from above)
    leafY = [P[idx][:, 1].mean() for ws, idx in parts if ws > 0 or not TREE]; ycrown = float(np.mean(leafY)) if leafY else (y0 + y1) / 2
    for k, (kind, th) in enumerate(views):
        cx, cy = (k % 2) * CELL, (k // 2) * CELL; u0, v0, u1, v1 = cx / (2 * CELL), cy / (2 * CELL), (cx + CELL) / (2 * CELL), (cy + CELL) / (2 * CELL)
        if kind == "side":
            Nv = np.array([math.sin(th), 0, math.cos(th)]); T = np.array([math.cos(th), 0, -math.sin(th)]); B = UP
            VP = ortho(-R, R, y0, y1, -3 * R - 5, 3 * R + 5) @ view(T, B, Nv, np.zeros(3))
            a, b_, c_, d = -T * R + UP * y1, T * R + UP * y1, T * R + UP * y0, -T * R + UP * y0     # top-left, top-right, bottom-right, bottom-left
            nrm = list(K.norm(Nv * 0.6 + UP * 0.5))
        else:
            Nv = UP; T = np.array([1.0, 0, 0]); B = np.array([0, 0, -1.0])
            VP = ortho(-R, R, -R, R, -2 * y1 - 5, 2 * y1 + 5) @ view(T, B, Nv, np.array([0, y1 + 1, 0]))
            yc = ycrown; a, b_, c_, d = np.array([-R, yc, -R]), np.array([R, yc, -R]), np.array([R, yc, R]), np.array([-R, yc, R])
            nrm = [0.0, 1.0, 0.0]
        col, nn = render(vaos, VP, T, B, Nv); al = col[..., 3]
        rgb = bleed(col[..., :3], al); nts = nn[..., :3]; nts = np.where(al[..., None] > 0, nts, np.array([0, 0, 1.0]))
        atlas_c[cy:cy + CELL, cx:cx + CELL] = rgb; atlas_n[cy:cy + CELL, cx:cx + CELL] = nts; atlas_a[cy:cy + CELL, cx:cx + CELL] = al
        quads.append((list(a), list(b_), list(c_), list(d), nrm, list(T), [u0, v0], [u1, v0], [u1, v1], [u0, v1]))
    imp = name + "Imp"
    cmI = np.dstack([np.clip(atlas_c, 0, 1), np.zeros_like(atlas_a)])
    ngI = np.dstack([np.clip(atlas_n * 0.5 + 0.5, 0, 1), np.full_like(atlas_a, 0.25)])
    amI = np.dstack([atlas_a, atlas_a, atlas_a, np.ones_like(atlas_a)])
    for nm, img, kk in (("cm", cmI, "cm"), ("ng", ngI, "ng"), ("alphamask", amI, "bc4")):
        K.write_dds(os.path.join(D, "%s_%s.dds" % (imp, nm)), img, kk)
        Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(D, "%s_%s_preview.png" % (imp, nm)))
    tris = write_bin(os.path.join(D, name + "_LOD2.bin"), name + "_LOD2", quads, imp)
    print(name + "_LOD2", {"tris": tris, "views": len(views), "radius": round(R, 2), "height": round(y1, 2), "cover": round(float((atlas_a > 0.5).mean()), 3)})
