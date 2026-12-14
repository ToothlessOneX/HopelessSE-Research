"""Inline #include <...> and "..." into one self-contained HLSL file,
resolving against a root dir exactly as MyIncludeProcessor does for system
includes. Guards against double-inclusion the way the headers' own #ifndef
guards would, and against cycles."""
import sys, os, re
root = sys.argv[1]; src = sys.argv[2]; out = sys.argv[3]
seen = set()
inc = re.compile(r'^\s*#include\s*[<"]([^>"]+)[>"]')

def load(path, stack):
    key = os.path.normpath(path)
    if key in seen:
        return "// (already included: %s)\n" % os.path.basename(path)
    seen.add(key)
    if not os.path.exists(path):
        return "#error MISSING INCLUDE %s\n" % path
    txt = open(path, encoding='utf-8', errors='replace').read().replace('\r\n', '\n')
    outl = []
    for line in txt.split('\n'):
        m = inc.match(line)
        if m:
            name = m.group(1)
            outl.append(load(os.path.join(root, name), stack + [name]))
        else:
            outl.append(line)
    return "\n".join(outl)

open(out, 'w').write(load(src, []))
print("flattened %s -> %s (%d includes)" % (os.path.basename(src), out, len(seen)))
