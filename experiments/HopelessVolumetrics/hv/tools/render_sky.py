"""
HopelessVolumetrics - CPU preview of the sky the shader will produce.

This marches the SAME data the shader will: the weather map sampled by
direction, the 3D shape atlas sampled by position, over the SAME slab geometry
the engine actually uses on a 60 km Earthlike (measured from
MyRenderComponentPlanet::AddRenderObjects and MyPlanetShapeProvider).

It is a design check, not a renderer. If the sky looks wrong here the shader
will look wrong too, and it is far cheaper to find out now.
"""
import sys, struct, time
import numpy as np
from PIL import Image

# --- geometry, measured from the game ------------------------------------
R_SEA    = 60000.0                  # Shape.Radius for a standard Earthlike
R_MAXHILL= 60000.0 * 1.12           # + HillParams.Max * Radius
SLAB_LO  = 67200.0                  # RelativeAltitude 1.0 layer
SLAB_HI  = 70800.0                  # RelativeAltitude 2.0 layer
# overridable so we can compare the vanilla high-etage deck against a real
# low-etage cumulus deck placed at the lifting condensation level
import os as _os
if _os.environ.get('HV_SLAB'):
    _lo, _hi = _os.environ['HV_SLAB'].split(',')
    SLAB_LO = 60000.0 + float(_lo)
    SLAB_HI = 60000.0 + float(_hi)
EYE_ALT  = 200.0                    # observer a little above sea level

N = 128
TX = 16


def read_dds_r16g16(path):
    f = open(path, 'rb')
    hd = f.read(148)
    _, flags, h, w, pitch, depth, mips = struct.unpack('<7I', hd[4:32])
    assert struct.unpack('<I', hd[128:132])[0] == 35
    data = f.read(w * h * 4)
    return np.frombuffer(data, dtype='<u2').reshape(h, w, 2).astype(np.float32) / 65535.0


def unpack_volume(atlas):
    vol = np.zeros((N, N, N, 2), dtype=np.float32)
    for z in range(N):
        tx, ty = z % TX, z // TX
        tile = atlas[ty * N:(ty + 1) * N, tx * N:(tx + 1) * N, :]
        vol[:, :, z, 0] = tile[:, :, 0].T
        vol[:, :, z, 1] = tile[:, :, 1].T
    return vol


def sample_vol(vol, p, ch):
    """Trilinear, wrapping. p in volume units [0,N)."""
    i0 = np.floor(p).astype(np.int64)
    f = (p - i0).astype(np.float32)
    i0 %= N
    i1 = (i0 + 1) % N
    x0, y0, z0 = i0[..., 0], i0[..., 1], i0[..., 2]
    x1, y1, z1 = i1[..., 0], i1[..., 1], i1[..., 2]
    fx, fy, fz = f[..., 0], f[..., 1], f[..., 2]
    v = vol[..., ch]
    c00 = v[x0, y0, z0] * (1 - fx) + v[x1, y0, z0] * fx
    c10 = v[x0, y1, z0] * (1 - fx) + v[x1, y1, z0] * fx
    c01 = v[x0, y0, z1] * (1 - fx) + v[x1, y0, z1] * fx
    c11 = v[x0, y1, z1] * (1 - fx) + v[x1, y1, z1] * fx
    c0 = c00 * (1 - fy) + c10 * fy
    c1 = c01 * (1 - fy) + c11 * fy
    return c0 * (1 - fz) + c1 * fz


def sample_weather(wm, d):
    """Equirectangular lookup by direction. d is (...,3) unit."""
    H, W, _ = wm.shape
    lon = np.arctan2(d[..., 2], d[..., 0])
    lat = np.arcsin(np.clip(d[..., 1], -1, 1))
    u = (lon / (2 * np.pi) + 0.5) % 1.0
    v = 0.5 - lat / np.pi
    xi = np.clip((u * W).astype(np.int64), 0, W - 1)
    yi = np.clip((v * H).astype(np.int64), 0, H - 1)
    return wm[yi, xi, 0], wm[yi, xi, 1]


def remap(v, a, b, c, d):
    return c + (v - a) * (d - c) / np.maximum(b - a, 1e-6)


def main():
    wm = read_dds_r16g16('/tmp/hv/textures/hv_clouds_cm.dds')
    vol = unpack_volume(read_dds_r16g16('/tmp/hv/textures/hv_clouds_alphamask.dds'))

    Wpx, Hpx = 900, 500
    STEPS = int(sys.argv[1]) if len(sys.argv) > 1 else 48
    LIGHT_STEPS = 6
    TILE_M = float(_os.environ.get('HV_TILE', '24000.0'))
    SIGMA  = 0.055          # extinction per metre of unit density
    COVER_BIAS = float(sys.argv[2]) if len(sys.argv) > 2 else 0.0
    LIGHT_BASE = 90.0       # first light-march step, metres
    LIGHT_GROW = 1.75       # geometric growth, so 6 steps reach ~2.5 km
    MS_OCTAVES = 3
    AMBIENT = 0.52          # sky light reaching the cloud from all directions
    GROUND_BOUNCE = 0.16    # light scattered back up off the ground, which is
                            # what stops real cloud bases reading as black

    # Observer at a chosen latitude/longitude, so the weather map's climatology
    # is actually exercised. Standing at the pole (the old default) sampled the
    # stratiform end of the map and made every render look like one flat deck.
    LAT = float(sys.argv[3]) if len(sys.argv) > 3 else 12.0
    LON = float(sys.argv[4]) if len(sys.argv) > 4 else 40.0
    la, lo = np.radians(LAT), np.radians(LON)
    updir = np.array([np.cos(la) * np.cos(lo), np.sin(la), np.cos(la) * np.sin(lo)])
    eye = updir * (R_SEA + EYE_ALT)
    # sun 40 degrees above the horizon, off to one side
    east = np.cross([0.0, 1.0, 0.0], updir); east /= np.linalg.norm(east)
    north = np.cross(updir, east)
    sun = updir * np.sin(np.radians(42)) + east * np.cos(np.radians(42))
    sun /= np.linalg.norm(sun)

    # a wide view looking towards the horizon, slightly up
    fov = np.radians(95.0)
    aspect = Wpx / Hpx
    px = (np.arange(Wpx) + 0.5) / Wpx * 2 - 1
    py = (np.arange(Hpx) + 0.5) / Hpx * 2 - 1
    PX, PY = np.meshgrid(px, py)
    # look north, tilted up 20 degrees
    fwd = north * np.cos(np.radians(20)) + updir * np.sin(np.radians(20))
    fwd /= np.linalg.norm(fwd)
    right = np.cross(fwd, updir); right /= np.linalg.norm(right)
    up = np.cross(right, fwd)
    t = np.tan(fov / 2)
    rd = (fwd[None, None, :]
          + right[None, None, :] * (PX * t * aspect)[..., None]
          + up[None, None, :] * (-PY * t)[..., None])
    rd /= np.linalg.norm(rd, axis=-1, keepdims=True)

    def slab_hits(o, d, radius):
        b = 2.0 * np.sum(o * d, axis=-1)
        c = np.sum(o * o, axis=-1) - radius * radius
        disc = b * b - 4 * c
        ok = disc >= 0
        sq = np.sqrt(np.maximum(disc, 0))
        return ok, (-b - sq) / 2, (-b + sq) / 2

    o = np.broadcast_to(eye, rd.shape)
    ok_lo, lo_a, lo_b = slab_hits(o, rd, SLAB_LO)
    ok_hi, hi_a, hi_b = slab_hits(o, rd, SLAB_HI)
    # observer is below both shells: enter at the far root of the inner sphere,
    # exit at the far root of the outer sphere.
    tstart = np.where(ok_lo, lo_b, 0.0)
    tend = np.where(ok_hi, hi_b, 0.0)
    valid = ok_hi & (tend > tstart) & (tstart > 0)
    print("rays hitting the slab: %.1f%%" % (100.0 * valid.mean()))
    print("chord length  median %.0f m   max %.0f m"
          % (np.median((tend - tstart)[valid]), (tend - tstart)[valid].max()))

    t0 = time.time()
    trans = np.ones((Hpx, Wpx), dtype=np.float32)
    lum = np.zeros((Hpx, Wpx), dtype=np.float32)
    seg = (tend - tstart) / STEPS
    # dither the start so banding becomes noise
    rng = np.random.default_rng(7)
    jitter = rng.random((Hpx, Wpx)).astype(np.float32)

    for i in range(STEPS):
        tt = tstart + seg * (i + jitter)
        p = o + rd * tt[..., None]
        r = np.linalg.norm(p, axis=-1)
        inslab = valid & (r >= SLAB_LO) & (r <= SLAB_HI)
        if not inslab.any():
            continue
        d = p / np.maximum(r, 1e-6)[..., None]
        cov, ctype = sample_weather(wm, d)
        cov = np.clip(cov + COVER_BIAS, 0, 1)
        h = (r - SLAB_LO) / (SLAB_HI - SLAB_LO)
        # convective clouds are tall and based low; stratiform are a flat sheet
        top = 0.35 + 0.60 * ctype
        grad = (np.clip(remap(h, 0.0, 0.10, 0.0, 1.0), 0, 1) *
                np.clip(remap(h, top * 0.65, top, 1.0, 0.0), 0, 1))
        q = (p / TILE_M * N)
        base = sample_vol(vol, q, 0)
        ero = sample_vol(vol, q * 3.0, 1)
        dens = np.clip(remap(base, 1.0 - cov, 1.0, 0.0, 1.0), 0, 1) * grad
        dens = np.clip(remap(dens, ero * 0.35, 1.0, 0.0, 1.0), 0, 1)
        dens = np.where(inslab, dens, 0.0)

        # Light march towards the sun, with geometrically growing steps so a
        # handful of samples still reach a useful depth. Step k spans
        # LIGHT_BASE * GROW^k metres and the optical depth accumulates that
        # length - previously the length used was ad hoc and did not match the
        # positions being sampled.
        ltau = np.zeros_like(dens)
        dist = 0.0
        for k in range(LIGHT_STEPS):
            seglen = LIGHT_BASE * (LIGHT_GROW ** k)
            dist += seglen
            lp = p + sun[None, None, :] * dist
            lr = np.linalg.norm(lp, axis=-1)
            lin = (lr >= SLAB_LO) & (lr <= SLAB_HI)
            ld = lp / np.maximum(lr, 1e-6)[..., None]
            lcov, lct = sample_weather(wm, ld)
            lcov = np.clip(lcov + COVER_BIAS, 0, 1)
            lh = (lr - SLAB_LO) / (SLAB_HI - SLAB_LO)
            ltop = 0.35 + 0.60 * lct
            lg = (np.clip(remap(lh, 0.0, 0.10, 0.0, 1.0), 0, 1) *
                  np.clip(remap(lh, ltop * 0.65, ltop, 1.0, 0.0), 0, 1))
            lb = sample_vol(vol, lp / TILE_M * N, 0)
            ldv = np.clip(remap(lb, 1.0 - lcov, 1.0, 0.0, 1.0), 0, 1) * lg
            ltau += np.where(lin, ldv, 0.0) * seglen

        cosT = np.sum(rd * sun[None, None, :], axis=-1)

        def hg_phase(g):
            return (1 - g * g) / (4 * np.pi * np.power(
                np.maximum(1 + g * g - 2 * g * cosT, 1e-4), 1.5))

        # Multiple-scattering approximation (Wrenninge): clouds absorb very
        # little and scatter a great deal, so a single Beer's-law term makes
        # their interiors far too dark. Summing a few octaves with decaying
        # extinction, decaying contribution and decaying anisotropy recovers
        # most of the brightness for almost no extra cost. This is the single
        # change that makes a cloud read as white rather than as grey smoke.
        scatter = np.zeros_like(dens)
        a_, b_, c_ = 1.0, 1.0, 1.0
        for n in range(MS_OCTAVES):
            scatter += a_ * np.exp(-ltau * SIGMA * b_) * (0.52 + 5.2 * hg_phase(0.72 * c_))
            a_ *= 0.52
            b_ *= 0.46
            c_ *= 0.63

        dtau = dens * seg * SIGMA
        a = 1.0 - np.exp(-dtau)
        # "powder" term: the darkening seen on cloud faces turned toward the
        # viewer and the sun, caused by light scattering back out before it
        # has gone deep. Without it, lit faces look flat.
        powder = 1.0 - np.exp(-dtau * 2.0)
        updot = np.sum(d * np.array([0.0, 0.0, 0.0]), axis=-1) if False else 0.0
        inscat = scatter * (0.30 + 0.70 * powder) + AMBIENT + GROUND_BOUNCE * (1.0 - h)
        lum += trans * a * inscat
        trans *= (1.0 - a)

    print("march: %.1fs at %d primary x %d light steps" % (time.time() - t0, STEPS, LIGHT_STEPS))

    # sky behind the clouds
    el = np.clip(rd[..., 1], 0, 1)
    sky = np.stack([0.33 + 0.30 * (1 - el), 0.50 + 0.26 * (1 - el), 0.86 + 0.10 * (1 - el)], -1)
    cloud_rgb = np.stack([lum * 1.00, lum * 0.985, lum * 0.96], -1)
    img = sky * trans[..., None] + cloud_rgb
    img = np.clip(img, 0, None)
    img = img / (1.0 + img)            # Reinhard
    img = np.power(img, 1 / 2.2)
    out = '/tmp/hv/textures/preview_sky_lat%+03d.png' % int(LAT)
    Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8)).save(out)
    print("wrote", out)


main()
