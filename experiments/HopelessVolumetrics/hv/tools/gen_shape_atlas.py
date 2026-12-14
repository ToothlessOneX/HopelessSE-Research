"""
HopelessVolumetrics - 3D cloud shape noise, baked as a 2D slice atlas.

WHY AN ATLAS
Space Engineers binds exactly two Texture2D slots to the cloud pixel shader
(t0 = ColorMetalTexture, t1 = AlphamaskTexture). Nothing binds t2+, so a
Texture3D is not available without a C# binding patch. A 3D volume packed as a
grid of 2D slices fits a Texture2D slot and needs no engine change at all.

LAYOUT
N=128 slices of 128x128, laid out TILES_X x TILES_Y = 16 x 8 -> 2048 x 1024.
Slice index s is at tile (s % 16, s // 16). The shader reconstructs a 3D sample
by taking two adjacent slices and lerping in Z (a flipbook), using hardware
bilinear inside each slice and a half-texel inset to stop the filter bleeding
into the neighbouring tile.

mips = 1 deliberately. A mip of a slice atlas averages across tile borders, so
mip 1 and below are meaningless for this layout.

ENCODING
R = Perlin-Worley base shape  (billowy, connected)
G = Worley FBM erosion detail (higher frequency, eats edges into wisps)

Both channels are HISTOGRAM-EQUALISED to uniform [0,1]. That is not cosmetic:
it means a threshold at (1 - coverage) selects exactly `coverage` of the volume,
so the weather map's coverage channel maps linearly to sky actually covered.
Raw Perlin-Worley has std 0.067 and spans only ~0.50-0.81, which would waste
almost all of the 16-bit range and make the coverage control non-linear.

Format R16G16_UNORM (dxgi 35). Absent from MakeSrgb's rewrite set, so the engine
leaves it linear. See tools/ddswrite.py for why that matters.
"""
import sys, os
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import noise
from ddswrite import write_dds

N = 128            # volume is N^3
TILES_X = 16
TILES_Y = 8
assert TILES_X * TILES_Y == N

PERLIN_PERIOD = 4   # must divide N
WORLEY_CELLS  = 4
EROSION_CELLS = 12
SEED = 20261023


def equalise(v):
    """Map an arbitrary distribution to uniform [0,1] by rank. Exact, order-preserving."""
    flat = v.ravel()
    order = np.argsort(flat, kind="stable")
    ranks = np.empty(flat.size, dtype=np.float64)
    ranks[order] = np.arange(flat.size, dtype=np.float64)
    return (ranks / max(flat.size - 1, 1)).reshape(v.shape).astype(np.float32)


def build_volume():
    t = (np.arange(N, dtype=np.float32) + 0.5) / N
    X, Y, Z = np.meshgrid(t, t, t, indexing="ij")
    p = np.stack([X, Y, Z], axis=-1)

    print("  perlin-worley base shape ...")
    base = noise.perlin_worley(p, PERLIN_PERIOD, WORLEY_CELLS, seed=SEED)
    print("    raw  std %.4f  range %.3f..%.3f" % (base.std(), base.min(), base.max()))

    print("  worley erosion detail ...")
    ero = noise.worley_fbm(p, EROSION_CELLS, octaves=3, seed=SEED + 4441)
    print("    raw  std %.4f  range %.3f..%.3f" % (ero.std(), ero.min(), ero.max()))

    base_e = equalise(base)
    ero_e = equalise(ero)
    print("    equalised base std %.4f  erosion std %.4f" % (base_e.std(), ero_e.std()))
    return base_e, ero_e


def pack_atlas(volR, volG):
    """volX indexed [x, y, z]; slice z goes to tile (z % TILES_X, z // TILES_X)."""
    W = N * TILES_X
    H = N * TILES_Y
    atlas = np.zeros((H, W, 2), dtype=np.float32)
    for z in range(N):
        tx = z % TILES_X
        ty = z // TILES_X
        x0, y0 = tx * N, ty * N
        # store as [row=y, col=x]
        atlas[y0:y0 + N, x0:x0 + N, 0] = volR[:, :, z].T
        atlas[y0:y0 + N, x0:x0 + N, 1] = volG[:, :, z].T
    return atlas, W, H


def main():
    out = sys.argv[1] if len(sys.argv) > 1 else "/tmp/hv/textures/hv_clouds_alphamask.dds"
    print("building %d^3 shape volume" % N)
    r, g = build_volume()
    atlas, W, H = pack_atlas(r, g)
    print("  atlas %dx%d, %d slices of %d^2 in %dx%d tiles" % (W, H, N, N, TILES_X, TILES_Y))

    q = np.clip(atlas, 0.0, 1.0)
    data = (q * 65535.0 + 0.5).astype(np.uint16)
    raw = data.tobytes()

    n = write_dds(out, [(W, H, raw)], "R16G16_UNORM")
    print("  wrote %s  (%d bytes, %.2f MB)" % (out, n, n / 1048576.0))
    return 0


if __name__ == "__main__":
    sys.exit(main())
