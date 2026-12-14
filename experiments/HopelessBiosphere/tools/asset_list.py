# asset_list.py - Mod/assets.txt for HopelessBiosphere: every installed model and texture with its size and FNV-1a 64 (the plugin checks
# them at start, Game/AssetCheck.cs). (saved tool)  usage: python3 asset_list.py <Mod dir>
# 2026-11-05: the FNV-1a is computed byte by byte in Python (a 60 MB VAT took minutes, the build 321 s), so each file's hash is cached
# in <Mod>/../.asset_hash_cache.tsv by path, size and modification time; only new or changed files are hashed again. Same output.
import os, sys
root = sys.argv[1]; cache_p = os.path.join(os.path.dirname(os.path.abspath(root)), ".asset_hash_cache.tsv"); cache = {}
if os.path.exists(cache_p):
    for line in open(cache_p):
        p, size, mt, h = line.rstrip("\n").split("\t"); cache[p] = (int(size), mt, h)
def fnv(path):
    h = 14695981039346656037
    with open(path, "rb") as fh:
        while True:
            b = fh.read(1 << 20)
            if not b: break
            for x in b: h = ((h ^ x) * 1099511628211) & 0xFFFFFFFFFFFFFFFF
    return "%016x" % h
print("# path size fnv1a64 - files installed beside the DLL"); out = {}
for sub in ("Models", "Textures", "Ore"):              # Ore: the ore layouts (Game/OreLayout.cs, v0.40.0)
    for dp, _, fs in sorted(os.walk(os.path.join(root, sub))):
        for f in sorted(fs):
            if f.endswith(".geom"): continue                  # preview read-backs (KelpModelCheck), not game files
            full = os.path.join(dp, f); st = os.stat(full); rel = os.path.relpath(full, root).replace(os.sep, "/"); mt = repr(st.st_mtime)
            c = cache.get(rel); h = c[2] if c and c[0] == st.st_size and c[1] == mt else fnv(full)
            out[rel] = (st.st_size, mt, h); print(rel, st.st_size, h)
with open(cache_p, "w") as fc:
    for p, (size, mt, h) in out.items(): fc.write("%s\t%d\t%s\t%s\n" % (p, size, mt, h))
