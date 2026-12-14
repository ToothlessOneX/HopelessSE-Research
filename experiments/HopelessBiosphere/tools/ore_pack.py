# ore_pack.py (HopelessBiosphere, 2026-11-02) - packs a planet's new ore map (tools/ore_layout.py output) for the plugin (Game/OreLayout.cs):
#   "HBORE1" | int32 resolution | 6 x uint64 Keen hash | 6 x uint64 our hash | gzip(6 faces x res x res bytes, row-major y then x,
#   face order front back left right up down = the game's MyWrappedCubemap order 0..5, measured in its IL 2026-11-02)
# The hash (HoreHash) of a face: sum over i = y*res + x of (b[i] + 1) * ((i * 0x9E3779B1) mod 2^32), mod 2^64. The plugin applies our map
# only when the game's ore map equals Keen's (a changed game or a modded planet keeps its own ores; logged).
# usage: python3 ore_pack.py <dir with Keen's <face>_mat.png> <dir with ours> <out .hbore> [--raw <dir>: also write Keen faces as .raw for tests]
import sys, os, struct, gzip, numpy as np
from PIL import Image
K, O, OUT = sys.argv[1:4]; RAW = sys.argv[sys.argv.index("--raw") + 1] if "--raw" in sys.argv else None
FACES = ["front", "back", "left", "right", "up", "down"]
def hhash(b):
    i = np.arange(b.size, dtype=np.uint64); w = (i * np.uint64(0x9E3779B1)) & np.uint64(0xFFFFFFFF)
    return int(np.sum((b.ravel().astype(np.uint64) + np.uint64(1)) * w, dtype=np.uint64))
keen = [np.array(Image.open(os.path.join(K, f + "_mat.png")).convert("RGB"))[..., 2].copy() for f in FACES]
ours = [np.array(Image.open(os.path.join(O, f + "_mat.png")).convert("RGB"))[..., 2].copy() for f in FACES]
res = keen[0].shape[0]
assert all(a.shape == (res, res) for a in keen + ours)
hk = [hhash(a) for a in keen]; ho = [hhash(a) for a in ours]
body = gzip.compress(b"".join(a.tobytes() for a in ours), 9)
with open(OUT, "wb") as f:
    f.write(b"HBORE1"); f.write(struct.pack("<i", res)); f.write(struct.pack("<6Q", *hk)); f.write(struct.pack("<6Q", *ho)); f.write(body)
print("wrote %s: %d bytes (res %d); Keen hashes %s; ours %s" % (OUT, os.path.getsize(OUT), res, [hex(x)[:10] for x in hk], [hex(x)[:10] for x in ho]))
if RAW:
    os.makedirs(RAW, exist_ok=True)
    for k, a in enumerate(keen): a.tofile(os.path.join(RAW, "keen%d.raw" % k))
    for k, a in enumerate(ours): a.tofile(os.path.join(RAW, "ours%d.raw" % k))
