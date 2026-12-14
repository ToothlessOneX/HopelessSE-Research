"""
HLSL (the engine's own source) -> SPIR-V -> GLSL 450, ready for the harness.

The point of this file is that NOTHING here rewrites the engine's shader
logic. The source goes in, a compiler turns it into SPIR-V, a decompiler turns
that into GLSL, and the GPU runs it. Where a Python reimplementation drifts
silently, this either compiles or fails loudly.
"""
import os, re, subprocess, sys, tempfile
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from prep import prepare

STAGE = {"vs": ("vert", "__vertex_shader"), "ps": ("frag", "__pixel_shader"),
         "cs": ("comp", "__compute_shader")}


def compile_stage(root, src, stage, defines=None, keep=None):
    """Returns (glsl_text, log). Raises with the compiler's own message."""
    gstage, entry = STAGE[stage]
    text, log = prepare(root, src, defines)
    tmp = keep or tempfile.mkdtemp(prefix="hvsh_")
    os.makedirs(tmp, exist_ok=True)
    base = os.path.join(tmp, os.path.basename(src).replace('.hlsl', '') + "_" + stage)
    hlsl, spv, glsl = base + ".hlsl", base + ".spv", base + ".glsl"
    open(hlsl, 'w', encoding='utf-8').write(text)

    # D3D gives b#, t#, s# separate register spaces; Vulkan has one. The
    # shifts keep them apart, and vkdraw.py uses the same numbers, so a
    # cbuffer at b1 is always binding 1 and a texture at t1 is always 101.
    r = subprocess.run(["glslangValidator", "-V", "-D", "-S", gstage,
                        # glslang keeps the HLSL entry name in the SPIR-V, and
                        # Vulkan then cannot find "main". Rename at compile
                        # time so every module has one predictable entry.
                        "-e", "main", "--source-entrypoint", entry,
                        "--shift-ubo-binding", "0",
                        "--shift-texture-binding", "100",
                        "--shift-sampler-binding", "200",
                        "--shift-ssbo-binding", "300",
                        "--shift-image-binding", "400",
                        "-o", spv, hlsl],
                       capture_output=True, text=True)
    if r.returncode != 0:
        raise RuntimeError("HLSL->SPIR-V failed for %s (%s):\n%s"
                           % (os.path.basename(src), stage, r.stdout + r.stderr))
    log.append("glslang: %s -> SPIR-V ok" % entry)

    # The SPIR-V is what runs. No decompile step, so nothing between the
    # engine's HLSL and the GPU can quietly reinterpret it.
    blob = open(spv, 'rb').read()
    log.append("SPIR-V %d bytes" % len(blob))
    return blob, log


if __name__ == "__main__":
    root, src, stage = sys.argv[1], sys.argv[2], sys.argv[3]
    defs = dict(d.split('=', 1) for d in sys.argv[4:]) if len(sys.argv) > 4 else {}
    try:
        blob, log = compile_stage(root, src, stage, defs, keep="/tmp/hv/headless/out")
        print("OK  %s %s" % (os.path.basename(src), stage))
        for l in log:
            print("    " + l)
    except RuntimeError as e:
        print("FAIL " + str(e)[:1800]); sys.exit(1)
