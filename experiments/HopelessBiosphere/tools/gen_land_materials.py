# gen_land_materials.py - writes our land ground materials into Data/HopelessBiosphere_VoxelMaterials.template.sbc (between the LAND markers):
# each is a COPY of one of Keen's planet materials (Content/Data/VoxelMaterials_planetary.sbc, read here, so every texture name and value is the
# game's own), with: our SubtypeId; texture paths made absolute with {CONTENT} (the plugin puts the game's Content folder there at load);
# the foliage arrays replaced by our cards baked from our 3D plants (tools/bake_landcards.py) with their card size and density;
# ColorKey removed (that colour maps Keen's planet _mat.png pixels to a material; ours are only set by the plugin). (saved tool, v0.44.0)
# usage: python3 gen_land_materials.py <seabed dir> <Keen's VoxelMaterials_planetary.sbc>
import sys, os, re
S, KEEN = sys.argv[1], sys.argv[2]
# ours, Keen's source material, card set, cards, card width m, card height m, foliage density (GAME CHOICE; Keen: Grass 5, Grass_old 3, Woods_grass 4), note
TABLE = [
    ("HS_SavannaLong", "Grass_old", "SavannaLong", 14, 1.4, 2.5, 3, "long-grass savanna under the trees: red oat grass 6 of 14 cards (the dominant long grass), spear 2, pitscented 2, Echinochloa, thready and yellow thatching, guinea grass 1 each"),
    ("HS_SavannaShort", "Grass_old", "SavannaShort", 12, 1.2, 1.0, 5, "short-grass plain (no trees): Bermuda, Sporobolus ioclados, Digitaria ternata, Harpachne, Andropogon greenwayi, Aristida, green and dry"),
    ("HS_BorealFloor", "Woods_grass", "BorealFloor", 8, 1.0, 1.5, 3, "boreal forest floor (moss) under the trees: horsetail 3 of 8 cards, cloudberry 3, bluejoint 1, cotton-grass 1"),
    ("HS_BorealMeadow", "Grass", "BorealMeadow", 8, 1.0, 1.5, 5, "boreal openings and wet meadows: bluejoint 4 of 8 cards (green and cured), cotton-grass 2, horsetail 1, cloudberry 1"),
    ("HS_DeciduousFloor", "Woods_grass", "DeciduousFloor", 8, 1.0, 1.0, 2, "deciduous leaf litter (NETN: understory mean 41 %): ferns 6 of 8 cards (sensitive 3, wood 2, Christmas 1; NETN ferns ~15 % cover), Pennsylvania sedge 2 (Carex 4.2 %)"),
    ("HS_TropicalFloor", "Woods_grass", "TropicalFloor", 6, 1.0, 1.4, 2, "rain forest litter (Luquillo: 70 % ground without plants): palm seedlings 3 of 6 cards, Danaea-type ferns 3 (GAME CHOICE)"),
    ("HS_TundraShrub", "Woods_grass bare", "TundraShrub", 10, 1.4, 0.7, 4, "moist shrub-tussock tundra (NPS ARCN mean cover: bog blueberry 5.8, Labrador tea 4.3, lingonberry 3.7, horsetail 2.7, cottongrass 2.5 + tussocks 8 %, Bigelow's sedge 2.2, crowberry 1.6, cloudberry 1.2): cottongrass 2 of 10 cards (green, cured), sedge 2, blueberry, Labrador tea, lingonberry, horsetail, crowberry, cloudberry 1 each; density 4 (moss 43 %, bare 4 %)"),
    ("HS_TundraHeath", "Grass_old bare", "TundraHeath", 8, 1.3, 0.4, 3, "dry dwarf-shrub heath (NPS ARCN mean cover: mountain avens 17.8, white heather 3.5, bog blueberry 2.9, crowberry 2.1, net-leaf willow 1.8, lingonberry 1.6; lichen 19 %): avens 2 of 8 cards, heather, blueberry, crowberry, net-leaf willow, lingonberry, reindeer lichen 1 each; density 3 (bare 18 %)"),
    ("HS_SageSteppe", "Grass_old bare", "SageSteppe", 10, 2.4, 1.0, 2, "sagebrush steppe (NPS DINO mean cover: Sandberg bluegrass + muttongrass 4.2, cheatgrass 3.5, needle-and-thread 2.7, bluebunch wheatgrass 1.6, balsamroot 0.5, Indian ricegrass 0.4): bluegrass 2 of 8 cards (green, cured), cheatgrass 2 (green, cured), wheatgrass 2 (green, cured), needle-and-thread, ricegrass 1 each, + black sagebrush and a small big sagebrush (sagebrush is 21 % of the measured cover; the item-spot limit leaves it rare near the eye: GAME CHOICE); balsamroot is a shrub item (its card hid the floor); density 2 (bare 28 %: GAME CHOICE)"),
    ("HS_SaltDesert", "DustyRocks3", "SaltDesert", 6, 1.0, 1.0, 1, "salt desert (NPS DINO mean cover: cheatgrass 9.6, needle-and-thread 1.0, Indian ricegrass 0.9, bluegrass 1.3): cheatgrass 3 of 6 cards (2 cured), ricegrass, needle-and-thread (cured), bluegrass (cured); density 1 (bare 47 %)"),
    ("HS_PrairieUpland", "Grass_02", "PrairieUpland", 8, 1.0, 2.0, 5, "mixed-grass upland (NPS WICA mean cover: little bluestem 11.6, threadleaf sedge 5.8, big bluestem 4.3, needle-and-thread 4.0, sideoats 2.6, scurfpea 2.2, blue grama 1.8): little bluestem 2 of 8 cards (green, copper-cured), sedge, big bluestem, needle-and-thread, sideoats, blue grama, scurfpea 1 each; density 5 (sod: bare 8 %)"),
    ("HS_PrairieSwale", "Grass_02", "PrairieSwale", 8, 1.0, 1.2, 5, "swales and flats (NPS WICA mean cover: Kentucky bluegrass 9.6, western wheatgrass 7.9, scurfpea 5.6, green needlegrass 5.5, little bluestem 3.4, Louisiana sagewort 2.7): bluegrass 2 of 8 cards, wheatgrass 2, green needlegrass, scurfpea, sagewort, little bluestem 1 each; density 5 (bare 5 %)"),
    ("HS_DesertScrub", "DustyRocks", "DesertScrub", 8, 1.0, 1.0, 1, "creosote-bursage scrub (JOTR plot cover: big galleta 0.43, red brome 0.40, desert needlegrass 0.10): galleta 3 of 8 cards (green, cured), red brome 3, needlegrass 2; density 1 (bare ground between shrubs: GAME CHOICE); globemallow is a shrub item only (v0.49.0: its card hid the floor)"),
    ("HS_DesertWash", "PertamSand", "DesertWash", 6, 1.0, 1.0, 1, "sandy washes: big galleta 2 of 6 cards, red brome 2, desert palafox 2 (the K=5 food forb of sandy washes; GAME CHOICE)"),
    ("HS_ChaparralFloor", "Grass_old", "ChaparralFloor", 6, 1.2, 1.0, 1, "chaparral shrub stands (SAMO plots: sand 14 %, small rocks 10 %, litter 10 % under the shrubs): melic 2 of 6 cards, ripgut brome 2, wild oat 2 (GAME CHOICE, sparse; yucca is a shrub item, not a card)"),
    ("HS_ChaparralGrass", "Grass_old", "ChaparralGrass", 8, 1.2, 1.2, 5, "chaparral annual-grass openings: ripgut brome 3 of 8 cards (SAMO Bromus 0.43), wild oat 2 (Avena 0.13), melic 2 (0.30), black mustard 1 (Brassica+Hirschfeldia 0.12)"),
    ("HS_TemperateFloor", "Woods_grass", "TemperateFloor", 6, 1.6, 1.4, 2, "temperate rain forest moss floor (EV12 moss 7-22 %, litter): oxalis 2 of 6 cards, deer fern 1, sword fern 1, kinnikinnick 2 (WA DNR PISI/OXOR constancy: oxalis, deer fern, sword fern 100 %; kinnikinnick GAME CHOICE)"),
    ("HS_TemperateHerb", "Grass", "TemperateHerb", 8, 1.6, 1.4, 5, "temperate rain forest fern layer (EV12 herbs/ferns 20-54 %): sword fern 3 of 8 cards, deer fern 2, oxalis 2, woodrush 1 (PISI/OXOR constancy 100/100/100/88 %)"),
    ("HS_TropicalHerb", "Grass", "TropicalHerb", 6, 1.0, 1.4, 5, "rain forest herb patches (Luquillo herbaceous cover 20 %): palm seedlings and ferns, dense (GAME CHOICE)"),
    ("HS_DeciduousHerb", "Grass", "DeciduousHerb", 8, 1.0, 1.2, 5, "deciduous herb layer and gaps: sensitive and wood fern, Pennsylvania sedge, Virginia wildrye (green and cured), buttercup, dandelion, curly dock (the food forbs: GAME CHOICE share, rare under canopy in NETN)"),
]
keen = open(KEEN).read()
def block(name):
    m = re.search(r'(<VoxelMaterial xsi:type="MyObjectBuilder_Dx11VoxelMaterialDefinition">(?:(?!</VoxelMaterial>).)*?<SubtypeId>%s</SubtypeId>.*?</VoxelMaterial>)' % re.escape(name), keen, re.S)
    if not m: sys.exit("Keen's material %s not found" % name)
    b = m.group(1); return b[b.rfind('<VoxelMaterial xsi:type="MyObjectBuilder_Dx11VoxelMaterialDefinition">'):]
out = ["<!-- LAND BEGIN: written by tools/gen_land_materials.py; do not edit by hand -->"]
for sub, src, cards, n, w, h, dens, note in TABLE:
    b = block(src)
    b = b.replace('<VoxelMaterial xsi:type="MyObjectBuilder_Dx11VoxelMaterialDefinition">', '<VoxelMaterial xsi:type="MyObjectBuilder_Dx11VoxelMaterialDefinition"> <!-- %s (HopelessBiosphere): copy of Keen\'s %s; %s -->' % (sub, src, note), 1)
    b = re.sub(r"<SubtypeId>%s</SubtypeId>" % re.escape(src), "<SubtypeId>%s</SubtypeId>" % sub, b, count=1)
    b = re.sub(r">(Textures\\[^<]+)<", lambda mm: ">{CONTENT}\\" + mm.group(1) + "<", b)
    b = re.sub(r"\s*<ColorKey[^>]*/>", "", b)
    col = "\n".join("\t\t\t\t<Color>{FOLDER}\\Mod\\Textures\\Land\\Cards\\%s_%02d_cm.dds</Color>" % (cards, i) for i in range(1, n + 1))
    nrm = "\n".join("\t\t\t\t<Normal>{FOLDER}\\Mod\\Textures\\Land\\Cards\\%s_%02d_ng.dds</Normal>" % (cards, i) for i in range(1, n + 1))
    fol = ("<FoliageColorTextureArray>\n%s\n\t\t\t</FoliageColorTextureArray>\n\t\t\t<FoliageNormalTextureArray>\n%s\n\t\t\t</FoliageNormalTextureArray>\n"
           "\t\t\t<FoliageDensity>%s</FoliageDensity>\n\t\t\t<FoliageScale>\n\t\t\t\t<X>%s</X>\n\t\t\t\t<Y>%s</Y>\n\t\t\t</FoliageScale>\n\t\t\t<FoliageRandomRescaleMult>0.20</FoliageRandomRescaleMult>\n\t\t\t<FoliageType>0</FoliageType>") % (col, nrm, dens, w, h)
    b = re.sub(r"<FoliageColorTextureArray>.*?</FoliageColorTextureArray>\s*<FoliageNormalTextureArray>.*?</FoliageNormalTextureArray>", "__FOL__", b, flags=re.S)
    for tag in ("FoliageDensity", "FoliageRandomRescaleMult", "FoliageType"): b = re.sub(r"\s*<%s>[^<]*</%s>" % (tag, tag), "", b)
    b = re.sub(r"\s*<FoliageScale>.*?</FoliageScale>", "", b, flags=re.S)
    if "__FOL__" not in b: b = b.replace("</VoxelMaterial>", "\t__FOL__\n\t\t</VoxelMaterial>")
    b = b.replace("__FOL__", fol)
    out.append("\t\t" + b)
out.append("<!-- LAND END -->")
p = os.path.join(S, "Data/HopelessBiosphere_VoxelMaterials.template.sbc"); t = open(p).read()
if "<!-- LAND BEGIN" in t: t = t[:t.index("<!-- LAND BEGIN")] + "\n".join(out) + t[t.index("<!-- LAND END -->") + len("<!-- LAND END -->"):]
else:
    # first run: drop the hand-written savanna blocks of v0.43.0, then insert before </VoxelMaterials>
    for sub in ("HS_SavannaLong", "HS_SavannaShort"):
        i = t.find("<!-- %s (HopelessBiosphere v0.43.0)" % sub)
        if i >= 0: a = t.rfind("\t\t<VoxelMaterial", 0, i); e = t.index("</VoxelMaterial>", i) + len("</VoxelMaterial>\n"); t = t[:a] + t[e:]
    i = t.rindex("</VoxelMaterials>"); t = t[:i] + "\n".join(out) + "\n\t" + t[i:]
open(p, "w").write(t)
print("wrote", len(TABLE), "land materials:", ", ".join(x[0] for x in TABLE))
