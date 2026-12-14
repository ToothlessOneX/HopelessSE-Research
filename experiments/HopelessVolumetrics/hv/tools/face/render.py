# Rasterise the patch list the app really produced.
#
# A monospace bitmap is used for text so a preview's character widths match the
# CharW the layout was measured against: if a label overflows in game it must
# overflow here too, or the preview is lying.
import sys, os, math
from PIL import Image, ImageDraw, ImageFont

SHAPES = {0: 'rect', 1: 'text', 2: 'circle', 3: 'tri', 4: 'ring'}
FONTS = {}

def font(px):
    px = max(6, int(round(px)))
    if px not in FONTS:
        for p in ("/usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf",
                  "/usr/share/fonts/dejavu/DejaVuSansMono.ttf"):
            if os.path.exists(p):
                FONTS[px] = ImageFont.truetype(p, px)
                break
        else:
            FONTS[px] = ImageFont.load_default()
    return FONTS[px]

def rgb(v, a):
    return ((v >> 16) & 255, (v >> 8) & 255, v & 255, a)

def draw_frame(items, w, h, char_w, line_h):
    img = Image.new('RGBA', (int(w), int(h)), (0, 0, 0, 255))
    for it in items:
        sh, x, y, pw, ph, rot, col, al, sc, align, text = it
        kind = SHAPES.get(sh, 'rect')
        if kind == 'text':
            # The layout stored X as the LEFT edge for every alignment and W as
            # the width it MEASURED the string at, so the preview renders the
            # string at whatever size DejaVu gives and then squeezes it into
            # exactly (W, LineH*scale). Both dimensions then match what the
            # layout believed, which is the only way an overlap seen here is an
            # overlap that will happen in game: DejaVu's glyph box is 1.94
            # times its advance and the LCD font's is 1.58, so a preview drawn
            # at a width-matched size overstates every height by a quarter.
            if not text:
                continue
            bw, bh = max(1, int(round(pw))), max(1, int(round(line_h * sc)))
            f = font(bh / 1.17)
            tmp = Image.new('RGBA', (max(1, int(f.getlength(text)) + 2),
                                     max(1, int(bh * 1.25))), (0, 0, 0, 0))
            ImageDraw.Draw(tmp).text((0, 0), text, font=f, fill=rgb(col, al))
            tmp = tmp.crop(tmp.getbbox() or (0, 0, 1, 1)).resize(
                (bw, max(1, int(bh * 0.78))), Image.LANCZOS)
            img.alpha_composite(tmp, (int(round(x)),
                                      int(round(y + bh * 0.16))))
            continue
        lay = Image.new('RGBA', (int(w), int(h)), (0, 0, 0, 0))
        d = ImageDraw.Draw(lay)
        if abs(rot) < 1e-4 and kind == 'rect':
            d.rectangle([x - pw / 2.0, y - ph / 2.0, x + pw / 2.0,
                         y + ph / 2.0], fill=rgb(col, al))
        elif kind in ('circle', 'ring'):
            d.ellipse([x - pw / 2.0, y - ph / 2.0, x + pw / 2.0,
                       y + ph / 2.0], fill=rgb(col, al))
        else:
            c, s = math.cos(rot), math.sin(rot)
            hw, hh = pw / 2.0, ph / 2.0
            pts = [(-hw, -hh), (hw, -hh), (hw, hh), (-hw, hh)]
            if kind == 'tri':
                pts = [(0, -hh), (hw, hh), (-hw, hh)]
            d.polygon([(x + px_ * c - py_ * s, y + px_ * s + py_ * c)
                       for px_, py_ in pts], fill=rgb(col, al))
        img.alpha_composite(lay)
    return img.convert('RGB')

def main():
    src, outdir = sys.argv[1], sys.argv[2]
    os.makedirs(outdir, exist_ok=True)
    frames, name, w, h, items = [], None, 0, 0, []
    def flush():
        if name is None:
            return
        cw = 19.0 * (w / 512.0) if w >= 512 else 19.0
        lh = 30.0 * (w / 512.0) if w >= 512 else 30.0
        img = draw_frame(items, w, h, cw, lh)
        img.save(os.path.join(outdir, name + '.png'))
        frames.append((name, img))
    for line in open(src):
        p = line.rstrip('\n').split('\t')
        if p[0] == 'FRAME':
            flush()
            name, w, h, items = p[1], float(p[2]), float(p[3]), []
        elif p[0] == 'P':
            items.append((int(p[1]), float(p[2]), float(p[3]), float(p[4]),
                          float(p[5]), float(p[6]), int(p[7]), int(p[8]),
                          float(p[9]), int(p[10]),
                          p[11] if len(p) > 11 else ''))
    flush()
    day = [i for n, i in frames if n.startswith('day-')]
    if day:
        day[0].save(os.path.join(outdir, 'a_day.gif'), save_all=True,
                    append_images=day[1:], duration=180, loop=0)
    print("wrote %d frames to %s" % (len(frames), outdir))

main()
