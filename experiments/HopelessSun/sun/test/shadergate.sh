#!/bin/bash
# THE SUN'S SHADER THROUGH THE GAME'S OWN COMPILER: d3dcompiler_47.dll from the game's Bin64 under wine, with the game's shader root for
# its includes (Common.hlsli, Frame.hlsli), vertex (vs_5_0, __vertex_shader) and pixel (ps_5_0, __pixel_shader), the source exactly as the
# BUILT DLL writes it. NEGATIVE CONTROL: a copy with one broken line must not compile.
set -u
cd "$(dirname "$0")"
SRC=${SHADERS:-/mnt/user-data/uploads/Content/Shaders}; DLL=${D3DC:-/mnt/user-data/uploads/Bin64/d3dcompiler_47.dll}; G=${G:-/home/claude/gamebin}
FW48=/usr/lib/mono/4.8-api
cp ../HopelessSun.dll .
mcs -langversion:6 -out:ShaderOut.exe -nostdlib -r:$G/netstandard.dll -r:$FW48/mscorlib.dll -r:$FW48/System.dll -r:HopelessSun.dll ShaderOut.cs 2>&1 | grep -v warning
W=$(mktemp -d); x86_64-w64-mingw32-gcc -O2 -o $W/gpufxc.exe gpufxc.c || { echo "SHADER GATE FAIL (build)"; exit 1; }
cp "$DLL" $W/; cp -r "$SRC" $W/SH
MONO_PATH=$G:. mono ShaderOut.exe $W/SH/_sun.hlsl $W/SH/_sun-broken.hlsl
export WINEDEBUG=-all; P=$(echo $W | sed 's#/#\\#g')
run() { (cd $W && FXC_PROFILE=$3 timeout 1200 wine gpufxc.exe d3dcompiler_47.dll "Z:$P\\SH" "Z:$P\\SH\\$1" $2 2>&1 | tr -d '\r' | grep -v "^$"); }
rc=0
for e in "__vertex_shader vs_5_0" "__pixel_shader ps_5_0"; do set -- $e
  o=$(run _sun.hlsl $1 $2); echo "the sun $2: $(echo "$o" | tail -1)"
  [ "$(echo "$o" | tail -1)" = "1 of 1 variants compiled" ] || { echo "$o" | grep -E "error|FAIL" | head -8; rc=1; }
done
b=$(run _sun-broken.hlsl __pixel_shader ps_5_0 | tail -1); echo "negative control, a broken copy: $b"; [ "$b" = "0 of 1 variants compiled" ] || rc=1
rm -rf $W
[ $rc -eq 0 ] && echo "SHADER GATE PASS" || echo "SHADER GATE FAIL"
exit $rc
