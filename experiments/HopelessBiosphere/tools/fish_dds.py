# fish_dds.py - PNG -> the game's DDS for fish textures, the same formats as our kelp (make_kelp.write_dds, measured from vanilla):
# _cm BC7 sRGB (DX10 99), _ng BC7 UNORM (DX10 98), _am BC4. Uses bc7enc_rdo. Sizes are padded to multiples of 4. (saved tool)
# usage: python3 fish_dds.py <prefix>   (reads <prefix>_cm.png/_ng.png/_am.png, writes <prefix>_cm.dds/_ng.dds/_am.dds)
import sys, os, struct, subprocess, tempfile, numpy as np
from PIL import Image
BC = "/home/claude/suit/ref/bc7enc_rdo/build/bc7enc"
def mips(img, count):
    out = [img]
    while len(out) < count and out[-1].shape[0] > 1 and out[-1].shape[1] > 1:
        x = out[-1]; hh, ww = x.shape[0] // 2, x.shape[1] // 2; out.append(x[:hh * 2, :ww * 2].reshape(hh, 2, ww, 2, -1).mean((1, 3)))
    return out
def enc(rgba8, flags):
    if rgba8.shape[0] < 4 or rgba8.shape[1] < 4: rgba8 = np.pad(rgba8, ((0, max(0, 4 - rgba8.shape[0])), (0, max(0, 4 - rgba8.shape[1])), (0, 0)), mode="edge")
    with tempfile.TemporaryDirectory() as td:
        p = os.path.join(td, "l.png"); Image.fromarray(rgba8, "RGBA").save(p)
        subprocess.run([BC] + flags + ["-q", "-g", p, os.path.join(td, "l.dds")], check=True, capture_output=True, cwd=td)
        raw = open(os.path.join(td, "l.dds"), "rb").read()
    return raw[148:] if raw[84:88] == b"DX10" else raw[128:]
def write_dds(path, img, kind):
    h, w = img.shape[:2]; n = 1
    while (h >> n) >= 4 and (w >> n) >= 4: n += 1
    if kind == "bc4": lv = mips(img, n); flags = ["-4"]; fourcc = b"BC4U"; bpb = 8
    else: lv = mips(img, n); flags = ["-u4"]; fourcc = b"DX10"; bpb = 16
    data = b"".join(enc((np.clip(l, 0, 1) * 255 + 0.5).astype(np.uint8), flags) for l in lv)
    hdr = struct.pack("<4sIIIIIII44s", b"DDS ", 124, 0xA1007, h, w, (w // 4) * (h // 4) * bpb, 0, len(lv), b"\0" * 44)
    hdr += struct.pack("<IIIIIIII", 32, 0x4, struct.unpack("<I", fourcc)[0], 0, 0, 0, 0, 0) + struct.pack("<IIIII", 0x401008, 0, 0, 0, 0)
    if fourcc == b"DX10": hdr += struct.pack("<IIIII", 99 if kind == "cm" else 98, 3, 0, 1, 0)
    open(path, "wb").write(hdr + data)
def load(p, mode):
    pi = Image.open(p).convert(mode); w, h = pi.size                                   # power-of-two sides: clean mip chains (UVs are 0..1)
    P2 = lambda x: 1 << max(2, int(round(np.log2(x))))
    if (P2(w), P2(h)) != (w, h):                                                        # resize colour and alpha APART: PIL resizes RGBA
        if mode == "RGBA":                                                              # premultiplied, so alpha 0 (metalness 0) made it black
            ch = [c.resize((P2(w), P2(h)), Image.LANCZOS) for c in pi.split()]; pi = Image.merge("RGBA", ch)
        else: pi = pi.resize((P2(w), P2(h)), Image.LANCZOS)
    im = np.asarray(pi, np.float32) / 255.0
    return im if im.ndim == 3 else np.dstack([im] * 4)
if __name__ == "__main__":
    pre = sys.argv[1]
    write_dds(pre + "_cm.dds", load(pre + "_cm.png", "RGBA"), "cm")
    write_dds(pre + "_ng.dds", load(pre + "_ng.png", "RGBA"), "ng")
    a = load(pre + "_am.png", "L"); write_dds(pre + "_am.dds", a, "bc4")
    print("dds", pre)
