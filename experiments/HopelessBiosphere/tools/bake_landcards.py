# bake_landcards.py - ground foliage cards for the land biomes, BAKED from the built 3D grass models (their .dump read back by Keen's
# importer, and their own DDS textures): the industry method (high-detail plant -> rendered card), as bake_cards.py does for cordgrass.
# Why cards and not 3D items: the game's item spots are 0.0034 per m2 (measured 2026-11-03, MyWorldEnvironmentDefinition.FromLegacyPlanet
# IL: ItemsPerSqMeter 0.0034, sector 200 m, random scan), one spot per ~290 m2 - far too few for a grass sward. Grass on Keen's planets is
# the voxel material's foliage (GPU billboards from a texture array), so ours is too, with cards made from our models.
# Card format (measured from vanilla Grass_01 by make_cards.py): 512 x 512, plant base on the bottom edge, _cm DXT5 colour + alpha,
# _ng BC7 normal + gloss, 10 mips. One material has ONE card size (FoliageScale), so every card of a set is drawn at the same metres per
# pixel: the plants keep their real heights against each other.
# A card holds a small clump (CLUMP=3 tufts of the one species, side by side, turned differently; GAME CHOICE): one tuft side-on covers only
# 1-8 % of a card, and a sward reads as a mass at eye height.
# usage: python3 bake_landcards.py <model dir> <out dir> <set name> <card width m> <card height m> <model> [model ...]
import sys, os, struct, importlib.util, numpy as np, moderngl
from PIL import Image
D, OUT, SET, CW, CH = sys.argv[1], sys.argv[2], sys.argv[3], float(sys.argv[4]), float(sys.argv[5]); MODELS = sys.argv[6:]
os.makedirs(OUT, exist_ok=True); HERE = os.path.dirname(os.path.abspath(__file__))
_argv = sys.argv; sys.argv = [sys.argv[0], "none", D, OUT]
spec = importlib.util.spec_from_file_location("bc", os.path.join(HERE, "bake_cards.py")); bc = importlib.util.module_from_spec(spec); spec.loader.exec_module(bc)
sys.argv = _argv; S, SS = bc.S, bc.SS
def geom(path):
    b = open(path, "rb").read(); o = 0; n = struct.unpack_from("<i", b, o)[0]; o += 4
    P = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12; N = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12
    UV = np.frombuffer(b, "<f4", n * 2, o).reshape(n, 2); o += n * 8 + n * 16
    k = struct.unpack_from("<i", b, o)[0]; o += 4; I = []
    for _ in range(k):
        ws = struct.unpack_from("<f", b, o)[0]; o += 8; ni = struct.unpack_from("<i", b, o)[0]; o += 4; I.append((ws, np.frombuffer(b, "<i4", ni, o))); o += ni * 4
    return P, N, UV, I
ctx = bc.ctx; W = S * SS
fbo = ctx.framebuffer([ctx.texture((W, W), 4, dtype="f4"), ctx.texture((W, W), 4, dtype="f4")], ctx.depth_renderbuffer((W, W)))
prog = ctx.program(vertex_shader="""
#version 330
uniform vec2 sc; uniform float rot; uniform vec3 off; in vec3 p; in vec3 n; in vec2 uv; out vec2 vuv; out vec3 vn; out float hy;
void main(){ float c = cos(rot), s = sin(rot); vec3 q = vec3(c * p.x + s * p.z, p.y, -s * p.x + c * p.z); vec3 m = vec3(c * n.x + s * n.z, n.y, -s * n.x + c * n.z);
 q += off; vuv = uv; vn = m; hy = q.y; gl_Position = vec4(q.x / sc.x * 2.0, q.y / sc.y * 2.0 - 1.0, -q.z / 4.0, 1.0); }""", fragment_shader="""
#version 330
uniform sampler2D cm, am; uniform float aob, H; in vec2 vuv; in vec3 vn; in float hy; layout(location=0) out vec4 o0; layout(location=1) out vec4 o1;
void main(){ if (texture(am, vuv).r < 0.5) discard; vec3 c = texture(cm, vuv).rgb;
 float ao = aob + (1.0 - aob) * clamp(hy / H, 0.0, 1.0);                   // darker inside the tuft, near the ground (as bake_cards.py)
 vec3 nn = normalize(vn); if (nn.z < 0.0) nn = -nn;
 o0 = vec4(c * ao, 1.0); o1 = vec4(nn * 0.5 + 0.5, 1.0); }""")
def tex(fn, comps):
    im = Image.open(os.path.join(D, fn)).convert("RGBA" if comps == 4 else "L"); t = ctx.texture(im.size, comps, im.tobytes()); t.build_mipmaps()
    t.filter = (moderngl.LINEAR_MIPMAP_LINEAR, moderngl.LINEAR); return t
report = []; WHITE = ctx.texture((1, 1), 1, b"\xff")
for i, name in enumerate(MODELS):
    key = name[3:].replace("Dry", "") if name.endswith("Dry") else name[3:]
    if "_" in key and os.path.exists(os.path.join(D, key.rsplit("_", 1)[0] + "Leaf_cm.dds")): key = key.rsplit("_", 1)[0]   # a make_tree.py plant: HS_<key>_<n>
    P, N, UV, parts = geom(os.path.join(D, name + ".dump")); vb = ctx.buffer(np.hstack([P, N, UV]).astype("f4").tobytes())
    TREE = os.path.exists(os.path.join(D, key + "Leaf_cm.dds")); vaos = []
    for ws, idx in parts:                                                     # make_tree.py plants: bark parts (no wind) use the bark texture, the rest the leaf atlas
        if TREE and ws == 0: t = (tex(key + "Bark_cm.dds", 4), WHITE)
        elif TREE: t = (tex(key + "Leaf_cm.dds", 4), tex(key + "Leaf_alphamask.dds", 1))
        else: t = (tex(key + "_cm.dds", 4), tex(key + "_alphamask.dds", 1))
        vaos.append((t, ctx.vertex_array(prog, [(vb, "3f 3f 2f", "p", "n", "uv")], ctx.buffer(idx.astype("i4").tobytes()))))
    class _V:
        def render(self):
            for (c_, a_), v_ in vaos: c_.use(0); a_.use(1); v_.render()
    vao = _V(); cm, am = vaos[0][0]
    fbo.use(); fbo.clear(0, 0, 0, 0); ctx.enable(moderngl.DEPTH_TEST); ctx.disable(moderngl.CULL_FACE)
    cm.use(0); am.use(1); prog["cm"].value = 0; prog["am"].value = 1; prog["sc"].value = (CW, CH); prog["aob"].value = 0.6; prog["H"].value = float(P[:, 1].max()) * 0.8
    CL = int(os.environ.get("CLUMP", "3")); rr = np.random.default_rng(100 + i)
    for k in range(CL):                                                       # back to front is not needed: depth test
        x = (k - (CL - 1) / 2) * CW * 0.28 + rr.uniform(-0.04, 0.04) * CW
        prog["rot"].value = 0.7 * i + 2.1 * k; prog["off"].value = (float(x), 0.0, float(rr.uniform(-0.3, 0.3))); vao.render()
    c = np.frombuffer(fbo.color_attachments[0].read(), "f4").reshape(W, W, 4)[::-1]; nrm = np.frombuffer(fbo.color_attachments[1].read(), "f4").reshape(W, W, 4)[::-1]
    def down(a): return a.reshape(S, SS, S, SS, -1).mean((1, 3))
    cov = down(c[..., 3:4])[..., 0]; rgb = down(c[..., :3]) / np.maximum(cov[..., None], 1e-4); n = down(nrm[..., :3]) / np.maximum(cov[..., None], 1e-4)
    al = np.clip((cov - 0.15) / 0.5, 0, 1)
    rgb = bc.dilate(np.where(cov[..., None] > 0.02, rgb, 0), cov); n = bc.dilate(np.where(cov[..., None] > 0.02, n, 0.5), cov)
    n = n * 2 - 1; n[..., 2] = np.abs(n[..., 2]) * 0.6 + 0.4; n /= np.linalg.norm(n, axis=2, keepdims=True)
    cmo = np.dstack([np.clip(rgb, 0, 1), al]); ngo = np.dstack([n[..., 0] * 0.5 + 0.5, n[..., 1] * 0.5 + 0.5, n[..., 2] * 0.5 + 0.5, np.full((S, S), 0.10)])
    card = "%s_%02d" % (SET, i + 1); base = os.path.join(OUT, card)
    Image.fromarray((cmo * 255).astype(np.uint8), "RGBA").save(base + "_cm.png")
    bc.write_dds(base + "_cm.dds", cmo, True); bc.write_dds(base + "_ng.dds", ngo, False)
    top = int(np.argmax((al > 0.5).any(1))) if (al > 0.5).any() else S; clipped = bool((al[0] > 0.5).any())
    report.append((card, name, round(float((al > 0.5).mean()), 3), round((S - top) / S * CH, 2), clipped))
    print(card, "<-", name, "cover %.3f, top %.2f m%s" % (report[-1][2], report[-1][3], ", CLIPPED at the card top" if clipped else ""))
with open(os.path.join(OUT, SET + "_cards.txt"), "w") as f:
    for r in report: f.write("%s %s cover=%s top_m=%s clipped=%s\n" % r)
