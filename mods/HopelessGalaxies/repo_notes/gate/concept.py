import json, math
from PIL import Image, ImageDraw, ImageFilter
from glyphs import draw
G = json.load(open("glyphs.json"))
W, H = 1400, 760; im = Image.new("RGB", (W, H), (8, 10, 18)); d = ImageDraw.Draw(im)
# --- left: front view of an ancient gate, large-grid blocks (2.5 m), aperture 30 m
cx, cy, px = 380, 380, 9.0          # pixels per metre
blk = 2.5 * px; Rin = 15.0; Rout = Rin + 2.5
# the surface: our own look -- a slow spiral of light, not a water pool
surf = Image.new("RGBA", (W, H), (0, 0, 0, 0)); sd = ImageDraw.Draw(surf)
for r in range(int(Rin * px), 0, -2):
    t = r / (Rin * px)
    sd.ellipse([cx - r, cy - r, cx + r, cy + r], fill=(int(40 + 120 * (1 - t)), int(70 + 150 * (1 - t) ** 2), int(140 + 110 * (1 - t)), 255))
for k in range(5):
    pts = [(cx + (Rin * px) * (a / 300) * math.cos(a / 300 * 5.5 + k * 2 * math.pi / 5), cy + (Rin * px) * (a / 300) * math.sin(a / 300 * 5.5 + k * 2 * math.pi / 5)) for a in range(300)]
    sd.line(pts, fill=(230, 245, 255, 120), width=4)
surf = surf.filter(ImageFilter.GaussianBlur(3)); im.paste(surf, (0, 0), surf); d = ImageDraw.Draw(im)
# ring of blocks: every grid cell whose centre lies between Rin and Rout
n = 0
for i in range(-8, 8):
    for j in range(-8, 8):
        x0, x1, y0, y1 = i * 2.5, (i + 1) * 2.5, j * 2.5, (j + 1) * 2.5
        near = math.hypot(max(x0, 0, -x1) if not (x0 <= 0 <= x1) else 0, max(y0, 0, -y1) if not (y0 <= 0 <= y1) else 0)
        far = max(math.hypot(a, b) for a in (x0, x1) for b in (y0, y1))
        if near < Rin + 1.25 and far > Rin + 0.3:
            n += 1
            d.rectangle([cx + i * blk, cy + j * blk, cx + (i + 1) * blk - 1, cy + (j + 1) * blk - 1], fill=(70, 76, 92), outline=(110, 118, 140))
# nine lock lamps around the ring, glyphs beside six of them (a dialled address)
addr = [7, 22, 13, 31, 4, 18]
for k in range(6):
    a = -math.pi / 2 + k * 2 * math.pi / 6
    lx, ly = cx + (Rout + 1.2) * px * math.cos(a), cy + (Rout + 1.2) * px * math.sin(a)
    on = True
    d.ellipse([lx - 9, ly - 9, lx + 9, ly + 9], fill=(255, 190, 90) if on else (60, 50, 40))
    if on:
        g = draw(G[addr[k]], 54, ink=(255, 210, 140)); gx, gy = cx + (Rout + 4.4) * px * math.cos(a), cy + (Rout + 4.4) * px * math.sin(a)
        im.paste(g, (int(gx - 27), int(gy - 27)), g)
d.text((cx - 150, 712), "Ancient gate, front view: %d large blocks, 30 m aperture" % n, fill=(170, 185, 210))
# --- right: the dial panel as it would read on the controller's screen
X0, Y0 = 780, 70
d.rounded_rectangle([X0, Y0, X0 + 560, Y0 + 600], 14, fill=(16, 22, 34), outline=(60, 80, 110), width=2)
d.text((X0 + 24, Y0 + 18), "HOPELESS GATE  -  this gate:  S07 Ashfall", fill=(200, 215, 235))
for k, gi in enumerate([2, 30, 11, 25, 8, 19]):
    g = draw(G[gi], 52, ink=(140, 200, 255)); im.paste(g, (X0 + 24 + k * 60, Y0 + 44), g)
d.text((X0 + 24, Y0 + 112), "KNOWN ADDRESSES", fill=(120, 140, 170))
rows = [("Home", [0, 12, 27, 5, 33, 16], "learned: built here"), ("S03 Cinder Reach", [7, 22, 13, 31, 4, 18], "learned: visited"),
        ("S11 Pale Harbour", [9, 1, 35, 20, 14, 26], "learned: plaque at S07"), ("S12 ?", [3, 24, 10, 29, None, None], "two glyphs missing")]
for r, (name, a, how) in enumerate(rows):
    y = Y0 + 140 + r * 92
    d.rounded_rectangle([X0 + 16, y, X0 + 544, y + 82], 8, fill=(24, 32, 48) if r != 1 else (40, 54, 34))
    d.text((X0 + 28, y + 8), name, fill=(220, 230, 245)); d.text((X0 + 330, y + 8), how, fill=(120, 140, 170))
    for k, gi in enumerate(a):
        if gi is None: d.text((X0 + 40 + k * 50, y + 44), "?", fill=(120, 120, 120)); continue
        g = draw(G[gi], 42, ink=(140, 200, 255)); im.paste(g, (X0 + 28 + k * 50, y + 30), g)
d.rounded_rectangle([X0 + 16, Y0 + 520, X0 + 270, Y0 + 580], 10, fill=(160, 110, 40)); d.text((X0 + 100, Y0 + 542), "DIAL  S03", fill=(20, 16, 10))
d.rounded_rectangle([X0 + 290, Y0 + 520, X0 + 544, Y0 + 580], 10, fill=(40, 46, 60)); d.text((X0 + 350, Y0 + 542), "power  30 MW  ready", fill=(170, 185, 210))
im.save("gate-concept.png"); print("ring blocks", n)
