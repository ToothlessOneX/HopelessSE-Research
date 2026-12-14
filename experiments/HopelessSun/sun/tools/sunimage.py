#!/usr/bin/env python3
"""Make Hopeless Sun's disc image (assets/SunDisc.hsun) from a NASA SDO/HMI continuum intensitygram (e.g. 20240430_000438_4096_HMII.jpg,
"Courtesy of NASA/SDO and the HMI science team"; SDO images are not copyrighted).
  1. find the disc: pixels over 15 % of the 99.9th percentile; its centre the centroid, its radius from its area (r = sqrt(A / pi));
  2. the photosphere over its own radial mean (the median in 512 rings): spots dark, faculae bright, the limb darkening divided out --
     the shader puts the quadratic law back per channel;
  3. resampled to a square of the disc's diameter (SIZE), outside the disc 1 (so the filtered limb is not darkened by the black sky);
  4. every mip level (box filter), bytes = value * 255 / SCALE, SCALE = 1.25 (faculae reach about 1.1).
usage: sunimage.py input.jpg output.hsun [size]"""
import sys, struct
import numpy as np
from PIL import Image
SCALE = 1.25
def main():
    src, dst = sys.argv[1], sys.argv[2]; size = int(sys.argv[3]) if len(sys.argv) > 3 else 1024
    im = np.asarray(Image.open(src).convert('F'), dtype=np.float64)
    hi = np.percentile(im, 99.9); m = im > 0.15 * hi
    try:                                   # the largest bright piece only (a caption burnt into the corner is not the Sun)
        from scipy import ndimage
        lab, n = ndimage.label(m)
        if n > 1: m = lab == (np.argmax(np.bincount(lab.ravel())[1:]) + 1)
    except ImportError: pass
    ys, xs = np.nonzero(m); cy, cx = ys.mean() + 0.5, xs.mean() + 0.5; r = np.sqrt(m.sum() / np.pi)   # pixel i spans [i, i + 1]
    yy, xx = np.mgrid[0:im.shape[0], 0:im.shape[1]]; rr = np.hypot(xx + 0.5 - cx, yy + 0.5 - cy) / r
    inside = rr < 0.995
    bins = np.minimum((rr * 512).astype(int), 511)
    prof = np.full(512, np.nan)
    for b in range(512):
        sel = inside & (bins == b)
        if sel.sum() >= 8: prof[b] = np.median(im[sel])
    # rings with too few pixels (the centre's): the nearest filled ring outward, then inward
    good = np.nonzero(~np.isnan(prof))[0]
    for b in range(512):
        if np.isnan(prof[b]): prof[b] = prof[good[np.argmin(np.abs(good - b))]]
    flat = np.where(inside, im / np.maximum(prof[bins], 1e-6), 1.0)
    # the square round the disc, resampled
    x0, y0 = cx - r, cy - r
    crop = Image.fromarray(flat.astype(np.float32)).transform((size, size), Image.EXTENT, (x0, y0, x0 + 2 * r, y0 + 2 * r), resample=Image.BICUBIC)
    a = np.asarray(crop, dtype=np.float64)
    gy, gx = np.mgrid[0:size, 0:size]; out = np.hypot(gx + 0.5 - size / 2, gy + 0.5 - size / 2) / (size / 2) >= 1
    a[out] = 1.0
    levels = []
    while True:
        levels.append(np.clip(np.round(a * 255 / SCALE), 0, 255).astype(np.uint8))
        if a.shape[0] == 1: break
        a = a.reshape(a.shape[0] // 2, 2, a.shape[1] // 2, 2).mean(axis=(1, 3))
    with open(dst, 'wb') as f:
        f.write(b'HSUN'); f.write(struct.pack('<iif', size, len(levels), SCALE))
        for l in levels: f.write(l.tobytes())
    inner = flat[rr < 0.9]
    print("disc at (%.1f, %.1f), radius %.1f px; photosphere over its mean: %.3f..%.3f (1st..99.9th percentile), %d levels -> %s"
          % (cx, cy, r, np.percentile(inner, 1), np.percentile(inner, 99.9), len(levels), dst))
if __name__ == '__main__': main()
