#!/usr/bin/env python3
"""HopelessGate glyphs: 36 original symbols, each a small star chart (3-5 stars joined by lines) on a 7-point
hex lattice (centre + 6). Deterministic from a fixed seed; every pair must differ under all 6 rotations and mirror,
so no glyph reads as another turned round. Output: glyphs.json (dots, edges) and a preview PNG."""
import json, math, random, itertools, sys
from PIL import Image, ImageDraw
PTS = [(0.0, 0.0)] + [(math.cos(math.pi/3*k + math.pi/6), math.sin(math.pi/3*k + math.pi/6)) for k in range(6)]
def rot(i, r): return 0 if i == 0 else 1 + ((i - 1 + r) % 6)
def mir(i): return 0 if i == 0 else 1 + ((6 - (i - 1)) % 6)
def canon(g):
    dots, edges = g; forms = []
    for r in range(6):
        for m in (False, True):
            f = (lambda i: rot(mir(i) if m else i, r))
            forms.append((tuple(sorted(f(d) for d in dots)), tuple(sorted(tuple(sorted((f(a), f(b)))) for a, b in edges))))
    return min(forms)
def connected(dots, edges):
    seen = {dots[0]}; todo = [dots[0]]
    while todo:
        x = todo.pop()
        for a, b in edges:
            for p, q in ((a, b), (b, a)):
                if p == x and q not in seen: seen.add(q); todo.append(q)
    return len(seen) == len(dots)
def make(n=36, seed=0x6A7E):
    rng = random.Random(seed); out = []; seen = set()
    while len(out) < n:
        k = rng.choice([3, 4, 4, 5])
        dots = sorted(rng.sample(range(7), k))
        cand = [e for e in itertools.combinations(dots, 2)]
        # neighbours only: centre-to-ring or adjacent ring points, so lines never cross the middle
        cand = [(a, b) for a, b in cand if a == 0 or abs(a - b) in (1, 5)]
        if len(cand) < k - 1: continue
        edges = sorted(rng.sample(cand, rng.randint(k - 1, min(len(cand), k))))
        if not connected(dots, edges): continue
        c = canon((dots, edges))
        if c in seen: continue
        seen.add(c); out.append({"dots": dots, "edges": edges})
    return out
def draw(g, size, ink=(160, 220, 255), bg=None):
    im = Image.new("RGBA", (size, size), bg or (0, 0, 0, 0)); d = ImageDraw.Draw(im)
    s = size * 0.36; c = size / 2
    P = [(c + x * s, c + y * s) for x, y in PTS]
    for a, b in g["edges"]: d.line([P[a], P[b]], fill=ink, width=max(2, size // 22))
    for i in g["dots"]:
        r = size * (0.085 if i == 0 else 0.065); x, y = P[i]
        d.ellipse([x - r, y - r, x + r, y + r], fill=ink)
    return im
if __name__ == "__main__":
    G = make()
    json.dump(G, open("glyphs.json", "w"), indent=0)
    cells, cs = 9, 120
    sheet = Image.new("RGB", (cells * cs, 4 * (cs + 26)), (14, 18, 28))
    d = ImageDraw.Draw(sheet)
    for i, g in enumerate(G):
        x, y = (i % cells) * cs, (i // cells) * (cs + 26)
        sheet.paste(draw(g, cs), (x, y), draw(g, cs))
        d.text((x + cs // 2 - 6, y + cs + 4), "%02d" % i, fill=(120, 140, 170))
    sheet.save("glyph-sheet.png"); print(len(G), "glyphs, all distinct under rotation and mirror")
