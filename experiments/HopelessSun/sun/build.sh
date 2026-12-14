#!/bin/bash
# HopelessSun: compile against the real game assemblies and Pulsar's Harmony (the .NET Framework 4.8 reference assemblies, as
# Hopeless Water and Hydro). Every .cs in src/ must be in the list and every listed file must exist.
set -e
cd "$(dirname "$0")"
G=${G:-/home/claude/gamebin}
SRC="src/AssemblyInfo.cs src/Brand.cs src/Log.cs src/SunPhysics.cs src/SunShader.cs src/SunImage.cs src/SunGame.cs src/SunRender.cs src/Plugin.cs"
missing=0
for f in src/*.cs; do case " $SRC " in *" $f "*) ;; *) echo "NOT IN THE BUILD LIST: $f"; missing=1 ;; esac; done
for f in $SRC; do [ -f "$f" ] || { echo "IN THE BUILD LIST BUT NOT ON DISK: $f"; missing=1; }; done
[ $missing -eq 0 ] || exit 1
RES=""
[ -f assets/SunDisc.hsun ] && RES="-resource:assets/SunDisc.hsun,HopelessSun.assets.SunDisc.hsun"
HARMONY=${HARMONY:-lib/0Harmony.dll}
FW48=/usr/lib/mono/4.8-api
mcs -langversion:6 -optimize+ -target:library -out:HopelessSun.dll -nostdlib \
  -r:$FW48/Facades/System.Runtime.dll -r:$FW48/Facades/System.IO.dll -r:$G/SharpDX.dll -r:$G/SharpDX.Direct3D11.dll -r:$G/SharpDX.D3DCompiler.dll -r:$G/SharpDX.DXGI.dll -r:$G/netstandard.dll -r:$FW48/mscorlib.dll -r:$FW48/System.dll -r:$FW48/System.Core.dll \
  -r:$G/Sandbox.Common.dll -r:$G/Sandbox.Game.dll -r:$G/Sandbox.Graphics.dll -r:$G/VRage.dll -r:$G/VRage.Game.dll \
  -r:$G/VRage.Library.dll -r:$G/VRage.Math.dll -r:$G/VRage.Render.dll \
  -r:"$HARMONY" $RES $SRC
sha256sum HopelessSun.dll
