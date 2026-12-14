using System; using System.Globalization; using System.IO;
using HopelessBiosphere.Core;
namespace HopelessBiosphere
{
    /// <summary>HopelessBiosphere.cfg: "key = value" lines. Written with the defaults if missing, so nothing has to be switched on.</summary>
    static class SeabedConfig
    {
        static int Version(string text)
        {
            foreach (var raw in text.Split('\n')) { var l = raw.Trim(); if (l.StartsWith("defaults.version")) { int v; if (int.TryParse(l.Substring(l.IndexOf('=') + 1).Trim(), out v)) return v; } }
            return 1;
        }
        const string Defaults =
@"# HopelessBiosphere settings. Depths in metres below the water surface (Hopeless Water's sea and lakes), slopes in degrees.
# These are GAME values, set a little past the published ones so kelp and seagrass are easier to find (published value in brackets).
defaults.version = 35
kelp.min = 2
# kelp to 40 m (published 30 m)
kelp.max = 40
seagrass.min = 0.5
seagrass.light = 0.11
# water clarity 0.07 1/m: seagrass to 31.5 m (published example 0.15 1/m: 14.7 m)
water.kd = 0.07
# rock (kelp) from 10 deg (was 15): seagrass and kelp share the shallow floor evenly (measured), bare walls above 70 deg (was 60)
rock.slope = 10
max.slope = 70
# kelp where the water's annual mean is 5-24 C (published 5-20 C)
kelp.tmin = 5
kelp.tmax = 24
# fresh lake bed on ground flatter than this
lake.slope = 15
# kelp canopy: giant kelp reaching the surface from kelp.canopy.top to kelp.canopy.bottom m (published 3-30 m; bands are built per 2 m
# from 4 to 30 m), a low Laminaria canopy above and a thinner kelp park below; chance per item spot (0-1)
kelp.canopy.top = 4
kelp.canopy.bottom = 30
kelp.density = 1
# 3D eelgrass patches on seagrass: chance per item spot (0-1)
seagrass.density = 1
# cockle shells on bare sand: chance per item spot (0-1)
shell.density = 1
lake.plants.density = 1
# shore strip: from this many m above the water to this many m under it; sand beach under beach.slope deg, pebbles to shingle.slope deg
# (published: sand beach faces 2-10 % = 1.1-5.7 deg, USGS OFR 82-537; gravel beaches are steeper)
beach.top = 2.5
beach.bottom = 0.5
beach.slope = 6
shingle.slope = 20
# salt marsh (salt sea only): up to marsh.top m above the water on shore flatter than marsh.slope deg; tall cordgrass up to marsh.low m
marsh.top = 1
marsh.low = 0.3
marsh.slope = 2
marsh.density = 1
# ice shore: REMOVED in v0.38.0 (ice belongs to Hopeless Water); the ice.* keys below are read but not used
ice.mean = 0
ice.depth = 2
ice.boulders = 0.3
# coral reef: on reef rock in salt water whose annual mean is coral.min.c to coral.max.c C, from 0.5 m to coral.depth m
coral.min.c = 20
coral.max.c = 30
coral.depth = 30
# coral zones (NOAA NCRMP West Hawaii depth bins, the data the reef patches are counted in): crest patch above coral.crest m (shallow 0-6 m),
# slope patch to coral.slope m (mid 6-18 m), deep patch below (18-30 m)
coral.crest = 6
coral.slope = 18
coral.density = 1
# deep-sea floor: soft bottom deeper than deep.depth m is pale calcareous ooze
deep.depth = 200
# land biomes (1 on, 0 off): dry ground takes the ground materials of its biome (from Hopeless Water's climate); off: the game's own land
land.on = 1
# forests follow the land biomes (1 on, 0 off): the game's tree map is made from the biomes, so trees stand in forests, few in savanna and
# chaparral, none in grassland, tundra and desert; off: Keen's tree map (trees where Keen painted them)
forest.on = 1
# our own savanna (1 on, 0 off): long-grass and short-grass ground with grass cards made from our 3D Serengeti grasses, and our trees
# (4 acacias, marula, baobab, desert date, myrrh) and shrubs as the game's trees and bushes. Off: the savanna keeps the game's dry grass and trees.
savanna.on = 1
# chance that an item spot (the game's: ~1 per 290 m2) on long-grass savanna gets a tree / a shrub (sum at most 1); on the short-grass plain, a shrub
savanna.trees = 0.7
savanna.shrubs = 0.2
savanna.plainshrubs = 0.25
# our own boreal forest (1 on, 0 off): moss floor and meadow ground with cards of our horsetail, cloudberry, bluejoint and cotton-grass, and our
# black/white spruce, paper birch, aspen, balsam poplar, tamarack and boreal shrubs. Off: the game's moss and grass ground with Keen's forest trees.
boreal.on = 1
# chance per item spot: trees and shrubs on the moss floor; trees and shrubs in openings
boreal.trees = 0.75
boreal.shrubs = 0.2
boreal.opentrees = 0.15
boreal.openshrubs = 0.45
# our own deciduous forest (1 on, 0 off): leaf-litter and herb-layer ground with cards of our ferns, sedge, wildrye and forbs, and our trees
# in the measured NETN mix (maples, oaks, tulip tree, beech, birch, white pine, hemlock). Off: the game's ground with Keen's forest trees.
deciduous.on = 1
# chance per item spot: trees and shrubs on leaf litter; trees and shrubs in the herb layer
deciduous.trees = 0.85
deciduous.shrubs = 0.1
deciduous.herbtrees = 0.55
deciduous.herbshrubs = 0.3
# our own tropical rain forest (1 on, 0 off): litter and herb ground with palm-seedling and fern cards, and our trees and palms in the
# measured BCI (Panama) mix. Off: the game's ground with Keen's dense forest.
tropical.on = 1
# chance per item spot: trees and shrubs on the litter floor; trees and shrubs in herb patches
tropical.trees = 0.9
tropical.shrubs = 0.08
tropical.herbtrees = 0.6
tropical.herbshrubs = 0.3
# v0.53.0 stands: tropical trees a hectare (BCI ~430 stems/ha >= 10 cm), grouped in stands with openings
tropical.treesperha = 430
# our own temperate rain forest (1 on, 0 off): moss floor and fern layer with sword fern, deer fern, oxalis and woodrush cards, and our trees
# in the measured NCCN Olympic mix (hemlock, Sitka spruce, redcedar, Douglas-fir, silver fir, bigleaf maple, alder, cascara). Off: Keen's dense forest.
temperate.on = 1
# chance per item spot: trees and shrubs on the moss floor; trees and shrubs in the fern layer
temperate.trees = 0.85
temperate.shrubs = 0.12
temperate.herbtrees = 0.5
temperate.herbshrubs = 0.35
# our own tundra (1 on, 0 off): moist shrub-tussock tundra and dry dwarf-shrub heath with cottongrass, sedge, blueberry, Labrador tea, lingonberry,
# crowberry, mountain avens, heather and lichen cards, and dwarf birch and willows, in the measured mix of the NPS Arctic Network plots. No trees.
# Off: the game's tundra ground.
tundra.on = 1
# chance per item spot: shrubs on the shrub tundra; low shrubs on the heath
tundra.shrubs = 0.8
tundra.heathshrubs = 0.15
# our own cold desert (1 on, 0 off): sagebrush steppe and salt desert ground with cheatgrass, bluegrass, needle-and-thread, wheatgrass, ricegrass and
# balsamroot cards, big and black sagebrush, bitterbrush, shadscale, greasewood, winterfat and a rare Utah juniper, in the measured mix of the Dinosaur
# NM plots. Off: the game's dry ground.
colddesert.on = 1
# chance per item spot: junipers and sagebrush-steppe shrubs; salt-desert shrubs
colddesert.trees = 0.03
colddesert.shrubs = 0.85
colddesert.saltshrubs = 0.7
# our own grassland (1 on, 0 off): mixed-grass prairie upland and swale ground with little bluestem, threadleaf sedge, needle-and-thread, grama,
# wheatgrass, bluegrass and scurfpea cards, and prairie shrubs (prairie rose, leadplant, fringed sage...) in the measured mix of the Wind Cave NP
# plots. No trees. Off: the game's grass ground.
grassland.on = 1
# chance per item spot: prairie shrubs on the upland and in the swales
grassland.shrubs = 0.5
grassland.swaleshrubs = 0.5
# our own hot desert (1 on, 0 off): creosote-scrub and wash ground with galleta, brome and needlegrass cards, our shrubs and cacti, Joshua trees and
# yuccas, and the wash trees, in the measured mix of the Joshua Tree NP plots. Off: the game's bare desert ground.
desert.on = 1
# chance per item spot: yuccas/Joshua trees and shrubs on the scrub; wash trees and shrubs in the washes
desert.trees = 0.08
desert.shrubs = 0.8
desert.washtrees = 0.45
desert.washshrubs = 0.4
# our own chaparral (1 on, 0 off): shrub-stand and grass-opening ground with oat, brome, melic, mustard and yucca cards, and our shrubs in the
# measured mix of the Santa Monica Mountains plots (chamise, ceanothus, laurel sumac, scrub oak, toyon...). Off: the game's ground and Keen's trees.
chaparral.on = 1
# chance per item spot: tall shrubs and low shrubs in the shrub stands; tall shrubs and low shrubs in the grass openings
chaparral.trees = 0.85
chaparral.shrubs = 0.12
chaparral.grasstrees = 0.15
chaparral.grassshrubs = 0.3
# wild cannabis (v0.44.1): a rare plant on vegetated ground everywhere (not snow or ice); chance per item spot (GAME CHOICE 0.01)
cannabis.on = 1
cannabis.chance = 0.01
# stand generator (v0.53.0, 1 on, 0 off): item spots per m2 (Keen 0.0034) made into stands of trees with openings and shrubs.
# Off: the game's own spots and draws again. stands.spots: 0.08 gives the measured tropical density (more spots = more ground queries)
stands.on = 1
stands.spots = 0.08
# plants under water sway with the swell (1 on, 0 off): the foliage wind follows the wave motion at the camera's depth
surge.sway = 1
# fish bend with a body wave on the GPU (measured swim kinematics; 0 = stiff fish). Changes only fish models.
fish.swim = 1
# GPU animal crowd (v0.54.0, 1 on, 0 off): animals drawn by the GPU from a baked walk clip (game instance buffers + VAT).
# Off: the crowd shader branch is not added and /bio crowd draws nothing. The fish wave is not changed by this switch.
crowd.on = 1
# wild animals (v0.56.0, 1 on, 0 off): animals appear by themselves in their biome at measured densities within 1000 m (deer in the
# deciduous biome, wolves in the boreal). Off: only the /bio crowd test draws animals.
crowd.wild = 1
# auto cities (v0.68.0, 1 on, 0 off): cities of 10-100 buildings appear by themselves where people would build them (one place per
# 469 km2, sizes by Zipf's law, near fresh water as Kummu et al. 2011 measured), spawned once when you come within 4 km and kept in
# the world. Off: no new cities are placed (cities already built stay); /bio city still works; their residents start only for
# /bio city.
cities.auto = 1
# fish ecosystem (1 on, 0 off): fish live, eat, grow, spawn and die in the water you visit (FishBase values); off: no wild fish
fish.eco = 1
# fish.timeBoost: not used since v0.38.1 (the fish follow the shared season clock of Hopeless Water)
fish.timeBoost = 4380
# most wild fish shown around the camera at once
fish.visible = 300
# bottom animals (urchins, sea stars, anemones, sea cucumbers, sponges...) from the food web's biomass, shown near the camera: most at once (0 = none)
benthos.visible = 600
";
        const int DefaultsVersion = 35;   // must equal defaults.version in the text above (was left at 6 through v13: new keys were never written)
        public static void Load(string path, SeabedSettings s)
        {
            // the file is ours: written with the defaults, and rewritten when the defaults change (an older defaults.version)
            string text = File.Exists(path) ? File.ReadAllText(path) : null;
            if (text == null || Version(text) < DefaultsVersion)
            {
                try { if (text != null) File.Copy(path, path + ".v" + Version(text) + ".bak", true); File.WriteAllText(path, Defaults); Plugin.Log("settings file written with defaults v" + DefaultsVersion); } catch { }
                text = Defaults;
            }
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim(); if (line.Length == 0 || line[0] == '#') continue;
                int eq = line.IndexOf('='); if (eq < 0) continue;
                string k = line.Substring(0, eq).Trim(); float v;
                if (!float.TryParse(line.Substring(eq + 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) continue;
                switch (k)
                {
                    case "kelp.min": s.KelpMinDepth = v; break;          case "kelp.max": s.KelpMaxDepth = v; break;
                    case "seagrass.min": s.SeagrassMinDepth = v; break;  case "seagrass.light": s.SeagrassLightFraction = v; break;
                    case "water.kd": s.WaterKd = v; break;               case "rock.slope": s.RockSlopeDeg = v; break;
                    case "max.slope": s.MaxSlopeDeg = v; break;
                    case "kelp.tmin": s.KelpMinTempC = v; break;          case "kelp.tmax": s.KelpMaxTempC = v; break;
                    case "lake.slope": s.LakeBedMaxSlopeDeg = v; break;
                    case "kelp.canopy.top": s.KelpCanopyTop = v; break;   case "kelp.canopy.bottom": s.KelpCanopyBottom = v; break;
                    case "kelp.density": s.KelpDensity = v; break;           case "seagrass.density": s.SeagrassDensity = v; break;     case "shell.density": s.ShellDensity = v; break;     case "lake.plants.density": s.LakePlantDensity = v; break;
                    case "beach.top": s.BeachTop = v; break;               case "beach.bottom": s.BeachBottom = v; break;
                    case "beach.slope": s.BeachSandSlopeDeg = v; break;     case "shingle.slope": s.ShingleSlopeDeg = v; break;
                    case "marsh.top": s.MarshTop = v; break;                case "marsh.low": s.MarshLowTop = v; break;
                    case "marsh.slope": s.MarshSlopeDeg = v; break;          case "marsh.density": s.MarshDensity = v; break;
                    case "ice.mean": s.IceMeanC = v; break;                  case "ice.depth": s.IceFastDepth = v; break;
                    case "ice.boulders": s.IceBoulderDensity = v; break;
                    case "coral.min.c": s.CoralMinC = v; break;              case "coral.max.c": s.CoralMaxC = v; break;
                    case "coral.depth": s.CoralMaxDepth = v; break;          case "coral.crest": s.CoralCrestDepth = v; break;          case "coral.slope": s.CoralSlopeDepth = v; break;          case "coral.density": s.CoralDensity = v; break;
                    case "deep.depth": s.DeepMinDepth = v; break;
                    case "surge.sway": s.SurgeSway = v != 0; break;
                    case "land.on": s.LandOn = v != 0; break;
                    case "forest.on": s.ForestOn = v != 0; break;
                    case "savanna.on": s.SavannaOn = v != 0; break;
                    case "savanna.trees": s.SavannaTrees = (float)v; break;
                    case "savanna.shrubs": s.SavannaShrubs = (float)v; break;
                    case "savanna.plainshrubs": s.SavannaPlainShrubs = (float)v; break;
                    case "boreal.on": s.BorealOn = v != 0; break;
                    case "boreal.trees": s.BorealTrees = (float)v; break;
                    case "boreal.shrubs": s.BorealShrubs = (float)v; break;
                    case "boreal.opentrees": s.BorealOpenTrees = (float)v; break;
                    case "boreal.openshrubs": s.BorealOpenShrubs = (float)v; break;
                    case "deciduous.on": s.DeciduousOn = v != 0; break;
                    case "deciduous.trees": s.DeciduousTrees = (float)v; break;
                    case "deciduous.shrubs": s.DeciduousShrubs = (float)v; break;
                    case "deciduous.herbtrees": s.DeciduousHerbTrees = (float)v; break;
                    case "deciduous.herbshrubs": s.DeciduousHerbShrubs = (float)v; break;
                    case "tropical.on": s.TropicalOn = v != 0; break;
                    case "tropical.trees": s.TropicalTrees = (float)v; break;
                    case "tropical.shrubs": s.TropicalShrubs = (float)v; break;
                    case "tropical.herbtrees": s.TropicalHerbTrees = (float)v; break;
                    case "tropical.herbshrubs": s.TropicalHerbShrubs = (float)v; break;
                    case "temperate.on": s.TemperateOn = v != 0; break;
                    case "temperate.trees": s.TemperateTrees = (float)v; break;
                    case "temperate.shrubs": s.TemperateShrubs = (float)v; break;
                    case "temperate.herbtrees": s.TemperateHerbTrees = (float)v; break;
                    case "temperate.herbshrubs": s.TemperateHerbShrubs = (float)v; break;
                    case "tundra.on": s.TundraOn = v != 0; break;
                    case "tundra.shrubs": s.TundraShrubs = (float)v; break;
                    case "tundra.heathshrubs": s.TundraHeathShrubs = (float)v; break;
                    case "colddesert.on": s.ColdDesertOn = v != 0; break;
                    case "colddesert.trees": s.ColdDesertTrees = (float)v; break;
                    case "colddesert.shrubs": s.ColdDesertShrubs = (float)v; break;
                    case "colddesert.saltshrubs": s.ColdDesertSaltShrubs = (float)v; break;
                    case "grassland.on": s.GrasslandOn = v != 0; break;
                    case "grassland.shrubs": s.GrasslandShrubs = (float)v; break;
                    case "grassland.swaleshrubs": s.GrasslandSwaleShrubs = (float)v; break;
                    case "desert.on": s.DesertOn = v != 0; break;
                    case "desert.trees": s.DesertTrees = (float)v; break;
                    case "desert.shrubs": s.DesertShrubs = (float)v; break;
                    case "desert.washtrees": s.DesertWashTrees = (float)v; break;
                    case "desert.washshrubs": s.DesertWashShrubs = (float)v; break;
                    case "chaparral.on": s.ChaparralOn = v != 0; break;
                    case "chaparral.trees": s.ChaparralTrees = (float)v; break;
                    case "chaparral.shrubs": s.ChaparralShrubs = (float)v; break;
                    case "chaparral.grasstrees": s.ChaparralGrassTrees = (float)v; break;
                    case "chaparral.grassshrubs": s.ChaparralGrassShrubs = (float)v; break;
                    case "cannabis.on": s.CannabisOn = v != 0; break;
                    case "cannabis.chance": s.CannabisChance = (float)v; break;
                    case "stands.on": s.StandsOn = v != 0; break;
                    case "stands.spots": s.StandsSpots = (float)v; break;
                    case "tropical.treesperha": s.TropicalTreesPerHa = (float)v; break;
                    case "fish.swim": s.FishSwim = v != 0; break;
                    case "crowd.on": s.CrowdOn = v != 0; break;
                    case "crowd.wild": s.CrowdWild = v != 0; break;
                    case "cities.auto": s.CitiesAuto = v != 0; break;
                    case "fish.eco": s.FishEco = v != 0; break;
                    case "fish.timeBoost": s.FishTimeBoost = Math.Max(1f, (float)v); break;
                    case "fish.visible": s.FishVisible = Math.Max(0, Math.Min(1000, (int)v)); break;
                    case "benthos.visible": s.BenthosVisible = Math.Max(0, Math.Min(3000, (int)v)); break;
                    case "defaults.version": continue;   // the file's own version line (v0.23.1: was reported as unknown)
                    default: Plugin.Log("settings: unknown key '" + k + "' ignored"); Probe.Count("settings.unknown_keys"); continue;
                }
                Probe.Set("settings." + k, v.ToString(CultureInfo.InvariantCulture));
            }
        }
    }
}
