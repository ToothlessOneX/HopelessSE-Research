# split-parts.py - split a file for transport; PartAssembler.cs (at plugin load) or join-parts.py rejoins it.
# Same output as David's split-parts.ps1 (2026-09-24): <name>.part00, .part01, ... (two digits, three past 100, so lexical order
# is byte order) and a <name>.sha256 sidecar "<sha256>  <name>". Rewritten 2026-10-31 by the large-file-handoff-packaging skill's
# rules because no copy was found (container and D:\Claude searched). (saved tool)
# usage: python3 split-parts.py <file> [--max 18000000] [--out DIR]
import sys, os, math, hashlib, argparse
a = argparse.ArgumentParser(); a.add_argument("path"); a.add_argument("--max", type=int, default=18000000); a.add_argument("--out")
o = a.parse_args(); out = o.out or os.path.dirname(os.path.abspath(o.path)); os.makedirs(out, exist_ok=True)
size = os.path.getsize(o.path); n = max(1, math.ceil(size / o.max)); width = 2 if n <= 100 else 3; chunk = math.ceil(size / n)
name = os.path.basename(o.path); h = hashlib.sha256()
with open(o.path, "rb") as f:
    for i in range(n):
        data = f.read(chunk); h.update(data)
        p = os.path.join(out, "%s.part%0*d" % (name, width, i)); open(p, "wb").write(data); print("  %12d  %s" % (len(data), os.path.basename(p)))
open(os.path.join(out, name + ".sha256"), "w").write("%s  %s\n" % (h.hexdigest(), name))
print("%s  %d bytes  sha256 %s" % (name, size, h.hexdigest()))
