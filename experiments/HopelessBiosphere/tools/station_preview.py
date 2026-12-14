#!/usr/bin/env python3
"""station_preview.py (2026-11-04). Preview of the test research facility FROM THE PLAN THE PLUGIN USES: Tests/StationCheck.cs writes
the blocks that Core/Settlement/StationPlan.cs makes (on its 'rough' test ground) to JSON; this draws each block as a box coloured by
its role, on that ground. Boxes, not the game's block models. Saved tool.
usage: python3 station_preview.py <plan.json> <out.png> [title]   (works for StationPlan, TownPlan, TownGen and CityGen JSON)
  env: CONVEYORS=1  colour conveyor pieces (red junction, green straight, blue 90, yellow T) and hide the other blocks of the cut slab
       CUTY=<y>   leave out blocks above cell height y (a cut through the floors, roofs off)
       FOCUS=<x,z,span>  frame a part of the plan (cells) instead of all of it   (2026-11-04, v0.65.0 city)
"""
import sys, json, math, os
import numpy as np, moderngl
from PIL import Image, ImageDraw
d = json.load(open(sys.argv[1])); C = 2.5; O = d["origin_up"]
COL = {"floor": (0.55, 0.57, 0.6), "roof": (0.75, 0.77, 0.8), "wall": (0.82, 0.83, 0.85), "window": (0.45, 0.65, 0.85), "walkway window": (0.45, 0.65, 0.85),
       "walkway floor": (0.55, 0.57, 0.6), "walkway roof": (0.75, 0.77, 0.8), "pillar": (0.35, 0.35, 0.38), "footing": (0.25, 0.25, 0.27), "landing": (0.55, 0.57, 0.6),
       "stairs": (0.95, 0.7, 0.2), "light": (1, 1, 0.6), "bed": (0.3, 0.45, 0.8), "desk": (0.6, 0.4, 0.25), "lockers": (0.5, 0.5, 0.55), "kitchen": (0.9, 0.9, 0.9),
       "couch": (0.6, 0.25, 0.25), "bathroom": (0.85, 0.95, 1), "toilet": (0.95, 0.95, 0.95), "battery": (0.2, 0.7, 0.3), "refill station": (0.8, 0.2, 0.2), "table": (0.6, 0.4, 0.25), "planter": (0.3, 0.6, 0.2), "stair support": (0.25, 0.25, 0.27), "exit door": (0.3, 0.3, 0.35), "greenhouse roof": (0.55, 0.8, 0.9),
       "service layer": (0.75, 0.6, 0.2), "conveyor floor": (0.85, 0.65, 0.2), "air vent": (0.6, 0.9, 1.0), "farm plot": (0.35, 0.65, 0.2), "irrigation": (0.2, 0.5, 0.9),
       "oxygen generator": (0.9, 0.9, 0.95), "ice store": (0.7, 0.85, 1.0), "parts store": (0.5, 0.5, 0.45), "refinery": (0.8, 0.45, 0.2), "assembler": (0.9, 0.6, 0.2),
       "food processor": (0.95, 0.85, 0.5), "medical room": (0.95, 0.3, 0.3), "solar panel": (0.15, 0.2, 0.45), "algae farm": (0.25, 0.55, 0.3), "wind turbine": (0.95, 0.95, 0.95),
       "mast": (0.6, 0.6, 0.62), "mast arm": (0.6, 0.6, 0.62), "antenna": (0.4, 0.4, 0.4), "beacon": (1, 0.6, 0.2), "shower": (0.85, 0.95, 1), "status screen": (0.2, 0.3, 0.4),
       "airlock wall": (0.7, 0.72, 0.75), "airlock floor": (0.55, 0.57, 0.6), "airlock roof": (0.75, 0.77, 0.8), "corridor floor": (0.55, 0.57, 0.6), "corridor roof": (0.75, 0.77, 0.8), "corridor wall": (0.82, 0.83, 0.85), "corridor window": (0.45, 0.65, 0.85), "riser": (0.85, 0.65, 0.2), "core floor": (0.5, 0.52, 0.55), "core wall": (0.7, 0.7, 0.74),
       "lab desk": (0.55, 0.45, 0.35), "walkway wall": (0.78, 0.8, 0.84),
       "hangar door": (0.42, 0.45, 0.5), "ramp": (0.6, 0.6, 0.58), "container": (0.75, 0.55, 0.25), "core stairs": (0.95, 0.7, 0.2)}
GLASS = (0.45, 0.65, 0.85)
def box(x0, y0, z0, x1, y1, z1, c):
    v = np.array([[x0,y0,z0],[x1,y0,z0],[x1,y1,z0],[x0,y1,z0],[x0,y0,z1],[x1,y0,z1],[x1,y1,z1],[x0,y1,z1]], "f4")
    f = [(0,1,2,3,(0,0,-1)),(5,4,7,6,(0,0,1)),(4,0,3,7,(-1,0,0)),(1,5,6,2,(1,0,0)),(3,2,6,7,(0,1,0)),(4,5,1,0,(0,-1,0))]
    out = []
    for a, b, cc, dd, n in f:
        for t in ((a, b, cc), (a, cc, dd)):
            for i in t: out.append(list(v[i]) + list(n) + list(c))
    return out
tris = []
CUT = float(os.environ["CUTY"]) if "CUTY" in os.environ else None
for b in d["blocks"]:
    if CUT is not None and b["y"] > CUT: continue
    c = COL.get(b["r"], COL.get(b["r"].split(" ")[-1], (1, 0, 1)) if not b["r"].startswith("door") else (0.3, 0.3, 0.35)); x0, y0, z0 = (b["x"] - 0.5) * C, b["y"] * C - C / 2 + O, (b["z"] - 0.5) * C
    sx, sz = b["sx"] * C, b["sz"] * C; s = 0.94 if b["r"] in ("light",) else 1.0
    if b["r"] == "solar panel": tris += box(x0, y0, z0, x0 + sx, y0 + 0.2, z0 + sz, c); continue
    if b["s"].startswith("Window") and "Flat" in b["s"]:   # a flat pane: a thin slab on the block's outer face (drawn 0.25 m thick)
        o = {"Left": (0, 0, -1), "Right": (0, 0, 1), "Forward": (1, 0, 0), "Backward": (-1, 0, 0)}.get(b["f"], (0, 0, 0))   # Right face of the block = pane
        t = 0.25; X1, Z1 = x0 + sx, z0 + sz
        if o[0] == 1: tris += box(X1 - t, y0, z0, X1, y0 + C * b["sy"], Z1, GLASS)
        elif o[0] == -1: tris += box(x0, y0, z0, x0 + t, y0 + C * b["sy"], Z1, GLASS)
        elif o[2] == 1: tris += box(x0, y0, Z1 - t, X1, y0 + C * b["sy"], Z1, GLASS)
        else: tris += box(x0, y0, z0, X1, y0 + C * b["sy"], z0 + t, GLASS)
        continue
    if b["r"] == "ramp" and b["s"].startswith("LargeBlockArmorSlope2"):   # half-height wedge as 2 steps, high at its Front
        hi = 1.0 if "Base" in b["s"] else 0.5; lo = hi - 0.5; f = b["f"]
        for i in range(2):
            h = C * (lo + (hi - lo) * ((i + 1) / 2 if f == "Backward" else (2 - i) / 2)); za = z0 + i * sz / 2; tris += box(x0, y0, za, x0 + sx, y0 + h, za + sz / 2, c)
        continue
    if b["r"] == "pillar": tris += box(x0 + 0.9, y0, z0 + 0.9, x0 + C - 0.9, y0 + C, z0 + C - 0.9, c); continue
    if b["r"] == "light": tris += box(x0 + 0.9, y0 + C - 0.3, z0 + 0.9, x0 + C - 0.9, y0 + C, z0 + C - 0.9, c); continue
    if b["r"] in ("stairs", "core stairs"):   # a wedge drawn as 4 steps, low at its Front (Front = the direction toward the low end)
        n = 4; f = b["f"]
        for i in range(n):
            if f in ("Right", "Left"):
                lo = (i / n); h = C * ((n - i) / n if f == "Left" else (i + 1) / n); xa = x0 + lo * sx; tris += box(xa, y0, z0, xa + sx / n, y0 + h, z0 + sz, c)
            else:
                lo = (i / n); h = C * ((n - i) / n if f == "Forward" else (i + 1) / n)
                h = C * ((i + 1) / n if f == "Forward" else (n - i) / n); za = z0 + lo * sz; tris += box(x0, y0, za, x0 + sx, y0 + h, za + sz / n, c)
        continue
    # furniture at its working height (2026-11-04, so seated and lying people show): mattress 0.45 m, desk top 0.75 m, toilet seat 0.40 m
    if os.environ.get("CONVEYORS") and (b["s"].startswith("ConveyorTube") or b["s"] == "LargeBlockConveyor"):   # 2026-11-04: pieces by kind
        k = b["s"]; c = (0.85, 0.15, 0.15) if k == "LargeBlockConveyor" else (0.95, 0.8, 0.1) if k.endswith("T") else (0.2, 0.4, 0.95) if "Curved" in k else (0.2, 0.75, 0.25)
        tris += box(x0, y0, z0, x0 + sx, y0 + C, z0 + sz, c); continue
    elif os.environ.get("CONVEYORS") and CUT is not None and b["y"] == CUT and "floor" in b["r"]: continue   # the slab's own floor blocks hidden: the network shows
    FH = {"bed": 0.45, "desk": 0.75, "table": 0.75, "lab desk": 0.75, "toilet": 0.40}
    h = FH[b["r"]] if b["r"] in FH else 0.6 * C if b["r"] in ("kitchen", "couch", "farm plot") else b.get("sy", 1) * C
    tris += box(x0, y0, z0, x0 + sx, y0 + h, z0 + sz, c)
g = {(x, z): h for x, z, h in d["ground"]}
for (x, z), h in g.items():
    if (x + 1, z) in g and (x, z + 1) in g and (x + 1, z + 1) in g:
        p = [(x, z), (x + 1, z), (x + 1, z + 1), (x, z + 1)]; P = [np.array([px * C, g[(px, pz)], pz * C]) for px, pz in p]
        n = np.cross(P[3] - P[0], P[1] - P[0]); n /= np.linalg.norm(n); col = (0.33, 0.45, 0.25)
        for t in ((0, 1, 2), (0, 2, 3)):
            for i in t: tris.append(list(P[i]) + list(n) + list(col))
data = np.array(tris, "f4"); W, H = 1600, 900
ctx = moderngl.create_standalone_context(backend="egl"); fbo = ctx.framebuffer(ctx.renderbuffer((W, H), 4, samples=4), ctx.depth_renderbuffer((W, H), samples=4))
out = ctx.framebuffer(ctx.renderbuffer((W, H), 4))
prog = ctx.program(vertex_shader="""#version 330
uniform mat4 VP; in vec3 p; in vec3 n; in vec3 c; out vec3 wn; out vec3 col; void main(){ wn=n; col=c; gl_Position=VP*vec4(p,1); }""",
 fragment_shader="""#version 330
in vec3 wn; in vec3 col; out vec4 o; void main(){ vec3 N=normalize(wn); float l=0.35+0.65*abs(dot(N,normalize(vec3(0.4,0.8,0.45)))); o=vec4(col*l,1); }""")
def persp(f, a, nn, fa):
    t = 1 / math.tan(math.radians(f) / 2); return np.array([[t/a,0,0,0],[0,t,0,0],[0,0,(fa+nn)/(nn-fa),2*fa*nn/(nn-fa)],[0,0,-1,0]], "f4")
def look(e, c, u=np.array([0, 1.0, 0])):
    f = c - e; f /= np.linalg.norm(f); s = np.cross(f, u); s /= np.linalg.norm(s); uu = np.cross(s, f); m = np.eye(4, dtype="f4"); m[0,:3], m[1,:3], m[2,:3] = s, uu, -f; m[:3,3] = -m[:3,:3] @ e; return m
xs = [b["x"] for b in d["blocks"]]; zs = [b["z"] for b in d["blocks"]]; cx = (min(xs) + max(xs)) / 2 * C; cz = (min(zs) + max(zs)) / 2 * C; span = (max(xs) - min(xs)) * C
if "FOCUS" in os.environ: fx, fz, fs = [float(v) for v in os.environ["FOCUS"].split(",")]; cx, cz, span = fx * C, fz * C, fs * C
if "FOCUS" in os.environ:   # a steep view down onto the cut (or the roofs)
    ty = O + ((CUT if CUT is not None else 0) * C)
    VP = persp(45, W / H, 0.5, 4000) @ look(np.array([cx - 0.2 * span, ty + 0.85 * span, cz - 0.55 * span]), np.array([cx, ty - 2, cz]))
else:
    VP = persp(45, W / H, 0.5, 4000) @ look(np.array([cx - 0.35 * span, O + 0.35 * span, cz - 0.55 * span]), np.array([cx, O - 4, cz]))   # framed on the plan's extent
prog["VP"].write(VP.T.astype("f4").tobytes())
vb = ctx.buffer(data.tobytes()); va = ctx.vertex_array(prog, [(vb, "3f 3f 3f", "p", "n", "c")])
fbo.use(); ctx.clear(0.62, 0.72, 0.82); ctx.enable(moderngl.DEPTH_TEST); va.render(); ctx.copy_framebuffer(out, fbo)
im = Image.frombytes("RGB", (W, H), out.read(components=3)).transpose(Image.FLIP_TOP_BOTTOM); dr = ImageDraw.Draw(im)
dr.text((10, 10), sys.argv[3] if len(sys.argv) > 3 else "Plan on its rough test ground (boxes by block role, not the game's models). " + d["report"], fill=(0, 0, 0))
im.save(sys.argv[2]); print("wrote", sys.argv[2], len(data) // 3, "triangles")
