#!/usr/bin/env python3
"""Print the dummies (name + position + axes) stored in a Space Engineers .mwm model.
Usage: python3 -I mwm_dummies.py <file.mwm> [name-filter]
Format: VRage MyModelImporter tag "Dummies": int32 count, then per dummy:
  .NET string name, Matrix (16 x float32, row-major, translation in M41..M43),
  int32 n, then n pairs of .NET strings (custom data).
Model units are metres; origin is the block centre."""
import struct, sys

def rd_str(b, p):
    n = 0; s = 0
    while True:
        c = b[p]; p += 1
        n |= (c & 0x7F) << s; s += 7
        if c < 0x80: break
    return b[p:p+n].decode('utf-8', 'replace'), p + n

def dummies(path):
    b = open(path, 'rb').read()
    tag = b'\x07Dummies'
    i = b.find(tag)
    i = b.find(tag, i + 1)          # first hit is the index table, second is the data
    p = i + len(tag)
    cnt = struct.unpack_from('<i', b, p)[0]; p += 4
    out = []
    for _ in range(cnt):
        name, p = rd_str(b, p)
        m = struct.unpack_from('<16f', b, p); p += 64
        n = struct.unpack_from('<i', b, p)[0]; p += 4
        props = {}
        for _ in range(n):
            k, p = rd_str(b, p); v, p = rd_str(b, p); props[k] = v
        out.append((name, m, props))
    return out

if __name__ == '__main__':
    flt = sys.argv[2] if len(sys.argv) > 2 else ''
    for name, m, props in dummies(sys.argv[1]):
        if flt and flt not in name: continue
        right = m[0:3]; up = m[4:7]; fwd = m[8:11]; t = m[12:15]
        print(f"{name:34s} pos=({t[0]:6.2f},{t[1]:6.2f},{t[2]:6.2f}) "
              f"right=({right[0]:5.2f},{right[1]:5.2f},{right[2]:5.2f}) "
              f"up=({up[0]:5.2f},{up[1]:5.2f},{up[2]:5.2f}) "
              f"back(+Z)=({fwd[0]:5.2f},{fwd[1]:5.2f},{fwd[2]:5.2f})")
