# benthos_build_mwm.py - every HS_Benthos_*.bin (tools/make_benthos.py) -> .mwm with Keen's exporter (mwmtool), with its _LOD1 at 40 % of the
# animal's show radius (Core/BenthosPlan.ShowRadius = 150 sizes, 4-25 m; GAME CHOICE). (saved tool, 2026-11-02)
# usage: python3 benthos_build_mwm.py <dir> <Data/benthos.csv>
import sys, os, glob, subprocess
D, CSV = sys.argv[1], sys.argv[2]
size = {l.split(",")[3]: float(l.split(",")[5]) for l in open(CSV) if l.strip() and not l.startswith("#")}
TPL = "/home/claude/seabed/reef/HS_UrchinRock.mwm"; env = dict(os.environ, MONO_PATH="/home/claude/gamebin"); n = 0
import struct, numpy as np
def front_share(path):
    """Share of triangles whose stored order points along the vertex normals: the game's front (HS_UrchinRock: 98 %). Probe for culled models."""
    b = open(path, "rb").read(); n = struct.unpack_from("<i", b, 0)[0]; o = 4
    P = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12; N = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12 + n * 56
    npart = struct.unpack_from("<i", b, o)[0]; o += 4; I = []
    for _ in range(npart):
        for _ in range(2): o += 4 + struct.unpack_from("<i", b, o)[0]
        k = struct.unpack_from("<i", b, o)[0]; o += 4
        for _ in range(2 * k): o += 4 + struct.unpack_from("<i", b, o)[0]
        for _ in range(2): o += 4 + struct.unpack_from("<i", b, o)[0]
        ni = struct.unpack_from("<i", b, o)[0]; o += 4; I.append(np.frombuffer(b, "<i4", ni, o)); o += ni * 4
    I = np.concatenate(I).reshape(-1, 3); c = np.cross(P[I[:, 1]] - P[I[:, 0]], P[I[:, 2]] - P[I[:, 0]]); a = np.linalg.norm(c, axis=1) > 1e-14; return float(((c * N[I].mean(1)).sum(1)[a] > 0).mean())   # zero-area triangles are not drawn
for b in sorted(glob.glob(os.path.join(D, "HS_Benthos_*.bin"))):
    name = os.path.basename(b)[:-4]; lods = ""; fs = front_share(b)
    if fs < 0.95: print("FAIL", name, "only %.0f %% of triangles face out (would be culled in game)" % (fs * 100)); sys.exit(1)
    if "_LOD" not in name and os.path.exists(os.path.join(D, name + "_LOD1.bin")):
        model = name[len("HS_Benthos_"):].rsplit("_", 1)[0]; show = max(4, min(25, 150 * size[model]))
        lods = "Models\\%s_LOD1:%d" % (name, max(2, round(0.4 * show)))
    r = subprocess.run(["mono", "/home/claude/seabed/mwmtool/MwmTool.exe", "build", TPL, os.path.abspath(b), os.path.abspath(os.path.join(D, name + ".mwm"))],
                       env=dict(env, MWM_LODS=lods), capture_output=True, text=True)
    if r.returncode != 0 or "built" not in r.stdout: print("FAIL", name, r.stdout[-300:], r.stderr[-300:]); sys.exit(1)
    n += 1
print("built", n, "models in", D)
