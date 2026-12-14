using System;
using System.Collections.Generic;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// Predicts where the engine will actually put a planet.
    ///
    /// THE PROBLEM
    ///
    /// IMyVoxelMaps.SpawnPlanet forwards its position argument to
    /// MyWorldGenerator.AddPlanet's positionMinCorner parameter, and the
    /// planet's centre lands at
    ///
    ///     minCorner + storageSize / 2
    ///
    /// where storageSize is NOT the planet's diameter. MyPlanetStorageProvider
    /// computes it as
    ///
    ///     FindBestOctreeSize(2 * (radius + radius * HillParams.Max))
    ///
    /// which rounds UP TO A POWER OF TWO. An 85 km planet gets a 131,072 m
    /// storage volume, so its centre sits 22.8 km per axis outside the corner
    /// you asked for. Subtracting half the DIAMETER, as an earlier version did,
    /// leaves that padding uncorrected.
    ///
    /// Because the padding depends on where the diameter falls relative to a
    /// power-of-two boundary, the error varies wildly between bodies: measured
    /// against a live run, 15.5 km for a 113 km planet but 50.6 km for a 72 km
    /// one. That difference is what makes it dangerous. Two bodies shift by
    /// different amounts along the same axis, so a moon can close on its parent
    /// by more than the 30 km surface clearance the generator guaranteed.
    ///
    /// VERIFICATION
    ///
    /// This model was checked against eight bodies from a real spawn log and
    /// reproduced every measured offset exactly, to the tenth of a kilometre.
    ///
    /// If it is ever wrong, nothing breaks: PlanetSpawner records the measured
    /// centre in PlanetSpec.CenterActual, and GPS, idempotency and the distance
    /// commands all read that. A bad prediction costs orbit accuracy, not
    /// correctness.
    /// </summary>
    public static class PlanetGeometry
    {
        /// <summary>
        /// Used when a generator subtype is not in the table below -- typically
        /// a planet from someone else's mod added to the config pools.
        ///
        /// Deliberately the LARGEST stock value rather than an average. Guessing
        /// high overestimates the storage volume, which at worst rounds up to
        /// the next power of two and puts the body slightly off its orbit.
        /// Guessing low can land it a whole power of two short, which is a far
        /// bigger error.
        /// </summary>
        public const float DefaultHillMax = 0.20f;

        /// <summary>
        /// HillParams.Max per generator subtype. Stock values read directly
        /// from Content/Data/PlanetGeneratorDefinitions.sbc; the ProcSys_*
        /// values must match ProcSys_PlanetGenerators.sbc.
        /// </summary>
        private static readonly Dictionary<string, float> HillMax =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
        {
            // --- stock ---
            { "EarthLike", 0.12f },
            { "Alien",     0.12f },
            { "Mars",      0.12f },
            { "Moon",      0.03f },
            { "Europa",    0.06f },
            { "Titan",     0.03f },
            { "Triton",    0.20f },
            { "Pertam",    0.025f },

            // --- ours ---
            { "ProcSys_Continental", 0.12f },
            { "ProcSys_Archipelago", 0.08f },
            { "ProcSys_Highland",    0.18f },
            { "ProcSys_Canyon",      0.14f },
            { "ProcSys_Shattered",   0.16f },
            { "ProcSys_Cratered",    0.05f },
            { "ProcSys_Volcanic",    0.16f },
            { "ProcSys_Glacial",     0.06f },
            { "ProcSys_Dunes",       0.05f },
            { "ProcSys_Mesa",        0.13f },
            { "ProcSys_Tundra",      0.09f },
            { "ProcSys_Quagi",       0.12f },
            { "ProcSys_Basin",       0.04f },
            { "ProcSys_Methane",     0.03f },
            { "ProcSys_Rift",        0.20f },
            { "ProcSys_Terminator",  0.22f },
            { "ProcSys_Spire",       0.11f },
            { "ProcSys_Cinder",      0.12f },
            { "ProcSys_Seam",        0.18f },
            { "ProcSys_Fissure",     0.07f },
            { "ProcSys_Floe",        0.16f },
            { "ProcSys_Tectonic",    0.135f },

            // --- other mods we place bodies for ---
            //
            // Real Stars' star body. Read from its own
            // PlanetGeneratorDefinitions_Star.sbc. Listed for correctness
            // rather than necessity: at the fixed 19 km size Real Stars spawns
            // stars at, 0.05 and the 0.20 default both round to the same
            // 32,768 m octree. If Echthros ever changes the star size, this
            // row is what keeps the placement right.
            { "RealStar",            0.05f },
        };

        /// <summary>
        /// Real Stars' star generator subtype.
        ///
        /// It is a PLANET GENERATOR, which is the only way to get a voxel body
        /// into the world, but it is not a world. Nothing may put it in a
        /// generator pool: doing so spawns stars on planetary orbits, which is
        /// exactly what happened the first time discovery ran on a world with
        /// Real Stars enabled -- two of them, one with two moons.
        ///
        /// Named here rather than spelled out at each use so the discovery
        /// filter and the placement maths cannot drift apart.
        /// </summary>
        public const string RealStarGenerator = "RealStar";

        /// <summary>
        /// Real Gas Giants' body. A PLANET GENERATOR THIS MOD MUST NOT SPAWN
        /// FROM, for the same reason as RealStar: the definition is a shell
        /// that another mod drives.
        ///
        /// Its atmosphere is declared with LimitAltitude 1000000000000, so a
        /// gas giant we place ourselves puts a player inside its atmosphere
        /// from any distance -- full-screen fog, surface gravity, and no body
        /// to be seen, because the visual belongs to Real Gas Giants and it
        /// only draws the ones it created. That is the "invisible bubble"
        /// exactly.
        /// </summary>
        public const string RealGasGiantGenerator = "RealGasGiant";

        /// <summary>
        /// The voxel size Real Stars spawns every star at, hardcoded in its
        /// API_SpawnStar as SpawnPlanet("RealStar", 19000f, ...).
        ///
        /// NOT the star's radius. The radius argument to SpawnStar is a visual
        /// and gameplay figure held in Real Stars' own StarInfo; the thing that
        /// exists in the world and occupies octree storage is always this.
        /// Used only to predict the placement offset -- the real centre is
        /// measured from the entity afterwards.
        /// </summary>
        public const float RealStarVoxelSize = 19000f;

        /// <summary>
        /// Water surface radius as a fraction of planet radius, for the
        /// archetypes whose terrain was authored with a sea.
        ///
        /// These are not guesses. Each archetype's terrain function flattens
        /// everything below an explicit threshold; the value here is that
        /// threshold converted through the heightmap normalisation and the
        /// definition's HillParams into a radius multiplier. Water placed at
        /// this radius meets the shoreline the terrain was designed around.
        ///
        /// Archetypes not listed have no sea. Continental and Archipelago come
        /// out around 53 percent ocean, Methane around 27 percent. Methane's was 16
        /// until the world was rebuilt with polar seas; two polar caps are a
        /// bigger share of a sphere than scattered lowland was.
        /// </summary>
        private static readonly Dictionary<string, float> WaterRadiusFraction =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
        {
            { "ProcSys_Continental", 0.99132f },
            { "ProcSys_Archipelago", 0.99106f },
            { "ProcSys_Methane",     0.98600f },
            { "ProcSys_Tectonic",    1.06660f },
        };

        /// <summary>
        /// Water surface radius in metres for a body, or 0 if this planet type
        /// was not designed with a sea.
        /// </summary>
        public static double WaterRadius(string generator, float diameter)
        {
            if (string.IsNullOrEmpty(generator)) return 0.0;
            float f;
            if (!WaterRadiusFraction.TryGetValue(generator, out f)) return 0.0;
            return diameter * 0.5 * f;
        }

        public static bool HasSea(string generator)
        {
            return !string.IsNullOrEmpty(generator)
                   && WaterRadiusFraction.ContainsKey(generator);
        }

        /// <summary>
        /// Lava surface radius as a fraction of planet radius. Same units and
        /// same purpose as WaterRadiusFraction, kept apart from it because the
        /// two are not interchangeable: a player asking /procsys water on
        /// Volcanic must not be handed a water level for a world that ships
        /// molten rock, and nothing that reasons about oceans should sweep
        /// this one up by accident.
        ///
        /// UNLIKE THE WATER ENTRIES THIS IS A CHOICE, NOT A MEASUREMENT.
        /// Volcanic's terrain function is plains noise plus fourteen shield
        /// cones with no flattening threshold in it, so its height
        /// distribution is a smooth hump with no shoreline anywhere. 0.98520
        /// is h=0.08, which floods 6.8% of the surface: lava pooled in the
        /// deepest basins with every cone standing clear. A level at the hump
        /// (h=0.16) would be a global magma ocean.
        ///
        /// Data/WaterConfig.xml carries the same number as a ratio against
        /// MINIMUM voxel radius rather than planet radius -- 0.98520 / 0.97 =
        /// 1.01567 -- and regress/Water.cs fails if the two drift apart.
        /// </summary>
        private static readonly Dictionary<string, float> LavaRadiusFraction =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
        {
            { "ProcSys_Volcanic", 0.98520f },
        };

        /// <summary>
        /// Lava surface radius in metres for a body, or 0 if this planet type
        /// has no lava.
        /// </summary>
        public static double LavaRadius(string generator, float diameter)
        {
            if (string.IsNullOrEmpty(generator)) return 0.0;
            float f;
            if (!LavaRadiusFraction.TryGetValue(generator, out f)) return 0.0;
            return diameter * 0.5 * f;
        }

        public static bool HasLava(string generator)
        {
            return !string.IsNullOrEmpty(generator)
                   && LavaRadiusFraction.ContainsKey(generator);
        }

        /// <summary>Water Mod clamps /wradius to this range.</summary>
        public const double WaterRatioMin = 0.1;
        public const double WaterRatioMax = 2.0;

        /// <summary>
        /// Convert an absolute sea-level radius in metres into the number the
        /// Water Mod's /wradius command actually expects.
        ///
        /// /wradius IS NOT METRES. It is a ratio against the planet's MINIMUM
        /// voxel radius, accepted range 0.1 to 2.0, where 1.0 means "sea level
        /// exactly at the lowest point of the terrain". That is why every
        /// published value sits a little above 1.0 -- stock EarthLike is
        /// usually run around 1.024. Handing it a metre count puts it four
        /// orders of magnitude outside its own range.
        ///
        /// minRadius must come from the live MyPlanet rather than from the
        /// tables above. MinimumRadius folds in HillParams.Min, which this
        /// class does not model -- only HillParams.Max, and only because the
        /// octree sizing needs it.
        /// </summary>
        public static double WaterRatio(double waterRadiusMetres, double minRadius)
        {
            if (minRadius <= 0.0 || waterRadiusMetres <= 0.0) return 0.0;
            return waterRadiusMetres / minRadius;
        }

        /// <summary>
        /// Gravity in g and whether the surface has air, per stock planet and
        /// per shipped archetype. This is what /procsys info prints and what a
        /// player reads before deciding whether to drop on a world.
        ///
        /// The eight STOCK rows are checked against Keen's own
        /// PlanetGeneratorDefinitions.sbc by regress/StockSurvey.cs. They have
        /// to be, because they used to be wrong: this comment claimed they were
        /// read from the definitions while Titan said 1.00g against a real
        /// 0.25g, Pertam said 1.00g against 1.2g, and Triton and Pertam were
        /// both described as "thin air" when the game flags them BREATHABLE
        /// with 0.9 and 0.8 oxygen. A comment is not a mechanism; the test is.
        ///
        /// The ProcSys_ rows are ours, and are checked against
        /// ProcSys_PlanetGenerators.sbc by the gallery extraction instead.
        /// </summary>
        private static readonly Dictionary<string, string> Survey =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "EarthLike", "1.00g, breathable" },
            { "Mars",      "0.90g, thin air" },
            { "Alien",     "1.10g, toxic air" },
            { "Moon",      "0.25g, no air" },
            { "Europa",    "0.25g, thin air, ice" },
            { "Titan",     "0.25g, thin air" },
            { "Triton",    "1.00g, breathable, ice" },
            { "Pertam",    "1.20g, breathable, oases" },
            { "ProcSys_Continental", "1.00g, breathable, lakes" },
            { "ProcSys_Tundra",      "0.98g, breathable, lake district" },
            { "ProcSys_Quagi",       "1.00g, breathable, mixed terrain" },
            { "ProcSys_Highland",    "1.10g, breathable, no lakes" },
            { "ProcSys_Archipelago", "0.95g, breathable, islands" },
            { "ProcSys_Volcanic",    "1.15g, toxic air, lakes" },
            { "ProcSys_Canyon",      "0.90g, thin air" },
            { "ProcSys_Mesa",        "0.92g, thin air" },
            // BREATHABLE, not "thin air". Both definitions declare
            // HasAtmosphere true, Breathable true, OxygenDensity 0.8.
            //
            // This string is also what /procsys find breathable matches on, so
            // the mislabel was steering players away from two worlds they can
            // take a helmet off on. The LABEL is corrected here and NOT the
            // data: changing the data would change the air on planets in
            // existing saves.
            { "ProcSys_Dunes",       "1.00g, breathable, oases" },
            { "ProcSys_Shattered",   "1.05g, breathable, oases" },
            { "ProcSys_Cratered",    "0.25g, no air, ice" },
            { "ProcSys_Basin",       "0.22g, no air, ice" },
            { "ProcSys_Glacial",     "0.40g, thin air, ice" },
            { "ProcSys_Methane",     "0.85g, thin air, methane seas" },
            { "ProcSys_Rift",        "0.35g, no air, ice" },
            { "ProcSys_Terminator",  "1.05g, breathable, tidally locked" },
            { "ProcSys_Spire",       "0.95g, toxic air, spire fields" },
            { "ProcSys_Cinder",      "0.28g, no air, no ice, volcanic" },
            { "ProcSys_Seam",        "0.24g, no air, ice, equatorial ridge" },
            { "ProcSys_Fissure",     "0.30g, no air, deep ice" },
            { "ProcSys_Floe",        "0.32g, no air, ice, cell plains" },
            { "ProcSys_Tectonic",    "1.00g, breathable, seas & lakes" },
        };

        private static readonly string[] Traits =
            { "breathable", "ice", "lakes", "airless" };

        public static bool IsKnownTrait(string trait)
        {
            if (string.IsNullOrEmpty(trait)) return false;
            for (int i = 0; i < Traits.Length; i++)
                if (string.Equals(Traits[i], trait, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>
        /// Whether a planet type has a trait, judged from the same survey text
        /// the GPS markers show. Deriving both from one source means the map,
        /// the markers and /procsys find can never disagree with each other.
        /// </summary>
        public static bool HasTrait(string generator, string trait)
        {
            if (string.IsNullOrEmpty(generator) || string.IsNullOrEmpty(trait))
                return false;

            // Exotic bodies are excluded from trait matching outright.
            //
            // This is not tidiness. The survey line for a black hole contains
            // the words "no air", HasTrait works by reading that same line, and
            // so without this guard "/procsys find airless" would helpfully
            // route a player to the nearest event horizon. Deriving the traits
            // and the marker text from one source is what makes them agree; it
            // is also what makes this failure possible, so the exclusion lives
            // here rather than in each caller.
            if (IsExoticGenerator(generator)) return false;

            string line;
            if (!CustomSurvey.TryGetValue(generator, out line) &&
                !Survey.TryGetValue(generator, out line)) return false;
            line = line.ToLowerInvariant();
            trait = trait.ToLowerInvariant();

            if (trait == "airless") return line.Contains("no air");
            if (trait == "breathable") return line.Contains("breathable");

            // ICE IS ASKED OF THE ORE TABLE, NOT OF THE PROSE.
            //
            // This used to be line.Contains("ice"), and a one-line survey is
            // the wrong place to look up a fact that has a table. Two ways it
            // was wrong at once, in opposite directions:
            //
            //   "no ice" CONTAINS "ice". Cinder's line reads "no air, no ice,
            //   volcanic" -- being the one world without any is the most
            //   useful thing to know about it -- so the world with none
            //   answered YES. Rift's line says "ice" and its ore table has
            //   none at all, so it answered yes too.
            //
            //   Ten worlds that DO carry ice never mention it, because a
            //   survey line names what is notable and ice on an EarthLike
            //   world is not. They all answered no.
            //
            // OreInfo is generated from each world's own OreMappings, so
            // asking it makes the trait and the ore search agree by
            // construction rather than by two lists being kept in step. The
            // survey text stays the fallback for a planet from another mod
            // that nobody has registered ore for, where prose is all there is.
            if (trait == "ice")
                return OreInfo.Knows(generator)
                    ? OreInfo.Has(generator, "Ice")
                    : line.Contains("ice") && !line.Contains("no ice");
            if (trait == "lakes")
                return line.Contains("lake") || line.Contains("oases")
                       || line.Contains("seas") || line.Contains("islands");
            return false;
        }

        /// <summary>Trailing survey text for a GPS description, or empty.</summary>
        public static string SurveyLine(string generator)
        {
            if (string.IsNullOrEmpty(generator)) return "";
            string v;
            if (CustomSurvey.TryGetValue(generator, out v)) return " -- " + v;
            return Survey.TryGetValue(generator, out v) ? " -- " + v : "";
        }

        /// <summary>
        /// Metadata contributed by the config for planets from other mods.
        /// Held separately from the built-in tables so a reseed or config
        /// reload can replace it wholesale without disturbing the stock data.
        /// </summary>
        private static readonly Dictionary<string, float> CustomHill =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> CustomSurvey =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Called once after config load. Safe to call again.</summary>
        public static void RegisterCustomPlanets(CustomPlanet[] planets)
        {
            CustomHill.Clear();
            CustomSurvey.Clear();

            // Exotic too. It was left out, and because these tables are STATIC
            // and Space Engineers keeps the process alive between worlds, a
            // black hole subtype registered in one world stayed "exotic" in
            // the next one loaded without it -- where it silently vanished
            // from auto-discovery and from every trait search. A bug that only
            // reproduces on the second world of a session is the worst kind to
            // be handed.
            Exotic.Clear();
            if (planets == null) return;

            foreach (var p in planets)
            {
                if (p == null || string.IsNullOrWhiteSpace(p.SubtypeId)) continue;
                string id = p.SubtypeId.Trim();

                if (p.HillMax > 0f) CustomHill[id] = p.HillMax;

                var bits = new List<string>();
                if (p.Gravity > 0f) bits.Add(p.Gravity.ToString("0.00") + "g");
                if (p.Airless) bits.Add("no air");
                else if (p.Breathable) bits.Add("breathable");
                else bits.Add("thin air");
                if (p.HasIce) bits.Add("ice");
                if (bits.Count > 0) CustomSurvey[id] = string.Join(", ", bits.ToArray());
            }
        }

        /// <summary>
        /// Register the black hole generator's metadata.
        ///
        /// Called after RegisterCustomPlanets, never before: that method clears
        /// these tables, and doing it the other way round would silently
        /// discard everything registered here.
        ///
        /// The survey line is written to be read at a glance in a GPS
        /// description, because that is where somebody meets this body for the
        /// first time and the only useful thing to tell them is "do not fly at
        /// it". A polite "100000.00g, no air" would be technically accurate and
        /// practically useless.
        /// </summary>
        public static void RegisterSingularity(string subtypeId, float hillMax, float gravityG)
        {
            if (string.IsNullOrWhiteSpace(subtypeId)) return;
            string id = subtypeId.Trim();

            if (hillMax > 0f) CustomHill[id] = hillMax;

            string g = gravityG >= 1000f
                ? (gravityG / 1000f).ToString("0,0") + ",000g"
                : gravityG.ToString("0.##") + "g";

            CustomSurvey[id] = "EVENT HORIZON -- " + g + ", no air, no ore, no return";
            Exotic.Add(id);
        }

        private static readonly HashSet<string> Exotic =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>True if this generator subtype is a registered hazard body.</summary>
        public static bool IsExoticGenerator(string generator)
        {
            return !string.IsNullOrEmpty(generator) && Exotic.Contains(generator);
        }

        public static float HillMaxFor(string generator)
        {
            if (string.IsNullOrEmpty(generator)) return DefaultHillMax;
            float v;
            if (CustomHill.TryGetValue(generator, out v)) return v;
            return HillMax.TryGetValue(generator, out v) ? v : DefaultHillMax;
        }

        /// <summary>
        /// Smallest octree storage cube the engine will allocate for this body.
        /// Mirrors FindBestOctreeSize: round up to a power of two, floored at
        /// the smallest size the engine uses.
        /// </summary>
        public static double StorageSize(float diameter, string generator)
        {
            double needed = diameter * (1.0 + HillMaxFor(generator));
            double size = 64.0;
            // Bounded rather than while(true): a NaN or absurd diameter must
            // not hang world load with no error message.
            for (int i = 0; i < 40 && size < needed; i++) size *= 2.0;
            return size;
        }

        /// <summary>
        /// The min corner to pass to SpawnPlanet so the body's CENTRE lands on
        /// the given point.
        /// </summary>
        public static Vector3D MinCornerFor(Vector3D center, float diameter, string generator)
        {
            double half = StorageSize(diameter, generator) * 0.5;
            return center - new Vector3D(half, half, half);
        }

        /// <summary>
        /// Where a body will end up if its min corner is placed at the given
        /// point. Used as the fallback centre for layouts saved before
        /// CenterActual existed.
        /// </summary>
        public static Vector3D CenterFromMinCorner(Vector3D minCorner, float diameter, string generator)
        {
            double half = StorageSize(diameter, generator) * 0.5;
            return minCorner + new Vector3D(half, half, half);
        }
    }
}
