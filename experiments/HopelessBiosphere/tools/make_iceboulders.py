# make_iceboulders.py - HopelessBiosphere boulders for the ice shore: bare grey granite/gneiss (no coralline crust: HS_Boulders carries the kelp
# reef's pink crust), wet-dark and with a brown algae film near the ground. Geometry from make_reef.rock (displaced lumps), smoother.
# Photos looked at first (browser, 2026-10-31): Ungava Bay tidal flats (published figures, Bing images): scattered grey subangular boulders,
# 0.3 m to several m (one erratic taller than a person), dark wet lower sides, brown algae film on some; Wikimedia Commons "Boulder Beach
# Acadia" (rounded grey-pink granite with a dark wet base).
# usage: python3 make_iceboulders.py <out dir> <texture folder in game paths>
import sys, os, math, struct, json, importlib.util
import numpy as np
from PIL import Image
OUT = sys.argv[1]; TEXDIR = sys.argv[2]; os.makedirs(OUT, exist_ok=True)
HERE = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("reef", os.path.join(HERE, "make_reef.py")); R = importlib.util.module_from_spec(spec)
sys.argv = [sys.argv[0], os.path.join(OUT, "_unused"), TEXDIR]; spec.loader.exec_module(R)
K = R.K; S = 1024
def texture():
    rng = np.random.default_rng(61)
    ys = np.linspace(0, 1, S)[:, None] * np.ones((1, S))                         # v = latitude: 0 top of the boulder, 1 bottom
    n1 = K._noise((S, S), 120, rng, 4); n2 = K._noise((S, S), 20, rng, 3); g = K._noise((S, S), 1.5, rng, 1)
    base = np.array([0.40, 0.39, 0.36]) * (0.9 + 0.1 * n1)[..., None]            # grey granite / gneiss
    pinkish = np.clip(n1 - 0.6, 0, 1)[..., None] * 0.6; base = base * (1 - pinkish) + np.array([0.58, 0.48, 0.44]) * pinkish
    speck = (g > 1.4)[..., None] * 0.6; base = base * (1 - speck) + np.array([0.12, 0.12, 0.12]) * speck   # dark mica flecks
    white = (g < -1.6)[..., None] * 0.5; base = base * (1 - white) + np.array([0.82, 0.80, 0.76]) * white  # pale feldspar
    wet = np.clip((ys - 0.50) / 0.15, 0, 1)[..., None] * (0.85 + 0.15 * n2[..., None])                 # wet-dark lower side
    film = wet * np.clip(n2 + 0.3, 0, 1)[..., None] * 0.5
    c = base * (1 - 0.45 * wet); c = c * (1 - film) + np.array([0.28, 0.24, 0.14]) * film                # brown algae film near the ground
    h = 0.5 * n1 + 0.3 * n2 + 0.2 * g
    gx = np.gradient(h, axis=1) * 3; gy = np.gradient(h, axis=0) * 3
    nn = np.dstack([-gx, gy, np.ones_like(h)]); nn /= np.linalg.norm(nn, axis=2, keepdims=True)
    gl = (0.15 + 0.35 * wet[..., 0]).astype(np.float32)
    return np.dstack([np.clip(c, 0, 1), np.zeros((S, S), np.float32)]), np.dstack([nn * 0.5 + 0.5, gl])
def write_meshbin(m, path, prefix):
    n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    props = {"ColorMetalTexture": TEXDIR + "\\IceRock_cm.dds", "NormalGlossTexture": TEXDIR + "\\IceRock_ng.dds"}
    out += [struct.pack("<i", 1), s(prefix + "_Rock"), s("MESH"), struct.pack("<i", len(props))] + [s(k) + s(v) for k, v in props.items()]
    out += [s(""), s(""), struct.pack("<i", len(m.R)), np.array(m.R, "<i4").tobytes()]
    open(path, "wb").write(b"".join(out)); return {"verts": n, "tris": len(m.R) // 3}
def group(seed):
    rng = np.random.default_rng(seed); m = R.M()
    for k in range(int(rng.integers(2, 6))):                                     # a few boulders 0.4-1.6 m across, sunk in the flat
        a = rng.uniform(0, 2 * math.pi); rr = rng.uniform(0, 1.6); s = rng.uniform(0.2, 0.8)
        R.rock(m, np.array([math.cos(a) * rr, 0, math.sin(a) * rr]), s, rng.uniform(0.55, 0.85), rng, sink=0.3)
    return m
def erratic(seed):
    rng = np.random.default_rng(seed); m = R.M()                                  # one big boulder, ~3 m across (the photo: taller than a person)
    R.rock(m, np.zeros(3), 1.5, 0.95, rng, sink=0.25)
    for k in range(3):
        a = rng.uniform(0, 2 * math.pi); R.rock(m, np.array([math.cos(a) * 2.2, 0, math.sin(a) * 2.2]), rng.uniform(0.15, 0.35), 0.7, rng, sink=0.3)
    return m
if __name__ == "__main__":
    cm, ng = texture()
    for nm, img in (("cm", cm), ("ng", ng)):
        Image.fromarray((np.clip(img[..., :3], 0, 1) * 255).astype(np.uint8)).save(os.path.join(OUT, "IceRock_%s_preview.png" % nm))
        K.write_dds(os.path.join(OUT, "IceRock_%s.dds" % nm), img, nm)
    info = {}
    for name, mk in (("HS_IceBoulderGroup", lambda: group(71)), ("HS_IceErratic", lambda: erratic(72))):
        info[name] = write_meshbin(mk(), os.path.join(OUT, name + ".bin"), name); print(name, info[name])
    json.dump(info, open(os.path.join(OUT, "iceboulders_info.json"), "w"), indent=1)
