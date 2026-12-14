# fish_export_all.py - export every species in Data/fish_waves.csv that has a measured outline: one model per species with LOD1/LOD2
# (fish_export.py), textures named HS_Fish_<row>_cm/_ng/_am.dds in Textures\Fish. Writes <out>/export_log.txt. (saved tool)
# usage: python3 fish_export_all.py <outlines dir> <waves csv> <out dir>
import sys, os, subprocess
OL, CSV, O = sys.argv[1:4]; os.makedirs(O, exist_ok=True)
here = os.path.dirname(os.path.abspath(__file__)); log = open(os.path.join(O, "export_log.txt"), "w")
ok = bad = 0
for l in open(CSV):
    if l.startswith("#") or l.startswith("row"): continue
    r = l.split(","); idx, sp = int(r[0]), r[1]; pre = os.path.join(OL, sp.replace(" ", "_"))
    if not os.path.exists(pre + "_sil.json"): log.write("%03d %s: no outline\n" % (idx, sp)); bad += 1; continue
    if os.path.exists(os.path.join(O, "HS_Fish_%03d_LOD2.bin" % idx)): ok += 1; continue
    p = subprocess.run([sys.executable, os.path.join(here, "fish_export.py"), sp, pre, CSV, O, "Textures\\Fish", "HS_Fish_%03d" % idx], capture_output=True, text=True)
    if p.returncode: log.write("%03d %s: FAIL %s\n" % (idx, sp, p.stderr.strip().splitlines()[-1] if p.stderr.strip() else "?")); bad += 1
    else: log.write(p.stdout); ok += 1
    log.flush()
print("exported", ok, "failed or skipped", bad)
