# render_benthos_scene.py - a diver's view of what the REAL placement code built (Tests/BenthosSim scene_<t>_*.csv): Keen's EarthLike ground
# around the diver (KeenShape) textured with OUR voxel textures for the ground kind the plugin itself chose there (Mod/Textures/Voxels,
# set and tile from Data/HopelessBiosphere_VoxelMaterials.template.sbc: near tile = InitialScale x 2 m, planar from above), and every bottom
# animal object at the world matrix the real code gave it, drawn from the BUILT .mwm read back with Keen's importer (benthos/*.geom).
# Not the game's renderer: simple sun from above, underwater fog, no voxel triplanar blend (one texture per ground cell). (saved tool, 2026-11-02)
# usage: python3 render_benthos_scene.py <scene dir> <template> <out.png> [yaw deg] [pitch deg]
import sys, os, re, math, struct, csv
import numpy as np, moderngl
from PIL import Image
D, T, OUT = sys.argv[1], sys.argv[2], sys.argv[3]; YAW = float(sys.argv[4]) if len(sys.argv) > 4 else 0; PITCH = float(sys.argv[5]) if len(sys.argv) > 5 else -22
SB = "/home/claude/seabed"; GEO = SB + "/benthos"; VOX = SB + "/Mod/Textures/Voxels"
def read_geom(path):
    b = open(path, "rb").read(); o = 0; n = struct.unpack_from("<i", b, o)[0]; o += 4
    P = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12; N = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12
    UV = np.frombuffer(b, "<f4", n * 2, o).reshape(n, 2); o += n * 8; o += n * 16
    np_ = struct.unpack_from("<i", b, o)[0]; o += 4; idx = []
    for _ in range(np_): o += 8; ni = struct.unpack_from("<i", b, o)[0]; o += 4; idx.append(np.frombuffer(b, "<i4", ni, o)); o += ni * 4
    return P, N, UV, np.concatenate(idx)
# ground kinds -> our material (SeabedSwap.Names order) -> texture set and tile from the template
KMAT = {1: "HS_Seagrass", 2: "HS_KelpReef", 3: "HS_SeabedSand", 4: "HS_LakeBed", 7: "HS_Beach", 8: "HS_Shingle", 9: "HS_SaltMarsh", 11: "HS_IceShore",
        12: "HS_CoralReef", 13: "HS_DeepOoze", 28: "HS_SubtidalRock", 29: "HS_LakeRock"}
tpl = open(SB + "/Data/HopelessBiosphere_VoxelMaterials.template.sbc", encoding="utf-8").read(); MAT = {}
for blk in re.findall(r"<VoxelMaterial .*?</VoxelMaterial>", tpl, re.S):
    sid = re.search(r"<SubtypeId>(.*?)</SubtypeId>", blk).group(1); cm = re.search(r"<ColorMetalXZnY>.*?Voxels\\(.*?)</ColorMetalXZnY>", blk); sc = re.search(r"<InitialScale>(.*?)</InitialScale>", blk)
    if cm and sc: MAT[sid] = (cm.group(1), 2 * float(sc.group(1)))
ground = list(csv.DictReader(open(os.path.join(D, "scene_%s_ground.csv" % T))))
N = max(int(r["i"]) for r in ground) + 1
G = np.zeros((N, N, 3), np.float32); K = np.zeros((N, N), np.int32); DEP = np.zeros((N, N), np.float32)
FORCE = int(os.environ.get("FORCE_KIND", "0"))   # v0.37.0: the sim's KeenShape ground is shallow; FORCE_KIND=13 draws soft cells as HS_DeepOoze (what the plugin picks below 200 m)
for r in ground: G[int(r["j"]), int(r["i"])] = (float(r["x"]), float(r["z"]), -float(r["y"])); K[int(r["j"]), int(r["i"])] = FORCE if FORCE and int(r["kind"]) in (1, 3) else int(r["kind"]); DEP[int(r["j"]), int(r["i"])] = float(r.get("depth_m") or 10)   # GL: x east, y up, z south
sea = float(open(os.path.join(D, "scene_%s_info.txt" % T)).read().split(",")[1])
ctx = moderngl.create_standalone_context(backend="egl"); W, H = 1600, 900
fbo = ctx.framebuffer(ctx.renderbuffer((W, H), 4), ctx.depth_renderbuffer((W, H)))
def tex(path):
    im = Image.open(path).convert("RGBA"); t = ctx.texture(im.size, 4, im.tobytes()); t.build_mipmaps()
    t.filter = (moderngl.LINEAR_MIPMAP_LINEAR, moderngl.LINEAR); t.anisotropy = 8.0; return t
VS = """
#version 330
uniform mat4 M, VP; in vec3 p; in vec3 n; in vec2 uv; out vec3 wp; out vec3 wn; out vec2 vuv;
void main(){ vec4 w = M * vec4(p, 1.0); wp = w.xyz; wn = mat3(M) * n; vuv = uv; gl_Position = VP * w; }"""
FS = """
#version 330
uniform sampler2D cm; uniform vec3 cam; uniform float sea, tile; uniform int planar;
in vec3 wp; in vec3 wn; in vec2 vuv; out vec4 o;
void main(){ vec2 uv = planar == 1 ? vec2(wp.x, -wp.z) / tile : vuv;
 vec3 c = pow(texture(cm, uv).rgb, vec3(2.2)); vec3 N = normalize(wn); vec3 L = normalize(vec3(0.25, 1.0, 0.15));
 float depth = max(0.0, sea - wp.y);                                    // light down through the water (preview only: Jerlov-like teal)
 vec3 att = exp(-depth * vec3(0.40, 0.07, 0.05));
 vec3 lit = c * (0.30 + 0.95 * max(dot(N, L), 0.0)) * att * 1.6;
 float dist = length(wp - cam); float f = exp(-dist / 18.0);
 vec3 fog = vec3(0.03, 0.22, 0.25); o = vec4(pow(mix(fog, lit, f), vec3(1.0/2.2)), 1.0); }"""
prog = ctx.program(vertex_shader=VS, fragment_shader=FS)
def persp(f, a, n, fa): t = 1 / math.tan(math.radians(f) / 2); return np.array([[t / a, 0, 0, 0], [0, t, 0, 0], [0, 0, (fa + n) / (n - fa), 2 * fa * n / (n - fa)], [0, 0, -1, 0]], "f4")
def look(e, c, u):
    f = c - e; f /= np.linalg.norm(f); s = np.cross(f, u); s /= np.linalg.norm(s); uu = np.cross(s, f)
    m = np.eye(4, dtype="f4"); m[0, :3], m[1, :3], m[2, :3] = s, uu, -f; m[:3, 3] = -m[:3, :3] @ e; return m
cam = np.array([0, 0, 0.0]); yaw, pit = math.radians(YAW), math.radians(PITCH)
fwd = np.array([math.sin(yaw) * math.cos(pit), math.sin(pit), -math.cos(yaw) * math.cos(pit)])
VP = persp(70, W / H, 0.02, 200) @ look(cam, cam + fwd, np.array([0, 1, 0.0]))
fbo.use(); ctx.clear(0.03, 0.22, 0.25); ctx.enable(moderngl.DEPTH_TEST); ctx.enable(moderngl.CULL_FACE); ctx.front_face = "ccw"
prog["VP"].write(VP.T.tobytes()); prog["cam"].value = tuple(cam); prog["sea"].value = sea; prog["M"].write(np.eye(4, dtype="f4").T.tobytes())
# ground: one draw per material, with the cells whose kind maps to it (normals from the grid)
gx = np.gradient(G, axis=1); gz = np.gradient(G, axis=0); Nn = np.cross(gz, gx); Nn /= np.linalg.norm(Nn, axis=2, keepdims=True) + 1e-9
Nn[Nn[..., 1] < 0] *= -1
used = {}
for kv in np.unique(K):
    mat = KMAT.get(int(kv)); setname, tile = MAT.get(mat, (None, 3.0)) if mat else (None, 3.0)
    path = os.path.join(VOX, setname) if setname else None
    cells = [(j, i) for j in range(N - 1) for i in range(N - 1) if K[j, i] == kv]
    if not cells: continue
    V = []
    for j, i in cells:
        for a, b, c in (((j, i), (j + 1, i), (j + 1, i + 1)), ((j, i), (j + 1, i + 1), (j, i + 1))):
            for q in (a, b, c): V.append(np.concatenate([G[q], Nn[q], [0, 0]]))
    V = np.array(V, "f4")
    # keep the winding facing up (CCW seen from above in GL)
    tri = V.reshape(-1, 3, 8); cr = np.cross(tri[:, 1, :3] - tri[:, 0, :3], tri[:, 2, :3] - tri[:, 0, :3]); flip = cr[:, 1] < 0; tri[flip] = tri[flip][:, [0, 2, 1]]
    t = tex(path) if path and os.path.exists(path) else None
    if t is None: t = ctx.texture((1, 1), 4, bytes([110, 110, 105, 255]))
    t.use(0); prog["cm"].value = 0; prog["tile"].value = tile; prog["planar"].value = 1
    ctx.vertex_array(prog, [(ctx.buffer(tri.reshape(-1, 8).tobytes()), "3f 3f 2f", "p", "n", "uv")]).render()
    used[mat or "vanilla"] = (setname, tile, len(cells))
# v0.34.0 reef patches (environment items, tools/make_coralpatch.py) on coral ground: the game puts an item on a random spot about every
# 17 x 17 m (0.0034 per m2, upright along gravity, random turn; measured from the IL, tools/make_kelpcanopy.py), coral.density 1 -> a patch on
# every spot; zone by depth as Core/SeabedPlan.CoralZone (crest < 6 m, slope < 18 m, deep). Spots are drawn here with that rule (Keen's own
# sector seeds are not reproduced): the PATCH POSITIONS are a sample, the patch models are the built ones (coralc/*.mwm.geom).
PATCH = {0: "HS_CoralCrest", 1: "HS_CoralSlope", 2: "HS_CoralDeep"}; npatch = 0
if os.environ.get("PATCHES", "1") == "1" and (K == 12).any():
    rng = np.random.default_rng(5); cellA = float(np.mean(np.linalg.norm(G[0, 1:] - G[0, :-1], axis=1))) ** 2
    pvao = {}; patlas = tex(os.path.join(GEO, "Benthos6_cm.dds"))
    for j in range(N - 1):
        for i in range(N - 1):
            if K[j, i] != 12 or rng.random() > 0.0034 * cellA: continue
            if min(i, j, N - 1 - i, N - 1 - j) * math.sqrt(cellA) < 6.0: continue   # the whole 5 m patch (+ its flared edge) on the drawn ground (past its edge the skirts hang in the void)
            dep = float(DEP[j, i])
            z = 0 if dep < 6 else 1 if dep < 18 else 2; nm = PATCH[z]; gpath = os.path.join(SB, "coralc", nm + ".mwm.geom")
            if not os.path.exists(gpath): continue
            if nm not in pvao:
                P_, Nm_, UV_, I_ = read_geom(gpath); vb = np.hstack([P_, Nm_, UV_]).astype("f4")
                pvao[nm] = ctx.vertex_array(prog, [(ctx.buffer(vb.tobytes()), "3f 3f 2f", "p", "n", "uv")], ctx.buffer(I_.astype("i4").tobytes()))
            a = rng.uniform(0, 2 * math.pi); Mm = np.eye(4, dtype="f4"); Mm[0, 0], Mm[0, 2], Mm[2, 0], Mm[2, 2] = math.cos(a), math.sin(a), -math.sin(a), math.cos(a)
            Mm[:3, 3] = G[j, i]; prog["planar"].value = 0; prog["M"].write(Mm.T.tobytes()); patlas.use(0); pvao[nm].render(); npatch += 1
# animals: the built models at the real code's matrices (SE: model -Z = forward, +Y = up, +X = right = forward x up)
ATL = {}
def atlas(m):
    nm = "Benthos10" if any(w in m for w in ("bamboo_isidella", "anemone_arachnanthus", "anemone_cerianthus", "seastar_hymenodiscus", "seacucumber_mesothuria", "seapen_kophobelemnon", "seapen_funiculina")) else "Benthos9" if "gorgonian_eunicella" in m else "Benthos8" if "ophiura_" in m else "Benthos7" if any(w in m for w in ("urchin_sterechinus", "seastar_odontaster")) else "Benthos6" if "stony_" in m else "Benthos5" if any(w in m for w in ("urchin_heterocentrotus", "urchin_tripneustesg", "urchin_echinothrix")) else "Benthos4" if any(w in m for w in ("coral_", "gorgonian_", "sponge_")) else "Benthos3" if any(w in m for w in ("urchin_diadema", "lobster", "snail", "mussel", "basketstar", "featherstar")) else "Benthos2" if any(w in m for w in ("seacucumber", "crab", "shrimp")) else "Benthos"
    if nm not in ATL: ATL[nm] = tex(os.path.join(GEO, nm + "_cm.dds"))
    return ATL[nm]
VAO = {}; prog["planar"].value = 0; count = 0
for r in csv.DictReader(open(os.path.join(D, "scene_%s_objects.csv" % T))):
    key = "HS_Benthos_%s_%s" % (r["model"], r["n"]); gpath = os.path.join(GEO, key + ".geom")
    if not os.path.exists(gpath): continue
    if key not in VAO:
        P, Nm, UV, I = read_geom(gpath); vb = np.hstack([P, Nm, UV]).astype("f4")
        VAO[key] = ctx.vertex_array(prog, [(ctx.buffer(vb.tobytes()), "3f 3f 2f", "p", "n", "uv")], ctx.buffer(I.astype("i4").tobytes()))
    c2g = lambda x, y, z: np.array([x, z, -y], "f4")                          # local east/north/up -> GL
    pos = c2g(float(r["px"]), float(r["py"]), float(r["pz"])); f = c2g(float(r["fx"]), float(r["fy"]), float(r["fz"])); u = c2g(float(r["ux"]), float(r["uy"]), float(r["uz"]))
    rt = np.cross(f, u); Mm = np.eye(4, dtype="f4"); Mm[:3, 0], Mm[:3, 1], Mm[:3, 2], Mm[:3, 3] = rt, u, -f, pos
    prog["M"].write(Mm.T.tobytes()); atlas(r["model"]).use(0); VAO[key].render(); count += 1
Image.frombytes("RGB", (W, H), fbo.read(components=3)).transpose(Image.FLIP_TOP_BOTTOM).save(OUT)
print("wrote", OUT, "objects drawn", count, "reef patches drawn", npatch, "ground materials", used)
