#!/usr/bin/env python3
"""people_scene.py (2026-11-04, v0.67.0). A still of the city's residents FROM THE REAL CODE: tools/PeopleScene.cs runs CityGen, Nav,
Residents (GOAP) and Poses.Of (the poses Game/People.cs draws) to a clock time; this draws the blocks with tools/station_preview.py's own
box code (its source is run here: one definition of the scene) and each resident as the SHIPPED crowd model (Mod/Models/HS_Crowd_<clip>.mwm)
posed from the SHIPPED VAT (Mod/Models/HS_Crowd.vat, LOD0 block, frame from the resident's phase), placed and turned as the game does.
Saved tool.  usage: python3 people_scene.py <scene.json> <mod dir> <out.png> <building id> [title]
  the view: one floor of that building cut open (the floor with the most residents in it), seen from above at a slant."""
import sys, os, json, math, struct
import numpy as np
sys.path.insert(0, os.environ.get("ASTRORENDER", "/home/claude/astro/astrorender")); sv = sys.argv; sys.argv = [sv[0]]
import astrorender as A
sys.argv = sv
import moderngl
from PIL import Image, ImageDraw
scene, mod, outp, bid = sys.argv[1], sys.argv[2], sys.argv[3], int(sys.argv[4])
d = json.load(open(scene)); C = 2.5; O = d["origin_up"]
B = [b for b in d["buildings"] if b[0] == bid][0]; _, kind, X0, Z0, Wd, Dd, floors = B
inb = [p for p in d["people"] if X0 - 0.5 <= p[1] / C <= X0 + Wd - 0.5 and Z0 - 0.5 <= p[3] / C <= Z0 + Dd - 0.5]
fy = {}
for p in inb: k = int(math.floor(p[2] / C + 0.5)); fy[k] = fy.get(k, 0) + 1
floor = max(fy, key=fy.get) if fy else 1
CUT = floor   # a story is a slab and one room cell: keep the room cell, leave out the next slab
# the blocks: station_preview.py's own code (COL, box, the block and ground loops)
src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "station_preview.py")).read()
a0 = src.index("COL = {"); a1 = src.index("data = np.array")
env = {"np": np, "math": math, "os": os, "d": d, "C": C, "O": O}; os.environ["CUTY"] = str(CUT)
d = dict(d); d["blocks"] = [b for b in d["blocks"] if b["r"] != "light"]; env["d"] = d   # lights hang in the room cell and hide the people
exec(src[a0:a1], env); tris = env["tris"]
# keep only this building's blocks and the ground near it (the rest hides the cut)
data = np.array(tris, "f4").reshape(-1, 9)
cx, cz = (X0 + Wd / 2 - 0.5) * C, (Z0 + Dd / 2 - 0.5) * C; span = max(Wd, Dd) * C + 8
W, H = 1600, 900
ctx = moderngl.create_standalone_context(backend="egl")
fbo = ctx.framebuffer(ctx.renderbuffer((W, H), 4, samples=4), ctx.depth_renderbuffer((W, H), samples=4)); out = ctx.framebuffer(ctx.renderbuffer((W, H), 4))
pbox = ctx.program(vertex_shader="""#version 330
uniform mat4 VP; in vec3 p; in vec3 n; in vec3 c; out vec3 wn; out vec3 col; void main(){ wn=n; col=c; gl_Position=VP*vec4(p,1); }""",
 fragment_shader="""#version 330
in vec3 wn; in vec3 col; out vec4 o; void main(){ vec3 N=normalize(wn); float l=0.35+0.65*abs(dot(N,normalize(vec3(0.4,0.8,0.45)))); o=vec4(col*l,1); }""")
pman = ctx.program(vertex_shader="""#version 330
uniform mat4 VP; in vec3 p; in vec3 n; in vec2 uv; out vec3 wn; out vec2 tuv; void main(){ wn=n; tuv=uv; gl_Position=VP*vec4(p,1); }""",
 fragment_shader="""#version 330
uniform sampler2D tex; in vec3 wn; in vec2 tuv; out vec4 o;
void main(){ vec3 c=pow(texture(tex,tuv).rgb,vec3(2.2)); vec3 N=normalize(wn); vec3 l=c*(0.35+0.15*N.y+0.9*max(dot(N,normalize(vec3(0.4,0.8,0.45))),0.0)); o=vec4(pow(l,vec3(1.0/2.2)),1); }""")
def persp(f, a, nn, fa):
    t = 1 / math.tan(math.radians(f) / 2); return np.array([[t/a,0,0,0],[0,t,0,0],[0,0,(fa+nn)/(nn-fa),2*fa*nn/(nn-fa)],[0,0,-1,0]], "f4")
def look(e, c, u=np.array([0, 1.0, 0])):
    f = c - e; f /= np.linalg.norm(f); s = np.cross(f, u); s /= np.linalg.norm(s); uu = np.cross(s, f); m = np.eye(4, dtype="f4"); m[0,:3], m[1,:3], m[2,:3] = s, uu, -f; m[:3,3] = -m[:3,:3] @ e; return m
ty = O + floor * C - C / 2
VP = persp(40, W / H, 0.3, 2000) @ look(np.array([cx - 0.25 * span, ty + 0.75 * span, cz - 0.6 * span]), np.array([cx, ty, cz]))
pbox["VP"].write(VP.T.astype("f4").tobytes()); pman["VP"].write(VP.T.astype("f4").tobytes())
fbo.use(); ctx.clear(0.62, 0.72, 0.82); ctx.enable(moderngl.DEPTH_TEST)
vb = ctx.buffer(data.tobytes()); ctx.vertex_array(pbox, [(vb, "3f 3f 3f", "p", "n", "c")]).render()
# the people: the shipped VAT, the game's frame rule (phase -> frame), the instance matrix of Game/People.cs (model -Z = facing, +Y = up)
raw = open(os.path.join(mod, "Models", "HS_Crowd.vat"), "rb").read()
VW, VH, F, nb = struct.unpack_from("<iiii", raw, 8); blocks = {struct.unpack_from("<iiii", raw, 24 + 16 * i)[0]: struct.unpack_from("<iiii", raw, 24 + 16 * i) for i in range(nb)}
vat = np.frombuffer(raw, np.float16, offset=24 + 16 * nb).reshape(VH, VW, 4)
CL = ["PersonWalk", "PersonIdle", "PersonSit", "PersonLie", "PersonSeat", "PersonCrouch"]; models = {}; texs = {}
def tex_of(t):
    if t not in texs:
        img = A.load_texture(t, 1024); tx = ctx.texture((img.shape[1], img.shape[0]), 4, np.ascontiguousarray(img).tobytes()); tx.build_mipmaps(); texs[t] = tx
    return texs[t]
shown = 0; counts = {}
for clip, X, Y, Z, fx, fz, ph, doing, home in d["people"]:
    if int(math.floor(Y / C + 0.5)) != floor or not (X0 - 1 <= X / C <= X0 + Wd and Z0 - 1 <= Z / C <= Z0 + Dd): continue
    if clip not in models: models[clip] = A.Body(os.path.join(mod, "Models", "HS_Crowd_%s.mwm" % CL[clip]))
    Bm = models[clip]; code, col, row, cnt = blocks[28 + 4 * clip]; f = int(ph * F) % F
    P = vat[row + f, col:col + cnt, :3].astype(np.float32); N = vat[row + F + f, col:col + cnt, :3].astype(np.float32)
    fwd = np.array([fx, 0, fz], np.float32); up = np.array([0, 1, 0], np.float32); right = np.cross(fwd, up)
    M = np.stack([right, up, -fwd])                     # rows: model x, y, z in the scene
    Pw = P @ M + np.array([X, Y + O, Z], np.float32); Nw = N @ M
    vbp = ctx.buffer(np.concatenate([Pw, Nw, np.array(Bm.uv, np.float32)], 1).astype("f4").tobytes())
    for _, I, t in Bm.parts:
        if len(I) == 0: continue
        ib = ctx.buffer(np.asarray(I, np.int32).tobytes()); va = ctx.vertex_array(pman, [(vbp, "3f 3f 2f", "p", "n", "uv")], ib); tex_of(t).use(0); va.render(); va.release(); ib.release()
    vbp.release(); shown += 1; counts[doing] = counts.get(doing, 0) + 1
ctx.copy_framebuffer(out, fbo)
im = Image.frombytes("RGB", (W, H), out.read(components=3)).transpose(Image.FLIP_TOP_BOTTOM); dr = ImageDraw.Draw(im)
clk = d["clock"]; tm = int(round(clk * 60)); hh = (tm // 60) % 24; mm = tm % 60
dr.text((10, 10), (sys.argv[5] + "  " if len(sys.argv) > 5 else "") + "%s %d, floor cut at cell %d; day %d %02d:%02d; %d residents shown: %s" % (kind, bid, floor, tm // 1440, hh, mm, shown, ", ".join("%s %d" % kv for kv in sorted(counts.items()))), fill=(0, 0, 0))
dr.text((10, 26), "From the real code: CityGen + Nav + Residents (GOAP) + Poses.Of; people = shipped HS_Crowd_*.mwm posed by the shipped HS_Crowd.vat. Blocks are boxes by role.", fill=(0, 0, 0))
im.save(outp); print("wrote", outp, shown, "people on floor", floor, counts)
