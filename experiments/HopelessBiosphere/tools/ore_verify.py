# ore_verify.py (HopelessBiosphere, 2026-11-02) - every Mod/Ore/<planet>.hbore against the game's own map of that planet: the file's Keen
# hashes equal the hashes of Keen's ore channel now (else the plugin keeps Keen's ores on that planet), its faces unpack to its own hashes,
# and each ore's amount (texels of all its values, from the planet's OreMappings) stays within 1 % of Keen's. (saved tool)
# usage: python3 ore_verify.py <Mod/Ore dir> <Content/Data/PlanetDataFiles dir> <Content/Data/PlanetGeneratorDefinitions.sbc>      exit code = number of failures
import sys, os, re, glob, struct, gzip, numpy as np
DEF = open(sys.argv[3], encoding='utf-8-sig').read()
def ores_of(planet):
    i = DEF.find('<SubtypeId>%s</SubtypeId>' % planet); d = DEF[i:DEF.find('</Definition>', i)]
    m = {}
    for v, t in re.findall(r'<Ore Value="(\d+)" Type="(.*?)"', d): m.setdefault(t.split('_')[0], []).append(int(v))
    return m
from PIL import Image
FACES = ["front", "back", "left", "right", "up", "down"]
def hhash(b):
    i = np.arange(b.size, dtype=np.uint64); w = (i * np.uint64(0x9E3779B1)) & np.uint64(0xFFFFFFFF)
    return int(np.sum((b.ravel().astype(np.uint64) + np.uint64(1)) * w, dtype=np.uint64))
fails = 0
for f in sorted(glob.glob(os.path.join(sys.argv[1], "*.hbore"))):
    p = os.path.basename(f)[:-6]; raw = open(f, "rb").read(); assert raw[:6] == b"HBORE1"
    res = struct.unpack_from("<i", raw, 6)[0]; hk = struct.unpack_from("<6Q", raw, 10); ho = struct.unpack_from("<6Q", raw, 58)
    body = gzip.decompress(raw[106:]); ours = [np.frombuffer(body, np.uint8, res * res, k * res * res) for k in range(6)]
    keen = [np.array(Image.open(os.path.join(sys.argv[2], p, x + "_mat.png")).convert("RGB"))[..., 2] for x in FACES]
    ok_k = all(hhash(keen[k]) == hk[k] for k in range(6)); ok_o = all(hhash(ours[k]) == ho[k] for k in range(6))
    K = np.bincount(np.concatenate([k.ravel() for k in keen]), minlength=256); O = np.bincount(np.concatenate([o.ravel() for o in ours]), minlength=256)
    om = ores_of(p); worst = max((abs(O[vs].sum() - K[vs].sum()) / max(1, K[vs].sum()), o) for o, vs in om.items())
    ok = ok_k and ok_o and worst[0] < 0.01; fails += not ok
    print("%s %-9s Keen's map matches: %s; faces read back: %s; ore amounts: worst %s off by %.2f %%" % ("PASS" if ok else "FAIL", p, ok_k, ok_o, worst[1], 100 * worst[0]))
sys.exit(fails)
