# join-parts.py - IMPORT side: join <name>.partNN files (from split-parts.ps1/.py) back into <name>, check the .sha256 sidecar,
# delete the parts on success (--keep to retain). Rewritten 2026-10-31 by the skill's rules (no copy found). (saved tool)
# usage: python3 join-parts.py <dir>/<finalname> [--keep]    or    python3 join-parts.py --dir <folder> [--keep]
import sys, os, re, hashlib, argparse
a = argparse.ArgumentParser(); a.add_argument("target", nargs="?"); a.add_argument("--dir"); a.add_argument("--keep", action="store_true"); o = a.parse_args()
def join(target):
    d, name = os.path.dirname(os.path.abspath(target)), os.path.basename(target)
    rx = re.compile(re.escape(name) + r"\.part(\d{2,3})$"); parts = sorted((f for f in os.listdir(d) if rx.match(f)), key=lambda f: int(rx.match(f).group(1)))
    if not parts: print("NO PARTS for", name); return 1
    idx = [int(rx.match(f).group(1)) for f in parts]
    if idx != list(range(len(idx))): print("MISSING PARTS for %s: have %s, need %s" % (name, idx, list(range(max(idx) + 1)))); return 1
    h = hashlib.sha256(); tmp = os.path.join(d, name + ".joining")
    with open(tmp, "wb") as w:
        for f in parts: b = open(os.path.join(d, f), "rb").read(); h.update(b); w.write(b)
    side = os.path.join(d, name + ".sha256")
    if os.path.exists(side):
        want = open(side).read().split()[0].lower()
        if want != h.hexdigest(): os.remove(tmp); print("SHA256 MISMATCH for %s: got %s, want %s" % (name, h.hexdigest(), want)); return 1
    else: print("WARNING: no .sha256 sidecar for %s - joined but NOT verified" % name)
    os.replace(tmp, os.path.join(d, name))
    if not o.keep:
        for f in parts: os.remove(os.path.join(d, f))
    print("joined %s (%d parts, sha256 %s)" % (name, len(parts), h.hexdigest())); return 0
if o.dir:
    names = sorted({re.sub(r"\.part\d{2,3}$", "", f) for f in os.listdir(o.dir) if re.search(r"\.part\d{2,3}$", f)})
    sys.exit(max([join(os.path.join(o.dir, n)) for n in names] or [0]))
sys.exit(join(o.target))
