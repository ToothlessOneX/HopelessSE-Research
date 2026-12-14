#!/bin/bash
# Everything this harness assumes about the game, re-measured.
#
# Run it before trusting a frame. The reason it exists: a harness that has
# quietly drifted from the engine is worse than no harness, because its output
# looks authoritative. Each check below is something that, if wrong, would
# produce a plausible but false picture.
set -e
cd "$(dirname "$0")"
C=/mnt/user-data/uploads/common--SpaceEngineers/Content/Shaders
fail=0

echo "=== 1. matrix packing: does a cbuffer matrix reach the shader as FXC packs it? ==="
python3 - <<'PY' || fail=1
import numpy as np, vulkan as vk, vkcore, vkdraw, draw
from compile import compile_stage
S='calib'
vs,_=compile_stage(S,S+'/matrix.hlsl','vs'); ps,_=compile_stage(S,S+'/matrix.hlsl','ps')
c=vkcore.Ctx(8,8); t=vkdraw.Target(c,fmt=vk.VK_FORMAT_R16G16B16A16_SFLOAT,depth=False)
b=draw.Binder(c).ubo(1,np.arange(16,dtype=np.float32))
vb,_,_=c.buffer(np.array([[-1,-1,0,1],[3,-1,0,1],[-1,3,0,1]],np.float32),
                vk.VK_BUFFER_USAGE_VERTEX_BUFFER_BIT)
attrs=[vk.VkVertexInputAttributeDescription(0,0,vk.VK_FORMAT_R32G32B32A32_SFLOAT,0)]
p=vkdraw.Pipeline(c,t,vs,ps,b.layout_bindings(),vertex_stride=16,vertex_attrs=attrs,
                  blend='none',depth_test=False)
draw.run(c,t,p,b.allocate(p.dsl),vbuf=vb,count=3)
px=t.pixels()[4,4]
ok = abs(px[0]-3)<1e-3 and abs(px[1]-0)<1e-3 and abs(px[2]-8)<1e-3
print(("  PASS" if ok else "  FAIL")+"  _41=%g _11=%g _13=%g (column-major, as FXC)"%tuple(px[:3]))
raise SystemExit(0 if ok else 1)
PY

echo "=== 2. the engine's shaders still compile ==="
for s in "$C/Transparent/Clouds/Clouds.hlsl" "$C/Transparent/Atmosphere/AtmosphereVS.hlsl"; do
  python3 compile.py "$C" "$s" ps >/dev/null 2>&1 || python3 compile.py "$C" "$s" vs >/dev/null 2>&1 \
    && echo "  PASS  $(basename $s)" || { echo "  FAIL  $(basename $s)"; fail=1; }
done

echo "=== 3. the SPLICED shader - what actually ships - compiles both stages ==="
for st in vs ps; do
  python3 compile.py "$C" /tmp/spliced.hlsl $st >/dev/null 2>&1 \
    && echo "  PASS  spliced $st" || { echo "  FAIL  spliced $st"; fail=1; }
done

echo "=== 4. constant buffers reflect with the engine's own field names ==="
python3 - <<'PY' || fail=1
import reflect
b=reflect.parse('out/spliced_ps.spv')
want=["frame_.Environment.view_matrix","frame_.Light.directionalLightVec",
      "frame_.Screen.resolution","frame_.frameTime"]
ok=all(w in b["Frame"].fields for w in want) and b["CloudsConstants"].fields["World"][0]==0 \
   and b["CloudsConstants"].fields["Color"][0]==128
print(("  PASS" if ok else "  FAIL")+"  Frame %d fields / %d bytes, CloudsConstants World@0 Color@128"
      %(len(b["Frame"].fields), b["Frame"].size))
raise SystemExit(0 if ok else 1)
PY

echo "=== 5. a frame renders and is not blank ==="
python3 - <<'PY' || fail=1
import render_clouds, numpy as np
px=render_clouds.render(cam_alt=200, pitch_deg=35, w=160, h=90,
                        out='/tmp/hv_check.png')
ok = px.mean()>0.01 and (px.sum(-1)>0.4).mean()>0.001
print(("  PASS" if ok else "  FAIL")+"  frame has content")
raise SystemExit(0 if ok else 1)
PY


echo "=== 6. RENDER AT THE GAME'S RESOLUTION, and measure the disc, not the frame ==="
# The distance LOD is driven by the PIXEL FOOTPRINT, so the render resolution
# is a physical parameter of this shader and not a quality setting. Rendering
# small does not give a smaller picture of the same sky; it gives a different
# sky. Measured at 90 km, same build, only the resolution changing:
#
#     256x144  0.0%   512x288  0.5%   960x540  6.3%   1920x1080  8.8%
#
# The first of those was once reported as "the planet is nearly invisible from
# orbit" and sent a whole session chasing a bug that was not there.
python3 - <<'PY2' || fail=1
import os, sys
sys.path.insert(0, ".")
import render_clouds, disc
SHELL = render_clouds.SHELL
alt = 150000.0
out = "/tmp/hv/headless/check_orbit.png"
# THROUGH THE ENGINE'S OWN TONEMAP (post.py), because the reference this is
# compared against is a tonemapped photograph. Measured 2026-10-25: this moves
# the answer from 37.5 to 35.1 per cent, so the missing tonemap was NOT the
# explanation for the gap - which is worth knowing, because it was the
# obvious suspect.
render_clouds.render(cam_alt=alt, pitch_deg=-90.0, w=1920, h=1080, out=out,
                     tonemap=True)
r = disc.whiteness(out, SHELL, render_clouds.SEA + alt)
print("  white: %.1f%% of the disc   (Earth reference %.1f%%)"
      % (100 * r["white_of_disc"], 100 * r["earth_white_of_disc"]))
lo, hi = 0.10, 0.32
if not (lo <= r["white_of_disc"] <= hi):
    print("  FAIL  outside %.0f-%.0f%% of the disc" % (100*lo, 100*hi)); raise SystemExit(1)
print("  PASS  the planet is as white as the Earth reference, within half an octave")
PY2

echo "=== ground snow: the shipping shader function, run and measured ==="
python3 snowtest/check.py 2>/dev/null | sed 's/^/  /' | grep -E "PASS|FAIL|ALL|passed" || fail=1
python3 snowtest/check.py >/dev/null 2>&1 || fail=1

echo "=== 7. the march's sampling: stipple in a still, and shimmer in motion ==="
python3 marchcheck.py 2>/dev/null | grep -E "PASS|FAIL" || fail=1
python3 marchcheck.py >/dev/null 2>&1 || fail=1

echo "=== 8. the weather map's constants match the texture the game loads ==="
python3 typecheck.py || fail=1

echo "=== 9. the harness can tell night from noon ==="
python3 nightcheck.py 2>/dev/null | grep -E "PASS|FAIL" || fail=1
python3 nightcheck.py >/dev/null 2>&1 || fail=1

[ $fail -eq 0 ] && echo "ALL HARNESS CHECKS PASSED" || { echo "HARNESS CHECKS FAILED"; exit 1; }
