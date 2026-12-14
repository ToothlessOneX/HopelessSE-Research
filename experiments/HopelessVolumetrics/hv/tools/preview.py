"""Render previews of the generated HopelessVolumetrics textures, read back
out of the .dds files themselves rather than from the generator's memory - so
what you see is what the engine will load."""
import sys, struct
import numpy as np
from PIL import Image

def read_dds_r16g16(path):
    f = open(path, 'rb')
    hd = f.read(148)
    assert hd[:4] == b'DDS ', "not a dds"
    _, flags, h, w, pitch, depth, mips = struct.unpack('<7I', hd[4:32])
    assert hd[84:88] == b'DX10'
    fmt = struct.unpack('<I', hd[128:132])[0]
    assert fmt == 35, "expected R16G16_UNORM (35), got %d" % fmt
    data = f.read(w * h * 4)
    a = np.frombuffer(data, dtype='<u2').reshape(h, w, 2).astype(np.float32) / 65535.0
    return a, w, h, mips

def save_gray(arr, path, label=None):
    im = Image.fromarray((np.clip(arr, 0, 1) * 255 + 0.5).astype(np.uint8), 'L')
    im.save(path)

def main():
    wm, W, H, wmips = read_dds_r16g16('/tmp/hv/textures/hv_clouds_cm.dds')
    at, AW, AH, amips = read_dds_r16g16('/tmp/hv/textures/hv_clouds_alphamask.dds')
    print("weather map %dx%d mips=%d" % (W, H, wmips))
    print("atlas       %dx%d mips=%d" % (AW, AH, amips))

    cover = wm[:, :, 0]
    ctype = wm[:, :, 1]

    save_gray(cover, '/tmp/hv/textures/preview_coverage.png')
    # type as a two-colour map: blue = stratiform sheet, orange = convective
    rgb = np.zeros((H, W, 3), dtype=np.float32)
    rgb[:, :, 0] = ctype
    rgb[:, :, 2] = 1.0 - ctype
    rgb[:, :, 1] = 0.35 * np.ones_like(ctype)
    rgb *= (0.35 + 0.65 * cover)[:, :, None]
    Image.fromarray((np.clip(rgb, 0, 1) * 255).astype(np.uint8)).save(
        '/tmp/hv/textures/preview_type.png')

    # a sheet of 16 slices straight out of the atlas, base-shape channel
    N, TX = 128, 16
    sheet = np.zeros((N * 2, N * 8), dtype=np.float32)
    for k in range(16):
        s = k * 8                      # every 8th slice
        tx, ty = s % TX, s // TX
        tile = at[ty * N:(ty + 1) * N, tx * N:(tx + 1) * N, 0]
        r, c = divmod(k, 8)
        sheet[r * N:(r + 1) * N, c * N:(c + 1) * N] = tile
    save_gray(sheet, '/tmp/hv/textures/preview_shape_slices.png')

    # erosion channel slices
    sheet2 = np.zeros((N * 2, N * 8), dtype=np.float32)
    for k in range(16):
        s = k * 8
        tx, ty = s % TX, s // TX
        tile = at[ty * N:(ty + 1) * N, tx * N:(tx + 1) * N, 1]
        r, c = divmod(k, 8)
        sheet2[r * N:(r + 1) * N, c * N:(c + 1) * N] = tile
    save_gray(sheet2, '/tmp/hv/textures/preview_erosion_slices.png')

    # what the clouds would actually look like: threshold the base field by the
    # weather map's coverage, exactly as the shader will.
    # Sample the atlas volume along a horizontal slab and project it down.
    vol = np.zeros((N, N, N), dtype=np.float32)
    for z in range(N):
        tx, ty = z % TX, z // TX
        vol[:, :, z] = at[ty * N:(ty + 1) * N, tx * N:(tx + 1) * N, 0].T
    ero = np.zeros((N, N, N), dtype=np.float32)
    for z in range(N):
        tx, ty = z % TX, z // TX
        ero[:, :, z] = at[ty * N:(ty + 1) * N, tx * N:(tx + 1) * N, 1].T

    def remap(v, a, b, c, d):
        return c + (v - a) * (d - c) / np.maximum(np.asarray(b - a, dtype=np.float32), 1e-6)

    for cov in (0.35, 0.55, 0.75):
        # height falloff: clouds thin out at the top and bottom of the slab
        zz = (np.arange(N, dtype=np.float32) + 0.5) / N
        grad = np.clip(remap(zz, 0.0, 0.18, 0.0, 1.0), 0, 1) * \
               np.clip(remap(zz, 0.62, 1.0, 1.0, 0.0), 0, 1)
        d = np.clip(remap(vol, 1.0 - cov, 1.0, 0.0, 1.0), 0, 1)
        d = d * grad[None, None, :]
        # erode the edges with the high-frequency channel
        d = np.clip(remap(d, np.clip(ero * 0.45, 0, 0.9), 1.0, 0.0, 1.0), 0, 1)
        # looking up: integrate transmittance through the slab
        sigma = 28.0
        tau = np.sum(d, axis=2) * (1.0 / N) * sigma
        alpha = 1.0 - np.exp(-tau)
        save_gray(alpha, '/tmp/hv/textures/preview_cloud_cov%02d.png' % int(cov * 100))
        print("  coverage %.2f -> mean alpha %.3f, frac>0.5 %.3f"
              % (cov, float(alpha.mean()), float((alpha > 0.5).mean())))

    # zonal mean plot to prove the climatology survived
    import matplotlib
    matplotlib.use('Agg')
    import matplotlib.pyplot as plt
    lat = 90.0 - 180.0 * (np.arange(H) + 0.5) / H
    fig, ax = plt.subplots(1, 2, figsize=(11, 4), dpi=130)
    ax[0].plot(cover.mean(axis=1), lat, lw=2, color='#2a6fb0', label='generated zonal mean')
    ax[0].plot(np.interp(np.abs(lat), [0,10,20,30,40,50,60,70,80,90],
                         [.67,.62,.52,.47,.57,.70,.76,.73,.70,.69]), lat,
               ls='--', lw=1.4, color='#c0392b', label='target climatology')
    ax[0].set_xlabel('cloud coverage'); ax[0].set_ylabel('latitude (deg)')
    ax[0].set_title('Coverage, zonal mean'); ax[0].grid(alpha=.3); ax[0].legend(fontsize=8)
    ax[0].set_ylim(-90, 90)
    ax[1].plot(ctype.mean(axis=1), lat, lw=2, color='#d4842a')
    ax[1].set_xlabel('convective fraction'); ax[1].set_title('Cloud type, zonal mean')
    ax[1].grid(alpha=.3); ax[1].set_ylim(-90, 90)
    fig.tight_layout()
    fig.savefig('/tmp/hv/textures/preview_zonal.png')
    print("previews written")

main()
