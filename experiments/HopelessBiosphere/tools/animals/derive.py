"""derive.py (2026-11-05). Builds a species spec FROM another measured spec of the same body plan: reads the base spec's source, scales it
by K (mass^(1/3) ratio: positions through PX, radii, blend widths, leg planes and BOX), applies the listed text changes (ears, horns, tail,
coat, speeds, fit), and runs it in the calling module's namespace. The base spec stays the one place for the measured shape and the gait;
each derived spec says what it changed and why. Saved tool.
usage (in a spec module):  import derive; derive.run(globals(), "elk spec file.py", K, NAME, KG, [(old, new), ...])"""
import os, re

def run(G, base, K, name, kg, subs, fit=None):
    src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), base)).read()
    def sub(a, b, count=1):
        nonlocal src
        n = src.count(a); assert n == count, "derive: %r found %d times in %s" % (a[:70], n, base); src = src.replace(a, b)
    src = re.sub(r'^NAME = "[^"]+"', 'NAME = "%s"' % name, src, count=1, flags=re.M)
    m = re.search(r"^PX = ([0-9.e-]+)", src, flags=re.M); assert m, "derive: no PX in " + base
    src = src[:m.start()] + "RS_D = %r; PX = %s * RS_D" % (K, m.group(1)) + src[m.end():]
    src = re.sub(r"KG = [0-9.]+", "KG = %r" % kg, src, count=1)
    # radii (and blend widths) of every solid scale with the body -- unless the base already ties them to PX (RS = PX / ...: the elk)
    tied = re.search(r"^RS = PX /", src, flags=re.M) is not None
    if not tied: src = re.sub(r'(def E\(c, r, bone, k=[0-9.]+, rot=None\): return \{"kind": "ell", "c": c, "r": )([^,]+(?:\([^)]*\))?)(, "bone": bone, "k": )(k[^,]*)(, "rot": rot\})',
                 lambda m: m.group(1) + "tuple(v * RS_D for v in (%s))" % m.group(2) + m.group(3) + "(%s) * RS_D" % m.group(4) + m.group(5), src, count=1)
    if not tied: src = re.sub(r'(def Cap\(a, b, ra, rb, bone, k=[0-9.]+\): return \{"kind": "cap", "a": a, "b": b, "ra": )([^,]+)(, "rb": )([^,]+)(, "bone": bone, "k": )(k[^}]*)(\})',
                 lambda m: m.group(1) + "(%s) * RS_D" % m.group(2) + m.group(3) + "(%s) * RS_D" % m.group(4) + m.group(5) + "(%s) * RS_D" % m.group(6) + m.group(7), src, count=1)
    assert tied or ("RS_D for v" in src and '"ra": (' in src), "derive: E/Cap not rewritten in " + base   # 2026-11-05: radii were scaled twice for the elk (mule deer 23 L)
    src = re.sub(r"^HX, FX = ([0-9.]+), ([0-9.]+)", lambda m: "HX, FX = %s * RS_D, %s * RS_D" % (m.group(1), m.group(2)), src, count=1, flags=re.M)
    src = re.sub(r"^BOX = \(\((.*?)\), \((.*?)\)\);", lambda m: "BOX = ((%s), (%s));" % tuple(", ".join("%.4f" % (float(v) * max(K, 1.0) * 1.15) for v in g.split(",")) for g in m.groups()), src, count=1, flags=re.M)
    for a, b in subs: sub(a, b)
    if fit is not None:
        line = [l for l in src.split("\n") if l.startswith("FIT = {")][0]; src = src.replace(line, "FIT = " + repr(fit))
    exec(compile(src, "%s (as %s)" % (base, name), "exec"), G)
