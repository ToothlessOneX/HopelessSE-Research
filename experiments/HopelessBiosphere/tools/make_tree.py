# make_tree.py - HopelessBiosphere land trees, built the way game trees are built (skill foliage-asset-pipeline, verified 2026-10-10):
# bark tubes for trunk and limbs (opaque MESH material), foliage as BRANCH CARDS (one card = a whole twig with its leaves, baked into an
# atlas, trimmed to the twig's silhouette, BENT so it is not flat), crown normals transferred from a fitted ellipsoid (the canopy lights as
# one mass), ~2-3k triangles a tree. Wind: the cards sway by WindScale bands (as the grasses); the bark does not.
# Species rows carry their sources and the photos looked at before building.
# usage: python3 make_tree.py <out dir> <texture folder in game paths, e.g. Textures\Land> [species ...]
import sys, os, math, struct, random, json
import numpy as np
from PIL import Image, ImageDraw, ImageFilter
OUT = sys.argv[1]; TEXDIR = sys.argv[2]; ONLY = sys.argv[3:]; os.makedirs(OUT, exist_ok=True)
sys.argv = [sys.argv[0], os.path.join(OUT, "_unused"), TEXDIR]
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_kelp as K
C = lambda *a: np.array(a, float)
LOD1 = os.environ.get("TREE_LOD") == "1"   # LOD1 (switch ~40 m): ~45 % of the cards at 1.45x size (similar cover), half the bark sides, no side branches
SPECIES = {
 "UmbrellaThorn": dict(name="umbrella thorn, Vachellia tortilis",
   src="SANBI PlantZAfrica (Vachellia tortilis): 5-20 m tall in nature; classic umbrella-shaped canopy, cultivated spread 8-13 m; bark medium grey to "
       "almost black; leaves 2-6 per node, pinna pairs 4-10 (mean 6); paired spines, straight and hooked; flowers globose cream-white; pods coiled",
   photos="Acacia (Vachellia tortilis) Amboseli 2024-05-22 DD 98, DD 99; Serengeti 2024-05-26 DD 26; Acacia tortilis 1.JPG; kz04, kz13, kz16, kz24; "
          "Acacia tortilis subsp. tortilis kz01 (leaves); White Thorn Acacia (tortilis) in Namibia",
   # what the photos show: one short trunk forking low into 3-6 long ascending limbs that fan out; the crown is a wide, FLAT-TOPPED umbrella,
   # a thin layer of fine feathery foliage (dark olive green), wider than the tree is tall; limbs dark grey, smaller twigs zig-zag
   height=(6.0, 9.0), trunk=(1.2, 2.0), trunkR=0.18, limbs=(4, 6), limbAngle=(0.30, 0.65), crownR_ratio=1.45, crownThick=1.1,
   cardsPerLimb=30, card=(2.3, 2.0), barkcol=C(.24, .22, .21), leafcol=C(.24, .30, .14), leafcol2=C(.30, .34, .16), leaf="bipinnate"),
 "RobustThorn": dict(name="robust thorn / ankle thorn, Vachellia robusta",
   src="SANBI PlantZAfrica (Vachellia robusta subsp. robusta): to 10 m, usually 5-8 m; narrow, upright growth, crown slightly flattened; main stem grey "
       "to blackish; leaves on woody cushions, pinna pairs 2-5, leaflet pairs 10-15, dark green and glossy; spines white, straight, paired",
   photos="Acacia robusta, Springbokvlakte; Vachellia robusta subsp. robusta 20D 4345, 1DS-II 1-852 (two), S-1545; Vachellia robusta ssp. robusta PNBG; Vachellia robusta 3",
   # photos: short trunk forking low into several UPRIGHT limbs; crown a deep rounded-oval mass, foliage in clumps along the limbs with gaps, bright to dark green
   height=(5.0, 8.0), trunk=(0.8, 1.4), trunkR=0.17, limbs=(5, 7), limbAngle=(0.30, 0.55), crown="round", crownW=0.85, crownH=0.60,
   cardsPerLimb=17, card=(1.8, 1.6), barkcol=C(.20, .19, .18), fiss=0.80, leafcol=C(.15, .27, .09), leafcol2=C(.21, .33, .11), pinnaL=1.25, leafR=1.25),
 "GumArabic": dict(name="gum arabic tree, Senegalia senegal",
   src="ICRAF AgroForestree Database (Acacia senegal): deciduous shrub or small tree to ~15 m; usually branched from the ground, branches forking "
       "repeatedly; mature crown rounded, flat-topped; bark greyish-white (old trees in the open dark, scaly); pinna pairs 3-8, leaflet pairs 8-15; "
       "hooked prickles in threes. Height range used 3.5-6 m: GAME CHOICE from the photos (most trees in them are small)",
   photos="Senegalia senegal (kummat); Senegalia senegal var. leiorachis 20D 3939, 20D 3958; Acacia senegal L. 01, 02, 03",
   # photos: low, many-stemmed, pale grey crooked stems, an open flat-topped crown, sparse grey-green foliage
   height=(3.5, 6.0), trunk=(0.3, 0.7), trunkR=0.16, limbs=(5, 7), limbAngle=(0.35, 0.75), jog=0.7, crownR_ratio=1.25, crownThick=1.0,
   cardsPerLimb=17, card=(1.5, 1.3), barkcol=C(.50, .48, .44), fiss=0.92, leafcol=C(.34, .40, .21), leafcol2=C(.40, .44, .25), pinnaL=0.9, leafR=0.9),
 "RedAcacia": dict(name="red acacia / whistling thorn relative, Vachellia seyal",
   src="Zoo Barcelona species page (Acacia seyal): 6-10 m (some ~17 m); straight cylindrical trunk to ~60 cm; crown spreading and open; young bark smooth "
       "green with yellow and reddish powder (lichens), older bark flaky, brown to black flakes, patches bright yellow; pinna pairs 3-7, leaflet pairs "
       "10-20, leaflets 3-8 long; spines straight, light grey, to 8 cm, paired",
   photos="Acacia seyal Bild0030 (two); Acacia-seyal-bark (two)",
   # photos: a taller straight trunk, then an open spreading crown, flat-ish top, foliage thin; bark orange-yellow, powdery
   height=(6.0, 9.0), trunk=(1.8, 2.8), trunkR=0.16, limbs=(4, 6), limbAngle=(0.40, 0.80), crownR_ratio=1.30, crownThick=1.8,
   cardsPerLimb=17, card=(2.0, 1.7), barkcol=C(.66, .50, .28), fiss=0.97, leafcol=C(.28, .38, .15), leafcol2=C(.34, .42, .18), pinnaL=1.0, leafR=1.0),
 "SodomApple": dict(form="shrub", name="Sodom apple / bitter apple, Solanum incanum",
   src="EAFRINET weeds key (Solanum incanum): herb or soft-wooded shrub to 1.8 m; spiny stems; leaves alternate, ovate, margins slightly wavy, upper "
       "side grey-green, under side green-white, velvety; flowers in leaf axils, purple wheel-shaped corolla; fruit globular, yellow young, black mature. "
       "Solanaceae Source (Solanum incanum): fruit 2.5-3.5 cm (herbarium); prickles gently curved in African plants. Leaf length ~10 cm: GAME CHOICE from photos",
   photos="Solanum incanum 002, kz02, kz04, kz06, kz07, kz08, kz09, kz10; Luigi Balugani - Solanum incanum L (Wild Egg)",
   # photos: a low, rounded, spreading bush, many stems from the base, dense grey-green leaves, yellow balls of fruit among them
   height=(0.8, 1.5), width=1.5, stems=(7, 11), cards=95, card=(0.42, 0.42), leaf="ovate", leafLen=0.10, leafcol=C(.45, .50, .38), leafcol2=C(.52, .56, .44),
   barkcol=C(.42, .44, .36), fiss=0.97, fruit=dict(col=(222, 196, 52), d=0.03, n=(1, 3), cells=(0, 2)), flower=dict(col=(120, 80, 170), centre=(235, 205, 40), d=0.025, n=(1, 2), cells=(1,))),
 "LunariaHibiscus": dict(form="shrub", name="lunaria-leaf hibiscus, Hibiscus lunariifolius (the Serengeti web's Hibiscus)",
   src="Flowers of India (Hibiscus lunariifolius): shrubby, soft spreading hairs; leaves 7-16 x 6-18 cm, shallowly 3-5 lobed, heart-shaped base, "
       "toothed lobes; leaf stalk to 25 cm; flowers in racemes, 7-10 cm across, yellow with a brown centre; capsule ~2 x 1.5 cm. "
       "Serengeti web lists Hibiscus spp. and H. lunariifolius (Baskerville 2011 Table S1). Height ~1.2 m: GAME CHOICE (no height in the sources found)",
   photos="Hibiscus lunarifolius, AJT Johnsingh DSCN3124, DSCN3125; Flickr brewbooks Hibiscus lunariifolius (drawing)",
   # photos: a bushy, open herb, big pale grey-green lobed leaves held flat on long stalks, a few pale yellow flowers on upright stems
   height=(0.9, 1.4), width=1.1, stems=(4, 7), cards=55, card=(0.50, 0.50), leaf="lobed", leafLen=0.13, leafcol=C(.38, .47, .30), leafcol2=C(.46, .53, .36),
   barkcol=C(.40, .44, .30), fiss=0.97, fruit=None, flower=dict(col=(246, 226, 120), centre=(110, 40, 30), d=0.085, n=(1, 1), cells=(3,))),
 "Marula": dict(name="marula, Sclerocarya birrea", leaf="pinnate",
   src="ICRAF AgroForestree (Sclerocarya birrea ssp. caffra): usually ~9 m (to 18 m); single stem; crown dense and spreading; bark grey, peels in flat round "
       "disks showing light yellow under; leaves compound 18-25 x 8-15 cm, 2-23 leaflets (~11), oblong-elliptic, spirally clustered at the ends of thick twigs; deciduous",
   photos="MARULA TREE (SCLEROCARYA BIRREA); Sclerocarya birrea subsp. afra 50D 5830, R6 0099, 1DS-II 2516/2517; nuwe loof Skeerpoort",
   # photos: short stout trunk, a few big spreading limbs, a broad dome crown wider than tall made of dense rounded leaf clumps
   height=(7.0, 11.0), trunk=(1.6, 2.6), trunkR=0.30, limbR=0.55, limbs=(4, 6), limbAngle=(0.70, 1.05), crown="round", crownW=1.25, crownH=0.55,
   cardsPerLimb=24, card=(2.2, 2.0), barkcol=C(.46, .45, .42), fiss=0.93, leafcol=C(.20, .34, .12), leafcol2=C(.26, .40, .15), leafletL=0.06, leaflets=11, tipCluster=True),
 "Baobab": dict(name="African baobab, Adansonia digitata", leaf="digitate", bottle=True, bareVariant=True,
   src="SANBI PlantZAfrica (Adansonia digitata): usually no more than ~25 m; trunk massive, squat, cylindrical, girth to 28 m; bark greyish brown, smooth, "
       "can be folded and seamed, 50-100 mm thick; thick tapering branches spread like roots ('upside-down tree'); leaves hand-sized, 5-7 finger-like leaflets; "
       "leafless in winter (dry season), new leaves late spring/early summer. Height 13-18 m, trunk ~3-4 m across, 7-9.5 m to the first limbs: GAME CHOICE inside these (photos, Tarangire)",
   photos="Adansonia digitata Baobab; Baobab Adansonia digitata; Baobab parque nacional de Tarangire (two); Adansonia digitata 1, 2455, 2456, 1DS-II 2570",
   # photos: a huge grey column of a trunk, a few thick limbs leaving near the top almost level then turning up, stubby crooked branchlets; in leaf a
   # dense but ragged crown; in the dry season bare (a 4th, leafless variant: GAME CHOICE for dry-season ground)
   height=(13.0, 18.0), trunk=(7.0, 9.5), trunkR=0.85, limbR=0.30, limbs=(5, 7), limbAngle=(0.70, 1.00), crown="round", crownW=1.05, crownH=0.50,
   cardsPerLimb=22, card=(3.0, 2.6), barkcol=C(.56, .50, .44), fiss=0.985, leafcol=C(.20, .36, .12), leafcol2=C(.26, .42, .15), leafletL=0.10, leaflets=5, sideBranches=6),
 "DesertDate": dict(name="desert date, Balanites aegyptiaca", leaf="bifoliate",
   src="ICRAF AgroForestree (Balanites aegyptiaca): multibranched spiny shrub or tree to ~10 m; crown rounded and dense, light passes; branchlets long and "
       "stout; bark grey, deeply fissured lengthwise; leaves of 2 firm leathery leaflets, dark green, to 6 x 4 cm",
   photos="Datilero del desierto (Balanites aegyptiaca), reserva nacional de Masai Mara (four); iNaturalist 82138493, 155498658, 69564581",
   # photos (Mara): one dark trunk, a dense rounded crown, often flattish on top; drooping spiny green twigs
   height=(5.0, 9.0), trunk=(1.4, 2.4), trunkR=0.17, limbs=(4, 6), limbAngle=(0.35, 0.70), crown="round", crownW=0.95, crownH=0.55,
   cardsPerLimb=22, card=(1.8, 1.7), barkcol=C(.24, .23, .21), fiss=0.80, leafcol=C(.22, .34, .14), leafcol2=C(.30, .40, .18), leafletL=0.04, leaflets=2, droop=True),
 "AfricanMyrrh": dict(name="African myrrh, Commiphora africana", leaf="trifoliate",
   src="ICRAF AgroForestree (Commiphora africana): usually under 5 m (to ~10 m); rounded, nearly spherical top on a short trunk with low branches, branches "
       "rise then arch down; many branchlets end in spines; bark grey-green, sometimes shiny, peeling in thin papery scales; leaves trifoliate, up to 4 x 2.5 cm, "
       "toothed, grey-green, middle leaflet larger",
   photos="Commiphora africana 186540676, 186540694; Commiphora africana africana 181098831, 181098851; iNaturalist 19246586, 152723954, 144732981, 324013334, 372903629",
   # photos: crooked grey-green stems, zig-zag spiny twigs, small toothed leaves in tufts, an open rounded crown
   height=(3.0, 5.0), trunk=(0.4, 0.9), trunkR=0.14, limbs=(5, 7), limbAngle=(0.40, 0.80), crown="round", crownW=1.0, crownH=0.75, jog=0.6,
   cardsPerLimb=12, card=(1.3, 1.2), barkcol=C(.46, .50, .40), fiss=0.96, leafcol=C(.32, .42, .22), leafcol2=C(.38, .48, .26), leafletL=0.02, leaflets=3),
 "BlackSpruce": dict(form="conifer", leaf="needles", name="black spruce, Picea mariana",
   src="NRCan Trees in Canada (Picea mariana): to 20 m on poorly drained sites (30 m upland), dbh to 30 cm; crown narrow and spire-like on wet sites, "
       "the upper crown often very dense and oddly shaped with many cones; principal branches short, lower branches droop greatly with upturned tips; "
       "needles 8-15 mm, dull greyish-green; bark thin, scaly, reddish to greyish brown. Height 5-12 m: GAME CHOICE inside the range (interior Alaska muskeg form, photos)",
   photos="Picea mariana (8452908870); Picea mariana Homer Alaska; Taiga Landscape in Canada; Upland taiga, Alaska's interior; Black spruce cones (two)",
   # photos: a very narrow spire, short drooping branches all the way down, a dense dark club of branches and cones at the top
   height=(5.0, 12.0), trunkR=0.11, base=0.25, whorl=0.32, perWhorl=(4, 6), crownR=0.10, shape=1.0, club=0.06, skirt=0.6, droop=(0.25, 0.55),
   card=(0.45, 0.55), cardsPerBranch=(2, 3), barkcol=C(.30, .25, .21), fiss=0.90, leafcol=C(.16, .22, .16), leafcol2=C(.20, .26, .19), needleL=0.012),
 "WhiteSpruce": dict(form="conifer", leaf="needles", name="white spruce, Picea glauca",
   src="USDA NRCS Plant Guide (Picea glauca): typically 25 m (to 50 m), shrub-like near treeline; crown broadly conical to spire-shaped; branches "
       "droop slightly; needles 1.5-2 cm (0.8-2.5), blue-green, stiff; cones 2.5-6 cm, hanging; bark grey-brown, thin, scaly. Height 12-22 m: GAME CHOICE "
       "(interior Alaska stands, photos Fairbanks/Whitehorse)",
   photos="Picea glauca Fairbanks; Picea glauca (6990917140); Old Growth White Spruce in Whitehorse; Trembling Aspen and White Spruce (16715284539); Spruce trees at Wolf Creek",
   # photos: a dense, dark, narrow cone, branches to near the ground, tips slightly drooping, a pointed leader
   height=(12.0, 22.0), trunkR=0.16, base=0.6, whorl=0.45, perWhorl=(5, 7), crownR=0.17, shape=1.1, club=0.0, droop=(0.10, 0.35),
   card=(0.8, 0.9), cardsPerBranch=(2, 2), barkcol=C(.36, .32, .28), fiss=0.88, leafcol=C(.14, .24, .20), leafcol2=C(.18, .28, .24), needleL=0.018),
 "PaperBirch": dict(name="paper (white) birch, Betula papyrifera (Alaska paper birch)", leaf="simple", bark="birch",
   src="NRCan Trees in Canada (white birch): to 25 m (NW form ~20 m), dbh to 40 cm; crown narrowly oval and open, ascending branches; trunk slender, "
       "often curved, distinct to mid-crown or higher; leaves 5-10 cm ovate to triangular, double-toothed, dull green; bark thin, smooth, peeling, bright "
       "creamy white on mature trees. Height 10-18 m: GAME CHOICE (interior Alaska)",
   photos="White Birch (Betula papyrifera) (c22c5563); Paper Birch (3970c711); Birch and spruce trees on the north bank of the Kuskokwim",
   height=(10.0, 18.0), trunk=(4.0, 7.0), trunkR=0.11, limbs=(5, 7), limbAngle=(0.15, 0.40), crown="round", crownW=0.45, crownH=0.62, jog=0.5,
   cardsPerLimb=20, card=(1.6, 1.6), barkcol=C(.86, .84, .78), fiss=0.99, leafcol=C(.24, .36, .14), leafcol2=C(.30, .42, .18), leafletL=0.075, leafW=0.33, petiole=0.25),
 "Aspen": dict(name="trembling (quaking) aspen, Populus tremuloides", leaf="simple", bark="aspen",
   src="NRCan Trees in Canada (trembling aspen): to 25 m, diameter to 40 cm; forest trees have a long cylindrical trunk with little taper, the lower trunk "
       "free of branches, a short rounded crown; leaves 3-7 cm, broadly oval to kidney-shaped, fine teeth, petiole flattened and longer than the blade; "
       "bark smooth, waxy, pale green to almost white, diamond marks ~1 cm. Height 12-20 m: GAME CHOICE",
   photos="Populus tremuloides (quaking aspen) (central Alaska); Populus tremuloides (Rocky Mountains NP, two); Trembling Aspen and White Spruce (16715284539)",
   height=(12.0, 20.0), trunk=(8.5, 13.0), trunkR=0.10, limbs=(5, 7), limbAngle=(0.30, 0.60), crown="round", crownW=0.40, crownH=0.40,
   cardsPerLimb=18, card=(1.5, 1.5), barkcol=C(.74, .78, .66), fiss=0.99, leafcol=C(.20, .38, .14), leafcol2=C(.26, .44, .18), leafletL=0.05, leafW=0.45, petiole=1.0),
 "BalsamPoplar": dict(name="balsam poplar, Populus balsamifera", leaf="simple",
   src="NRCan Trees in Canada (balsam poplar): to 25 m, diameter to 50 cm; trunk long and straight; forest crown narrow, somewhat columnar, open, with "
       "a few stout ascending branches; leaves 7-12 cm broadly ovate with a long tip, dark green above, silvery below, petiole 7-10 cm; bark greenish-brown "
       "and smooth when young, grey with flat-topped ridges when old. Height 15-22 m: GAME CHOICE",
   photos="Balsam Poplar (3965b243) bark; FMIB 41361 Timber of the Yukon Valley, a stand of poplar",
   height=(15.0, 22.0), trunk=(8.0, 11.0), trunkR=0.13, limbs=(5, 7), limbAngle=(0.15, 0.35), crown="round", crownW=0.38, crownH=0.55,
   cardsPerLimb=18, card=(1.8, 1.8), barkcol=C(.48, .48, .42), fiss=0.80, leafcol=C(.16, .30, .12), leafcol2=C(.32, .40, .30), leafletL=0.10, leafW=0.32, petiole=0.6),
 "Tamarack": dict(form="conifer", leaf="needles", tufts=True, name="tamarack, Larix laricina",
   src="NRCan Trees in Canada (tamarack): to 25 m, stunted in bogs and at the tree line; crown narrow, cone-shaped, open and irregular with age; main "
       "branches mostly horizontal; needles 2-5 cm, bluish-green, in tufts of 15-60 (deciduous, golden in autumn); bark grey, scaly, reddish-brown. "
       "Height 6-14 m: GAME CHOICE (boreal bog form)",
   photos="Tamarack trees at the Kent Bog; Tamarack tree at Kent Bog; Larix laricina 15-p.bot-larix.lari-54, 55, 56",
   height=(6.0, 14.0), trunkR=0.12, base=0.8, whorl=0.45, perWhorl=(4, 6), crownR=0.14, shape=1.0, club=0.0, droop=(-0.05, 0.12),
   card=(0.7, 0.8), cardsPerBranch=(2, 3), barkcol=C(.40, .30, .24), fiss=0.85, leafcol=C(.30, .44, .30), leafcol2=C(.36, .48, .32), needleL=0.035, cover=0.26),
 "BebbWillow": dict(form="shrub", leaf="ovate", name="Bebb willow, Salix bebbiana",
   src="minnesotawildflowers.info (Bebb's willow): 4-25 ft, usually a multi-stemmed shrub in a tight clump; leaves 1-3 in, 2-3x as long as wide, elliptic, "
       "medium to dark green above, pale grey-green below; young bark grey, smooth. Height 2-4.5 m: GAME CHOICE (boreal shrub layer)",
   photos="Salixbebbiana; Salix scouleriana (7894197784, 7894192612)",
   height=(2.0, 4.5), width=2.6, stems=(8, 12), cards=120, card=(0.6, 0.6), leafLen=0.055, leafWr=0.20, leafcol=C(.26, .36, .18), leafcol2=C(.40, .46, .34),
   cover=0.38, barkcol=C(.42, .40, .36), fiss=0.97, fruit=None, flower=None),
 "GreenAlder": dict(form="shrub", leaf="ovate", name="Siberian (green) alder, Alnus viridis subsp. fruticosa",
   src="Flora of North America (Alnus viridis subsp. fruticosa): spreading shrubs to 3 (-6) m; leaf blade broadly ovate, 5-8 (10) x 3-6 (7) cm, doubly serrate; "
       "bark grey-brown with pale lenticels",
   photos="Alnus-viridis-leaves; Alnus viridis fruit Bulgaria",
   height=(1.8, 3.5), width=2.8, stems=(7, 11), cards=110, card=(0.6, 0.6), leafLen=0.065, leafWr=0.40, leafcol=C(.20, .34, .12), leafcol2=C(.26, .40, .16),
   cover=0.42, barkcol=C(.40, .38, .34), fiss=0.97, fruit=dict(col=(60, 70, 40), d=0.015, n=(1, 3), cells=(0, 3)), flower=None),
 "Serviceberry": dict(form="shrub", leaf="ovate", name="saskatoon serviceberry, Amelanchier alnifolia",
   src="NRCan Trees in Canada (saskatoon): to ~4 m, slender, narrow irregular crown, often in colonies; leaves 2-5 cm oval to round, coarse teeth on the upper "
       "two-thirds; flowers white, petals 6-10 mm, in short erect clusters; fruit 6-10 mm, dark purple to black; bark brown to grey tinged red",
   photos="Amelanchier alnifolia 6338; Amelanchier alnifolia (4395404654); Serviceberry 4742",
   height=(1.5, 4.0), width=1.8, stems=(5, 9), cards=80, card=(0.5, 0.5), leafLen=0.04, leafWr=0.45, leafcol=C(.24, .36, .18), leafcol2=C(.30, .40, .22),
   cover=0.4, barkcol=C(.40, .32, .28), fiss=0.97, fruit=dict(col=(50, 30, 60), d=0.009, n=(2, 5), cells=(0, 1, 2)), flower=None),
 "ShrubbyCinquefoil": dict(form="shrub", leaf="ovate", name="shrubby cinquefoil, Dasiphora fruticosa",
   src="NPS Bryce Canyon (shrubby cinquefoil): 0.1-1 m (30-95 cm), dense leafy shrub; leaves of 5 or 7 narrow oblong leaflets; flowers at stem tips, "
       "2-3 cm across, pale to bright yellow",
   photos="Dasiphora fruticosa 5698; Shrubby Cinquefoil (7fab514b); Bumblebee on shrubby cinquefoil in Sweden",
   height=(0.4, 0.9), width=0.9, stems=(8, 12), cards=60, card=(0.3, 0.3), leafLen=0.015, leafWr=0.22, leafcol=C(.30, .40, .26), leafcol2=C(.36, .44, .30),
   cover=0.35, barkcol=C(.46, .30, .24), fiss=0.97, fruit=None, flower=dict(col=(246, 214, 60), centre=(220, 170, 40), d=0.025, n=(1, 2), cells=(0, 2))),
 "Raspberry": dict(form="shrub", leaf="ovate", name="wild red raspberry, Rubus idaeus",
   src="minnesotawildflowers.info (wild red raspberry): canes 3-4 ft, dense colonies from rhizomes; leaves compound, 3 leaflets on flowering stems, 5 on others, "
       "leaflets 1.5-3.5 x 1-2.25 in, silvery below; flowers white 1/3-1/2 in; fruit 1/3-1/2 in, purplish red",
   photos="Raspberries (Rubus idaeus); Raspberry halved / whole (fruit only on Commons; plant habit from the text)",
   height=(0.8, 1.4), width=1.2, stems=(9, 14), cards=70, card=(0.45, 0.45), leafLen=0.065, leafWr=0.32, leafcol=C(.24, .38, .16), leafcol2=C(.42, .48, .38),
   cover=0.4, barkcol=C(.46, .30, .26), fiss=0.97, fruit=dict(col=(190, 30, 50), d=0.012, n=(2, 4), cells=(0, 2)), flower=None),
 "Cloudberry": dict(form="shrub", leaf="lobed", name="cloudberry, Rubus chamaemorus",
   src="minnesotawildflowers.info (cloudberry): 8-12 in, unbranched erect stems from a woody base, clonal colonies; leaves round or kidney-shaped, 1.5-4.25 x 2-4.5 in, "
       "3-7 (mostly 5) rounded lobes, heart-shaped base; flowers single, white, 3/4-1 1/4 in; fruit 1/3-3/4 in, reddish turning yellow-orange",
   photos="Commons: Rubus chamaemorus (plants with fruit, bog)",
   height=(0.18, 0.30), width=0.35, stems=(4, 6), cards=18, card=(0.30, 0.30), leafLen=0.065, cover=0.30, leafcol=C(.24, .38, .16), leafcol2=C(.30, .42, .20),
   barkcol=C(.40, .34, .24), fiss=0.97, fruit=dict(col=(236, 150, 40), d=0.018, n=(1, 1), cells=(0, 2)), flower=dict(col=(250, 250, 245), centre=(240, 210, 80), d=0.025, n=(1, 1), cells=(1,))),

 # --- deciduous forest (v0.45.0). Composition and stand heights measured from NPS NETN 2006-2026 (research/tree_roster.md): co-dominant
 # trees median 26.1 m (p10 19.5, p90 34.1), intermediate 19.7 m. Forest-grown form (Commons photos): long clear bole, crown in the top third to half.
 "SugarMaple": dict(name="sugar maple, Acer saccharum", leaf="simple", blade="palmate5", leader=True,
   src="Wikipedia (Acer saccharum): normally 25-35 m; leaves up to 20 cm long and wide, palmate, five lobes, opposite. NETN co-dominant heights. "
       "Height 20-30 m: GAME CHOICE inside the NETN range",
   photos="Commons: Sand Road Maple Sugar Farm Forest (13790007763); Acer saccharum UL 01/06; Blacklick Woods-Mixed Maple Forest 1",
   # photos: forest trees with tall straight grey trunks, dense oval crown of upswept limbs high up
   height=(20.0, 30.0), trunk=(7.0, 10.0), trunkR=0.07, limbs=(10, 14), limbAngle=(0.20, 0.45), crown="round", crownW=0.45, crownH=0.60,
   cardsPerLimb=17, card=(1.8, 1.8), barkcol=C(.42, .40, .36), fiss=0.82, leafcol=C(.18, .34, .12), leafcol2=C(.24, .40, .14), leafletL=0.12, petiole=0.55),
 "RedMaple": dict(name="red maple, Acer rubrum", leaf="simple", blade="palmate5", leader=True,
   src="Wikipedia (Acer rubrum): often ~30 m at maturity (27-38 m); leaves usually 9-11 cm long on a full-grown tree, 3-5 lobed, serrate. "
       "Height 16-26 m: GAME CHOICE (NETN: red maple is mostly in the intermediate layer, 19.7 m median)",
   photos="Commons: Starburst through red maple (Acer rubrum) trees; Acer rubrum tree (winter forms: forked trunks, many ascending limbs)",
   height=(16.0, 26.0), trunk=(5.0, 8.0), trunkR=0.065, limbs=(10, 14), limbAngle=(0.20, 0.45), crown="round", crownW=0.42, crownH=0.62,
   cardsPerLimb=14, card=(1.6, 1.6), barkcol=C(.52, .52, .50), fiss=0.92, leafcol=C(.20, .36, .14), leafcol2=C(.28, .40, .16), leafletL=0.10, petiole=0.6),
 "RedOak": dict(name="northern red oak, Quercus rubra (also stands in for black oak, Q. velutina)", leaf="simple", blade="oakpoint", leader=True,
   src="Wikipedia (Quercus rubra): in forests straight and tall to 28 m, trunk 50-100 cm; leaves 5-10 in (13-25 cm) long, 7-11 lobes tapering to "
       "bristle points. Height 20-30 m: GAME CHOICE inside NETN",
   photos="Commons: Quercus rubra N red oak bark; Quercus rubra forest (leaves, acorns); Quercus alba forest (sepia, forest-grown oaks)",
   height=(20.0, 30.0), trunk=(8.0, 12.0), trunkR=0.08, limbs=(9, 12), limbAngle=(0.45, 0.85), crown="round", crownW=0.50, crownH=0.58, jog=0.7,
   cardsPerLimb=17, card=(1.8, 1.8), barkcol=C(.32, .31, .30), fiss=0.76, leafcol=C(.16, .32, .10), leafcol2=C(.22, .36, .12), leafletL=0.16, petiole=0.2),
 "WhiteOak": dict(name="white oak, Quercus alba (also stands in for chestnut oak, Q. montana)", leaf="simple", blade="oakround", leader=True,
   src="Wikipedia (Quercus alba): leaves with rounded lobes (7-9), pale bark; open trees spread wide. Height 18-28 m: GAME CHOICE inside NETN",
   photos="Commons: White Oak Tree, West Hartford CT 2013; Quercus alba.jpg; White Oak Quercus alba Tree Bark",
   height=(18.0, 28.0), trunk=(6.0, 10.0), trunkR=0.085, limbs=(9, 12), limbAngle=(0.45, 0.85), crown="round", crownW=0.55, crownH=0.58, jog=0.8, limbR=0.65,
   cardsPerLimb=17, card=(1.8, 1.8), barkcol=C(.60, .58, .54), fiss=0.84, leafcol=C(.20, .34, .16), leafcol2=C(.26, .38, .20), leafletL=0.15, petiole=0.15),
 "TulipTree": dict(name="tulip tree (yellow poplar), Liriodendron tulipifera", leaf="simple", blade="tulip", leader=True,
   src="Wikipedia (Liriodendron tulipifera): ordinary height 24-46 m, often no limbs to 25-30 m in cove forest, pyramidal crown; leaves with 4 lobes "
       "and a square-cut tip. Height 24-34 m: GAME CHOICE (NETN p90 34.1 m)",
   photos="Commons: Liriodendron tulipifera (autumn crown; trunks; leaf and flower)",
   height=(24.0, 34.0), trunk=(12.0, 16.0), trunkR=0.075, limbs=(10, 13), limbAngle=(0.15, 0.40), crown="round", crownW=0.36, crownH=0.52,
   cardsPerLimb=16, card=(1.8, 1.8), barkcol=C(.48, .47, .42), fiss=0.80, leafcol=C(.24, .40, .14), leafcol2=C(.30, .44, .16), leafletL=0.12, petiole=0.6),
 "AmericanBeech": dict(name="American beech, Fagus grandifolia", leaf="simple", leader=True,
   src="Wikipedia (Fagus grandifolia): leaves dark green, simple, sparsely toothed, 6-12 cm, short petiole; bark smooth, light grey. Height 15-25 m: "
       "GAME CHOICE (understory/intermediate tree in NETN)",
   photos="Commons: Fagus grandifolia tree (smooth grey trunk, spreading low limbs; leaves)",
   height=(15.0, 25.0), trunk=(3.5, 6.0), trunkR=0.07, limbs=(11, 15), limbAngle=(0.50, 0.90), crown="round", crownW=0.55, crownH=0.62, limbR=0.55,
   cardsPerLimb=14, card=(1.6, 1.6), barkcol=C(.62, .62, .60), fiss=0.995, leafcol=C(.18, .34, .12), leafcol2=C(.22, .38, .14), leafletL=0.09, leafW=0.28, petiole=0.12),
 "BlackBirch": dict(name="black (sweet) birch, Betula lenta (also stands in for yellow birch)", leaf="simple", bark="birch", leader=True,
   src="Wikipedia (Betula lenta): 15-24 m typical (to 30 m), trunk to 60 cm; leaves ovate, 6-15 cm x 4-8 cm, finely serrate; bark dark, smooth, with "
       "horizontal lenticels. Height 15-24 m: the typical range",
   photos="Commons: Betula lenta tree (bark; catkins and leaves)",
   height=(15.0, 24.0), trunk=(5.0, 8.0), trunkR=0.065, limbs=(10, 13), limbAngle=(0.25, 0.55), crown="round", crownW=0.45, crownH=0.62,
   cardsPerLimb=14, card=(1.6, 1.6), barkcol=C(.26, .21, .19), fiss=0.98, leafcol=C(.20, .36, .14), leafcol2=C(.26, .40, .16), leafletL=0.09, leafW=0.30, petiole=0.2),
 "WildApple": dict(name="wild (feral) apple, Malus sylvestris / M. pumila", leaf="simple",
   src="Wikipedia (Malus sylvestris): to 14 m, trunk 23-45 cm; fruit ~3 cm. Old-field and edge tree in the northeast. Height 5-9 m: GAME CHOICE",
   photos="(no whole-tree photo found on Commons in this search; habit from the text: short trunk, low wide crown)",
   height=(5.0, 9.0), trunk=(1.2, 2.2), trunkR=0.10, limbs=(5, 7), limbAngle=(0.60, 1.00), crown="round", crownW=0.90, crownH=0.65, jog=0.8, limbR=0.6,
   cardsPerLimb=16, card=(1.3, 1.3), barkcol=C(.40, .34, .30), fiss=0.85, leafcol=C(.22, .38, .16), leafcol2=C(.30, .42, .22), leafletL=0.07, leafW=0.32, petiole=0.3),
 "WhitePine": dict(form="conifer", leaf="needles", name="eastern white pine, Pinus strobus",
   src="Wikipedia (Pinus strobus): needles 5-13 cm, bluish-green, in bundles of 5; cones 8-16 cm. Forest form (photos): tall clear trunk, irregular "
       "plumed crown of long, nearly level branches in tiers. Height 22-32 m: GAME CHOICE inside NETN",
   photos="Commons: Pinus strobus tree (three crowns: tiered, irregular, level limbs)",
   height=(22.0, 32.0), trunkR=0.09, base=8.0, whorl=1.0, perWhorl=(3, 5), crownR=0.22, shape=0.55, club=0.0, droop=(-0.12, 0.08),
   card=(1.2, 1.2), cardsPerBranch=(2, 3), barkcol=C(.30, .28, .26), fiss=0.80, leafcol=C(.20, .32, .26), leafcol2=C(.24, .36, .28), needleL=0.03, cover=0.36),
   # needleL 0.03 x the atlas's GAME CHOICE x3 = 9 cm drawn: inside the 5-13 cm needles
 "Hemlock": dict(form="conifer", leaf="needles", name="eastern hemlock, Tsuga canadensis",
   src="Wikipedia (Tsuga canadensis): generally ~31 m; leaves 15-20 mm, flat sprays; shade tolerant. Height 15-26 m: GAME CHOICE (NETN intermediate layer)",
   photos="Commons: Tsuga canadensis tree (dense, soft, broad cone; flat drooping sprays)",
   height=(15.0, 26.0), trunkR=0.09, base=2.0, whorl=0.5, perWhorl=(4, 6), crownR=0.21, shape=1.0, club=0.0, droop=(0.15, 0.35),
   card=(0.9, 1.0), cardsPerBranch=(2, 3), barkcol=C(.36, .26, .22), fiss=0.82, leafcol=C(.14, .28, .14), leafcol2=C(.20, .34, .18), needleL=0.012, cover=0.45),
 "Spicebush": dict(form="shrub", leaf="ovate", name="northern spicebush, Lindera benzoin",
   src="Wikipedia (Lindera benzoin): 2-4 m (6-12 ft); leaves 6-15 x 2-6 cm, oval or broadest beyond the middle; fruit a red drupe ~1 cm",
   photos="Commons: Lindera benzoin shrub (flowers on bare twigs, open multi-stem habit)",
   height=(2.0, 3.6), width=2.4, stems=(6, 10), cards=90, card=(0.55, 0.55), leafLen=0.10, leafWr=0.30, leafcol=C(.24, .40, .16), leafcol2=C(.30, .44, .20),
   cover=0.40, barkcol=C(.36, .30, .24), fiss=0.97, fruit=dict(col=(200, 30, 30), d=0.010, n=(2, 4), cells=(0, 2)), flower=None),
 "WitchHazel": dict(form="shrub", leaf="ovate", name="American witch-hazel, Hamamelis virginiana",
   src="Wikipedia (Hamamelis virginiana): to 6 m (rarely 10), dense cluster of stems; leaves oval 3.7-16.7 x 2.5-13 cm, wavy-toothed. Height 3-6 m",
   photos="Commons: Hamamelis virginiana (multi-stem, spreading zig-zag limbs; leaves)",
   height=(3.0, 6.0), width=4.0, stems=(5, 8), cards=130, card=(0.75, 0.75), leafLen=0.11, leafWr=0.42, leafcol=C(.22, .36, .14), leafcol2=C(.28, .40, .18),
   cover=0.40, barkcol=C(.46, .42, .36), fiss=0.97, fruit=None, flower=None),
 "Blackberry": dict(form="shrub", leaf="ovate", name="Allegheny blackberry, Rubus allegheniensis",
   src="Wikipedia (Rubus allegheniensis): to ~1.5 m, occasionally over 2.4 m, single plants near 2.4 m wide, usually dense thickets",
   photos="Commons: Rubus allegheniensis (thicket; red and black berries; glandular stems)",
   height=(0.9, 1.8), width=2.0, stems=(10, 16), cards=80, card=(0.5, 0.5), leafLen=0.08, leafWr=0.32, leafcol=C(.20, .34, .12), leafcol2=C(.26, .38, .16),
   cover=0.42, barkcol=C(.42, .24, .22), fiss=0.97, fruit=dict(col=(30, 20, 34), d=0.015, n=(2, 4), cells=(0, 2)), flower=None),
 "SensitiveFern": dict(form="fern", name="sensitive fern, Onoclea sensibilis", outline="tri", cut=1, pairs=8, frondW=0.55, pinnaW=0.16, stipe=0.40,
   src="Wikipedia (Onoclea sensibilis): sterile fronds 1-1.3 m with 5-11 pinna pairs (shorter fronds 20-50 cm with 5-8 pairs). Height 0.4-0.8 m: GAME CHOICE",
   photos="Commons: Onoclea sensibilis (broad pale-green fronds, wavy-lobed pinnae; fertile beaded stalks)",
   height=(0.4, 0.8), fronds=(6, 10), spread=(0.25, 0.70), leafcol=C(.30, .46, .18), leafcol2=C(.34, .50, .22), barkcol=C(.40, .42, .26), fiss=0.97),
 "WoodFern": dict(form="fern", name="intermediate wood fern, Dryopteris intermedia", outline="lance", cut=2, pairs=14, frondW=0.42, pinnaW=0.20, stipe=0.25,
   src="Wikipedia (Dryopteris intermedia): 40-90 cm tall, 60-90 cm wide",
   photos="Commons: Dryopteris intermedia (lacy dark-green fronds, finely cut, in a vase)",
   height=(0.45, 0.9), fronds=(8, 12), spread=(0.35, 0.85), leafcol=C(.18, .34, .14), leafcol2=C(.22, .38, .16), barkcol=C(.34, .30, .20), fiss=0.97),
 "ChristmasFern": dict(form="fern", name="Christmas fern, Polystichum acrostichoides", outline="lance", cut=0, pairs=18, frondW=0.22, pinnaW=0.22, stipe=0.20,
   src="Wikipedia (Polystichum acrostichoides): fronds 30-80 cm x 5-12 cm, dark green, leathery; pinnae ~4 cm, oblong to falcate with an ear",
   photos="Commons: Polystichum acrostichoides (dark-green once-pinnate fronds in a vase)",
   height=(0.35, 0.7), fronds=(10, 16), spread=(0.40, 0.95), leafcol=C(.12, .28, .12), leafcol2=C(.16, .32, .14), barkcol=C(.34, .30, .20), fiss=0.97),
 # --- tropical rain forest (v0.46.0). Abundance: BCI 50 ha plot census (sads `bci`, 21,457 trees). Maximum heights: Wright et al. 2010 Ecology 91:3664 data supplement (BCI maximum HEIGHT).
 # Heights run from ~0.6 x the measured maximum up to it (GAME CHOICE spread). Leaf sizes not measured here: GAME CHOICE from photos, marked.
 "Faramea": dict(name="Faramea occidentalis (also stands in for Hirtella triandra)", leaf="simple", leader=True,
   src="Wright et al. 2010 Ecology 91:3664 data supplement (BCI maximum HEIGHT): HEIGHT 15.7 m (Hirtella triandra 22.7). BCI: the most common tree (1717 of 21,457). Leaves glossy, elliptic, ~12 cm: GAME CHOICE",
   photos="(BCI understory treelet: dense small crown of glossy leaves)",
   height=(8.0, 15.7), trunk=(2.5, 4.0), trunkR=0.06, limbs=(8, 11), limbAngle=(0.4, 0.8), crown="round", crownW=0.55, crownH=0.62,
   cardsPerLimb=12, card=(1.4, 1.4), barkcol=C(.46, .42, .36), fiss=0.97, leafcol=C(.10, .26, .08), leafcol2=C(.14, .30, .10), leafletL=0.12, leafW=0.24, petiole=0.1),
 "Trichilia": dict(name="Trichilia tuberculata", leaf="pinnate", leaflets=7, leader=True,
   src="Wright et al. 2010 Ecology 91:3664 data supplement (BCI maximum HEIGHT): HEIGHT 29.3 m. BCI: 1681 trees (7.8 %). Pinnate leaves, leaflets ~8 cm: GAME CHOICE",
   photos="(BCI mid-canopy tree, compound leaves)",
   height=(17.0, 29.3), trunk=(7.0, 11.0), trunkR=0.065, limbs=(9, 12), limbAngle=(0.3, 0.6), crown="round", crownW=0.45, crownH=0.55,
   cardsPerLimb=14, card=(1.6, 1.6), barkcol=C(.50, .46, .40), fiss=0.92, leafcol=C(.12, .28, .08), leafcol2=C(.16, .32, .10), leafletL=0.08),
 "Alseis": dict(name="Alseis blackiana", leaf="simple", leader=True,
   src="Wright et al. 2010 Ecology 91:3664 data supplement (BCI maximum HEIGHT): HEIGHT 28.6 m. BCI: 983 trees (4.6 %). Canopy tree with a straight bole; leaves ~15 cm: GAME CHOICE",
   photos="(BCI canopy tree)",
   height=(17.0, 28.6), trunk=(10.0, 15.0), trunkR=0.06, limbs=(9, 12), limbAngle=(0.25, 0.55), crown="round", crownW=0.38, crownH=0.45,
   cardsPerLimb=14, card=(1.6, 1.6), barkcol=C(.58, .54, .46), fiss=0.95, leafcol=C(.16, .32, .10), leafcol2=C(.20, .36, .12), leafletL=0.14, leafW=0.32, petiole=0.15),
 "Poulsenia": dict(name="Poulsenia armata", leaf="simple", leader=True,
   src="Wright et al. 2010 Ecology 91:3664 data supplement (BCI maximum HEIGHT): HEIGHT 36.2 m. BCI: 755 trees (3.5 %). Large leaves ~25 cm: GAME CHOICE",
   photos="(BCI canopy tree, big leathery leaves)",
   height=(22.0, 36.2), trunk=(12.0, 18.0), trunkR=0.07, limbs=(8, 11), limbAngle=(0.35, 0.7), crown="round", crownW=0.42, crownH=0.45,
   cardsPerLimb=14, card=(1.8, 1.8), barkcol=C(.56, .52, .44), fiss=0.96, leafcol=C(.12, .28, .08), leafcol2=C(.16, .30, .10), leafletL=0.22, leafW=0.30, petiole=0.1),
 "Quararibea": dict(name="Quararibea asterolepis", leaf="simple", leader=True,
   src="Wright et al. 2010 Ecology 91:3664 data supplement (BCI maximum HEIGHT): HEIGHT 33.5 m. BCI: 724 trees (3.4 %). Tiered branches (roster note); leaves ~14 cm: GAME CHOICE",
   photos="Commons: Quararibea asterolepis (canopy)",
   height=(20.0, 33.5), trunk=(9.0, 14.0), trunkR=0.065, limbs=(10, 13), limbAngle=(0.5, 0.85), crown="round", crownW=0.48, crownH=0.55,
   cardsPerLimb=13, card=(1.6, 1.6), barkcol=C(.52, .48, .42), fiss=0.95, leafcol=C(.14, .30, .10), leafcol2=C(.18, .34, .12), leafletL=0.13, leafW=0.30, petiole=0.2),
 "Gustavia": dict(name="Gustavia superba", leaf="simple", tipCluster=True,
   src="Wikipedia (Gustavia superba): trunk around 5-10 m with a rosette of very large leaves radiating from the top (like palms), leaves up to 1.28 m "
       "long by less than 30 cm wide. Wright et al. 2010 Ecology 91:3664 data supplement (BCI maximum HEIGHT): HEIGHT 20.6 m. BCI: 644 trees (3.0 %)",
   photos="Commons: Gustavia superba (leaf rosettes at branch tips; pink flowers)",
   height=(6.0, 12.0), trunk=(3.5, 7.0), trunkR=0.07, limbs=(3, 5), limbAngle=(0.3, 0.7), crown="round", crownW=0.55, crownH=0.40,
   cardsPerLimb=8, card=(2.4, 2.4), cover=0.35, barkcol=C(.42, .38, .32), fiss=0.96, leafcol=C(.12, .30, .08), leafcol2=C(.16, .34, .10), leafletL=0.85, leafW=0.13, petiole=0.05),
 "Virola": dict(name="Virola sebifera (and V. surinamensis)", leaf="simple", leader=True,
   src="Wikipedia (Virola sebifera): tall, thin tree 5-30 m, leaves simple to 30 cm. Wright et al. 2010 Ecology 91:3664 data supplement (BCI maximum HEIGHT): HEIGHT 30.5 m (V. surinamensis 37.3). BCI: 806 trees (3.8 %). "
       "Whorled horizontal branches (roster note)",
   photos="(BCI mid-canopy tree, whorled level branches)",
   height=(18.0, 32.0), trunk=(8.0, 13.0), trunkR=0.06, limbs=(10, 14), limbAngle=(0.5, 0.9), crown="round", crownW=0.40, crownH=0.55,
   cardsPerLimb=12, card=(1.6, 1.6), barkcol=C(.44, .38, .32), fiss=0.95, leafcol=C(.14, .30, .10), leafcol2=C(.20, .34, .14), leafletL=0.20, leafW=0.26, petiole=0.1),
 "Inga": dict(name="Inga (I. marginata, I. cocleensis, I. goldmanii ...)", leaf="pinnate", leaflets=5, leader=True,
   src="Wright et al. 2010 Ecology 91:3664 data supplement (BCI maximum HEIGHT): Inga marginata HEIGHT 24.3 m. BCI: Inga 443 trees (2.1 %), 6 species. Pinnate leaves, few large leaflets ~12 cm: GAME CHOICE",
   photos="(Inga: spreading crown of pinnate leaves)",
   height=(12.0, 24.3), trunk=(4.0, 7.0), trunkR=0.065, limbs=(8, 11), limbAngle=(0.6, 1.0), crown="round", crownW=0.65, crownH=0.50, jog=0.7,
   cardsPerLimb=13, card=(1.6, 1.6), barkcol=C(.52, .48, .42), fiss=0.95, leafcol=C(.14, .32, .10), leafcol2=C(.20, .36, .12), leafletL=0.12),
 "Cecropia": dict(name="Cecropia insignis (and C. obtusifolia)", leaf="digitate", leaflets=9, tipCluster=True,
   src="Wikipedia (Cecropia): large circular palmately lobed leaves, ~30-40 cm, 7-11 lobes; most 5-15 m, some much taller. Wright et al. 2010 Ecology 91:3664 data supplement (BCI maximum HEIGHT): C. insignis HEIGHT 30.6 m. "
       "BCI: 289 trees (1.3 %). Photos: few candelabra branches, leaves clustered at the tips, pale undersides",
   photos="Commons: Cecropia tree (candelabra crown, silvery leaf clusters)",
   height=(12.0, 25.0), trunk=(7.0, 12.0), trunkR=0.05, limbs=(4, 6), limbAngle=(0.4, 0.7), crown="round", crownW=0.40, crownH=0.35, limbR=0.55,
   cardsPerLimb=8, card=(2.0, 2.0), cover=0.35, fan=0.62, taper=0.08, leafW=0.16, barkcol=C(.66, .66, .60), fiss=0.98, leafcol=C(.24, .40, .18), leafcol2=C(.62, .66, .58), leafletL=0.20),
 "Alchornea": dict(name="Alchornea costaricensis", leaf="simple", leader=True,
   src="Wright et al. 2010 Ecology 91:3664 data supplement (BCI maximum HEIGHT): HEIGHT 19.2 m. BCI: 157 trees (0.7 %). Leaves ~12 cm: GAME CHOICE",
   photos="(BCI mid-story tree)",
   height=(11.0, 19.2), trunk=(4.0, 7.0), trunkR=0.06, limbs=(8, 10), limbAngle=(0.4, 0.8), crown="round", crownW=0.50, crownH=0.55,
   cardsPerLimb=12, card=(1.5, 1.5), barkcol=C(.50, .46, .40), fiss=0.95, leafcol=C(.16, .32, .10), leafcol2=C(.22, .38, .14), leafletL=0.12, leafW=0.32, petiole=0.3),
 "Ceiba": dict(name="kapok, Ceiba pentandra (emergent)", leaf="digitate", leaflets=7, bottle=False,
   src="Wikipedia (Ceiba pentandra): up to 60 m tall with large plank buttresses; 4-6 major branches up to 1.8 m thick form a wide crown. BCI: 39 trees. "
       "Height 40-55 m: GAME CHOICE; umbrella crown above the canopy (photos)",
   photos="Commons: Ceiba pentandra tree (buttresses; wide flat crown)",
   height=(40.0, 55.0), trunk=(26.0, 34.0), trunkR=0.11, limbs=(5, 7), limbAngle=(0.7, 1.1), crownR_ratio=0.75, crownThick=4.5, limbR=0.55, jog=0.8,
   cardsPerLimb=40, card=(2.2, 2.2), cover=0.45, fan=0.45, taper=0.1, leafW=0.18, barkcol=C(.58, .58, .54), fiss=0.97, leafcol=C(.18, .36, .12), leafcol2=C(.24, .40, .16), leafletL=0.13),
 "Anacardium": dict(name="espave, Anacardium excelsum (emergent)", leaf="simple", leader=True,
   src="Wikipedia (Anacardium excelsum): up to 48 m, straight rose-hued trunk to 3 m diameter; leaves simple, oval, 15-30 x 5-12 cm. BCI: 22 trees. Height 30-45 m: GAME CHOICE",
   photos="(emergent riverbank tree, broad dense crown)",
   height=(30.0, 45.0), trunk=(15.0, 22.0), trunkR=0.09, limbs=(9, 12), limbAngle=(0.6, 1.0), crown="round", crownW=0.50, crownH=0.42, limbR=0.65,
   cardsPerLimb=16, card=(2.0, 2.0), barkcol=C(.56, .44, .40), fiss=0.88, leafcol=C(.14, .32, .10), leafcol2=C(.20, .36, .12), leafletL=0.22, leafW=0.24, petiole=0.1),
 "Oenocarpus": dict(form="palm", name="Oenocarpus mapora (clustering palm)", bark="rings", outline="lance", cut=0, pairs=40, frondW=0.42, pinnaW=0.07, stipe=0.12,
   src="Monaco Nature Encyclopedia (Oenocarpus mapora): clumps of up to 12 stems, to ~15 m, 4-15 cm diameter; pinnate leaves 2-3 m, 40-80 pinnae a side to "
       "~80 cm x 4-5 cm. BCI: 788 trees (3.7 %)",
   photos="Commons: Oenocarpus mapora (clumps of pale mottled stems; arching fronds with drooping pinnae)",
   height=(8.0, 15.0), stems=(4, 8), clump=1.0, trunkR=0.06, fronds=(8, 11), frondL=2.8, tilt=(0.3, 1.2), arch=0.5,
   barkcol=C(.62, .60, .54), fiss=0.98, leafcol=C(.16, .34, .12), leafcol2=C(.22, .38, .14)),
 "Socratea": dict(form="palm", name="walking palm, Socratea exorrhiza", bark="rings", outline="lance", cut=0, pairs=24, frondW=0.55, pinnaW=0.18, stipe=0.15,
   src="Wikipedia (Socratea exorrhiza): to 25 m, typically 15-20 m, stem diameter ~12 cm; thick stilt roots 8-10 cm. BCI: 346 trees (1.6 %). "
       "Stilt cone ~1.5 m (photos): GAME CHOICE",
   photos="Commons: Socratea exorrhiza (stilt-root cone, ringed grey-green stem, few broad fronds)",
   height=(15.0, 20.0), stems=(1, 1), trunkR=0.065, stilt=(10, 1.6, 0.8), fronds=(6, 8), frondL=3.2, tilt=(0.2, 1.0), arch=0.35,
   barkcol=C(.58, .60, .52), fiss=0.99, leafcol=C(.16, .34, .12), leafcol2=C(.22, .38, .14)),
 "Astrocaryum": dict(form="palm", name="Astrocaryum standleyanum (spiny palm)", bark="spines", outline="lance", cut=0, pairs=45, frondW=0.40, pinnaW=0.07, stipe=0.10,
   src="Wikipedia (Astrocaryum standleyanum): 15-20 m; pinnate fronds up to 4 m. BCI: 201 trees (0.9 %). Black spines in rings on the trunk (photos)",
   photos="Commons: Astrocaryum standleyanum (spiny trunk)",
   height=(12.0, 20.0), stems=(1, 1), trunkR=0.11, fronds=(10, 14), frondL=3.8, tilt=(0.3, 1.2), arch=0.45,
   barkcol=C(.44, .40, .34), fiss=0.97, leafcol=C(.14, .32, .12), leafcol2=C(.20, .36, .14)),
 "Attalea": dict(form="palm", name="wine palm, Attalea butyracea", bark="rings", outline="lance", cut=0, pairs=60, frondW=0.30, pinnaW=0.06, stipe=0.08,
   src="Useful Tropical Plants (Attalea butyracea): single trunk 8-20 m (typically 15 m), to 50 cm diameter, often covered in persistent leaf bases; "
       "15-35 leaves, up to 6 m long and 80 cm wide. BCI: 33 trees",
   photos="Commons: Attalea butyracea (huge erect-arching fronds; trunk with leaf bases)",
   height=(8.0, 16.0), stems=(1, 1), trunkR=0.24, fronds=(20, 28), frondL=6.0, tilt=(0.15, 1.0), arch=0.35,
   barkcol=C(.42, .36, .28), fiss=0.80, leafcol=C(.18, .36, .14), leafcol2=C(.24, .40, .16)),
 "Psychotria": dict(form="shrub", leaf="ovate", name="Psychotria (P. marginata and kin), rainforest understory shrub",
   src="Wikipedia (Psychotria): coffee family, >1,600 species, small understorey trees in tropical forests. Form from Commons photos (glossy elliptic leaves, red "
       "and black berries). Height 1-3 m: GAME CHOICE. Stands in for the understory shrubs the BCI tree census (stems >= 1 cm dbh, sads `bci` >= 10 cm) leaves out",
   photos="Commons: Psychotria marginata (leaves, fruit)",
   height=(1.0, 3.0), width=1.6, stems=(4, 7), cards=70, card=(0.5, 0.5), leafLen=0.14, leafWr=0.32, leafcol=C(.10, .28, .08), leafcol2=C(.14, .32, .10),
   cover=0.42, barkcol=C(.40, .36, .30), fiss=0.97, fruit=dict(col=(180, 30, 40), d=0.009, n=(3, 6), cells=(0, 2)), flower=None),
 "Piper": dict(form="shrub", leaf="ovate", name="Piper (pepper shrubs), rainforest understory",
   src="Wikipedia (Piper): ~1,000-2,000 species of shrubs, herbs and lianas, many dominant in their native habitats. Large ovate leaves, jointed stems: "
       "GAME CHOICE sizes from herbarium photos (Commons). Height 1-3 m: GAME CHOICE",
   photos="Commons: Piper aequale (herbarium sheets)",
   height=(1.0, 3.0), width=1.8, stems=(3, 6), cards=60, card=(0.55, 0.55), leafLen=0.18, leafWr=0.48, leafcol=C(.14, .32, .10), leafcol2=C(.18, .36, .12),
   cover=0.40, barkcol=C(.34, .40, .24), fiss=0.97, fruit=None, flower=None),
 "PalmSeedling": dict(form="fern", name="young palms of the forest floor (Oenocarpus, Astrocaryum, Attalea seedlings)", outline="lance", cut=0, pairs=10, frondW=0.45, pinnaW=0.12, stipe=0.30,
   src="GAME CHOICE: palm seedlings and juveniles carpet BCI's floor where the palms are common (the census counts only stems >= 10 cm); size 0.5-1.4 m",
   photos="(forest-floor palms)",
   height=(0.5, 1.4), fronds=(4, 7), spread=(0.2, 0.8), leafcol=C(.14, .32, .12), leafcol2=C(.18, .36, .14), barkcol=C(.30, .32, .20), fiss=0.97),
 "TropicalFern": dict(form="fern", name="Danaea-type terrestrial fern", outline="lance", cut=0, pairs=9, frondW=0.30, pinnaW=0.20, stipe=0.35,
   src="Wikipedia (Danaea): small to intermediately large ferns, usually once-pinnate leaves with opposite pinnae. Size 0.3-0.8 m: GAME CHOICE",
   photos="(neotropical terrestrial fern)",
   height=(0.3, 0.8), fronds=(5, 9), spread=(0.3, 0.9), leafcol=C(.12, .30, .10), leafcol2=C(.16, .34, .12), barkcol=C(.28, .24, .18), fiss=0.97),
 "Cannabis": dict(form="herbcone", leaf="digitate", name="cannabis (feral hemp / 'ditch weed'), Cannabis sativa",
   src="Wikipedia (Cannabis): leaves palmately compound (digitate), serrate leaflets, usually 7 or 9 (to ~13), fewer toward the top; C. sativa tall and "
       "laxly branched with narrow leaflets. Feral cannabis: wild-growing, descended from fiber hemp, a roadside weed throughout the Midwest (USDA 1914). "
       "Form from David's reference photo (2026-11-03): one green central stalk, a cone of ascending side branches, 7-leaflet fans on long petioles, "
       "pale bud clusters at the tips, bright green. Height 1.3-2.4 m: GAME CHOICE",
   photos="David's reference photo (potted plant, 2026-11-03)",
   height=(1.3, 2.4), trunkR=0.11, base=0.25, whorl=0.14, perWhorl=(2, 3), crownR=0.42, shape=1.0, club=0.0, droop=(-0.40, -0.12),
   card=(0.50, 0.55), cardsPerBranch=(3, 4), barkcol=C(.36, .46, .22), fiss=0.99, leafcol=C(.30, .52, .16), leafcol2=C(.36, .56, .20),
   leaflets=7, leafletL=0.12, leafW=0.06, fan=0.36, taper=0.07, petiole=1.0, serrate=True, cover=0.30, perNode=(1, 2), buds=dict(col=(178, 204, 112), d=0.14)),
 "Dandelion": dict(form="shrub", leaf="ovate", name="common dandelion, Taraxacum officinale",
   src="Wikipedia (Taraxacum officinale): flower stems 5-40 cm; leaves 5-45 x 1-10 cm, oblanceolate; heads 14-25 mm (yellow). Rosette form",
   photos="(from the text: a flat rosette, yellow heads on hollow stalks)",
   height=(0.08, 0.20), width=0.28, stems=(3, 5), cards=9, card=(0.16, 0.16), leafLen=0.10, leafWr=0.16, leafcol=C(.22, .40, .14), leafcol2=C(.28, .44, .18),
   cover=0.30, barkcol=C(.40, .46, .30), fiss=0.97, fruit=None, flower=dict(col=(250, 210, 30), centre=(240, 180, 20), d=0.035, n=(1, 2), cells=(0, 1, 2))),
 "Buttercup": dict(form="shrub", leaf="lobed", name="tall buttercup, Ranunculus acris",
   src="Wikipedia (Ranunculus acris): 30-100 cm; glossy yellow flowers about 25 mm across",
   photos="(from the text: branched upright stems, deeply lobed leaves, glossy yellow flowers)",
   height=(0.35, 0.7), width=0.35, stems=(4, 7), cards=18, card=(0.25, 0.25), leafLen=0.06, cover=0.28, leafcol=C(.20, .38, .14), leafcol2=C(.26, .42, .18),
   barkcol=C(.30, .44, .20), fiss=0.97, fruit=None, flower=dict(col=(252, 220, 40), centre=(230, 190, 30), d=0.025, n=(1, 2), cells=(0, 1, 2))),
 "CurlyDock": dict(form="shrub", leaf="ovate", name="curly dock, Rumex crispus",
   src="Wikipedia (Rumex crispus): to ~1.5 m; smooth leaves from a basal rosette with waved or curled edges, 14-24 cm; rusty-brown seed spikes",
   photos="(from the text: rosette of long wavy leaves, tall stems of rusty seeds)",
   height=(0.6, 1.2), width=0.5, stems=(3, 5), cards=22, card=(0.30, 0.30), leafLen=0.20, leafWr=0.18, leafcol=C(.24, .38, .14), leafcol2=C(.30, .40, .18),
   cover=0.30, barkcol=C(.46, .30, .20), fiss=0.97, fruit=dict(col=(120, 60, 30), d=0.008, n=(4, 6), cells=(0, 1)), flower=None),

 # --- temperate rain forest (v0.47.0). Composition, heights and trunk sizes measured from NPS NCCN 2005-2018 (OLYM.1 + LEWI plots, 2018,
 # research/tree_roster.md, tools/nccn_trees.js); trunk moss abundance median 90 %. Photos: Commons (tools/commons_grid.js, 2026-11-03).
 "SitkaSpruce": dict(form="conifer", leaf="needles", name="Sitka spruce, Picea sitchensis",
   src="Wikipedia (Picea sitchensis): bark thin and scaly, flaking in plates 5-20 cm; crown broad conic when young, cylindric in old trees, which may "
       "have no branches below 30-40 m. NCCN live heights p10 16.2 / median 50.4 / p90 74.5 m, DBH median 105 cm. Height 20-70 m: GAME CHOICE inside p10-p90",
   photos="Commons: Picea sitchensis tree / old growth (massive grey trunks, moss, buttressed feet, crown high up, short level branches)",
   height=(20.0, 70.0), trunkR=0.105, baseF=0.40, whorl=1.2, perWhorl=(5, 7), crownR=0.17, shape=0.45, club=0.0, droop=(0.05, 0.30), flare=1.6,
   card=(1.8, 2.0), cardsPerBranch=(3, 4), barkcol=C(.44, .38, .32), fiss=0.92, moss=0.55, leafcol=C(.16, .28, .20), leafcol2=C(.22, .34, .24), needleL=0.02),
 "WesternHemlock": dict(form="conifer", leaf="needles", name="western hemlock, Tsuga heterophylla",
   src="Wikipedia (Tsuga heterophylla): 50-70 m; neat broad conic crown when young with a strongly drooping leader, cylindrical in old trees; "
       "leaves 5-25 mm, flat. NCCN live heights p10 8.6 / median 39 / p90 52.4 m, DBH median 46 cm. Height 12-52 m: GAME CHOICE inside p10-p90",
   photos="Commons: Tsuga heterophylla tree (soft feathery cone, drooping leader and branch tips)",
   height=(12.0, 52.0), trunkR=0.06, baseF=0.30, whorl=0.9, perWhorl=(5, 7), crownR=0.22, shape=0.8, club=0.0, droop=(0.20, 0.45), nod=0.9,
   card=(1.3, 1.5), cardsPerBranch=(3, 4), barkcol=C(.38, .28, .24), fiss=0.84, moss=0.6, leafcol=C(.14, .30, .13), leafcol2=C(.20, .36, .16), needleL=0.015),
 "WesternRedcedar": dict(form="conifer", leaf="needles", scales=True, name="western redcedar, Thuja plicata",
   src="Wikipedia (Thuja plicata): 45-70 m, trunk 2.4-7 m; scale leaves 1-4 mm in flat sprays. NCCN live heights p10 26.4 / median 42.7 / p90 53.2 m, "
       "DBH median 104 cm. Height 26-53 m: GAME CHOICE inside p10-p90",
   photos="Commons: Thuja plicata tree (dense cone of drooping branches with upturned flat sprays; flared, fluted reddish fibrous foot)",
   height=(26.0, 53.0), trunkR=0.12, baseF=0.12, whorl=0.9, perWhorl=(4, 6), crownR=0.19, shape=0.85, club=0.0, droop=(0.45, 0.70), flare=1.8,
   card=(1.4, 1.6), cardsPerBranch=(2, 3), barkcol=C(.46, .32, .26), fiss=0.70, moss=0.5, leafcol=C(.20, .36, .14), leafcol2=C(.26, .40, .16), needleL=0.006),
 "DouglasFir": dict(form="conifer", leaf="needles", name="coast Douglas-fir, Pseudotsuga menziesii",
   src="Wikipedia (Pseudotsuga menziesii): 20-100 m; needles 1.5-4 cm all round the shoot; trees in dense forest lose their lower branches. "
       "NCCN live heights p10 70.1 / median 76.7 / p90 80.4 m, DBH median 148 cm (all old-growth emergents). Height 60-80 m: GAME CHOICE inside the range",
   photos="Commons: Pseudotsuga menziesii old growth (very thick, deeply furrowed dark bark; long clear bole; small irregular crown at the top)",
   height=(60.0, 80.0), trunkR=0.096, baseF=0.55, whorl=1.6, perWhorl=(3, 5), crownR=0.11, shape=0.45, club=0.0, droop=(0.0, 0.20),
   card=(1.8, 2.0), cardsPerBranch=(2, 3), barkcol=C(.30, .24, .20), fiss=0.60, moss=0.45, leafcol=C(.16, .30, .16), leafcol2=C(.22, .34, .20), needleL=0.025),
 "SilverFir": dict(form="conifer", leaf="needles", name="Pacific silver fir, Abies amabilis",
   src="Wikipedia (Abies amabilis): 30-50 m; needles 1-4.5 cm, dark green with white bands below. NCCN live heights median 11, p90 24.3 m (n 356, "
       "mostly understory trees). Height 12-30 m: GAME CHOICE",
   photos="Commons: Abies amabilis tree (narrow dense dark spire, level branches, smooth grey bark)",
   height=(12.0, 30.0), trunkR=0.07, baseF=0.20, whorl=0.6, perWhorl=(4, 6), crownR=0.14, shape=1.0, club=0.0, droop=(-0.05, 0.15),
   card=(1.0, 1.2), cardsPerBranch=(2, 3), barkcol=C(.52, .52, .50), fiss=0.97, moss=0.45, leafcol=C(.10, .24, .12), leafcol2=C(.14, .28, .15), needleL=0.025),
 "BigleafMaple": dict(name="bigleaf maple, Acer macrophyllum", leaf="simple", blade="palmate5", drape=(10, 2.6),
   src="Wikipedia (Acer macrophyllum): up to 48 m, commonly 15-20 m; leaves 15-30 cm across, five deeply cut palmate lobes. NCCN DBH median 87 cm. "
       "Height 15-24 m: GAME CHOICE",
   photos="Commons: Acer macrophyllum moss (crooked spreading limbs thick with yellow-green moss and hanging club moss; Hall of Mosses)",
   height=(15.0, 24.0), trunk=(3.0, 6.0), trunkR=0.15, limbs=(5, 7), limbAngle=(0.35, 0.65), crown="round", crownW=0.90, crownH=0.50, jog=0.6, limbR=0.7,
   cardsPerLimb=16, card=(2.0, 2.0), barkcol=C(.40, .36, .30), fiss=0.85, moss=0.9, leafcol=C(.24, .40, .14), leafcol2=C(.30, .44, .16), leafletL=0.22, petiole=0.6),
 "RedAlder": dict(name="red alder, Alnus rubra", leaf="simple", leader=True, serrate=True,
   src="Wikipedia (Alnus rubra): 20-30 m, trunk 25-50 cm; leaves ovate 7-15 cm, bluntly serrate, margin rolled under. NCCN DBH median 36 cm. "
       "Height 18-28 m: GAME CHOICE",
   photos="Commons: Alnus rubra tree (smooth pale grey-white blotched bark, straight trunk, ovate toothed leaves, red catkins)",
   height=(18.0, 28.0), trunk=(6.0, 10.0), trunkR=0.056, limbs=(8, 11), limbAngle=(0.30, 0.60), crown="round", crownW=0.50, crownH=0.62,
   cardsPerLimb=18, card=(1.6, 1.6), barkcol=C(.70, .70, .66), fiss=0.98, moss=0.3, leafcol=C(.20, .36, .12), leafcol2=C(.26, .40, .16), leafletL=0.11, leafW=0.36, petiole=0.2),
 "Cascara": dict(name="cascara, Frangula purshiana", leaf="simple", leader=True,
   src="Wikipedia (Frangula purshiana): large shrub or small tree 4.5-12 m, trunk 20-50 cm; leaves oval 5-15 x 2-5 cm with 10-12 vein pairs. "
       "NCCN live heights p10 3.5 / median 8.2 / p90 11.3 m. Height 4.5-11 m",
   photos="Commons: Frangula purshiana (few photos: a small tree, smooth grey bark, glossy elliptic leaves with parallel veins)",
   height=(4.5, 11.0), trunk=(1.5, 3.0), trunkR=0.045, limbs=(4, 6), limbAngle=(0.30, 0.70), crown="round", crownW=0.55, crownH=0.60,
   cardsPerLimb=12, card=(1.2, 1.2), barkcol=C(.50, .46, .42), fiss=0.97, moss=0.5, leafcol=C(.18, .36, .12), leafcol2=C(.24, .40, .16), leafletL=0.10, leafW=0.25, petiole=0.1),
 "VineMaple": dict(form="shrub", leaf="lobed", name="vine maple, Acer circinatum",
   src="Wikipedia (Acer circinatum): most commonly 5-8 m, a spray of slender stems 3-10 cm; leaves 3-14 cm, coarsely toothed, palmately lobed. "
       "Height 3-7 m: GAME CHOICE (under the conifers it sprawls)",
   photos="Commons: Acer circinatum (round many-lobed leaves, red-tinged; sprawling stems)",
   height=(3.0, 7.0), width=5.0, stems=(5, 9), cards=140, card=(0.9, 0.9), leafLen=0.09, leafcol=C(.26, .42, .14), leafcol2=C(.32, .46, .16),
   cover=0.40, barkcol=C(.36, .42, .24), fiss=0.97, moss=0.4, fruit=None, flower=None),
 "Salmonberry": dict(form="shrub", leaf="ovate", name="salmonberry, Rubus spectabilis",
   src="Wikipedia (Rubus spectabilis): 1-4 m; flowers 2-3 cm, pinkish-purple; fruit 1.5-2 cm, yellow to dark red. WA DNR PISI/OXOR constancy 88 %. Height 1.2-3 m: GAME CHOICE",
   photos="Commons: Rubus spectabilis (trifoliate toothed leaves, magenta flowers, orange-red berries)",
   height=(1.2, 3.0), width=2.2, stems=(8, 14), cards=90, card=(0.55, 0.55), leafLen=0.08, leafWr=0.38, leafcol=C(.24, .40, .14), leafcol2=C(.30, .44, .18),
   cover=0.40, barkcol=C(.50, .40, .30), fiss=0.97, fruit=dict(col=(236, 120, 40), d=0.017, n=(2, 4), cells=(0, 1)), flower=dict(col=(214, 60, 140), centre=(230, 190, 60), d=0.025, n=(1, 3), cells=(2, 3))),
 "RedHuckleberry": dict(form="shrub", leaf="ovate", name="red huckleberry, Vaccinium parvifolium",
   src="Wikipedia (Vaccinium parvifolium): leaves 9-30 x 4-16 mm, entire; berry red to orange 6-10 mm. WA DNR PISI/OXOR constancy 88 %. Height 1-3 m: GAME CHOICE",
   photos="Commons: Vaccinium parvifolium (airy shrub of bright green angled stems, tiny oval leaves, red berries; often on stumps)",
   height=(1.0, 3.0), width=1.6, stems=(6, 10), cards=80, card=(0.45, 0.45), leafLen=0.02, leafWr=0.40, leafcol=C(.26, .46, .16), leafcol2=C(.32, .50, .20),
   cover=0.30, barkcol=C(.30, .46, .18), fiss=0.97, fruit=dict(col=(210, 50, 40), d=0.008, n=(3, 6), cells=(0, 1, 2)), flower=None),
 "SwordFern": dict(form="fern", name="western sword fern, Polystichum munitum", outline="lance", cut=0, pairs=30, frondW=0.32, pinnaW=0.18, stipe=0.18,
   src="Wikipedia (Polystichum munitum): dark green fronds 50-180 cm in a tight clump spreading radially; pinnae 1-15 cm with an upward lobe at the base. "
       "WA DNR PISI/OXOR constancy 100 %. Height 0.6-1.2 m: GAME CHOICE inside the range",
   photos="Commons: Polystichum munitum (dense vase of long dark glossy fronds; sword fern carpets under spruce)",
   height=(0.6, 1.2), fronds=(14, 22), spread=(0.5, 1.1), leafcol=C(.12, .28, .10), leafcol2=C(.16, .32, .12), barkcol=C(.30, .28, .18), fiss=0.97),
 "DeerFern": dict(form="fern", name="deer fern, Blechnum spicant", outline="lance", cut=0, pairs=35, frondW=0.20, pinnaW=0.30, stipe=0.10,
   src="Wikipedia (Blechnum spicant): evergreen, to 0.5 m; sterile leaflets 5-8 mm wide in a flat rosette, fertile fronds erect and narrow. "
       "WA DNR PISI/OXOR constancy 100 %. Height 0.25-0.5 m",
   photos="Commons: Blechnum spicant (flat rosette of comb-like fronds, a few upright fertile fronds)",
   height=(0.25, 0.5), fronds=(10, 16), spread=(0.9, 1.3), leafcol=C(.16, .32, .12), leafcol2=C(.20, .36, .14), barkcol=C(.30, .26, .18), fiss=0.97),
 "OregonOxalis": dict(form="shrub", leaf="clover", name="Oregon oxalis (redwood sorrel), Oxalis oregana",
   src="Wikipedia (Oxalis oregana): flowering stems 5-15 cm; three heart-shaped leaflets 1-4.5 cm on 5-20 cm stalks; flowers 2.4-4 cm, white to pink. "
       "WA DNR PISI/OXOR constancy 100 %",
   photos="Commons: Oxalis oregana (a carpet of shamrock leaves, white flowers with pink veins)",
   height=(0.06, 0.15), width=0.35, stems=(3, 5), cards=14, card=(0.18, 0.18), leafLen=0.05, leafcol=C(.24, .42, .16), leafcol2=C(.28, .46, .18),
   cover=0.45, barkcol=C(.40, .30, .26), fiss=0.97, fruit=None, flower=dict(col=(250, 240, 245), centre=(240, 220, 150), d=0.03, n=(1, 2), cells=(0,))),
 "Kinnikinnick": dict(form="shrub", leaf="ovate", name="kinnikinnick (bearberry), Arctostaphylos uva-ursi",
   src="Wikipedia (Arctostaphylos uva-ursi): rarely taller than 15 cm; leaves about 4 x 1 cm, shiny, thick; fruit 6-13 mm, red. Height 0.06-0.15 m",
   photos="Commons: Arctostaphylos uva-ursi (dense mat of small glossy dark leaves, red berries, pink-white bells)",
   height=(0.06, 0.15), width=0.6, stems=(6, 10), cards=20, card=(0.2, 0.2), leafLen=0.03, leafWr=0.40, leafcol=C(.18, .34, .12), leafcol2=C(.22, .38, .14),
   cover=0.50, barkcol=C(.46, .28, .20), fiss=0.97, fruit=dict(col=(200, 30, 30), d=0.009, n=(2, 4), cells=(0, 1)), flower=None),

 # --- chaparral (v0.48.0). Composition measured from the NPS Vegetation Mapping Inventory plots of Santa Monica Mountains NRA (IRMA 2312924;
 # 1062 chaparral plot events; tools/samo_chaparral.js; research/tree_roster.md). Heights from Wikipedia ranges (GAME CHOICE inside them).
 # Most chaparral "trees" are tall evergreen shrubs: the shrub form (many stems, a dome of sprig cards), cut like trees in the game.
 "Chamise": dict(form="shrub", leaf="ovate", name="chamise, Adenostoma fasciculatum",
   src="Wikipedia (Adenostoma fasciculatum): usually under 4 m, long arching stems, brown-grey bark; needle-like linear leaves 5-10 mm in clusters; "
       "flower plumes to 17 cm. SAMO: most cover of all chaparral species (6.2), constancy 55 %. Height 1-3 m: GAME CHOICE",
   photos="Commons: Adenostoma fasciculatum (dense grey-green rounded shrubs, arching stems, white flower plumes)",
   height=(1.0, 3.0), width=2.4, stems=(10, 16), cards=110, card=(0.5, 0.5), leafLen=0.009, leafWr=0.16, leafcol=C(.24, .32, .18), leafcol2=C(.30, .36, .22),
   cover=0.45, barkcol=C(.40, .34, .28), fiss=0.95, fruit=None, flower=dict(col=(240, 236, 220), centre=(230, 220, 190), d=0.012, n=(6, 12), cells=(0, 1))),
 "BigpodCeanothus": dict(form="shrub", leaf="ovate", name="bigpod ceanothus, Ceanothus megacarpus (also stands in for C. crassifolius)",
   src="Wikipedia (Ceanothus megacarpus): may exceed 3 m, thick oval to nearly oblong evergreen leaves; white flower clusters. SAMO mean cover 5.5 "
       "(+1.2 hoaryleaf ceanothus). Height 1.8-3.5 m: GAME CHOICE",
   photos="Commons: Ceanothus megacarpus (dense dark shrub, small leathery leaves, white clusters)",
   height=(1.8, 3.5), width=2.8, stems=(8, 12), cards=130, card=(0.55, 0.55), leafLen=0.022, leafWr=0.40, leafcol=C(.16, .30, .12), leafcol2=C(.22, .34, .16),
   cover=0.45, barkcol=C(.46, .42, .38), fiss=0.97, fruit=None, flower=dict(col=(246, 246, 240), centre=(236, 236, 224), d=0.02, n=(3, 6), cells=(0, 1, 2))),
 "GreenbarkCeanothus": dict(form="shrub", leaf="ovate", name="greenbark ceanothus, Ceanothus spinosus (also stands in for C. oliganthus)",
   src="Wikipedia (Ceanothus spinosus): large tree-like shrub to about 6 m; olive-green bark; pale blue to white flower clusters. SAMO mean cover 4.1 "
       "(+1.3 hairy ceanothus). Height 2.5-5 m: GAME CHOICE",
   photos="Commons: Ceanothus spinosus (tall open shrub, green stems, pale blue-white flower clusters)",
   height=(2.5, 5.0), width=3.6, stems=(6, 10), cards=150, card=(0.7, 0.7), leafLen=0.03, leafWr=0.38, leafcol=C(.22, .38, .16), leafcol2=C(.28, .42, .18),
   cover=0.42, barkcol=C(.36, .44, .30), fiss=0.98, fruit=None, flower=dict(col=(214, 224, 246), centre=(236, 236, 246), d=0.022, n=(3, 6), cells=(0, 1, 2))),
 "LaurelSumac": dict(form="shrub", leaf="ovate", name="laurel sumac, Malosma laurina",
   src="Wikipedia (Malosma laurina): large rounded evergreen shrub 3-5 m; leaves lance-shaped to 10 cm, folded like a taco; red stems; lilac-like "
       "white panicles 7-15 cm. SAMO mean cover 2.3, constancy 52 %. Height 2.5-5 m: GAME CHOICE",
   photos="Commons: Malosma laurina (rounded dome, red twigs, folded leaves, cream flower panicles)",
   height=(2.5, 5.0), width=4.5, stems=(8, 12), cards=160, card=(0.8, 0.8), leafLen=0.09, leafWr=0.26, leafcol=C(.24, .40, .14), leafcol2=C(.30, .44, .16),
   cover=0.45, barkcol=C(.55, .26, .20), fiss=0.98, fruit=None, flower=dict(col=(244, 238, 214), centre=(236, 226, 196), d=0.02, n=(4, 8), cells=(0, 1))),
 "ScrubOak": dict(form="shrub", leaf="ovate", name="California scrub oak, Quercus berberidifolia",
   src="Wikipedia (Quercus berberidifolia): 1-2 m, rarely 4 m; leaves 1.4-3 cm, sharply toothed, dull green, leathery; acorns 1-3 cm. SAMO mean cover 2.1. "
       "Height 1-2.5 m: GAME CHOICE",
   photos="Commons: Quercus berberidifolia (dense tangled shrub, small holly-like leaves, acorns)",
   height=(1.0, 2.5), width=2.2, stems=(10, 14), cards=110, card=(0.45, 0.45), leafLen=0.022, leafWr=0.42, leafcol=C(.26, .34, .18), leafcol2=C(.30, .38, .20),
   cover=0.45, barkcol=C(.42, .40, .36), fiss=0.92, fruit=dict(col=(120, 90, 50), d=0.018, n=(1, 3), cells=(0, 1)), flower=None),
 "Toyon": dict(form="shrub", leaf="ovate", name="toyon, Heteromeles arbutifolia",
   src="Wikipedia (Heteromeles): 2-5 m, rounded to irregular top; leaves 5-10 x 2-4 cm, sharply toothed; red berries 5-10 mm in large clusters. "
       "SAMO mean cover 1.9, constancy 46 %. Height 2-4.5 m: GAME CHOICE",
   photos="Commons: Heteromeles arbutifolia (dark leathery leaves, bright red berry clusters)",
   height=(2.0, 4.5), width=3.2, stems=(6, 10), cards=140, card=(0.7, 0.7), leafLen=0.075, leafWr=0.32, leafcol=C(.18, .32, .12), leafcol2=C(.22, .36, .14),
   cover=0.45, barkcol=C(.44, .40, .36), fiss=0.97, fruit=dict(col=(200, 30, 30), d=0.009, n=(8, 14), cells=(0, 1, 2)), flower=None),
 "MountainMahogany": dict(form="shrub", leaf="ovate", name="birchleaf mountain mahogany, Cercocarpus betuloides",
   src="Wikipedia (Cercocarpus betuloides): shrub or small tree 1-5 m, rarely 8 m; small toothed leaves; feathery twisted seed tails. SAMO mean cover 1.8. "
       "Height 1.5-4.5 m: GAME CHOICE",
   photos="Commons: Cercocarpus betuloides (open grey-stemmed shrub, small leaves, silvery feathery seed plumes)",
   height=(1.5, 4.5), width=2.6, stems=(6, 10), cards=110, card=(0.55, 0.55), leafLen=0.025, leafWr=0.40, leafcol=C(.24, .34, .18), leafcol2=C(.28, .38, .20),
   cover=0.38, barkcol=C(.50, .48, .46), fiss=0.98, fruit=dict(col=(226, 224, 216), d=0.02, n=(3, 6), cells=(0, 1)), flower=None),
 "SugarBush": dict(form="shrub", leaf="ovate", name="sugar bush, Rhus ovata",
   src="Wikipedia (Rhus ovata): rounded shrub to small tree 2-10 m; leaves 3-8 cm, broadly ovate, folded at the midrib, leathery; flowers small, "
       "white to pink. SAMO mean cover 0.7, constancy 33 %. Height 2-5 m: GAME CHOICE",
   photos="Commons: Rhus ovata (dense rounded shrub, glossy folded leaves, pink flower buds)",
   height=(2.0, 5.0), width=3.6, stems=(6, 10), cards=150, card=(0.75, 0.75), leafLen=0.06, leafWr=0.45, leafcol=C(.18, .34, .14), leafcol2=C(.22, .38, .16),
   cover=0.45, barkcol=C(.46, .30, .26), fiss=0.97, fruit=None, flower=dict(col=(236, 196, 206), centre=(200, 120, 130), d=0.012, n=(4, 8), cells=(0, 1))),
 "Manzanita": dict(form="shrub", leaf="ovate", name="Eastwood manzanita, Arctostaphylos glandulosa (also stands in for A. glauca)",
   src="Wikipedia (Arctostaphylos glandulosa): erect shrub to 3 m; evergreen leaves 2.5-5 cm; smooth red-brown bark. SAMO mean cover 0.38 (+0.17 bigberry). "
       "Height 1-3 m: GAME CHOICE",
   photos="Commons: Arctostaphylos glandulosa (crooked smooth red stems, grey-green oval leaves, small green-red berries)",
   height=(1.0, 3.0), width=2.4, stems=(5, 8), cards=100, card=(0.5, 0.5), leafLen=0.035, leafWr=0.45, leafcol=C(.36, .44, .30), leafcol2=C(.40, .48, .34),
   cover=0.38, barkcol=C(.55, .22, .15), fiss=0.99, fruit=dict(col=(150, 90, 50), d=0.008, n=(3, 6), cells=(0, 1)), flower=None),
 "HollyleafCherry": dict(form="shrub", leaf="ovate", name="hollyleaf cherry, Prunus ilicifolia",
   src="Wikipedia (Prunus ilicifolia): evergreen shrub or small tree to nearly 15 m; hard spiny-margined leaves 1.6-12 cm; red to dark cherries. "
       "SAMO mean cover 0.4. Height 2-6 m: GAME CHOICE",
   photos="Commons: Prunus ilicifolia (dense glossy holly-like leaves, red cherries; rounded shrub)",
   height=(2.0, 6.0), width=3.6, stems=(6, 10), cards=150, card=(0.7, 0.7), leafLen=0.045, leafWr=0.42, leafcol=C(.16, .32, .12), leafcol2=C(.20, .36, .14),
   cover=0.45, barkcol=C(.40, .36, .32), fiss=0.96, fruit=dict(col=(170, 30, 40), d=0.015, n=(2, 5), cells=(0, 1)), flower=None),
 "CoastLiveOak": dict(name="coast live oak, Quercus agrifolia", leaf="simple", leaflets=1,
   src="Wikipedia (Quercus agrifolia): much-branched trunk, 10-25 m; small holly-like convex leaves (drawn 7 cm: GAME CHOICE x1.5 so they read on the card). SAMO mean cover 0.44, constancy 22 % in chaparral "
       "(mostly in canyons). Height 10-20 m: GAME CHOICE",
   photos="Commons: Quercus agrifolia tree (short trunk, huge crooked spreading limbs, broad dark dome)",
   height=(10.0, 20.0), trunk=(2.0, 3.5), trunkR=0.14, limbs=(5, 7), limbAngle=(1.0, 1.3), crown="round", crownW=1.1, crownH=0.40, jog=0.9, limbR=0.7, spread=True,
   cardsPerLimb=26, card=(2.4, 2.4), cover=0.7, barkcol=C(.42, .40, .38), fiss=0.80, leafcol=C(.14, .26, .10), leafcol2=C(.18, .30, .12), leafletL=0.07, leafW=0.4, petiole=0.15),
 "CaliforniaWalnut": dict(name="southern California black walnut, Juglans californica", leaf="pinnate", leaflets=13,
   src="Wikipedia (Juglans californica): large shrub or small tree 6-15 m (only ~10 % over 5 m: often multi-trunked); pinnate leaves. SAMO mean cover 0.10, "
       "constancy 7 %. Height 5-10 m: GAME CHOICE",
   photos="Commons: Juglans californica tree (low spreading crown, several trunks, long pinnate leaves)",
   height=(5.0, 10.0), trunk=(1.2, 2.5), trunkR=0.09, limbs=(5, 7), limbAngle=(0.55, 0.95), crown="round", crownW=0.9, crownH=0.55, jog=0.7, spread=True,
   cardsPerLimb=14, card=(1.6, 1.6), barkcol=C(.36, .32, .28), fiss=0.78, leafcol=C(.24, .40, .14), leafcol2=C(.30, .44, .18), leafletL=0.05),
 "BlackSage": dict(form="shrub", leaf="ovate", name="black sage, Salvia mellifera (also stands in for purple sage, S. leucophylla)",
   src="Wikipedia (Salvia mellifera): 1-2 m; leaves oblong-elliptic 2.5-7 cm; pale blue-lavender flowers in whorled clusters 1.6-4 cm. SAMO mean cover 1.6, "
       "constancy 41 %",
   photos="Commons: Salvia mellifera (open dark-green shrub, stalks of pale lavender whorls)",
   height=(1.0, 2.0), width=1.8, stems=(10, 14), cards=80, card=(0.45, 0.45), leafLen=0.045, leafWr=0.30, leafcol=C(.24, .34, .20), leafcol2=C(.28, .38, .22),
   cover=0.38, barkcol=C(.46, .42, .34), fiss=0.97, fruit=None, flower=dict(col=(206, 196, 236), centre=(236, 230, 246), d=0.02, n=(4, 7), cells=(0, 1, 2))),
 "Buckwheat": dict(form="shrub", leaf="ovate", name="California buckwheat, Eriogonum fasciculatum (also stands in for E. cinereum)",
   src="Wikipedia (Eriogonum fasciculatum): mat or shrub to 1.5 m tall and 2.5 m across; linear leaves to 1.5 cm, rolled under; white-pink flower heads "
       "to 20 cm. SAMO mean cover 0.46 (+0.20 ashyleaf), constancy 26 %. Height 0.5-1.4 m",
   photos="Commons: Eriogonum fasciculatum (low mound of fine leaves, many round white-pink flower heads turning rust)",
   height=(0.5, 1.4), width=1.8, stems=(10, 14), cards=60, card=(0.35, 0.35), leafLen=0.012, leafWr=0.18, leafcol=C(.28, .34, .20), leafcol2=C(.32, .38, .22),
   cover=0.40, barkcol=C(.48, .40, .32), fiss=0.97, fruit=None, flower=dict(col=(244, 228, 228), centre=(214, 160, 150), d=0.03, n=(4, 8), cells=(0, 1, 2))),
 "Monkeyflower": dict(form="shrub", leaf="ovate", name="sticky monkeyflower, Diplacus aurantiacus",
   src="Wikipedia (Diplacus aurantiacus): to 1.2 m; deep green sticky leaves 3-7 x up to 1 cm; orange tubular flowers. SAMO mean cover 0.41, constancy 22 %. "
       "Height 0.6-1.2 m",
   photos="Commons: Diplacus aurantiacus (upright stems, narrow dark leaves, pale orange trumpet flowers)",
   height=(0.6, 1.2), width=0.9, stems=(8, 12), cards=50, card=(0.35, 0.35), leafLen=0.05, leafWr=0.18, leafcol=C(.20, .36, .14), leafcol2=C(.24, .40, .16),
   cover=0.38, barkcol=C(.40, .36, .26), fiss=0.97, fruit=None, flower=dict(col=(246, 170, 80), centre=(250, 200, 120), d=0.035, n=(3, 6), cells=(0, 1, 2))),
 "ChaparralYucca": dict(form="fern", linear=0.45, name="chaparral yucca, Hesperoyucca whipplei", outline="lance", cut=0, pairs=0, frondW=0.03, pinnaW=0.1, stipe=0.0,
   src="Wikipedia (Hesperoyucca whipplei): rosette of grey-green leaves 20-90 cm x 0.7-2 cm with a spine tip; flower stalk 0.9-3 m (once, then the "
       "plant dies: not modelled). SAMO constancy 24 %. Height 0.5-0.9 m",
   photos="Commons: Hesperoyucca whipplei (dense round ball of stiff grey-blue spikes)",
   height=(0.5, 0.9), fronds=(120, 160), spread=(0.05, 1.45), leafcol=C(.48, .56, .50), leafcol2=C(.52, .58, .52), barkcol=C(.40, .40, .30), fiss=0.97),
 "BlackMustard": dict(form="shrub", leaf="lobed", name="black mustard, Brassica nigra (also stands in for shortpod mustard, Hirschfeldia incana)",
   src="Wikipedia (Brassica nigra): upright, to 1.2 m tall and 70 cm wide; small yellow flowers. SAMO mean cover 0.06 (+0.06 Hirschfeldia) in chaparral, "
       "mostly in openings and burns",
   photos="Commons: Brassica nigra plant (tall branched stems, lobed lower leaves, many small yellow flowers)",
   height=(0.7, 1.2), width=0.6, stems=(4, 7), cards=12, card=(0.3, 0.3), leafLen=0.04, leafcol=C(.26, .40, .18), leafcol2=C(.30, .44, .20),
   cover=0.18, barkcol=C(.34, .44, .24), fiss=0.97, fruit=None, flower=dict(col=(250, 224, 40), centre=(240, 200, 30), d=0.012, n=(8, 14), cells=(0, 1, 2, 3))),

 # --- hot desert (v0.49.0). Composition measured from the NPS Vegetation Mapping Inventory plots of Joshua Tree NP (IRMA 2312919; 425 desert
 # plot events: creosote, Joshua tree, Mojave yucca, palo verde, catclaw, smoke tree alliances; tools/vmi_mix.js). Heights from Wikipedia.
 "JoshuaTree": dict(form="branched", tip="rosette", linear=0.45, fanBlades=9, name="Joshua tree, Yucca brevifolia", outline="lance", cut=0, pairs=0, frondW=0.8, stipe=0.0,
   src="Wikipedia (Yucca brevifolia): Mojave Desert 400-1800 m; top-heavy branch system; slow growth (3.8 cm a year). Height to ~15 m; leaves 15-35 cm, "
       "stiff, dagger-like (NPS). JOTR mean cover 0.12, constancy 19 %. Height 4-10 m: GAME CHOICE",
   photos="Commons: Yucca brevifolia (Joshua Tree NP: a shaggy trunk forking into crooked arms, each ending in a dense ball of spiky leaves)",
   height=(4.0, 10.0), trunkF=0.45, trunkR=0.03, levels=2, forks=(2, 3), forkP=0.85, branchAngle=(0.45, 1.05), shrink=0.70, taper=0.75,
   rosette=(16, 20), leafL=0.45, leafTilt=(0.0, 2.4), leafcol=C(.34, .42, .22), leafcol2=C(.40, .46, .26), barkcol=C(.36, .30, .24), fiss=0.75),
 "MojaveYucca": dict(form="branched", tip="rosette", linear=0.45, fanBlades=7, name="Mojave yucca, Yucca schidigera", outline="lance", cut=0, pairs=0, frondW=0.5, stipe=0.0,
   src="Wikipedia (Yucca schidigera): small evergreen tree to 5 m, dense crown of bayonet leaves 30-150 cm x 4-11 cm on a conspicuous trunk. "
       "JOTR mean cover 0.26, constancy 24 %. Height 1.2-3.5 m: GAME CHOICE",
   photos="Commons: Yucca schidigera (1-3 short trunks, each with a big ball of long yellow-green bayonet leaves)",
   height=(1.2, 3.5), trunkF=0.55, trunkR=0.035, levels=1, forks=(1, 2), forkP=0.35, branchAngle=(0.2, 0.5), shrink=0.6, taper=0.9, stems=(1, 3), clump=0.4,
   rosette=(16, 20), leafL=0.75, leafTilt=(0.0, 2.0), leafcol=C(.36, .44, .22), leafcol2=C(.42, .48, .26), barkcol=C(.40, .34, .26), fiss=0.8),
 "SilverCholla": dict(form="branched", tip="halo", barkcolNote="pale", name="silver cholla, Cylindropuntia echinocarpa (also stands in for C. ramosissima and teddy-bear cholla)",
   src="Wikipedia (Cylindropuntia echinocarpa): shrub to tree-like cactus 0.5-2 m; stems of cylindrical tubercles; up to 20 straight grey or yellowish "
       "spines to 4 cm each. JOTR constancy 32 % (C. ramosissima 20 %). Height 0.6-1.5 m: GAME CHOICE",
   photos="Commons: Cylindropuntia echinocarpa (short trunk, many short jointed branches, each a glowing silver-gold spiny cylinder)",
   height=(0.6, 1.5), trunkF=0.30, trunkR=0.04, levels=3, forks=(2, 3), forkP=0.9, branchAngle=(0.35, 1.0), shrink=0.75, taper=0.92, haloW=9.0,
   band=0.28, spines=1700, stemcol=C(.50, .54, .40), leafcol=C(.86, .84, .72), leafcol2=C(.88, .78, .52), barkcol=C(.52, .54, .42), fiss=0.95, bark="spines"),
 "HedgehogCactus": dict(form="branched", tip="halo", name="Engelmann's hedgehog cactus, Echinocereus engelmannii",
   src="Wikipedia (Echinocereus engelmannii): stems 3.8-8.9 cm across, to 64 cm high, in clumps, hidden by heavy spines. JOTR constancy 10 % (a K=5 food "
       "genus). Height 0.2-0.45 m: GAME CHOICE",
   photos="Commons: Echinocereus engelmannii (clumps of upright spiny columns, magenta flowers in spring)",
   height=(0.2, 0.45), trunkF=1.0, trunkR=0.11, levels=0, forks=(1, 1), forkP=0.0, branchAngle=(0, 0), shrink=1.0, taper=0.85, haloW=5.5, stems=(5, 12), clump=0.18,
   band=0.40, spines=1600, stemcol=C(.40, .46, .32), leafcol=C(.92, .90, .84), leafcol2=C(.86, .76, .56), barkcol=C(.46, .50, .38), fiss=0.95, bark="spines"),
 "Creosote": dict(form="shrub", leaf="ovate", name="creosote bush, Larrea tridentata",
   src="Wikipedia (Larrea tridentata): evergreen shrub 1-3 m (rarely 4); light grey stems; resinous dark green leaflets 7-18 mm; yellow flowers to 25 mm. "
       "JOTR: most cover (1.37), constancy 46 %. Height 1-2.5 m: GAME CHOICE",
   photos="Commons: Larrea tridentata (open vase of many grey stems, sparse olive-green foliage, small yellow flowers)",
   height=(1.0, 2.5), width=2.0, stems=(12, 18), cards=70, card=(0.5, 0.5), leafLen=0.012, leafWr=0.40, leafcol=C(.24, .32, .14), leafcol2=C(.28, .34, .16),
   cover=0.32, barkcol=C(.52, .50, .46), fiss=0.97, fruit=dict(col=(220, 216, 200), d=0.007, n=(2, 5), cells=(0, 1)), flower=dict(col=(246, 214, 40), centre=(230, 190, 30), d=0.02, n=(2, 5), cells=(0, 1, 2))),
 "Blackbrush": dict(form="shrub", leaf="ovate", name="blackbrush, Coleogyne ramosissima",
   src="Wikipedia (Coleogyne): thickly branched spiny shrub in thickets, to ~1.8 m in the Mojave; tiny grey-green leaves; branches dark grey. JOTR mean "
       "cover 0.48. Height 0.5-1.3 m: GAME CHOICE",
   photos="Commons: Coleogyne ramosissima (dense dark grey rounded shrubs, evenly spaced on the plain)",
   height=(0.5, 1.3), width=1.3, stems=(12, 16), cards=60, card=(0.35, 0.35), leafLen=0.010, leafWr=0.30, leafcol=C(.32, .34, .26), leafcol2=C(.36, .38, .28),
   cover=0.40, barkcol=C(.24, .22, .22), fiss=0.97, fruit=None, flower=None),
 "WhiteBursage": dict(form="shrub", leaf="lobed", name="white bursage, Ambrosia dumosa",
   src="Wikipedia (Ambrosia dumosa): highly branched shrub 20-90 cm; leaves 0.5-4 cm, grey-white hairy. JOTR mean cover 0.39, constancy 46 %. "
       "Height 0.3-0.7 m: GAME CHOICE",
   photos="Commons: Ambrosia dumosa (low round grey-white cushion, fine lobed leaves)",
   height=(0.3, 0.7), width=0.8, stems=(10, 14), cards=40, card=(0.3, 0.3), leafLen=0.02, leafcol=C(.56, .58, .48), leafcol2=C(.60, .62, .52),
   cover=0.40, barkcol=C(.56, .54, .48), fiss=0.97, fruit=None, flower=None),
 "Cheesebush": dict(form="shrub", leaf="ovate", name="cheesebush, Ambrosia salsola (Hymenoclea salsola)",
   src="Wikipedia (Ambrosia salsola): shrub to 150 cm; needle-like leaves to 65 mm x 1.5 mm; papery winged fruits. JOTR mean cover 0.30, constancy 35 %. "
       "Height 0.5-1.4 m: GAME CHOICE",
   photos="Commons: Hymenoclea salsola (broom-like bright green shrub covered in pale papery fruits)",
   height=(0.5, 1.4), width=1.2, stems=(14, 20), cards=60, card=(0.35, 0.35), leafLen=0.04, leafWr=0.06, leafcol=C(.36, .46, .22), leafcol2=C(.42, .50, .26),
   cover=0.36, barkcol=C(.50, .48, .36), fiss=0.97, fruit=dict(col=(232, 228, 200), d=0.008, n=(6, 12), cells=(0, 1, 2)), flower=None),
 "Brittlebush": dict(form="shrub", leaf="ovate", name="brittlebush, Encelia farinosa",
   src="Wikipedia (Encelia farinosa): 30-150 cm; leaves 3-10 cm, ovate, silvery; yellow heads 3-3.5 cm held above the leaves. JOTR mean cover 0.30, "
       "constancy 33 % (a K=5 food genus). Height 0.4-1.2 m",
   photos="Commons: Encelia farinosa (silver-white dome of leaves, a cloud of yellow daisies above)",
   height=(0.4, 1.2), width=1.2, stems=(10, 14), cards=50, card=(0.4, 0.4), leafLen=0.06, leafWr=0.40, leafcol=C(.62, .66, .56), leafcol2=C(.66, .70, .60),
   cover=0.40, barkcol=C(.50, .48, .42), fiss=0.97, fruit=None, flower=dict(col=(250, 214, 30), centre=(200, 150, 40), d=0.032, n=(3, 6), cells=(0, 1, 2, 3))),
 "DesertLavender": dict(form="shrub", leaf="ovate", name="desert lavender, Condea (Hyptis) emoryi",
   src="Wikipedia (Hyptis emoryi): multi-stemmed shrub to 2.4-3.7 m; leaves oval, whitish grey-green, serrate, 5-7.5 cm; violet-blue flowers. JOTR mean "
       "cover 0.28. Height 1.2-3 m: GAME CHOICE",
   photos="Commons: Hyptis emoryi (tall open grey shrub of upright stems, small purple flowers)",
   height=(1.2, 3.0), width=2.0, stems=(10, 14), cards=80, card=(0.5, 0.5), leafLen=0.04, leafWr=0.40, leafcol=C(.56, .60, .52), leafcol2=C(.60, .64, .56),
   cover=0.34, barkcol=C(.50, .48, .44), fiss=0.97, fruit=None, flower=dict(col=(160, 120, 210), centre=(200, 180, 230), d=0.012, n=(4, 8), cells=(0, 1, 2))),
 "MormonTea": dict(form="shrub", leaf="ovate", name="Nevada jointfir (Mormon tea), Ephedra nevadensis",
   src="NRCS / Jepson (Ephedra nevadensis): broom-like shrub 0.3-1.3 m of green-grey jointed stems, leaves reduced to scales. JOTR mean cover 0.19, "
       "constancy 25 %. Height 0.4-1.1 m: GAME CHOICE",
   photos="Commons: Ephedra nevadensis (dense broom of upright grey-green twigs, no leaves)",
   height=(0.4, 1.1), width=1.0, stems=(18, 26), cards=60, card=(0.35, 0.35), leafLen=0.06, leafWr=0.03, leafcol=C(.46, .52, .38), leafcol2=C(.50, .54, .40),
   cover=0.40, barkcol=C(.46, .52, .38), fiss=0.97, fruit=None, flower=None),
 "Beavertail": dict(form="shrub", leaf="ovate", name="beavertail prickly pear, Opuntia basilaris",
   src="Wikipedia (Opuntia basilaris): 70-400 mm tall; blue-grey pads 50-210 mm long, under 100 mm wide; pink to rose flowers. JOTR constancy 16 % "
       "(a K=5 food genus). Height 0.15-0.35 m",
   photos="Commons: Opuntia basilaris (low clump of flat blue-grey to purplish pads, magenta flowers on the pad edges)",
   height=(0.15, 0.35), width=0.7, stems=(3, 5), cards=10, card=(0.35, 0.35), leafLen=0.15, leafWr=0.62, leafcol=C(.50, .52, .58), leafcol2=C(.54, .48, .56),
   cover=0.30, barkcol=C(.50, .52, .56), fiss=0.97, fruit=None, flower=dict(col=(230, 60, 140), centre=(250, 220, 120), d=0.05, n=(1, 3), cells=(0, 1))),
 "PaloVerde": dict(name="blue palo verde, Parkinsonia florida", leaf="pinnate", leaflets=5,
   src="Wikipedia (Parkinsonia florida): 10-12 m at most; green trunk, branches and twigs do the photosynthesis; tiny leaves; washes and bajadas. JOTR mean "
       "cover 0.26. Height 4-8 m: GAME CHOICE",
   photos="Commons: Parkinsonia florida tree (low spreading crown of blue-green twigs, green bark, yellow in spring)",
   height=(4.0, 8.0), trunk=(0.6, 1.4), trunkR=0.08, limbs=(5, 7), limbAngle=(0.6, 1.0), crown="round", crownW=1.1, crownH=0.6, jog=0.8, spread=True,
   cardsPerLimb=14, card=(1.6, 1.6), cover=0.35, barkcol=C(.46, .58, .36), fiss=0.98, leafcol=C(.40, .52, .34), leafcol2=C(.46, .56, .36), leafletL=0.02),
 "DesertWillow": dict(name="desert willow, Chilopsis linearis", leaf="simple", leafW=0.06,
   src="Wikipedia (Chilopsis): shrub or small tree to 9 m; linear curved leaves to 30 cm x a few mm; lavender to pink trumpet flowers 2-5 cm. Washes. "
       "JOTR mean cover 0.21. Height 3-7 m: GAME CHOICE",
   photos="Commons: Chilopsis linearis tree (several leaning trunks, an airy weeping crown of long narrow leaves)",
   height=(3.0, 7.0), trunk=(0.8, 1.6), trunkR=0.07, limbs=(5, 7), limbAngle=(0.5, 0.9), crown="round", crownW=0.9, crownH=0.6, jog=0.9, spread=True,
   cardsPerLimb=14, card=(1.5, 1.5), cover=0.45, barkcol=C(.42, .38, .34), fiss=0.85, leafcol=C(.34, .46, .18), leafcol2=C(.40, .50, .22), leafletL=0.18, petiole=0.05),
 "HoneyMesquite": dict(name="honey mesquite, Prosopis glandulosa", leaf="bipinnate", pinnaL=0.9, leafR=0.8,
   src="Wikipedia (Prosopis glandulosa): normally 6-9 m, to 15 m; bipinnate leaves; washes and dunes. JOTR mean cover 0.20 (in washes). Height 3-7 m: GAME CHOICE",
   photos="(from the text and the earlier savanna acacias: a low, wide, many-stemmed tree with feathery bipinnate leaves)",
   height=(3.0, 7.0), trunk=(0.6, 1.4), trunkR=0.09, limbs=(5, 7), limbAngle=(0.7, 1.1), crown="round", crownW=1.2, crownH=0.55, jog=1.0, spread=True,
   cardsPerLimb=14, card=(1.6, 1.6), barkcol=C(.30, .26, .22), fiss=0.80, leafcol=C(.34, .46, .22), leafcol2=C(.40, .50, .26)),
 "CatclawAcacia": dict(form="shrub", leaf="ovate", name="catclaw acacia, Senegalia greggii",
   src="Wikipedia (Senegalia greggii): large shrub or small tree; grey-green bipinnate leaves, leaflets 3-6 mm; hooked spines; cream flower spikes. JOTR "
       "mean cover 0.28, constancy 24 %. Height 1.5-4 m: GAME CHOICE (the desert form)",
   photos="Commons: Acacia greggii (tangled grey-green shrub, hooked thorns, cream catkins)",
   height=(1.5, 4.0), width=3.0, stems=(8, 12), cards=90, card=(0.55, 0.55), leafLen=0.006, leafWr=0.45, leafcol=C(.40, .48, .32), leafcol2=C(.44, .52, .34),
   cover=0.38, barkcol=C(.40, .36, .32), fiss=0.96, fruit=None, flower=dict(col=(240, 232, 170), centre=(236, 226, 150), d=0.025, n=(3, 6), cells=(0, 1))),
 "SmokeTree": dict(form="shrub", leaf="ovate", name="smoke tree, Psorothamnus spinosus",
   src="Jepson / NPS (Psorothamnus spinosus): spiny, nearly leafless grey-blue tree or shrub 2-6 m of washes, a 'puff of smoke' from afar; indigo flowers. "
       "JOTR mean cover 0.13. Height 2-5 m: GAME CHOICE",
   photos="(from the text: a dense ghostly grey-blue mass of spiny twigs)",
   height=(2.0, 5.0), width=3.4, stems=(6, 9), cards=110, card=(0.6, 0.6), leafLen=0.03, leafWr=0.05, leafcol=C(.56, .60, .64), leafcol2=C(.60, .62, .66),
   cover=0.42, barkcol=C(.54, .56, .58), fiss=0.98, fruit=None, flower=None),
 "Globemallow": dict(form="shrub", leaf="lobed", name="desert globemallow, Sphaeralcea ambigua",
   src="Wikipedia (Sphaeralcea ambigua): to 0.9 m, 0.6-0.9 m wide; with creosote bush scrub; apricot-orange cup flowers. JOTR constancy 14 % (a K=5 food "
       "genus). Height 0.4-0.9 m",
   photos="(from the text and NPS photos: grey-green lobed leaves, many upright stems of apricot flowers)",
   height=(0.4, 0.9), width=0.6, stems=(6, 10), cards=24, card=(0.3, 0.3), leafLen=0.035, leafcol=C(.48, .54, .40), leafcol2=C(.52, .58, .44),
   cover=0.28, barkcol=C(.48, .52, .40), fiss=0.97, fruit=None, flower=dict(col=(244, 120, 50), centre=(240, 190, 90), d=0.025, n=(5, 9), cells=(0, 1, 2, 3))),
 # v0.50.0 grassland shrubs and forbs (northern mixed-grass prairie; weights = shrub-stratum cover in the NPS WICA herbaceous plots, IRMA 2314702)
 "PrairieRose": dict(form="shrub", leaf="ovate", name="prairie rose, Rosa arkansana",
   src="minnesotawildflowers.info (Rosa arkansana): 6-40 in tall, rarely over 18 in, often 10-12 in; stems green then red, bristly; leaves of 9-11 "
       "serrated leaflets 3/4-1 1/4 in. WICA shrub cover in prairie plots 26 (most), constancy 42 %. Height 0.2-0.5 m",
   photos="Commons: Rosa arkansana (low bristly red stems, small pinnate leaves, open pink to white 5-petal flowers with yellow centres)",
   height=(0.2, 0.5), width=0.5, stems=(6, 10), cards=20, card=(0.3, 0.3), leafLen=0.025, leafWr=0.45, leafcol=C(.28, .40, .20), leafcol2=C(.32, .44, .22),
   cover=0.34, barkcol=C(.52, .26, .22), fiss=0.97, fruit=None, flower=dict(col=(240, 170, 190), centre=(236, 200, 80), d=0.045, n=(2, 5), cells=(0, 1, 2))),
 "Leadplant": dict(form="shrub", leaf="ovate", name="leadplant, Amorpha canescens",
   src="Wikipedia (Amorpha canescens): 0.3-1 m; grey-green hairy pinnately compound leaves (leaden look); tiny purple flowers with yellow stamens in "
       "long spikes, late June-September. WICA shrub cover in prairie plots 19, constancy 30-67 %. Height 0.3-0.9 m",
   photos="Commons: Amorpha canescens (grey-green feathery mound, upright spikes of dark purple flowers)",
   height=(0.3, 0.9), width=0.6, stems=(8, 12), cards=30, card=(0.35, 0.35), leafLen=0.012, leafWr=0.40, leafcol=C(.52, .56, .46), leafcol2=C(.56, .60, .50),
   cover=0.42, barkcol=C(.48, .46, .40), fiss=0.97, fruit=None, flower=dict(col=(96, 50, 140), centre=(230, 190, 60), d=0.012, n=(10, 18), cells=(0, 1, 2))),
 "FringedSage": dict(form="shrub", leaf="lobed", name="fringed sagewort, Artemisia frigida",
   src="Wikipedia (Artemisia frigida): spreading stems in a mat or clump to 40 cm; lobed grey-green leaves with silvery hairs; small round heads. "
       "WICA shrub cover in prairie plots 14, constancy 52-75 %. Height 0.15-0.4 m",
   photos="Commons: Artemisia frigida (low silvery-grey feathery cushion)",
   height=(0.15, 0.4), width=0.4, stems=(8, 12), cards=16, card=(0.2, 0.2), leafLen=0.015, leafcol=C(.60, .64, .56), leafcol2=C(.64, .68, .60),
   cover=0.44, barkcol=C(.56, .54, .46), fiss=0.97, fruit=None, flower=None),
 "BroomSnakeweed": dict(form="shrub", leaf="ovate", name="broom snakeweed, Gutierrezia sarothrae",
   src="Wikipedia (Gutierrezia sarothrae): subshrub 10-60 cm (to 100); stems of equal length make a dome; leaves linear 5-63 x 1-3 mm; dense clusters "
       "of small yellow heads. WICA shrub cover in prairie plots 4.5, constancy 19-40 %. Height 0.2-0.5 m",
   photos="Commons: Gutierrezia sarothrae (round broom-like dome of fine green stems, speckled with tiny yellow flowers)",
   height=(0.2, 0.5), width=0.5, stems=(14, 20), cards=24, card=(0.25, 0.25), leafLen=0.025, leafWr=0.08, leafcol=C(.36, .44, .24), leafcol2=C(.40, .46, .26),
   cover=0.36, barkcol=C(.50, .50, .36), fiss=0.97, fruit=None, flower=dict(col=(246, 210, 40), centre=(230, 180, 30), d=0.008, n=(18, 30), cells=(0, 1, 2, 3))),
 "Skunkbush": dict(form="shrub", leaf="clover", name="skunkbush sumac, Rhus trilobata",
   src="USU Range Plants (skunkbush sumac): 2-8 ft, taller in the north; rounded to upright, often in thickets. Wikipedia: three-lobed leaflets to "
       "1.5 cm, green turning orange in fall; red-orange sticky berries. WICA shrub cover in prairie plots 3, constancy 6-39 %. Height 0.6-1.8 m",
   photos="Commons: Rhus trilobata (rounded dense shrub of glossy three-lobed leaves, clusters of red-orange berries)",
   height=(0.6, 1.8), width=1.4, stems=(10, 14), cards=40, card=(0.4, 0.4), leafLen=0.03, leafcol=C(.24, .36, .18), leafcol2=C(.28, .40, .20),
   cover=0.40, barkcol=C(.44, .38, .32), fiss=0.97, fruit=dict(col=(210, 80, 50), d=0.008, n=(4, 9), cells=(0, 1)), flower=None),
 "WesternSnowberry": dict(form="shrub", leaf="ovate", name="western snowberry (wolfberry), Symphoricarpos occidentalis",
   src="minnesotawildflowers.info (wolfberry): 1-4 ft, erect branching stems, colonies by creeping rhizomes. Wikipedia: leaves to 8 cm, smooth-edged; "
       "pink bell flowers; white berries. WICA shrub cover in prairie plots 3, constancy 22 %. Height 0.4-1.0 m",
   photos="Commons: Symphoricarpos occidentalis (thicket of upright stems, oval grey-green leaves, white berry clusters)",
   height=(0.4, 1.0), width=0.8, stems=(10, 14), cards=30, card=(0.35, 0.35), leafLen=0.045, leafWr=0.50, leafcol=C(.34, .44, .30), leafcol2=C(.38, .48, .34),
   cover=0.40, barkcol=C(.48, .40, .34), fiss=0.97, fruit=dict(col=(236, 236, 230), d=0.010, n=(3, 7), cells=(0, 1)), flower=None),
 "SoapweedYucca": dict(form="fern", linear=0.45, name="soapweed yucca, Yucca glauca", outline="lance", cut=0, pairs=0, frondW=0.02, pinnaW=0.1, stipe=0.0,
   src="Wikipedia (Yucca glauca): leaves long and narrow, to 60 cm, rarely over 12 mm wide; flower stalk to 100 cm (seasonal: not modelled). WICA "
       "shrub cover in prairie plots 2.5. Height 0.35-0.6 m",
   photos="Commons: Yucca glauca (round tuft of thin stiff grey-green spikes with white curling threads)",
   height=(0.35, 0.6), fronds=(90, 130), spread=(0.05, 1.45), leafcol=C(.46, .54, .46), leafcol2=C(.50, .56, .48), barkcol=C(.40, .40, .30), fiss=0.97),
 "Scurfpea": dict(form="shrub", leaf="clover", name="slimflower scurfpea, Pediomelum (Psoralidium) tenuiflorum",
   src="Wikipedia (Pediomelum tenuiflorum): much-branched perennial 40-100 cm (to 1.2 m); leaves of 3-5 leaflets 6-40 mm; small purple-blue flowers. "
       "WICA mean cover 2.2-5.6, constancy 67-85 % (the commonest prairie forb). Height 0.3-0.7 m: GAME CHOICE (grazed)",
   photos="Commons: Psoralidium tenuiflorum (airy branched clump of small three-part leaves, sprinkled with tiny blue-purple flowers)",
   height=(0.3, 0.7), width=0.5, stems=(6, 10), cards=20, card=(0.3, 0.3), leafLen=0.03, leafcol=C(.34, .44, .30), leafcol2=C(.38, .48, .32),
   cover=0.26, barkcol=C(.40, .46, .34), fiss=0.97, fruit=None, flower=dict(col=(110, 90, 190), centre=(140, 120, 200), d=0.008, n=(8, 14), cells=(0, 1, 2, 3))),
 "LouisianaSagewort": dict(form="shrub", leaf="ovate", name="Louisiana sagewort (prairie sage), Artemisia ludoviciana",
   src="Wikipedia (Artemisia ludoviciana): rhizomatous perennial 0.3-1.0 m; linear leaves to 11 cm; narrow inflorescence of nodding heads. WICA mean "
       "cover 1.7-2.7, constancy 65-78 %. Height 0.3-0.7 m: GAME CHOICE",
   photos="Commons: Artemisia ludoviciana (upright silver-white stems with narrow woolly leaves)",
   height=(0.3, 0.7), width=0.3, stems=(4, 7), cards=12, card=(0.25, 0.3), leafLen=0.05, leafWr=0.14, leafcol=C(.68, .70, .64), leafcol2=C(.72, .74, .68),
   cover=0.26, barkcol=C(.62, .62, .56), fiss=0.97, fruit=None, flower=None),
 # v0.51.0 cold desert (sagebrush steppe and salt desert; weights = class-midpoint cover in the NPS DINO VMI plots, IRMA 2314526)
 "BigSagebrush": dict(form="shrub", leaf="lobed", name="big sagebrush, Artemisia tridentata (ssp. wyomingensis, vaseyana, tridentata)",
   src="Wikipedia (Artemisia tridentata): coarse many-branched pale-grey shrub 0.5-3 m; silvery-grey wedge leaves 1-3 cm, three-lobed tip. DINO mean "
       "cover 12.0 (Wyoming) + 5.8 (mountain) + 3.4 (basin), constancy 57 %. Height 0.5-1.4 m: GAME CHOICE (Wyoming and mountain big sagebrush are short)",
   photos="Commons: Artemisia tridentata (gnarled grey trunks, dense silver-grey rounded crown, grey stems, yellowish seed spikes)",
   height=(0.5, 1.4), width=1.2, stems=(6, 10), cards=60, card=(0.4, 0.4), leafLen=0.02, leafcol=C(.60, .62, .54), leafcol2=C(.64, .66, .58),
   cover=0.46, barkcol=C(.44, .40, .34), fiss=0.90, fruit=None, flower=None),
 "BlackSagebrush": dict(form="shrub", leaf="lobed", name="black sagebrush, Artemisia nova",
   src="USU Range Plants (black sagebrush): compact spreading dwarf shrub with a rounded crown, usually 10-18 in tall. DINO mean cover 2.4, constancy "
       "17 %. Height 0.25-0.45 m",
   photos="Commons: Artemisia nova (low dense grey-green cushion on stony ground, dark stems)",
   height=(0.25, 0.45), width=0.5, stems=(8, 12), cards=24, card=(0.25, 0.25), leafLen=0.012, leafcol=C(.50, .54, .44), leafcol2=C(.54, .58, .46),
   cover=0.46, barkcol=C(.34, .30, .26), fiss=0.92, fruit=None, flower=None),
 "Bitterbrush": dict(form="shrub", leaf="lobed", name="antelope bitterbrush, Purshia tridentata",
   src="Wikipedia (Purshia tridentata): deciduous shrub 1-5 m, many branches; slender green three- to five-lobed leaves 5-20 mm; pale yellow flowers. "
       "DINO mean cover 0.9, constancy 21 %. Height 0.6-1.6 m: GAME CHOICE (dry sites)",
   photos="Commons: Purshia tridentata (rigid open shrub, small dark green three-tipped leaves, pale yellow flowers)",
   height=(0.6, 1.6), width=1.4, stems=(8, 12), cards=50, card=(0.4, 0.4), leafLen=0.012, leafcol=C(.30, .38, .24), leafcol2=C(.34, .42, .26),
   cover=0.38, barkcol=C(.42, .36, .30), fiss=0.95, fruit=None, flower=dict(col=(240, 226, 150), centre=(220, 190, 80), d=0.012, n=(4, 9), cells=(0, 1))),
 "Shadscale": dict(form="shrub", leaf="ovate", name="shadscale saltbush, Atriplex confertifolia (also stands in for mat saltbush, A. corrugata)",
   src="Wikipedia (Atriplex confertifolia): 1-3 ft; rounded spiny grey shrub. DINO mean cover 0.4 (sage) / 2.0 (salt desert, constancy 69 %; + mat "
       "saltbush 1.0). Height 0.3-0.8 m",
   photos="Commons: Atriplex confertifolia (low rounded spiny mound, small grey-green leaves turning straw, papery fruits)",
   height=(0.3, 0.8), width=0.7, stems=(10, 14), cards=30, card=(0.3, 0.3), leafLen=0.015, leafWr=0.50, leafcol=C(.58, .58, .48), leafcol2=C(.64, .60, .46),
   cover=0.40, barkcol=C(.62, .58, .48), fiss=0.97, fruit=None, flower=None),
 "Greasewood": dict(form="shrub", leaf="ovate", name="black greasewood, Sarcobatus vermiculatus",
   src="Wikipedia (Sarcobatus): deciduous shrub 0.5-3 m, spiny branches, green succulent linear leaves 10-40 x 1-2 mm. DINO salt desert mean cover 7.7, "
       "constancy 51 %. Height 0.6-1.8 m: GAME CHOICE",
   photos="Commons: Sarcobatus vermiculatus (rounded shrub of pale stems with bright green fleshy needle-like leaves on alkali flats)",
   height=(0.6, 1.8), width=1.4, stems=(10, 14), cards=50, card=(0.4, 0.4), leafLen=0.025, leafWr=0.10, leafcol=C(.42, .50, .32), leafcol2=C(.46, .52, .34),
   cover=0.40, barkcol=C(.70, .68, .60), fiss=0.97, fruit=None, flower=None),
 "RubberRabbitbrush": dict(form="shrub", leaf="ovate", name="rubber rabbitbrush, Ericameria nauseosa",
   src="Wikipedia (Ericameria nauseosa): shrub 10 cm-2.5 m, generally 0.6-1.5 m; yellow heads 6-13 mm in umbrella-shaped terminal clusters. DINO mean "
       "cover 0.4, constancy 11 %. Height 0.6-1.4 m",
   photos="Commons: Ericameria nauseosa (upright bundle of felted grey-green stems, thread leaves, flat yellow flower tops in autumn)",
   height=(0.6, 1.4), width=1.0, stems=(14, 20), cards=40, card=(0.35, 0.35), leafLen=0.03, leafWr=0.08, leafcol=C(.50, .56, .44), leafcol2=C(.54, .60, .46),
   cover=0.36, barkcol=C(.56, .60, .50), fiss=0.97, fruit=None, flower=dict(col=(244, 206, 40), centre=(230, 180, 30), d=0.014, n=(14, 24), cells=(0, 1, 2))),
 "Winterfat": dict(form="shrub", leaf="ovate", name="winterfat, Krascheninnikovia lanata",
   src="Wikipedia (Krascheninnikovia lanata): small shrub with erect stems 0.5-1 m; whitish woolly hairs. DINO salt desert mean cover 1.0, constancy "
       "18 %. Height 0.3-0.8 m: GAME CHOICE",
   photos="Commons: Krascheninnikovia lanata (upright clump of woolly white stems and narrow leaves, fluffy white seed spikes)",
   height=(0.3, 0.8), width=0.6, stems=(10, 14), cards=24, card=(0.3, 0.3), leafLen=0.02, leafWr=0.12, leafcol=C(.74, .74, .66), leafcol2=C(.78, .78, .70),
   cover=0.40, barkcol=C(.72, .72, .64), fiss=0.97, fruit=None, flower=None),
 "UtahServiceberry": dict(form="shrub", leaf="ovate", name="Utah serviceberry, Amelanchier utahensis",
   src="Wikipedia (Amelanchier utahensis): spreading, to 3.2 m; rounded toothed leaves 1-2.5 cm; white flowers. DINO mean cover 0.6, constancy 17 %. "
       "Height 1.0-2.5 m",
   photos="Commons: Amelanchier utahensis (spreading open shrub, small round grey-green leaves, white star flowers, orange in fall)",
   height=(1.0, 2.5), width=1.8, stems=(8, 12), cards=60, card=(0.45, 0.45), leafLen=0.02, leafWr=0.70, leafcol=C(.36, .44, .30), leafcol2=C(.40, .48, .32),
   cover=0.38, barkcol=C(.46, .42, .38), fiss=0.95, fruit=None, flower=dict(col=(244, 244, 236), centre=(220, 210, 160), d=0.018, n=(4, 8), cells=(0, 1))),
 "Balsamroot": dict(form="shrub", leaf="ovate", name="arrowleaf balsamroot, Balsamorhiza sagittata",
   src="Wikipedia (Balsamorhiza sagittata): stems 20-60 cm, total to 80 cm; silvery-grey triangular basal leaves to 50 cm; heads with 8-25 bright yellow "
       "rays to 4 cm. DINO mean cover 0.5, constancy 18 % (spring food forb). Height 0.3-0.6 m",
   photos="Commons: Balsamorhiza sagittata (clump of big silver-green arrowhead leaves, bright yellow sunflower heads)",
   height=(0.3, 0.6), width=0.5, stems=(5, 8), cards=10, card=(0.5, 0.5), leafLen=0.12, leafWr=0.40, leafcol=C(.54, .60, .48), leafcol2=C(.58, .64, .50),
   cover=0.18, barkcol=C(.50, .54, .42), fiss=0.97, fruit=None, flower=dict(col=(250, 210, 30), centre=(200, 150, 40), d=0.08, n=(2, 4), cells=(0, 1, 2, 3))),
 "UtahJuniper": dict(name="Utah juniper, Juniperus osteosperma", leaf="needles", scales=True, leaflets=1,
   src="Wikipedia (Juniperus osteosperma): 3-6 m (rarely 9); scale leaves 1-2 mm on thick shoots. DINO mean cover 0.6 in the sagebrush plots (constancy "
       "25 %; juniper woodland is its own map class). Height 3-6 m",
   photos="Commons: Juniperus osteosperma (short twisted trunk with shreddy grey bark, low bushy rounded yellow-green crown, blue berries)",
   height=(3.0, 6.0), trunk=(0.2, 0.6), trunkR=0.20, limbs=(6, 8), limbAngle=(0.8, 1.25), crown="round", crownW=1.0, crownH=0.95, jog=1.2, limbR=0.8, spread=True,
   cardsPerLimb=30, card=(0.8, 0.8), cover=0.60, barkcol=C(.52, .46, .40), fiss=0.72, leafcol=C(.34, .42, .26), leafcol2=C(.40, .46, .28), needleL=0.004,
   leafletL=0.004),
 # v0.52.0 tundra (arctic Alaska; weights = mean species cover in the NPS ARCN VMI plots of Gates of the Arctic, Noatak, Kobuk Valley, Cape Krusenstern
 # and Bering Land Bridge, IRMA 2314551)
 "DwarfBirch": dict(form="shrub", leaf="ovate", name="dwarf birch, Betula nana (incl. B. nana ssp. exilis)",
   src="Wikipedia (Betula nana): deciduous shrub up to 1-1.2 m; round leaves 6-20 mm, bluntly toothed. ARCN shrub tundra mean cover 10.0, constancy 51 % "
       "(the most cover). Height 0.3-0.9 m",
   photos="Commons: Betula nana (low tangled shrub of dark wiry stems and small round glossy leaves, red-orange in autumn)",
   height=(0.3, 0.9), width=0.9, stems=(12, 16), cards=40, card=(0.35, 0.35), leafLen=0.013, leafWr=0.80, leafcol=C(.24, .36, .16), leafcol2=C(.30, .40, .18),
   cover=0.40, barkcol=C(.34, .24, .20), fiss=0.95, fruit=None, flower=None),
 "DiamondleafWillow": dict(form="shrub", leaf="ovate", name="diamondleaf willow, Salix pulchra (S. planifolia ssp. pulchra)",
   src="Wikipedia (Salix pulchra): erect deciduous shrub up to 4.6 m, usually smaller in the Arctic. ARCN shrub tundra mean cover 8.6, constancy 47 %. "
       "Height 0.5-1.8 m: GAME CHOICE (arctic)",
   photos="Commons: Salix pulchra (dense upright shrub, red-brown twigs, glossy diamond-shaped leaves)",
   height=(0.5, 1.8), width=1.2, stems=(10, 14), cards=50, card=(0.4, 0.4), leafLen=0.04, leafWr=0.35, leafcol=C(.26, .40, .18), leafcol2=C(.30, .44, .20),
   cover=0.40, barkcol=C(.48, .26, .22), fiss=0.96, fruit=None, flower=None),
 "RichardsonWillow": dict(form="shrub", leaf="ovate", name="Richardson's willow, Salix lanata ssp. richardsonii (also stands in for grayleaf willow, S. glauca)",
   src="Wikipedia (Salix lanata): low many-branched shrub, generally under 100 cm high by 150 cm broad; grey-green ovate leaves to 7 cm. Wikipedia (S. "
       "glauca): usually to 1.2 m. ARCN mean cover 2.3 + 2.1. Height 0.5-1.2 m",
   photos="Commons: Salix richardsonii, S. glauca (rounded grey-green shrubs, broad woolly leaves, fat catkins)",
   height=(0.5, 1.2), width=1.2, stems=(10, 14), cards=40, card=(0.4, 0.4), leafLen=0.045, leafWr=0.50, leafcol=C(.48, .54, .42), leafcol2=C(.52, .58, .46),
   cover=0.40, barkcol=C(.46, .36, .30), fiss=0.96, fruit=None, flower=None),
 "FeltleafWillow": dict(form="shrub", leaf="ovate", name="feltleaf willow, Salix alaxensis",
   src="Wikipedia (Salix alaxensis): shrub or tree up to 9 m; leaves to 11 cm with woolly undersides. ARCN mean cover 1.1, constancy 10 % (river bars and "
       "drainages). Height 1.5-3.5 m: GAME CHOICE (arctic)",
   photos="Commons: Salix alaxensis (tall open clumps of felted grey stems, long leaves pale beneath)",
   height=(1.5, 3.5), width=2.0, stems=(8, 12), cards=60, card=(0.5, 0.5), leafLen=0.07, leafWr=0.30, leafcol=C(.40, .48, .34), leafcol2=C(.56, .60, .52),
   cover=0.36, barkcol=C(.56, .52, .46), fiss=0.95, fruit=None, flower=None),
 "BogBlueberry": dict(form="shrub", leaf="ovate", name="bog blueberry, Vaccinium uliginosum",
   src="Wikipedia (Vaccinium uliginosum): small deciduous shrub 10-75 cm (rarely 1 m); oval blue-green leaves 4-30 mm; blue-black berries. ARCN mean cover "
       "5.8 (shrub) / 2.9 (heath), constancy 44-54 %. Height 0.1-0.4 m: GAME CHOICE (tundra)",
   photos="Commons: Vaccinium uliginosum (low tangle of brown stems, small oval blue-green leaves, dusty blue berries)",
   height=(0.1, 0.4), width=0.4, stems=(8, 12), cards=20, card=(0.2, 0.2), leafLen=0.014, leafWr=0.60, leafcol=C(.40, .50, .40), leafcol2=C(.44, .54, .44),
   cover=0.42, barkcol=C(.40, .30, .24), fiss=0.97, fruit=dict(col=(60, 70, 110), d=0.008, n=(4, 9), cells=(0, 1)), flower=None),
 "LabradorTea": dict(form="shrub", leaf="ovate", name="northern Labrador tea, Rhododendron tomentosum ssp. decumbens (Ledum decumbens)",
   src="Wikipedia (Rhododendron tomentosum): low shrub to 50 cm (rarely 120); evergreen leaves 12-50 x 2-12 mm, rolled, rusty-woolly beneath; white "
       "flowers in corymbs 3-5 cm. ARCN mean cover 4.3, constancy 43 %. Height 0.15-0.4 m",
   photos="Commons: Ledum palustre (low open shrub of narrow dark leaves in whorls, flat white flower clusters)",
   height=(0.15, 0.4), width=0.35, stems=(6, 10), cards=16, card=(0.2, 0.2), leafLen=0.025, leafWr=0.16, leafcol=C(.22, .32, .16), leafcol2=C(.36, .30, .20),
   cover=0.36, barkcol=C(.40, .32, .26), fiss=0.97, fruit=None, flower=dict(col=(246, 244, 236), centre=(230, 220, 190), d=0.025, n=(2, 4), cells=(0, 1, 2))),
 "Lingonberry": dict(form="shrub", leaf="ovate", name="lingonberry, Vaccinium vitis-idaea",
   src="Wikipedia (Vaccinium vitis-idaea): stems 10-40 cm; oval glossy evergreen leaves 5-30 mm; red berries. ARCN mean cover 3.7 (shrub) / 1.6 (heath), "
       "constancy 30-41 %. Height 0.08-0.2 m: GAME CHOICE (tundra)",
   photos="Commons: Vaccinium vitis-idaea (low mat of glossy dark-green oval leaves, clusters of bright red berries)",
   height=(0.08, 0.2), width=0.3, stems=(8, 12), cards=12, card=(0.15, 0.15), leafLen=0.012, leafWr=0.55, leafcol=C(.18, .32, .14), leafcol2=C(.22, .36, .16),
   cover=0.44, barkcol=C(.38, .30, .24), fiss=0.97, fruit=dict(col=(200, 30, 36), d=0.008, n=(4, 9), cells=(0, 1)), flower=None),
 "Crowberry": dict(form="shrub", leaf="ovate", name="black crowberry, Empetrum nigrum",
   src="Wikipedia (Empetrum nigrum): low evergreen mat; needle-like leaves 3-6 mm; stems red when young, then brown; black berries. ARCN mean cover "
       "1.6-2.1, constancy 28-32 %. Height 0.05-0.15 m",
   photos="Commons: Empetrum nigrum (dense dark-green mat of tiny needle leaves on red stems, glossy black berries)",
   height=(0.05, 0.15), width=0.4, stems=(10, 14), cards=12, card=(0.15, 0.15), leafLen=0.005, leafWr=0.25, leafcol=C(.16, .28, .12), leafcol2=C(.20, .30, .14),
   cover=0.50, barkcol=C(.46, .24, .20), fiss=0.97, fruit=dict(col=(24, 22, 28), d=0.006, n=(3, 7), cells=(0, 1)), flower=None),
 "MountainAvens": dict(form="shrub", leaf="ovate", name="mountain avens, Dryas octopetala (also stands in for D. integrifolia)",
   src="Wikipedia (Dryas octopetala): evergreen mat; flowers on stalks 3-10 cm, eight creamy white petals, yellow centre; feathery seed heads. ARCN "
       "heath mean cover 12.2 + 5.6 (D. integrifolia), constancy 44 % (the most cover on dry tundra). Height 0.04-0.10 m",
   photos="Commons: Dryas octopetala (dark-green scalloped leaves in a ground mat, white eight-petal flowers held just above)",
   height=(0.04, 0.10), width=0.4, stems=(10, 14), cards=12, card=(0.15, 0.15), leafLen=0.018, leafWr=0.40, leafcol=C(.22, .34, .18), leafcol2=C(.26, .36, .20),
   cover=0.48, barkcol=C(.42, .32, .26), fiss=0.97, fruit=None, flower=dict(col=(248, 246, 232), centre=(236, 200, 60), d=0.028, n=(3, 6), cells=(0, 1, 2, 3))),
 "ArcticWhiteHeather": dict(form="shrub", leaf="ovate", name="Arctic white heather, Cassiope tetragona",
   src="Wikipedia (Cassiope tetragona): strongly branched dwarf shrub 10-20 cm, four-angled shoots of scale leaves; white nodding bell flowers. ARCN "
       "heath mean cover 3.5, constancy 43 %. Height 0.08-0.18 m",
   photos="Commons: Cassiope tetragona (cushion of upright cord-like dark-green shoots, small white bells)",
   height=(0.08, 0.18), width=0.3, stems=(14, 20), cards=12, card=(0.15, 0.15), leafLen=0.004, leafWr=0.5, leafcol=C(.20, .30, .16), leafcol2=C(.24, .32, .18),
   cover=0.46, barkcol=C(.24, .30, .18), fiss=0.97, fruit=None, flower=dict(col=(246, 246, 240), centre=(240, 230, 210), d=0.008, n=(6, 12), cells=(0, 1, 2))),
 "NetleafWillow": dict(form="shrub", leaf="ovate", name="net-leaf willow, Salix reticulata",
   src="Wikipedia (Salix reticulata): dwarf prostrate shrub to 8 cm (stems to 20 cm), loose mats 30 cm broad; leaves 1.2-5 cm, round, net-veined. ARCN "
       "heath mean cover 1.8, constancy 32 %. Height 0.04-0.1 m",
   photos="Commons: Salix reticulata (flat mat of round dark-green deeply net-veined leaves)",
   height=(0.04, 0.10), width=0.3, stems=(6, 9), cards=10, card=(0.15, 0.15), leafLen=0.028, leafWr=0.80, leafcol=C(.24, .38, .18), leafcol2=C(.28, .42, .20),
   cover=0.46, barkcol=C(.40, .30, .24), fiss=0.97, fruit=None, flower=None),
 "ReindeerLichen": dict(form="shrub", leaf="lobed", name="reindeer lichen, Cladonia (Cladina) rangiferina (also stands in for Cetraria / Flavocetraria)",
   src="Wikipedia (Cladonia rangiferina): fruticose, much-branched (branches 1-1.5 mm), mats up to 10 cm tall; grey-white. ARCN lichen cover 19 % (heath) / "
       "7 % (shrub tundra). Height 0.03-0.08 m. GAME CHOICE: drawn as a lobed-leaf cushion",
   photos="Commons: Cladonia rangiferina (pale grey-white coral-like cushions among dwarf shrubs)",
   height=(0.03, 0.08), width=0.3, stems=(10, 14), cards=10, card=(0.12, 0.12), leafLen=0.006, leafcol=C(.80, .82, .76), leafcol2=C(.74, .76, .66),
   cover=0.60, barkcol=C(.78, .80, .74), fiss=0.97, fruit=None, flower=None),
 "Palafox": dict(form="shrub", leaf="ovate", name="desert palafox (Spanish needle), Palafoxia arida",
   src="Calflora / Jepson (Palafoxia arida): annual 20-60 cm on sand, linear leaves, pale pink-white flower heads. JOTR constancy 3 % (a K=5 food genus). "
       "Height 0.25-0.6 m: GAME CHOICE",
   photos="(from the text: slim branched stems, narrow leaves, pale pink heads)",
   height=(0.25, 0.6), width=0.35, stems=(4, 7), cards=14, card=(0.25, 0.25), leafLen=0.05, leafWr=0.10, leafcol=C(.40, .48, .32), leafcol2=C(.44, .50, .34),
   cover=0.22, barkcol=C(.46, .44, .34), fiss=0.97, fruit=None, flower=dict(col=(240, 210, 220), centre=(226, 180, 200), d=0.022, n=(3, 6), cells=(0, 1, 2, 3))),
}
ATW, ATH = 1024, 1024                                          # foliage atlas: 2 x 2 cards of 512
BTW, BTH = 256, 1024                                           # bark texture (tiles along v)

def foliage_atlas(sp, seed=5):
    """4 twig-clump cards drawn at 2x then downsampled: 3-5 zig-zag twigs fanning from the card base, alternating pinnae along each,
    each pinna a row of tiny leaflets (bipinnate). A clump, not one twig: the photos show the umbrella layer as a dense feathery mat."""
    r = random.Random(seed); S = 1024; big = Image.new("RGBA", (2 * S, 2 * S), (0, 0, 0, 0))
    for cell in range(4):
        im = Image.new("RGBA", (S, S), (0, 0, 0, 0)); dr = ImageDraw.Draw(im)
        nt = r.randint(3, 5)
        for ti in range(nt):
            a0 = (ti - (nt - 1) / 2) / max(1, nt - 1) * 1.3 + r.uniform(-0.12, 0.12)       # fan of twigs
            tw = [(S * 0.5 + r.uniform(-20, 20), S * 0.98)]; seg = S * r.uniform(0.085, 0.105)
            for k in range(9):
                x, y = tw[-1]; a = a0 * (0.6 + k * 0.06) + (0.25 if k % 2 else -0.25)        # zig-zag (photos: small twigs zig-zag)
                tw.append((min(S - 30, max(30, x + math.sin(a) * seg)), max(30, y - math.cos(a) * seg)))
            dr.line(tw, fill=(62, 52, 44, 255), width=8)
            for k in range(2, len(tw)):
                x, y = tw[k]; dx, dy = tw[k][0] - tw[k - 1][0], tw[k][1] - tw[k - 1][1]; base = math.atan2(dx, -dy)
                for side in (-1, 1):                                        # a pinna pair at each node
                    L = S * r.uniform(0.10, 0.17) * (1.15 - k / 14) * sp.get("pinnaL", 1.0); lr = sp.get("leafR", 1.0); ang = base + side * r.uniform(0.7, 1.2)
                    ex, ey = x + math.sin(ang) * L, y - math.cos(ang) * L
                    dr.line([(x, y), (ex, ey)], fill=(78, 70, 50, 255), width=3)
                    n = 10
                    for q in range(n):                                      # leaflets: small ovals both sides of the pinna rachis
                        t = (q + 0.6) / n; px, py = x + (ex - x) * t, y + (ey - y) * t
                        c = sp["leafcol"] if r.random() < 0.6 else sp["leafcol2"]; cc = tuple(int(255 * min(1, v * r.uniform(0.8, 1.2))) for v in c) + (255,)
                        for s2 in (-1, 1):
                            ox, oy = -(ey - y) / L * 13 * lr * s2, (ex - x) / L * 13 * lr * s2
                            dr.ellipse([px + ox - 8 * lr, py + oy - 8 * lr, px + ox + 8 * lr, py + oy + 8 * lr], fill=cc)
        big.paste(im, ((cell % 2) * S, (cell // 2) * S))
    return _finish_atlas(big)
def _finish_atlas(big):
    a = big.resize((ATW, ATH), Image.LANCZOS); ar = np.asarray(a).astype(np.float32) / 255
    col = ar[..., :3]; al = (ar[..., 3] > 0.4).astype(np.float32)
    col = np.where(al[..., None] > 0, col / np.maximum(ar[..., 3:4], 1e-3), col)    # un-premultiply the edge pixels (no dark fringe)
    hh = np.asarray(Image.fromarray((al * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(2))).astype(np.float32) / 255
    gx = np.gradient(hh, axis=1) * 2; gy = np.gradient(hh, axis=0) * 2
    n = np.dstack([-gx, gy, np.ones_like(hh)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    cm = np.dstack([np.clip(col, 0, 1), np.zeros_like(al)]); ng = np.dstack([n * 0.5 + 0.5, np.full_like(al, 0.30)])
    am = np.dstack([al, al, al, np.ones_like(al)]); return cm, ng, am, al

def bark_tex(sp, seed=6):
    rng = np.random.default_rng(seed); n1 = K._noise((BTH, BTW), 40, rng, 4); n2 = K._noise((BTH, BTW), 8, rng, 3)
    fiss = np.clip((np.abs(np.sin((np.arange(BTW)[None, :] / BTW * 2 * math.pi * 5) + n1 * 3)) - sp.get("fiss", 0.85)) * 6, 0, 1)   # vertical fissures
    col = sp["barkcol"][None, None, :] * (0.85 + 0.3 * n2[..., None]) * (1 - 0.45 * fiss[..., None])
    marks = np.zeros((BTH, BTW))
    if sp.get("bark") in ("birch", "aspen"):                                  # NRCan: birch white with dark lenticels and black patches; aspen pale with ~1 cm diamond marks
        r = random.Random(seed); im = Image.new("L", (BTW, BTH), 0); dr = ImageDraw.Draw(im)
        for q in range(140 if sp["bark"] == "birch" else 45):
            x, y = r.uniform(0, BTW), r.uniform(0, BTH)
            if sp["bark"] == "birch": w = r.uniform(6, 30); dr.line([(x - w, y), (x + w, y)], fill=255, width=r.choice((1, 2, 2, 3)))   # horizontal lenticels
            else: w = r.uniform(3, 7); dr.polygon([(x, y - w * 1.4), (x + w, y), (x, y + w * 1.4), (x - w, y)], fill=255)                  # diamonds
        for q in range(10 if sp["bark"] == "birch" else 4):                  # black patches (old branch scars)
            x, y = r.uniform(0, BTW), r.uniform(0, BTH); dr.ellipse([x - r.uniform(5, 18), y - r.uniform(4, 12), x + r.uniform(5, 18), y + r.uniform(4, 12)], fill=255)
        marks = np.asarray(im.filter(ImageFilter.GaussianBlur(1))).astype(np.float32) / 255
        col = col * (1 - 0.85 * marks[..., None]) + np.array([0.08, 0.07, 0.07]) * 0.85 * marks[..., None]
    if sp.get("bark") in ("spines", "rings"):                                 # palms (Commons photos 2026-11-03): Astrocaryum black spines in rings; Socratea/Oenocarpus leaf-scar rings
        r = random.Random(seed); im = Image.new("L", (BTW, BTH), 0); dr = ImageDraw.Draw(im)
        for y in range(0, BTH, 18 if sp["bark"] == "spines" else 28):
            yy = y + r.uniform(-3, 3)
            if sp["bark"] == "rings": dr.line([(0, yy), (BTW, yy + r.uniform(-2, 2))], fill=200, width=2)
            else:
                for q in range(14): x = r.uniform(0, BTW); L = r.uniform(6, 16); dr.line([(x, yy), (x + r.uniform(-3, 3), yy + L)], fill=255, width=2)
        marks = np.asarray(im.filter(ImageFilter.GaussianBlur(0.7))).astype(np.float32) / 255
        col = col * (1 - 0.8 * marks[..., None]) + np.array([0.06, 0.05, 0.05]) * 0.8 * marks[..., None]
    if sp.get("moss"):                                                        # temperate rain forest (v0.47.0): moss on the trunks, NCCN trunk moss abundance median 90 %
        mrng = np.random.default_rng(seed + 7); m1 = K._noise((BTH, BTW), 30, mrng, 4); m2 = K._noise((BTH, BTW), 5, mrng, 3)
        thr = np.quantile(m1, 1 - sp["moss"]); mm = np.clip((m1 - thr) * 12, 0, 1) * (0.75 + 0.25 * m2)       # sp["moss"] of the bark in moss patches
        mc = np.array([0.30, 0.38, 0.12]) * (0.7 + 0.6 * m2[..., None])                                        # moss green (Commons photos: yellow-green on maples)
        col = col * (1 - mm[..., None]) + mc * mm[..., None]; marks = marks - mm * 0.8                        # moss stands proud of the bark
    hh = (1 - fiss) * 0.6 + n2 * 0.2 - marks * 0.3; gx = np.gradient(hh, axis=1) * 4; gy = np.gradient(hh, axis=0) * 4
    n = np.dstack([-gx, gy, np.ones_like(hh)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    cm = np.dstack([np.clip(col, 0, 1), np.zeros((BTH, BTW))]); ng = np.dstack([n * 0.5 + 0.5, np.full((BTH, BTW), 0.15)])
    return cm, ng

def _leaf_poly(kind, x, y, ang, L, r, WR=0.36):
    """Leaf outline (pixels): 'ovate' = broad at the base, wavy margin (Solanum); 'lobed' = heart-shaped base, 5 shallow toothed lobes (Hibiscus)."""
    pts = []; ca, sa = math.cos(ang), math.sin(ang)
    if kind == "ovate":
        for side in (1, -1):
            for i in range(25):
                t = i / 24 if side == 1 else 1 - i / 24
                w = L * WR * math.sin(math.pi * t ** 0.75) * (1 + 0.10 * math.sin(t * 22 + r))       # wavy margin
                lx, ly = side * w, -t * L; pts.append((x + lx * ca - ly * sa, y + lx * sa + ly * ca))
    elif kind == "clover":                                                     # Oregon oxalis (Wikipedia: three heart-shaped leaflets 1-4.5 cm on a 5-20 cm stalk)
        for q in (-1, 0, 1):
            a = ang + q * 2.1; c2, s2 = math.cos(a), math.sin(a); cx, cy = x + math.sin(a) * L * 0.25, y - math.cos(a) * L * 0.25
            for i in range(24):
                th = -math.pi + 2 * math.pi * i / 24; rr = L * 0.26 * (1 - 0.35 * math.exp(-(th / 0.45) ** 2))   # notch at the outer edge
                lx, ly = math.sin(th) * rr, -math.cos(th) * rr - L * 0.05; pts.append((cx + lx * c2 - ly * s2, cy + lx * s2 + ly * c2))
            pts.append((x, y))
    else:
        for i in range(72):
            th = -math.pi + 2 * math.pi * i / 72                                 # 0 = tip direction (up)
            lobe = 0.78 + 0.22 * abs(math.cos(th * 2.5)) + 0.04 * math.sin(th * 40 + r)        # 5 lobes, toothed
            notch = 1 - 0.45 * math.exp(-((abs(th) - math.pi) / 0.35) ** 2)                     # heart-shaped base
            rr = L * 0.5 * lobe * notch; lx, ly = math.sin(th) * rr, -math.cos(th) * rr - L * 0.45
            pts.append((x + lx * ca - ly * sa, y + lx * sa + ly * ca))
    return pts
def _blade_poly(shape, x, y, ang, L, r):
    """Lobed blade outlines (pixels) for the deciduous forest (v0.45.0), base at (x, y), tip along ang, L = blade length:
    'palmate5' = sugar/red maple (5 broad pointed lobes, rounded sinuses, notched base); 'tulip' = tulip tree (4 lobes, the tip cut square
    with a shallow notch); 'oakpoint' = red oak (7-11 lobes tapering to bristle points, sinuses about halfway to the midrib); 'oakround' =
    white oak (7-9 rounded finger lobes, deep sinuses). Shapes from the Commons photos (2026-11-03)."""
    pts = []; ca, sa = math.cos(ang), math.sin(ang)
    def put(lx, ly): pts.append((x + lx * ca - ly * sa, y + lx * sa + ly * ca))
    if shape in ("palmate5", "tulip"):
        # polar outline about the blade centre: radius = body + lobes (gaussian bumps); 0 = tip direction
        if shape == "palmate5": body, lobes = 0.42, [(0.0, 1.0, 0.36), (1.05, 0.92, 0.34), (-1.05, 0.92, 0.34), (2.05, 0.62, 0.30), (-2.05, 0.62, 0.30)]
        else: body, lobes = 0.62, [(0.0, 0.86, 0.45), (0.70, 1.0, 0.30), (-0.70, 1.0, 0.30), (1.95, 0.88, 0.32), (-1.95, 0.88, 0.32)]
        for i in range(160):
            th = -math.pi + 2 * math.pi * i / 160
            k = max(a * math.exp(-((th - c) / w) ** 2) for c, a, w in lobes)
            rr = L * 0.52 * (body + (1 - body) * k) * (1 + 0.025 * math.sin(th * 41 + r))     # toothed margin
            if shape == "tulip": rr = min(rr, L * 0.52 * 0.86 / max(0.2, math.cos(th))) if abs(th) < 0.75 else rr   # square tip
            if shape == "tulip": rr *= 1 - 0.12 * math.exp(-(th / 0.15) ** 2)                 # shallow notch in the tip
            rr *= 1 - 0.45 * math.exp(-((abs(th) - math.pi) / 0.35) ** 2)                    # notch at the petiole
            put(math.sin(th) * rr, -math.cos(th) * rr - L * 0.45)
        return pts
    base, pw = (0.34, 1.3) if shape == "oakpoint" else (0.26, 0.7)
    for side in (1, -1):
        for i in range(121):
            t = i / 120 if side == 1 else 1 - i / 120
            env = math.sin(math.pi * min(1.0, t) ** 0.85) ** 0.7                       # wedge base, widest above the middle
            u = (t - 0.12) / 0.80                                                      # lobes between 12 % and 92 % of the length
            lobe = (0.5 + 0.5 * math.cos(2 * math.pi * (u * 3.5 + (0.25 if side == 1 else 0.0)))) ** pw if 0 < u < 1 else (1.0 if u >= 1 else 0.0)
            w = L * 0.40 * env * (base + (1 - base) * lobe)
            put(side * w, -t * L)
    return pts
def compound_atlas(sp, seed=5):
    """4 twig cards of compound leaves at the leaflet sizes in the species row (card = sp["card"] metres wide):
    pinnate (pairs + a terminal leaflet), digitate (leaflets from one point), bifoliate, trifoliate (middle larger).
    tipCluster: leaves only in a rosette at the twig tips (marula); droop: twigs hang (balanites)."""
    r = random.Random(seed); S = 1024; big = Image.new("RGBA", (2 * S, 2 * S), (0, 0, 0, 0)); ppm = S / sp["card"][0]
    def rgb(c, k=1.0): return tuple(int(255 * min(1, v * k)) for v in c) + (255,)
    def leaflet(dr, x, y, ang, L, W, col):
        ca, sa = math.sin(ang), -math.cos(ang); pts = []
        nst = 41 if sp.get("serrate") else 17                                   # serrate: saw teeth along both edges (Cannabis, Wikipedia)
        for i in range(nst):
            t = i / (nst - 1); w = W * math.sin(math.pi * t) ** 0.8 * ((0.72 + 0.28 * ((i % 3) / 2)) if sp.get("serrate") else 1)
            pts.append((x + ca * L * t + sa * w, y + sa * L * t - ca * w))
        for i in range(nst - 1, -1, -1):
            t = i / (nst - 1); w = W * math.sin(math.pi * t) ** 0.8 * ((0.72 + 0.28 * ((i % 3) / 2)) if sp.get("serrate") else 1)
            pts.append((x + ca * L * t - sa * w, y + sa * L * t + ca * w))
        dr.polygon(pts, fill=col)
    def leaf(dr, x, y, ang):
        Ll = sp["leafletL"] * ppm * r.uniform(0.8, 1.2); kind = sp["leaf"]; c = sp["leafcol"] if r.random() < 0.6 else sp["leafcol2"]; col = rgb(c, r.uniform(0.85, 1.15))
        if kind == "pinnate":
            n = sp["leaflets"] // 2; L = Ll * (n + 1) * 0.75; ex, ey = x + math.sin(ang) * L, y - math.cos(ang) * L
            dr.line([(x, y), (ex, ey)], fill=rgb(sp["barkcol"]), width=3)
            for q in range(n):
                t = 0.25 + 0.75 * q / max(1, n); px, py = x + (ex - x) * t, y + (ey - y) * t
                for side in (-1, 1): leaflet(dr, px, py, ang + side * 1.1, Ll, Ll * 0.22, col)
            leaflet(dr, ex, ey, ang, Ll, Ll * 0.22, col)
        elif kind == "digitate":
            nq = sp["leaflets"]; mid = (nq - 1) / 2; pl = Ll * sp.get("petiole", 0.0)       # petiole first (Cannabis fan leaves: long petioles)
            if pl: ex, ey = x + math.sin(ang) * pl, y - math.cos(ang) * pl; dr.line([(x, y), (ex, ey)], fill=rgb(sp["leafcol"], 0.9), width=3); x, y = ex, ey
            for q in range(nq): leaflet(dr, x, y, ang + (q - mid) * sp.get("fan", 0.55), Ll * (1 - abs(q - mid) * sp.get("taper", 0.12)), Ll * sp.get("leafW", 0.2), col)
        elif kind == "simple":                                                # one blade on a petiole (birch, aspen, poplar: NRCan sizes)
            pl = Ll * sp.get("petiole", 0.3); ex, ey = x + math.sin(ang) * pl, y - math.cos(ang) * pl
            dr.line([(x, y), (ex, ey)], fill=rgb(sp["barkcol"], 1.3), width=2)
            if sp.get("blade"): dr.polygon(_blade_poly(sp["blade"], ex, ey, ang + r.uniform(-0.3, 0.3), Ll, r.uniform(0, 6)), fill=col)
            else: leaflet(dr, ex, ey, ang + r.uniform(-0.3, 0.3), Ll, Ll * sp.get("leafW", 0.3), col)
        elif kind == "bifoliate":
            for side in (-1, 1): leaflet(dr, x, y, ang + side * 0.5, Ll, Ll * 0.32, col)
        else:
            leaflet(dr, x, y, ang, Ll * 1.25, Ll * 0.35, col)
            for side in (-1, 1): leaflet(dr, x, y, ang + side * 0.9, Ll * 0.8, Ll * 0.3, col)
    for cell in range(4):
        im = Image.new("RGBA", (S, S), (0, 0, 0, 0)); dr = ImageDraw.Draw(im); sprays = 0
        if sp.get("drape") and cell == 3:                                     # v0.47.0 bigleaf maple (Commons photos, Hoh): moss and club moss hanging from the limbs.
            for q in range(70):                                               # strands from the card base (= the limb when the card hangs) to their tips
                x = r.uniform(S * 0.12, S * 0.88); y = S * 0.99; L = S * r.uniform(0.35, 0.95) * (1 - abs(x / S - 0.5)); pts2 = [(x, y)]
                for k in range(14): x += r.uniform(-14, 14); y -= L / 14; pts2.append((x, y))
                c = (0.34, 0.42, 0.14) if r.random() < 0.6 else (0.40, 0.46, 0.18)
                for k in range(1, len(pts2)): dr.line([pts2[k - 1], pts2[k]], fill=rgb(c, r.uniform(0.75, 1.15)), width=max(4, int(22 * (1 - k / 16))))
            big.paste(im, ((cell % 2) * S, (cell // 2) * S)); continue
        while sprays < 4 or (sprays < 90 and (np.asarray(im)[..., 3] > 100).mean() < sp.get("cover", 0.5)):
            # one spray: a short zig-zag twig from a point low in the card, leaves at its nodes (or a rosette at its tip). Sprays are added until the
            # card's leaf cover reaches sp["cover"] (GAME CHOICE 0.5): one card stands for a clump of many twigs, as in the photos
            first = sprays < 3; a0 = r.uniform(-0.9, 0.9)
            x0 = S * 0.5 + r.uniform(-30, 30) if first else r.uniform(S * 0.15, S * 0.85); y0 = S * 0.98 if first else r.uniform(S * 0.35, S * 0.95)
            tw = [(x0, y0)]; seg = S * r.uniform(0.06, 0.10); nseg = r.randint(4, 7) if first else r.randint(2, 4)
            for k in range(nseg):
                x, y = tw[-1]; a = a0 + (r.uniform(0.1, 0.35) if k % 2 else -r.uniform(0.1, 0.35))
                tw.append((min(S - 40, max(40, x + math.sin(a) * seg)), max(40, y - math.cos(a) * seg)))
            dr.line(tw, fill=rgb(sp["barkcol"]), width=(10 if sp.get("tipCluster") else 6) if first else 4)
            nodes = [len(tw) - 1] if sp.get("tipCluster") else range(1, len(tw))
            for k in nodes:
                x, y = tw[k]; dx, dy = tw[k][0] - tw[k - 1][0], tw[k][1] - tw[k - 1][1]; base = math.atan2(dx, -dy)
                nl = r.randint(6, 10) if sp.get("tipCluster") else r.randint(*sp.get("perNode", (2, 4)))
                for q in range(nl):
                    ang = base + (r.uniform(-2.4, 2.4) if sp.get("tipCluster") else r.choice((-1, 1)) * r.uniform(0.4, 1.4)); leaf(dr, x, y, ang)
            if sp.get("buds"):                                                # Cannabis female flower clusters (iNaturalist research-grade photos, flowering, 2026-11-03):
                # a dense cone ("cola") at the twig tip: tight pale calyxes, small narrow serrate sugar leaves poking out, and thin pistil hairs,
                # white on fresh buds, orange-red on older ones. Cola length sp["buds"]["d"] m (GAME CHOICE from photos ~8-15 cm)
                bx, by = tw[-1]; bd = sp["buds"]["d"] * ppm; bc = sp["buds"]["col"]; old = r.random() < 0.4
                a0 = math.atan2(tw[-1][0] - tw[-2][0], -(tw[-1][1] - tw[-2][1]))
                ax, ay = math.sin(a0), -math.cos(a0)
                for q in range(5):                                            # sugar leaves (small 3-5 leaflet fans) around the cola
                    u = r.uniform(0.1, 0.9); px, py = bx + ax * bd * u, by + ay * bd * u
                    for s2 in range(r.randint(3, 5)):
                        aa = a0 + r.choice((-1, 1)) * r.uniform(0.4, 1.2) + (s2 - 2) * 0.25; Lq = bd * r.uniform(0.25, 0.45)
                        leaflet(dr, px, py, aa, Lq, Lq * 0.10, rgb(sp["leafcol"], r.uniform(0.95, 1.15)))
                for q in range(int(26 + bd * 0.4)):                           # calyxes: a cone, widest a third up
                    u = r.uniform(0, 1); wq = bd * 0.22 * math.sin(math.pi * min(1, u * 1.3) ** 0.7); s = r.uniform(-1, 1) * wq
                    px, py = bx + ax * bd * u - ay * s, by + ay * bd * u + ax * s; rr = bd * r.uniform(0.045, 0.07); k = r.uniform(0.82, 1.1)
                    dr.ellipse([px - rr, py - rr * 1.3, px + rr, py + rr * 1.3], fill=tuple(int(min(255, c * k)) for c in bc) + (255,))
                hc = (214, 120, 60) if old else (246, 244, 232)
                for q in range(int(18 + bd * 0.3)):                           # pistil hairs
                    u = r.uniform(0.05, 1); s = r.uniform(-1, 1) * bd * 0.18; px, py = bx + ax * bd * u - ay * s, by + ay * bd * u + ax * s
                    aa = a0 + r.uniform(-1.4, 1.4); lh = bd * r.uniform(0.08, 0.16)
                    dr.line([(px, py), (px + math.sin(aa) * lh, py - math.cos(aa) * lh)], fill=hc + (255,), width=2)
            sprays += 1
        if sp.get("droop"): im = im.transpose(Image.FLIP_TOP_BOTTOM)                     # hanging twigs: base at the card top
        big.paste(im, ((cell % 2) * S, (cell // 2) * S))
    return _finish_atlas(big)

def needle_atlas(sp, seed=5):
    """4 conifer spray cards (card = sp["card"] m): a twig from the card base to its tip with alternate side twigs, every twig covered in
    short needles at the species' needle length (sp["needleL"]), dense as on a spruce shoot. Base at the bottom of the cell."""
    r = random.Random(seed); S = 1024; big = Image.new("RGBA", (2 * S, 2 * S), (0, 0, 0, 0)); ppm = S / sp["card"][1]
    def rgb(c, k=1.0): return tuple(int(255 * min(1, v * k)) for v in c) + (255,)
    NL = max(5, sp["needleL"] * ppm * 3.0)                                    # GAME CHOICE x3: needles must still read at card resolution
    def shoot(dr, x0, y0, ang, L, depth):
        n = 10; pts = [(x0, y0)]
        for k in range(n):
            x, y = pts[-1]; a = ang + r.uniform(-0.06, 0.06); pts.append((x + math.sin(a) * L / n, y - math.cos(a) * L / n))
        dr.line(pts, fill=rgb(sp["barkcol"], 1.2), width=max(2, 6 - 2 * depth))
        for k in range(1, len(pts)):
            x, y = pts[k]; t = k / n
            if sp.get("tufts"):                                               # larch: needles in tufts of 15-60 on short shoots (NRCan)
                if k % 2 == 0:
                    for q in range(14):
                        c = sp["leafcol"] if r.random() < 0.6 else sp["leafcol2"]; a2 = ang + r.uniform(-1.6, 1.6); l2 = NL * 0.5 * r.uniform(0.6, 1.0)
                        dr.line([(x, y), (x + math.sin(a2) * l2, y - math.cos(a2) * l2)], fill=rgb(c, r.uniform(0.85, 1.15)), width=3)
                continue
            if sp.get("scales"):                                              # cedar (Wikipedia Thuja plicata: scale leaves 1-4 mm in flat sprays): the shoot is a flat green cord
                c = sp["leafcol"] if r.random() < 0.6 else sp["leafcol2"]; dr.line([pts[k - 1], (x, y)], fill=rgb(c, r.uniform(0.9, 1.1)), width=int(max(5, NL * (1.0 - 0.5 * depth))))
            for q in range(0 if sp.get("scales") else 5):                     # needles all round the shoot (seen from the side)
                c = sp["leafcol"] if r.random() < 0.6 else sp["leafcol2"]; a2 = ang + r.choice((-1, 1)) * r.uniform(0.5, 1.4) - 0.3 * (1 - t)
                l2 = NL * r.uniform(0.7, 1.1); dr.line([(x, y), (x + math.sin(a2) * l2, y - math.cos(a2) * l2)], fill=rgb(c, r.uniform(0.85, 1.15)), width=3)
            if depth < 2 and k < n - 1:                                      # side shoots at every node, both sides (spruce shoots are dense)
                for side in (-1, 1):
                    if r.random() < 0.8: shoot(dr, x, y, ang + side * r.uniform(0.55, 0.95), L * r.uniform(0.4, 0.6) * (1 - t * 0.6), depth + 1)
    for cell in range(4):
        im = Image.new("RGBA", (S, S), (0, 0, 0, 0)); dr = ImageDraw.Draw(im)
        shoot(dr, S * 0.5, S * 0.99, r.uniform(-0.08, 0.08), S * 0.92, 0)
        while (np.asarray(im)[..., 3] > 100).mean() < sp.get("cover", 0.42):  # fill to a leaf cover (GAME CHOICE 42 %): one card = a spray mass
            shoot(dr, r.uniform(S * 0.3, S * 0.7), r.uniform(S * 0.45, S * 0.95), r.uniform(-0.6, 0.6), S * r.uniform(0.25, 0.4), 1)
        big.paste(im, ((cell % 2) * S, (cell // 2) * S))
    return _finish_atlas(big)

def broadleaf_atlas(sp, seed=5):
    """4 sprig cards (card = sp["card"] metres square, cell 1024 px drawn): a stem with leaves on stalks, plus fruit balls and flowers
    at the sizes in the species row. Leaves get a light midrib/veins and a little colour scatter."""
    r = random.Random(seed); S = 1024; big = Image.new("RGBA", (2 * S, 2 * S), (0, 0, 0, 0)); ppm = S / sp["card"][0]   # pixels per metre
    def rgb(c, k=1.0): return tuple(int(255 * min(1, v * k)) for v in c) + (255,)
    for cell in range(4):
        im = Image.new("RGBA", (S, S), (0, 0, 0, 0)); dr = ImageDraw.Draw(im)
        st = [(S * 0.5, S * 0.99)]
        for k in range(6): x, y = st[-1]; st.append((x + r.uniform(-40, 40), y - S * 0.14))
        dr.line(st, fill=rgb(sp["barkcol"]), width=9)
        L = sp["leafLen"] * ppm; leaves = []
        for k in range(1, len(st)):
            x, y = st[k]
            for side in ((-1, 1) if sp["leaf"] == "ovate" else (1 if k % 2 else -1,)):
                ang = side * r.uniform(0.5, 1.3); pl = L * (0.25 if sp["leaf"] == "ovate" else 0.9) * r.uniform(0.7, 1.1)   # petiole (hibiscus: long)
                px, py = x + math.sin(ang) * pl, y - math.cos(ang) * pl; dr.line([(x, y), (px, py)], fill=rgb(sp["barkcol"]), width=4)
                leaves.append((px, py, ang + r.uniform(-0.3, 0.3), L * r.uniform(0.75, 1.15)))
        if sp.get("cover"):                                                   # small-leaved shrubs: side twigs until the card holds sp["cover"] of leaf
            area = sum(0.5 * l * l * sp.get("leafWr", 0.36) * 1.6 for *_, l in leaves); tw = 0
            while area < sp["cover"] * S * S and tw < 400:
                j = r.randrange(1, len(st)); x, y = st[j]; a0 = r.uniform(-1.2, 1.2); seg = S * r.uniform(0.05, 0.12)
                x2, y2 = x + math.sin(a0) * seg * 2, y - math.cos(a0) * seg * 2; dr.line([(x, y), (x2, y2)], fill=rgb(sp["barkcol"]), width=3); tw += 1
                for q in range(4):
                    t = (q + 1) / 4; bx, by = x + (x2 - x) * t, y + (y2 - y) * t
                    for side in (-1, 1):
                        ang = a0 + side * r.uniform(0.4, 1.1); l = L * r.uniform(0.75, 1.15); leaves.append((bx, by, ang, l)); area += 0.5 * l * l * sp.get("leafWr", 0.36) * 1.6
        for (px, py, ang, l) in leaves:
            c = sp["leafcol"] if r.random() < 0.6 else sp["leafcol2"]; k = r.uniform(0.88, 1.12)
            dr.polygon(_leaf_poly(sp["leaf"], px, py, ang, l, r.uniform(0, 6), sp.get("leafWr", 0.36)), fill=rgb(c, k))
            tip = (px + math.sin(ang) * l * 0.95, py - math.cos(ang) * l * 0.95); dr.line([(px, py), tip], fill=rgb(c, k * 1.25), width=3)
        for kind in ("fruit", "flower"):
            f = sp.get(kind)
            if not f or cell not in f.get("cells", (0, 1, 2, 3)): continue
            for q in range(r.randint(*f["n"])):
                j = r.randrange(1, len(st)); x, y = st[j]; x += r.uniform(-60, 60); y += r.uniform(-40, 40); d = f["d"] * ppm / 2
                if kind == "fruit":
                    dr.ellipse([x - d, y - d, x + d, y + d], fill=f["col"] + (255,)); dr.ellipse([x - d * 0.5, y - d * 0.6, x - d * 0.1, y - d * 0.2], fill=(250, 240, 170, 255))
                else:
                    for p in range(5):
                        a = p * 2 * math.pi / 5 + r.uniform(0, 0.3); cx, cy = x + math.cos(a) * d * 0.5, y + math.sin(a) * d * 0.5
                        dr.ellipse([cx - d * 0.55, cy - d * 0.55, cx + d * 0.55, cy + d * 0.55], fill=f["col"] + (255,))
                    dr.ellipse([x - d * 0.3, y - d * 0.3, x + d * 0.3, y + d * 0.3], fill=f["centre"] + (255,))
        big.paste(im, ((cell % 2) * S, (cell // 2) * S))
    return _finish_atlas(big)

NB = 12; STEP = 0.004; BANDS = [(STEP * k, 0.9 if k else 0.0) for k in range(NB)]   # foliage wind bands by height in the crown (GAME CHOICE)
class Mesh:
    def __init__(s): s.P, s.N, s.T, s.UV = [], [], [], []; s.parts = {}
    def v(s, p, n, t, uv): s.P.append(list(p)); s.N.append(list(n)); s.T.append(list(t) + [1.0]); s.UV.append(list(uv)); return len(s.P) - 1
    def tri(s, part, a, b, c): s.parts.setdefault(part, []).extend([a, b, c])
def norm(x): l = np.linalg.norm(x); return x / l if l > 1e-12 else x
def tube(m, a, b, ra, rb, sides, v0, part="bark"):
    if LOD1: sides = max(3, sides // 2)
    """A bark cylinder from a (radius ra) to b (radius rb). v advances with length (bark texture tiles every 2 m: GAME CHOICE)."""
    ax = norm(b - a); ref = np.array([0, 0, 1.0]) if abs(ax[2]) < 0.9 else np.array([1.0, 0, 0]); e1 = norm(np.cross(ax, ref)); e2 = np.cross(ax, e1)
    L = np.linalg.norm(b - a); v1 = v0 + L / 2.0; ids = []; urep = max(1, round(2 * math.pi * max(ra, rb) / 1.2))   # texture repeats ~every 1.2 m around
    for ring, (p, r, vv) in enumerate(((a, ra, v0), (b, rb, v1))):
        row = []
        for k in range(sides + 1):
            t = 2 * math.pi * k / sides; d = e1 * math.cos(t) + e2 * math.sin(t)
            row.append(m.v(p + d * r, d, ax, (k / sides * urep, vv)))
        ids.append(row)
    for k in range(sides):
        a0, a1, b0, b1 = ids[0][k], ids[0][k + 1], ids[1][k], ids[1][k + 1]
        m.tri(part, a0, a1, b0); m.tri(part, a1, b1, b0)                    # front faces outward: the build reports bark_front_share (must be ~1)
    return v1
def bent_card(m, centre, xdir, ydir, w, h, cell, crown_c, crown_r, band, r, vr=(0.0, 1.0)):
    """A 3x2 card bent along its length and across (not flat), UV into atlas cell; normals = outward from the crown ellipsoid."""
    u0, v0 = (cell % 2) * 0.5, (cell // 2) * 0.5; ids = {}
    bend = r.uniform(0.10, 0.25) * w; cup = r.uniform(0.05, 0.15) * h
    znorm = norm(np.cross(xdir, ydir))
    for i in range(4):
        for j in range(3):
            s, t = i / 3, j / 2; x = (s - 0.5) * w; y = (t - 0.5) * h
            off = znorm * (bend * (s - 0.5) ** 2 * 4 + cup * (t - 0.5) ** 2 * 4)
            p = centre + xdir * x + ydir * y - off
            q = (p - crown_c) / crown_r; nn = norm(q * np.array([1, 0.6, 1]) + np.array([0, 0.5, 0]))   # ellipsoid normal, a little up
            ids[i, j] = m.v(p, nn, xdir, (u0 + s * 0.5, v0 + (1 - (vr[0] + t * (vr[1] - vr[0]))) * 0.5))   # vr: the part of the cell along its length (palm frond halves)
    for i in range(3):
        for j in range(2):
            a, b, c, d = ids[i, j], ids[i + 1, j], ids[i + 1, j + 1], ids[i, j + 1]
            m.tri(("leaf", band), a, b, c); m.tri(("leaf", band), a, c, d)
def tree(sp, seed, bare=False):
    r = random.Random(seed); m = Mesh(); UP = np.array([0, 1.0, 0])
    H = r.uniform(*sp["height"]); tH = r.uniform(*sp["trunk"]); R0 = sp["trunkR"] * H / 7.5
    top = np.array([r.uniform(-0.15, 0.15), tH, r.uniform(-0.15, 0.15)])
    if sp.get("bottle"):                                                      # baobab: a squat column, flared at the foot, rounded shoulder at the top
        a0 = np.array([0, -0.3, 0.0]); m1 = top * 0.3; m2 = top * 0.85
        vv = tube(m, a0, m1, R0 * 1.15, R0 * 1.0, 16, 0.0); vv = tube(m, m1, m2, R0 * 1.0, R0 * 0.95, 16, vv); vv = tube(m, m2, top, R0 * 0.95, R0 * 0.6, 16, vv)
    else:
        vv = tube(m, np.array([0, -0.3, 0.0]), top, R0 * 1.15, R0 * 0.9, 9, 0.0)
    ROUND = sp.get("crown") == "round"                                         # "round": a deep crown of foliage clumps; else a flat umbrella layer
    if ROUND:
        crown_r = np.array([H * sp["crownW"] / 2, H * sp["crownH"] / 2, H * sp["crownW"] / 2]); crown_c = np.array([0, H - crown_r[1], 0])
        ytop = crown_c[1] + crown_r[1] * 0.25                                # limbs end inside the crown
    else:
        crown_r = np.array([H * sp["crownR_ratio"] / 2, sp["crownThick"], H * sp["crownR_ratio"] / 2]); crown_c = np.array([0, H - sp["crownThick"] * 0.6, 0])
        ytop = crown_c[1] - crown_r[1] * 0.35                                # limbs end UNDER the leaf layer
    n = r.randint(*sp["limbs"]); az0 = r.uniform(0, 2 * math.pi)
    LEAD = sp.get("leader") and ROUND                                       # v0.45.0 forest trees (photos): the trunk runs on up into the crown, limbs leave it
    if LEAD:                                                                # at many heights, upper ones shorter; not all from one fork point
        lead_top = top + UP * (H * 0.86 - tH); vv = tube(m, top, lead_top, R0 * 0.9, R0 * 0.22, 7, vv)
    for k in range(n):
        az = az0 + 2 * math.pi * k / n * (1.618 if LEAD else 1.0) + r.uniform(-0.3, 0.3); out = np.array([math.cos(az), 0, math.sin(az)])
        tilt = r.uniform(*sp["limbAngle"])                                      # limbs rise steeply, then bend out (photos)
        reach = crown_r[0] * (r.uniform(0.35, 0.65) if ROUND else r.uniform(0.55, 0.85))
        if LEAD:
            f = (k + 0.5) / n; TH = tH + f * (H * 0.80 - tH); T0 = top + (lead_top - top) * ((TH - tH) / (lead_top[1] - tH))
            reach = reach * 1.1 * (1 - 0.5 * f); ytk = max(ytop, TH + 1.2) if f < 0.7 else TH + r.uniform(0.8, 1.6) * 0 + 1.2; lr = 1 - 0.5 * f
        else: T0, TH, ytk, lr = top, tH, ytop, 1.0
        p0 = T0; p1 = T0 + norm(UP * math.cos(tilt) + out * math.sin(tilt)) * (ytk - TH) * 0.55 / max(0.3, math.cos(tilt))
        p1[1] = min(p1[1], TH + (ytk - TH) * 0.6)
        if sp.get("spread"):                                                  # v0.48.0 wide low oaks: the first limb segment never reaches past 80 % of the limb's reach
            hv = p1 - T0; hv[1] = 0; hl = np.linalg.norm(hv)                  # (it bent back in before: a diamond frame of bare limbs)
            if hl > reach * 0.8: p1 = p1 - hv * (1 - reach * 0.8 / hl)
        side = np.cross(UP, out); jog = r.uniform(-1, 1) * sp.get("jog", 0.4)
        p2 = p1 + out * (reach - np.dot(p1, out)) * 0.5 + side * jog + UP * (ytk - p1[1]) * 0.75
        p3 = np.array([out[0] * reach, ytk, out[2] * reach]) + side * r.uniform(-0.5, 0.5)
        rl = R0 * sp.get("limbR", 0.6) * lr; p0 = T0 + out * R0 * (0.35 if sp.get("bottle") else 0.0); vk = tube(m, p0, p1, rl, rl * 0.75, 7, vv); vk = tube(m, p1, p2, rl * 0.75, rl * 0.5, 6, vk); tube(m, p2, p3, rl * 0.5, rl * 0.25, 5, vk)
        for q in range(sp.get("sideBranches", 4)):                         # (LOD1 draws none, but draws the same randoms: same tree)                         # side branches: out and nearly level, inside the leaf layer
            t = r.uniform(0.2, 1.0); seg = (p2, p3); b0 = seg[0] + (seg[1] - seg[0]) * t
            d = norm(out * r.uniform(0.2, 1) + side * r.uniform(-1, 1) + UP * (0.9 if ROUND else 0.35))
            ln = r.uniform(0.8, 1.6); b1 = b0 + d * ln; b1[1] = min(b1[1], ytop + (crown_r[1] * 0.5 if ROUND else 0.1))
            if not LOD1: tube(m, b0, b1, rl * 0.2, rl * 0.07, 4, 0.0)
        if sp.get("drape"):                                                   # hanging moss (atlas cell 3) under the limb, card base at the limb, hanging down
            nd, dl = sp["drape"]
            for q in range(nd):
                seg = ((p0, p1), (p1, p2), (p2, p3))[q % 3]; pt = seg[0] + (seg[1] - seg[0]) * r.uniform(0.1, 0.9); L = dl * r.uniform(0.6, 1.2)
                a = r.uniform(0, 6.283); xd = np.array([math.cos(a), 0, math.sin(a)]); keep = r.random() < 0.5; rc = random.Random(r.random())
                if not bare and (keep or not LOD1): bent_card(m, pt - UP * L * 0.5, xd, -UP, L * 0.7 * (1.3 if LOD1 else 1.0), L, 3, crown_c, crown_r, 2, rc)
        clumps = [(az + r.uniform(-math.pi / n, math.pi / n), r.uniform(0.35, 1.0)) for _ in range(5)] if ROUND else None
        for c in range(sp["cardsPerLimb"]):
            if ROUND:                                                         # clumps on the crown ellipsoid, gaps between them (photos)
                ca, ct = clumps[c % len(clumps)]; el = (ct * 2 - 1) * 1.2      # elevation on the ellipsoid
                q = np.array([math.cos(ca) * math.cos(el), math.sin(el), math.sin(ca) * math.cos(el)]) * r.uniform(0.6, 0.95)
                ctr = crown_c + q * crown_r + np.array([r.gauss(0, 0.45), r.gauss(0, 0.35), r.gauss(0, 0.45)])
                rad = math.hypot(ctr[0], ctr[2]); ang = math.atan2(ctr[2], ctr[0])
                o = norm((ctr - crown_c) / crown_r); hd = norm(o + np.array([r.uniform(-0.6, 0.6), 0, r.uniform(-0.6, 0.6)]))
                ydir = norm(hd + UP * r.uniform(0.2, 0.8))
            else:                                                             # foliage layer: cards spread in a flat, thin umbrella over this limb
                ang = az + r.uniform(-math.pi / n * 1.25, math.pi / n * 1.25); rad = crown_r[0] * math.sqrt(r.uniform(0.02, 1.0))
                yy = crown_c[1] + max(-1.6, min(1.6, r.gauss(0, 0.5))) * crown_r[1] * 0.45 + (1 - (rad / crown_r[0]) ** 2) * 0.25 - (rad / crown_r[0]) ** 3 * 0.35
                ctr = np.array([math.cos(ang) * rad, yy, math.sin(ang) * rad])
                hd = norm(np.array([math.cos(ang + r.uniform(-0.8, 0.8)), 0, math.sin(ang + r.uniform(-0.8, 0.8))]))
                ydir = norm(hd * math.cos(r.uniform(0.05, 0.5)) + UP * math.sin(r.uniform(0.05, 0.5)))   # cards lie nearly flat (umbrella layer)
            xdir = norm(np.cross(UP, ydir)) if np.linalg.norm(np.cross(UP, ydir)) > 1e-6 else np.array([1.0, 0, 0])
            xdir = norm(xdir * math.cos(r.uniform(-0.5, 0.5)) + UP * math.sin(r.uniform(-0.5, 0.5)))
            band = max(1, min(NB - 1, int(1 + min(1.0, rad / crown_r[0]) * (NB - 2))))     # outer cards sway more
            cw, ch, cell = sp["card"][0] * r.uniform(0.8, 1.2), sp["card"][1] * r.uniform(0.8, 1.2), r.randrange(3 if sp.get("drape") else 4); keep = r.random() < 0.45; sc = 1.45 if LOD1 else 1.0; rc = random.Random(r.random())   # own stream: LOD1 keeps LOD0's card places   # same random stream at both LODs
            if not bare and (keep or not LOD1): bent_card(m, ctr, xdir, ydir, cw * sc, ch * sc, cell, crown_c, crown_r, band, rc)
    return m, H

def flat_card(m, centre, xdir, ydir, w, h, cell, nrm, band):
    """A 2x1 card (4 tris) for conifer sprays: base at centre, growing along ydir; normals given (cone normals)."""
    u0, v0 = (cell % 2) * 0.5, (cell // 2) * 0.5; ids = {}
    for i in range(3):
        for j in range(2):
            s, t = i / 2, j; p = centre + xdir * (s - 0.5) * w + ydir * t * h
            ids[i, j] = m.v(p, nrm, xdir, (u0 + s * 0.5, v0 + (1 - t) * 0.5))
    for i in range(2):
        a, b, c, d = ids[i, 0], ids[i + 1, 0], ids[i + 1, 1], ids[i, 1]
        m.tri(("leaf", band), a, b, c); m.tri(("leaf", band), a, c, d)
def conifer(sp, seed):
    """Spruce: a straight tapering trunk to the tip; whorls of short branches every sp["whorl"] m from sp["base"] m up; branch length follows a
    cone (crownR x H at the base, shape exponent), plus an optional club of extra branch length near the top (black spruce); branches droop and the
    spray cards turn their tips up (photos). Spray cards lie along each branch, rolled +-45 deg about it so the crown has volume from every side."""
    r = random.Random(seed); m = Mesh(); UP = np.array([0, 1.0, 0])
    H = r.uniform(*sp["height"]); R0 = sp["trunkR"] * H / 10; lean = np.array([r.uniform(-0.02, 0.02), 1, r.uniform(-0.02, 0.02)])
    tip = norm(lean) * H; B = sp["baseF"] * H * min(1.0, H / (0.6 * sp["height"][1])) if "baseF" in sp else sp["base"]   # baseF: the clear bole as a share of the height of OLD trees (Wikipedia); young trees keep branches lower (GAME CHOICE)
    if sp.get("flare"):                                                      # flared, buttressed foot (redcedar, Sitka spruce photos): sp["flare"] x radius at the ground, over 3 m
        a1 = norm(lean) * 3.0; vv = tube(m, np.array([0, -0.3, 0.0]), a1, R0 * sp["flare"], R0 * 1.05, 10, 0.0); vv = tube(m, a1, tip * 0.5, R0 * 1.05, R0 * 0.6, 8, vv)
    else: vv = tube(m, np.array([0, -0.3, 0.0]), tip * 0.5, R0 * 1.1, R0 * 0.6, 8, 0.0)
    tube(m, tip * 0.5, tip, R0 * 0.6, R0 * 0.04, 6, vv)
    y = B * r.uniform(0.8, 1.2); az0 = r.uniform(0, 6.283); Rb = sp["crownR"] * H
    while y < H * 0.97:
        f = (y - B) / max(0.1, H - B); L = Rb * (1 - f) ** sp["shape"] * r.uniform(0.8, 1.15) + 0.12
        if sp.get("skirt") and f < 0.15: L *= 1 + sp["skirt"] * (1 - f / 0.15)     # black spruce: long drooping lowest branches (NRCan; photos)
        if sp["club"] and f > 0.78: L += sp["club"] * H * math.sin((f - 0.78) / 0.22 * math.pi) * r.uniform(0.6, 1.0)    # black spruce's dense top
        nw = r.randint(*sp["perWhorl"]); az0 += 0.6
        for k in range(nw):
            az = az0 + 2 * math.pi * k / nw + r.uniform(-0.25, 0.25); out = np.array([math.cos(az), 0, math.sin(az)])
            dr = r.uniform(*sp["droop"]) * (0.5 + f if f < 0.5 else 1.0)
            b0 = tip * (y / H); d = norm(out * math.cos(dr) - UP * math.sin(dr)); b1 = b0 + d * L
            if not LOD1: tube(m, b0, b1, max(0.008, R0 * 0.18 * (1 - f)), 0.004, 3, 0.0)
            side = norm(np.cross(UP, out)); nrm = list(norm(out + UP * 0.45))
            band = max(1, min(NB - 1, int(1 + f * (NB - 2))))
            nc = r.randint(*sp["cardsPerBranch"])
            for c in range(nc):
                t0 = c / nc * 0.6; base = b0 + d * L * t0; cl = max(0.25, L * (1 - t0) * 1.05)
                ydir = norm(d + UP * 0.35)                                  # tips turn up (photos)
                roll = 0.8 if (k + c) % 2 else -0.8
                xdir = norm(side * math.cos(roll) + UP * math.sin(roll))
                cw = max(sp["card"][0], cl * 0.8) * r.uniform(0.85, 1.15); keep = r.random() < 0.5; cell = r.randrange(4)
                if keep or not LOD1: flat_card(m, base, xdir, ydir, cw * (1.3 if LOD1 else 1.0), cl, cell, nrm, band)
        y += sp["whorl"] * r.uniform(0.8, 1.2)
    for k in range(3):                                                        # the leader: upright sprays at the tip
        a = k * 2.1; xdir = np.array([math.cos(a), 0, math.sin(a)]); nod = sp.get("nod", 0.0)     # nod: the leader droops (western hemlock, Wikipedia)
        yd = norm(UP + np.array([math.cos(az0), 0, math.sin(az0)]) * nod); xd = norm(np.cross(yd, np.cross(xdir, yd))) if nod else xdir
        flat_card(m, tip - UP * 0.6, xd, yd, sp["card"][0] * 0.6, 0.8 + nod, k % 4, [0, 1.0, 0], NB - 1)
    return m, H

def shrub(sp, seed):
    """Many thin stems from the base, curving up and out; sprig cards on a low dome (normals from the dome ellipsoid, as the trees)."""
    r = random.Random(seed); m = Mesh(); UP = np.array([0, 1.0, 0])
    H = r.uniform(*sp["height"]); Wd = sp["width"] * H / np.mean(sp["height"]) * r.uniform(0.85, 1.15)
    crown_r = np.array([Wd / 2, H * 0.62, Wd / 2]); crown_c = np.array([0, H * 0.38, 0])
    for k in range(r.randint(*sp["stems"])):
        az = r.uniform(0, 2 * math.pi); out = np.array([math.cos(az), 0, math.sin(az)]); rr = (0.012 + 0.008 * r.random()) * min(1.0, H / 1.5)
        p0 = out * r.uniform(0, 0.06) + np.array([0, -0.05, 0]); p1 = p0 + out * Wd * r.uniform(0.08, 0.2) + UP * H * r.uniform(0.3, 0.45)
        p2 = p1 + out * Wd * r.uniform(0.15, 0.3) + UP * H * r.uniform(0.2, 0.35)
        vk = tube(m, p0, p1, rr, rr * 0.7, 5, 0.0); tube(m, p1, p2, rr * 0.7, rr * 0.3, 4, vk)
    for c in range(sp["cards"]):
        az = r.uniform(0, 2 * math.pi); el = math.asin(r.uniform(-0.55, 1.0)); f = r.uniform(0.55, 1.0) ** 0.5
        q = np.array([math.cos(az) * math.cos(el), math.sin(el), math.sin(az) * math.cos(el)]) * f
        ctr = crown_c + q * crown_r; ctr[1] = max(ctr[1], sp["card"][1] * 0.35)
        o = norm(q + np.array([0, 0.4, 0])); ydir = norm(o + UP * r.uniform(0.3, 1.0) + np.array([r.uniform(-0.4, 0.4), 0, r.uniform(-0.4, 0.4)]))
        xdir = norm(np.cross(UP, ydir)) if np.linalg.norm(np.cross(UP, ydir)) > 1e-6 else np.array([1.0, 0, 0])
        xdir = norm(xdir * math.cos(r.uniform(-0.6, 0.6)) + UP * math.sin(r.uniform(-0.6, 0.6)))
        band = max(1, min(NB - 1, int(1 + (ctr[1] / H) * (NB - 2) * 0.5)))   # shrubs sway less than tree crowns (GAME CHOICE)
        cw, ch, cell = sp["card"][0] * r.uniform(0.8, 1.2), sp["card"][1] * r.uniform(0.8, 1.2), r.randrange(4); keep = r.random() < 0.45; sc = 1.45 if LOD1 else 1.0; rc = random.Random(r.random())   # own stream: LOD1 keeps LOD0's card places
        if keep or not LOD1: bent_card(m, ctr, xdir, ydir, cw * sc, ch * sc, cell, crown_c, crown_r, band, rc)
    return m, H

def frond_atlas(sp, seed=5):
    """4 fern frond cards (v0.45.0), one frond a cell, base at the cell bottom: a rachis curving a little, sp["pairs"] pinna pairs, pinna length
    following the frond outline (sp["outline"]: 'lance' widest near a third up, 'tri' widest at the base), pinna margin by sp["cut"]:
    0 = entire with a small ear (Christmas fern), 1 = wavy-lobed (sensitive fern), 2 = cut into pinnules (wood fern). Wikipedia/Commons 2026-11-03."""
    r = random.Random(seed); S = 1024; big = Image.new("RGBA", (2 * S, 2 * S), (0, 0, 0, 0))
    def rgb(c, k=1.0): return tuple(int(255 * min(1, v * k)) for v in c) + (255,)
    for cell in range(4):
        im = Image.new("RGBA", (S, S), (0, 0, 0, 0)); dr = ImageDraw.Draw(im); bend = r.uniform(-0.25, 0.25)
        pts = [(S * 0.5 + (t ** 2) * bend * S * 0.3, S * 0.99 - t * S * 0.95) for t in [i / 40 for i in range(41)]]
        stipe = sp.get("stipe", 0.25)
        dr.line(pts, fill=rgb(sp["barkcol"], 1.1), width=7)
        if sp.get("linear"):                                                  # v0.48.0 yucca (Wikipedia Hesperoyucca whipplei: leaves 20-90 cm x 0.7-2 cm, grey-green, spine tip): one stiff tapered blade a card
            nb = sp.get("fanBlades", 1)                                       # fanBlades: a fan of blades from the card base (Joshua tree: a card = a tuft of leaves)
            for q in range(nb):
                c = sp["leafcol"] if r.random() < 0.6 else sp["leafcol2"]; poly = []; ang = 0 if nb == 1 else (q / (nb - 1) - 0.5) * 1.1 + r.uniform(-0.06, 0.06)
                Lq = (1.0 if nb == 1 else r.uniform(0.75, 1.0)); x0, y0 = S * 0.5, S * 0.99; wq = S * sp["linear"] / (1 if nb == 1 else nb * 0.5)
                for side in (1, -1):
                    for i in range(41):
                        t = i / 40 if side == 1 else 1 - i / 40; d = t * S * 0.95 * Lq; w = wq * (1 - t) ** 0.7
                        poly.append((x0 + math.sin(ang) * d + side * w * math.cos(ang), y0 - math.cos(ang) * d + side * w * math.sin(ang)))
                dr.polygon(poly, fill=rgb(c, r.uniform(0.85, 1.1)))
            if nb == 1: dr.line(pts[30:], fill=(120, 90, 60, 255), width=4)  # dark spine tip
            big.paste(im, ((cell % 2) * S, (cell // 2) * S)); continue
        npair = sp["pairs"]; W = S * 0.47                                     # the card is the frond's width: pinnae reach its edges
        for q in range(npair):
            t = stipe + (1 - stipe) * (q + 0.5) / npair; k = int(t * 40); x, y = pts[k]
            f = (t - stipe) / (1 - stipe); env = (1 - f) ** 0.8 * (1.0 if sp["outline"] == "tri" else min(1.0, 0.45 + f * 2.2))
            for side in (-1, 1):
                L = W * env * r.uniform(0.9, 1.05); ang = side * (math.pi / 2 - r.uniform(0.15, 0.45)); c = sp["leafcol"] if r.random() < 0.6 else sp["leafcol2"]; col = rgb(c, r.uniform(0.9, 1.1))
                ca, sa = math.sin(ang), -math.cos(ang); poly = []
                pw = L * sp.get("pinnaW", 0.18)
                for side2 in (1, -1):
                    for i in range(25):
                        u = i / 24 if side2 == 1 else 1 - i / 24
                        w = pw * math.sin(math.pi * min(1, u * 1.1) ** 0.8)
                        if sp["cut"] == 1: w *= 0.75 + 0.25 * abs(math.cos(u * math.pi * 4))
                        if sp["cut"] == 2: w *= 0.45 + 0.55 * abs(math.cos(u * math.pi * 6))
                        if sp["cut"] == 0 and side2 == 1 and u < 0.2: w *= 1.4               # the ear at the pinna base
                        poly.append((x + ca * L * u - sa * w * side2, y + sa * L * u + ca * w * side2))
                dr.polygon(poly, fill=col)
        big.paste(im, ((cell % 2) * S, (cell // 2) * S))
    return _finish_atlas(big)
def palm(sp, seed):
    """Palms (v0.46.0): sp["stems"] stems (clustering Oenocarpus: several), each a ringed tube to its height with a slight lean; optional stilt roots
    (Socratea: sp["stilt"] = (roots, height m, spread m)); a crown of sp["fronds"] pinnate fronds from the stem top, each frond two cards
    (rising, then arching down: sp["arch"] rad more), upper fronds erect, lower ones drooping (photos). Frond length sp["frondL"] m."""
    r = random.Random(seed); m = Mesh(); UP = np.array([0, 1.0, 0]); Hmax = 0.0
    ns = r.randint(*sp["stems"])
    for s in range(ns):
        H = r.uniform(*sp["height"]) * (1.0 if s == 0 else r.uniform(0.45, 0.9)); R = sp["trunkR"] * r.uniform(0.85, 1.15)
        base = np.array([0.0, -0.2, 0.0]) if s == 0 else np.array([r.uniform(-1, 1), -0.2, r.uniform(-1, 1)]) * sp.get("clump", 0.8)
        lean = norm(np.array([r.uniform(-0.06, 0.06), 1, r.uniform(-0.06, 0.06)]) + (np.array([base[0], 0, base[2]]) * 0.08 if s else 0))
        top = base + lean * H; vv = tube(m, base, base + lean * H * 0.5, R * 1.05, R, 8, 0.0); tube(m, base + lean * H * 0.5, top, R, R * 0.85, 8, vv)
        if sp.get("stilt"):
            nr, sh, sr = sp["stilt"]
            for k in range(nr):
                a = 2 * math.pi * k / nr + r.uniform(-0.2, 0.2); foot = np.array([math.cos(a) * sr * r.uniform(0.7, 1.1), -0.1, math.sin(a) * sr * r.uniform(0.7, 1.1)])
                tube(m, base + UP * (sh * r.uniform(0.6, 1.0) + 0.2), foot, R * 0.35, R * 0.3, 5, 0.0)
        nf = r.randint(*sp["fronds"]); az0 = r.uniform(0, 6.283); crown_c = top; crown_r = np.array([sp["frondL"], sp["frondL"] * 0.6, sp["frondL"]])
        for k in range(nf):
            az = az0 + k * 2.39996; out = np.array([math.cos(az), 0, math.sin(az)]); f = k / max(1, nf - 1)
            tilt = sp["tilt"][0] + (sp["tilt"][1] - sp["tilt"][0]) * f + r.uniform(-0.15, 0.15)          # young fronds erect, old ones low
            L = sp["frondL"] * r.uniform(0.8, 1.1); w = L * sp["frondW"]; xdir = norm(np.cross(UP, out)); p0 = top.copy(); rc = random.Random(r.random()); keep = r.random() < 0.6
            for seg in range(2):
                tt = tilt + seg * sp.get("arch", 0.5); ydir = norm(out * math.sin(tt) + UP * math.cos(tt)); Ls = L * (0.55 if seg == 0 else 0.45)
                ctr = p0 + ydir * Ls * 0.5
                if keep or not LOD1: bent_card(m, ctr, xdir, ydir, w * (1.25 if LOD1 else 1.0), Ls, k % 4, crown_c, crown_r, max(1, min(NB - 1, 1 + seg * 2)), rc, (0.0, 0.55) if seg == 0 else (0.55, 1.0))
                p0 = p0 + ydir * Ls; Hmax = max(Hmax, p0[1])
        Hmax = max(Hmax, top[1])
    return m, Hmax
def spine_atlas(sp, seed=5):
    """v0.49.0 cacti (Commons photos: silver and golden cholla, hedgehog cactus): 4 cards of a spine halo, the card base at the cell bottom: a
    narrow pale band (the stem seen through its spines) and many straight spines radiating from it, densest at the middle. The card stands along
    a stem segment, so the segment reads as a fuzzy glowing cylinder from every side."""
    r = random.Random(seed); S = 1024; big = Image.new("RGBA", (2 * S, 2 * S), (0, 0, 0, 0))
    def rgb(c, k=1.0): return tuple(int(255 * min(1, v * k)) for v in c) + (255,)
    for cell in range(4):
        im = Image.new("RGBA", (S, S), (0, 0, 0, 0)); dr = ImageDraw.Draw(im); bw = S * sp.get("band", 0.30)
        dr.rectangle([S / 2 - bw / 2, 0, S / 2 + bw / 2, S], fill=rgb(sp["stemcol"]))
        for q in range(sp.get("spines", 900)):
            y = r.uniform(0.02, 0.98) * S; x = S / 2 + r.uniform(-bw / 2, bw / 2); a = r.uniform(-math.pi, math.pi); L = S * r.uniform(0.08, 0.40) * (1 - abs(y / S - 0.5) * 0.6)
            c = sp["leafcol"] if r.random() < 0.6 else sp["leafcol2"]
            dr.line([(x, y), (x + math.cos(a) * L, y + math.sin(a) * L * 0.6)], fill=rgb(c, r.uniform(0.85, 1.15)), width=3)
        big.paste(im, ((cell % 2) * S, (cell // 2) * S))
    return _finish_atlas(big)
def branched(sp, seed):
    """v0.49.0 Joshua tree, Mojave yucca, cholla, hedgehog cactus (Commons photos): a trunk that forks sp["levels"] times into sp["forks"] arms
    (rising at sp["branchAngle"] rad from upright, each arm sp["shrink"] of its parent); every arm end carries the tip: "rosette" = a ball of
    stiff linear leaf cards (Joshua tree, yucca; atlas = frond_atlas linear), or every segment carries "halo" = two crossed spine-halo cards
    along it (cacti; atlas = spine_atlas). sp["stems"]: stems from the ground (clumps)."""
    r = random.Random(seed); m = Mesh(); UP = np.array([0, 1.0, 0]); H = r.uniform(*sp["height"]); top = [0.0]
    def card_along(a, b, w, cell):
        ax = norm(b - a); L = np.linalg.norm(b - a); ref = np.array([1.0, 0, 0]) if abs(ax[0]) < 0.9 else np.array([0, 0, 1.0])
        for k in range(2):
            side = norm(np.cross(ax, ref)); side = side if k == 0 else norm(np.cross(ax, side)); nrm = norm(np.cross(side, ax))
            if (r.random() < 0.6) or not LOD1: flat_card(m, a, side, ax, w * (1.3 if LOD1 else 1.0), L, cell, list(nrm), 1)
    def rosette(p, d):
        n = r.randint(*sp["rosette"]); crown_c = p; crown_r = np.array([sp["leafL"]] * 3)
        for k in range(n):
            az = r.uniform(0, 6.283); tilt = r.uniform(*sp.get("leafTilt", (0.0, 1.4))); out = np.array([math.cos(az), 0, math.sin(az)])
            yd = norm(d * math.cos(tilt) + out * math.sin(tilt)); xd = norm(np.cross(UP if abs(yd[1]) < 0.95 else np.array([1.0, 0, 0]), yd)); L = sp["leafL"] * r.uniform(0.75, 1.1)
            keep = r.random() < 0.6; rc = random.Random(r.random())
            if keep or not LOD1: bent_card(m, p + yd * L * 0.5, xd, yd, L * sp["frondW"] * (1.3 if LOD1 else 1.0), L, r.randrange(4), crown_c, crown_r, 2, rc)
            top[0] = max(top[0], (p + yd * L)[1])
    def arm(p, d, L, R, depth, v0):
        q = p + d * L; vv = tube(m, p, q, R, R * sp.get("taper", 0.85), 7, v0); top[0] = max(top[0], q[1])
        if sp.get("tip") == "halo": card_along(p, q, R * sp.get("haloW", 7.0), r.randrange(4))
        if depth < sp["levels"] and r.random() < sp.get("forkP", 0.9):
            nf = r.randint(*sp["forks"]); az0 = r.uniform(0, 6.283)
            for k in range(nf):
                az = az0 + 2 * math.pi * k / nf + r.uniform(-0.4, 0.4); out = np.array([math.cos(az), 0, math.sin(az)]); ang = r.uniform(*sp["branchAngle"])
                nd = norm(UP * math.cos(ang) + out * math.sin(ang)); arm(q, nd, L * sp["shrink"] * r.uniform(0.8, 1.15), R * sp.get("taper", 0.85), depth + 1, vv)
        elif sp.get("tip") == "rosette": rosette(q, d)
    for s in range(r.randint(*sp.get("stems", (1, 1)))):
        base = np.array([0.0, -0.2, 0.0]) if s == 0 else np.array([r.uniform(-1, 1), -0.2, r.uniform(-1, 1)]) * sp.get("clump", 0.3)
        lean = norm(np.array([r.uniform(-0.12, 0.12), 1, r.uniform(-0.12, 0.12)]))
        arm(base, lean, H * sp["trunkF"] * (1.0 if s == 0 else r.uniform(0.5, 0.9)), sp["trunkR"] * H, 0, 0.0)
    return m, top[0]
def fern(sp, seed):
    """A fern clump: sp["fronds"] frond cards from one crown, rising then arching out (tilt sp["spread"] rad from upright); a short hidden stub
    as the bark part (the mesh format wants one)."""
    r = random.Random(seed); m = Mesh(); UP = np.array([0, 1.0, 0])
    Lf = r.uniform(*sp["height"]); tube(m, np.array([0, -0.05, 0.0]), np.array([0, 0.02, 0.0]), 0.008, 0.006, 4, 0.0)
    crown_c = np.array([0, Lf * 0.3, 0]); crown_r = np.array([Lf * 0.8, Lf * 0.6, Lf * 0.8]); n = r.randint(*sp["fronds"]); az0 = r.uniform(0, 6.283); H = 0.0
    for k in range(n):
        az = az0 + 2 * math.pi * k / n + r.uniform(-0.3, 0.3); out = np.array([math.cos(az), 0, math.sin(az)]); tilt = r.uniform(*sp["spread"])
        ydir = norm(out * math.sin(tilt) + UP * math.cos(tilt)); xdir = norm(np.cross(UP, out)); L = Lf * r.uniform(0.75, 1.1); w = L * sp["frondW"]
        ctr = ydir * L * 0.5 + np.array([0, 0.03, 0]); H = max(H, ctr[1] + ydir[1] * L * 0.5)
        keep = r.random() < 0.6; rc = random.Random(r.random())
        if keep or not LOD1: bent_card(m, ctr, xdir, ydir, w * (1.3 if LOD1 else 1.0), L, r.randrange(4), crown_c, crown_r, 1, rc)
    return m, H

def write_meshbin(m, path, prefix, tex):
    n = len(m.P); f = lambda arr: np.array(arr, "<f4").tobytes()
    out = [struct.pack("<i", n), f(m.P), f(m.N), f(m.T), f(m.UV), np.zeros((n, 4), "<i4").tobytes(), np.tile(np.array([1, 0, 0, 0], "<f4"), (n, 1)).tobytes()]
    def s(x): bb = x.encode(); return struct.pack("<i", len(bb)) + bb
    keys = sorted(m.parts.keys(), key=lambda k: (k != "bark", str(k))); out.append(struct.pack("<i", len(keys))); tris = 0
    for k in keys:
        if k == "bark":
            props = {"ColorMetalTexture": TEXDIR + "\\%sBark_cm.dds" % tex, "NormalGlossTexture": TEXDIR + "\\%sBark_ng.dds" % tex}
            out += [s("%s_Bark" % prefix), s("MESH"), struct.pack("<i", len(props))] + [s(a) + s(b) for a, b in props.items()]
        else:
            band = k[1]; props = {"ColorMetalTexture": TEXDIR + "\\%sLeaf_cm.dds" % tex, "NormalGlossTexture": TEXDIR + "\\%sLeaf_ng.dds" % tex, "AlphamaskTexture": TEXDIR + "\\%sLeaf_alphamask.dds" % tex}
            if BANDS[band][0] > 0: props["user:WindScale"] = repr(BANDS[band][0]); props["user:WindFrequency"] = repr(BANDS[band][1])
            out += [s("%s_Leaf_B%d" % (prefix, band)), s("ALPHA_MASKED"), struct.pack("<i", len(props))] + [s(a) + s(b) for a, b in props.items()]
        out += [s(""), s(""), struct.pack("<i", len(m.parts[k])), np.array(m.parts[k], "<i4").tobytes()]; tris += len(m.parts[k]) // 3
    open(path, "wb").write(b"".join(out))
    I = np.array(m.parts.get("bark", []), int).reshape(-1, 3); P = np.array(m.P); N = np.array(m.N)          # probe: bark faces out (single-sided MESH)
    c = np.cross(P[I[:, 1]] - P[I[:, 0]], P[I[:, 2]] - P[I[:, 0]]); front = float(((c * N[I].mean(1)).sum(1) > 0).mean()) if len(I) else 1.0
    return {"verts": n, "tris": tris, "parts": len(keys), "bark_tris": len(I), "bark_front_share": round(front, 3)}

if __name__ == "__main__":
    info = {}
    for key, sp in SPECIES.items():
        if ONLY and key not in ONLY: continue
        SH = sp.get("form") == "shrub"
        CF = sp.get("form") == "conifer"
        FN = sp.get("form") == "fern" or sp.get("form") == "palm"
        PM = sp.get("form") == "palm"
        HC = sp.get("form") == "herbcone"                                    # a herb with one central stalk and a cone of side branches (Cannabis): conifer mesh, compound-leaf cards
        CF = CF or HC
        BR = sp.get("form") == "branched"                                    # v0.49.0 Joshua tree, yucca, cacti
        cm, ng, am, al = (spine_atlas(sp) if sp.get("tip") == "halo" else frond_atlas(sp)) if BR else frond_atlas(sp) if FN else broadleaf_atlas(sp) if SH else needle_atlas(sp) if (CF and not HC) or sp.get("leaf") == "needles" else (foliage_atlas(sp) if sp.get("leaf", "bipinnate") == "bipinnate" else compound_atlas(sp))
        for nm, img, k in (("cm", cm, "cm"), ("ng", ng, "ng"), ("alphamask", am, "bc4")):
            Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "%sLeaf_%s_preview.png" % (key, nm)))
            K.write_dds(os.path.join(OUT, "%sLeaf_%s.dds" % (key, nm)), img, k)
        bcm, bng = bark_tex(sp)
        for nm, img, k in (("cm", bcm, "cm"), ("ng", bng, "ng")):
            Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, "%sBark_%s_preview.png" % (key, nm)))
            K.write_dds(os.path.join(OUT, "%sBark_%s.dds" % (key, nm)), img, k)
        info[key + "_leaf_alpha_coverage"] = float((al > 0.5).mean())
        runs = [(i, seed, False) for i, seed in enumerate((41, 42, 43))] + ([(3, 41, True)] if sp.get("bareVariant") else [])
        for i, seed, bare in runs:                                            # bareVariant: the 1st tree again without leaves (dry season)
            mm, H = branched(sp, seed) if BR else palm(sp, seed) if PM else fern(sp, seed) if FN else shrub(sp, seed) if SH else conifer(sp, seed) if CF else tree(sp, seed, bare); name = ("HS_%s_%d" % (key, i + 1) if not bare else "HS_%s_Bare" % key) + ("_LOD1" if LOD1 else ""); info[name] = write_meshbin(mm, os.path.join(OUT, name + ".bin"), name, key); info[name]["height"] = H; print(name, info[name])
    print("leaf alpha coverage", {k: round(v, 3) for k, v in info.items() if k.endswith("coverage")})
    json.dump(info, open(os.path.join(OUT, "tree_info.json"), "w"), indent=1)
