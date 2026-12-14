// HopelessBiosphere - pure placement plan (no game types). Decides which seabed material a submerged point gets,
// from the water above it (Hopeless Water's sea or lake), the depth of that water, and the slope.
// Values and their sources:
//  - Kelp (Macrocystis pyrifera) grows on rocky reef to 30 m deep. Aquarium of the Pacific species page.
//  - Seagrass lives down to the depth that gets about 11 % of surface light (Duarte 1991, cited in
//    Aarhus University DCE note 2018 "Light requirements of marine rooted macrophytes").
//    Depth limit z = ln(1/0.11) / Kd (Beer-Lambert). Kd is a setting; 0.15 1/m (clear coastal water) gives 14.7 m.
//  - Slope split between soft bottom (sand, seagrass) and rock (kelp): setting, default 15 degrees.
//  - Kelp and seagrass are marine: they go only under a salt sea. Fresh lakes get a bare bed for now.
//  - Giant kelp prefers water above 5 C and below 20 C (starthrower.org giant kelp review; the upper limit tied to the low
//    nitrogen of warm water); its oxygen production falls above 17.5 C (Fleischman, Bolton & Rothman 2020, J Appl Phycol 32).
//    Our water temperature: Hopeless Water's climate grid, the annual mean at the sea surface (air over the sea, used as the
//    water's mean temperature -- our adjustment, the manifest has no separate water temperature).
using System;
namespace HopelessBiosphere.Core
{
    public enum SeabedKind { None = 0, Seagrass = 1, Kelp = 2, Sand = 3, LakeBed = 4, Beach = 7, Shingle = 8, SaltMarsh = 9, IceShore = 11, CoralReef = 12, DeepOoze = 13, SubtidalRock = 28, LakeRock = 29 }   // 5, 6: kelp depth bands; 10: low marsh (materials)
    public enum WaterKind { Dry = 0, FreshSea = 1, SaltSea = 2, Lake = 3, Other = 4 }

    /// <summary>Defaults are GAME values (owner, 2026-10-31: "enhance the numbers a bit to allow for kelp and other features to be more
    /// prevalent under water as this is a game and that is a visual choice"). The published value each one starts from is beside it.
    /// Measured on EarthLike's front face with Water's manifest (sea floor to 60 m): published values give seagrass 9.9 %, kelp 4.6 %;
    /// these give seagrass 23.0 %, kelp 31.1 % (Tests/Tune).</summary>
    public sealed class SeabedSettings
    {
        public bool CitiesAuto = true;                            // v0.68.0 cities placed by themselves where they make sense (Game/Cities.cs)
        public bool CrowdWild = true;                             // v0.56.0 wild animals by biome and measured density (Game/Wild.cs)
        public bool CrowdOn = true;                               // v0.54.0 GPU animal crowd (Game/Crowd.cs + the crowd branch in FishShader)
        public bool FishSwim = true;                              // fish bend with the body wave on the GPU (FishShader); off: stiff fish
        public bool FishEco = true;                               // the fish ecosystem (Core/FishEco, Game/FishWorld); off: no wild fish
        public float FishTimeBoost = 4380f;                       // GAME CHOICE: sim seconds per real second (one fish year in two hours)
        public int BenthosVisible = 600;                          // GAME CHOICE: most bottom-animal objects shown at once (v0.24.0; one object is a clump of 1-8)
        public int FishVisible = 300;                             // GAME CHOICE: most wild fish shown at once (v0.22.0: was 40; the food web expects thousands in 40 m)
        public float KelpMinDepth = 2f;                           // published: 2 m (below the surf)
        public float KelpMaxDepth = 40f;                          // published: to 30 m (Aquarium of the Pacific); "prefers depths less than 40 m" (starthrower)
        public float SeagrassMinDepth = 0.5f;                     // published: surf zone above
        public float SeagrassLightFraction = 0.11f;               // published: 11 % of surface light (Duarte 1991)
        public float WaterKd = 0.07f;                             // published example 0.15 1/m (clear coastal water, 14.7 m); game: clearer water, 31.5 m
        public float RockSlopeDeg = 10f;                          // game: 10 (published-based 15; 8 in v0.4). Measured by AREA on EarthLike's front face
                                                                  // (Tests/Tune, floor to 60 m): 8 -> seagrass 23.0 %, kelp 31.1 %; 10 -> 26.5 %, 26.1 % (even); 15 -> 33.2 %, 16.9 %
        public float MaxSlopeDeg = 70f;                           // game: 70 (was 60); steeper walls stay bare
        public float LakeBedMaxSlopeDeg = 15f;                    // fresh lake sediment on ground flatter than this (its own limit, not the kelp rock slope)
        public float KelpMinTempC = 5f, KelpMaxTempC = 24f;       // published: above 5 C, below 20 C (starthrower; Fleischman et al. 2020: falls above 17.5 C); game: to 24 C
        // Kelp canopy (2026-11-01, owner: "kelp also forms canopies"): giant kelp (Macrocystis) 3-30 m deep, most 6-30 m (Sanctuary SIMoN);
        // fronds reaching the surface spread into dense mats (LibreTexts 15.3). Each 2 m depth band has its own patch model whose canopy lies
        // 0.4 m under the water at the band's top (tools/make_kelpcanopy.py), so the bands are fixed at 2 m from 4 m. Shallower and deeper:
        // the low Laminaria canopy (stipe ~1-1.5 m, frond to 1 m; MarLIN), thinning to a "park" below the giant kelp.
        public const float KelpCanopyBase = 4f, KelpCanopyStep = 2f; public const int KelpCanopyBands = 13;   // 4-6 m ... 28-30 m (the built models)
        public float KelpCanopyTop = 4f;                          // game: giant kelp from 4 m (published 3 m; a 4 m band is the shallowest model)
        public float KelpCanopyBottom = 30f;                      // published: to 30 m (SIMoN)
        // Shore (2026-10-31, step 4): the strip around the water line. Published: sand beach faces slope 2-10 % (1.1-5.7 deg; USGS OFR
        // 82-537, Estero Bay), and beach slope rises with grain size (Bascom 1951; Wiegel 1964, same report): gravel beaches are steeper.
        public float BeachTop = 2.5f;                             // game: shore material up to 2.5 m above the water (a typical berm height)
        public float BeachBottom = 0.5f;                          // game: and down to 0.5 m under it (seagrass starts at 0.5 m)
        public float BeachSandSlopeDeg = 6f;                      // published: sand faces to 5.7 deg; game: sand under 6 deg
        public float ShingleSlopeDeg = 20f;                       // game: pebbles from 6 to 20 deg; steeper shore stays vanilla (rock)
        // Salt marsh (2026-10-31): smooth cordgrass grows "between the low- and high-tide marks"; the tall form on low ground flooded every
        // day, the short form on slightly higher ground (Chesapeake Bay Program). Marshes and mud flats are the flattest shores (flatter than
        // sand beach faces, 1.1-5.7 deg above). The game has no tide: the water line stands for mean sea level.
        public float MarshTop = 1.0f;                             // game: marsh up to 1 m above the water (a 2 m tidal range: mean high water at +1 m)
        public float MarshLowTop = 0.3f;                          // game: the tall-form (low marsh) band from the water line to 0.3 m above it
        public float MarshSlopeDeg = 2f;                          // game: marsh on shore flatter than 2 deg (the flattest part of the sand-beach range goes to marsh)
        public float MarshDensity = 1f;                           // game: chance that an item spot on marsh gets a 3D cordgrass stand
        // Ice shore (2026-10-31): where the water freezes every winter, landfast ice pushes and scours the shore: sea-ice push piles cobbles and
        // boulders into ridges (Beaufort Sea: a ridge ~4 m high, 300 m long; Arctic 35(2) 1982); keels scour the inner shelf (USGS, SE Canadian
        // Beaufort Sea: mean scour ~0.3 m deep, over 2 m at most). Water shallower than the winter ice is thick freezes to the bottom each year
        // (bottomfast ice), so no perennial plants grow there.
        public float IceMeanC = 0f;                               // game: an ice shore where the water's annual mean is at or below 0 C (fresh water freezes at 0 C, sea water at -1.8 C)
        public float IceFastDepth = 2f;                           // game: down to 2 m (about the thickness of first-year landfast ice): boulder-strewn flat, no seagrass
        public float IceBoulderDensity = 0.3f;                    // game: chance that an item spot on the ice shore gets a 3D boulder group
        // Coral reef (2026-10-31): reef-building corals cannot tolerate water below 18 C and grow best at 23-29 C (NOAA Ocean Service,
        // "coralwaters"); mostly in the light zone to ~30 m (NOAA coral tutorial). Here on reef rock (the kelp slopes) in warm salt water;
        // soft bottom keeps its seagrass and sand. Measured on EarthLike's front face (Water's climate; its warmest sea floor is 22.2 C):
        // from 23 C no coral at all; from 22 C 3.1 % of the floor to 60 m; from 20 C 11.2 % (kelp keeps 10.0 %); from 18 C 14.8 %.
        public float CoralMinC = 20f, CoralMaxC = 30f;            // game: from 20 C (published: survives above 18, best 23-29); to 30 C
        public float CoralMinDepth = 0.5f, CoralMaxDepth = 30f;   // published: light zone to ~30 m
        // Zones (2026-11-01, owner: "coral forms canopies"; "not all coral is canopy"): elkhorn thickets on the reef crest shallower than 6 m
        // (NOAA Fisheries, Acropora palmata); table corals (A. hyacinthus) 1-25 m (Wikipedia) shading the reef under them; below that no canopy.
        public float CoralCrestDepth = 6f;                        // published: reef crest and fore reef shallower than 6 m (elkhorn)
        public float CoralSlopeDepth = 18f;                       // v0.34.0: NOAA NCRMP depth bins (Mid >6-18 m, Deep >18-30 m), the data the
                                                                  // rebuilt West Hawaii patches are counted in (tools/make_coralpatch.py); was 25 (A. hyacinthus)
        public float CoralDensity = 1f;                           // game: chance that an item spot on coral reef gets a colony group
        // Deep-sea floor (2026-10-31): the deep ocean begins around 200 m, where light dwindles (NOAA Ocean Exploration); soft bottom there is
        // pale calcareous ooze (white; very common above the calcite compensation depth, ~4500 m: Sand Atlas, Globigerina ooze).
        public float DeepMinDepth = 200f;                         // published: ~200 m
        public bool LandOn = true;
        public bool SavannaOn = true;                             // v0.43.0 our savanna ground, grass cards and plants (Game/LandItems.cs)
        public float SavannaTrees = 0.7f, SavannaShrubs = 0.2f, SavannaPlainShrubs = 0.25f;   // chance per item spot
        public bool BorealOn = true;                              // v0.44.0 our boreal ground, cards and plants
        public float BorealTrees = 0.75f, BorealShrubs = 0.2f, BorealOpenTrees = 0.15f, BorealOpenShrubs = 0.45f;
        public bool DeciduousOn = true;                           // v0.45.0 our deciduous ground, cards and plants
        public float DeciduousTrees = 0.85f, DeciduousShrubs = 0.1f, DeciduousHerbTrees = 0.55f, DeciduousHerbShrubs = 0.3f;
        public bool TropicalOn = true;                            // v0.46.0 our tropical rain forest ground, cards, trees and palms
        public float TropicalTrees = 0.9f, TropicalShrubs = 0.08f, TropicalHerbTrees = 0.6f, TropicalHerbShrubs = 0.3f;
        public float TropicalTreesPerHa = 430f;                   // v0.53.0 stands: trees a hectare on the tropical floor (BCI ~430 stems/ha >= 10 cm)
        public bool StandsOn = true;                              // v0.53.0 stand generator (Game/StandItems.cs, Core/StandGen.cs)
        public float StandsSpots = 0.08f;                         // v0.53.0 item spots per m2 (Keen 0.0034); 0.08 = 431 trees/ha measured (Tests/StandGenSim.cs)
        public bool TemperateOn = true;                           // v0.47.0 our temperate rain forest ground, cards, conifers, maples and shrubs
        public float TemperateTrees = 0.85f, TemperateShrubs = 0.12f, TemperateHerbTrees = 0.5f, TemperateHerbShrubs = 0.35f;
        public bool TundraOn = true;                              // v0.52.0 our arctic tundra: moist shrub/tussock and dry dwarf-shrub heath ground, cards, dwarf birch and willows (no trees)
        public float TundraShrubs = 0.8f, TundraHeathShrubs = 0.15f;   // chance per item spot (GAME CHOICE; ARCN low+tall shrub cover 36.6 % / 1.9 %)
        public bool ColdDesertOn = true;                          // v0.51.0 our cold desert: sagebrush steppe and salt desert ground, grass cards, sagebrush and saltbush, rare Utah juniper
        public float ColdDesertTrees = 0.03f, ColdDesertShrubs = 0.85f, ColdDesertSaltShrubs = 0.7f;   // chance per item spot (GAME CHOICE; DINO juniper 0.6 % vs sagebrush 21 % cover)
        public bool GrasslandOn = true;                           // v0.50.0 our mixed-grass prairie: upland and swale ground, grass and forb cards, prairie shrubs (no trees)
        public float GrasslandShrubs = 0.5f, GrasslandSwaleShrubs = 0.5f;   // chance per item spot (GAME CHOICE; WICA shrub-stratum cover 9.8 / 10.3 %)
        public bool DesertOn = true;                              // v0.49.0 our hot desert: scrub and wash ground, cards, shrubs, cacti, Joshua trees and wash trees
        public float DesertTrees = 0.08f, DesertShrubs = 0.8f, DesertWashTrees = 0.45f, DesertWashShrubs = 0.4f;
        public bool ChaparralOn = true;                           // v0.48.0 our chaparral ground, cards, tall shrubs, oaks and low shrubs
        public float ChaparralTrees = 0.85f, ChaparralShrubs = 0.12f, ChaparralGrassTrees = 0.15f, ChaparralGrassShrubs = 0.3f;
        public bool CannabisOn = true;                            // v0.44.1 a rare wild cannabis plant on vegetated ground everywhere (Game/LandItems.cs)
        public float CannabisChance = 0.01f;                      // chance an item spot (0.0034 a m2) holds one: ~1 plant per 3 ha (GAME CHOICE)
        public bool ForestOn = true;                              // v0.42.0 tree map from the land biomes (Game/ForestMap.cs)                                // v0.41.0 land biomes (Game/LandSwap.cs)
        public bool SurgeSway = true;                             // plants under water sway with the swell's orbital motion (Game/SurgeSway.cs)
        public float SeagrassDensity = 1f;                        // game: chance that an item spot on seagrass gets a 3D patch (0.8-1.5 m across, leaves to 1 m)
        public float LakePlantDensity = 1f;                       // game: chance that an item spot on a lake bed gets tape grass, waterweed or pondweed
        public float ShellDensity = 1f;                           // game: chance that an item spot on bare sand gets cockle shells
        public float KelpDensity = 1f;                            // game: chance that an item spot on kelp rock gets a plant (vanilla forest bushes 0.2)
        public float SeagrassMaxDepth { get { return (float)(Math.Log(1.0 / SeagrassLightFraction) / WaterKd); } }
    }

    /// <summary>The plan with its thresholds precomputed (slopes as cosines, as the game gives them: Normal.Z = cos slope).</summary>
    public sealed class SeabedPlan
    {
        readonly float kMin, kMax, gMin, gMax, cosRock, cosMax, cosLake, cosBeach, cosShingle, cosMarsh;
        public readonly SeabedSettings S;
        public SeabedPlan(SeabedSettings s)
        {
            S = s; kMin = s.KelpMinDepth; kMax = s.KelpMaxDepth; gMin = s.SeagrassMinDepth; gMax = s.SeagrassMaxDepth;
            cosRock = (float)Math.Cos(s.RockSlopeDeg * Math.PI / 180); cosMax = (float)Math.Cos(s.MaxSlopeDeg * Math.PI / 180);
            cosLake = (float)Math.Cos(s.LakeBedMaxSlopeDeg * Math.PI / 180);
            cosBeach = (float)Math.Cos(s.BeachSandSlopeDeg * Math.PI / 180); cosShingle = (float)Math.Cos(s.ShingleSlopeDeg * Math.PI / 180);
            cosMarsh = (float)Math.Cos(s.MarshSlopeDeg * Math.PI / 180);
        }

        /// <summary>depth = water surface radius - ground radius (m); cosSlope = the ground normal's Z (1 flat, 0 vertical).
        /// Called for every voxel sample on the game's worker threads: no allocation, no locks.</summary>
        /// <summary>Kelp only in water of this mean temperature (NaN: unknown, allowed).</summary>
        public bool KelpWater(double meanC) { return double.IsNaN(meanC) || (meanC >= S.KelpMinTempC && meanC <= S.KelpMaxTempC); }

        /// <summary>The kelp depth band: 0 shallow (short kelp only), 1 mid (short and mid), 2 deep (all three).</summary>
        /// <summary>The kelp depth band: 0 the low canopy (shallow), 1..13 the giant-kelp canopy bands (2 m each from 4 m), 14 the deep kelp park.</summary>
        public int KelpBand(float depth)
        {
            if (depth < Math.Max(S.KelpCanopyTop, SeabedSettings.KelpCanopyBase)) return 0;
            if (depth >= Math.Min(S.KelpCanopyBottom, SeabedSettings.KelpCanopyBase + SeabedSettings.KelpCanopyStep * SeabedSettings.KelpCanopyBands)) return 14;
            int b = (int)Math.Floor((depth - SeabedSettings.KelpCanopyBase) / SeabedSettings.KelpCanopyStep);
            return 1 + Math.Max(0, Math.Min(SeabedSettings.KelpCanopyBands - 1, b));
        }
        /// <summary>The coral zone: 0 crest (elkhorn thickets), 1 slope (table canopy), 2 deep (massive and plating corals, no canopy).</summary>
        public int CoralZone(float depth) { return depth < S.CoralCrestDepth ? 0 : depth < S.CoralSlopeDepth ? 1 : 2; }

        /// <summary>The band an ice shore replaces when the water freezes every winter: the shore strip and the bottomfast zone, not steeper than shingle.</summary>
        public bool IceBand(float depth, float cosSlope) { return depth >= -S.BeachTop && depth < S.IceFastDepth && cosSlope > cosShingle; }
        /// <summary>The reef band: rock slopes (as kelp: steeper than the soft-bottom limit, not a cliff) in the coral depth range.</summary>
        public bool CoralBand(float depth, float cosSlope) { return depth >= S.CoralMinDepth && depth <= S.CoralMaxDepth && cosSlope <= cosRock && cosSlope >= cosMax; }
        /// <summary>Warm enough for reef-building corals (NaN: unknown -- no coral).</summary>
        public bool CoralWater(double meanC) { return !double.IsNaN(meanC) && meanC >= S.CoralMinC && meanC <= S.CoralMaxC; }
        /// <summary>Water that freezes every winter (NaN: unknown -- not an ice shore).</summary>
        public bool IceWater(double meanC) { return !double.IsNaN(meanC) && meanC <= S.IceMeanC; }
        /// <summary>Low marsh (tall cordgrass) or high marsh (short form), by height over the water.</summary>
        public bool MarshLow(float depth) { return depth >= -S.MarshLowTop; }

        public SeabedKind Classify(WaterKind w, float depth, float cosSlope)
        {
            if (w == WaterKind.Dry || w == WaterKind.Other) return SeabedKind.None;
            if (w == WaterKind.SaltSea && depth >= -S.MarshTop && depth < S.BeachBottom && cosSlope > cosMarsh) return SeabedKind.SaltMarsh;   // flattest salt shore
            if (depth >= -S.BeachTop && depth < S.BeachBottom)                   // the shore strip (sea and lakes, water only)
                return cosSlope > cosBeach ? SeabedKind.Beach : cosSlope > cosShingle ? SeabedKind.Shingle
                    : depth > 0 ? (w == WaterKind.SaltSea ? SeabedKind.SubtidalRock : SeabedKind.LakeRock) : SeabedKind.None;   // v0.21: steep shore under water is rock, not grass
            if (depth <= 0) return SeabedKind.None;
            bool soft = cosSlope > cosRock, rock = !soft && cosSlope >= cosMax;
            if (w == WaterKind.SaltSea)
            {
                if (rock && depth >= kMin && depth <= kMax) return SeabedKind.Kelp;
                if (soft && depth >= gMin && depth <= gMax) return SeabedKind.Seagrass;
                if (soft) return depth >= S.DeepMinDepth ? SeabedKind.DeepOoze : SeabedKind.Sand;
                return SeabedKind.SubtidalRock;                              // v0.21 (owner 2026-11-01): rock outside the kelp depths and cliffs - no vanilla grass or trees under water
            }
            if (w == WaterKind.Lake || w == WaterKind.FreshSea) return cosSlope > cosLake ? SeabedKind.LakeBed : SeabedKind.LakeRock;   // v0.21: steep lake sides are rock
            return SeabedKind.None;                                      // methane and other liquids: leave the ground as it is
        }
    }
}
