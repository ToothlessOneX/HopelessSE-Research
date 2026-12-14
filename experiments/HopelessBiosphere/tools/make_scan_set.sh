#!/bin/sh
# make_scan_set.sh - build every scan-based seabed texture set into Mod/Textures/Voxels (v0.21, 2026-11-01). (saved tool)
# Tile sizes: SeaSand from its measured ripples (11 ripples a scan, current ripples ~0.2 m: Soulsby 1997); the rest GAME CHOICE, judged
# from the previews (ambientCG publishes no physical size). LakeRock: the dry grass in the gaps (4.8 % of the scan) becomes lake-bed
# periphyton/silt, olive-brown (photos: Tahoe Environmental Research Center, Vesi.fi periphyton).
# usage: sh tools/make_scan_set.sh [previews dir]
S=research/scans; O=Mod/Textures/Voxels; P=${1:-preview/scans}; mkdir -p $P
run() { python3 -I tools/scan_material.py $S/$1 $O $2 --tile $3 $4 $5 && python3 -I tools/make_far.py $O $2 && mv $O/$2_lit_preview.png $O/$2_view.png $P/; }
run Ground093A SeaSand      2.2
run Ground060  SeagrassSand 3.0
run Ground027  BeachSand    3.0
# v0.23: subtidal rock with its living cover (tools/rock_cover.py: JNCC biotope cover, colours measured from diver photos)
python3 -I tools/rock_cover.py $S/Rock062 research/made/KelpRock KelpRock kelp && run ../made/KelpRock KelpRock 4.0
python3 -I tools/rock_cover.py $S/Rock062 research/made/CircRock CircRock circ && run ../made/CircRock CircRock 4.0
run Rocks007   LakeRock     4.0 --replace-hue 25,75,0.30,0.24,0.22,0.15
run Ground051  LakeBed      3.0
echo ALL DONE
