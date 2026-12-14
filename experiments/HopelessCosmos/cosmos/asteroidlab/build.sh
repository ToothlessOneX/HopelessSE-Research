#!/bin/bash
# build.sh: compiles AsteroidLab against the game's DLLs.   G=<game Bin64 copy> ./build.sh
G=${G:?set G to the game Bin64 folder (copy)}
cd "$(dirname "$0")"
BIO=${BIO:-../../biosphere}; WS=${WATER_SRC:-../../waters/src/Worlds}   # Biosphere Core and Waters' manifest reader, compiled in unchanged
mcs -nostdlib -r:$G/netstandard.dll -r:/usr/lib/mono/4.5/mscorlib.dll -r:/usr/lib/mono/4.5/System.dll -r:/usr/lib/mono/4.5/System.Core.dll -r:/usr/lib/mono/4.5/System.Xml.dll \
  -r:$G/VRage.Game.dll -r:$G/VRage.Math.dll -r:$G/VRage.Library.dll -r:$G/VRage.dll -r:$G/VRage.NativeWrapper.dll -r:/usr/lib/mono/4.5/System.Drawing.dll -unsafe -r:/usr/lib/mono/4.5/Facades/netstandard.dll -langversion:7 -out:AsteroidLab.exe AsteroidLab.cs GroundSdf.cs GroundBricks.cs GuardCore.cs GroundMesh.cs MeshCheck.cs EditCheck.cs CcdCheck.cs Prof.cs PlanetBody.cs PlanetMaterials.cs PlanetPlan.cs PlanClimate.cs PlanRivers.cs CosmosGround.cs CosmosVoxels.cs CosmosManifest.cs CosmosCaves.cs CosmosCommon.cs CosmosLab.cs RiverCheck.cs Bench.cs StreamSim.cs CosmosBounds.cs ClipSim.cs PlantCheck.cs CosmosIcebergs.cs TerrainRefine.cs TerrainTiles.cs CosmosControl.cs GroundScan.cs CosmosOre.cs OreCheck.cs CaveCheck.cs \
  $BIO/Core/LandCover.cs $BIO/Core/WhittakerTable.cs $BIO/Core/SeabedPlan.cs $WS/Manifest.cs
