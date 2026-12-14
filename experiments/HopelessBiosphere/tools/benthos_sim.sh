#!/bin/sh
# benthos_sim.sh - build and run the bottom-animal tick simulator (Tests/BenthosSim.cs) BEFORE (OLD_BUDGET=1) and AFTER, then the chart and
# map. Needs ~/planets/EarthLike/{0..5}.u16 + detail4.u8 (Keen's EarthLike PNGs, faces front back left right up down; material_detail_4).
# (saved tool, 2026-11-02)   usage: sh tools/benthos_sim.sh <out dir> [seconds]
O=${1:-/tmp/benthos-sim}; SEC=${2:-60}; G=/home/claude/gamebin; S=$(pwd); mkdir -p $O; cp out/HopelessBiosphere.dll $O/
printf '<configuration><dllmap dll="winsqlite3" target="libsqlite3.so.0"/></configuration>\n' > $O/HopelessBiosphere.dll.config
mcs -nologo -unsafe -out:$O/BenthosSim.exe -r:$O/HopelessBiosphere.dll -r:$G/VRage.Math.dll -r:$G/VRage.Library.dll -r:$G/VRage.dll -r:$G/VRage.Game.dll -r:$G/Sandbox.Game.dll -r:System.Core.dll -r:/usr/lib/mono/4.5/Facades/netstandard.dll Tests/BenthosSim.cs Tests/KeenShape.cs || exit 1
cd $O
OLD_BUDGET=1 SECONDS=$SEC MONO_PATH=$G mono BenthosSim.exe $S/Data/eco_templates.csv $S/Data/benthos.csv before > before.log 2>&1
SECONDS=$SEC MONO_PATH=$G mono BenthosSim.exe $S/Data/eco_templates.csv $S/Data/benthos.csv after > after.log 2>&1; rc=$?
python3 $S/tools/benthos_simchart.py after after before > /dev/null
tail -1 before.log; tail -1 after.log; exit $rc
