# gen_land_sbc.py - writes Mod/Data/HopelessBiosphere_Land.sbc: our land plant models, their model collections and item classes, in the
# game's own formats (copied from Keen's EarthLike files, measured 2026-11-03):
#   trees  -> TreeDefinition (PhysicalModels_Trees.sbc: Model, BranchesStartHeight, PhysicalMaterial Tree, HitPoints, CutEffect, sounds) in a
#             PhysicalModelCollection, item class MyObjectBuilder_Trees (EnvironmentItemClasses.sbc: MaxViewDistance 500, ItemSize 20);
#   shrubs -> PhysicalModelDefinition in a collection, item class MyObjectBuilder_DestroyableItems (MaxViewDistance 50 in Keen's; ours 150, since
#             our shrubs have a billboard to 80 m+; ItemSize 8).
# Each item class has the same subtype as its collection (the game finds the collection by the class's subtype).
# Weights inside a class = how often each model is picked (GAME CHOICE where no abundance was found; see the table).
# usage: python3 gen_land_sbc.py <out .sbc> <models dir (to check every .mwm exists)>
import sys, os
OUT, MD = sys.argv[1], sys.argv[2]
# species -> (variants, weight of the species in its class, branches start height m (trees; ~ the trunk height in make_tree.py), note)
TREES = [   # class HS_SavannaTrees. Serengeti woodland: Vachellia/Senegalia, Balanites, Commiphora common; marula and baobab few. Abundances NOT FOUND
            # for the Serengeti -> GAME CHOICE weights (tree_roster.md lists Kruger GAME CHOICE weights too).
    ("UmbrellaThorn", ["1", "2", "3"], 25, 1.6), ("RobustThorn", ["1", "2", "3"], 12, 1.1), ("GumArabic", ["1", "2", "3"], 12, 0.5),
    ("RedAcacia", ["1", "2", "3"], 12, 2.3), ("DesertDate", ["1", "2", "3"], 14, 1.9), ("AfricanMyrrh", ["1", "2", "3"], 12, 0.6),
    ("Marula", ["1", "2", "3"], 8, 2.1), ("Baobab", ["1", "2", "3", "Bare"], 5, 8.0),
]
SHRUBS = [  # class HS_SavannaShrubs: Solanum incanum and Hibiscus (the K=5 food set's shrub and forb). GAME CHOICE 60/40.
    ("SodomApple", ["1", "2", "3"], 60), ("LunariaHibiscus", ["1", "2", "3"], 40),
]
V3 = ["1", "2", "3"]
import json as _json   # v0.47.0: conifers with a clear bole (make_tree.py baseF): branches start at the lowest whorl of the smallest built variant
_TI = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Data", "land_branch_start.json")
BRANCH = _json.load(open(_TI)) if os.path.exists(_TI) else {}
BOREAL_TREES = [   # class HS_BorealTrees (v0.44.0). Interior Alaska: FIA single-condition plots (share of plots by forest type) gave black spruce
                   # 38, paper birch 20, white spruce 8, aspen 3, balsam poplar 3; tamarack 4 is GAME CHOICE (wet muskeg, rare as a type).
                   # Branches start: conifers the lowest whorl (make_tree.py base), broadleaves the low end of the clear trunk.
    ("BlackSpruce", V3, 38, 0.3), ("PaperBirch", V3, 20, 4.0), ("WhiteSpruce", V3, 8, 0.6), ("Aspen", V3, 3, 8.5),
    ("BalsamPoplar", V3, 3, 8.0), ("Tamarack", V3, 4, 0.8),
]
BOREAL_SHRUBS = [  # class HS_BorealShrubs: willow, alder, raspberry, serviceberry, shrubby cinquefoil (the K=5 browse/berry set). GAME CHOICE weights.
    ("BebbWillow", V3, 30), ("GreenAlder", V3, 25), ("Raspberry", V3, 20), ("Serviceberry", V3, 15), ("ShrubbyCinquefoil", V3, 10),
]
DECID_TREES = [    # class HS_DeciduousTrees (v0.45.0): live stem share, NPS NETN 2006-2026, deciduous parks, last visit, 2300 trees (research/tree_roster.md).
                   # Black birch carries yellow birch (1.6), red oak carries black oak (3.4), white oak carries chestnut oak (0.9); wild apple 1 GAME CHOICE.
                   # Branches start: the clear trunk's low end (broadleaves) or the lowest whorl (conifers) in make_tree.py.
    ("SugarMaple", V3, 17.6, 7.0), ("RedMaple", V3, 13.7, 5.0), ("Hemlock", V3, 11.0, 2.0), ("WhitePine", V3, 9.1, 8.0), ("BlackBirch", V3, 8.9, 5.0),
    ("RedOak", V3, 8.0, 8.0), ("AmericanBeech", V3, 5.9, 3.5), ("WhiteOak", V3, 2.4, 6.0), ("TulipTree", V3, 2.4, 12.0), ("WildApple", V3, 1.0, 1.2),
]
DECID_SHRUBS = [   # class HS_DeciduousShrubs: the native shrubs of NETN microplot cover: Rubus (all) 8.6, witch-hazel 7.7, spicebush 7.5. The three exotics
                   # above them (barberry, honeysuckle, buckthorn) are left out: GAME CHOICE for a natural forest.
    ("Blackberry", V3, 8.6), ("WitchHazel", V3, 7.7), ("Spicebush", V3, 7.5),
]
TROP_TREES = [     # class HS_TropicalTrees (v0.46.0): tree counts in the BCI 50 ha census (sads `bci`, 21,457 trees >= 10 cm dbh; research/tree_roster.md).
                   # Faramea carries Hirtella (686); Virola all three species; Inga all six. Palms are trees here (cut down into logs, as Keen's palms).
                   # Branches start: the clear trunk's low end; palms: the frond crown.
    ("Faramea", V3, 2403, 2.5), ("Trichilia", V3, 1763, 7.0), ("Alseis", V3, 983, 10.0), ("Virola", V3, 806, 8.0), ("Oenocarpus", V3, 788, 7.0),
    ("Poulsenia", V3, 755, 12.0), ("Quararibea", V3, 724, 9.0), ("Gustavia", V3, 644, 3.5), ("Inga", V3, 443, 4.0), ("Socratea", V3, 346, 14.0),
    ("Cecropia", V3, 289, 7.0), ("Astrocaryum", V3, 201, 11.0), ("Alchornea", V3, 157, 4.0), ("Ceiba", V3, 39, 26.0), ("Attalea", V3, 33, 7.0), ("Anacardium", V3, 22, 15.0),
]
TROP_SHRUBS = [    # class HS_TropicalShrubs: understory shrubs the >= 10 cm census leaves out; Psychotria and Piper 50/50 (GAME CHOICE)
    ("Psychotria", V3, 50), ("Piper", V3, 50),
]
TEMP_TREES = [     # class HS_TemperateTrees (v0.47.0): live stems in the NPS NCCN plots OLYM.1 (Olympic west-side valleys and coast) + LEWI (2018;
                   # research/tree_roster.md). Pacific silver fir 70 is GAME CHOICE (its 7.7 % stem share in the west-side 600-900 m plots; the K=5 Abies food).
                   # Branches start: conifers the lowest whorl of the smallest variant (make_tree.py baseF), broadleaves the clear trunk's low end.
    ("WesternHemlock", V3, 500, BRANCH["WesternHemlock"]), ("SitkaSpruce", V3, 247, BRANCH["SitkaSpruce"]), ("SilverFir", V3, 70, BRANCH["SilverFir"]),
    ("WesternRedcedar", V3, 44, BRANCH["WesternRedcedar"]), ("Cascara", V3, 36, 1.5), ("DouglasFir", V3, 22, BRANCH["DouglasFir"]),
    ("BigleafMaple", V3, 8, 3.0), ("RedAlder", V3, 6, 6.0),
]
TEMP_SHRUBS = [    # class HS_TemperateShrubs: salmonberry and red huckleberry (WA DNR PISI/OXOR constancy 88 % each), vine maple (NPS Hoh; the K=5 Acer food).
                   # Cover NOT FOUND -> GAME CHOICE weights.
    ("Salmonberry", V3, 40), ("RedHuckleberry", V3, 35), ("VineMaple", V3, 25),
]
CHAP_TREES = [     # class HS_ChaparralTrees (v0.48.0): mean cover x 100 in the 1062 chaparral plot events of the NPS SAMO vegetation-map plots
                   # (research/tree_roster.md, tools/samo_chaparral.js). Chamise carries A. sparsifolium (+80); bigpod ceanothus C. crassifolius (+120);
                   # greenbark ceanothus C. oliganthus (+130); manzanita both species. Tall shrubs are cut like trees. Branches start: near the ground.
    ("Chamise", V3, 700, 0.3), ("BigpodCeanothus", V3, 670, 0.4), ("GreenbarkCeanothus", V3, 540, 0.5), ("LaurelSumac", V3, 230, 0.5), ("ScrubOak", V3, 207, 0.3),
    ("Toyon", V3, 190, 0.5), ("MountainMahogany", V3, 180, 0.4), ("SugarBush", V3, 70, 0.5), ("Manzanita", V3, 55, 0.3), ("CoastLiveOak", V3, 44, 1.5),
    ("HollyleafCherry", V3, 40, 0.5), ("CaliforniaWalnut", V3, 10, 1.2),
]
CHAP_SHRUBS = [    # class HS_ChaparralShrubs: low shrubs, SAMO mean cover x 100: black sage 175 (+purple sage), buckwheat 66 (+ashyleaf), monkeyflower 41,
                   # chaparral yucca 14 (constancy 24 %)
    ("BlackSage", V3, 175), ("Buckwheat", V3, 66), ("Monkeyflower", V3, 41), ("ChaparralYucca", V3, 14),
]
DES_TREES = [      # class HS_DesertTrees (v0.49.0): JOTR VMI desert plot events (425), mean cover x 100: Mojave yucca 26, catclaw acacia 28 (a shrub in form),
                   # Joshua tree 12 (constancy 19 %). Branches start: the first fork (Joshua tree), near the ground (yucca, catclaw).
    ("MojaveYucca", V3, 26, 1.0), ("CatclawAcacia", V3, 28, 0.3), ("JoshuaTree", V3, 12, 2.5),
]
DES_WASH = [       # class HS_DesertWashTrees: the wash trees, JOTR mean cover x 100: palo verde 26, desert willow 21, honey mesquite 20, smoke tree 13, catclaw 28
    ("PaloVerde", V3, 26, 0.8), ("DesertWillow", V3, 21, 1.0), ("HoneyMesquite", V3, 20, 0.8), ("SmokeTree", V3, 13, 0.3), ("CatclawAcacia", V3, 28, 0.3),
]
DES_SHRUBS = [     # class HS_DesertShrubs: JOTR mean cover x 100: creosote 137, blackbrush 48, white bursage 39, cheesebush 30, brittlebush 30, desert lavender 28,
                   # Mormon tea 19 (+ California jointfir 5), buckwheat 16 (the chaparral model), cholla 18 (silver + pencil + teddy-bear), globemallow 3,
                   # beavertail 3, hedgehog cactus 2.5
    ("Creosote", V3, 137), ("Blackbrush", V3, 48), ("WhiteBursage", V3, 39), ("Cheesebush", V3, 30), ("Brittlebush", V3, 30), ("DesertLavender", V3, 28),
    ("MormonTea", V3, 24), ("Buckwheat", V3, 16), ("SilverCholla", V3, 18), ("Globemallow", V3, 3), ("Beavertail", V3, 3), ("HedgehogCactus", V3, 2.5),
]
PRAIRIE_SHRUBS = [ # class HS_PrairieShrubs (v0.50.0): shrub-stratum cover summed over the 31 herbaceous plots of the NPS WICA VMI (IRMA 2314702):
                   # prairie rose 26, leadplant 19, fringed sagewort 14, broom snakeweed 4.5, skunkbush 3, western snowberry 3, soapweed yucca 2.5
    ("PrairieRose", V3, 26), ("Leadplant", V3, 19), ("FringedSage", V3, 14), ("BroomSnakeweed", V3, 4.5), ("Skunkbush", V3, 3), ("WesternSnowberry", V3, 3),
    ("SoapweedYucca", V3, 2.5),
]
SAGE_SHRUBS = [    # class HS_SageShrubs (v0.51.0): NPS DINO VMI (IRMA 2314526) sagebrush plots, class-midpoint mean cover x 100: big sagebrush 2120 (Wyoming
                   # 1197 + mountain 582 + basin 341), black sagebrush 238, bitterbrush 91, mountain snowberry 81 (the western snowberry model), Utah
                   # serviceberry 63, broom snakeweed 54, shadscale 42, rubber rabbitbrush 40, plains prickly pear 28 (the beavertail model)
    ("BigSagebrush", V3, 2120), ("BlackSagebrush", V3, 238), ("Bitterbrush", V3, 91), ("WesternSnowberry", V3, 81), ("UtahServiceberry", V3, 63),
    ("BroomSnakeweed", V3, 54), ("Shadscale", V3, 42), ("RubberRabbitbrush", V3, 40), ("Beavertail", V3, 28),
    ("Balsamroot", V3, 46),   # arrowleaf balsamroot 0.46: the spring food forb, an item (as a ground card it hid the floor)
]
SALT_SHRUBS = [    # class HS_SaltShrubs (v0.51.0): DINO salt-desert plots: greasewood 769, shadscale 201 + mat saltbush 103, big sagebrush 272, winterfat 96,
                   # prickly pear 27, rubber rabbitbrush 18
    ("Greasewood", V3, 769), ("Shadscale", V3, 304), ("BigSagebrush", V3, 272), ("Winterfat", V3, 96), ("Beavertail", V3, 27), ("RubberRabbitbrush", V3, 18),
]
TUNDRA_SHRUBS = [  # class HS_TundraShrubs (v0.52.0): NPS ARCN VMI (IRMA 2314551) low-shrub + tussock plots, mean cover x 100: dwarf birch 1003, diamondleaf
                   # willow 857, bog blueberry 580, Richardson's + grayleaf willow 444, feltleaf willow 110, Siberian (green) alder 66
    ("DwarfBirch", V3, 1003), ("DiamondleafWillow", V3, 857), ("BogBlueberry", V3, 580), ("RichardsonWillow", V3, 444), ("FeltleafWillow", V3, 110),
    ("GreenAlder", V3, 66),
]
TUNDRA_HEATH = [   # class HS_TundraHeathShrubs (v0.52.0): ARCN dwarf-shrub plots: bog blueberry 290, dwarf birch 89, diamondleaf willow 60 (the mats are cards)
    ("BogBlueberry", V3, 290), ("DwarfBirch", V3, 89), ("DiamondleafWillow", V3, 60),
]
COLD_TREES = [("UtahJuniper", V3, 100, 0.3)]   # class HS_ColdDesertTrees (v0.51.0): Utah juniper, DINO cover 0.6 in the sagebrush plots
CANNABIS = [("Cannabis", V3, 100)]   # class HS_Cannabis (v0.44.1): a rare plant added to every vegetated mapping on the planet (Game/LandItems.cs)
# (class subtype, trees?, rows)
CLASSES = [("HS_SavannaTrees", True, TREES), ("HS_SavannaShrubs", False, SHRUBS), ("HS_BorealTrees", True, BOREAL_TREES), ("HS_BorealShrubs", False, BOREAL_SHRUBS), ("HS_DeciduousTrees", True, DECID_TREES), ("HS_DeciduousShrubs", False, DECID_SHRUBS), ("HS_TropicalTrees", True, TROP_TREES), ("HS_TropicalShrubs", False, TROP_SHRUBS), ("HS_Cannabis", False, CANNABIS), ("HS_TemperateTrees", True, TEMP_TREES), ("HS_TemperateShrubs", False, TEMP_SHRUBS), ("HS_ChaparralTrees", True, CHAP_TREES), ("HS_ChaparralShrubs", False, CHAP_SHRUBS), ("HS_DesertTrees", True, DES_TREES), ("HS_DesertWashTrees", True, DES_WASH), ("HS_DesertShrubs", False, DES_SHRUBS), ("HS_PrairieShrubs", False, PRAIRIE_SHRUBS), ("HS_SageShrubs", False, SAGE_SHRUBS), ("HS_SaltShrubs", False, SALT_SHRUBS), ("HS_ColdDesertTrees", True, COLD_TREES), ("HS_TundraShrubs", False, TUNDRA_SHRUBS), ("HS_TundraHeathShrubs", False, TUNDRA_HEATH)]
out = ['<?xml version="1.0" encoding="UTF-8"?>',
       '<!-- HopelessBiosphere land plants (David Mulkey, Hopeless Engineering). Written by tools/gen_land_sbc.py; loaded with the kelp file as our Mod folder.',
       '     Models: Mod\\Models\\HS_<species>_<n>.mwm with their _LOD1 (switch 40 m trees / 20 m shrubs) and _LOD2 billboards (200 m / 80 m). -->',
       '<Definitions xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">']
missing = []
def need(m):
    for suf in ("", "_LOD1", "_LOD2"):
        if not os.path.exists(os.path.join(MD, m + suf + ".mwm")): missing.append(m + suf)
for cls, istree, rows in CLASSES:
    for r in rows:
        sp, vs = r[0], r[1]
        for v in vs:
            m = "HS_%s_%s" % (sp, v); need(m)
            if istree:
                out += ['    <Definition xsi:type="MyObjectBuilder_TreeDefinition">', '        <Id><TypeId>TreeDefinition</TypeId><SubtypeId>%s</SubtypeId></Id>' % m,
                        '        <Model>Models\\%s.mwm</Model>' % m, '        <BranchesStartHeight>%.1f</BranchesStartHeight>' % r[3],
                        '        <PhysicalMaterial>Tree</PhysicalMaterial>', '        <HitPoints>50</HitPoints>', '        <CutEffect>ChipOff_Wood</CutEffect>',
                        '        <FallSound>ImpTreeFall</FallSound>', '        <BreakSound>ImpTreeBreak</BreakSound>', '        <Resilence>30000000</Resilence>',
                        '        <StopForceMultiplier>1.5</StopForceMultiplier>', '    </Definition>']
            else:
                out += ['    <Definition xsi:type="VR.PhysicalModelDefinition">', '        <Id><TypeId>PhysicalModelDefinition</TypeId><SubtypeId>%s</SubtypeId></Id>' % m,
                        '        <Model>Models\\%s.mwm</Model>' % m, '        <PhysicalMaterial>Wood</PhysicalMaterial>', '    </Definition>']
def collection(sub, rows, typ):
    o = ['    <Definition xsi:type="VR.PhysicalModelCollectionDefinition">', '        <Id><TypeId>PhysicalModelCollectionDefinition</TypeId><SubtypeId>%s</SubtypeId></Id>' % sub, '        <Items>']
    for r in rows:
        sp, vs, w = r[0], r[1], r[2]
        for v in vs: o.append('            <Item TypeId="%s" SubtypeId="HS_%s_%s" Weight="%.4f"/>' % (typ, sp, v, w / len(vs)))
    return o + ['        </Items>', '    </Definition>']
for cls, istree, rows in CLASSES: out += collection(cls, rows, "TreeDefinition" if istree else "PhysicalModelDefinition")
out += ['    <EnvironmentItemsDefinitions>']
for cls, istree, rows in CLASSES:
    out += ['        <Definition>', '            <Id><TypeId>MyObjectBuilder_%s</TypeId><SubtypeId>%s</SubtypeId></Id>' % ("Trees" if istree else "DestroyableItems", cls),
            '            <MaxViewDistance>%d</MaxViewDistance>' % (500 if istree else 150), '            <SectorSize>1500</SectorSize>',
            '            <PhysicalMaterial>Wood</PhysicalMaterial>', '            <ItemSize>%d</ItemSize>' % (20 if istree else 8), '        </Definition>']
out += ['    </EnvironmentItemsDefinitions>', '</Definitions>']
open(OUT, "w").write("\n".join(out) + "\n")
print("wrote", OUT, "-", ", ".join("%s %d models" % (c, sum(len(r[1]) for r in rows)) for c, _, rows in CLASSES))
if missing: print("MISSING .mwm:", " ".join(missing)); sys.exit(1)
