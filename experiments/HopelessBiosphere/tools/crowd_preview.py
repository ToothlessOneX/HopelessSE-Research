#!/usr/bin/env python3
"""crowd_preview.py (2026-11-03). Preview of the GPU crowd FROM THE SHIPPED FILES: the built HS_Crowd_<name>*.mwm (their own index
buffers and UVs) and HS_Crowd.vat (fp16), read with the same rule as the game's vertex shader branch (Game/FishShader.cs CrowdBranch):
block = HS_VatB[code]; vertex v reads column block.col + v; frame rows block.row + f (positions) and + F + f (normals); two frames
blended by the fractional phase. All LODs drawn side by side, walking in place. Saved tool.
usage: python3 crowd_preview.py <mod dir> <name> <out.gif> [seconds]
"""
import sys, os, struct, math
import numpy as np
# 2026-11-05: astrorender caches converted textures by FILE NAME only (~/.cache/astrorender): a rebuilt coat was drawn with the old
# texture on the new UVs (blotches). The crowd preview uses its own fresh cache every run.
import tempfile; os.environ["ASTRO_CACHE"] = tempfile.mkdtemp(prefix="crowd_preview_tex_")
sys.path.insert(0, os.environ.get("ASTRORENDER", "/home/claude/astro/astrorender")); sv = sys.argv; sys.argv = [sv[0]]
import astrorender as A
sys.argv = sv
import moderngl
from PIL import Image, ImageDraw
mod, name, outp = sys.argv[1:4]; secs = float(sys.argv[4]) if len(sys.argv) > 4 else 2.0
raw = open(os.path.join(mod, "Models", "HS_Crowd.vat"), "rb").read()
W, H, F, n = struct.unpack_from("<iiii", raw, 8); blocks = [struct.unpack_from("<iiii", raw, 24 + 16 * i) for i in range(n)]
vat = np.frombuffer(raw, np.float16, offset=24 + 16 * n).reshape(H, W, 4).astype(np.float32)
models = []
SPECIES = {"Wolf": 0, "Deer": 1, "Coyote": 2, "WolfRun": 3, "WolfIdle": 4, "CoyoteRun": 5, "CoyoteIdle": 6,
           "PersonWalk": 7, "PersonIdle": 8, "PersonSit": 9, "PersonLie": 10, "PersonSeat": 11, "PersonCrouch": 12,
           "Cottontail": 13, "CottontailRun": 14, "CottontailIdle": 15,
           "SnowshoeHare": 16, "SnowshoeHareRun": 17, "SnowshoeHareIdle": 18,
           "Moose": 19, "MooseRun": 20, "MooseIdle": 21,
           "Caribou": 22, "CaribouRun": 23, "CaribouIdle": 24,
           "ArcticFox": 25, "ArcticFoxRun": 26, "ArcticFoxIdle": 27,
           "Lemming": 28, "LemmingRun": 29, "LemmingIdle": 30,
           "RooseveltElk": 31, "RooseveltElkRun": 32, "RooseveltElkIdle": 33,
           "BlackBear": 34, "BlackBearRun": 35, "BlackBearIdle": 36, "DouglasSquirrel": 37, "DouglasSquirrelRun": 38, "DouglasSquirrelIdle": 39,
           "Peccary": 40, "PeccaryRun": 41, "PeccaryIdle": 42, "Ocelot": 43, "OcelotRun": 44, "OcelotIdle": 45, "Agouti": 46, "AgoutiRun": 47, "AgoutiIdle": 48,
           "Impala": 49, "ImpalaRun": 50, "ImpalaIdle": 51, "Hyena": 52, "HyenaRun": 53, "HyenaIdle": 54, "CapeHare": 55, "CapeHareRun": 56, "CapeHareIdle": 57,
           "MuleDeer": 58, "MuleDeerRun": 59, "MuleDeerIdle": 60, "KitFox": 61, "KitFoxRun": 62, "KitFoxIdle": 63, "Jackrabbit": 64, "JackrabbitRun": 65, "JackrabbitIdle": 66,
           "Pronghorn": 67, "PronghornRun": 68, "PronghornIdle": 69, "PrairieDog": 70, "PrairieDogRun": 71, "PrairieDogIdle": 72, "GrayFox": 73, "GrayFoxRun": 74, "GrayFoxIdle": 75, "GroundSquirrel": 76, "GroundSquirrelRun": 77, "GroundSquirrelIdle": 78}   # VAT block code = species * 4 + LOD (Game/Crowd.cs Clip)
for code, col, row, cnt in blocks:
    if code // 4 != SPECIES[name]: continue
    suf = "" if code % 4 == 0 else "_LOD%d" % (code % 4)
    B = A.Body(os.path.join(mod, "Models", "HS_Crowd_%s%s.mwm" % (name, suf)))
    idx = [(np.asarray(i, np.int32), t) for _, i, t in B.parts if len(i)]; models.append((code, col, row, cnt, B, idx))   # each part with its own texture
    assert len(B.pos) == cnt, "vertex count of %s (%d) is not the VAT block's (%d)" % (suf, len(B.pos), cnt)
Wd, Ht = 1280, 480
ctx = moderngl.create_standalone_context(backend="egl"); fbo = ctx.framebuffer(ctx.renderbuffer((Wd, Ht), 4), ctx.depth_renderbuffer((Wd, Ht)))
texs = {}
def tex_of(t):
    if t not in texs:
        img = A.load_texture(t, 1024); tx = ctx.texture((img.shape[1], img.shape[0]), 4, np.ascontiguousarray(img).tobytes()); tx.build_mipmaps(); texs[t] = tx
    return texs[t]
prog = ctx.program(vertex_shader="""
#version 330
uniform mat4 VP; uniform vec3 off; in vec3 p; in vec3 n; in vec2 uv; out vec3 wn; out vec2 tuv;
void main(){ wn = n; tuv = uv; gl_Position = VP * vec4(p + off, 1.0); }""", fragment_shader="""
#version 330
uniform sampler2D tex; in vec3 wn; in vec2 tuv; out vec4 o;
void main(){ vec3 c = pow(texture(tex, tuv).rgb, vec3(2.2)); vec3 N = normalize(wn);
  vec3 l = c * (0.3 + 0.15 * N.y + 0.9 * max(dot(N, normalize(vec3(0.5, 0.8, 0.4))), 0.0)); o = vec4(pow(l, vec3(1.0/2.2)), 1.0); }""")
def persp(f, a, nn, fa):
    t = 1 / math.tan(math.radians(f) / 2); return np.array([[t / a, 0, 0, 0], [0, t, 0, 0], [0, 0, (fa + nn) / (nn - fa), 2 * fa * nn / (nn - fa)], [0, 0, -1, 0]], "f4")
def look(e, c, u=np.array([0, 1.0, 0])):
    f = c - e; f /= np.linalg.norm(f); s = np.cross(f, u); s /= np.linalg.norm(s); uu = np.cross(s, f)
    m = np.eye(4, dtype="f4"); m[0, :3], m[1, :3], m[2, :3] = s, uu, -f; m[:3, 3] = -m[:3, :3] @ e; return m
SC = float(os.environ.get("SCALE", "1"))   # 2026-11-04: camera scale for small animals (the cottontail: 0.25)
EYE = np.array([9.0, 0.4, -2.6]) if os.environ.get("VIEW") == "side" else np.array([6.5, 1.6, 3.2])   # VIEW=side: from the animal's left, low
VP = persp(40, Wd / Ht, 0.02, 50) @ look(EYE * SC, np.array([0.0, 0.5 if os.environ.get("VIEW") != "side" else 0.25, -2.6]) * SC)
prog["VP"].write(VP.T.astype("f4").tobytes())
rate = float(os.environ.get("RATE", "1.0"))   # cycles per second (env RATE: run clips 2.5 Hz wolf / 2.92 coyote, idle 0.3 Hz); walk clips 1 / clip length
frames = []; fps = 15
for k in range(int(secs * fps)):
    t = k / fps; ph = (t * rate % 1.0) * F; f0 = min(int(ph), F - 1); f1 = (f0 + 1) % F; a = ph - f0
    fbo.use(); ctx.clear(0.62, 0.7, 0.78); ctx.enable(moderngl.DEPTH_TEST)
    for j, (code, col, row, cnt, B, idx) in enumerate(models[:int(os.environ.get("LODS", "9"))]):   # 2026-11-05 env LODS=1: LOD0 only (large animals)
        P = (1 - a) * vat[row + f0, col:col + cnt, :3] + a * vat[row + f1, col:col + cnt, :3]
        N = (1 - a) * vat[row + F + f0, col:col + cnt, :3] + a * vat[row + F + f1, col:col + cnt, :3]
        vb = ctx.buffer(np.concatenate([P, N, B.uv], 1).astype("f4").tobytes()); prog["off"].value = (0.0, 0.0, -2.6 * j * SC)
        for I, t in idx:
            ib = ctx.buffer(I.tobytes()); va = ctx.vertex_array(prog, [(vb, "3f 3f 2f", "p", "n", "uv")], ib); tex_of(t).use(0); va.render(); va.release(); ib.release()
        vb.release()
    im = Image.frombytes("RGB", (Wd, Ht), fbo.read(components=3)).transpose(Image.FLIP_TOP_BOTTOM); d = ImageDraw.Draw(im)
    d.text((8, 8), "From the shipped files: HS_Crowd_%s(.mwm, _LOD1-3) + HS_Crowd.vat (fp16), read as the game's vertex shader branch reads them. Front to back: LOD0 %s tris, then LOD1, LOD2." % (name, sum(len(I) for I, _ in models[0][5]) // 3), fill=(0, 0, 0))
    frames.append(im)
frames[0].save(outp, save_all=True, append_images=frames[1:], duration=int(1000 / fps), loop=0); frames[len(frames) // 3].save(outp.replace(".gif", ".png"))
print("wrote", outp, len(frames), "frames;", [(m[0], m[3], sum(len(I) for I, _ in m[5]) // 3) for m in models])
