#!/bin/bash
# Compile the HV payload on its own, against stub declarations copied from the
# ENGINE'S OWN Clouds.hlsl and Frame.hlsli, and fail on any error.
#
# Why this exists: a shader that does not compile shows up in game as no clouds
# at all, which looks exactly like every other way this can fail, and costs a
# launch to find out. The first run of this caught HvDensity reading
# layerScale - a variable that only exists in the pixel shader.
#
# The engine's D3DX headers cannot be parsed by glslang (hlsl_precise), and
# they are not ours to change; the payload is, so the payload is what is
# checked.
set -e
cd "$(dirname "$0")/.."
SRC=${1:-/tmp/spliced.hlsl}
python3 - "$SRC" <<'PY'
import sys
src = open('shaders/Clouds_HV.hlsl').read()
a = src.index('HV PAYLOAD BEGIN'); b = src.index('HV PAYLOAD END')
pay = src[src.index('\n', a) + 1 : src.rindex('\n', 0, b)]
sp = open(sys.argv[1]).read().split('\n')
cut = next(i for i, l in enumerate(sp) if 'HV PAYLOAD BEGIN' in l)
defs = ''.join(l + '\n' for l in sp[:cut] if l.startswith('#define HV_'))
assert defs.count('#define') >= 15, "injected defines missing: %d" % defs.count('#define')
open('/tmp/hv_payload_check.hlsl', 'w').write(
    open('tools/engine_stubs.hlsl').read() + '\n' + defs + '\n' + pay + '\n')
print("  payload %d chars, %d injected defines" % (len(pay), defs.count('#define')))
PY
out=$(glslangValidator -V -D -S frag -e __pixel_shader /tmp/hv_payload_check.hlsl 2>&1)
if echo "$out" | grep -q "ERROR"; then
  echo "$out" | head -12; echo "PAYLOAD DOES NOT COMPILE"; exit 1
fi
echo "  payload compiles to SPIR-V with no errors"
