#!/bin/bash
# GPU work bench: the cloud draw on lavapipe over five views. Usage: gpubench.sh <spliced.hlsl> <tag>
export VK_ICD_FILENAMES=/usr/share/vulkan/icd.d/lvp_icd.json
cd "$(dirname "$0")"; cp "$1" /tmp/spliced.hlsl
OUT=${OUT:-/tmp/hv/bench}; mkdir -p $OUT
for v in "200 35" "200 8" "1300 5" "5000 -20" "90000 -90"; do
  set -- $v
  r=$(timeout 1500 python3 render_clouds.py alt=$1 pitch=$2 out=$OUT/$TAG-$1-$2.png 2>&1 | grep -E "GPU WORK|brighter")
  echo "alt $1 pitch $2: $(echo $r | tr '\n' ' ')"
done
