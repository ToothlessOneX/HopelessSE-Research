# retexture_template.py - point voxel materials of Data/HopelessBiosphere_VoxelMaterials.template.sbc at a scan texture set from
# tools/make_scan_set.sh, and add the v0.21 rock materials. Idempotent (run it again after a change). (saved tool, 2026-11-01)
# The 9 near/far texture tags take {FOLDER}\Mod\Textures\Voxels\<Set>_ForAxisXZ[_Far]_{cm,ng,add}.dds; a SimpleTilingSetup block is
# removed (the loose settings apply, as for HS_Shingle) and InitialScale = tile / 2 (near tile = InitialScale x 2 m, measured).
import re, sys
T = "Data/HopelessBiosphere_VoxelMaterials.template.sbc"
TILE = {"SeaSand": 2.2, "SeagrassSand": 3.0, "BeachSand": 3.0, "KelpRock": 4.0, "CircRock": 4.0, "LakeRock": 4.0, "LakeBed": 3.0}   # = make_scan_set.sh
USE = {"HS_SeabedSand": "SeaSand", "HS_Seagrass": "SeagrassSand", "HS_Beach": "BeachSand", "HS_LakeBed": "LakeBed",
       "HS_KelpReef": "KelpRock", "HS_KelpReefMid": "KelpRock", "HS_KelpReefDeep": "KelpRock",
       "HS_SubtidalRock": "CircRock", "HS_LakeRock": "LakeRock"}
for b in range(6, 30, 2): USE["HS_KelpCanopy%02d" % b] = "KelpRock"
s = open(T, encoding="utf-8").read()
NEW = {"HS_SubtidalRock": "sea floor rock: rock outside the kelp depths, cliffs, rock too warm or cold for kelp (scan Rock062, ambientCG CC0)",
       "HS_LakeRock": "steep lake sides: boulders with lake-bed silt in the gaps (scan Rocks007, ambientCG CC0)"}
for sid, why in NEW.items():
    if "<SubtypeId>%s</SubtypeId>" % sid in s: continue
    m = re.search(r'\t\t<VoxelMaterial [^>]*> <!-- HS_Shingle .*?</VoxelMaterial>\n', s, re.S)
    blk = m.group(0)
    blk = re.sub(r"<!-- HS_Shingle .*?-->", "<!-- %s (HopelessBiosphere, v0.21): %s -->" % (sid, why), blk, count=1)
    blk = blk.replace("<SubtypeId>HS_Shingle</SubtypeId>", "<SubtypeId>%s</SubtypeId>" % sid)
    blk = re.sub(r"<MaterialTypeName>.*?</MaterialTypeName>", "<MaterialTypeName>Rock</MaterialTypeName>", blk)
    blk = re.sub(r"<MinedOreRatio>.*?</MinedOreRatio>", "<MinedOreRatio>5</MinedOreRatio>", blk)
    blk = re.sub(r"<DamagedMaterial>.*?</DamagedMaterial>", "<DamagedMaterial>Stone</DamagedMaterial>", blk)
    blk = blk.replace("Sand_02_Thumbnail", "EarthStone_Thumbnail")
    i = s.rindex("\t</VoxelMaterials>"); s = s[:i] + blk + s[i:]
def fix(m):
    blk = m.group(0); sid = re.search(r"<SubtypeId>(.*?)</SubtypeId>", blk).group(1)
    if sid not in USE: return blk
    st = USE[sid]; base = r"{FOLDER}\Mod\Textures\Voxels\%s_ForAxisXZ" % st
    for tag, suf in (("ColorMetalXZnY", "_cm"), ("NormalGlossXZnY", "_ng"), ("ExtXZnY", "_add")):
        blk = re.sub(r"<%s>.*?</%s>" % (tag, tag), lambda _: "<%s>%s%s.dds</%s>" % (tag, base, suf, tag), blk)
        for far in ("Far1", "Far2"):
            blk = re.sub(r"<%s%s>.*?</%s%s>" % (tag, far, tag, far), lambda _: "<%s%s>%s_Far%s.dds</%s%s>" % (tag, far, base, suf, tag, far), blk)
    blk = re.sub(r"\s*<SimpleTilingSetup>.*?</SimpleTilingSetup>", "", blk, flags=re.S)
    blk = re.sub(r"\s*<InitialDistance>.*?</InitialDistance>", "", blk)
    sc = "<InitialScale>%.3f</InitialScale> <!-- %s tile %.1f m = InitialScale x 2 m -->" % (TILE[st] / 2, st, TILE[st])
    if "<InitialScale>" in blk: blk = re.sub(r"<InitialScale>.*?</InitialScale>( <!--.*?-->)?", lambda _: sc, blk)
    else: blk = re.sub(r"(\t*)<ExtDetailScale>(.*?)</ExtDetailScale>", lambda mm: "%s<ExtDetailScale>%s</ExtDetailScale>\n%s%s" % (mm.group(1), mm.group(2), mm.group(1), sc), blk, count=1)
    return blk
s = re.sub(r"\t\t<VoxelMaterial .*?</VoxelMaterial>\n", fix, s, flags=re.S)
s = s.replace("Terrain textures are the vanilla Sand_02 and Stone ones;", "Terrain textures: our own (v0.21: photo scans from ambientCG, CC0, tools/make_scan_set.sh) except the coral and marsh sets;")
open(T, "w", encoding="utf-8").write(s)
left = re.findall(r"<SubtypeId>(HS_\w+)</SubtypeId>", s)
print(len(left), "materials;", sum(1 for x in left if x in USE), "on scan sets; vanilla textures still in:",
      sorted(set(re.findall(r"<SubtypeId>(HS_\w+)</SubtypeId>(?:(?!</VoxelMaterial>).)*?>Textures\\Voxels\\(?!.*Thumbnail)", s, re.S))))
