#!/bin/sh
# run_tests.sh - compile every HopelessBiosphere suite against one built DLL and run the headless ones. (saved tool, 2026-11-01)
# SQLite: the plugin P/Invokes "winsqlite3" (Windows); here HopelessBiosphere.dll.config maps it to libsqlite3.so.0.
# usage: sh tools/run_tests.sh <dir with HopelessBiosphere.dll>        exit code = number of failed suites
D=$(cd ${1:-out} && pwd); S=$(pwd); G=/home/claude/gamebin; W=$(mktemp -d); cp $D/HopelessBiosphere.dll $W/
cat > $W/HopelessBiosphere.dll.config <<'EOF'
<configuration><dllmap dll="winsqlite3" target="libsqlite3.so.0"/></configuration>
EOF
R="-r:$W/HopelessBiosphere.dll -r:$G/VRage.Math.dll -r:$G/VRage.Library.dll -r:$G/VRage.dll -r:$G/VRage.Game.dll -r:$G/Sandbox.Game.dll -r:$G/0Harmony.dll -r:System.Core.dll -r:/usr/lib/mono/4.5/Facades/netstandard.dll -r:Mono.Posix.dll"
T="$S/Data/eco_templates.csv"; E="$S/Data/fish_eco.csv"; fails=0
TL=$W/times.tsv; : > $TL
run() { n=$1; shift; t0=$(date +%s.%N)
  if ! mcs -nologo -unsafe -out:$W/$n.exe $R $S/Tests/$n.cs > $W/$n.build 2>&1; then echo "BUILD FAIL $n"; cat $W/$n.build | head -5; fails=$((fails+1)); printf '%s\tBUILD_FAIL\t0\n' $n >> $TL; return; fi
  ( cd $W && MONO_PATH=$G timeout 900 mono $n.exe "$@" > $W/$n.out 2>&1 ); rc=$?
  t=$(echo "$(date +%s.%N) - $t0" | bc); st=PASS; [ $rc -ne 0 ] && st=FAIL; grep -q "^SKIP" $W/$n.out && st=SKIP; printf '%s\t%s\t%.1f\n' $n $st $t >> $TL
  last=$(tail -1 $W/$n.out); echo "rc=$rc  $n: $last  (TIME $t s)"; [ $rc -ne 0 ] && { grep -E "^FAIL|Exception" $W/$n.out | head -5; fails=$((fails+1)); }
}
run UnderwaterCoverCheck
run FishWorldCheck
run EcoWebCheck $T $E
run EcoSaveCheck $T $E $W/eco
run FishLedgerCheck $E $W/ledger
run FishSaveCheck $E
run FishPatchCheck
run FishNameCheck
run SwapDepthCheck
run FishCrowdCheck $T $E
run ProbeCheck $T
run BenthosCheck $T $S/Data/benthos.csv
mcs -nologo -target:library -out:$W/ClockStubWater.dll -r:$G/VRage.Math.dll -r:/usr/lib/mono/4.5/Facades/netstandard.dll $S/Tests/ClockStub.cs > $W/ClockStub.build 2>&1 || echo "BUILD FAIL ClockStub"
run ClockCheck $W/ClockStubWater.dll $W/HopelessBiosphere.dll
run RenameCheck $W/HopelessBiosphere.dll
OR=/tmp/claude-0/-home-claude/15287707-1f62-5a70-9e41-ec91bd1baff1/scratchpad/oreraw; [ -d "$OR" ] || { mkdir -p $W/oreraw; OR=$W/oreraw; python3 $S/tools/ore_pack.py ${KEEN_MAT:-/mnt/user-data/uploads/Content/Data/PlanetDataFiles/EarthLike} ${ORE_OURS:-/tmp/claude-0/-home-claude/15287707-1f62-5a70-9e41-ec91bd1baff1/scratchpad/orelayout} $W/check.hbore --raw $OR > /dev/null; }
run OreLayoutCheck $W/HopelessBiosphere.dll $S/Mod/Ore/EarthLike.hbore $OR
run OrePatchCheck $W/HopelessBiosphere.dll $G/Sandbox.Game.dll
run StandCheck
run AnimalCrowdCheck $S/Mod
run WildCellCheck
# v0.57.0: our coyote model (Core/Animals/EnergyPack.cs) against measured coyote numbers
run CoyoteCheck
# v0.59.0: the animals' measured response to the player (Core/Animals/Response.cs)
run ResponseCheck
# v0.60.0: the wolf simulation joined to the wild layer (Core/Animals/WildPacks.cs): binding, save, feeding, kills, generations
run WildPacksCheck
# v0.62.0: the test research facility plan (Core/Settlement/StationPlan.cs) on flat, sloped and rough ground
run StationCheck $W/station.json
# v0.63.0: the test town plan (Core/Settlement/TownPlan.cs): cells, pillars, exits and IBC travel distance
run TownCheck $W/town.json
# v0.64.0: the generated functional settlement (Core/Settlement/TownGen.cs): mounts, sealed rooms, conveyors, power, wind, sun, code, seeds
run TownGenCheck $W/towngen.json
# v0.65.0: the city of independent, linked, multi-story buildings (Core/Settlement/CityGen.cs), 10-100 buildings
run CityGenCheck $W/city.json
# v0.67.0: the GOAP planner for the city's NPCs (Core/People/Goap.cs) against an exhaustive reference; HE's planner is the baseline
run GoapCheck
# v0.67.0: the city's residents over a simulated week against the US time-use survey (Core/People/Nav.cs, Residents.cs)
run PeopleCheck
run CitySitesCheck
# v0.62.1: every block of the facility (and the town) is held to the grid by mount points (the game splits off blocks that are not)
CB=${SE_CONTENT:-/mnt/user-data/uploads/Content}/Data/CubeBlocks; if [ -f $W/station.json ] && [ -d $CB ]; then t0=$(date +%s.%N); if python3 $S/tools/station_mounts.py $W/station.json $CB > $W/StationMounts.out 2>&1; then st=PASS; else st=FAIL; fails=$((fails+1)); cat $W/StationMounts.out; fi; printf 'StationMounts\t%s\t%.1f\n' $st $(echo "$(date +%s.%N) - $t0" | bc) >> $TL; echo "StationMounts: $st ($(head -1 $W/StationMounts.out))"; else echo "SKIP StationMounts (no plan or no CubeBlocks)"; fi
if [ -f $W/town.json ] && [ -d $CB ]; then if python3 $S/tools/station_mounts.py $W/town.json $CB > $W/TownMounts.out 2>&1; then echo "TownMounts: PASS ($(head -1 $W/TownMounts.out))"; else fails=$((fails+1)); echo "TownMounts: FAIL"; cat $W/TownMounts.out; fi; fi
# v0.56.0: the land-animal simulation core merged from HopelessWolves (Core/Animals): its own ten suites, unchanged, on our DLL
for t in Sim Biology Away Prey Thirst Body Near Tame Young Seen; do cp $S/Tests/Animals/$t.cs $W/Animal$t.cs; done
arun() { n=Animal$1; t0=$(date +%s.%N)
  if ! mcs -nologo -out:$W/$n.exe -r:$W/HopelessBiosphere.dll $W/$n.cs > $W/$n.build 2>&1; then echo "BUILD FAIL $n"; head -5 $W/$n.build; fails=$((fails+1)); printf '%s\tBUILD_FAIL\t0\n' $n >> $TL; return; fi
  ( cd $W && MONO_PATH=$G timeout 900 mono $n.exe > $W/$n.out 2>&1 ); rc=$?
  t=$(echo "$(date +%s.%N) - $t0" | bc); st=PASS; [ $rc -ne 0 ] && st=FAIL; printf '%s\t%s\t%.1f\n' $n $st $t >> $TL
  echo "rc=$rc  $n: $(grep -c PASS $W/$n.out) checks pass, $(grep -c FAIL $W/$n.out) fail  (TIME $t s)"; [ $rc -ne 0 ] && { grep -E "FAIL|Exception" $W/$n.out | head -5; fails=$((fails+1)); }
}
for t in Sim Biology Away Prey Thirst Body Near Tame Young Seen; do arun $t; done
# v0.41.0 land biomes: Core/LandCover.cs + Core/WhittakerTable.cs + Hopeless Water's own Manifest.cs (sources, unchanged) on Water's real v6 manifest
WS=${WATER_SRC:-/home/claude/hopelesswater/projects/water/src}; C=${SE_CONTENT:-/mnt/user-data/uploads/Content}/Data; t0=$(date +%s.%N)
if mcs -nologo -optimize+ -langversion:7 -out:$W/LandCoverCheck.exe $S/Tests/LandCoverCheck.cs $S/Core/LandCover.cs $S/Core/WhittakerTable.cs $WS/worlds/Manifest.cs -r:$G/VRage.Math.dll -r:$G/VRage.Library.dll -r:System.Core.dll -r:/usr/lib/mono/4.5/Facades/netstandard.dll > $W/LandCoverCheck.build 2>&1; then
  ( cd $W && MONO_PATH=$G timeout 900 mono LandCoverCheck.exe $S/Data/landcover.csv $S/biome/earthlike_v7.hhyd $C/VoxelMaterials_planetary.sbc $C/PlanetGeneratorDefinitions.sbc > $W/LandCoverCheck.out 2>&1 ); rc=$?
  t=$(echo "$(date +%s.%N) - $t0" | bc); st=PASS; [ $rc -ne 0 ] && { st=FAIL; fails=$((fails+1)); grep "^FAIL" $W/LandCoverCheck.out | head -5; }; printf 'LandCoverCheck\t%s\t%.1f\n' $st $t >> $TL; echo "rc=$rc  LandCoverCheck: $(tail -1 $W/LandCoverCheck.out)  (TIME $t s)"
else echo "BUILD FAIL LandCoverCheck"; head -5 $W/LandCoverCheck.build; fails=$((fails+1)); printf 'LandCoverCheck\tBUILD_FAIL\t0\n' >> $TL; fi
# v0.42.0 tree map: Core/ForestPlan.cs + LandCover + Water's Manifest.cs on EarthLike's real heightmap and Keen's green channel
t0=$(date +%s.%N); mkdir -p $W/green; python3 -c "
import numpy as np, sys; from PIL import Image
for f in ['front','back','left','right','up','down']: np.array(Image.open(sys.argv[1] + '/%s_mat.png' % f).convert('RGB'))[..., 1].copy().tofile(sys.argv[2] + '/%s_green.raw' % f)
" ${SE_CONTENT:-/mnt/user-data/uploads/Content}/Data/PlanetDataFiles/EarthLike $W/green
if mcs -nologo -optimize+ -langversion:7 -out:$W/ForestMapCheck.exe $S/Tests/ForestMapCheck.cs $S/Core/ForestPlan.cs $S/Core/LandCover.cs $S/Core/WhittakerTable.cs $WS/worlds/Manifest.cs -r:$G/VRage.Math.dll -r:$G/VRage.Library.dll -r:System.Core.dll -r:/usr/lib/mono/4.5/Facades/netstandard.dll > $W/ForestMapCheck.build 2>&1; then
  ( cd $W && MONO_PATH=$G timeout 900 mono ForestMapCheck.exe $S/Data/landcover.csv $S/biome/earthlike_v7.hhyd ${PLANETS:-/home/claude/planets}/EarthLike $W/green $G/Sandbox.Game.dll > $W/ForestMapCheck.out 2>&1 ); rc=$?
  t=$(echo "$(date +%s.%N) - $t0" | bc); st=PASS; [ $rc -ne 0 ] && { st=FAIL; fails=$((fails+1)); grep "^FAIL" $W/ForestMapCheck.out | head -5; }; printf 'ForestMapCheck\t%s\t%.1f\n' $st $t >> $TL; echo "rc=$rc  ForestMapCheck: $(tail -1 $W/ForestMapCheck.out)  (TIME $t s)"
else echo "BUILD FAIL ForestMapCheck"; head -5 $W/ForestMapCheck.build; fails=$((fails+1)); printf 'ForestMapCheck\tBUILD_FAIL\t0\n' >> $TL; fi
t0=$(date +%s.%N); python3 $S/tools/ore_verify.py $S/Mod/Ore ${SE_CONTENT:-/mnt/user-data/uploads/Content}/Data/PlanetDataFiles ${SE_CONTENT:-/mnt/user-data/uploads/Content}/Data/PlanetGeneratorDefinitions.sbc > $W/OreVerify.out 2>&1; rc=$?
t=$(echo "$(date +%s.%N) - $t0" | bc); st=PASS; [ $rc -ne 0 ] && { st=FAIL; fails=$((fails+1)); grep "^FAIL" $W/OreVerify.out; }; printf 'OreVerify\t%s\t%.1f\n' $st $t >> $TL; echo "rc=$rc  OreVerify: $(grep -c ^PASS $W/OreVerify.out) planets pass  (TIME $t s)"
t0=$(date +%s.%N); SE_CONTENT=${SE_CONTENT:-/mnt/user-data/uploads/Content} python3 $S/tools/land_verify.py $S > $W/LandVerify.out 2>&1; rc=$?
t=$(echo "$(date +%s.%N) - $t0" | bc); st=PASS; [ $rc -ne 0 ] && { st=FAIL; fails=$((fails+1)); grep "^FAIL" $W/LandVerify.out; }; printf 'LandVerify\t%s\t%.1f\n' $st $t >> $TL; echo "rc=$rc  LandVerify: $(tail -1 $W/LandVerify.out)  (TIME $t s)"
# v0.53.0 stand generator: Core/StandGen.cs on Keen's real EarthLike surface with the plugin's LandCover (density S1 vs 430/ha BCI)
t0=$(date +%s.%N)
if mcs -nologo -optimize+ -unsafe -langversion:7 -out:$W/StandGenSim.exe $S/Tests/StandGenSim.cs $S/Tests/KeenShape.cs $S/Core/StandGen.cs $S/Core/LandCover.cs $S/Core/WhittakerTable.cs $WS/worlds/Manifest.cs -r:$G/VRage.Math.dll -r:$G/VRage.Library.dll -r:$G/VRage.dll -r:$G/VRage.Game.dll -r:$G/Sandbox.Game.dll -r:System.Core.dll -r:/usr/lib/mono/4.5/Facades/netstandard.dll > $W/StandGenSim.build 2>&1; then
  ( cd $W && SPOTS=0.08 TREESLOPE=45 TICKSIM_PLANET=${PLANETS:-/home/claude/planets}/EarthLike MONO_PATH=$G timeout 900 mono StandGenSim.exe $S/Data/landcover.csv $S/biome/earthlike_v7.hhyd $W/stand 12 > $W/StandGenSim.out 2>&1 ); rc=$?
  t=$(echo "$(date +%s.%N) - $t0" | bc); st=PASS; [ $rc -ne 0 ] && { st=FAIL; fails=$((fails+1)); grep "^FAIL" $W/StandGenSim.out | head -5; }; printf 'StandGenSim\t%s\t%.1f\n' $st $t >> $TL; echo "rc=$rc  StandGenSim: $(tail -1 $W/StandGenSim.out)  (TIME $t s)"
else echo "BUILD FAIL StandGenSim"; head -5 $W/StandGenSim.build; fails=$((fails+1)); printf 'StandGenSim\tBUILD_FAIL\t0\n' >> $TL; fi
# v0.53.1 /bio goto: the grid scan (Core/LandCover.CellBiome) on Water's real manifest
t0=$(date +%s.%N)
if mcs -nologo -optimize+ -langversion:7 -out:$W/BiomeGoCheck.exe $S/Tests/BiomeGoCheck.cs $S/Core/LandCover.cs $S/Core/WhittakerTable.cs $WS/worlds/Manifest.cs -r:$G/VRage.Math.dll -r:$G/VRage.Library.dll -r:System.Core.dll -r:/usr/lib/mono/4.5/Facades/netstandard.dll > $W/BiomeGoCheck.build 2>&1; then
  ( cd $W && MONO_PATH=$G timeout 900 mono BiomeGoCheck.exe $S/Data/landcover.csv $S/biome/earthlike_v7.hhyd > $W/BiomeGoCheck.out 2>&1 ); rc=$?
  t=$(echo "$(date +%s.%N) - $t0" | bc); st=PASS; [ $rc -ne 0 ] && { st=FAIL; fails=$((fails+1)); grep "^FAIL" $W/BiomeGoCheck.out | head -5; }; printf 'BiomeGoCheck\t%s\t%.1f\n' $st $t >> $TL; echo "rc=$rc  BiomeGoCheck: $(tail -1 $W/BiomeGoCheck.out)  (TIME $t s)"
else echo "BUILD FAIL BiomeGoCheck"; head -5 $W/BiomeGoCheck.build; fails=$((fails+1)); printf 'BiomeGoCheck\tBUILD_FAIL\t0\n' >> $TL; fi
echo "outputs in $W"; python3 $S/tools/testmaint.py $TL $S/Tests/history.tsv; echo "SUITES FAILED: $fails"; [ $fails -eq 0 ] && [ -z "$KEEP" ] && rm -rf $W && echo "(outputs removed: all passed; KEEP=1 keeps them)"; exit $fails
