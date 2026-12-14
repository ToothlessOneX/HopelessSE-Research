# make_grasses.py - HopelessBiosphere land grasses: one texture atlas and two models (growing, cured) per species, every leaf a curved
# ribbon cut at 5 cm wind bands (method of make_seagrass.py v2 / make_grasstuft.py). Replaces make_grasstuft.py (red oat grass is the
# first row of SPECIES, same values). The food plants most herbivores share (research/tree_roster.md, food-web counts).
# Photos looked at first, each species (Wikimedia Commons, in the browser, 2026-11-02/03; titles in SPECIES[...]["photos"]).
# Sizes from floras (SPECIES[...]["src"]); GAME CHOICE where marked. Normals lean UP (ground cover rule, foliage-asset-pipeline).
# usage: python3 make_grasses.py <out dir> <texture folder in game paths, e.g. Textures\Land> [species ...]
import sys, os, math, struct, random, json
import numpy as np
from PIL import Image, ImageDraw
OUT = sys.argv[1]; TEXDIR = sys.argv[2]; ONLY = sys.argv[3:]; os.makedirs(OUT, exist_ok=True)
sys.argv = [sys.argv[0], os.path.join(OUT, "_unused"), TEXDIR]
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K
TW, TH = 640, 2048; CW = 128; HEAD = (0, 512); SPIKE = (512, 1024); CULM = (1024, 2048)   # column 4 regions (rows)
C = lambda *a: np.array(a, float)
SPECIES = {
 "RedOatGrass": dict(name="red oat grass, Themeda triandra", head="droop", mat=False,
   src="Edgar & Connor 2000 (Flora of New Zealand V, nzflora.info): culm 25-90 cm; leaf 15-35 cm x c. 2 mm; panicle 15-35 cm; awn 3.5-5.5 cm geniculate",
   photos="Themeda triandra plant12/plant4/head10; Red Grass (Themeda triandra) 6021596923, 13912868212; Kangaroo Grass Wyndham Vale 4530201149; zebras Masai Mara",
   leaves=130, crown=0.05, leafL=(0.15, 0.35), leafW=0.004, sheath=(0.04, 0.12), arch=(0.2, 1.4), culms=9, culmH=(0.45, 0.90), culmW=0.003, culmArch=(0.25, 0.7),
   green=[C(.30,.42,.14), C(.36,.40,.22)], greentip=[C(.42,.40,.18), C(.50,.30,.20)], cured=C(.62,.50,.28), curedtip=C(.70,.56,.34), dead=C(.42,.36,.28),
   culmcol=C(.66,.55,.36), headcol=C(.59,.27,.16), awncol=C(.22,.15,.10)),
 "BermudaGrass": dict(name="Bermuda grass, Cynodon dactylon", head="digit", mat=True,
   src="Edgar & Connor (nzflora.info Cynodon dactylon): culm 10-50 cm; leaf 1.6-9 cm x 1-3 mm; racemes (3)4-6(7), 1.5-6 cm; stolons long-creeping, rooting at nodes",
   photos="Cynodon dactylon 12 09 2012; Starr 080531-4786; Starr-130617-4976 seedheads; Bermuda grass (Cynodon dactylon); Cynodon dactylon RF; Starr 050225-4678",
   leaves=170, crown=0.30, leafL=(0.03, 0.09), leafW=0.0025, sheath=(0.005, 0.03), arch=(0.9, 1.9), culms=10, culmH=(0.12, 0.30), culmW=0.0018, culmArch=(0.05, 0.3),
   digits=(4, 6), digitL=(0.03, 0.05),
   green=[C(.30,.45,.16), C(.34,.46,.20)], greentip=[C(.36,.48,.20), C(.40,.44,.22)], cured=C(.60,.52,.32), curedtip=C(.66,.58,.38), dead=C(.45,.40,.30),
   culmcol=C(.45,.48,.25), headcol=C(.36,.32,.22), awncol=C(.36,.32,.22)),
 "SpearGrass": dict(name="spear grass, Heteropogon contortus", head="awnspike", mat=False,
   src="Kew GrassBase (Heteropogon contortus): culm 30-100 cm; leaf 3-30 cm x 2-8 mm; raceme 3-10 cm; principal awn 50-80 mm; nodes black, glume dark brown",
   photos="Heteropogon contortus.jpg; Tanglehead Grass at sunset 51885575971; Spear Grass 12819089804, intertwined awns 12818793383; Starr 061108-9733/9723/9734, 080207-2373",
   leaves=110, crown=0.05, leafL=(0.10, 0.30), leafW=0.005, sheath=(0.05, 0.12), arch=(0.15, 1.0), culms=12, culmH=(0.40, 0.95), culmW=0.0028, culmArch=(0.15, 0.5), culmLeaves=1,
   green=[C(.32,.44,.16), C(.38,.42,.18)], greentip=[C(.44,.40,.18), C(.52,.36,.20)], cured=C(.64,.46,.28), curedtip=C(.70,.48,.30), dead=C(.44,.36,.26),
   culmcol=C(.62,.50,.32), headcol=C(.30,.20,.12), awncol=C(.18,.11,.07)),
 "BigBluestem": dict(name="big bluestem, Andropogon gerardii", head="turkeyfoot", mat=False,
   src="minnesotawildflowers.info (Big Bluestem): 2-7 ft tall; leaves up to 18 in long, to 1/2 in wide, green to blue-green; 2-6 spikes 2-4 in long; stems bluish to purple; spikelets purplish",
   photos="Andropogon gerardii.jpg; big bluestem 48666009978, 48666464716, 51501245944, 51500532791, 48666375506, 51500532246, 53117770275",
   leaves=70, crown=0.07, leafL=(0.25, 0.45), leafW=0.008, sheath=(0.06, 0.15), arch=(0.3, 1.3), culms=12, culmH=(1.0, 1.9), culmW=0.005, culmArch=(0.05, 0.22), culmLeaves=3,
   digits=(3, 3), digitL=(0.05, 0.10),
   green=[C(.26,.40,.22), C(.28,.38,.28)], greentip=[C(.32,.40,.26), C(.40,.32,.30)], cured=C(.55,.32,.20), curedtip=C(.62,.40,.24), dead=C(.42,.32,.24),
   culmcol=C(.42,.30,.36), headcol=C(.40,.22,.30), awncol=C(.40,.22,.30)),
 "BlueGrama": dict(name="blue grama, Bouteloua gracilis", head="eyelash", mat=False,
   src="FNA via SEINet (Bouteloua gracilis): culms 24-70 cm; blades 2-12(19) cm x 0.5-2.5 mm, blue-green; panicles 1-3(6) branches 13-50(75) mm, 40-130 spikelets a branch",
   photos="Bouteloua gracilis.jpg, kz01, kz02; Bouteloua gracilis (Poaceae) I, II; Butelua 2020-07-18 01/02, 2007-08-11 01",
   leaves=140, crown=0.06, leafL=(0.04, 0.14), leafW=0.0025, sheath=(0.01, 0.04), arch=(0.6, 2.2), culms=12, culmH=(0.24, 0.50), culmW=0.0018, culmArch=(0.1, 0.4),
   digits=(1, 3), digitL=(0.025, 0.05),
   green=[C(.36,.46,.32), C(.40,.48,.36)], greentip=[C(.44,.44,.34), C(.50,.42,.34)], cured=C(.64,.58,.44), curedtip=C(.70,.62,.48), dead=C(.48,.44,.36),
   culmcol=C(.60,.54,.40), headcol=C(.38,.26,.32), awncol=C(.70,.66,.50)),
 # --- the other 10 grasses of the Serengeti K=5 food set (research/tree_roster.md). Sizes: Kew GrassBase species pages (kew.org/data/grasses-db), read 2026-11-03.
 # Where the range is wide, the culm heights used are GAME CHOICE inside it; colours GAME CHOICE from the photos.
 "IocladosDropseed": dict(name="Sporobolus ioclados", head="panicle", mat=False,
   src="GrassBase imp09663: tufted, stolons absent or present; culm 15-80 cm; leaf 2-30 cm x 2-5 mm; panicle pyramidal, open or contracted, 3-20 cm; spikelets pale or grey",
   photos="Sporobolus ioclados kz01, kz02, kz03 (Commons)",
   leaves=110, crown=0.05, leafL=(0.05, 0.25), leafW=0.003, sheath=(0.01, 0.05), arch=(0.4, 1.6), culms=14, culmH=(0.25, 0.60), culmW=0.0016, culmArch=(0.1, 0.4),
   headW=0.12, headH=0.15, spread=1.0, awns=0, nheads=1,
   green=[C(.36,.46,.30), C(.40,.48,.34)], greentip=[C(.44,.46,.32), C(.48,.44,.34)], cured=C(.66,.60,.44), curedtip=C(.72,.64,.48), dead=C(.48,.44,.36),
   culmcol=C(.56,.52,.40), headcol=C(.64,.56,.60), awncol=C(.64,.56,.60)),
 "PitscentedGrass": dict(name="Bothriochloa insculpta", head="turkeyfoot", mat=False,
   src="GrassBase imp01372: tufted perennial, culms decumbent or rambling, 25-200 cm; leaf 4-30 cm x 2-8 mm; 3-20 racemes digitate, 2-8 cm; glumes shiny, callus pilose, rachis ciliate",
   photos="iNaturalist 412522274, 412441035, 412407261, 412401107 (B. insculpta); Commons Bothriochloa bladhii 1, flowerhead6 (same genus, no insculpta on Commons)",
   leaves=90, crown=0.07, leafL=(0.08, 0.30), leafW=0.005, sheath=(0.03, 0.10), arch=(0.3, 1.4), culms=14, culmH=(0.55, 1.10), culmW=0.0025, culmArch=(0.15, 0.5), culmLeaves=2,
   digits=(5, 9), digitL=(0.03, 0.07),
   green=[C(.32,.44,.20), C(.36,.42,.24)], greentip=[C(.42,.40,.24), C(.48,.34,.30)], cured=C(.62,.48,.32), curedtip=C(.68,.52,.36), dead=C(.44,.36,.28),
   culmcol=C(.52,.42,.34), headcol=C(.62,.52,.56), awncol=C(.62,.52,.56)),
 "TernateFinger": dict(name="Digitaria ternata", head="digit", mat=False,
   src="GrassBase imp03125: annual, tufted, culms geniculately ascending, 20-100 cm; leaf 5-25(40) cm x 3-8 mm; 2-11 racemes digitate, unilateral, 3-23 cm; fertile lemma dark brown or black",
   photos="Digitaria ternata.jpg; Digitaria ternata87 spikelet1, pedicel1, pedicel2 (Commons)",
   leaves=80, crown=0.05, leafL=(0.06, 0.22), leafW=0.005, sheath=(0.02, 0.08), arch=(0.5, 1.6), culms=11, culmH=(0.30, 0.75), culmW=0.0022, culmArch=(0.3, 0.8), culmLeaves=1,
   digits=(3, 4), digitL=(0.06, 0.13), digitUp=0.9,
   green=[C(.30,.44,.18), C(.34,.46,.20)], greentip=[C(.40,.44,.22), C(.46,.40,.24)], cured=C(.62,.54,.34), curedtip=C(.68,.58,.38), dead=C(.44,.38,.28),
   culmcol=C(.46,.48,.28), headcol=C(.22,.22,.14), awncol=C(.22,.22,.14)),
 "Harpachne": dict(name="Harpachne schimperi", head="spike", mat=False,
   src="GrassBase imp05206: perennial, tufted; culm 13-52 cm; leaf 5-19 cm x 2-5 mm; one raceme, single, oblong, 2.5-10 cm",
   photos="Harpachne schimperi - Botanischer Garten Dresden (Commons)",
   leaves=90, crown=0.04, leafL=(0.05, 0.18), leafW=0.0035, sheath=(0.01, 0.04), arch=(0.5, 1.8), culms=14, culmH=(0.18, 0.45), culmW=0.0015, culmArch=(0.05, 0.3),
   digits=(1, 1), digitL=(0.03, 0.08), digitW=0.012,
   green=[C(.38,.48,.30), C(.42,.50,.34)], greentip=[C(.46,.46,.32), C(.52,.44,.34)], cured=C(.68,.62,.46), curedtip=C(.74,.66,.50), dead=C(.50,.46,.38),
   culmcol=C(.58,.54,.42), headcol=C(.72,.60,.62), awncol=C(.72,.60,.62)),
 "GreenwayBluestem": dict(name="Andropogon greenwayi", head="turkeyfoot", mat=True,
   src="GrassBase imp00476: perennial, mat-forming, rhizomes absent or short; culm 15-60 cm; leaf flat, 3-10 cm x 1-4 mm; racemes usually 2 (to 5), paired, 3-7 cm; lemma awn geniculate 14-20 mm",
   photos="NO PHOTO FOUND (Commons and iNaturalist research-grade: none, 2026-11-03); form from the GrassBase text and the genus (paired racemes as big bluestem) - GAME CHOICE",
   leaves=150, crown=0.18, leafL=(0.03, 0.10), leafW=0.0025, sheath=(0.005, 0.02), arch=(0.9, 1.9), culms=12, culmH=(0.18, 0.45), culmW=0.0016, culmArch=(0.05, 0.3),
   digits=(2, 3), digitL=(0.03, 0.07),
   green=[C(.32,.44,.22), C(.36,.46,.26)], greentip=[C(.40,.44,.26), C(.46,.38,.30)], cured=C(.62,.48,.32), curedtip=C(.68,.52,.36), dead=C(.44,.38,.30),
   culmcol=C(.50,.40,.34), headcol=C(.46,.30,.30), awncol=C(.40,.28,.20)),
 "HaplocladaBarnyard": dict(name="Echinochloa haploclada", head="racemeaxis", mat=False,
   src="GrassBase imp03288: perennial, rhizomes elongated; culm 30-300 cm; leaf 5-30 cm x 3-10(20) mm; racemes unilateral, simple, 1-5 cm, on a central axis 7-25 cm; glumes purple",
   photos="iNaturalist 184494541, 154055965, 153908194 (E. haploclada; no Commons photo)",
   leaves=110, crown=0.10, leafL=(0.10, 0.30), leafW=0.009, sheath=(0.04, 0.12), arch=(0.4, 1.3), culms=12, culmH=(0.70, 1.40), culmW=0.0035, culmArch=(0.1, 0.4), culmLeaves=3,
   headW=0.10, headH=0.18, nheads=1,
   green=[C(.28,.44,.16), C(.32,.46,.20)], greentip=[C(.34,.46,.20), C(.40,.42,.22)], cured=C(.60,.52,.32), curedtip=C(.66,.56,.36), dead=C(.44,.38,.28),
   culmcol=C(.42,.46,.24), headcol=C(.40,.20,.30), awncol=C(.40,.20,.30)),
 "YellowThatching": dict(name="Hyperthelia dissoluta", head="spathe", mat=False,
   src="GrassBase imp05529: perennial, tufted, culm erect 100-300 cm; leaf 15-30 cm x 3-6 mm; compound inflorescence of paired racemes, spatheole 5-7 cm; racemes 2-3 cm; "
       "lower glume yellow; callus hairs white; awn geniculate 50-100 mm, twisted column",
   photos="Hyperthelia dissoluta, deel van bloeiwyse; bloeiwyses; vars blompakkies, Roodeplaat (Commons)",
   leaves=100, crown=0.08, leafL=(0.18, 0.32), leafW=0.0045, sheath=(0.05, 0.15), arch=(0.3, 1.2), culms=12, culmH=(1.40, 2.30), culmW=0.0045, culmArch=(0.05, 0.25), culmLeaves=3,
   headW=0.30, headH=0.24, nheads=(4, 6), headSpan=0.40,
   green=[C(.34,.44,.18), C(.40,.44,.22)], greentip=[C(.48,.44,.24), C(.56,.44,.26)], cured=C(.70,.58,.34), curedtip=C(.76,.62,.38), dead=C(.48,.40,.28),
   culmcol=C(.66,.56,.34), headcol=C(.80,.66,.30), awncol=C(.40,.26,.14)),
 "ThreadyThatching": dict(name="Hyparrhenia filipendula", head="spathe", mat=False,
   src="GrassBase imp05493: perennial, tufted; culm erect 60-200 cm; leaf 15-30 cm x 2-4 mm; inflorescence 30-80 cm of paired racemes 1-1.2 cm, spatheole 4.5-5.5 cm; "
       "rachis hairs white; awn geniculate 30-55 mm",
   photos="Hyparrhenia filipendula habit; spikelet8; Turners Flat flowerhead (Commons)",
   leaves=100, crown=0.06, leafL=(0.18, 0.32), leafW=0.003, sheath=(0.05, 0.12), arch=(0.3, 1.3), culms=12, culmH=(0.80, 1.60), culmW=0.0030, culmArch=(0.1, 0.4), culmLeaves=2,
   headW=0.20, headH=0.17, nheads=(5, 8), headSpan=0.50,
   green=[C(.34,.44,.18), C(.38,.44,.22)], greentip=[C(.46,.42,.24), C(.54,.40,.26)], cured=C(.68,.56,.34), curedtip=C(.74,.60,.38), dead=C(.46,.40,.28),
   culmcol=C(.62,.52,.34), headcol=C(.64,.48,.30), awncol=C(.36,.24,.14)),
 "GuineaGrass": dict(name="Panicum maximum (Megathyrsus maximus)", head="panicle", mat=False,
   src="GrassBase imp07113: perennial, tufted, short rhizomes; culm 75-200 (25-450) cm; leaf 12-40 cm x 12-35 mm; panicle open, oblong or pyramidal, 12-45 (60) cm; fertile lemma pallid",
   photos="Megathyrsus maximus plant11, whole1; Starr 110209-0957 habit (Commons)",
   leaves=80, crown=0.10, leafL=(0.25, 0.55), leafW=0.016, sheath=(0.06, 0.18), arch=(0.5, 1.5), culms=10, culmH=(1.00, 1.90), culmW=0.0045, culmArch=(0.1, 0.35), culmLeaves=3,
   headW=0.26, headH=0.34, spread=1.0, awns=0, nheads=1,
   green=[C(.28,.44,.16), C(.32,.46,.20)], greentip=[C(.34,.46,.20), C(.40,.44,.22)], cured=C(.62,.54,.32), curedtip=C(.68,.58,.36), dead=C(.44,.38,.28),
   culmcol=C(.44,.48,.26), headcol=C(.66,.62,.46), awncol=C(.66,.62,.46)),
 "ThreeAwn": dict(name="Aristida adscensionis (the web's Aristida spp.: GAME CHOICE species, widespread in East Africa)", head="panicle", mat=False,
   src="GrassBase imp00616: annual or perennial; culm 10-100 cm; leaf 5-20 cm x 1-3 mm; panicle elliptic, open or contracted, 10-30 cm; awns three, principal 7-25 mm, laterals 5-25 mm",
   photos="Aristida adscensionis kz01, kz02; Flickr aspidoscelis (Commons)",
   leaves=90, crown=0.04, leafL=(0.05, 0.18), leafW=0.002, sheath=(0.01, 0.05), arch=(0.3, 1.4), culms=16, culmH=(0.20, 0.60), culmW=0.0014, culmArch=(0.1, 0.5),
   headW=0.06, headH=0.16, spread=0.35, awns=3, nheads=1,
   green=[C(.40,.46,.28), C(.44,.48,.32)], greentip=[C(.50,.46,.32), C(.56,.44,.34)], cured=C(.70,.64,.48), curedtip=C(.76,.68,.52), dead=C(.52,.48,.40),
   culmcol=C(.62,.56,.42), headcol=C(.66,.54,.56), awncol=C(.76,.70,.60)),
 # --- boreal ground plants (v0.44.0 boreal set): food plants of the boreal K=5 set (research/tree_roster.md: grass, horsetail, cotton-grass)
 "Bluejoint": dict(name="bluejoint, Calamagrostis canadensis", head="panicle", mat=False,
   src="Kew GrassBase imp01775: perennial, rhizomes elongated; culms 40-180 cm, unbranched; blades 3-8 mm wide, flat or involute; panicle open, 15-25 cm. "
       "Culm height 0.6-1.3 m: GAME CHOICE inside the range",
   photos="Commons: Calamagrostis canadensis (searched 2026-11-03; the GrassBase text sets the form)",
   leaves=90, crown=0.08, leafL=(0.15, 0.40), leafW=0.006, sheath=(0.03, 0.10), arch=(0.4, 1.4), culms=12, culmH=(0.6, 1.3), culmW=0.0025, culmArch=(0.1, 0.4), culmLeaves=2,
   headW=0.10, headH=0.20, spread=0.55, awns=0, nheads=1,
   green=[C(.30,.44,.20), C(.34,.46,.24)], greentip=[C(.38,.44,.24), C(.44,.40,.28)], cured=C(.64,.56,.38), curedtip=C(.70,.60,.42), dead=C(.46,.40,.30),
   culmcol=C(.46,.46,.30), headcol=C(.50,.38,.44), awncol=C(.50,.38,.44)),
 "CottonGrass": dict(name="tussock cotton-grass, Eriophorum vaginatum", head="cotton", mat=False,
   src="Go Botany (Eriophorum vaginatum): 10-60 cm; leaves all at or near the base, narrow; one spike at the stem tip; bristles white, 8 or more, longer than the achene "
       "(the white 'cotton' head ~2-3 cm: GAME CHOICE from photos); tussock form (Toolik tundra/boreal bogs)",
   photos="Commons: Eriophorum vaginatum (tussocks with white heads)",
   leaves=170, crown=0.10, leafL=(0.10, 0.35), leafW=0.0018, sheath=(0.01, 0.04), arch=(0.6, 2.0), culms=10, culmH=(0.25, 0.50), culmW=0.0015, culmArch=(0.05, 0.25),
   headW=0.05, headH=0.06,
   green=[C(.30,.42,.22), C(.34,.44,.26)], greentip=[C(.42,.40,.26), C(.52,.40,.28)], cured=C(.60,.52,.36), curedtip=C(.66,.56,.40), dead=C(.44,.38,.30),
   culmcol=C(.40,.44,.28), headcol=C(.30,.26,.22), awncol=C(.30,.26,.22)),
 "Horsetail": dict(name="field horsetail, Equisetum arvense", head="whorls", mat=False,
   src="Flora Finder (Equisetum arvense): sterile stems 15-60 cm, 3-5 mm thick, green, usually heavily branched in upward whorls, branches thin; tiny dark "
       "toothed sheaths at the nodes. Node gap ~3 cm, 10-14 branches a whorl, branches to 12 cm: GAME CHOICE from photos",
   photos="Commons: Equisetum arvense sterile shoots",
   leaves=0, crown=0.06, leafL=(0.1, 0.2), leafW=0.002, sheath=(0.0, 0.0), arch=(0.0, 0.1), culms=9, culmH=(0.18, 0.50), culmW=0.004, culmArch=(0.0, 0.15),
   nodeGap=0.03, perWhorl=(10, 14), branchL=0.12,
   green=[C(.30,.46,.22), C(.34,.48,.26)], greentip=[C(.34,.48,.26), C(.38,.50,.28)], cured=C(.54,.52,.34), curedtip=C(.58,.54,.36), dead=C(.42,.40,.30),
   culmcol=C(.34,.50,.26), headcol=C(.34,.50,.26), awncol=C(.34,.50,.26)),
 "PennSedge": dict(name="Pennsylvania sedge, Carex pensylvanica", head="spike", mat=True,
   src="Wikipedia (Carex pensylvanica): leaves to 0.6 m long, 1-3 mm wide, arching at maturity; culms 10-45 cm; one slender male spike 10-25 mm above "
       "1-3 shorter female spikes",
   photos="Commons: Carex pensylvanica (fine bright-green arching tufts, forest floor carpets)",
   leaves=150, crown=0.05, leafL=(0.10, 0.35), leafW=0.002, sheath=(0.005, 0.02), arch=(0.8, 2.2), culms=6, culmH=(0.10, 0.30), culmW=0.0012, culmArch=(0.05, 0.3),
   digits=(1, 1), digitL=(0.01, 0.025), digitW=0.004,
   green=[C(.34,.50,.20), C(.38,.52,.24)], greentip=[C(.40,.50,.24), C(.46,.48,.26)], cured=C(.62,.56,.38), curedtip=C(.68,.60,.42), dead=C(.46,.40,.30),
   culmcol=C(.44,.48,.28), headcol=C(.36,.28,.20), awncol=C(.36,.28,.20)),
 "VirginiaWildrye": dict(name="Virginia wildrye, Elymus virginicus", head="spike", mat=False,
   src="Wikipedia (Elymus virginicus): cool-season perennial bunch grass, 2-4 ft (0.6-1.2 m); dense, awned, wheat-like head 2-6 in (5-15 cm), straight at maturity; "
       "green to blue-green. Culm 0.6-1.1 m: GAME CHOICE inside the range",
   photos="(from the text and USDA description: bunch grass, erect wheat-like awned heads)",
   leaves=60, crown=0.07, leafL=(0.12, 0.30), leafW=0.009, sheath=(0.03, 0.10), arch=(0.4, 1.2), culms=9, culmH=(0.6, 1.1), culmW=0.0025, culmArch=(0.02, 0.15), culmLeaves=2,
   digits=(1, 1), digitL=(0.05, 0.15), digitW=0.016,
   green=[C(.30,.44,.26), C(.34,.48,.30)], greentip=[C(.40,.46,.30), C(.46,.44,.32)], cured=C(.66,.58,.40), curedtip=C(.72,.62,.44), dead=C(.48,.42,.32),
   culmcol=C(.44,.48,.30), headcol=C(.52,.54,.34), awncol=C(.56,.56,.36)),
 "Woodrush": dict(name="small-flowered woodrush, Luzula parviflora", head="panicle", mat=False,
   src="USDA PLANTS / Flora of North America (Luzula parviflora): culms 20-100 cm; leaves flat, 5-15 mm wide, sparsely hairy at the sheath; "
       "an open drooping panicle of small brown flowers. WA DNR PISI/OXOR constancy 88 %. Culm 0.25-0.6 m: GAME CHOICE inside the range",
   photos="Commons: Luzula parviflora (loose tufts of broad flat leaves, nodding panicles of brown flowers)",
   leaves=26, crown=0.05, leafL=(0.10, 0.25), leafW=0.009, sheath=(0.02, 0.05), arch=(0.5, 1.4), culms=5, culmH=(0.25, 0.6), culmW=0.0018, culmArch=(0.1, 0.4), culmLeaves=2,
   headW=0.08, headH=0.10, spread=1.0, awns=0, nheads=1,
   green=[C(.28,.44,.18), C(.32,.48,.20)], greentip=[C(.36,.46,.22), C(.40,.46,.24)], cured=C(.60,.54,.38), curedtip=C(.66,.58,.40), dead=C(.46,.40,.30),
   culmcol=C(.40,.44,.24), headcol=C(.40,.30,.20), awncol=C(.40,.30,.20)),
 # --- chaparral openings (v0.48.0): the annual grasses of the SAMO chaparral plots (Bromus all ~0.43 mean cover, Avena 0.13, Melica 0.32)
 "WildOat": dict(name="slender wild oat, Avena barbata (also stands in for A. fatua)", head="droop", mat=False,
   src="Jepson eFlora (Avena barbata): annual, culm 30-100 cm; panicle open, spikelets pendulous, awns 2.5-4 cm, bent. SAMO constancy 3-5 % (Avena spp. 11 %). "
       "Culm 0.4-0.9 m: GAME CHOICE inside the range",
   photos="Commons: Avena barbata (loose nodding panicles of hanging spikelets, long bent awns; straw-gold when dry)",
   leaves=40, crown=0.04, leafL=(0.10, 0.25), leafW=0.006, sheath=(0.03, 0.08), arch=(0.4, 1.4), culms=8, culmH=(0.4, 0.9), culmW=0.002, culmArch=(0.1, 0.4),
   green=[C(.40,.48,.24), C(.46,.50,.28)], greentip=[C(.56,.54,.30), C(.62,.56,.34)], cured=C(.76,.66,.42), curedtip=C(.82,.72,.48), dead=C(.56,.48,.34),
   culmcol=C(.74,.64,.40), headcol=C(.80,.72,.48), awncol=C(.60,.48,.30)),
 "RipgutBrome": dict(name="ripgut brome, Bromus diandrus (also stands in for red brome and soft chess)", head="droop", mat=False,
   src="Jepson eFlora (Bromus diandrus): annual, culm 30-90 cm; panicle open, drooping, spikelets 25-40 mm, awns 3.5-6.5 cm. SAMO Bromus spp. mean cover 0.43, "
       "constancy 10-14 % each. Culm 0.3-0.7 m: GAME CHOICE",
   photos="Commons: Bromus diandrus (nodding panicles of long-awned spikelets, purplish then straw)",
   leaves=36, crown=0.04, leafL=(0.08, 0.20), leafW=0.005, sheath=(0.03, 0.07), arch=(0.4, 1.4), culms=7, culmH=(0.3, 0.7), culmW=0.0018, culmArch=(0.15, 0.5),
   green=[C(.38,.46,.24), C(.44,.48,.28)], greentip=[C(.54,.44,.36), C(.60,.48,.38)], cured=C(.74,.64,.44), curedtip=C(.80,.70,.50), dead=C(.54,.46,.34),
   culmcol=C(.66,.56,.40), headcol=C(.66,.54,.46), awncol=C(.56,.44,.34)),
 "Melic": dict(name="coast range melic, Melica imperfecta", head="panicle", mat=False,
   src="Wikipedia (Melica imperfecta): perennial bunchgrass to 1.2 m. SAMO mean cover 0.30, constancy 9 % in chaparral. Culm 0.3-0.8 m: GAME CHOICE",
   photos="Commons: Melica imperfecta (slender tufts, narrow panicles of small pale spikelets)",
   leaves=60, crown=0.05, leafL=(0.08, 0.25), leafW=0.003, sheath=(0.02, 0.06), arch=(0.4, 1.6), culms=10, culmH=(0.3, 0.8), culmW=0.0015, culmArch=(0.1, 0.4), culmLeaves=1,
   headW=0.05, headH=0.12, spread=0.6, awns=0, nheads=1,
   green=[C(.34,.46,.24), C(.38,.48,.28)], greentip=[C(.44,.46,.28), C(.48,.46,.30)], cured=C(.70,.62,.42), curedtip=C(.74,.66,.46), dead=C(.52,.46,.34),
   culmcol=C(.56,.54,.36), headcol=C(.70,.66,.54), awncol=C(.70,.66,.54)),
 # --- hot desert (v0.49.0): JOTR plot cover: big galleta 0.43, red brome 0.40, desert needlegrass 0.10, Schismus 0.06
 "BigGalleta": dict(name="big galleta, Pleuraphis (Hilaria) rigida", head="spike", mat=False,
   src="Wikipedia (Pleuraphis rigida): long-lived, shrubby, clumping perennial grass, coarse erect stems to 1 m. JOTR mean cover 0.43, constancy 28 %. "
       "Culm 0.4-0.8 m: GAME CHOICE",
   photos="(from the text: a stiff woody-based clump of grey-green stems, pale spikes)",
   leaves=40, crown=0.10, leafL=(0.05, 0.15), leafW=0.004, sheath=(0.02, 0.05), arch=(0.2, 0.8), culms=26, culmH=(0.4, 0.8), culmW=0.0025, culmArch=(0.02, 0.15), culmLeaves=3,
   digits=(1, 1), digitL=(0.05, 0.09), digitW=0.012,
   green=[C(.48,.52,.40), C(.52,.54,.42)], greentip=[C(.62,.58,.44), C(.66,.60,.46)], cured=C(.74,.68,.52), curedtip=C(.80,.74,.58), dead=C(.56,.52,.42),
   culmcol=C(.66,.62,.48), headcol=C(.76,.70,.56), awncol=C(.76,.70,.56)),
 "RedBrome": dict(name="red brome, Bromus rubens (B. madritensis ssp. rubens)", head="spike", mat=False,
   src="Wikipedia (Bromus madritensis): winter annual, culms 20-70 cm; dense red-purple brush-like panicles. JOTR mean cover 0.40, constancy 17 % "
       "(introduced; it carries the desert's fires). Culm 0.15-0.35 m: GAME CHOICE (desert plants are short)",
   photos="(from the text: short tufts with dense reddish brush heads, straw-red when dry)",
   leaves=24, crown=0.03, leafL=(0.04, 0.10), leafW=0.003, sheath=(0.02, 0.05), arch=(0.4, 1.4), culms=10, culmH=(0.15, 0.35), culmW=0.0012, culmArch=(0.1, 0.4),
   digits=(1, 1), digitL=(0.03, 0.06), digitW=0.014,
   green=[C(.44,.48,.28), C(.48,.50,.30)], greentip=[C(.62,.44,.36), C(.66,.46,.38)], cured=C(.72,.56,.44), curedtip=C(.78,.60,.48), dead=C(.56,.48,.38),
   culmcol=C(.64,.50,.40), headcol=C(.64,.36,.30), awncol=C(.60,.34,.30)),
 # v0.50.0 grassland (northern mixed-grass prairie, measured: NPS WICA VMI plots, IRMA 2314702; mean cover and constancy in src)
 "LittleBluestem": dict(name="little bluestem, Schizachyrium scoparium", head="panicle", mat=False,
   src="Wikipedia (Schizachyrium scoparium): perennial bunchgrass, flowering stalks to 4-5 ft in July. WICA upland mean cover 11.6, constancy 65 % "
       "(H stratum <0.5 m in 19 of 20 plots). Culm 0.4-0.9 m: GAME CHOICE (grazed northern plains)",
   photos="Commons: Schizachyrium scoparium (blue-green tufts, red-purple stems, white fluffy seed tufts; copper-orange when cured)",
   leaves=160, crown=0.08, leafL=(0.15, 0.35), leafW=0.003, sheath=(0.03, 0.08), arch=(0.5, 1.5), culms=16, culmH=(0.4, 0.9), culmW=0.0018, culmArch=(0.05, 0.3),
   headW=0.03, headH=0.10, spread=0.25, awns=1, nheads=1,
   green=[C(.36,.46,.40), C(.40,.48,.42)], greentip=[C(.46,.40,.38), C(.52,.38,.36)], cured=C(.66,.38,.22), curedtip=C(.74,.46,.28), dead=C(.52,.36,.26),
   culmcol=C(.50,.30,.32), headcol=C(.88,.86,.82), awncol=C(.86,.84,.80)),
 "ThreadleafSedge": dict(name="threadleaf sedge, Carex filifolia", head="spike", mat=False,
   src="Wikipedia (Carex filifolia): clumps of wiry stems to ~35 cm, leaves narrow and tightly rolled (quill-like), spike to 3 cm with reddish scales; "
       "forms sod. WICA upland mean cover 5.75, constancy 80 %",
   photos="Commons: Carex filifolia (dense low tuft of hair-fine curling leaves, orange-brown when dry)",
   leaves=180, crown=0.04, leafL=(0.06, 0.22), leafW=0.0008, sheath=(0.005, 0.015), arch=(0.9, 2.4), culms=8, culmH=(0.08, 0.28), culmW=0.0008, culmArch=(0.1, 0.5),
   digits=(1, 1), digitL=(0.010, 0.02), digitW=0.003,
   green=[C(.40,.46,.30), C(.44,.48,.32)], greentip=[C(.56,.48,.32), C(.62,.50,.32)], cured=C(.66,.48,.28), curedtip=C(.72,.54,.32), dead=C(.50,.40,.28),
   culmcol=C(.56,.48,.34), headcol=C(.48,.36,.28), awncol=C(.48,.36,.28)),
 "NeedleAndThread": dict(name="needle-and-thread, Hesperostipa comata", head="panicle", mat=False,
   src="Wikipedia (Hesperostipa comata): perennial bunchgrass, erect stems to ~1 m, panicle to 28 cm, spiralling hairy awn to 19 cm. WICA upland mean "
       "cover 4.0, constancy 60 %. Culm 0.3-0.7 m: GAME CHOICE",
   photos="Commons: Hesperostipa comata (fine-leaved bunches, long twisted golden awns streaming sideways)",
   leaves=90, crown=0.05, leafL=(0.10, 0.28), leafW=0.0018, sheath=(0.03, 0.07), arch=(0.3, 1.2), culms=12, culmH=(0.3, 0.7), culmW=0.0014, culmArch=(0.05, 0.3),
   headW=0.03, headH=0.18, spread=0.3, awns=3, nheads=1,
   green=[C(.44,.50,.34), C(.48,.52,.36)], greentip=[C(.60,.58,.42), C(.64,.60,.44)], cured=C(.76,.70,.52), curedtip=C(.82,.76,.58), dead=C(.58,.52,.40),
   culmcol=C(.66,.62,.46), headcol=C(.72,.66,.46), awncol=C(.84,.76,.52)),
 "SideoatsGrama": dict(name="sideoats grama, Bouteloua curtipendula", head="racemeaxis", mat=False,
   src="Wikipedia (Bouteloua curtipendula): culms 30-100 cm, leaves light to blue-green to 6 mm wide, mostly basal; 10-50 short spikes hang to one "
       "side along the top 15-25 cm. WICA upland mean cover 2.6, constancy 55 %. Culm 0.3-0.8 m: GAME CHOICE",
   photos="Commons: Bouteloua curtipendula (blue-green basal tuft, stalks with oat-like spikes hanging on one side)",
   leaves=70, crown=0.05, leafL=(0.08, 0.24), leafW=0.004, sheath=(0.02, 0.06), arch=(0.4, 1.4), culms=12, culmH=(0.3, 0.8), culmW=0.0016, culmArch=(0.05, 0.3),
   headW=0.03, headH=0.20, nheads=1,
   green=[C(.38,.48,.40), C(.42,.50,.42)], greentip=[C(.48,.50,.42), C(.52,.50,.44)], cured=C(.66,.58,.42), curedtip=C(.72,.64,.48), dead=C(.50,.44,.34),
   culmcol=C(.60,.56,.42), headcol=C(.62,.52,.48), awncol=C(.62,.52,.48)),
 "WesternWheatgrass": dict(name="western wheatgrass, Pascopyrum smithii", head="spike", mat=True,
   src="kswildflower.org (Pascopyrum smithii): 1-3 ft tall; leaves waxy, bluish-green; upright two-sided spikes 3-8 in. Rhizomatous sod. WICA swale "
       "mean cover 7.9, constancy 72 %",
   photos="Commons: Pascopyrum smithii (scattered stiff blue-green stems, slim wheat-like spikes)",
   leaves=60, crown=0.10, leafL=(0.08, 0.22), leafW=0.004, sheath=(0.03, 0.08), arch=(0.1, 0.6), culms=10, culmH=(0.3, 0.9), culmW=0.0018, culmArch=(0.02, 0.12), culmLeaves=3,
   digits=(1, 1), digitL=(0.08, 0.18), digitW=0.010,
   green=[C(.40,.52,.50), C(.44,.54,.52)], greentip=[C(.48,.54,.50), C(.52,.56,.52)], cured=C(.70,.64,.48), curedtip=C(.76,.70,.54), dead=C(.52,.48,.38),
   culmcol=C(.50,.56,.50), headcol=C(.56,.60,.52), awncol=C(.56,.60,.52)),
 "KentuckyBluegrass": dict(name="Kentucky bluegrass, Poa pratensis", head="panicle", mat=True,
   src="Wikipedia (Poa pratensis): perennial 30-70 cm, boat-shaped leaf tips; open panicle; introduced, now common in northern plains prairie. WICA "
       "swale mean cover 9.6, constancy 83 %",
   photos="Commons: Poa pratensis (soft fine green sod, open pyramid panicles)",
   leaves=160, crown=0.10, leafL=(0.06, 0.20), leafW=0.003, sheath=(0.02, 0.05), arch=(0.5, 1.6), culms=10, culmH=(0.3, 0.7), culmW=0.0012, culmArch=(0.05, 0.3),
   headW=0.06, headH=0.10, spread=0.8, awns=0, nheads=1,
   green=[C(.28,.44,.22), C(.32,.46,.24)], greentip=[C(.34,.46,.26), C(.38,.48,.28)], cured=C(.68,.62,.44), curedtip=C(.74,.68,.50), dead=C(.50,.46,.34),
   culmcol=C(.50,.50,.38), headcol=C(.50,.46,.50), awncol=C(.50,.46,.50)),
 "GreenNeedlegrass": dict(name="green needlegrass, Nassella viridula", head="panicle", mat=False,
   src="Wikipedia (Nassella viridula): tufts of stems to ~1.2 m, leaves mostly basal, awns to ~4 cm bent twice. WICA swale mean cover 5.5, constancy "
       "39 %. Culm 0.5-1.0 m: GAME CHOICE",
   photos="Commons: Nassella viridula (upright green bunch, narrow pale panicles with short bent awns)",
   leaves=90, crown=0.06, leafL=(0.12, 0.32), leafW=0.003, sheath=(0.03, 0.08), arch=(0.3, 1.1), culms=12, culmH=(0.5, 1.0), culmW=0.0016, culmArch=(0.03, 0.2),
   headW=0.03, headH=0.15, spread=0.3, awns=1, nheads=1,
   green=[C(.34,.48,.28), C(.38,.50,.30)], greentip=[C(.44,.50,.32), C(.48,.52,.34)], cured=C(.72,.66,.48), curedtip=C(.78,.72,.54), dead=C(.54,.50,.38),
   culmcol=C(.56,.58,.42), headcol=C(.70,.70,.56), awncol=C(.76,.74,.58)),
 # v0.51.0 cold desert grasses (NPS DINO VMI plots, IRMA 2314526; class-midpoint mean cover)
 "Cheatgrass": dict(name="cheatgrass (downy brome), Bromus tectorum", head="panicle", mat=False,
   src="Wikipedia (Bromus tectorum): winter annual 40-90 cm (seeds from 2.5 cm); drooping one-sided panicle, purple-tinged, straw-red when cured; "
       "introduced, it carries the sagebrush fires. DINO mean cover 3.5 (sage, constancy 50 %) / 9.6 (salt desert, 69 %). Culm 0.15-0.45 m: GAME CHOICE",
   photos="Commons: Bromus tectorum (soft tufts, nodding one-sided panicles of awned spikelets, purple then straw)",
   leaves=30, crown=0.04, leafL=(0.04, 0.12), leafW=0.003, sheath=(0.02, 0.05), arch=(0.4, 1.4), culms=10, culmH=(0.15, 0.45), culmW=0.0012, culmArch=(0.2, 0.7),
   headW=0.05, headH=0.10, spread=0.6, awns=2, nheads=1,
   green=[C(.44,.50,.30), C(.48,.52,.32)], greentip=[C(.54,.44,.42), C(.58,.46,.44)], cured=C(.74,.62,.48), curedtip=C(.80,.66,.52), dead=C(.58,.50,.40),
   culmcol=C(.62,.52,.44), headcol=C(.62,.46,.48), awncol=C(.72,.60,.52)),
 "BluebunchWheatgrass": dict(name="bluebunch wheatgrass, Pseudoroegneria spicata", head="spike", mat=False,
   src="Wikipedia (Pseudoroegneria spicata): bunchgrass to 0.9 m, the dominant grass of western mountains and steppe at 250-500 mm rain. DINO mean cover "
       "1.6, constancy 38 %. Culm 0.4-0.8 m: GAME CHOICE",
   photos="Commons: Pseudoroegneria spicata (dense blue-green bunch, slender spikes of spaced spikelets with spreading awns)",
   leaves=90, crown=0.06, leafL=(0.10, 0.28), leafW=0.0025, sheath=(0.03, 0.08), arch=(0.3, 1.2), culms=12, culmH=(0.4, 0.8), culmW=0.0015, culmArch=(0.05, 0.25),
   digits=(1, 1), digitL=(0.06, 0.12), digitW=0.008,
   green=[C(.40,.50,.44), C(.44,.52,.46)], greentip=[C(.52,.52,.44), C(.56,.54,.46)], cured=C(.72,.66,.50), curedtip=C(.78,.72,.56), dead=C(.54,.50,.40),
   culmcol=C(.60,.60,.48), headcol=C(.58,.60,.50), awncol=C(.58,.60,.50)),
 "SandbergBluegrass": dict(name="Sandberg bluegrass, Poa secunda (also stands in for muttongrass, P. fendleriana)", head="panicle", mat=False,
   src="Wikipedia (Poa secunda): perennial 3-12 dm; leaf blades under 1.5 mm, folded, often bluish-grey. DINO mean cover 1.2 + muttongrass 3.0, "
       "constancy 43 / 57 %. Culm 0.15-0.45 m: GAME CHOICE (dry steppe)",
   photos="Commons: Poa secunda (small dense grey-green tufts, narrow upright panicles, early curing)",
   leaves=80, crown=0.04, leafL=(0.05, 0.14), leafW=0.0012, sheath=(0.01, 0.03), arch=(0.5, 1.6), culms=10, culmH=(0.15, 0.45), culmW=0.001, culmArch=(0.03, 0.2),
   headW=0.02, headH=0.06, spread=0.25, awns=0, nheads=1,
   green=[C(.40,.48,.40), C(.44,.50,.42)], greentip=[C(.52,.52,.42), C(.56,.54,.44)], cured=C(.74,.68,.52), curedtip=C(.80,.74,.58), dead=C(.56,.52,.42),
   culmcol=C(.62,.60,.48), headcol=C(.56,.52,.50), awncol=C(.56,.52,.50)),
 "IndianRicegrass": dict(name="Indian ricegrass, Achnatherum (Eriocoma) hymenoides", head="panicle", mat=False,
   src="Wikipedia (Eriocoma hymenoides): 10-61 cm tall, 20-30 cm wide; very open panicle on wavy branches, plump hairy seeds. DINO mean cover 0.4-0.9, "
       "constancy 39-44 % (a seed food of desert rodents and birds)",
   photos="Commons: Achnatherum hymenoides (dense fine tuft under a cloud of zigzag panicle branches with small white seed tufts)",
   leaves=70, crown=0.04, leafL=(0.08, 0.22), leafW=0.0012, sheath=(0.02, 0.05), arch=(0.3, 1.2), culms=12, culmH=(0.25, 0.55), culmW=0.0010, culmArch=(0.05, 0.3),
   headW=0.10, headH=0.14, spread=1.2, awns=0, nheads=1,
   green=[C(.44,.50,.36), C(.48,.52,.38)], greentip=[C(.58,.56,.42), C(.62,.58,.44)], cured=C(.76,.70,.52), curedtip=C(.82,.76,.58), dead=C(.58,.52,.42),
   culmcol=C(.66,.62,.48), headcol=C(.90,.88,.82), awncol=C(.90,.88,.82)),
 "BigelowSedge": dict(name="Bigelow's sedge, Carex bigelowii", head="spike", mat=True,
   src="Wikipedia (Carex bigelowii): 3-angled stems up to 50 cm in a tuft or singly, turf-forming. ARCN shrub tundra mean cover 2.2, constancy 40 %. "
       "Culm 0.12-0.35 m: GAME CHOICE",
   photos="Commons: Carex bigelowii (stiff grey-green leaves, upright stems with a dark purple-black spike above short female spikes)",
   leaves=90, crown=0.06, leafL=(0.06, 0.20), leafW=0.0025, sheath=(0.01, 0.03), arch=(0.3, 1.2), culms=8, culmH=(0.12, 0.35), culmW=0.0012, culmArch=(0.02, 0.2),
   digits=(1, 1), digitL=(0.012, 0.025), digitW=0.004,
   green=[C(.34,.44,.30), C(.38,.46,.32)], greentip=[C(.48,.44,.32), C(.54,.44,.32)], cured=C(.64,.52,.36), curedtip=C(.70,.56,.40), dead=C(.48,.40,.30),
   culmcol=C(.44,.46,.34), headcol=C(.24,.18,.20), awncol=C(.24,.18,.20)),
 "DesertNeedlegrass": dict(name="desert needlegrass, Achnatherum speciosum", head="panicle", mat=False,
   src="Wikipedia (Achnatherum speciosum): short perennial bunchgrass to 0.3-0.6 m; dense fluffy inflorescence to ~5 cm. JOTR mean cover 0.10, constancy 15 %",
   photos="(from the text: a dense tuft with feathery white plumes)",
   leaves=70, crown=0.05, leafL=(0.10, 0.28), leafW=0.002, sheath=(0.03, 0.08), arch=(0.2, 1.0), culms=12, culmH=(0.3, 0.6), culmW=0.0015, culmArch=(0.05, 0.3),
   headW=0.04, headH=0.06, spread=0.5, awns=0, nheads=1,
   green=[C(.46,.52,.36), C(.50,.54,.38)], greentip=[C(.58,.58,.44), C(.62,.60,.46)], cured=C(.76,.72,.58), curedtip=C(.82,.78,.64), dead=C(.58,.54,.44),
   culmcol=C(.66,.64,.52), headcol=C(.92,.90,.86), awncol=C(.92,.90,.86)),
}

def textures(sp):
    rng = np.random.default_rng(7); r = random.Random(3)
    col = np.zeros((TH, TW, 3), np.float32); al = np.zeros((TH, TW), np.float32); hh = np.zeros((TH, TW), np.float32)
    ys, xs = np.mgrid[0:TH, 0:CW].astype(np.float32); v = ys / (TH - 1); u = (xs + 0.5) / CW; d = np.abs(u - 0.5) * 2
    half = np.where(v < 0.06, (v / 0.06) ** 0.8, 1.0); a = np.clip((half - d) * 20, 0, 1)
    pairs = [(sp["green"][0], sp["greentip"][0]), (sp["green"][1], sp["greentip"][1]), (sp["cured"], sp["curedtip"]), (sp["dead"], sp["dead"] * 1.08)]
    for k, (b, t) in enumerate(pairs):
        tt = np.clip(((1 - v) - 0.6) / 0.4, 0, 1)[..., None]; c = b * (1 - tt) + t * tt
        c = c * (0.93 - 0.10 * np.exp(-(d / 0.15) ** 2))[..., None] * (0.92 + 0.12 * K._noise((TH, CW), 25, rng, 3))[..., None]
        c = c * (0.94 + 0.08 * (0.5 + 0.5 * np.cos(u * math.pi * 6)))[..., None]
        col[:, k * CW:(k + 1) * CW] = c; al[:, k * CW:(k + 1) * CW] = a; hh[:, k * CW:(k + 1) * CW] = (1 - d ** 2) * 0.4
    c4 = np.zeros((TH, CW, 3), np.float32); a4 = np.zeros((TH, CW), np.float32)
    hc = tuple(int(x * 255) for x in sp["headcol"]); ac = tuple(int(x * 255) for x in sp["awncol"]); W4, H4 = CW * 4, 512 * 4
    img = Image.new("RGBA", (W4, H4), (0, 0, 0, 0)); dr = ImageDraw.Draw(img)
    if sp["head"] == "droop":                                                  # loose clusters of rusty spikelets with bent dark awns (Themeda)
        for s in range(7):
            x0 = W4 * (0.5 + r.uniform(-0.12, 0.12)); y0 = H4 * (0.08 + 0.1 * s); sx = x0 + r.uniform(-0.18, 0.18) * W4; sy = y0 + H4 * r.uniform(0.10, 0.16)
            dr.line([(x0, y0), (sx, sy)], fill=hc + (255,), width=6); dr.ellipse([sx - 34, sy - 80, sx + 34, sy + 80], fill=tuple(int(c * r.uniform(0.9, 1.1)) for c in hc) + (255,))
            ax = sx + r.uniform(-1, 1) * W4 * 0.25; ay = sy + H4 * 0.18; dr.line([(sx, sy + 40), (ax, ay), (ax + r.uniform(-1, 1) * W4 * 0.15, ay + H4 * 0.12)], fill=ac + (255,), width=5)
        dr.line([(W4 * 0.5, 0), (W4 * 0.5, H4 * 0.75)], fill=hc + (255,), width=8)
    elif sp["head"] == "awnspike":                                             # one raceme of dark spikelets, long dark awns twisted together (Heteropogon)
        for s in range(12):
            y = H4 * (0.40 + 0.045 * s); dr.ellipse([W4 * 0.36, y, W4 * 0.64, y + H4 * 0.07], fill=hc + (255,))
            pts = [(W4 * 0.5, y + H4 * 0.03)]; x = W4 * 0.5; yy = y
            for q in range(6): x += r.uniform(-1, 1) * W4 * 0.12 + W4 * 0.02; yy -= H4 * 0.06; pts.append((x, max(0, yy)))
            dr.line(pts, fill=ac + (255,), width=18)                         # thick: a 1-2 px awn after the 4x downscale would vanish
    elif sp["head"] == "panicle":                                              # airy panicle: thin axis, whorls of ascending branches, few branchlets, small spikelets
        X = lambda f: W4 * f; Y = lambda f: H4 * f; sp_ = sp.get("spread", 1.0)
        def spk(px, py, ang):
            ca, sa = math.sin(ang), -math.cos(ang); L_ = 22
            dr.line([(px, py), (px + ca * L_ * 2, py + sa * L_ * 2)], fill=tuple(int(c * r.uniform(0.9, 1.15)) for c in hc) + (255,), width=12)
            for w_ in range(sp.get("awns", 0)):
                aa = ang + r.uniform(-0.5, 0.5); dr.line([(px + ca * L_ * 2, py + sa * L_ * 2), (px + ca * L_ * 2 + math.sin(aa) * X(0.14), py + sa * L_ * 2 - math.cos(aa) * Y(0.04))], fill=ac + (255,), width=4)
        dr.line([(X(0.5), Y(0.02)), (X(0.5), Y(0.99))], fill=hc + (255,), width=5)
        nw = 7
        for k in range(nw):
            y0 = Y(0.08 + 0.85 * k / (nw - 1)); Lb = (0.12 + 0.38 * k / (nw - 1)) * sp_     # lower whorls longer (pyramid)
            for side in (-1, 1):
                for q in range(r.randint(1, 2)):
                    a = side * r.uniform(0.5, 1.15); L = X(Lb) * 2 * r.uniform(0.6, 1.0)
                    ex, ey = X(0.5) + math.sin(a) * L, y0 - math.cos(a) * L * 0.35          # ascending-spreading
                    dr.line([(X(0.5), y0), (ex, ey)], fill=hc + (255,), width=3)
                    for t in (0.45, 0.75):
                        bx, by = X(0.5) + (ex - X(0.5)) * t, y0 + (ey - y0) * t; ba = a + side * r.uniform(-0.6, 0.3)
                        bex, bey = bx + math.sin(ba) * L * 0.25, by - math.cos(ba) * L * 0.12
                        dr.line([(bx, by), (bex, bey)], fill=hc + (255,), width=3); spk(bex, bey, ba)
                    spk(ex, ey, a)
    elif sp["head"] == "cotton":                                               # cotton-grass: one white tuft of long bristles on a short dark spike (Go Botany)
        X = lambda f: W4 * f; Y = lambda f: H4 * f
        for q in range(260):
            a = r.uniform(-math.pi, math.pi); L = r.uniform(0.25, 0.5); x0, y0 = X(0.5), Y(0.62)
            dr.line([(x0, y0), (x0 + math.sin(a) * X(L), y0 - math.cos(a) * Y(L * 0.42))], fill=(245, 245, 238, 255), width=7)
        dr.ellipse([X(0.44), Y(0.58), X(0.56), Y(0.70)], fill=hc + (255,)); dr.line([(X(0.5), Y(0.70)), (X(0.5), Y(1.0))], fill=hc + (255,), width=10)
    elif sp["head"] == "racemeaxis":                                           # short one-sided racemes alternating up a central axis (Echinochloa)
        X = lambda f: W4 * f; Y = lambda f: H4 * f
        dr.line([(X(0.5), 0), (X(0.5), Y(0.98))], fill=hc + (255,), width=12)
        for k in range(8):
            y0 = Y(0.08 + 0.11 * k); side = 1 if k % 2 else -1; ex = X(0.5) + side * X(0.40) * (1 - k * 0.05); ey = y0 - Y(0.06)
            for t in np.linspace(0.15, 1.0, 7):
                px, py = X(0.5) + (ex - X(0.5)) * t, y0 + (ey - y0) * t; dr.ellipse([px - 26, py - 30, px + 26, py + 30], fill=tuple(int(c * r.uniform(0.85, 1.15)) for c in hc) + (255,))
    elif sp["head"] == "spathe":                                               # spatheole + paired hairy racemes + long bent awns, 3 units a card (Hyparrhenia, Hyperthelia)
        X = lambda f: W4 * f; Y = lambda f: H4 * f
        for k in range(2):
            bx, by = X(0.5 + (k - 0.5) * 0.25), Y(0.55 + 0.40 * k); side = -1 if k % 2 else 1
            sx, sy = bx + side * X(0.08), by - Y(0.30)
            dr.polygon([(bx, by), (sx - X(0.05), sy + Y(0.05)), (sx, sy), (sx + X(0.03), sy + Y(0.08))], fill=tuple(int(c * 0.8) for c in hc) + (255,))   # spatheole
            for q in (-1, 1):                                                  # the raceme pair
                rx, ry = sx + q * X(0.07), sy - Y(0.04); dr.line([(sx, sy), (rx, ry)], fill=hc + (255,), width=6)
                dr.ellipse([rx - X(0.06), ry - Y(0.035), rx + X(0.06), ry + Y(0.035)], fill=(235, 230, 215, 255))
                dr.ellipse([rx - X(0.04), ry - Y(0.025), rx + X(0.04), ry + Y(0.025)], fill=hc + (255,))
                kx, ky = rx + q * X(0.15), ry - Y(0.08); dr.line([(rx, ry), (kx, ky), (kx + q * X(0.25), ky + Y(0.10))], fill=ac + (255,), width=10)   # geniculate awn
    img = img.resize((CW, 512), Image.LANCZOS); ar = np.asarray(img).astype(np.float32) / 255
    c4[:512] = ar[..., :3]; a4[:512] = (ar[..., 3] > 0.35).astype(np.float32)
    # spike strip (rows 512-1024): a narrow spike of spikelets (digitate racemes, turkey-foot branches) or a one-sided comb (grama eyelash)
    sv = v[512:1024]; su = u[512:1024]
    if sp["head"] == "eyelash":
        comb = (su > 0.45) & ((np.sin(sv * 900) > -0.2) | (su < 0.62))       # spikelets in a row on one side of the arched branch
        a4[512:1024] = (comb & (su < 0.95)).astype(np.float32); c4[512:1024] = sp["headcol"] * (0.85 + 0.3 * (su > 0.62))[..., None]
    else:
        a4[512:1024] = (np.abs(su - 0.5) * 2 < 0.75).astype(np.float32)
        c4[512:1024] = sp["headcol"] * (0.8 + 0.4 * (0.5 + 0.5 * np.sin(sv * 1200)))[..., None]   # spikelets along the spike
    cu = (np.abs(u[1024:] - 0.5) * 2 < 0.8).astype(np.float32)
    nodes = (np.abs(((ys[1024:] / (TH - 1024)) * 6) % 1 - 0.5) > 0.47).astype(np.float32)[..., None]
    c4[1024:] = sp["culmcol"] * (1 - 0.35 * nodes); a4[1024:] = cu
    col[:, 4 * CW:] = c4; al[:, 4 * CW:] = a4; hh[:, 4 * CW:] = a4 * 0.2
    gx = np.gradient(hh, axis=1) * 3; gy = np.gradient(hh, axis=0) * 3
    n = np.dstack([-gx, gy, np.ones_like(hh)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    cm = np.dstack([col, np.zeros_like(al)]); ng = np.dstack([n[..., 0] * 0.5 + 0.5, n[..., 1] * 0.5 + 0.5, n[..., 2] * 0.5 + 0.5, np.full_like(al, 0.25)])
    am = np.dstack([al, al, al, np.ones_like(al)]); return cm, ng, am, al

NB = 24; BAND_H = 0.05; STEP = 0.0015
BANDS = [(STEP * k, 1.1 if k else 0.0) for k in range(NB)]
def band_of(y): return max(0, min(NB - 1, int(y / BAND_H)))
LOD1 = os.environ.get("GRASS_LOD") == "1"   # LOD1: 40 % of the leaves at 1.5x width, 60 % of the culms, longer segments
MAXSEG = 0.20 if LOD1 else 0.09; OVER = 0.008
def rot(axis, ang, vec):
    axis = axis / np.linalg.norm(axis); c, s = math.cos(ang), math.sin(ang)
    return vec * c + np.cross(axis, vec) * s + axis * np.dot(axis, vec) * (1 - c)
def ribbon(m, base, L, w, lean_dir, arch, twist, face0, colm, UP, v_len, v_top=0.0, v_rows=(0, TH), start_dir=None):
    """Curved ribbon. colm: atlas column. v_rows: atlas rows this ribbon maps into (tip at v_rows[0])."""
    u0, u1 = colm * CW / TW, (colm + 1) * CW / TW; n_s = 48; ds = L / n_s
    d0 = UP if start_dir is None else start_dir
    bend_axis = np.cross(d0, lean_dir) if np.linalg.norm(np.cross(d0, lean_dir)) > 1e-6 else np.array([1.0, 0, 0])
    P = [base.copy()]; S = []; arc = [0.0]
    for k in range(n_s + 1):
        t = k / n_s; dd = rot(bend_axis, arch * t ** 1.6, d0)
        side = rot(dd, twist * t, face0 - dd * np.dot(face0, dd)); nn_ = np.linalg.norm(side); side = side / nn_ if nn_ > 1e-9 else np.array([1.0, 0, 0]); S.append(side)
        if k < n_s: P.append(P[-1] + dd * ds); arc.append(arc[-1] + ds)
    cuts = [0]
    for k in range(1, n_s + 1):
        if band_of(P[k][1]) != band_of(P[cuts[-1]][1]) or arc[k] - arc[cuts[-1]] >= MAXSEG or k == n_s: cuts.append(k)
    r0, r1 = v_rows[0] / TH, v_rows[1] / TH
    for i in range(len(cuts) - 1):
        a_, b_ = cuts[i], cuts[i + 1]; p0, p1 = P[a_], P[b_]; p1e = p1 + (p1 - P[b_ - 1]) / ds * OVER if b_ < n_s else p1
        s0, s1 = S[a_] * w / 2, S[b_] * w / 2
        fn = np.cross(p1 - p0, S[a_]); nl = np.linalg.norm(fn); fn = fn / nl if nl > 1e-9 else UP
        if fn[1] < 0: fn = -fn
        n = K.norm(fn * 0.5 + UP * 0.5)
        f0 = (L - arc[a_]) / v_len; f1 = max(0.0, L - arc[b_] - (OVER if b_ < n_s else 0.0)) / v_len
        v0 = r0 + (r1 - r0) * min(1, v_top + f0); v1 = r0 + (r1 - r0) * min(1, v_top + f1)
        m.quad(p0 - s0, p0 + s0, p1e + s1, p1e - s1, list(n), list(S[a_]), (u0, v0), (u1, v0), (u1, v1), (u0, v1), band_of(min(p0[1], p1[1]) + 1e-4))
    return P[-1], (P[-1] - P[-2]) / np.linalg.norm(P[-1] - P[-2])
def card(m, centre, w, h, face, UP, nrmUp=0.3):
    u0, u1 = 4 * CW / TW, 1.0; v0, v1 = HEAD[0] / TH, HEAD[1] / TH
    side = np.array([math.cos(face), 0, math.sin(face)]) * w / 2; dn = -UP * h
    nrm = K.norm(np.array([-math.sin(face), 0.3, math.cos(face)]))
    m.quad(centre - side, centre + side, centre + side + dn, centre - side + dn, list(nrm), list(K.norm(side)), (u0, v0), (u1, v0), (u1, v1), (u0, v1), band_of(centre[1] - h))

def plant(sp, seed, dry):
    r = random.Random(seed); m = K.Mesh(); m.tri = {b: [] for b in range(NB)}; UP = np.array([0, 1.0, 0]); LV = max(0.40, sp["leafL"][1] * 1.15)
    rk = random.Random(seed + 999); WL = 1.5 if LOD1 else 1.0                 # LOD1 picks from LOD0's leaves with its own stream (same places)
    for l in range(sp["leaves"]):
        keep = rk.random() < 0.4 or not LOD1
        a = r.uniform(0, 2 * math.pi); rr = sp["crown"] * math.sqrt(r.random())
        sh = r.uniform(*sp["sheath"]); base = np.array([math.cos(a) * rr, -0.02 + sh, math.sin(a) * rr])
        L = r.uniform(*sp["leafL"]); lean = np.array([math.cos(a + r.gauss(0, 0.4)), 0, math.sin(a + r.gauss(0, 0.4))])
        rel = rr / sp["crown"]; arch = r.uniform(*sp["arch"]) * ((0.7 + 0.6 * r.random()) if sp["mat"] else (0.4 + rel * 0.7))
        face0 = np.array([-lean[2], 0, lean[0]]); kind = r.choice([2, 2, 2, 3]) if dry else r.choice([0, 0, 1, 1, 3])
        if not keep: r.uniform(-1.2, 1.2); continue
        if l % 3 == 0 and sh > 0.02:
            ribbon(m, base - UP * (sh + 0.01), sh + 0.012, sp["leafW"] * 1.2, lean, 0.05, 0.0, face0, 4, UP, sh + 0.012, v_rows=CULM)
        ribbon(m, base, L, sp["leafW"] * WL, lean, arch, r.uniform(-1.2, 1.2), face0, kind, UP, LV)
    for c in range(sp["culms"]):
        a = r.uniform(0, 2 * math.pi); rr = sp["crown"] * 0.9 * math.sqrt(r.random()); base = np.array([math.cos(a) * rr, -0.02, math.sin(a) * rr])
        H = r.uniform(*sp["culmH"]); lean = np.array([math.cos(a), 0, math.sin(a)]); arch = r.uniform(*sp["culmArch"])
        top, tdir = ribbon(m, base, H, sp["culmW"], lean, arch, 0.0, np.array([-lean[2], 0, lean[0]]), 4, UP, H, v_rows=CULM)
        for q in range(sp.get("culmLeaves", 0)):                             # leaves from the culm nodes (tall grasses: leafy stems, photos)
            f = (q + 1) / (sp["culmLeaves"] + 1) * 0.7; nb = base + (top - base) * f; az = r.uniform(0, 2 * math.pi)
            od = np.array([math.cos(az), 0, math.sin(az)]); kind = r.choice([2, 2, 3]) if dry else r.choice([0, 1])
            ribbon(m, nb, r.uniform(*sp["leafL"]) * 0.8, sp["leafW"], od, r.uniform(0.6, 1.4), r.uniform(-1, 1), np.array([-od[2], 0, od[0]]), kind, UP, LV, start_dir=K.norm(UP * 0.8 + od * 0.4))
        if sp["head"] in ("droop",):
            for k in range(r.randint(2, 4)): card(m, top - UP * (0.05 * k), 0.07, 0.11, r.uniform(0, math.pi), UP)
        elif sp["head"] == "awnspike":
            card(m, top + UP * 0.07, 0.06, 0.10, r.uniform(0, math.pi), UP)
        elif sp["head"] in ("panicle", "racemeaxis"):                         # two crossed cards: the panicle has volume from every side
            f0 = r.uniform(0, math.pi); hw, hh = sp["headW"] * r.uniform(0.8, 1.2), sp["headH"] * r.uniform(0.8, 1.2)
            for f in (f0, f0 + math.pi / 2): card(m, top + tdir * hh * 0.95, hw, hh, f, UP)
        elif sp["head"] == "spathe":                                          # units spread down the upper culm (a compound, leafy inflorescence)
            nh = r.randint(*sp["nheads"])
            for k in range(nh):
                f = k / max(1, nh - 1) * sp["headSpan"]; p = top - (top - base) * f * 0.5 + np.array([r.uniform(-0.03, 0.03), 0, r.uniform(-0.03, 0.03)])
                card(m, p + UP * sp["headH"] * 0.9, sp["headW"] * r.uniform(0.8, 1.2), sp["headH"] * r.uniform(0.8, 1.2), r.uniform(0, math.pi), UP)
        elif sp["head"] == "cotton":
            card(m, top + UP * sp["headH"] * 0.95, sp["headW"], sp["headH"], r.uniform(0, math.pi), UP); card(m, top + UP * sp["headH"] * 0.95, sp["headW"], sp["headH"], r.uniform(0, math.pi), UP)
        elif sp["head"] == "whorls":                                          # horsetail: whorls of thin green branches up the stem (no head)
            nn = int(H / sp["nodeGap"])
            for q in range(2, nn):
                f = q / nn; p = base + (top - base) * f; nb = r.randint(*sp["perWhorl"]); a0 = r.uniform(0, 6.28); bl = sp["branchL"] * (1.0 - 0.7 * f) * r.uniform(0.8, 1.1)
                for k in range(nb):
                    a = a0 + 2 * math.pi * k / nb; od = np.array([math.cos(a), 0, math.sin(a)])
                    ribbon(m, p, bl, sp["culmW"] * 0.6, od, 0.4, 0.0, np.cross(UP, od) + np.array([1e-6, 0, 1e-6]), 4, UP, bl, v_rows=CULM, start_dir=K.norm(od + UP * 0.9))
        elif sp["head"] == "spike":                                           # one raceme continuing the culm (Harpachne)
            ribbon(m, top, r.uniform(*sp["digitL"]), sp["digitW"], tdir, 0.05, 0.0, np.cross(UP, tdir) + np.array([1e-6, 0, 1e-6]), 4, UP, 0.10, v_rows=SPIKE, start_dir=tdir)
        else:                                                                  # digitate / turkey-foot / eyelash: spikes as ribbons from the tip
            n = r.randint(*sp["digits"]); az0 = r.uniform(0, 2 * math.pi)
            for k in range(n):
                az = az0 + 2 * math.pi * k / n; out = np.array([math.cos(az), 0, math.sin(az)])
                if sp["head"] == "eyelash":                                    # one-sided combs, arching out and down (photos)
                    sd = K.norm(tdir * 0.3 + out); ribbon(m, top - tdir * 0.015 * k, r.uniform(*sp["digitL"]), 0.006, out, 1.3, 0.0, np.cross(UP, out) + 1e-6, 4, UP, 0.05, v_rows=SPIKE, start_dir=sd)
                else:
                    sd = K.norm(tdir * sp.get("digitUp", 0.85 if sp["head"] == "turkeyfoot" else 0.35) + out * (0.4 if sp["head"] == "turkeyfoot" else 1.0))
                    ribbon(m, top, r.uniform(*sp["digitL"]), sp.get("digitW", 0.004 if sp["head"] == "digit" else 0.006), out, 0.2, 0.0, np.cross(UP, out) + 1e-6, 4, UP, 0.10, v_rows=SPIKE, start_dir=sd)
    return m

def write_meshbin(m, path, prefix, tex):
    n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    use = [b for b in range(NB) if m.tri[b]]
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    out.append(struct.pack("<i", len(use)))
    tx = {"ColorMetalTexture": TEXDIR + "\\%s_cm.dds" % tex, "NormalGlossTexture": TEXDIR + "\\%s_ng.dds" % tex, "AlphamaskTexture": TEXDIR + "\\%s_alphamask.dds" % tex}
    for b in use:
        props = dict(tx)
        if BANDS[b][0] > 0: props["user:WindScale"] = repr(BANDS[b][0]); props["user:WindFrequency"] = repr(BANDS[b][1])
        out += [s("%s_B%d" % (prefix, b)), s("ALPHA_MASKED"), struct.pack("<i", len(props))] + [s(k) + s(vv) for k, vv in props.items()]
        out += [s(""), s(""), struct.pack("<i", len(m.tri[b])), np.array(m.tri[b], "<i4").tobytes()]
    open(path, "wb").write(b"".join(out))
    return {"verts": n, "tris": sum(len(m.tri[b]) for b in use) // 3, "parts": len(use)}

if __name__ == "__main__":
    info = {}
    for key, sp in SPECIES.items():
        if ONLY and key not in ONLY: continue
        cm, ng, am, al = textures(sp)
        for nm, img, k in (("cm", cm, "cm"), ("ng", ng, "ng"), ("alphamask", am, "bc4")):
            Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "%s_%s_preview.png" % (key, nm)))
            K.write_dds(os.path.join(OUT, "%s_%s.dds" % (key, nm)), img, k)
        for suffix, dry, seed in (("", False, 31), ("Dry", True, 32)):
            name = "HS_" + key + suffix + ("_LOD1" if LOD1 else ""); info[name] = write_meshbin(plant(sp, seed, dry), os.path.join(OUT, name + ".bin"), name, key); print(name, info[name])
    json.dump(info, open(os.path.join(OUT, "grasses_info.json"), "w"), indent=1)
