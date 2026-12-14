# render_landcover.py (HopelessBiosphere, 2026-11-02) - top-down look of each biome's ground, from the REAL plugin code's choice per metre
# (Tests/LandCoverCheck.exe writes <prefix>_ground.bin: for each biome a 512 x 512 m patch, 1 m a pixel, the material slot LandCover.Pick
# gives) painted with the game's own voxel textures (Content\Textures\Voxels\*_cm.dds), one texture repeat every TILE metres.
# Not shown: the game's triplanar blend between materials, grass blades, trees and bushes. (saved tool)
# usage: python3 render_landcover.py <prefix> <VoxelMaterials_planetary.sbc> <Content dir> <out.png> [metres shown, default 192]
import sys, re, struct, os, numpy as np
from PIL import Image, ImageDraw
P, SBC, CONTENT, OUT = sys.argv[1:5]; SHOW = int(sys.argv[5]) if len(sys.argv) > 5 else 192
TILE, PXM = 8, 4                           # GAME CHOICE for the picture: 8 m a texture repeat, 4 px a metre
names = open(P + "_materials.txt").read().split("\n")
s = open(SBC, encoding="utf-8-sig").read(); tex = {}
for m in re.finditer(r"<VoxelMaterial[^>]*>(.*?)</VoxelMaterial>", s, re.S):
    b = m.group(1); sid = re.search(r"<SubtypeId>([^<]+)", b).group(1); c = re.search(r"<ColorMetalXZnY>([^<]+)", b)
    if c: tex[sid] = os.path.join(CONTENT, c.group(1).strip().replace("\\", "/"))
img = {}
for n in names:
    im = Image.open(tex[n]); im.load(); img[n] = np.array(im.convert("RGB").resize((TILE * PXM, TILE * PXM), Image.LANCZOS))
BIO = ["Tundra", "Boreal forest", "Deciduous forest", "Temperate rain forest", "Tropical rain forest", "Savanna", "Subtropical desert", "Temperate grassland", "Woodland / shrubland (chaparral)", "Cold desert"]
raw = open(P + "_ground.bin", "rb").read(); off = 0; tiles = []
while off < len(raw):
    b, at = struct.unpack_from("<ii", raw, off); off += 8; g = np.frombuffer(raw, np.uint8, 512 * 512, off).reshape(512, 512); off += 512 * 512
    g = g[256 - SHOW // 2: 256 + SHOW // 2, 256 - SHOW // 2: 256 + SHOW // 2]
    big = np.repeat(np.repeat(g, PXM, 0), PXM, 1); out = np.zeros(big.shape + (3,), np.uint8)
    yy, xx = np.mgrid[0:big.shape[0], 0:big.shape[1]]; ty, tx = yy % (TILE * PXM), xx % (TILE * PXM)
    for k, n in enumerate(names):
        msk = big == k
        if msk.any(): out[msk] = img[n][ty[msk], tx[msk]]
    t = Image.fromarray(out); d = ImageDraw.Draw(t); used = [names[k] for k in np.unique(g)]
    shares = ", ".join("%s %d%%" % (names[k], round(100 * (g == k).mean())) for k in np.unique(g))
    d.rectangle([0, 0, t.width, 34], fill=(255, 255, 255)); d.text((6, 4), "%s%s  (%d m across)" % (BIO[b], "" if at >= 0 else " - not on EarthLike's map", SHOW), fill=(0, 0, 0)); d.text((6, 19), shares, fill=(40, 40, 40))
    tiles.append(t)
W = tiles[0].width; cols = 5; rows = (len(tiles) + cols - 1) // cols
sheet = Image.new("RGB", (cols * W + (cols - 1) * 6, rows * W + (rows - 1) * 6), (255, 255, 255))
for i, t in enumerate(tiles): sheet.paste(t, ((i % cols) * (W + 6), (i // cols) * (W + 6)))
sheet.save(OUT); print("wrote", OUT, sheet.size)
