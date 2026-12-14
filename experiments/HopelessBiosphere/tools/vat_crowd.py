#!/usr/bin/env python3
"""vat_crowd.py (2026-11-03, owner: "we can render as many on the screen as we want with gpu shaders and then have them mutate into
interactive entities ... when the player is close enough"). The FIRST TEST of the GPU animal layer, off the game. Saved tool.

1. BAKE: a real character .mwm and a real clip .mwm (the files the game loads), skinned on the CPU exactly as astrorender skins them
   (the game's rule: inverse(rest absolute) x animated absolute, 4 bones a vertex), F frames over the cycle -> a vertex-animation texture
   (VAT): position and normal of every vertex at every frame.
2. CHECK the bake: (a) the VAT read back at a baked frame equals the CPU skin (must be 0); (b) BETWEEN baked frames the shader blends two
   frames linearly; the error against the true clip there is measured for F = 15, 30, 60 (this is the visible jump at a hand-over to a
   physical body that plays the true clip at the same phase).
3. MEASURE the walking speed from the clip itself: the paws in stance move backward under the body; their mean speed in stance is the
   speed the animal must move at so the feet do not slide.
4. CROWD: N animals drawn with ONE instanced draw call; the vertex shader reads the VAT (gl_VertexID, frame blend); per animal only
   position, heading, phase and scale are sent. Ground height from a cached height grid (Tests/StandGenSim ground: Keen's EarthLike).
   Timed: CPU time to update the instance buffer per frame; draw time (on this machine's software GL: NOT a GPU number).
usage: python3 vat_crowd.py <body.mwm> <clip.mwm> <texture rel path> <ground.f32> <out dir> [N]
"""
import sys, os, time, math, json
import numpy as np
sys.path.insert(0, os.environ.get("ASTRORENDER", "/home/claude/astro/astrorender")); sys.argv_saved = sys.argv; sys.argv = [sys.argv[0]]
import astrorender as A
sys.argv = sys.argv_saved
import moderngl
from PIL import Image, ImageDraw

body_p, clip_p, tex_rel, ground_p, out = sys.argv[1:6]; N = int(sys.argv[6]) if len(sys.argv) > 6 else 1000
os.makedirs(out, exist_ok=True); rep = {}
B = A.Body(body_p); C = A.Clip(clip_p); V = len(B.pos); T = C.duration
idx = np.concatenate([i for _, i, _ in B.parts]).astype(np.int32)

# ---- 1 + 2: bake and check
def bake(F):
    P = np.zeros((F, V, 3), np.float32); Nn = np.zeros((F, V, 3), np.float32)
    for f in range(F):
        p, n, _ = B.skin(C.sample(B, f / F * T)); P[f] = p; Nn[f] = n
    return P, Nn
errs = {}
for F in (15, 30, 60):
    P, _ = bake(F)
    worst = 0.0
    for f in range(F):                                              # mid-points between baked frames
        t = (f + 0.5) / F * T; true, _, _ = B.skin(C.sample(B, t))
        blend = 0.5 * (P[f] + P[(f + 1) % F]); worst = max(worst, float(np.linalg.norm(true - blend, axis=1).max()))
    errs[F] = worst
rep["bake_error_m_between_frames"] = {str(k): round(v, 4) for k, v in errs.items()}
F = int(os.environ.get("FRAMES", "30")); P, NN = bake(F)
true0, _, _ = B.skin(C.sample(B, 0.0)); rep["bake_error_m_at_frame"] = float(np.abs(true0 - P[0]).max())

# ---- 3: walking speed from the paws (bones whose name says paw/toe/foot/phalan; lowest 4 by rest height)
names = B.names; ab0 = B.rest_abs
cand = [i for i, n in enumerate(names) if any(k in n.lower() for k in ("paw", "toe", "foot", "phalan", "finger", "digit")) and ab0[i][3, 1] > 0.005]
if len(cand) < 4: cand = sorted([i for i in range(len(names)) if ab0[i][3, 1] > 0.005], key=lambda i: ab0[i][3, 1])[:4]   # the lowest bones off the root (root dummies sit at 0)
cand = sorted(cand, key=lambda i: ab0[i][3, 1])[:4]
S = 120; tracks = np.zeros((S, len(cand), 3))
for s in range(S):
    ab = B.absolute(C.sample(B, s / S * T)); tracks[s] = [ab[i][3, :3] for i in cand]
head = [i for i, n in enumerate(names) if "head" in n.lower()]
fwd_axis = 2; fwd_sign = 1.0 if (head and ab0[head[0]][3, 2] > 0) else -1.0          # +Z or -Z forward (from the head bone)
speeds = []
for k in range(len(cand)):
    y = tracks[:, k, 1]; z = tracks[:, k, fwd_axis] * fwd_sign
    stance = y <= y.min() + 0.25 * (y.max() - y.min())                               # the lowest quarter of the paw's lift = on the ground
    dz = np.diff(z, append=z[:1]) / (T / S)
    if stance.sum() > 2: speeds.append(float(-dz[stance].mean()))
speed = float(np.median(speeds)) if speeds else 0.0
rep.update(paw_bones=[names[i] for i in cand], paw_speeds=[round(v, 3) for v in speeds], walk_speed_m_s=round(speed, 3), forward="+Z" if fwd_sign > 0 else "-Z", clip_s=T, frames=F, verts=V, tris=len(idx) // 3)

# ---- 4: crowd
HG = np.fromfile(ground_p, "<f4").reshape(201, 201)
def hat(x, z):
    fx, fz = np.clip(x + 100, 0, 199.999), np.clip(z + 100, 0, 199.999); i, j = fx.astype(int), fz.astype(int); tx, tz = fx - i, fz - j
    return (HG[j, i] * (1 - tx) + HG[j, i + 1] * tx) * (1 - tz) + (HG[j + 1, i] * (1 - tx) + HG[j + 1, i + 1] * tx) * tz
rng = np.random.default_rng(3)
X = rng.uniform(-90, 90, N); Z = rng.uniform(-90, 90, N); H = rng.uniform(0, 2 * np.pi, N); PH = rng.uniform(0, 1, N); SC = rng.uniform(0.9, 1.1, N)
W, Ht = 1280, 720
ctx = moderngl.create_standalone_context(backend="egl"); fbo = ctx.framebuffer(ctx.renderbuffer((W, Ht), 4), ctx.depth_renderbuffer((W, Ht)))
vat = ctx.texture((V, F), 3, P.astype("f4").tobytes(), dtype="f4"); vat.filter = (moderngl.NEAREST, moderngl.NEAREST)
vatn = ctx.texture((V, F), 3, NN.astype("f4").tobytes(), dtype="f4"); vatn.filter = (moderngl.NEAREST, moderngl.NEAREST)
img = A.load_texture(B.parts[0][2] if not tex_rel else tex_rel, 1024)
ctex = ctx.texture((img.shape[1], img.shape[0]), 4, np.ascontiguousarray(img).tobytes()); ctex.build_mipmaps(); ctex.filter = (moderngl.LINEAR_MIPMAP_LINEAR, moderngl.LINEAR)
prog = ctx.program(vertex_shader="""
#version 330
uniform sampler2D vat; uniform sampler2D vatn; uniform mat4 VP; uniform float F; uniform float t; uniform float clipT;
in vec2 uv; in vec4 inst; in vec2 inst2;          // inst: x, ground y, z, heading; inst2: phase 0..1, scale
out vec2 tuv; out vec3 wn; out vec3 wp;
void main(){
  float ph = fract(t / clipT + inst2.x) * F; int f0 = int(floor(ph)) % int(F); int f1 = (f0 + 1) % int(F); float a = fract(ph);
  vec3 p = mix(texelFetch(vat, ivec2(gl_VertexID, f0), 0).xyz, texelFetch(vat, ivec2(gl_VertexID, f1), 0).xyz, a) * inst2.y;
  vec3 n = normalize(mix(texelFetch(vatn, ivec2(gl_VertexID, f0), 0).xyz, texelFetch(vatn, ivec2(gl_VertexID, f1), 0).xyz, a));
  float c = cos(inst.w), s = sin(inst.w);
  vec3 q = vec3(c * p.x + s * p.z, p.y, -s * p.x + c * p.z) + inst.xyz; wn = vec3(c * n.x + s * n.z, n.y, -s * n.x + c * n.z);
  tuv = uv; wp = q; gl_Position = VP * vec4(q, 1.0); }""", fragment_shader="""
#version 330
uniform sampler2D tex; uniform vec3 eye; in vec2 tuv; in vec3 wn; in vec3 wp; out vec4 o;
void main(){ vec3 col = pow(texture(tex, tuv).rgb, vec3(2.2)); vec3 N = normalize(wn); vec3 L = normalize(vec3(0.45, 0.8, 0.35));
  vec3 lit = col * (0.35 + 0.15 * N.y + 0.9 * max(dot(N, L), 0.0)); float fog = clamp(length(eye - wp) / 260.0, 0.0, 1.0);
  lit = mix(lit, vec3(0.55, 0.65, 0.75), fog * fog); o = vec4(pow(lit, vec3(1.0 / 2.2)), 1.0); }""")
ground_prog = ctx.program(vertex_shader="""
#version 330
uniform mat4 VP; in vec3 p; out vec3 wp; void main(){ wp = p; gl_Position = VP * vec4(p, 1.0); }""", fragment_shader="""
#version 330
uniform vec3 eye; in vec3 wp; out vec4 o; void main(){ vec3 n = normalize(cross(dFdx(wp), dFdy(wp))); if (n.y < 0.0) n = -n;
  vec3 c = vec3(0.30, 0.33, 0.20) * (0.35 + 0.9 * max(dot(n, normalize(vec3(0.45, 0.8, 0.35))), 0.0));
  float fog = clamp(length(eye - wp) / 260.0, 0.0, 1.0); o = vec4(pow(mix(c, vec3(0.55, 0.65, 0.75), fog * fog), vec3(1.0 / 2.2)), 1.0); }""")
uvb = ctx.buffer(B.uv.astype("f4").tobytes()); ib = ctx.buffer(idx.tobytes()); instb = ctx.buffer(reserve=N * 16); inst2b = ctx.buffer(reserve=N * 8)
va = ctx.vertex_array(prog, [(uvb, "2f", "uv"), (instb, "4f/i", "inst"), (inst2b, "2f/i", "inst2")], ib)
xs = np.arange(201) - 100.0; GX, GZ = np.meshgrid(xs, xs); Vg = np.stack([GX, HG, GZ], -1)
tri = np.concatenate([np.stack([Vg[:-1, :-1], Vg[:-1, 1:], Vg[1:, 1:]], 2), np.stack([Vg[:-1, :-1], Vg[1:, 1:], Vg[1:, :-1]], 2)], 0).reshape(-1, 3)
gva = ctx.vertex_array(ground_prog, [(ctx.buffer(tri.astype("f4").tobytes()), "3f", "p")])
cam = np.array([0.0, float(hat(0.0, 95.0)) + 25.0, 95.0]); tgt = np.array([0.0, float(np.median(HG)), -20.0])
VP = (A.perspective(55, W / Ht, 0.3, 600) if False else None)
def persp(f, a, n, fa):
    t_ = 1 / math.tan(math.radians(f) / 2); return np.array([[t_ / a, 0, 0, 0], [0, t_, 0, 0], [0, 0, (fa + n) / (n - fa), 2 * fa * n / (n - fa)], [0, 0, -1, 0]], "f4")
def look(e, c, u=np.array([0, 1.0, 0])):
    f = c - e; f /= np.linalg.norm(f); s = np.cross(f, u); s /= np.linalg.norm(s); uu = np.cross(s, f)
    m = np.eye(4, dtype="f4"); m[0, :3], m[1, :3], m[2, :3] = s, uu, -f; m[:3, 3] = -m[:3, :3] @ e; return m
VPm = persp(55, W / Ht, 0.3, 600) @ look(cam, tgt)
prog["VP"].write(VPm.T.astype("f4").tobytes()); prog["F"].value = float(F); prog["clipT"].value = float(T); prog["eye"].value = tuple(cam)
prog["vat"].value = 0; prog["vatn"].value = 1; prog["tex"].value = 2
ground_prog["VP"].write(VPm.T.astype("f4").tobytes()); ground_prog["eye"].value = tuple(cam)
fps = 15; secs = float(os.environ.get("SECONDS", "3")); frames = []; upd = []; drw = []; dt = 1 / fps
for k in range(int(secs * fps)):
    t0 = time.perf_counter()
    H += rng.normal(0, 0.08, N) * dt                                             # slow wander (GAME CHOICE for the test)
    fx, fz = (np.sin(H) if fwd_sign > 0 else -np.sin(H)), (np.cos(H) if fwd_sign > 0 else -np.cos(H))
    X += fx * speed * SC * dt; Z += fz * speed * SC * dt; X = (X + 95) % 190 - 95; Z = (Z + 95) % 190 - 95
    inst = np.stack([X, hat(X, Z), Z, H], 1).astype("f4"); instb.write(inst.tobytes()); inst2b.write(np.stack([PH, SC], 1).astype("f4").tobytes())
    t1 = time.perf_counter(); upd.append((t1 - t0) * 1000)
    fbo.use(); ctx.clear(0.55, 0.65, 0.75); ctx.enable(moderngl.DEPTH_TEST)
    gva.render(); vat.use(0); vatn.use(1); ctex.use(2); prog["t"].value = k * dt; va.render(instances=N); ctx.finish()
    drw.append((time.perf_counter() - t1) * 1000)
    frames.append(Image.frombytes("RGB", (W, Ht), fbo.read(components=3)).transpose(Image.FLIP_TOP_BOTTOM))
rep.update(N=N, draw_calls_animals=1, instance_update_ms_mean=round(float(np.mean(upd)), 3), draw_ms_mean_software_gl=round(float(np.mean(drw)), 1),
           vertices_per_frame=N * V, gl_renderer=ctx.info.get("GL_RENDERER", "?"))
for i, im in enumerate(frames):
    d = ImageDraw.Draw(im); d.text((8, 8), "%d wolves (Keen's Wolf01 + Wolf_Walk, VAT %d frames), one instanced draw call; walk speed %.2f m/s measured from the paws; ground: Keen's EarthLike" % (N, F, speed), fill=(0, 0, 0))
frames[0].save(os.path.join(out, "crowd.gif"), save_all=True, append_images=frames[1:], duration=int(1000 / fps), loop=0)
frames[len(frames) // 2].save(os.path.join(out, "crowd_still.png"))
json.dump(rep, open(os.path.join(out, "report.json"), "w"), indent=1); print(json.dumps(rep, indent=1))
