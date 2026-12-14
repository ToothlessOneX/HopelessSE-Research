# globi_cover.py (HopelessBiosphere, 2026-11-02) - plant food for a biome from GloBI diet records (api.globalbioticinteractions.org
# /taxon/<herbivore>/eats, saved as JSON {herbivore: [target names]}) kept only where the target's GENUS grows in the biome (a regional
# flora list: one genus per line, '#' notes), then the smallest set of genera (greedy set cover) that gives every herbivore at least K of
# its food genera. Genus level on purpose: GloBI diet records come from the animal's whole range, the flora list makes them local.
# usage: python3 globi_cover.py <diets.json> <flora.txt> <herbivore list, comma-separated> [K ...]      (saved tool)
import json, sys
D = json.load(open(sys.argv[1])); flora = {l.split()[0] for l in open(sys.argv[2]) if l.strip() and not l.startswith('#')}
herb = [h.strip() for h in sys.argv[3].split(',')]; KS = [int(k) for k in sys.argv[4:]] or [5]
# coarse GloBI targets (family or a written group) count as a food group, so lemmings and voles that are only recorded as "Poaceae" or
# "Bryophyta" still eat something: GRASS, SEDGE, MOSS, LICHEN (moss and lichen are ground materials in the plugin, not models)
GROUP = {"Poaceae": "GRASS", "grasses and sedges": "GRASS", "grasses - sedges - willows": "GRASS", "Cyperaceae": "SEDGE", "Bryophyta": "MOSS",
         "lichens": "LICHEN", "Lichen": "LICHEN", "reindeer lichens": "LICHEN", "arboreal lichens": "LICHEN", "lichens - mosses": "LICHEN"}
def genus(n): return GROUP.get(n, n.split()[0])
diet = {}
for h in herb:
    names = D.get(h) if isinstance(D.get(h), list) else []
    diet[h] = {genus(n) for n in names if n and genus(n) in flora}
    print("  %-28s %3d GloBI targets, %2d local food genera: %s" % (h, len(names), len(diet[h]), ", ".join(sorted(diet[h]))))
herb = [h for h in herb if diet[h]]; genera = sorted(set().union(*diet.values()))
print("%d herbivores with local food, %d food genera" % (len(herb), len(genera)))
for K in KS:
    need = {h: min(K, len(diet[h])) for h in herb}; chosen = []
    while any(v > 0 for v in need.values()):
        best = max((g for g in genera if g not in chosen), key=lambda g: sum(1 for h in herb if need[h] > 0 and g in diet[h]))
        chosen.append(best)
        for h in herb:
            if need[h] > 0 and best in diet[h]: need[h] -= 1
    print("K=%d: %d genera -> %s" % (K, len(chosen), ", ".join(chosen)))
