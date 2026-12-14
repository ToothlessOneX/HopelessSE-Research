#!/bin/bash
# Per the standing rule: previews are GIFs, not stills. A still cannot show
# advection, shear, shimmer or crawl - and advection is the whole point of
# this change, so a still would hide exactly what needs checking.
#   anim_sky.sh <tag> <frames> <dt seconds> <camera altitude m> [bias]
set -e
cd "$(dirname "$0")/.."
TAG=${1:-sky}; N=${2:-12}; DT=${3:-20}; CAM=${4:-200}; BIAS=${5:--0.40}
rm -f /tmp/hvf_*.png
for i in $(seq 0 $((N-1))); do
  T=$(python3 -c "print($i*$DT)")
  HV_W=${HV_W:-320} HV_H=${HV_H:-180} python3 tools/cpu_sky.py 7000 0.35 $BIAS $CAM $T $(printf '/tmp/hvf_%03d.png' $i) >/dev/null
  printf '  frame %d/%d  t=%ss\n' $((i+1)) $N "$T"
done
python3 - "$TAG" <<'PY'
import sys, glob
from PIL import Image
fs=sorted(glob.glob('/tmp/hvf_*.png'))
ims=[Image.open(f).convert('P', palette=Image.ADAPTIVE, colors=128) for f in fs]
out='/tmp/hv/%s.gif'%sys.argv[1]
ims[0].save(out, save_all=True, append_images=ims[1:], duration=120, loop=0, optimize=True)
print("  wrote", out, len(ims), "frames")
PY
