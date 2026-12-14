#!/bin/bash
# Rebuild the plugin (embeds shaders/), then run the REAL Shaders.Splice over Water's
# flattened cloud and light files from the user's PC. Out: $1 (clouds) $2 (light)
set -e
S=/tmp/claude-0/-home-claude/b4832aad-5259-5d97-9e6b-4bef1ed79805/scratchpad
cd /home/claude/hv/plugin && ./build.sh >/dev/null
G=/home/claude/gamebin; FW=/usr/lib/mono/4.8-api
PLUG=$(grep '^PLUG=' build.sh | sed 's/PLUG="//; s/"$//')
mcs -target:exe -out:$S/splicenow.exe -langversion:6 -lib:$FW -nostdlib -r:$FW/mscorlib.dll -r:$FW/System.dll -r:$FW/System.Core.dll $(for d in netstandard 0Harmony VRage VRage.Game VRage.Library VRage.Math VRage.Render VRage.Render11 Sandbox.Common Sandbox.Game SpaceEngineers.Game Sandbox.Graphics SharpDX SharpDX.Direct3D11; do printf -- "-r:$G/$d.dll "; done) $PLUG ../src/*.cs $S/SpliceNow.cs 2>&1 | grep -E "error" || true
cd $S && MONO_PATH=$G mono splicenow.exe /mnt/user-data/uploads/SpaceEngineers/HopelessWater/Shaders/Fog/Transparent_Clouds_Clouds.hlsl /mnt/user-data/uploads/SpaceEngineers/HopelessWater/Shaders/Fog/Lighting_LightDir.hlsl $1 $2
