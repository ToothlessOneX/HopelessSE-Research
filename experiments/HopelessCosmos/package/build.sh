#!/bin/bash
# THE PACKAGE BUILD (2026-11-08): Hopeless Cosmos + Hopeless Waters + Hopeless Biosphere -> one DLL (HopelessCosmos.dll), define PACKAGE.
# The same sources as the three standalone builds (cosmos/plugin/build.sh, waters/build.sh, biosphere/build.sh) and the same resources,
# each source file compiled once (Cosmos used to compile Biosphere's Core files into itself: here they come from Biosphere).
# Also builds the two standalones (Waters, Biosphere) from the same tree as a drift check, unless NOSTANDALONE=1.
# usage: G=<game Bin64 with 0Harmony.dll> bash build.sh [outdir]     Biosphere's Mod/ (models, textures) must be at biosphere/Mod (2.2 GB,
# not in the repo: the D: pack HopelessBiosphere-src-*.tgz); its list Mod/assets.txt goes into the DLL.
set -e
cd "$(dirname "$0")"; P=$(pwd)
G=${G:-/home/claude/gamebin}; A=/usr/lib/mono/4.8-api; O=$(mkdir -p ${1:-out} && cd ${1:-out} && pwd)
W=$P/../waters; C=$P/../cosmos; B=$P/../biosphere; L=$C/asteroidlab
[ -d $B/Mod ] || { echo "biosphere/Mod is missing (unpack the D: pack's Mod/ there)"; exit 1; }
(cd $B && python3 tools/asset_list.py Mod > Mod/assets.txt)

SRC="$P/src/Package.cs $P/src/AssemblyInfo.cs"
# Waters (as waters/build.sh, without its AssemblyInfo.cs)
SRC="$SRC $W/Credit.cs $W/BiosphereCompatibility.cs $W/Plugin.cs $(find $W/src -name '*.cs' | sort | tr '\n' ' ')"
# Cosmos (as cosmos/plugin/build.sh, without its AssemblyInfo.cs and without the Biosphere Core files it compiled in)
SRC="$SRC $(ls $C/plugin/src/*.cs | grep -v AssemblyInfo.cs | tr '\n' ' ') $C/plugin/src/Sun/*.cs $C/plugin/src/World/*.cs"
for f in PlanetPlan PlanClimate PlanRivers CosmosGround CosmosVoxels CosmosBounds TerrainTiles CosmosControl CosmosIcebergs TerrainRefine CosmosManifest CosmosHydro CosmosCaves CosmosCommon PlanetMaterials CosmosOre GroundSdf GroundBricks GuardCore GroundMesh; do SRC="$SRC $L/$f.cs"; done
# Biosphere (as biosphere/build.sh, without its AssemblyInfo.cs)
SRC="$SRC $B/Core/*.cs $B/Core/Animals/*.cs $B/Core/Settlement/*.cs $B/Core/People/*.cs $(ls $B/Game/*.cs | grep -v AssemblyInfo.cs | tr '\n' ' ')"

RES=""; NAMES=""
add() { RES="$RES -resource:$1,$2"; NAMES="$NAMES
$2"; }
for f in $(find $W/assets/embedded -type f | sort); do add $f $(basename $f); done
for f in $W/shaders/water/*; do add $f HopelessWater.shaders.$(basename $f); done
add $W/shaders/BillboardWater.hlsli HopelessWorlds.shaders.BillboardWater.hlsli
add $C/plugin/assets/SunDisc.hsun HopelessSun.assets.SunDisc.hsun
add $B/Data/landcover.csv HopelessCosmos.assets.landcover.csv
for f in Data/HopelessBiosphere_VoxelMaterials.template.sbc Data/fish_waves.csv Data/fish_eco.csv Data/eco_templates.csv Data/benthos.csv Data/landcover.csv Textures/Seabed/*.dds Mod/Data/*.sbc Mod/assets.txt; do (cd $B; for g in $f; do echo $g; done) | while read g; do echo "$B/$g HS/$g"; done > /tmp/pkg_bio_res.txt; while read a b; do add $a $b; done < /tmp/pkg_bio_res.txt; done
dup=$(echo "$NAMES" | grep -v '^$' | sort | uniq -d); [ -z "$dup" ] || { echo "DUPLICATE RESOURCE NAMES: $dup"; exit 1; }

mcs -nologo -langversion:latest -optimize+ -unsafe -nostdlib -noconfig -target:library -out:$O/HopelessCosmos.dll -define:PACKAGE -define:COSMOS_PLUGIN \
  -nowarn:0168,0169,0219,0414,0649,0162,0618 \
  -r:$A/mscorlib.dll -r:$A/System.dll -r:$A/System.Core.dll -r:$A/System.Xml.dll -r:$A/System.Drawing.dll -r:$A/Facades/System.Runtime.dll -r:$A/Facades/System.IO.dll -r:$G/netstandard.dll \
  -r:$G/0Harmony.dll -r:$G/SharpDX.dll -r:$G/SharpDX.Direct3D11.dll -r:$G/SharpDX.D3DCompiler.dll -r:$G/SharpDX.DXGI.dll -r:$G/SharpDX.XAudio2.dll \
  -r:$G/Sandbox.Common.dll -r:$G/Sandbox.Game.dll -r:$G/Sandbox.Graphics.dll -r:$G/VRage.dll -r:$G/VRage.Audio.dll -r:$G/VRage.Game.dll -r:$G/VRage.Library.dll \
  -r:$G/VRage.Math.dll -r:$G/VRage.Render.dll -r:$G/VRage.NativeWrapper.dll -r:$G/HavokWrapper.dll $RES $SRC
cp $P/HopelessCosmos.xml $O/
sha256sum $O/HopelessCosmos.dll
if [ "$NOSTANDALONE" != "1" ]; then
  echo "drift check: the standalone builds from the same tree"
  (cd $W && G=$G bash build.sh > /tmp/pkg_waters.txt 2>&1) && echo "  Waters standalone OK" || { echo "  WATERS STANDALONE FAILED (/tmp/pkg_waters.txt)"; exit 1; }
  (cd $B && G=$G sh build.sh $O/standalone-biosphere > /tmp/pkg_bio.txt 2>&1) && echo "  Biosphere standalone OK" || { echo "  BIOSPHERE STANDALONE FAILED (/tmp/pkg_bio.txt)"; exit 1; }
fi
