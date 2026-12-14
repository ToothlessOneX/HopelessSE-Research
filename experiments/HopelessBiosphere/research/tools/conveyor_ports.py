#!/usr/bin/env python3
"""Compute conveyor ports of a large-grid SE block exactly like
Sandbox MyConveyorLine.GetBlockLinePositions (decompiled 2026-11-04):
  dummy name split by '_': [0]=='detector' and [1] startswith 'conveyor'
  type SMALL if [2]=='small' else LARGE; 'in'/'out' tokens set one-way conductivity
  v = dummy.Translation + ModelOffset + Size*0.5*2.5
  cell = clamp(floor(v/2.5), 0, Size-1)
  dir  = dominant axis of (v - (cell+0.5)*2.5)
  port LocalGridPosition = cell - Center   (block-local, before block rotation)
Two ports connect when port B sits at A.LocalGridPosition+dir(A) with the
opposite direction, both are on the same grid and have the same line type.
Usage: python3 -I conveyor_ports.py <model.mwm> SX SY SZ [CX CY CZ]"""
import sys, math, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from mwm_dummies import dummies

DIRS = {(0,0,-1):'Forward(-Z, sbc Front)', (0,0,1):'Backward(+Z, sbc Back)',
        (-1,0,0):'Left(-X)', (1,0,0):'Right(+X)', (0,1,0):'Up(+Y, sbc Top)', (0,-1,0):'Down(-Y, sbc Bottom)'}

def ports(path, size, center=(0,0,0), cube=2.5):
    out = []
    for name, m, _ in dummies(path):
        parts = name.lower().split('_')
        if len(parts) < 2 or parts[0] != 'detector' or not parts[1].startswith('conveyor'):
            continue
        typ = 'SMALL' if len(parts) > 2 and parts[2] == 'small' else 'LARGE'
        cond = 'FULL'
        if 'in' in parts[2:4]: cond = 'IN-only'
        if 'out' in parts[2:4]: cond = 'OUT-only'
        v = [m[12+i] + size[i]*0.5*cube for i in range(3)]
        cell = [min(max(math.floor(v[i]/cube), 0), size[i]-1) for i in range(3)]
        d = [v[i] - (cell[i]+0.5)*cube for i in range(3)]
        ax = max(range(3), key=lambda i: abs(d[i]))
        vec = [0,0,0]; vec[ax] = 1 if d[ax] > 0 else -1
        local = tuple(cell[i]-center[i] for i in range(3))
        out.append((name, tuple(cell), local, DIRS[tuple(vec)], typ, cond))
    return out

if __name__ == '__main__':
    a = sys.argv
    size = tuple(int(x) for x in a[2:5]); center = tuple(int(x) for x in a[5:8]) if len(a) > 7 else (0,0,0)
    for p in ports(a[1], size, center):
        print(f"{p[0]:28s} cell(0-based)={p[1]} local(from Center)={p[2]} face={p[3]} {p[4]} {p[5]}")
