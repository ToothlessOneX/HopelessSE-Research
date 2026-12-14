# make_far.py - the far-distance textures for one of our voxel materials. The game draws a material with its near textures up close and
# blends to Far1 (from Far1Distance, tiled at Far1Scale m) and Far2 further out. Vanilla's Far textures are large-scale colour variation,
# not the near detail again: using the near pebble texture there tiles it 100-1000 m wide, so stones turn into giant blotches at range.
# This writes, from the material's near _cm: its mean colour with gentle low-frequency variation (+-6 %), a flat normal with the mean gloss,
# and an _add with no occlusion. Same formats as the near set (BC7 sRGB / UNORM, 12 mips, 2048 x 2048). (saved tool)
# usage: python3 make_far.py <dir> <Name>      (reads <dir>/<Name>_ForAxisXZ_cm.dds and _ng.dds, writes <Name>_ForAxisXZ_Far_{cm,ng,add}.dds)
import sys, os, math, struct
import numpy as np
from PIL import Image
D, NAME = sys.argv[1], sys.argv[2]
sys.argv = [sys.argv[0], D, "x"]; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K
N = 2048; rng = np.random.default_rng(5)
cm = np.asarray(Image.open(os.path.join(D, NAME + "_ForAxisXZ_cm.dds")).convert("RGBA")).astype(np.float32) / 255
ng = np.asarray(Image.open(os.path.join(D, NAME + "_ForAxisXZ_ng.dds")).convert("RGBA")).astype(np.float32) / 255
mean = cm[..., :3].reshape(-1, 3).mean(0); gloss = float(ng[..., 3].mean())
f = np.fft.fftfreq(N)[:, None] ** 2 + np.fft.fftfreq(N)[None, :] ** 2
def pn(sc):
    a = np.real(np.fft.ifft2(np.fft.fft2(rng.standard_normal((N, N))) * np.exp(-f * (math.pi * sc) ** 2 / 2))); return a / a.std()
v = 0.6 * pn(300) + 0.4 * pn(80)
col = np.clip(mean[None, None, :] * (1 + 0.06 * v)[..., None], 0, 1)
far_cm = np.dstack([col, np.zeros((N, N), np.float32)])
far_ng = np.dstack([np.full((N, N), 0.5), np.full((N, N), 0.5), np.ones((N, N)), np.full((N, N), gloss)]).astype(np.float32)
far_add = np.dstack([np.ones((N, N)), np.zeros((N, N)), np.full((N, N), 134 / 255.0), np.zeros((N, N))]).astype(np.float32)
def write(path, img, fmt):
    lv = K.mips(img, 12); data = b"".join(K.enc((np.clip(l, 0, 1) * 255 + 0.5).astype(np.uint8), ["-u4"]) for l in lv)
    hdr = struct.pack("<4sIIIIIII44s", b"DDS ", 124, 0xA1007, N, N, (N // 4) * (N // 4) * 16, 0, len(lv), b"\0" * 44)
    hdr += struct.pack("<IIIIIIII", 32, 0x4, struct.unpack("<I", b"DX10")[0], 0, 0, 0, 0, 0) + struct.pack("<IIIII", 0x401008, 0, 0, 0, 0)
    hdr += struct.pack("<IIIII", fmt, 3, 0, 1, 0); open(path, "wb").write(hdr + data)
for nm, img, fmt in (("cm", far_cm, 99), ("ng", far_ng, 98), ("add", far_add, 99)):
    write(os.path.join(D, NAME + "_ForAxisXZ_Far_%s.dds" % nm), img, fmt)
print(NAME, "far: mean colour", np.round(mean, 3), "gloss", round(gloss, 3))
