#!/usr/bin/env python3
"""il_methods.py <file.il> <full class name> [method]  - list a class's methods (line, signature) from ildasm/monodis text,
or print one method body. Saved tool (HopelessBiosphere game-code study)."""
import sys, re
f, cls = sys.argv[1], sys.argv[2]; want = sys.argv[3] if len(sys.argv) > 3 else None
L = open(f, encoding="utf-8", errors="replace").read().split("\n")
start = next(i for i, l in enumerate(L) if l.startswith(".class") and l.rstrip().endswith(cls))
end = next(i for i in range(start, len(L)) if L[i].startswith("} // end of class " + cls))
i = start
while i < end:
    if re.match(r"^  \.method ", L[i]):
        j = i; sig = []
        while "{" not in L[j] and j < end: sig.append(L[j].strip()); j += 1
        s = " ".join(sig)
        m = re.search(r"(\S+)\s*\(", s); name = m.group(1) if m else "?"
        if want is None: print(i + 1, s[:220])
        elif name == want or want in s:
            k = j; depth = 0
            while True:
                depth += L[k].count("{") - L[k].count("}")
                print(L[k]); k += 1
                if depth == 0 and k > j: break
            print("-----")
        i = j
    i += 1
