# fish_build_mwm.py - every HS_Fish_*.bin in a folder -> .mwm with Keen's exporter (mwmtool), the _LOD1/_LOD2 files as levels of
# their base model at distances that grow with the fish: LOD1 at max(8 m, 25 L), LOD2 at max(20 m, 60 L) (GAME CHOICE: a 0.4 m pike
# changes at 10 m and 24 m). (saved tool)   usage: python3 fish_build_mwm.py <dir> <waves csv>
import sys, os, glob, subprocess
D, CSV = sys.argv[1], sys.argv[2]
L = {int(l.split(",")[0]): float(l.split(",")[2]) for l in open(CSV) if not l.startswith("#")}
TPL = "/home/claude/seabed/reef/HS_UrchinRock.mwm"; env = dict(os.environ, MONO_PATH="/home/claude/gamebin"); n = 0
for b in sorted(glob.glob(os.path.join(D, "HS_Fish_*.bin"))):
    name = os.path.basename(b)[:-4]; lods = ""
    if "_LOD" not in name and os.path.exists(os.path.join(D, name + "_LOD1.bin")):
        ln = L[int(name.split("_")[2])]
        lods = "Models\\%s_LOD1:%d,Models\\%s_LOD2:%d" % (name, max(8, round(25 * ln)), name, max(20, round(60 * ln)))
    r = subprocess.run(["mono", "/home/claude/seabed/mwmtool/MwmTool.exe", "build", TPL, os.path.abspath(b), os.path.abspath(os.path.join(D, name + ".mwm"))],
                       env=dict(env, MWM_LODS=lods), capture_output=True, text=True)
    if r.returncode != 0 or "built" not in r.stdout: print("FAIL", name, r.stdout[-300:], r.stderr[-300:]); sys.exit(1)
    n += 1
print("built", n, "models in", D)
