#!/bin/sh
# Build HopelessBiosphere against the game's own assemblies and the EXACT .NET Framework 4.8 API (mono's 4.8-api reference
# assemblies): a call the game's runtime does not have is a compile error here, not a crash at load (2026-10-31: String.Split(char)).
# Data and the small card textures go inside the DLL as resources "HS/<path>". The models and their textures (Mod/Models,
# Mod/Textures) are installed beside it (the DLL reached 28.8 MB); their list Mod/assets.txt (path size fnv64) goes in the DLL and
# the plugin checks the files at start. (saved tool)  usage: sh build.sh [outdir]
G=${G:-/home/claude/gamebin}; A=${A:-/usr/lib/mono/4.8-api}; O=${1:-out}; mkdir -p $O   # G: the game's Bin64 (with 0Harmony.dll); A: .NET 4.8 reference assemblies
python3 tools/asset_list.py Mod > Mod/assets.txt || exit 1
R=""; for f in Data/HopelessBiosphere_VoxelMaterials.template.sbc Data/fish_waves.csv Data/fish_eco.csv Data/eco_templates.csv Data/benthos.csv Data/landcover.csv Textures/Seabed/*.dds Mod/Data/*.sbc Mod/assets.txt; do R="$R -resource:$f,HS/$f"; done
mcs -nologo -optimize+ -unsafe -nostdlib -noconfig -target:library -out:$O/HopelessBiosphere.dll $R -r:$A/mscorlib.dll -r:$A/System.dll -r:$A/System.Core.dll -r:$A/System.Xml.dll -r:$A/Facades/netstandard.dll -r:$A/Facades/System.Runtime.dll -r:$G/0Harmony.dll -r:$G/Sandbox.Game.dll -r:$G/VRage.Game.dll -r:$G/VRage.dll -r:$G/VRage.Library.dll -r:$G/VRage.Math.dll -r:$G/VRage.Render.dll -r:$G/Sandbox.Common.dll -r:$G/SharpDX.dll -r:$G/SharpDX.Direct3D11.dll -r:$G/SharpDX.DXGI.dll Core/*.cs Core/Animals/*.cs Core/Settlement/*.cs Core/People/*.cs Game/*.cs
