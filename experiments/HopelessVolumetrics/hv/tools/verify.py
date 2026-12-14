"""Prove the generated textures against the engine's own measured rules.
Every check here is one the engine would fail on if we got it wrong."""
import struct, sys, os
import numpy as np

SRGB_CAPABLE = {28, 71, 74, 77, 87, 88, 98}   # MakeSrgb's rewrite set, from IL
BPP = {35: 4, 56: 2, 49: 2, 61: 1, 11: 8}
FAIL = 0

def check(label, ok, detail=""):
    global FAIL
    print(("  PASS  " if ok else "  FAIL  ") + label + ("   " + detail if detail else ""))
    if not ok: FAIL += 1

def verify(path, want_w, want_h, want_mips, want_fmt):
    print(path)
    raw = open(path, 'rb').read(148)
    size = os.path.getsize(path)
    check("magic is DDS ", raw[:4] == b'DDS ')
    _, flags, h, w, pitch, depth, mips = struct.unpack('<7I', raw[4:32])
    check("fourcc is DX10", raw[84:88] == b'DX10')
    fmt = struct.unpack('<I', raw[128:132])[0]
    dim = struct.unpack('<I', raw[132:136])[0]
    check("dimensions %dx%d" % (want_w, want_h), (w, h) == (want_w, want_h), "got %dx%d" % (w, h))
    check("mip count %d" % want_mips, mips == want_mips, "got %d" % mips)
    check("dxgiFormat %d" % want_fmt, fmt == want_fmt, "got %d" % fmt)
    check("resourceDimension is TEXTURE2D(3)", dim == 3, "got %d" % dim)
    check("format is NOT in MakeSrgb's rewrite set, so the engine leaves it linear",
          fmt not in SRGB_CAPABLE)
    # byte-exact footprint
    tot, ww, hh = 0, w, h
    for i in range(mips):
        tot += ww * hh * BPP[fmt]
        ww = max(1, ww // 2); hh = max(1, hh // 2)
    check("byte-exact size", size == 148 + tot, "expected %d, got %d" % (148 + tot, size))
    return size

print("=== weather map ===")
verify('/tmp/hv/textures/hv_clouds_cm.dds', 2048, 1024, 11, 35)
print("=== shape atlas ===")
verify('/tmp/hv/textures/hv_clouds_alphamask.dds', 2048, 1024, 1, 35)

print()
print("=== content checks ===")
def load(path):
    f = open(path, 'rb'); f.read(148)
    d = f.read(2048 * 1024 * 4)
    return np.frombuffer(d, dtype='<u2').reshape(1024, 2048, 2).astype(np.float32) / 65535.0

at = load('/tmp/hv/textures/hv_clouds_alphamask.dds')
N, TX = 128, 16
vol = np.zeros((N, N, N, 2), dtype=np.float32)
for z in range(N):
    tx, ty = z % TX, z // TX
    t = at[ty*N:(ty+1)*N, tx*N:(tx+1)*N, :]
    vol[:, :, z, 0] = t[:, :, 0].T
    vol[:, :, z, 1] = t[:, :, 1].T

for ch, nm in ((0, 'base shape'), (1, 'erosion')):
    v = vol[..., ch]
    check("%s is histogram-equalised (std within 1%% of uniform 0.2887)" % nm,
          abs(v.std() - 0.2887) < 0.003, "std %.4f" % v.std())
    for ax, axn in ((0, 'x'), (1, 'y'), (2, 'z')):
        a = np.take(v, 0, axis=ax); b = np.take(v, N-1, axis=ax)
        # a tiling volume: slice 0 and slice N-1 are neighbours, so they should
        # be CLOSE, and much closer than two random slices are to each other.
        near = np.abs(a - b).mean()
        rnd = np.abs(np.take(v, 0, axis=ax) - np.take(v, N//2, axis=ax)).mean()
        check("%s wraps on %s (edge gap %.4f << random slice gap %.4f)" % (nm, axn, near, rnd),
              near < rnd * 0.5, "")

wm = load('/tmp/hv/textures/hv_clouds_cm.dds')
cov = wm[:, :, 0]
lat = 90.0 - 180.0 * (np.arange(1024) + 0.5) / 1024
zon = cov.mean(axis=1)
eq = zon[np.argmin(np.abs(lat - 0))]
sub = zon[np.argmin(np.abs(np.abs(lat) - 28))]
storm = zon[np.argmin(np.abs(lat - 58))]
check("ITCZ maximum: equator cloudier than the subtropics", eq > sub, "%.3f vs %.3f" % (eq, sub))
check("storm track maximum: 58N cloudier than the subtropics", storm > sub, "%.3f vs %.3f" % (storm, sub))

print()

# --- the LOD constant the shader relies on, re-measured ---------------------
# The shader converges the cloud shape to cov * HV_SHAPE_MEAN as the pixel
# footprint grows. That 0.5 is measured from THIS atlas, so if the atlas is
# ever regenerated with a different distribution the shader's distance LOD
# would be quietly wrong. Checked here rather than trusted.
print("=== shape-field mean, the distance LOD constant ===")
_f = open('/tmp/hv/textures/hv_clouds_alphamask.dds', 'rb'); _f.read(148)
_at = np.frombuffer(_f.read(2048 * 1024 * 4), dtype='<u2').reshape(1024, 2048, 2)
_base = (_at[..., 0].astype(np.float32) / 65535.0).ravel()
_worst = 0.0
for _cov in np.arange(0.05, 1.001, 0.05):
    _sh = np.clip((_base - (1.0 - _cov)) / max(_cov, 1e-5), 0, 1)
    _worst = max(_worst, abs(_sh.mean() / _cov - 0.5))
check("mean(shape) = 0.5 * cov, as HV_SHAPE_MEAN assumes",
      _worst < 0.01, "worst deviation %.4f" % _worst)


print(("ALL CHECKS PASSED" if FAIL == 0 else "%d CHECK(S) FAILED" % FAIL))
sys.exit(1 if FAIL else 0)
