# render_patches.py - preview of BUILT patch models (.mwm read back by Keen's importer through Tests/KelpModelCheck.exe), several texture
# sets per model (chosen by each part's material name), ALPHA_MASKED parts alpha-tested at 0.5, opaque MESH parts drawn solid, the game's
# sway (offset = WindScale*10*|wind|*sin(t*WindFrequency + x)*normal), a flat floor at y = 0 and the water surface at y = depth, seen from
# below. Patches stand where the game would put them: random spots, 0.0034 per m2 (FromLegacyPlanet), upright, random turn. (saved tool)
# usage: python3 render_patches.py <scene.json> <out prefix>
#   scene.json: {"models": {"<name>": "<mwm path>"}, "textures": {"<substring of material name>": ["cm.dds", "ng.dds", "am.dds or null"]},
#                "spots": [["<name>", x, z, yaw], ...] or {"pick": ["<name>", ...], "area": 120, "seed": 1},
#                "depth": 16, "fog": 22, "views": [{"name": "under", "cam": [x,y,z], "tgt": [x,y,z], "fov": 60}], "floor": [r,g,b]}
import sys, os, json, struct, math, subprocess, numpy as np, moderngl
from PIL import Image
S = json.load(open(sys.argv[1])); OUT = sys.argv[2]
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
def geom(mwm):
    g = mwm + ".geom"
    r = subprocess.run(["mono", os.path.join(ROOT, "Tests", "KelpModelCheck.exe"), mwm, g], capture_output=True, text=True, env=dict(os.environ, MONO_PATH="/home/claude/gamebin"))
    names = [l.split()[0] for l in r.stdout.splitlines() if "WindScaleAndFreq" in l]
    techs = [l.split()[1] for l in r.stdout.splitlines() if "WindScaleAndFreq" in l]
    b = open(g, "rb").read(); o = 0
    n = struct.unpack_from("<i", b, o)[0]; o += 4
    P = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12
    N = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12
    UV = np.frombuffer(b, "<f4", n * 2, o).reshape(n, 2); o += n * 8
    TG = np.frombuffer(b, "<f4", n * 4, o).reshape(n, 4); o += n * 16
    np_ = struct.unpack_from("<i", b, o)[0]; o += 4; parts = []
    for k in range(np_):
        ws, wf = struct.unpack_from("<ff", b, o); o += 8; ni = struct.unpack_from("<i", b, o)[0]; o += 4
        idx = np.frombuffer(b, "<i4", ni, o); o += ni * 4; parts.append((names[k], techs[k], ws, wf, idx))
    return P, N, UV, TG, parts
ctx = moderngl.create_standalone_context(backend="egl")
Wd, Ht = S.get("size", [1280, 720])
fbo = ctx.framebuffer(ctx.renderbuffer((Wd, Ht), 4), ctx.depth_renderbuffer((Wd, Ht)))
_tc = {}
def tex(path, comps):
    if path is None: return None
    if (path, comps) in _tc: return _tc[(path, comps)]
    im = Image.open(path)
    im = im.convert("RGBA") if comps == 4 else im.convert("RGBA").split()[0]
    t = ctx.texture(im.size, comps, im.tobytes()); t.build_mipmaps(); t.filter = (moderngl.LINEAR_MIPMAP_LINEAR, moderngl.LINEAR); t.anisotropy = 8
    _tc[(path, comps)] = t; return t
white = ctx.texture((1, 1), 1, b"\xff")
FOG = S.get("fog", 22.0); FOGC = tuple(S.get("fogc", [0.05, 0.28, 0.33])); DEPTH = S.get("depth", 10.0)
prog = ctx.program(vertex_shader="""
#version 330
uniform mat4 M, VP; uniform float ws, wf, wind, t; uniform vec4 fishP; uniform vec2 fishQ; uniform vec2 key;
in vec3 p; in vec3 n; in vec2 uv; in vec4 tg; out vec3 wp; out vec3 wn; out vec4 wt; out vec2 vuv;
void main(){ vec3 q = p; vec3 nn0 = n;
 if (ws < 0.0) {   // the SAME body wave as Game/FishShader.cs Branch() (fishP/fishQ = that species' row of Data/fish_waves.csv)
   float hsCode = -ws - 1.0; float hsPhase = (fract(hsCode + 0.01) + key.x) * 6.2831853; float hsF = wf * exp2(clamp(key.y, -2.0, 2.0));
   float hsS = clamp((q.z - fishP.z) / fishP.x, 0.0, 1.0); float hsA = fishP.w + fishQ.x * hsS + fishQ.y * hsS * hsS;
   float hsArg = 6.2831853 * (hsS / fishP.y - hsF * t) + hsPhase;
   q.x += fishP.x * hsA * sin(hsArg);
   float hsSlope = hsA * cos(hsArg) * 6.2831853 / fishP.y + (fishQ.x + 2.0 * fishQ.y * hsS) * sin(hsArg);
   nn0 = normalize(vec3(n.x - hsSlope * n.z, n.y, n.z + hsSlope * n.x)); }
 else if (ws > 0.0) q += ws * 10.0 * wind * sin(t * wf + p.x) * n;
 vec4 w = M * vec4(q, 1.0); wp = w.xyz; wn = mat3(M) * nn0; wt = vec4(mat3(M) * tg.xyz, tg.w); vuv = uv; gl_Position = VP * w; }""",
 fragment_shader="""
#version 330
uniform sampler2D cm, am, ngt; uniform vec3 cam, fogc; uniform float fogd, depth, masked;
in vec3 wp; in vec3 wn; in vec4 wt; in vec2 vuv; out vec4 o;
void main(){ if (masked > 0.5 && texture(am, vuv).r < 0.5) discard;
 vec4 g = texture(ngt, vuv); vec3 tn = g.xyz * 2.0 - 1.0; tn.y = -tn.y;
 vec3 N0 = normalize(wn); vec3 T = normalize(wt.xyz - N0 * dot(wt.xyz, N0)); vec3 B = cross(N0, T) * wt.w;
 vec3 nn = normalize(T * tn.x + B * tn.y + N0 * tn.z); vec3 V = normalize(cam - wp); if (dot(nn, V) < 0.0) nn = -nn;
 vec3 c = pow(texture(cm, vuv).rgb, vec3(2.2)); vec3 L = normalize(vec3(0.3, 1.0, 0.2));
 float d = max(dot(nn, L), 0.0); float spec = pow(max(dot(nn, normalize(L + V)), 0.0), 8.0 + 120.0 * g.a) * g.a * 0.5;
 float light = exp(-0.08 * max(depth - wp.y, 0.0));                                // light falls with depth under the surface (preview only)
 vec3 lit = (c * (0.25 + 1.0 * d * light) + spec * light) * vec3(0.78, 0.95, 1.0);
 float dist = length(wp - cam); float f = exp(-dist / fogd);
 o = vec4(pow(mix(pow(fogc, vec3(2.2)), lit, f), vec3(1.0/2.2)), 1.0); }""")
flat = ctx.program(vertex_shader="""
#version 330
uniform mat4 VP; in vec3 p; out vec3 wp; void main(){ wp = p; gl_Position = VP * vec4(p, 1.0); }""", fragment_shader="""
#version 330
uniform vec3 cam, col, fogc; uniform float fogd, surf; in vec3 wp; out vec4 o;
void main(){ vec3 c = col;
 if (surf > 0.5) { float k = 0.5 + 0.5 * sin(wp.x * 0.8 + sin(wp.z * 0.5)) * sin(wp.z * 0.7); c = mix(col, col * 1.25, k); }
 else { float k = 0.5 + 0.5 * sin(wp.x * 0.7) * sin(wp.z * 0.9); c = col * (0.85 + 0.25 * k); }
 float f = exp(-length(wp - cam) / fogd); o = vec4(mix(fogc, c, f), 1.0); }""")
def plane(y):
    return ctx.vertex_array(flat, [(ctx.buffer(np.array([[-400, y, -400], [400, y, -400], [400, y, 400], [-400, y, -400], [400, y, 400], [-400, y, 400]], "f4").tobytes()), "3f", "p")])
floor_vao, surf_vao = plane(0.0), plane(DEPTH)
FISH = {}
if S.get("fishcsv"):
    for l in open(S["fishcsv"]):
        if l.startswith("#"): continue
        c = l.strip().split(","); FISH[int(c[0])] = [float(x) for x in c[2:8]]
models = {}
for name, path in S["models"].items():
    P, N, UV, TG, parts = geom(path)
    vb = ctx.buffer(np.hstack([P, N, UV, TG]).astype("f4").tobytes()); lst = []
    for pn, tech, ws, wf, idx in parts:
        key = next((k for k in S["textures"] if k in pn), None)
        if key is None: raise SystemExit("no texture for part " + pn)
        cmp, ngp, amp = S["textures"][key]
        lst.append((ws, wf, tech, tex(cmp, 4), tex(ngp, 4), tex(amp, 1) if amp else white, ctx.vertex_array(prog, [(vb, "3f 3f 2f 4f", "p", "n", "uv", "tg")], ctx.buffer(idx.astype("i4").tobytes()))))
    models[name] = lst
    print(name, len(P), "verts", sum(len(p[4]) for p in parts) // 3, "tris", "height %.2f..%.2f" % (P[:, 1].min(), P[:, 1].max()))
sp = S["spots"]
if isinstance(sp, dict):                                                   # the game's spots: Poisson, 0.0034 per m2, random turn
    r = np.random.default_rng(sp.get("seed", 1)); A = sp["area"]; n = r.poisson(0.0034 * (2 * A) ** 2)
    sp = [[sp["pick"][r.integers(0, len(sp["pick"]))], r.uniform(-A, A), r.uniform(-A, A), r.uniform(0, 6.283)] for _ in range(n)]
    sp = S.get("spots_fixed", []) + sp
def persp(f, a, n, fa):
    t = 1 / math.tan(math.radians(f) / 2); return np.array([[t / a, 0, 0, 0], [0, t, 0, 0], [0, 0, (fa + n) / (n - fa), 2 * fa * n / (n - fa)], [0, 0, -1, 0]], "f4")
def look(e, c, u):
    f = c - e; f /= np.linalg.norm(f); s = np.cross(f, u); s /= np.linalg.norm(s); uu = np.cross(s, f)
    m = np.eye(4, dtype="f4"); m[0, :3], m[1, :3], m[2, :3] = s, uu, -f; m[:3, 3] = -m[:3, :3] @ e; return m
def frame(t, view):
    cam = np.array(view["cam"], float); tgt = np.array(view["tgt"], float); above = cam[1] > DEPTH
    fogd = view.get("fog", FOG); fogc = tuple(view.get("fogc", FOGC))
    fbo.use(); ctx.clear(*fogc); ctx.enable(moderngl.DEPTH_TEST); ctx.disable(moderngl.CULL_FACE)
    VP = persp(view.get("fov", 60), Wd / Ht, 0.1, 600) @ look(cam, tgt, np.array([0, 1, 0.0]))
    flat["VP"].write(VP.T.tobytes()); flat["cam"].value = tuple(cam); flat["fogd"].value = fogd; flat["fogc"].value = fogc
    flat["col"].value = tuple(S.get("floor", [0.30, 0.27, 0.20])); flat["surf"].value = 0.0; floor_vao.render()
    flat["col"].value = (0.55, 0.78, 0.82) if not above else (0.08, 0.22, 0.30); flat["surf"].value = 1.0
    if S.get("surface", True) and not view.get("nosurf"): surf_vao.render()
    prog["VP"].write(VP.T.tobytes()); prog["cam"].value = tuple(cam); prog["wind"].value = view.get("wind", 0.3); prog["t"].value = t
    prog["fogd"].value = fogd; prog["fogc"].value = fogc; prog["depth"].value = DEPTH
    prog["cm"].value = 0; prog["am"].value = 1; prog["ngt"].value = 2
    for spot in sp:
        name, x, z, rot = spot[:4]; y = spot[4] if len(spot) > 4 else 0.0              # optional 5th: height above the floor (fish)
        kc = (spot[5], spot[6]) if len(spot) > 6 else (0.0, 0.0)                        # optional 6th/7th: the fish's key colour (phase, log2 rate)
        c, s = math.cos(rot), math.sin(rot); M = np.array([[c, 0, s, x], [0, 1, 0, y], [-s, 0, c, z], [0, 0, 0, 1]], "f4")
        pose = spot[7] if len(spot) > 7 else 0                                          # optional 8th: fish pose as Game/FishTest.cs places it
        if pose in (1, -1): q = math.radians(90 * pose); M = M @ np.array([[math.cos(q), -math.sin(q), 0, 0], [math.sin(q), math.cos(q), 0, 0], [0, 0, 1, 0], [0, 0, 0, 1]], "f4")
        elif pose == 2: M = M @ np.array([[1, 0, 0, 0], [0, 0, -1, 0], [0, 1, 0, 0], [0, 0, 0, 1]], "f4")   # snout (-Z) up
        prog["M"].write(M.T.tobytes())
        for ws, wf, tech, cmt, ngt, amt, vao in models[name]:
            prog["ws"].value = ws; prog["wf"].value = wf; prog["masked"].value = 1.0 if tech.startswith("ALPHA") else 0.0
            if ws < 0:
                r = FISH[int(math.floor(-ws - 1 + 0.01))]; prog["fishP"].value = (r[0], r[1], r[2], r[3]); prog["fishQ"].value = (r[4], r[5]); prog["key"].value = kc
            cmt.use(0); amt.use(1); ngt.use(2); vao.render()
    return Image.frombytes("RGB", (Wd, Ht), fbo.read(components=3)).transpose(Image.FLIP_TOP_BOTTOM)
for vw in S["views"]:
    if vw.get("frames"):                                                     # GIF at real time steps
        fr = [frame(vw.get("t0", 0.0) + i / vw.get("fps", 24), vw) for i in range(vw["frames"])]
        fr[0].save(OUT + "_" + vw["name"] + ".gif", save_all=True, append_images=fr[1:], duration=int(1000 / vw.get("fps", 24)), loop=0)
        print("wrote", OUT + "_" + vw["name"] + ".gif")
    else:
        frame(1.0, vw).save(OUT + "_" + vw["name"] + ".png"); print("wrote", OUT + "_" + vw["name"] + ".png")
