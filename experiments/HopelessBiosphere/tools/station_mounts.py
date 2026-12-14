#!/usr/bin/env python3
"""station_mounts.py (2026-11-04). Which blocks of the station plan are NOT held to the main grid by mount points (the game splits
such blocks off: owner, 2026-11-04 "not everything was attached to the grid on the interior"). Reads the plan JSON (Tests/StationCheck.cs)
and the game's mount points (CubeBlocks_*.sbc). Two touching blocks hold each other only if BOTH touching faces have a mount point on
them (face level; the rectangles are not compared). Prints the blocks outside the largest connected set. Saved tool.
usage: python3 station_mounts.py <plan.json> <CubeBlocks dir>
"""
import sys, json, re, glob, collections
plan = json.load(open(sys.argv[1])); mp = {}
for f in glob.glob(sys.argv[2] + "/*.sbc"):
    s = open(f, encoding="utf-8-sig").read()
    for d in re.findall(r"<Definition[^>]*>.*?</Definition>", s, re.S):
        st = re.search(r"<SubtypeId>(.*?)</SubtypeId>", d); g = re.search(r"<CubeSize>(.*?)</CubeSize>", d)
        if not st or not g or g.group(1) != "Large": continue
        m = re.search(r"<MountPoints>(.*?)</MountPoints>", d, re.S)
        mp[st.group(1)] = set(re.findall(r'Side="(\w+)"', m.group(1))) if m else {"Front", "Back", "Left", "Right", "Top", "Bottom"}
mp.setdefault("LargeBlockArmorBlock", {"Front", "Back", "Left", "Right", "Top", "Bottom"})
V = {"Forward": (0, 0, -1), "Backward": (0, 0, 1), "Left": (-1, 0, 0), "Right": (1, 0, 0), "Up": (0, 1, 0), "Down": (0, -1, 0)}
def cross(a, b): return (a[1]*b[2]-a[2]*b[1], a[2]*b[0]-a[0]*b[2], a[0]*b[1]-a[1]*b[0])
def neg(a): return tuple(-x for x in a)
cells = {}; blocks = plan["blocks"]
for i, b in enumerate(blocks):
    F = V[b["f"]]; U = (0, 1, 0) if b.get("u", "Up") == "Up" else V[b["u"]]
    if b["r"] == "light": U = (0, 0, -1)   # lights: Forward = Down, Up = Forward (StationPlan)
    R = cross(F, U); faces = {"Front": F, "Back": neg(F), "Top": U, "Bottom": neg(U), "Right": R, "Left": neg(R)}
    world = {}
    for name, d in faces.items():
        if name in mp.get(b["s"], set()): world[d] = True
    b["_m"] = world
    for dx in range(b["sx"]):
        for dz in range(b["sz"]): cells[(b["x"] + dx, b["y"], b["z"] + dz)] = i
adj = collections.defaultdict(set)
for (x, y, z), i in cells.items():
    for d in V.values():
        j = cells.get((x + d[0], y + d[1], z + d[2]))
        if j is None or j == i: continue
        if blocks[i]["_m"].get(d) and blocks[j]["_m"].get(neg(d)): adj[i].add(j); adj[j].add(i)
seen = set(); groups = []
for i in range(len(blocks)):
    if i in seen: continue
    st = [i]; g = []; seen.add(i)
    while st:
        k = st.pop(); g.append(k)
        for n in adj[k]:
            if n not in seen: seen.add(n); st.append(n)
    groups.append(g)
groups.sort(key=len, reverse=True)
print("blocks", len(blocks), "connected sets", len(groups), "main", len(groups[0]))
c = collections.Counter(blocks[k]["r"] + " " + blocks[k]["s"] for g in groups[1:] for k in g)
for k, v in c.most_common(): print("  NOT HELD:", v, k)
sys.exit(0 if len(groups) == 1 else 1)
