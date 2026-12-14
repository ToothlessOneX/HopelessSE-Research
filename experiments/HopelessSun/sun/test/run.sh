#!/bin/bash
# Hopeless Sun's checks: the physics (game-free) and the shader on a real Direct3D 11 device, then the game's own compiler on it.
set -e
cd "$(dirname "$0")"
G=${G:-/home/claude/gamebin}; FW48=/usr/lib/mono/4.8-api
[ "${1:-}" = "-n" ] || ../build.sh >/dev/null
cp ../HopelessSun.dll .
[ gpu/sunps.exe -nt gpu/sunps.c ] || x86_64-w64-mingw32-gcc -O2 -o gpu/sunps.exe gpu/sunps.c -ld3d11
mcs -langversion:6 -out:SunCheck.exe -nostdlib -r:$G/netstandard.dll -r:$FW48/mscorlib.dll -r:$FW48/System.dll -r:$FW48/System.Core.dll -r:$G/VRage.Math.dll -r:$G/VRage.Library.dll -r:$G/SharpDX.dll -r:$G/SharpDX.Direct3D11.dll -r:$G/VRage.Render.dll -r:HopelessSun.dll SunCheck.cs 2>&1 | grep -v warning || true
rc=0
xvfb-run -a -s "-screen 0 640x480x24" env MONO_PATH=$G:. mono SunCheck.exe || rc=1
./shadergate.sh || rc=1
[ $rc -eq 0 ] && echo "ALL CHECKS PASS" || echo "SOME CHECKS FAILED"
exit $rc
