# fish_pack.py - put the fish models and textures (Mod/Models/HS_Fish_*.mwm, Mod/Textures/Fish/*.dds: ~1800 files, 157 MB) in ONE
# file, so the install moves 2 parts instead of 1800 files. Format HSPACK1 (read by Game/FishPack.cs at game start):
#   "HSPACK1\n" "<count>\n" then per entry "<path relative to Mod> <size> <fnv1a64 hex> <deflated size>\n", "\n", then the entries'
#   raw-deflate data in the same order. The plugin writes each file only when it is missing or different, checks it, then deletes the pack.
# usage: python3 fish_pack.py <Mod dir> <out.pack>     (saved tool)
import sys, os, glob, zlib
M, OUT = sys.argv[1:3]
fs = sorted(glob.glob(os.path.join(M, "Models", "HS_Fish_*.mwm"))) + sorted(glob.glob(os.path.join(M, "Textures", "Fish", "*.dds")))
def fnv(b):
    h = 14695981039346656037
    for x in b: h = ((h ^ x) * 1099511628211) & 0xFFFFFFFFFFFFFFFF
    return "%016x" % h
head, blobs = [], []
for f in fs:
    d = open(f, "rb").read(); c = zlib.compressobj(6, zlib.DEFLATED, -15); z = c.compress(d) + c.flush()
    rel = os.path.relpath(f, M).replace(os.sep, "/"); head.append("%s %d %s %d" % (rel, len(d), fnv(d), len(z))); blobs.append(z)
with open(OUT, "wb") as o:
    o.write(("HSPACK1\n%d\n" % len(fs) + "\n".join(head) + "\n\n").encode()); [o.write(z) for z in blobs]
print(len(fs), "files,", sum(os.path.getsize(f) for f in fs) // 1000000, "MB ->", os.path.getsize(OUT) // 1000000, "MB", OUT)
