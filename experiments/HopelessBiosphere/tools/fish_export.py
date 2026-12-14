# fish_export.py - write a fish as the game's model: body (MESH, opaque) + fins (ALPHA_MASKED, double-sided) from fish_model.build,
# in metres at the species length, snout at z = -L/2 (forward is -Z in the game), y up, sideways = x. One model per species:
# the material's WindScale = -(row + 1) tells the GPU body wave (Game/FishShader.cs) the species row; WindFrequency = the beat (Hz) from
# Data/fish_waves.csv. Each fish's phase and rate come from its key colour; the shared add-map HS_Fish_add.dds (alpha 0) stops tinting. (saved tool)
# usage: python3 fish_export.py <species> <outline prefix> <waves csv> <out dir> <texture dir in mod, e.g. Textures\Fish> <tex name>
import sys, os, json, struct, numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); import fish_model as FM
def vnormals(P, I):
    N = np.zeros_like(P); tri = I.reshape(-1, 3); a, b, c = P[tri[:, 0]], P[tri[:, 1]], P[tri[:, 2]]
    fn = np.cross(b - a, c - a)
    for k in range(3): np.add.at(N, tri[:, k], fn)
    return N / np.maximum(np.linalg.norm(N, axis=1, keepdims=True), 1e-9)
def to_game(P, L):            # model: x along (0 snout..1 tail), y up, z sideways  ->  game: x sideways, y up, z along (snout -L/2)
    return np.stack([P[:, 2] * L, P[:, 1] * L, (P[:, 0] - 0.5) * L], 1).astype(np.float32)
def write_bin(path, parts, shared=False):   # shared: every part indexes the one vertex list (put in the first part)
    P = np.concatenate([p[0] for p in parts]); N = np.concatenate([p[1] for p in parts]); UV = np.concatenate([p[2] for p in parts])
    T = np.zeros((len(P), 4), np.float32); T[:, 2] = 1; T[:, 3] = 1                                    # tangent along the fish
    n = len(P); f = lambda a: np.asarray(a, "<f4").tobytes(); s = lambda x: struct.pack("<i", len(x.encode())) + x.encode()
    out = [struct.pack("<i", n), f(P), f(N), f(T), f(UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes(), struct.pack("<i", len(parts))]
    base = 0
    for P_, N_, UV_, I_, name, tech, props in parts:
        out += [s(name), s(tech), struct.pack("<i", len(props))] + [s(k) + s(v) for k, v in props.items()]
        out += [s(""), s(""), struct.pack("<i", len(I_)), (np.asarray(I_) + base).astype("<i4").tobytes()]
        base += 0 if shared else len(P_)
    open(path, "wb").write(b"".join(out))
if __name__ == "__main__":
    sp, prefix, csvp, outd, texdir, tex = sys.argv[1:7]; os.makedirs(outd, exist_ok=True)
    row = next(l.split(",") for l in open(csvp) if not l.startswith("#") and l.split(",")[1] == sp)
    idx, L, f = int(row[0]), float(row[2]), float(row[8])
    LODS = [("", 72, 20, 96, 32), ("_LOD1", 36, 12, 48, 16), ("_LOD2", 18, 8, 24, 8)]       # rings, sides, fin grid (GAME CHOICE)
    import cv2
    geo = {}
    for suf, rings, seg, gu, gv in LODS:
        body, fin, crop, meta = FM.build(prefix, sp, rings=rings, seg=seg, gu=gu, gv=gv)
        bP = to_game(body[0], L); bI = body[2].reshape(-1, 3)[:, ::-1].reshape(-1)                     # the game winds against the normal
        bN = -vnormals(bP, bI); bUV = np.stack([body[1][:, 0], 1 - body[1][:, 1]], 1)
        fm = cv2.imread(prefix + "_fins.png", 0)[meta["yA"]:meta["yB"] + 1, meta["x0"]:meta["x0"] + meta["L"]]
        FP, FUV, FI = fin; keep = []
        for q in range(len(FI) // 6):                                                               # keep only cells the measured fins touch
            i, j = q // gv, q % gv
            # grid row j sits at picture row yA + j/gv*(yB-yA) (fish_model.build): j = 0 is the TOP row. (Bug to 2026-11-01: this read the
            # mask mirrored top-to-bottom, so dorsal-fin cells were dropped and empty cells under the belly kept: sharks lost their fins.)
            cell = fm[int(j / gv * (fm.shape[0] - 1)):int((j + 1) / gv * (fm.shape[0] - 1)) + 1, int(i / gu * (fm.shape[1] - 1)):int((i + 1) / gu * (fm.shape[1] - 1)) + 1]
            if cell.size and cell.max() > 0: keep += list(FI[q * 6:q * 6 + 6])
        used = sorted(set(keep)); remap = {o: n for n, o in enumerate(used)}
        fP = to_game(FP[used], L); fI = np.array([remap[k] for k in keep], int); fN = np.tile([1.0, 0, 0], (len(fP), 1)).astype(np.float32)
        fUV = np.stack([FUV[used][:, 0], 1 - FUV[used][:, 1]], 1)
        geo[suf] = (bP, bN, bUV, bI, fP, fN, fUV, fI)
    tp = texdir + "\\" + tex
    for k in range(1):                                     # one model per species: each fish's phase and rate come from its key colour
        ws = -(idx + 1.0)
        wind = {"user:WindScale": repr(ws), "user:WindFrequency": repr(f)}
        add = texdir + "\\HS_Fish_add.dds"                 # one shared add-map: alpha (colouring) 0, so the key colour never tints a fish
        bodyp = dict({"ColorMetalTexture": tp + "_cm.dds", "NormalGlossTexture": tp + "_ng.dds", "AddMapsTexture": add}, **wind)
        finp = dict({"ColorMetalTexture": tp + "_cm.dds", "NormalGlossTexture": tp + "_ng.dds", "AddMapsTexture": add, "AlphamaskTexture": tp + "_am.dds"}, **wind)
        name = "HS_Fish_%03d" % idx
        for suf, (bP, bN, bUV, bI, fP, fN, fUV, fI) in geo.items():
            write_bin(os.path.join(outd, name + suf + ".bin"), [(bP, bN, bUV, bI, name + "_body", "MESH", bodyp), (fP, fN, fUV, fI, name + "_fins", "ALPHA_MASKED", finp)])
    print(sp, "row", idx, "L %.2f m" % L, "f %.2f Hz" % f, "; ".join("%s body %d tris fins %d tris" % (suf or "LOD0", len(g[3]) // 3, len(g[7]) // 3) for suf, g in geo.items()), "; one model, phase and rate per fish from its key colour")
