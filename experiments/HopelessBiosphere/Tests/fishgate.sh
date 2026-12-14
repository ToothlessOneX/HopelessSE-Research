#!/bin/bash
# THE FISH SHADER GATE: every Geometry material vertex shader, as the built plugin would compile it, is compiled with the GAME'S OWN
# d3dcompiler_47.dll under wine (vs_5_0, __vertex_shader, optimisation level 3), in every pass the game draws meshes in
# (GBuffer, Depth with DEPTH_ONLY, Forward, Highlight) and every combination of the instancing/skinning flags below.
# CONTROL: the game's own file compiles the same way, or the variant is not counted. NEGATIVE: a broken branch must fail.
# fxcgate.c is Hopeless Hydro's driver (test/fxcgate.c), copied. (saved test)
set -u; cd "$(dirname "$0")"
SRC=${SHADERS:-/mnt/user-data/uploads/Content/Shaders}; DLL=${D3DC:-/mnt/user-data/uploads/Bin64/d3dcompiler_47.dll}; G=/home/claude/gamebin
W=$(mktemp -d); x86_64-w64-mingw32-gcc -O2 -o $W/fxcgate.exe fxcgate.c || { echo "FISH GATE FAIL (build driver)"; exit 1; }
cp "$DLL" $W/; cp -r "$SRC" $W/SH
cp ../out/HopelessBiosphere.dll .   # the tests load the DLL beside them
mcs -nologo -r:../out/HopelessBiosphere.dll -r:$G/VRage.dll -r:/usr/lib/mono/4.8-api/Facades/netstandard.dll -out:FishShaderGate.exe FishShaderGate.cs || exit 1
MONO_PATH=$G:../out mono FishShaderGate.exe "$SRC" ../Data/fish_waves.csv $W/SH/_fish > $W/gen.out 2>&1; cat $W/gen.out; grep -q "GENERATION PASS" $W/gen.out || { echo "FISH GATE FAIL (generation)"; exit 1; }
export WINEDEBUG=-all; P=$(echo $W | sed 's#/#\\#g')
one() { (cd $W && FXC_PROFILE=vs_5_0 FXC_DEFINES="$2" timeout 900 wine fxcgate.exe d3dcompiler_47.dll "Z:$P\\SH" "Z:$P\\SH\\_fish\\$1" __vertex_shader ${3:-} 2>&1 | tr -d '\r' | grep -v "^$"); }
FLAGS=${FISH_FLAGS:-"USE_SIMPLE_INSTANCING USE_GENERIC_INSTANCING USE_SKINNING"}   # FISH_FLAGS / FISH_ONLY narrow a run (merge-instancing check)
rc=0; ok=0; untested=0
for f in $W/SH/_fish/fish_*.hlsl; do m=$(basename $f .hlsl); m=${m#fish_}
  if [ -n "${FISH_ONLY:-}" ] && ! echo " $FISH_ONLY " | grep -q " $m "; then continue; fi
  for pass in "RENDERING_PASS=0" "RENDERING_PASS=1 DEPTH_ONLY" "RENDERING_PASS=2" "RENDERING_PASS=3"; do
    g=$(one game_$m.hlsl "$pass" "$FLAGS" | tail -1); r=$(one fish_$m.hlsl "$pass" "$FLAGS" | tail -1)
    gf=$(echo "$g" | grep -o "[0-9]* of [0-9]* failed" ); rf=$(echo "$r" | grep -o "[0-9]* of [0-9]* failed")
    echo "$m [$pass]  game: $g   fish: $r"
    if [ "$g" != "$r" ]; then echo "  FAIL differs from the game's own"; rc=1; else ok=$((ok+1)); fi
  done
done
n=$(one neg_Standard.hlsl "RENDERING_PASS=0" "" | tail -1); echo "negative: $n"
echo "$n" | grep -q "^0 of 1 variants compiled" || { echo "FAIL the broken branch compiled"; rc=1; }
n=$(one neg_Crowd.hlsl "RENDERING_PASS=0" "" | tail -1); echo "negative crowd: $n"
echo "$n" | grep -q "^0 of 1 variants compiled" || { echo "FAIL the broken crowd branch compiled"; rc=1; }
bash "$(pwd)/crowdgate.sh" $W || rc=1   # v0.54.0: the generic-instancing variant with the game's own vertex input (the crowd)
echo "groups equal to the game's: $ok"; [ $rc -eq 0 ] && echo "FISH GATE PASS" || echo "FISH GATE FAIL"; exit $rc
