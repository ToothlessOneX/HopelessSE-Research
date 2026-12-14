# bake_cards.py - foliage cards BAKED from the real 3D plant geometry (the industry method: high-detail plant -> rendered card), not
# drawn by hand. A small cluster of the plant (the same generator and atlas the 3D models use) is rendered orthographically from the
# side into a 512 x 512 card: colour + alpha coverage (alpha test 0.5 at 4x4 supersampling), the card-space normal of each leaf (into
# the _ng map), and a vertical ambient-occlusion ramp (dark at the base, as vertex AO darkens a clump's inside).
# Card format copied from vanilla Grass_01 via make_cards.py (measured): 512 x 512, plant base on the bottom edge, _cm DXT5 (DX9 header)
# colour + alpha, _ng BC7_UNORM (DX10, 98) normal + gloss, 10 mips.
# usage: python3 bake_cards.py <plant: cordgrass> <atlas dir> <out dir>
import sys, os, math, struct, subprocess, tempfile, random, importlib.util
import numpy as np, moderngl
from PIL import Image
PLANT, ADIR, OUT = sys.argv[1], sys.argv[2], sys.argv[3]; os.makedirs(OUT, exist_ok=True)
HERE = os.path.dirname(os.path.abspath(__file__))
BC = "/home/claude/suit/ref/bc7enc_rdo/build/bc7enc"; S = 512; SS = 4
def dilate(rgb, al, it=24):
    m = al > 0.02; out = rgb.copy()
    for _ in range(it):
        acc = np.zeros_like(out); cnt = np.zeros(m.shape, np.float32)
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0)):
            mm = np.roll(m, (dy, dx), (0, 1)); acc += np.roll(out, (dy, dx), (0, 1)) * mm[..., None]; cnt += mm
        new = (~m) & (cnt > 0); out[new] = acc[new] / cnt[new][:, None]; m = m | new
    return out
def mips(img):
    out = [img]
    while out[-1].shape[0] > 1:
        a = out[-1]; h = a.shape[0] // 2; out.append(a.reshape(h, 2, h, 2, -1).mean((1, 3)))
    return out[:10]
def enc(rgba8, flag):
    if rgba8.shape[0] < 4: rgba8 = np.pad(rgba8, ((0, 4 - rgba8.shape[0]), (0, 4 - rgba8.shape[1]), (0, 0)), mode="edge")
    with tempfile.TemporaryDirectory() as td:
        p = os.path.join(td, "l.png"); Image.fromarray(rgba8, "RGBA").save(p)
        subprocess.run([BC] + flag + ["-q", "-g", p, os.path.join(td, "l.dds")], check=True, capture_output=True, cwd=td)
        raw = open(os.path.join(td, "l.dds"), "rb").read()
    return raw[148:] if raw[84:88] == b"DX10" else raw[128:]
def write_dds(path, img, bc3):
    lv = mips(img); data = b"".join(enc((np.clip(l, 0, 1) * 255 + 0.5).astype(np.uint8), ["-3"] if bc3 else ["-u4"]) for l in lv)
    lin = (S // 4) * (S // 4) * 16
    hdr = struct.pack("<4sIIIIIII44s", b"DDS ", 124, 0xA1007, S, S, lin, 0, len(lv), b"\0" * 44)
    if bc3: hdr += struct.pack("<IIIIIIII", 32, 0x4, 0x35545844, 0, 0, 0, 0, 0) + struct.pack("<IIIII", 0x401008, 0, 0, 0, 0)
    else:   hdr += struct.pack("<IIIIIIII", 32, 0x4, 0x30315844, 0, 0, 0, 0, 0) + struct.pack("<IIIII", 0x401008, 0, 0, 0, 0) + struct.pack("<IIIII", 98, 3, 0, 1, 0)
    open(path, "wb").write(hdr + data)

ctx = moderngl.create_standalone_context(backend="egl")
def bake(m, width, height, name, ao_base=0.55):
    P = np.array(m.P, "f4"); N = np.array(m.N, "f4"); UV = np.array(m.UV, "f4"); idx = np.concatenate([np.array(v, "i4") for v in m.tri.values() if v])
    W = S * SS; fbo = ctx.framebuffer([ctx.texture((W, W), 4, dtype="f4"), ctx.texture((W, W), 4, dtype="f4")], ctx.depth_renderbuffer((W, W)))
    prog = ctx.program(vertex_shader="""
#version 330
uniform vec2 sc; in vec3 p; in vec3 n; in vec2 uv; out vec2 vuv; out vec3 vn; out float hy;
void main(){ vuv = uv; vn = n; hy = p.y; gl_Position = vec4(p.x / sc.x * 2.0, p.y / sc.y * 2.0 - 1.0, -p.z / 2.0, 1.0); }""", fragment_shader="""
#version 330
uniform sampler2D cm, am; uniform float aob, H; in vec2 vuv; in vec3 vn; in float hy; layout(location=0) out vec4 o0; layout(location=1) out vec4 o1;
void main(){ if (texture(am, vuv).r < 0.5) discard; vec3 c = texture(cm, vuv).rgb;
 float ao = aob + (1.0 - aob) * clamp(hy / H, 0.0, 1.0);                  // darker inside the clump, near the ground
 vec3 nn = normalize(vn); if (nn.z < 0.0) nn = -nn;                         // the side facing the card's viewer
 o0 = vec4(c * ao, 1.0); o1 = vec4(nn * 0.5 + 0.5, 1.0); }""")
    def tex(fn, comps):
        im = Image.open(os.path.join(ADIR, fn)).convert("RGBA" if comps == 4 else "L"); t = ctx.texture(im.size, comps, im.tobytes()); t.build_mipmaps()
        t.filter = (moderngl.LINEAR_MIPMAP_LINEAR, moderngl.LINEAR); return t
    pre = {"cordgrass": "Cordgrass"}[PLANT]
    cm = tex(pre + "_cm.dds", 4); am = tex(pre + "_alphamask.dds", 1)
    vb = ctx.buffer(np.hstack([P, N, UV]).astype("f4").tobytes()); vao = ctx.vertex_array(prog, [(vb, "3f 3f 2f", "p", "n", "uv")], ctx.buffer(idx.tobytes()))
    fbo.use(); fbo.clear(0, 0, 0, 0); ctx.enable(moderngl.DEPTH_TEST); ctx.disable(moderngl.CULL_FACE)
    cm.use(0); am.use(1); prog["cm"].value = 0; prog["am"].value = 1; prog["sc"].value = (width, height); prog["aob"].value = ao_base; prog["H"].value = height * 0.8
    vao.render()
    c = np.frombuffer(fbo.color_attachments[0].read(), "f4").reshape(W, W, 4)[::-1]; nrm = np.frombuffer(fbo.color_attachments[1].read(), "f4").reshape(W, W, 4)[::-1]
    def down(a): return a.reshape(S, SS, S, SS, -1).mean((1, 3))
    cov = down(c[..., 3:4])[..., 0]; rgb = down(c[..., :3]) / np.maximum(cov[..., None], 1e-4); n = down(nrm[..., :3]) / np.maximum(cov[..., None], 1e-4)
    al = np.clip((cov - 0.15) / 0.5, 0, 1)                                   # coverage -> alpha mask (thin blades keep a soft edge for the test)
    rgb = dilate(np.where(cov[..., None] > 0.02, rgb, 0), cov); n = dilate(np.where(cov[..., None] > 0.02, n, 0.5), cov)
    n = n * 2 - 1; n[..., 2] = np.abs(n[..., 2]) * 0.6 + 0.4; n /= np.linalg.norm(n, axis=2, keepdims=True)   # keep the card mostly facing out
    cmo = np.dstack([np.clip(rgb, 0, 1), al]); ngo = np.dstack([n[..., 0] * 0.5 + 0.5, n[..., 1] * 0.5 + 0.5, n[..., 2] * 0.5 + 0.5, np.full((S, S), 0.10)])
    base = os.path.join(OUT, name)
    Image.fromarray((cmo * 255).astype(np.uint8), "RGBA").save(base + "_cm.png")
    write_dds(base + "_cm.dds", cmo, True); write_dds(base + "_ng.dds", ngo, False)
    print("baked", name, "coverage %.2f" % (al > 0.5).mean())

if PLANT == "cordgrass":
    spec = importlib.util.spec_from_file_location("cg", os.path.join(HERE, "make_cordgrass.py")); cg = importlib.util.module_from_spec(spec)
    sys.argv = [sys.argv[0], os.path.join(OUT, "_cg"), "Textures\\Kelp"]; spec.loader.exec_module(cg)
    # short form cards (high marsh): clusters 0.5 m wide, 0.5 m tall; tall form cards (low marsh): 0.9 m wide, 1.3 m tall
    for i in range(3): bake(cg.stand(0.16, 26, 700 + i, False), 0.5, 0.5, "Cordgrass_%02d" % (i + 1))
    bake(cg.stand(0.16, 26, 710, False), 0.5, 0.5, "Cordgrass_04", ao_base=0.45)
    for i in range(4): bake(cg.stand(0.22, 14, 720 + i, True), 0.9, 1.3, "CordgrassTall_%02d" % (i + 1))
