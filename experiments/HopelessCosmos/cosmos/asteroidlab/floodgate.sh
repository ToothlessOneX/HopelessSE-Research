#!/bin/bash
# THE GPU FLOOD'S COMPILE GATE (2026-11-10): the game's own d3dcompiler_47.dll compiles plugin/src/World/GpuFlood.cs's kernels (cs_5_0, both
# entries) under wine, as MyShaderCompiler would; a broken copy must fail (the control). Uses Waters' fxcgate.c. Exit 0 only if both hold.
set -u
cd "$(dirname "$0")"
DLL=${D3DC:-/mnt/user-data/uploads/Bin64/d3dcompiler_47.dll}
command -v wine >/dev/null && command -v x86_64-w64-mingw32-gcc >/dev/null && [ -f "$DLL" ] || { echo "FLOOD GATE NOT RUN: needs $DLL, wine and mingw"; exit 2; }
W=$(mktemp -d); trap 'rm -rf $W' EXIT
python3 - "$W" <<'PY'
import sys
s=open('../plugin/src/World/GpuFlood.cs').read(); i=s.index('public const string Source = @"')+31; j=s.index('";',i)
src=s[i:j].replace('""','"'); open(sys.argv[1]+'/BrickFlood.hlsl','w').write(src); open(sys.argv[1]+'/Broken.hlsl','w').write(src.replace('float t = ga','float t = gaX'))
PY
x86_64-w64-mingw32-gcc -O2 -o $W/fxcgate.exe ../../waters/test/water/fxcgate.c || { echo "FLOOD GATE FAIL (build)"; exit 1; }
cp "$DLL" $W/; P=$(echo $W | sed 's#/#\\#g'); export WINEDEBUG=-all; rc=0
for e in 0 1; do out=$(cd $W && FXC_PROFILE=cs_5_0 FXC_DEFINES="F_E=$e" timeout 300 wine fxcgate.exe d3dcompiler_47.dll "Z:$P" "Z:$P\\BrickFlood.hlsl" __compute_shader 2>&1 | tr -d '\r'); echo "$out" | grep -q "1 of 1 variants compiled" || { echo "FLOOD GATE FAIL (kernel $e): $out"; rc=1; }; done
out=$(cd $W && FXC_PROFILE=cs_5_0 FXC_DEFINES="F_E=0" timeout 300 wine fxcgate.exe d3dcompiler_47.dll "Z:$P" "Z:$P\\Broken.hlsl" __compute_shader 2>&1 | tr -d '\r'); echo "$out" | grep -q "0 of 1 variants compiled" || { echo "FLOOD GATE FAIL (the broken copy compiled)"; rc=1; }
[ $rc = 0 ] && echo "FLOOD GATE PASS (both kernels compile with the game's compiler; the broken copy fails)"; exit $rc
