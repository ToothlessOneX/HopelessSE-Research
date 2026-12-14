#!/bin/bash
# THE CROWD SHADER GATE (v0.54.0): the crowd draws through the game's GENERIC INSTANCING, whose vertex input the game builds at run time
# (MyGenericInstanceComponent: TEXCOORD matrix_row0..2 + colormask; TRANSFER: __instance_matrix = construct_matrix_43(...), __colormask =
# input.colormask). fishgate.sh cannot set those (its defines take no spaces), so the generic variant failed there for the game's own
# file as well (X4000 __instance_matrix). Here the same declarations are written at the top of a copy of each pasted file, and the
# game's own file and ours are compiled with USE_GENERIC_INSTANCING in the G-buffer and depth passes. PASS: both compile, and ours
# carries the VAT (the resource name HS_Vat is in its bytecode) while the game's does not. Needs fishgate.sh's output dir. (saved test)
set -u; W=${1:-$(ls -dt /tmp/tmp.*/SH/_fish 2>/dev/null | head -1 | sed 's#/SH/_fish##')}; [ -d "$W/SH/_fish" ] || { echo "CROWD GATE FAIL (run fishgate.sh first)"; exit 1; }
cd $W; P=$(echo $W | sed 's#/#\\#g'); export WINEDEBUG=-all; rc=0
HEAD='#define VERTEX_COMPONENTS_DECLARATIONS float4 position : POSITION; float4 normal : NORMAL; float2 texcoord0 : TEXCOORD0; float4 tangent4 : TANGENT; float4 matrix_row0 : TEXCOORD1; float4 matrix_row1 : TEXCOORD2; float4 matrix_row2 : TEXCOORD3; float4 colormask : TEXCOORD4;
#define TRANSFER_VERTEX_COMPONENTS __position_object = unpack_position_and_scale(input.position); __normal = unpack_normal(input.normal); __texcoord0 = input.texcoord0; __tangent = unpack_tangent_sign(input.tangent4); __instance_matrix = construct_matrix_43(input.matrix_row0, input.matrix_row1, input.matrix_row2); __colormask = input.colormask;'
for m in ${CROWD_MATS:-Standard AlphaMasked}; do
  for who in game fish; do { echo "$HEAD"; cat SH/_fish/${who}_$m.hlsl; } > SH/_fish/gen_${who}_$m.hlsl; done
  for pass in "RENDERING_PASS=0" "RENDERING_PASS=1 DEPTH_ONLY"; do
    for who in game fish; do
      r=$(FXC_PROFILE=vs_5_0 FXC_DEFINES="$pass USE_GENERIC_INSTANCING" FXC_DUMP=$W/dump_$who.bin timeout 600 wine fxcgate.exe d3dcompiler_47.dll "Z:$P\\SH" "Z:$P\\SH\\_fish\\gen_${who}_$m.hlsl" __vertex_shader 2>&1 | tr -d '\r' | grep -v "^$" | grep -v "warning X3556")
      last=$(echo "$r" | tail -1); vat=no; [ -f dump_$who.bin ] && grep -q "HS_Vat" dump_$who.bin && vat=yes; rm -f dump_$who.bin
      echo "$m [$pass] $who: $last  VAT in bytecode: $vat"
      echo "$last" | grep -q "^1 of 1 variants compiled" || { echo "$r" | head -3; echo "  FAIL does not compile"; rc=1; }
      [ $who = fish ] && [ $vat != yes ] && { echo "  FAIL our shader does not read the VAT"; rc=1; }
      [ $who = game ] && [ $vat != no ] && { echo "  FAIL control carries HS_Vat"; rc=1; }
    done
  done
done
[ $rc -eq 0 ] && echo "CROWD GATE PASS" || echo "CROWD GATE FAIL"; exit $rc
