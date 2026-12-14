# render_savanna.py - a preview of our savanna as the game will fill it (v0.43.0), from the SHIPPED files: the tree/shrub .mwm read back by
# Keen's importer (their .dump), with their LOD chain chosen by distance as the game does (LOD1 / billboard switch distances in each model),
# their own DDS textures; the grass cards of our two ground materials (Mod/Textures/Land/Cards).
# Placement follows the game's rules as measured: item spots at random, 0.0034 per m2 (MyWorldEnvironmentDefinition.FromLegacyPlanet);
# one weighted draw per spot from the mapping's densities (savanna.trees / savanna.shrubs on long grass, savanna.plainshrubs on the plain);
# the model by its weight in the collection (Mod/Data/HopelessBiosphere_Land.sbc).
# NOT the game's: the ground is a flat colour (Keen's Grass_old texture is not here), and the foliage cards stand as upright cards facing the
# camera at FOLIAGE_PER_M2 per m2 (GAME CHOICE stand-in; the game's own foliage count per voxel triangle was not measured). Light as render_landplant.
# PLACE=<items.csv> GROUND=<ground.f32> (2026-11-03, stand generator prototype): the items and the real ground from Tests/StandGenSim
#   (Keen's EarthLike surface, 201 x 201 heights at 1 m; items x east, z north, y up, kind, slope); trees sunk by 0.4 m x tan(slope) + 0.05 m
#   (the plugin's sink rule). Without them: the old flat ground and random spots.
# usage: python3 render_savanna.py <seabed dir> <dir with .dump files> <out.png>
import sys, os, re, math, struct, numpy as np, moderngl
from PIL import Image, ImageDraw
S, DD, OUT = sys.argv[1], sys.argv[2], sys.argv[3]
FOLIAGE_PER_M2 = float(os.environ.get("FOLIAGE_PER_M2", "1.2")); SPOTS = 0.0034
# BIOME env (v0.44.0): which of our biomes. Densities = the plugin defaults (Core/SeabedPlan.cs); card sets/sizes = tools/gen_land_materials.py.
# "plain" = the second ground (savanna short-grass plain, boreal meadow): (trees, shrubs) a spot there.
BIOME = os.environ.get("BIOME", "savanna")
CFG = {"savanna": dict(cls=("HS_SavannaTrees", "HS_SavannaShrubs"), main=(0.7, 0.2), plain=(0.0, 0.25),
                       cards=(("SavannaLong", (1.4, 2.5), 14), ("SavannaShort", (1.2, 1.0), 12)), ground=((0.50, 0.42, 0.26), (0.56, 0.50, 0.32))),
       "boreal": dict(cls=("HS_BorealTrees", "HS_BorealShrubs"), main=(0.75, 0.2), plain=(0.15, 0.45),
                      cards=(("BorealFloor", (1.0, 1.5), 8), ("BorealMeadow", (1.0, 1.5), 8)), ground=((0.27, 0.31, 0.16), (0.40, 0.42, 0.22))),
       "deciduous": dict(cls=("HS_DeciduousTrees", "HS_DeciduousShrubs"), main=(0.85, 0.1), plain=(0.55, 0.3),
                      cards=(("DeciduousFloor", (1.0, 1.0), 8), ("DeciduousHerb", (1.0, 1.2), 8)), ground=((0.34, 0.26, 0.16), (0.30, 0.36, 0.18))),
       "tropical": dict(cls=("HS_TropicalTrees", "HS_TropicalShrubs"), main=(0.9, 0.08), plain=(0.6, 0.3),
                      cards=(("TropicalFloor", (1.0, 1.4), 6), ("TropicalHerb", (1.0, 1.4), 6)), ground=((0.36, 0.24, 0.14), (0.26, 0.30, 0.14))),
       "temperate": dict(cls=("HS_TemperateTrees", "HS_TemperateShrubs"), main=(0.85, 0.12), plain=(0.5, 0.35),
                      cards=(("TemperateFloor", (1.6, 1.4), 6), ("TemperateHerb", (1.6, 1.4), 8)), ground=((0.26, 0.30, 0.14), (0.24, 0.32, 0.14))),
       "tundra": dict(cls=("HS_TundraShrubs", "HS_TundraShrubs"), main=(0.0, 0.8), plain=(0.0, 0.15), plaincls=("HS_TundraShrubs", "HS_TundraHeathShrubs"), plainmain=(0.0, 0.15),
                      cards=(("TundraShrub", (1.4, 0.7), 10), ("TundraHeath", (1.3, 0.4), 8)), ground=((0.36, 0.40, 0.26), (0.52, 0.50, 0.40))),
       "colddesert": dict(cls=("HS_ColdDesertTrees", "HS_SageShrubs"), main=(0.03, 0.85), plain=(0.0, 0.7), plaincls=("HS_ColdDesertTrees", "HS_SaltShrubs"), plainmain=(0.0, 0.7),
                      cards=(("SageSteppe", (2.4, 1.0), 10), ("SaltDesert", (1.0, 1.0), 6)), ground=((0.62, 0.58, 0.48), (0.70, 0.66, 0.56))),
       "grassland": dict(cls=("HS_PrairieShrubs", "HS_PrairieShrubs"), main=(0.0, 0.5), plain=(0.0, 0.5),
                      cards=(("PrairieUpland", (1.0, 2.0), 8), ("PrairieSwale", (1.0, 1.2), 8)), ground=((0.46, 0.44, 0.30), (0.42, 0.46, 0.30))),
       "desert": dict(cls=("HS_DesertTrees", "HS_DesertShrubs"), main=(0.08, 0.8), plain=(0.0, 0.4), plaincls=("HS_DesertWashTrees", "HS_DesertShrubs"), plainmain=(0.45, 0.4),
                      cards=(("DesertScrub", (1.0, 1.0), 8), ("DesertWash", (1.0, 1.0), 6)), ground=((0.62, 0.52, 0.40), (0.72, 0.64, 0.50))),
       "chaparral": dict(cls=("HS_ChaparralTrees", "HS_ChaparralShrubs"), main=(0.85, 0.12), plain=(0.15, 0.3),
                      cards=(("ChaparralFloor", (1.2, 1.0), 6), ("ChaparralGrass", (1.2, 1.2), 8)), ground=((0.46, 0.40, 0.30), (0.56, 0.50, 0.34)))}[BIOME]
TREES, SHRUBS = CFG["main"]; PTREES, PLAIN = CFG.get("plainmain", CFG["plain"])   # v0.49.0 plainmain/plaincls: the second ground has its own classes (desert washes)
sbc = open(os.path.join(S, "Mod/Data/HopelessBiosphere_Land.sbc")).read(); MATS = open(os.path.join(S, "Data/HopelessBiosphere_VoxelMaterials.template.sbc")).read()
def coll(name):
    i = sbc.find("<SubtypeId>%s</SubtypeId></Id>\n        <Items>" % name); blk = sbc[i:sbc.find("</Items>", i)]
    return [(m, float(w)) for m, w in re.findall(r'SubtypeId="(HS_\w+)" Weight="([\d.]+)"', blk)]
TREE_C, SHRUB_C = coll(CFG["cls"][0]), coll(CFG["cls"][1]); PTREE_C = coll(CFG.get("plaincls", CFG["cls"])[0])
def geom(path):
    b = open(path, "rb").read(); o = 0; n = struct.unpack_from("<i", b, o)[0]; o += 4
    P = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12; N = np.frombuffer(b, "<f4", n * 3, o).reshape(n, 3); o += n * 12
    UV = np.frombuffer(b, "<f4", n * 2, o).reshape(n, 2); o += n * 8 + n * 16
    k = struct.unpack_from("<i", b, o)[0]; o += 4; parts = []
    for _ in range(k):
        ws, wf = struct.unpack_from("<ff", b, o); o += 8; ni = struct.unpack_from("<i", b, o)[0]; o += 4; parts.append((ws, np.frombuffer(b, "<i4", ni, o))); o += ni * 4
    return P, N, UV, parts
Wd, Ht = 1600, 900
ctx = moderngl.create_standalone_context(backend="egl"); fbo = ctx.framebuffer(ctx.renderbuffer((Wd, Ht), 4, samples=0), ctx.depth_renderbuffer((Wd, Ht)))
TX = {}
def tex(rel, comps):
    if rel in TX: return TX[rel]
    im = Image.open(os.path.join(S, "Mod", rel)).convert("RGBA" if comps == 4 else "L")
    t = ctx.texture(im.size, comps, im.tobytes()); t.build_mipmaps(); t.filter = (moderngl.LINEAR_MIPMAP_LINEAR, moderngl.LINEAR); TX[rel] = t; return t
white = ctx.texture((1, 1), 1, b"\xff")
prog = ctx.program(vertex_shader="""
#version 330
uniform mat4 VP; in vec3 p; in vec3 n; in vec2 uv; in vec4 inst; in float iy; out vec3 wn; out vec2 vuv; out vec3 wp;
void main(){ float c = cos(inst.w), s = sin(inst.w); vec3 q = vec3(c * p.x + s * p.z, p.y, -s * p.x + c * p.z) * inst.y + vec3(inst.x, iy, inst.z);
 wn = vec3(c * n.x + s * n.z, n.y, -s * n.x + c * n.z); vuv = uv; wp = q; gl_Position = VP * vec4(q, 1.0); }""", fragment_shader="""
#version 330
uniform sampler2D cm, am; uniform vec3 cam; in vec3 wn; in vec2 vuv; in vec3 wp; out vec4 o;
void main(){ if (texture(am, vuv).r < 0.5) discard; vec3 N = normalize(wn); vec3 L = normalize(vec3(0.4, 0.8, 0.3));
 float d = abs(dot(N, L)) * 0.8 + max(dot(N, L), 0.0) * 0.2; vec3 c = pow(texture(cm, vuv).rgb, vec3(2.2));
 vec3 lit = c * (vec3(0.30, 0.34, 0.40) + vec3(1.05, 1.0, 0.92) * d);
 float f = clamp((length(wp - cam) - 150.0) / 1200.0, 0.0, 0.6); lit = mix(lit, vec3(0.62, 0.70, 0.80), f);
 o = vec4(pow(lit, vec3(1.0/2.2)), 1.0); }""")
cards_prog = ctx.program(vertex_shader="""
#version 330
uniform mat4 VP; uniform vec3 cam; uniform vec2 size; in vec2 corner; in vec4 inst; out vec2 vuv; out vec3 wp;
void main(){ vec3 base = vec3(inst.x, inst.w, inst.y); vec3 f = base - cam; f.y = 0.0; vec3 r = normalize(vec3(-f.z, 0.0, f.x) + 1e-5);
 vec3 q = base + r * (corner.x - 0.5) * size.x * inst.z + vec3(0.0, corner.y * size.y * inst.z, 0.0);
 vuv = vec2(corner.x, 1.0 - corner.y); wp = q; gl_Position = VP * vec4(q, 1.0); }""", fragment_shader="""
#version 330
uniform sampler2D cm; uniform vec3 cam; in vec2 vuv; in vec3 wp; out vec4 o;
void main(){ vec4 t = texture(cm, vuv); if (t.a < 0.5) discard; vec3 c = pow(t.rgb, vec3(2.2)) * (vec3(0.30, 0.34, 0.40) + vec3(1.05, 1.0, 0.92) * 0.75);
 float f = clamp((length(wp - cam) - 150.0) / 1200.0, 0.0, 0.6); c = mix(c, vec3(0.62, 0.70, 0.80), f); o = vec4(pow(c, vec3(1.0/2.2)), 1.0); }""")
floor = ctx.program(vertex_shader="""
#version 330
uniform mat4 VP; in vec3 p; out vec3 wp; void main(){ wp = p; gl_Position = VP * vec4(p, 1.0); }""", fragment_shader="""
#version 330
uniform vec3 cam; uniform vec3 G0; uniform vec3 G1; in vec3 wp; out vec4 o;
float h(vec2 p){ return fract(sin(dot(floor(p), vec2(12.9898, 78.233))) * 43758.5453); }
void main(){ float plain = step(0.5, h(wp.xz / 40.0)); vec3 c = mix(G0, G1, plain) * (0.9 + 0.1 * h(wp.xz * 3.0));
 float f = clamp((length(wp - cam) - 150.0) / 1200.0, 0.0, 0.6); c = mix(c, vec3(0.62, 0.70, 0.80), f); o = vec4(c, 1.0); }""")
def is_plain(x, z):                                                           # same 40 m patch hash as the floor shader (long grass vs plain)
    fx, fz = math.floor(x / 40.0), math.floor(z / 40.0); v = math.sin(fx * 12.9898 + fz * 78.233) * 43758.5453; return (v - math.floor(v)) >= 0.5
def persp(f, a, n, fa):
    t = 1 / math.tan(math.radians(f) / 2); return np.array([[t / a, 0, 0, 0], [0, t, 0, 0], [0, 0, (fa + n) / (n - fa), 2 * fa * n / (n - fa)], [0, 0, -1, 0]], "f4")
def look(e, c, u):
    f = c - e; f /= np.linalg.norm(f); s = np.cross(f, u); s /= np.linalg.norm(s); uu = np.cross(s, f)
    m = np.eye(4, dtype="f4"); m[0, :3], m[1, :3], m[2, :3] = s, uu, -f; m[:3, 3] = -m[:3, :3] @ e; return m
MODELS = {}
def model(name):
    if name in MODELS: return MODELS[name]
    P, N, UV, parts = geom(os.path.join(DD, name + ".dump")); vb = ctx.buffer(np.hstack([P, N, UV]).astype("f4").tobytes())
    mw = open(os.path.join(S, "Mod/Models", name + ".mwm"), "rb").read(); texs = [x.decode() for x in re.findall(rb"Textures\\Land\\[\w\-]+\.dds", mw)]
    cmn = [t for t in texs if t.endswith("_cm.dds")]; amn = [t for t in texs if t.endswith("_alphamask.dds")]
    out = []
    for (ws, idx) in parts:
        bark = ws == 0 and any("Bark" in t for t in cmn) and not name.endswith("_LOD2")
        if name.endswith("_LOD2"): cmt = [t for t in cmn if "Imp" in t][0]; amt = [t for t in amn if "Imp" in t][0]
        elif bark: cmt = [t for t in cmn if "Bark" in t][0]; amt = None
        else: cmt = [t for t in cmn if "Leaf" in t][0]; amt = [t for t in amn if "Leaf" in t][0]
        out.append((cmt.replace("\\", "/"), amt.replace("\\", "/") if amt else None, ctx.buffer(idx.astype("i4").tobytes())))
    MODELS[name] = (vb, out, float(P[:, 1].max())); return MODELS[name]
rng = np.random.default_rng(11); AREA = 500.0
PLACE, GROUND = os.environ.get("PLACE"), os.environ.get("GROUND")
if GROUND:
    HG = np.fromfile(GROUND, "<f4").reshape(201, 201)          # [north index][east index], heights at 1 m, -100..100 m
    def hat(x, z):
        fx, fz = np.clip(np.asarray(x) + 100, 0, 199.999), np.clip(np.asarray(z) + 100, 0, 199.999); i, j = fx.astype(int), fz.astype(int); tx, tz = fx - i, fz - j
        return (HG[j, i] * (1 - tx) + HG[j, i + 1] * tx) * (1 - tz) + (HG[j + 1, i] * (1 - tx) + HG[j + 1, i + 1] * tx) * tz
else:
    hat = lambda x, z: np.zeros_like(np.asarray(x, dtype=float))
inst = {}
def pick(c, u):
    tot = sum(w for _, w in c); acc = 0
    for m, w in c:
        acc += w / tot
        if u <= acc: return m
    return c[-1][0]
counts = {"trees": 0, "shrubs": 0, "empty": 0}
if PLACE:
    import csv
    rows = list(csv.DictReader(open(PLACE))); nspots = len(rows); AREA = 200.0
    for r in rows:
        x, z, y, sl = float(r["x"]), -float(r["z"]), float(r["y"]), float(r["slope_deg"])     # north -> -z (camera looks north along -z)
        if r["kind"] == "tree": m = pick(TREE_C, rng.random()); counts["trees"] += 1; y -= 0.4 * math.tan(math.radians(sl)) + 0.05
        else: m = pick(SHRUB_C, rng.random()); counts["shrubs"] += 1
        inst.setdefault(m, []).append((x, rng.uniform(0.85, 1.15), z, rng.uniform(0, 6.283), y))
    if GROUND: HG = HG[::-1].copy()                            # rows north -> -z as the items
else:
    nspots = rng.poisson(SPOTS * AREA * AREA); spots = rng.uniform(-AREA / 2, AREA / 2, (nspots, 2)) + np.array([0, -AREA / 2 + 20])
    for x, z in spots:
        u = rng.random(); plain = is_plain(x, z)
        tr, sh = (PTREES, PLAIN) if plain else (TREES, SHRUBS)
        if u < tr: m = pick(PTREE_C if plain else TREE_C, rng.random()); counts["trees"] += 1
        elif u < tr + sh: m = pick(SHRUB_C, rng.random()); counts["shrubs"] += 1
        else: counts["empty"] += 1; continue
        inst.setdefault(m, []).append((x, rng.uniform(0.85, 1.15), z, rng.uniform(0, 6.283), 0.0))
def draw(cam, tgt):
    VP = persp(55, Wd / Ht, 0.1, 3000) @ look(cam, tgt, np.array([0, 1.0, 0]))
    fbo.use(); ctx.clear(0.62, 0.74, 0.88); ctx.enable(moderngl.DEPTH_TEST); ctx.disable(moderngl.CULL_FACE)
    if GROUND:
        xs = np.arange(201) - 100.0; X, Z = np.meshgrid(xs, xs); V = np.stack([X, HG, Z], -1)
        a, b, c, d = V[:-1, :-1], V[:-1, 1:], V[1:, 1:], V[1:, :-1]; tri = np.concatenate([np.stack([a, b, c], 2), np.stack([a, c, d], 2)], 0).reshape(-1, 3)
        fl = ctx.buffer(tri.astype("f4").tobytes())
    else:
        fl = ctx.buffer(np.array([[-2000, 0, -2000], [2000, 0, -2000], [2000, 0, 2000], [-2000, 0, -2000], [2000, 0, 2000], [-2000, 0, 2000]], "f4").tobytes())
    floor["VP"].write(VP.T.tobytes()); floor["cam"].value = tuple(cam); floor["G0"].value = CFG["ground"][0]; floor["G1"].value = CFG["ground"][1]; ctx.vertex_array(floor, [(fl, "3f", "p")]).render()
    prog["VP"].write(VP.T.tobytes()); prog["cam"].value = tuple(cam); prog["cm"].value = 0; prog["am"].value = 1
    lodsw = lambda m: (40.0, 200.0) if m in [t for t, _ in TREE_C] else (20.0, 80.0)
    drawn = {0: 0, 1: 0, 2: 0}
    for m, lst in inst.items():
        for x, sc, z, rot, iy in lst:
            d = math.hypot(x - cam[0], z - cam[2]); a, b = lodsw(m); lv = 0 if d < a else 1 if d < b else 2; drawn[lv] += 1
            nm = m + ("" if lv == 0 else "_LOD1" if lv == 1 else "_LOD2"); vb, parts, H = model(nm)
            ib = ctx.buffer(np.array([x, sc, z, rot, iy], "f4").tobytes())
            for cmt, amt, idx in parts:
                tex(cmt, 4).use(0); (tex(amt, 1) if amt else white).use(1)
                ctx.vertex_array(prog, [(vb, "3f 3f 2f", "p", "n", "uv"), (ib, "4f 1f/i", "inst", "iy")], idx).render(instances=1)
    # foliage cards: long-grass cards on long ground, short-grass cards on the plain, within the game's foliage distance (~ Far1 cards end; GAME CHOICE 60 m here)
    quad = ctx.buffer(np.array([[0, 0], [1, 0], [1, 1], [0, 0], [1, 1], [0, 1]], "f4").tobytes())
    cards_prog["VP"].write(VP.T.tobytes()); cards_prog["cam"].value = tuple(cam); cards_prog["cm"].value = 0
    R = 60.0; n = rng.poisson(FOLIAGE_PER_M2 * math.pi * R * R / 2); ang = rng.uniform(-math.pi * 0.75, -math.pi * 0.25, n); rad = R * np.sqrt(rng.uniform(0.002, 1, n))
    px, pz = cam[0] + np.cos(ang) * rad, cam[2] + np.sin(ang) * rad
    for (setname, size, count), plainset in zip(CFG["cards"], (False, True)):
        cards_prog["size"].value = size
        # v0.49.0: thin each set by its own FoliageDensity from the generated material (stand-in rate = density 5, Keen's Grass)
        dm = re.search(r"HS_%s</SubtypeId>.*?<FoliageDensity>([\d.]+)<" % setname, MATS, re.S); keep = rng.random(n) < (float(dm.group(1)) / 5.0 if dm else 1.0)
        sel = np.array([is_plain(x, z) == plainset for x, z in zip(px, pz)]) & keep
        if GROUND: sel &= (np.abs(px) < 99.5) & (np.abs(pz) < 99.5)        # cards only on the measured ground
        which = rng.integers(0, count, n)
        for k in range(count):
            mk = sel & (which == k)
            if not mk.any(): continue
            t = tex("Textures/Land/Cards/%s_%02d_cm.dds" % (setname, k + 1), 4); t.use(0)
            ib = ctx.buffer(np.stack([px[mk], pz[mk], rng.uniform(0.8, 1.2, mk.sum()), hat(px[mk], pz[mk]) - 0.05], 1).astype("f4").tobytes())
            ctx.vertex_array(cards_prog, [(quad, "2f", "corner"), (ib, "4f/i", "inst")]).render(instances=int(mk.sum()))

    return drawn
views = []
CAMS = ((np.array([0.0, 1.8, 25.0]), np.array([0.0, 3.0, -100.0]), "eye height 1.8 m"), (np.array([0.0, 30.0, 60.0]), np.array([0.0, 0.0, -150.0]), "from 30 m up"))
if GROUND:
    g0 = float(hat(0.0, 60.0)); CAMS = ((np.array([0.0, g0 + 1.8, 60.0]), np.array([0.0, g0 + 3.0, -40.0]), "eye height 1.8 m"), (np.array([0.0, float(HG.max()) + 30.0, 98.0]), np.array([0.0, float(np.median(HG)), -60.0]), "from 30 m over the highest ground"))
for cam, tgt, lab in CAMS:
    drawn = draw(cam, tgt); views.append((Image.frombytes("RGB", (Wd, Ht), fbo.read(components=3)).transpose(Image.FLIP_TOP_BOTTOM), lab, dict(drawn)))
img = Image.new("RGB", (Wd, Ht * 2)); [img.paste(v[0], (0, i * Ht)) for i, v in enumerate(views)]; dr = ImageDraw.Draw(img)
for i, v in enumerate(views): dr.text((8, i * Ht + 22), v[1] + ": drawn LOD0 %d, LOD1 %d, billboard %d" % (v[2][0], v[2][1], v[2][2]), fill=(0, 0, 0))
dr.text((8, 8), BIOME + " preview from the shipped models/cards; %d item spots in %.0f x %.0f m: %d trees, %d shrubs, %d empty; foliage %.1f/m2 (stand-in), cards to 60 m" %
        (nspots, AREA, AREA, counts["trees"], counts["shrubs"], counts["empty"], FOLIAGE_PER_M2), fill=(0, 0, 0))
img.save(OUT); print("wrote", OUT, counts, [v[2] for v in views])
