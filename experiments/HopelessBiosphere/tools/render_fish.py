# render_fish.py - animated preview of fish built by fish_model.py, swimming with the SAME body-wave function the game shader will use:
#   z(x,t) = L * A(x) * sin(2*pi*(x/lambda - f*t)),  A(x) = a0 + a1*x + a2*x^2   (x = position along the body, 0 snout .. 1 tail tip)
# plus the recoil the fish moves with. Fins (mid-plane sheet, alpha = measured fin mask) bend with the body. Output: GIF frames.
# Wave parameters come from a JSON file (one entry per fish) so every number can carry its citation. (saved tool)
# usage: python3 render_fish.py <scene.json> <out.gif>
#   scene: {"fish": [{"model": "x.npz", "pic": "picture", "L": 0.5, "pos": [x,y,z], "yaw": deg,
#            "wave": {"lambda": 1.0, "f": 2.0, "a": [a0,a1,a2]}}], "cam": [x,y,z], "tgt": [x,y,z], "fov": 40, "frames": 24, "fps": 24,
#            "size": [640, 360], "bg": [r,g,b], "fog": 12}
import sys, json, math, numpy as np, moderngl, cv2
from PIL import Image
sys.path.insert(0, __import__("os").path.dirname(__file__)); import fish_silhouette as fs
S = json.load(open(sys.argv[1])); OUT = sys.argv[2]
W, H = S.get("size", [640, 360]); ctx = moderngl.create_standalone_context(backend="egl")
fbo = ctx.framebuffer(ctx.renderbuffer((W, H), 4, samples=4), ctx.depth_renderbuffer((W, H), samples=4))
res = ctx.framebuffer(ctx.renderbuffer((W, H), 4))
VS = """
#version 330
uniform mat4 VP; uniform mat4 M; uniform float Lb, lam, f, t, a0, a1, a2, sheet;
in vec3 p; in vec2 uv; out vec2 vuv; out vec3 wn; out vec3 wp;
float A(float x){ return a0 + a1*x + a2*x*x; }
float Z(float x){ return A(x) * sin(6.2831853*(x/lam - f*t)); }
void main(){
  float x = clamp(p.x, 0.0, 1.0);
  float z = Z(x);                                   // lateral body wave, in body lengths
  float dz = (Z(x + 0.01) - Z(x - 0.01)) / 0.02;    // local slope of the midline
  vec3 q = vec3(p.x, p.y, p.z + z);
  // keep the body length: move the section back along the bent midline (small-slope form) and turn the section with the slope
  vec3 n0 = (sheet > 0.5) ? vec3(0,0,1) : normalize(vec3(0.0, p.y, p.z) + vec3(0,0,1e-4));
  vec3 n = normalize(vec3(n0.x - dz*n0.z, n0.y, n0.z));
  vec4 w = M * vec4(q * Lb, 1.0); wp = w.xyz; wn = mat3(M) * n; vuv = uv; gl_Position = VP * w; }"""
FS = """
#version 330
uniform sampler2D tex, alpha; uniform float sheet; uniform vec3 cam, bg; uniform float fogd;
in vec2 vuv; in vec3 wn; in vec3 wp; out vec4 o;
void main(){
  vec2 tc = vec2(vuv.x, 1.0 - vuv.y);
  if (sheet > 0.5 && texture(alpha, tc).r < 0.5) discard;
  vec3 c = texture(tex, tc).rgb; vec3 N = normalize(wn); vec3 V = normalize(cam - wp); if (dot(N, V) < 0.0) N = -N;
  vec3 Ls = normalize(vec3(0.2, 1.0, 0.3)); float d = 0.35 + 0.65 * max(dot(N, Ls), 0.0);
  vec3 lit = c * d * vec3(0.85, 0.97, 1.0);
  float k = exp(-length(wp - cam) / fogd); o = vec4(mix(bg, lit, k), 1.0); }"""
prog = ctx.program(vertex_shader=VS, fragment_shader=FS)
def persp(fv, a, n, fa):
    q = 1 / math.tan(math.radians(fv) / 2); return np.array([[q / a, 0, 0, 0], [0, q, 0, 0], [0, 0, (fa + n) / (n - fa), 2 * fa * n / (n - fa)], [0, 0, -1, 0]], "f4")
def look(e, c, u):
    fw = c - e; fw /= np.linalg.norm(fw); s = np.cross(fw, u); s /= np.linalg.norm(s); uu = np.cross(s, fw)
    m = np.eye(4, dtype="f4"); m[0, :3], m[1, :3], m[2, :3] = s, uu, -fw; m[:3, 3] = -m[:3, :3] @ e; return m
fish = []
for F in S["fish"]:
    z = np.load(F["model"]); meta = json.loads(str(z["meta"]))
    im = fs.load(F["pic"])[meta["yA"]:meta["yB"] + 1, meta["x0"]:meta["x0"] + meta["L"]]
    fin_mask = cv2.imread(F["model"].replace(".npz", "") + "_fins.png", 0)
    fm = fin_mask[meta["yA"]:meta["yB"] + 1, meta["x0"]:meta["x0"] + meta["L"]] if fin_mask is not None else np.zeros(im.shape[:2], np.uint8)
    tx = ctx.texture((im.shape[1], im.shape[0]), 3, cv2.cvtColor(im, cv2.COLOR_BGR2RGB).tobytes()); tx.build_mipmaps()
    ta = ctx.texture((fm.shape[1], fm.shape[0]), 1, np.ascontiguousarray(fm).tobytes())
    def vao(P, UV, I): return ctx.vertex_array(prog, [(ctx.buffer(np.hstack([P, UV]).astype("f4").tobytes()), "3f 2f", "p", "uv")], ctx.buffer(I.astype("i4").tobytes()))
    fish.append((F, vao(z["bP"], z["bUV"], z["bI"]), vao(z["fP"], z["fUV"], z["fI"]), tx, ta))
cam, tgt = np.array(S["cam"], float), np.array(S["tgt"], float); bg = tuple(S.get("bg", [0.06, 0.25, 0.32]))
VP = persp(S.get("fov", 40), W / H, 0.05, 200) @ look(cam, tgt, np.array([0, 1.0, 0]))
frames = []; n = S.get("frames", 24); fps = S.get("fps", 24)
for k in range(n):
    t = k / fps; fbo.use(); ctx.clear(*bg); ctx.enable(moderngl.DEPTH_TEST); ctx.disable(moderngl.CULL_FACE)
    prog["VP"].write(VP.T.tobytes()); prog["cam"].value = tuple(cam); prog["bg"].value = bg; prog["fogd"].value = S.get("fog", 12.0)
    for F, bv, fv, tx, ta in fish:
        wv = F["wave"]; yaw = math.radians(F.get("yaw", 0)); c, s_ = math.cos(yaw), math.sin(yaw)
        sp = F.get("speed_bl", 0.0) * F["L"]; px = np.array(F["pos"], float) + np.array([-c, 0, s_]) * sp * t   # swims nose-first (-x)
        M = np.array([[-c, 0, s_, px[0]], [0, 1, 0, px[1]], [-s_, 0, -c, px[2]], [0, 0, 0, 1]], "f4")          # body +x is tail, so flip
        prog["M"].write(M.T.tobytes()); prog["Lb"].value = F["L"]; prog["lam"].value = wv["lambda"]; prog["f"].value = wv["f"]; prog["t"].value = t
        prog["a0"].value, prog["a1"].value, prog["a2"].value = wv["a"]
        tx.use(0); ta.use(1); prog["tex"].value = 0; prog["alpha"].value = 1
        prog["sheet"].value = 0.0; bv.render(); prog["sheet"].value = 1.0; fv.render()
    ctx.copy_framebuffer(res, fbo)
    frames.append(Image.frombytes("RGBA", (W, H), res.read(components=4)).transpose(Image.FLIP_TOP_BOTTOM).convert("RGB"))
frames[0].save(OUT, save_all=True, append_images=frames[1:], duration=int(1000 / fps), loop=0)
print("wrote", OUT, n, "frames")
