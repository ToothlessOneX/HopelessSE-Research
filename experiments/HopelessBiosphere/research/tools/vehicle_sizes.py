#!/usr/bin/env python3
"""vehicle_sizes.py (2026-11-04, v0.66.0 hangars and vehicle bays). Measures Keen's own vehicles: every prefab .sbc given, all of its
grids (wheels and other subgrids too), each block at its real size (CubeBlocks/*.sbc <Size>) and orientation, in the world frame of
the prefab, and reports the bounding box in the MAIN grid's own axes (length along its forward, width, height) in metres.
Class: 'rover' = has MotorSuspension (wheel suspension) blocks; 'ship' = has thrusters and no suspension; grid size of the main grid.
usage: python3 vehicle_sizes.py <CubeBlocks dir> <prefab.sbc>... > sizes.tsv   (saved tool)
"""
import sys, re, glob, os, math
import xml.etree.ElementTree as ET
import numpy as np

CUBE = {"Large": 2.5, "Small": 0.5}
DIRS = {"Forward": (0, 0, -1), "Backward": (0, 0, 1), "Left": (-1, 0, 0), "Right": (1, 0, 0), "Up": (0, 1, 0), "Down": (0, -1, 0)}

def sizes(cubedir):
    out = {}
    for f in glob.glob(os.path.join(cubedir, "*.sbc")):
        s = open(f, encoding="utf-8-sig", errors="replace").read()
        for blk in re.findall(r"<Definition[ >].*?</Definition>", s, re.S):
            t = re.search(r"<TypeId>(.*?)</TypeId>", blk); st = re.search(r"<SubtypeId>(.*?)</SubtypeId>", blk); cs = re.search(r"<CubeSize>(.*?)</CubeSize>", blk)
            sz = re.search(r'<Size x="(\d+)" y="(\d+)" z="(\d+)"', blk)
            if not (t and cs): continue
            out[(t.group(1).replace("MyObjectBuilder_", ""), st.group(1) if st else "", cs.group(1))] = tuple(int(v) for v in sz.groups()) if sz else (1, 1, 1)
    return out

def vec(e):
    return np.array([float(e.get("x")), float(e.get("y")), float(e.get("z"))])

def measure(path, SZ):
    root = ET.parse(path).getroot(); res = []
    for pf in root.iter():
        if not pf.tag.endswith("Prefab") or pf.find("CubeGrids") is None: continue
        name = (pf.find("Id").get("Subtype") if pf.find("Id") is not None and pf.find("Id").get("Subtype") else os.path.basename(path))
        grids = []
        for g in pf.find("CubeGrids"):
            gs = g.findtext("GridSizeEnum") or "Large"; po = g.find("PositionAndOrientation")
            pos = vec(po.find("Position")) if po is not None else np.zeros(3)
            fw = vec(po.find("Forward")) if po is not None else np.array([0, 0, -1.0]); up = vec(po.find("Up")) if po is not None else np.array([0, 1.0, 0])
            fw /= np.linalg.norm(fw); up /= np.linalg.norm(up); rt = np.cross(fw, up)
            blocks = []; types = []
            for b in g.find("CubeBlocks"):
                xsi = [v for k, v in b.attrib.items() if k.endswith("type")]; typ = (xsi[0] if xsi else "MyObjectBuilder_CubeBlock").replace("MyObjectBuilder_", "")
                sub = b.findtext("SubtypeName") or ""; mn = b.find("Min"); mn = np.array([int(mn.get("x", 0)), int(mn.get("y", 0)), int(mn.get("z", 0))]) if mn is not None else np.zeros(3, int)
                o = b.find("BlockOrientation"); f = DIRS.get(o.get("Forward", "Forward") if o is not None else "Forward"); u = DIRS.get(o.get("Up", "Up") if o is not None else "Up")
                s = SZ.get((typ, sub, gs), (1, 1, 1)); F = np.array(f); U = np.array(u); R = np.cross(F, U)
                ext = np.abs(R * s[0]) + np.abs(U * s[1]) + np.abs(F * s[2])   # rotated size along grid axes
                blocks.append((mn, mn + ext - 1)); types.append(typ)
            grids.append(dict(gs=gs, pos=pos, fw=fw, up=up, rt=rt, blocks=blocks, types=types))
        if not grids: continue
        main = max(grids, key=lambda g: len(g["blocks"]) * CUBE[g["gs"]] ** 3)
        axes = np.array([main["rt"], main["up"], -main["fw"]])   # x right, y up, z back (grid axes)
        lo = np.full(3, np.inf); hi = np.full(3, -np.inf)
        for g in grids:
            c = CUBE[g["gs"]]
            for mn, mx in g["blocks"]:
                for corner in ((mn[0] - .5, mn[1] - .5, mn[2] - .5), (mx[0] + .5, mx[1] + .5, mx[2] + .5)):
                    for k in range(8):
                        p = np.array([corner[0] if not k & 1 else (mx[0] + .5 if corner[0] == mn[0] - .5 else mn[0] - .5),
                                      corner[1] if not k & 2 else (mx[1] + .5 if corner[1] == mn[1] - .5 else mn[1] - .5),
                                      corner[2] if not k & 4 else (mx[2] + .5 if corner[2] == mn[2] - .5 else mn[2] - .5)]) * c
                        w = g["pos"] + p[0] * g["rt"] + p[1] * g["up"] - p[2] * g["fw"]
                        l = axes @ w; lo = np.minimum(lo, l); hi = np.maximum(hi, l)
        d = hi - lo; alltypes = [t for g in grids for t in g["types"]]
        rover = any(t == "MotorSuspension" for t in alltypes); thr = any(t == "Thrust" for t in alltypes)
        cls = "rover" if rover else ("ship" if thr else "other")
        res.append((name, os.path.basename(path), cls, main["gs"], round(d[2], 1), round(d[0], 1), round(d[1], 1), sum(len(g["blocks"]) for g in grids), len(grids)))
    return res

if __name__ == "__main__":
    SZ = sizes(sys.argv[1]); print("name\tfile\tclass\tgrid\tlength_m\twidth_m\theight_m\tblocks\tgrids")
    for p in sys.argv[2:]:
        try:
            for r in measure(p, SZ): print("\t".join(str(v) for v in r))
        except Exception as e: print("#", p, e, file=sys.stderr)
