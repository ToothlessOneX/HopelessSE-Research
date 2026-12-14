"""HV_TYPE_MEAN must be the shipped weather map's actual type mean.

The shader subtracts this constant from the map's type channel so the map
supplies an ANOMALY and the airmass the level. If the texture is regenerated
and this is not, every cell in the sky is biased convective or stratiform by
the drift, silently and everywhere. So it is re-measured from the artefact the
game loads, not from the script that wrote it.

Area-weighted, because an unweighted mean over an equirectangular map counts a
row at 80 degrees as heavily as one at the equator.
"""
import os, re, struct, sys
import numpy as np

HV = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOL = 0.005


def measured(path=None):
    d = open(path or os.path.join(HV, "textures/hv_clouds_cm.dds"), "rb").read()
    if d[:4] != b"DDS ":
        raise RuntimeError("not a DDS")
    h, w = struct.unpack_from("<4I", d, 4)[2:4]
    off = 128 + (20 if d[84:88] == b"DX10" else 0)
    a = np.frombuffer(d, dtype="<u2", count=w * h * 2, offset=off)
    a = a.astype(np.float64).reshape(h, w, 2) / 65535.0
    lat = (0.5 - (np.arange(h) + 0.5) / h) * 180.0
    wt = np.cos(np.radians(lat))[:, None]
    return float((a[..., 1] * wt).sum() / (wt.sum() * w)), \
           float((a[..., 0] * wt).sum() / (wt.sum() * w))


def declared():
    src = open(os.path.join(HV, "shaders/Clouds_HV.hlsl")).read()
    m = re.search(r"#define\s+HV_TYPE_MEAN\s+([0-9.eE+-]+)", src)
    if not m:
        raise RuntimeError("HV_TYPE_MEAN is not defined in the payload")
    return float(m.group(1))


if __name__ == "__main__":
    g, r = measured()
    d = declared()
    ok = abs(g - d) <= TOL
    print("  %s  HV_TYPE_MEAN %.4f against the texture's %.4f (tolerance %.3f)"
          % ("PASS" if ok else "FAIL", d, g, TOL))
    # The coverage channel's own calibration, re-measured from the same file.
    ok2 = abs(r - 0.676) <= 0.01
    print("  %s  and the coverage channel still carries ISCCP's 0.676: %.4f"
          % ("PASS" if ok2 else "FAIL", r))
    raise SystemExit(0 if (ok and ok2) else 1)
