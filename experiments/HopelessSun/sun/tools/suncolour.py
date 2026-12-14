#!/usr/bin/env python3
"""Make Hopeless Sun's COLOUR disc image (assets/SunDisc.hsun, format "HSU2") from a full-colour photograph of the Sun (owner, 2026-10-25:
"use this for the sun" -- NASA SDO's well-known extreme-ultraviolet composite, the false-colour orange Sun with its flare and prominences;
SDO images are not copyrighted, "Courtesy of NASA/SDO and the AIA, EVE, and HMI science teams").
  1. the disc: per angle (1440 of them) the steepest fall of the (smoothed) brightness within 60 px of the guess, a circle fitted by least
     squares with the outliers (prominences, the flare's plume) thrown out, four rounds;
  2. a square EXTENT disc radii on each side (the prominences and the plume beyond the limb come too; past the photograph's edge: black),
     resampled to SIZE in linear light (sRGB decoded);
  3. normalised so the disc's mean luminance (inside 0.95 of the radius) is 1: the shader multiplies by the disc's luminance;
  4. stored as sRGB bytes of value / SCALE (SCALE: the 99.99th percentile channel value, so the brightest flare is just 255), every mip
     level averaged in linear light.
Header: "HSU2", int32 size, int32 mips, float32 scale, float32 extent, then each level RGBA8 (sRGB), the largest first.
usage: suncolour.py input.jpg output.hsun [size] [extent]"""
import sys, struct
import numpy as np
from PIL import Image
from scipy import ndimage
def srgb_to_lin(c): return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)
def lin_to_srgb(c): c = np.clip(c, 0, 1); return np.where(c <= 0.0031308, c * 12.92, 1.055 * c ** (1 / 2.4) - 0.055)
def fit_disc(Y):
    H, W = Y.shape; Ys = ndimage.gaussian_filter(Y, 1.5)
    # the first guess: the disc as everything over a fifth of the middle's typical brightness (holes filled), its boundary's points round
    # the centroid, a circle through them with the outliers (the plume, the prominences) thrown out
    Yb = ndimage.gaussian_filter(Y, 4); mid = np.median(Yb[H // 3:2 * H // 3, W // 3:2 * W // 3])
    m = ndimage.binary_fill_holes(Yb > 0.2 * mid); lab, n = ndimage.label(m)
    if n > 1: m = lab == (np.argmax(np.bincount(lab.ravel())[1:]) + 1)
    edge = m & ~ndimage.binary_erosion(m); P = np.argwhere(edge)[:, ::-1].astype(float)
    A = np.c_[2 * P[:, 0], 2 * P[:, 1], np.ones(len(P))]; b = (P ** 2).sum(1); keep = np.ones(len(P), bool)
    for k in range(6):
        sol, *_ = np.linalg.lstsq(A[keep], b[keep], rcond=None); cx, cy = sol[0], sol[1]; r = np.sqrt(sol[2] + cx * cx + cy * cy)
        res = np.hypot(P[:, 0] - cx, P[:, 1] - cy) - r; keep = np.abs(res) < max(2, 2 * np.median(np.abs(res)))
    for it in range(4):
        pts = []
        for a in np.linspace(0, 2 * np.pi, 1440, endpoint=False):
            rs = np.arange(max(10, r - 60), r + 60, 0.25); px = cx + rs * np.cos(a); py = cy + rs * np.sin(a)
            ok = (px >= 0) & (py >= 0) & (px < W - 1) & (py < H - 1)
            if ok.sum() < 20: continue
            v = ndimage.map_coordinates(Ys, [py[ok], px[ok]], order=1); g = np.gradient(v); i = np.argmin(g)   # the steepest fall in linear light: the limb, not the faint glow past it
            pts.append((px[ok][i], py[ok][i]))
        P = np.array(pts); A = np.c_[2 * P[:, 0], 2 * P[:, 1], np.ones(len(P))]; b = (P ** 2).sum(1); keep = np.ones(len(P), bool)
        for k in range(4):
            sol, *_ = np.linalg.lstsq(A[keep], b[keep], rcond=None); cx, cy = sol[0], sol[1]; r = np.sqrt(sol[2] + cx * cx + cy * cy)
            res = np.hypot(P[:, 0] - cx, P[:, 1] - cy) - r; keep = np.abs(res) < max(2, 2.5 * np.median(np.abs(res)))
    return cx + 0.5, cy + 0.5, r, keep.sum(), len(P), np.median(np.abs(res[keep]))    # +0.5: pixel i spans [i, i + 1]
def main():
    src, dst = sys.argv[1], sys.argv[2]
    size = int(sys.argv[3]) if len(sys.argv) > 3 else 1024; extent = float(sys.argv[4]) if len(sys.argv) > 4 else 1.3
    lin = srgb_to_lin(np.asarray(Image.open(src).convert('RGB'), dtype=np.float64) / 255)
    Y = lin @ [0.2126, 0.7152, 0.0722]
    cx, cy, r, kept, tot, resid = fit_disc(Y)
    half = extent * r; x0, y0 = cx - half, cy - half
    chans = []
    for c in range(3):
        ch = Image.fromarray(lin[:, :, c].astype(np.float32))
        chans.append(np.asarray(ch.transform((size, size), Image.EXTENT, (x0, y0, x0 + 2 * half, y0 + 2 * half), resample=Image.BICUBIC, fillcolor=0), dtype=np.float64))
    a = np.clip(np.stack(chans, -1), 0, None)
    gy, gx = np.mgrid[0:size, 0:size]; rho = np.hypot(gx + 0.5 - size / 2, gy + 0.5 - size / 2) / (size / 2) * extent
    mean = (a @ [0.2126, 0.7152, 0.0722])[rho < 0.95].mean(); a /= mean
    scale = float(np.percentile(a, 99.99)); scale = max(scale, 1.0)
    levels = []
    while True:
        e = np.round(lin_to_srgb(a / scale) * 255).astype(np.uint8)
        levels.append(np.concatenate([e, np.full(e.shape[:2] + (1,), 255, np.uint8)], -1))
        if a.shape[0] == 1: break
        a = a.reshape(a.shape[0] // 2, 2, a.shape[1] // 2, 2, 3).mean(axis=(1, 3))
    with open(dst, 'wb') as f:
        f.write(b'HSU2'); f.write(struct.pack('<iiff', size, len(levels), scale, extent))
        for l in levels: f.write(l.tobytes())
    print("disc at (%.2f, %.2f), radius %.2f px (%d of %d limb points kept, median residual %.2f px); square %.2f radii a side; disc mean luminance 1; scale %.3f; %d levels -> %s"
          % (cx, cy, r, kept, tot, resid, extent, scale, len(levels), dst))
if __name__ == '__main__': main()
