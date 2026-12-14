#!/usr/bin/env python3
"""people_preview.py (2026-11-04, v0.67.0). A time-lapse GIF of the city's residents FROM THE REAL SIMULATION (tools/PeopleTrace.cs
runs Core/People/Residents.cs): top view, building footprints by kind (darker = more floors), walkways, one dot per resident coloured by
what they are doing; a clock and the counts. Saved tool.  usage: python3 people_preview.py <trace.json> <out.gif> [title]"""
import sys, json
from PIL import Image, ImageDraw
d = json.load(open(sys.argv[1])); title = sys.argv[3] if len(sys.argv) > 3 else ""
B = d["buildings"]; xs = [b[0] for b in B] + [b[0] + b[2] for b in B]; zs = [b[1] for b in B] + [b[1] + b[3] for b in B]
x0, x1, z0, z1 = min(xs) - 6, max(xs) + 6, min(zs) - 6, max(zs) + 6; S = min(1000 / (x1 - x0), 700 / (z1 - z0)); W, H = int((x1 - x0) * S), int((z1 - z0) * S) + 70
ACT = ["None", "Walk", "Sleep", "Eat", "Toilet", "Shower", "Work", "Chores", "Leisure", "Wait"]
COL = {"None": (120, 120, 120), "Walk": (255, 255, 255), "Sleep": (70, 90, 200), "Eat": (240, 170, 40), "Toilet": (150, 220, 250), "Shower": (90, 200, 230),
       "Work": (230, 60, 60), "Chores": (170, 120, 220), "Leisure": (80, 200, 90), "Wait": (90, 90, 90)}
KC = {"Residential": (205, 200, 185), "Mess": (230, 205, 150), "Greenhouse": (165, 205, 150), "Clinic": (235, 190, 190), "Operations": (185, 195, 225), "Lab": (195, 185, 225),
      "Workshop": (205, 175, 150), "Warehouse": (190, 165, 130), "Garage": (170, 170, 170), "Hangar": (155, 165, 180)}
P = lambda x, z: ((x - x0) * S, (z - z0) * S)
frames = []
for fr in d["frames"]:
    im = Image.new("RGB", (W, H), (38, 52, 40)); dr = ImageDraw.Draw(im)
    for w in d["walks"]:
        for x, z in w: a = P(x, z); dr.rectangle([a[0], a[1], a[0] + S, a[1] + S], fill=(150, 150, 150))
    for x, z, bw, bd, kind, fl in B:
        c = KC.get(kind, (200, 200, 200)); k = max(0.55, 1 - 0.05 * (fl - 1)); c = tuple(int(v * k) for v in c)
        a = P(x, z); b = P(x + bw, z + bd); dr.rectangle([a[0], a[1], b[0], b[1]], fill=c, outline=(60, 60, 60))
    cnt = {}
    for x, y, z, act in fr["p"]:
        n = ACT[act]; cnt[n] = cnt.get(n, 0) + 1; a = P(x + 0.5, z + 0.5); r = max(1.5, S * 0.45)
        dr.ellipse([a[0] - r, a[1] - r, a[0] + r, a[1] + r], fill=COL[n])
    t = fr["t"]; day = int(t // 24); h = t - 24 * day
    dr.rectangle([0, H - 70, W, H], fill=(20, 20, 20))
    dr.text((8, H - 64), "%s   day %d (%s)  %02d:%02d" % (title, day + 1, ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"][day % 7], int(h), int((h % 1) * 60)), fill=(255, 255, 255))
    xx = 8
    for n in ["Sleep", "Walk", "Work", "Eat", "Leisure", "Chores", "Shower", "Toilet"]:
        dr.ellipse([xx, H - 38, xx + 10, H - 28], fill=COL[n]); s = "%s %d" % (n.lower(), cnt.get(n, 0)); dr.text((xx + 14, H - 40), s, fill=(230, 230, 230)); xx += 14 + 7 * len(s) + 14
    frames.append(im)
frames[0].save(sys.argv[2], save_all=True, append_images=frames[1:], duration=120, loop=0, optimize=True)
print("wrote", sys.argv[2], len(frames), "frames", W, "x", H)
