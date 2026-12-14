# foodweb_cover.py (HopelessBiosphere, 2026-11-02) - from a published food web (species list + feeding links), the smallest set of plant
# species (greedy set cover) that gives every herbivore at least K of the plants it eats in the source. The plant models the biome needs
# so that every animal of that web has food. (saved tool)
# usage: python3 foodweb_cover.py <species.csv code,species> <links.csv pred_code,prey_code> [K ...]     ('%' lines are skipped)
import csv, sys, collections
S, L = sys.argv[1], sys.argv[2]; KS = [int(k) for k in sys.argv[3:]] or [5]
sp = {r['code']: r['species'] for r in csv.DictReader(l for l in open(S) if not l.startswith('%'))}
links = [(r['pred_code'], r['prey_code']) for r in csv.DictReader(l for l in open(L) if not l.startswith('%'))]
eaters = {p for p, q in links}; plants = sorted({q for p, q in links} - eaters)
herb = sorted({p for p, q in links if q in plants}); diet = collections.defaultdict(set)
for p, q in links:
    if q in plants: diet[p].add(q)
print("%d plants, %d herbivores in the source" % (len(plants), len(herb)))
for K in KS:
    need = {h: min(K, len(diet[h])) for h in herb}; chosen = []
    while any(v > 0 for v in need.values()):
        best = max((q for q in plants if q not in chosen), key=lambda q: sum(1 for h in herb if need[h] > 0 and q in diet[h]))
        chosen.append(best)
        for h in herb:
            if need[h] > 0 and best in diet[h]: need[h] -= 1
    print("K=%d: %d plants -> %s" % (K, len(chosen), "; ".join(sp.get(q, q) for q in chosen)))
