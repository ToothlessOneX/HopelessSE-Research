#!/usr/bin/env python3
"""
Draw the same stroke twice, once with each brush, and put them side by side.

    python3 sculpt/render.py out.png

THE POINT IS THAT THE DIFFERENCE IS VISIBLE. regress/sculpt_check.py measures
the seam and reports 1.00 against 11.5, which is the honest form of the claim,
but a number does not tell anyone what a broken sculpting brush LOOKS like. It
looks like a stroke that stops dead in mid air along a line that is not on the
planet, it is on the file format.

Left: the brush in sculpt/brush.py, weight = falloff(angle from centre).
Right: the same stroke with the weight measured in face (u,v) instead, which
is how a sculpting tool comes out if you write it from the cursor inwards.

The shading is Globe.cs's, cut down: one key light and a fill, a relief
exaggeration chosen by eye so a stroke reads at all [estimate], and the
normal built from two tangents on the sphere rather than from screen
derivatives, so it does not change with the window size.
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

import numpy as np

from sculpt import brush as B

FACES = B.FACES


def unit(v):
    v = np.asarray(v, dtype=np.float64)
    return v / np.linalg.norm(v)


def sample(faces, d):
    """Nearest-texel cube lookup for a whole array of directions at once."""
    res = faces["front"].shape[0]
    x, y, z = d[..., 0], d[..., 1], d[..., 2]
    ax, ay, az = np.abs(x), np.abs(y), np.abs(z)
    out = np.zeros(x.shape)
    pickx = (ax >= ay) & (ax >= az)
    picky = (ay > ax) & (ay >= az)
    pickz = ~(pickx | picky)

    def put(m, name, s, t):
        if not m.any():
            return
        col = np.clip(((np.clip(s, -1, 1) + 1) * 0.5 * res).astype(int), 0, res - 1)
        row = np.clip(((np.clip(t, -1, 1) + 1) * 0.5 * res).astype(int), 0, res - 1)
        out[m] = faces[name][row, col]

    with np.errstate(divide="ignore", invalid="ignore"):
        for m, name, s, t in (
                (pickx & (x > 0), "left",  -z / np.where(ax == 0, 1, ax), -y / np.where(ax == 0, 1, ax)),
                (pickx & (x <= 0), "right", z / np.where(ax == 0, 1, ax), -y / np.where(ax == 0, 1, ax)),
                (picky & (y > 0), "up",    -x / np.where(ay == 0, 1, ay), -z / np.where(ay == 0, 1, ay)),
                (picky & (y <= 0), "down",  x / np.where(ay == 0, 1, ay), -z / np.where(ay == 0, 1, ay)),
                (pickz & (z > 0), "back",   x / np.where(az == 0, 1, az), -y / np.where(az == 0, 1, az)),
                (pickz & (z <= 0), "front", -x / np.where(az == 0, 1, az), -y / np.where(az == 0, 1, az))):
            put(m, name, s[m] if s.shape else s, t[m] if t.shape else t)
    return out


def shade(faces, size=460, spin=0.7854, tilt=-0.6155, relief=7.0, ss=3):
    """Render the globe with the +X+Y+Z cube corner at the centre of frame.

    THE CAMERA IS AIMED ON PURPOSE. Those two angles put the point where three
    faces meet under the middle of the picture, because that is the case the
    picture is about; from anywhere else a broken brush and a working one look
    the same, which is how this class of bug ships.

    Supersampled ss times and boxed down. Not vanity: the cube is sampled
    nearest-texel and the normal comes from a finite difference one texel wide,
    so at one sample per pixel the edge of a stroke crawls with stair-stepping
    that reads as a brush artefact and is not one. The render must not invent
    a defect any more than it may hide one.
    """
    big = size * ss
    img = _shade1(faces, big, spin, tilt, relief)
    return img.reshape(size, ss, size, ss, 3).mean(axis=(1, 3)).astype(np.uint8)


def _shade1(faces, size, spin, tilt, relief):
    i = (np.arange(size) + 0.5)
    half = size / 2.0
    rad = half * 0.95
    px, py = np.meshgrid(i, i)
    nx = (px - half) / rad
    ny = (py - half) / rad
    r2 = nx * nx + ny * ny
    disc = r2 <= 1.0
    nz = np.sqrt(np.clip(1.0 - r2, 0.0, None))

    ct, st = np.cos(tilt), np.sin(tilt)
    cs, ss = np.cos(spin), np.sin(spin)
    vy = -ny * ct - nz * st
    vz = -ny * st + nz * ct
    d = np.stack([nx * cs + vz * ss, vy, -nx * ss + vz * cs], axis=-1)
    d /= np.maximum(np.linalg.norm(d, axis=-1, keepdims=True), 1e-12)

    res = faces["front"].shape[0]
    eps = 2.0 / res

    up = np.where((np.abs(d[..., 1]) > 0.9)[..., None],
                  np.array([1.0, 0.0, 0.0]), np.array([0.0, 1.0, 0.0]))
    tx = np.cross(up, d); tx /= np.maximum(np.linalg.norm(tx, axis=-1, keepdims=True), 1e-12)
    ty = np.cross(d, tx)

    def s_at(v):
        v = v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-12)
        return sample(faces, v)

    hx = (s_at(d + tx * eps) - s_at(d - tx * eps)) / (2 * eps)
    hy = (s_at(d + ty * eps) - s_at(d - ty * eps)) / (2 * eps)
    n = d - (tx * (hx * relief)[..., None] + ty * (hy * relief)[..., None])
    n /= np.maximum(np.linalg.norm(n, axis=-1, keepdims=True), 1e-12)

    key = unit([-0.62, 0.30, 0.72])
    fill = unit([0.80, 0.05, 0.60])
    lam = np.clip(n @ key, 0, 1)
    fl = np.clip((n @ fill + 0.6) / 1.6, 0, 1)

    lit = 0.055 + 0.88 * lam + 0.16 * fl
    base = np.stack([0.58 * lit, 0.55 * lit, 0.50 * lit], axis=-1)
    img = np.clip(base, 0, 1) ** (1 / 2.2)
    img = (img * 255).astype(np.uint8)
    bg = np.array([15, 18, 25], dtype=np.uint8)
    img[~disc] = bg
    return img


def sculpt(wfn, res, radius):
    base = dict((f, np.zeros((res, res))) for f in FACES)
    st = B.Stack(base)
    lay = st.new_layer("hand")
    # A path that crosses the +X+Y+Z corner, where three faces meet, then runs
    # on across an edge. Aimed at the cases a face-at-a-time tool cannot do.
    a = unit([0.35, -0.9, -0.55])
    b = unit([1.0, 1.0, 1.0])
    c2 = unit([1.0, 0.15, 0.75])
    for c in B.path(a, b, radius * 0.10):
        lay.add(wfn(c, radius, res), 0.010)
    for c in B.path(b, c2, radius * 0.10):
        lay.add(wfn(c, radius, res), 0.010)
    return st.flatten()


def main(argv):
    out = argv[0] if argv else "sculpt_seam.png"
    from PIL import Image, ImageDraw

    sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)),
                                    "..", "regress"))
    from regress.sculpt_check import uv_weights

    res, radius, size = 1024, 0.16, 460
    good = shade(sculpt(lambda c, r, rr, h=2.0: B.stroke(c, r, rr, h), res, radius), size)
    bad = shade(sculpt(uv_weights, res, radius), size)

    pad, top = 18, 44
    w = size * 2 + pad * 3
    h = size + top + pad
    canvas = Image.new("RGB", (w, h), (15, 18, 25))
    canvas.paste(Image.fromarray(good), (pad, top))
    canvas.paste(Image.fromarray(bad), (pad * 2 + size, top))
    dr = ImageDraw.Draw(canvas)
    dr.text((pad + 4, 14), "brush measured in ANGLE  (seam ratio 1.00)",
            fill=(215, 220, 230))
    dr.text((pad * 2 + size + 4, 14), "brush measured in FACE (u,v)  (seam ratio 11.5)",
            fill=(230, 170, 160))
    canvas.save(out)
    print("wrote %s  (%dx%d)" % (out, w, h))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
