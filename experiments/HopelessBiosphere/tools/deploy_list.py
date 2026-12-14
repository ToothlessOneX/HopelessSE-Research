#!/usr/bin/env python3
"""deploy_list.py (2026-11-05). Stages the files of one HopelessBiosphere release for device_commit_files: copies the built DLL and every
crowd model / json / texture under Mod newer than a stamp file into /mnt/user-data/outputs/<tag>/ and prints the commit list as JSON
(the VAT is left out: it goes by SendUserFile + fileUuid, it is too big for a staged commit). Saved tool.
usage: python3 tools/deploy_list.py <tag> <stamp file> <old dll mtimeMs>      (run from the repo root)"""
import os, sys, json, shutil
tag, stamp, mt = sys.argv[1], sys.argv[2], float(sys.argv[3])
t0 = os.path.getmtime(stamp); O = "/mnt/user-data/outputs/" + tag; shutil.rmtree(O, ignore_errors=True); os.makedirs(O + "/Models"); os.makedirs(O + "/Textures")
M = r"<USERPROFILE>\AppData\Roaming\SpaceEngineers\HopelessBiosphere\Mod"
shutil.copy("out/HopelessBiosphere.dll", O)
files = [{"stagedPath": O + "/HopelessBiosphere.dll", "devicePath": r"<USERPROFILE>\Documents\Pulsar-v2.3.1\Legacy\Local\HopelessBiosphere\HopelessBiosphere.dll", "expectedMtimeMs": mt}]
for sub, dev in (("Models", "\\Models\\"), ("Textures/Crowd", "\\Textures\\Crowd\\")):
    for f in sorted(os.listdir("Mod/" + sub)):
        p = "Mod/" + sub + "/" + f
        if f == "HS_Crowd.vat" or os.path.getmtime(p) <= t0 or not (f.startswith("HS_Crowd_") or sub != "Models"): continue
        d = O + "/" + sub.split("/")[0] + "/" + f; shutil.copy(p, d); files.append({"stagedPath": d, "devicePath": M + dev + f})
print(json.dumps(files))
print(len(files), "files", file=sys.stderr)
