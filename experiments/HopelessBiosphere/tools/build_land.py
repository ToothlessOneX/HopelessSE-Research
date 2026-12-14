# build_land.py - one command for HopelessBiosphere land plants: LOD0 + LOD1 meshes (make_tree.py / make_grasses.py), far LOD2 billboards
# (make_impostor.py, rendered from the built LOD0), then Keen's exporter (MwmTool) for every .mwm with the LOD chain on LOD0, then a read-back of
# every .mwm by Keen's importer (KelpModelCheck). Stops on the first failure. (saved tool, 2026-11-03)
# LOD switch distances (GAME CHOICE, from Keen's measured trees: LOD1 20 m, LOD2 65-150 m, LOD3 300-450 m; our LOD0 ~= Keen's LOD1 in tris):
#   trees (>2.5 m): LOD1 40 m, billboard 200 m;  shrubs (0.7-2.5 m): 20 m / 80 m;  grasses: 10 m / 40 m.
# usage: python3 build_land.py <out dir> tree|grass <Species> [Species ...]
import sys, os, glob, subprocess, json
OUT, KIND, SPECIES = os.path.abspath(sys.argv[1]), sys.argv[2], sys.argv[3:]
T = "/home/claude/seabed/tools"; TPL = "/home/claude/seabed/reef/HS_UrchinRock.mwm"; TEXDIR = "Textures\\Land"
env = dict(os.environ, MONO_PATH="/home/claude/gamebin")
def run(cmd, extra=None, need=None):
    r = subprocess.run(cmd, env=dict(env, **(extra or {})), capture_output=True, text=True, cwd=OUT)
    if r.returncode != 0 or (need and need not in r.stdout): print("FAIL", " ".join(cmd[:3]), r.stdout[-400:], r.stderr[-600:]); sys.exit(1)
    return r.stdout
def mwm(name, lods=""):
    run(["mono", "/home/claude/seabed/mwmtool/MwmTool.exe", "build", TPL, os.path.join(OUT, name + ".bin"), os.path.join(OUT, name + ".mwm")], {"MWM_LODS": lods}, "built")
    o = run(["mono", "/home/claude/seabed/Tests/KelpModelCheck.exe", os.path.join(OUT, name + ".mwm"), os.path.join(OUT, name + ".dump")])
    return sum(int(l.rsplit(" ", 1)[1]) for l in o.splitlines() if " tris " in l)
os.makedirs(OUT, exist_ok=True); report = {}
gen = os.path.join(T, "make_tree.py" if KIND == "tree" else "make_grasses.py"); lodvar = "TREE_LOD" if KIND == "tree" else "GRASS_LOD"
for sp in SPECIES:
    run(["python3", gen, OUT, TEXDIR, sp], {lodvar: "1"}); run(["python3", gen, OUT, TEXDIR, sp], {lodvar: "0"})   # LOD0 last: its info json is the one read below
    names = sorted(os.path.basename(b)[:-4] for b in glob.glob(os.path.join(OUT, "HS_%s*.bin" % sp)) if "_LOD" not in b)
    names = [n for n in names if n == "HS_" + sp or n.startswith("HS_%s_" % sp) or n == "HS_%sDry" % sp]
    for n in names: mwm(n)                                                    # LOD0 first (no chain yet): the billboard is rendered from it
    run(["python3", os.path.join(T, "make_impostor.py"), OUT, sp, TEXDIR] + names)
    for n in names:
        H = json.load(open(os.path.join(OUT, "tree_info.json" if KIND == "tree" else "grasses_info.json"))).get(n, {}).get("height", 0.0) if KIND == "tree" else 0.0
        d1, d2 = (40, 200) if H > 2.5 else (20, 80) if KIND == "tree" else (10, 40)
        t1 = mwm(n + "_LOD1"); t2 = mwm(n + "_LOD2")
        t0 = mwm(n, "Models\\%s_LOD1:%d,Models\\%s_LOD2:%d" % (n, d1, n, d2))
        report[n] = {"tris": [t0, t1, t2], "switch_m": [d1, d2]}; print(n, report[n])
json.dump(report, open(os.path.join(OUT, "lod_report_%s.json" % "_".join(SPECIES)[:60]), "w"), indent=1)
