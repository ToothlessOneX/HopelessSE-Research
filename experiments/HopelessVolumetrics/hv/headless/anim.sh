#!/bin/bash
# Previews are GIFs (standing rule): a still cannot show advection, crawl or
# flicker. These frames come from the ENGINE'S shader, not a model of it.
set -e
cd "$(dirname "$0")"
N=${1:-8}; DT=${2:-25}; ALT=${3:-200}; PITCH=${4:-35}; TAG=${5:-engine}
rm -f /tmp/hvr_*.png
for i in $(seq 0 $((N-1))); do
  T=$(python3 -c "print($i*$DT)")
  python3 render_clouds.py alt=$ALT pitch=$PITCH w=480 h=270 t=$T \
      out=$(printf '/tmp/hvr_%03d.png' $i) >/dev/null
  printf '  frame %d/%d t=%ss\n' $((i+1)) $N "$T"
done
python3 - "$TAG" <<'PY'
import sys, glob
from PIL import Image
fs=sorted(glob.glob('/tmp/hvr_*.png'))
ims=[Image.open(f).convert('P', palette=Image.ADAPTIVE, colors=128) for f in fs]
out='/tmp/hv/headless/%s.gif'%sys.argv[1]
ims[0].save(out, save_all=True, append_images=ims[1:], duration=140, loop=0, optimize=True)
print("  wrote", out, len(ims), "frames")
PY
