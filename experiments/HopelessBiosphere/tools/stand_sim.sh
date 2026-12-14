#!/bin/sh
# stand_sim.sh - build and run the stand generator simulator (Tests/StandGenSim.cs: Core/StandGen.cs on Keen's real EarthLike surface,
# the plugin's own LandCover biome/ground), then render one sector from the shipped models. (saved tool, 2026-11-03)
# usage: sh tools/stand_sim.sh <out dir> <dumps dir> [sector to render]      env SPOTS=0.08 TREESLOPE=45 SECTORS=12 BIOME=tropical
S=$(pwd); G=/home/claude/gamebin; WS=${WATER_SRC:-/home/claude/hopelesswater/projects/water/src}; O=$1; mkdir -p $O
mcs -nologo -optimize+ -unsafe -langversion:7 -out:$O/StandGenSim.exe Tests/StandGenSim.cs Tests/KeenShape.cs Core/StandGen.cs Core/LandCover.cs Core/WhittakerTable.cs $WS/worlds/Manifest.cs -r:$G/VRage.Math.dll -r:$G/VRage.Library.dll -r:$G/VRage.dll -r:$G/VRage.Game.dll -r:$G/Sandbox.Game.dll -r:System.Core.dll -r:/usr/lib/mono/4.5/Facades/netstandard.dll 2>&1 | grep -v warning
( cd $O && SPOTS=${SPOTS:-0.08} TREESLOPE=${TREESLOPE:-45} MONO_PATH=$G mono StandGenSim.exe $S/Data/landcover.csv $S/biome/earthlike_v7.hhyd sim ${SECTORS:-12} ); rc=$?
n=${3:-1}; BIOME=${BIOME:-tropical} PLACE=$O/sim/items_$n.csv GROUND=$O/sim/ground_$n.f32 python3 tools/render_savanna.py . $2 $O/stand_$n.png
exit $rc
