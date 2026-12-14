# coralpatch_build_mwm.py - HS_CoralCrest/Slope/Deep(.bin, _LOD1, _LOD2) from tools/make_coralpatch.py -> .mwm with Keen's exporter (mwmtool),
# LOD1 at 25 m and LOD2 at 60 m (GAME CHOICE, v0.31.0: the rebuilt patches carry 45-130k triangles at LOD0, so LOD0 only near; the old patches
# used 40 / 90 m at 16-34k). Stops on a model whose triangles would be culled (tools/benthos_build_mwm.front_share). (saved tool, 2026-11-02)
# usage: python3 coralpatch_build_mwm.py <dir>
import sys, os, subprocess, importlib.util
D = sys.argv[1]; HERE = os.path.dirname(os.path.abspath(__file__))
src = open(os.path.join(HERE, "benthos_build_mwm.py")).read(); fs_src = src[src.index("import struct"):src.index("for b in sorted")]
ns = {}; exec(fs_src, ns); front_share = ns["front_share"]
TPL = "/home/claude/seabed/reef/HS_UrchinRock.mwm"; env = dict(os.environ, MONO_PATH="/home/claude/gamebin"); n = 0
for name in ("HS_CoralCrest", "HS_CoralSlope", "HS_CoralDeep"):
    for suf, lods in (("", "Models\\%s_LOD1:25,Models\\%s_LOD2:60" % (name, name)), ("_LOD1", ""), ("_LOD2", "")):
        b = os.path.join(D, name + suf + ".bin"); fs = front_share(b)
        if fs < 0.95: print("FAIL", name + suf, "only %.0f %% of triangles face out" % (fs * 100)); sys.exit(1)
        r = subprocess.run(["mono", "/home/claude/seabed/mwmtool/MwmTool.exe", "build", TPL, os.path.abspath(b), os.path.abspath(os.path.join(D, name + suf + ".mwm"))],
                           env=dict(env, MWM_LODS=lods), capture_output=True, text=True)
        if r.returncode != 0 or "built" not in r.stdout: print("FAIL", name + suf, r.stdout[-300:], r.stderr[-300:]); sys.exit(1)
        n += 1; print(name + suf, "front %.3f" % fs)
print("built", n, "models in", D)
