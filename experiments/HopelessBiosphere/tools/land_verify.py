# land_verify.py - off-game check of the land plants as the game will load them (v0.43.0; all LAND grounds v0.44.0). Reads the shipped files, not the generator:
#  V1 every model a land collection names (Mod/Data/HopelessBiosphere_Land.sbc) is in Mod/Models with its _LOD1 and _LOD2, and its LOD
#     chain (read from the .mwm bytes) names those files; every class has the same subtype as a collection.
#  V2 every texture any land model names (Textures\Land\...) is in Mod/Textures/Land.
#  V3 our ground materials (template sbc) have foliage cards, all present, all in the 512 card format (cm 349680 / ng 349700 bytes, the
#     sizes of the cordgrass cards the game already draws), colour and normal arrays the same length.
#  V4 every material landcover.csv names is a game material or ours with a fallback (Core/LandCover.cs), and the savanna mix uses ours.
# usage: python3 land_verify.py <seabed dir>
import sys, os, re, glob
S = sys.argv[1]; fails = 0
def check(name, ok, detail):
    global fails; print(("PASS " if ok else "FAIL ") + name + "  " + detail); fails += 0 if ok else 1
sbc = open(os.path.join(S, "Mod/Data/HopelessBiosphere_Land.sbc")).read()
models = re.findall(r'<Item TypeId="\w+" SubtypeId="(HS_\w+)" Weight', sbc)
cols = re.findall(r'PhysicalModelCollectionDefinition</TypeId><SubtypeId>(\w+)<', sbc); classes = re.findall(r'MyObjectBuilder_(?:Trees|DestroyableItems)</TypeId><SubtypeId>(\w+)<', sbc)
bad = []
for m in models:
    for suf in ("", "_LOD1", "_LOD2"):
        if not os.path.exists(os.path.join(S, "Mod/Models", m + suf + ".mwm")): bad.append(m + suf + " missing")
    if os.path.exists(os.path.join(S, "Mod/Models", m + ".mwm")):
        b = open(os.path.join(S, "Mod/Models", m + ".mwm"), "rb").read()
        for suf in ("_LOD1", "_LOD2"):
            if ("Models\\" + m + suf).encode() not in b: bad.append(m + " has no LOD " + suf)
check("V1 land models with LOD1 + billboard, LOD chains, classes = collections", not bad and models and sorted(cols) == sorted(classes),
      "%d models, collections %s, classes %s%s" % (len(models), cols, classes, ("; " + "; ".join(bad[:8])) if bad else ""))
need = set()
for m in models:
    for suf in ("", "_LOD1", "_LOD2"):
        p = os.path.join(S, "Mod/Models", m + suf + ".mwm")
        if os.path.exists(p): need |= {x.decode() for x in re.findall(rb"Textures\\Land\\[\w\-]+\.dds", open(p, "rb").read())}
miss = [t for t in sorted(need) if not os.path.exists(os.path.join(S, "Mod", t.replace("\\", "/")))]
check("V2 every texture the land models name is installed", need and not miss, "%d textures named, missing: %s" % (len(need), miss[:6]))
tpl = open(os.path.join(S, "Data/HopelessBiosphere_VoxelMaterials.template.sbc")).read(); res = []
land = tpl[tpl.find("<!-- LAND BEGIN"):tpl.find("<!-- LAND END")]
grounds = re.findall(r"<SubtypeId>(HS_\w+)</SubtypeId>", land)
for name in grounds:
    i = tpl.find("<SubtypeId>%s</SubtypeId>" % name); blk = tpl[i:tpl.find("</VoxelMaterial>", i)] if i >= 0 else ""
    col = re.findall(r"<Color>\{FOLDER\}\\(.+?)</Color>", blk); nrm = re.findall(r"<Normal>\{FOLDER\}\\(.+?)</Normal>", blk); probs = []
    if not col or len(col) != len(nrm): probs.append("arrays %d/%d" % (len(col), len(nrm)))
    for f, size in [(c, 349680) for c in col] + [(n, 349700) for n in nrm]:
        p = os.path.join(S, f.replace("\\", "/"))
        if not os.path.exists(p): probs.append("missing " + f)
        elif os.path.getsize(p) != size: probs.append("%s %d bytes" % (f, os.path.getsize(p)))
    res.append("%s %d cards%s" % (name, len(col), (" " + ", ".join(probs[:4])) if probs else ""))
    if i < 0 or probs: res.append("BAD")
check("V3 our land grounds (LAND block): foliage cards present, 512 card format", grounds and "BAD" not in res, "; ".join(r for r in res if r != "BAD"))
lc = [l.split(",") for l in open(os.path.join(S, "Data/landcover.csv")) if l.strip() and not l.startswith("#") and not l.startswith("mix,")]
vox = open(os.path.join(os.environ.get("SE_CONTENT", "/mnt/user-data/uploads/Content"), "Data/VoxelMaterials_planetary.sbc")).read()
game = set(re.findall(r"<SubtypeId>([^<]+)</SubtypeId>", vox)); lcs = open(os.path.join(S, "Core/LandCover.cs")).read()
fb = dict(re.findall(r'\{ "(HS_\w+)", "([^"]+)" \}', lcs)); bad = []
for r in lc:
    m = r[1]
    if m.startswith("HS_"):
        if m not in fb or fb[m] not in game or "<SubtypeId>%s</SubtypeId>" % m not in tpl: bad.append(m)
    elif m not in game: bad.append(m)
sav = [r[1] for r in lc if r[0] == "savanna"]; bor = [r[1] for r in lc if r[0] == "boreal"]
check("V4 landcover materials exist (ours with game fallbacks); savanna, boreal, deciduous, tropical, temperate rain forest, chaparral, desert, grassland, cold desert and tundra use our grounds", not bad and "HS_SavannaLong" in sav and "HS_SavannaShort" in sav
      and "HS_BorealFloor" in bor and "HS_BorealMeadow" in bor and "HS_DeciduousFloor" in [r[1] for r in lc if r[0] == "deciduous"]
      and "HS_TropicalFloor" in [r[1] for r in lc if r[0] == "tropical_rain"] and "HS_TemperateFloor" in [r[1] for r in lc if r[0] == "temperate_rain"]
      and "HS_TemperateHerb" in [r[1] for r in lc if r[0] == "temperate_rain"]
      and "HS_ChaparralFloor" in [r[1] for r in lc if r[0] == "shrubland"] and "HS_ChaparralGrass" in [r[1] for r in lc if r[0] == "shrubland"]
      and "HS_DesertScrub" in [r[1] for r in lc if r[0] == "desert"] and "HS_DesertWash" in [r[1] for r in lc if r[0] == "desert"]
      and "HS_PrairieUpland" in [r[1] for r in lc if r[0] == "grassland"] and "HS_PrairieSwale" in [r[1] for r in lc if r[0] == "grassland"]
      and "HS_SageSteppe" in [r[1] for r in lc if r[0] == "cold_desert"] and "HS_SaltDesert" in [r[1] for r in lc if r[0] == "cold_desert"]
      and "HS_TundraShrub" in [r[1] for r in lc if r[0] == "tundra"] and "HS_TundraHeath" in [r[1] for r in lc if r[0] == "tundra"], "savanna: %s; boreal: %s; bad: %s; fallbacks %s" % (sav, bor, bad, fb))
cfg = open(os.path.join(S, "Game/SeabedConfig.cs")).read(); li = open(os.path.join(S, "Game/LandItems.cs")).read()
can = [m for m in models if m.startswith("HS_Cannabis_")]
check("V5 wild cannabis: class HS_Cannabis with its models, settings in the defaults, added to vegetated mappings", "HS_Cannabis" in cols and len(can) == 3
      and "cannabis.on = 1" in cfg and "case \"cannabis.chance\"" in cfg and "AddCannabis(maps" in li, "models %s" % can)
print("LAND VERIFY " + ("PASS" if fails == 0 else "FAIL (%d)" % fails)); sys.exit(1 if fails else 0)
