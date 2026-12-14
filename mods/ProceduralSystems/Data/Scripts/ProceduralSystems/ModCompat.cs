using System;
using System.Collections.Generic;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using VRage.Game;

namespace ProceduralSystems
{
    /// <summary>
    /// "Is that other mod actually here?"
    ///
    /// Two independent questions, answered by two independent mechanisms,
    /// because either one alone gives the wrong answer in a case that really
    /// happens:
    ///
    ///   IS THE MOD SUBSCRIBED?  -- MyAPIGateway.Session.Mods, matched on
    ///   PublishedFileId. Cheap, exact, and available before any definition
    ///   exists. But a reuploaded or locally-installed copy of the same mod has
    ///   a different id (or none), so a "no" here does not mean the content is
    ///   absent.
    ///
    ///   IS THE DEFINITION LOADED? -- a scan of the planet generator
    ///   definitions. This is the question that actually matters for spawning,
    ///   and it is immune to reuploads. But MyDefinitionManager is only
    ///   populated once the session is up, so it cannot be asked during
    ///   LoadData, and if the type is ever removed from the mod API whitelist
    ///   this scan is the thing that breaks.
    ///
    /// So: the definition scan is authoritative when it works, the workshop id
    /// is the fallback, and if BOTH are unavailable we assume present and let
    /// SpawnPlanet return null -- which PlanetSpawner already logs as a named
    /// error. Degrading to "try it and see" is correct here; refusing to
    /// generate because we could not introspect would be worse.
    ///
    /// Call Scan() exactly once, from BeforeStart. Never from LoadData.
    /// </summary>
    public static class ModCompat
    {
        /// <summary>Real Stars, by Echthros.</summary>
        public const ulong RealStarsWorkshopId = 3152436752UL;

        /// <summary>Terminus - Black Hole. Default only; overridable in config.</summary>
        public const ulong TerminusWorkshopId = 3481843850UL;

        // ------------------------------------------------------------------
        //  Mods this one is known to sit alongside
        //
        //  Detected by PRESENCE, not by an API handshake, because none of the
        //  three needs anything from us and two of them do not publish a
        //  mod-message API at all. Knowing they are loaded is still worth
        //  something: it is what lets /procsys doctor answer "is this working
        //  together?" without the player having to guess.
        // ------------------------------------------------------------------

        /// <summary>Real Solar Systems. Places its worlds as ordinary planets.</summary>
        public const ulong RealSolarSystemsWorkshopId = 3351055036UL;

        /// <summary>Real Gas Giants. Also the one integration with a real API.</summary>
        public const ulong RealGasGiantsWorkshopId = 3232085677UL;

        /// <summary>
        /// Real Orbits (the mod's own namespace is RealisticGravity).
        ///
        /// This one needs NOTHING from us and there is nothing to bind. It
        /// subscribes to MyAPIGateway.Entities.OnEntityAdd and builds its
        /// gravity table from every MyPlanet as it appears, so a world this mod
        /// spawns is picked up the moment it exists. It reads SurfaceGravity
        /// and GravityFalloff off the planet's own object builder, and our
        /// archetypes leave GravityFalloffPower unset exactly as Keen's do, so
        /// our worlds are indistinguishable from stock ones to it.
        ///
        /// Its API is deliberately not consumed here: it is published as a
        /// terminal property on a programmable block, for in-game scripts, and
        /// its two live endpoints report a GRID's orbit rather than anything
        /// about planets. There is nothing in it this mod would use.
        ///
        /// BUT IT CHANGES A NUMBER THIS MOD'S GEOMETRY DEPENDS ON, and that
        /// took a screenshot of a player standing sideways on a hillside to
        /// notice. PlanetManager.cs, in its own source:
        ///
        ///     if (ConfigData.OverridePlanetGravityFalloff && ...)
        ///     {
        ///         planetGravityComp.Falloff = 2f;
        ///     }
        ///
        /// Every planet in the world, set to true inverse square. Space
        /// Engineers' own default is 7 -- MyPlanetGeneratorDefinition's
        /// constructor -- and no stock planet, none of ours and not Real Gas
        /// Giants ever declares one, so falloff 7 is what moon spacing was
        /// designed against. At 7 a moon's parent contributes about 0.004g at
        /// the point of the moon's surface facing it. At 2 the same parent
        /// contributes 0.21g against a 0.25g moon, and "down" tilts forty
        /// degrees.
        ///
        /// Measured over 200,000 random moons at the config defaults: worst
        /// tilt 1.7 degrees at falloff 7, 48.7 degrees at falloff 2, with a
        /// third of all moons past 10 degrees.
        /// </summary>
        public const ulong RealOrbitsWorkshopId = 2609118808UL;

        /// <summary>
        /// Dangerous Decompression, by Jakaria -- the Water Mod's author.
        ///
        /// IT NEEDS NOTHING FROM US AND WE ADD NOTHING TO IT. It is listed
        /// because /procsys doctor should be able to say so, and because there
        /// is one interaction worth writing down before somebody reports it as
        /// a bug in one of the two mods.
        ///
        /// It reads the pressure outside a hull like this
        /// (DecompressionComponent.cs:211):
        ///
        ///     _environmentPressure = WaterModAPI.Registered
        ///         ? KPaToAtm(WaterModAPI.Entity_FluidPressure((MyEntity)_grid)) : 0;
        ///     if (_environmentPressure == 0)
        ///         _environmentPressure = planet?.GetAirDensity(position) ?? 0;
        ///
        /// So it already works on every archetype this mod ships: the fallback
        /// is the planet's own atmosphere, read from the generator definition,
        /// and all seventeen declare one. And it already works in our seas,
        /// through the Water Mod's own fluid pressure.
        ///
        /// THE INTERACTION IS THE LAVA. Entity_FluidPressure is
        /// Material.Density * gravity * depth -- DENSITY ALONE. Our lava
        /// carries its 2,600 kg/m3 through BUOYANCY rather than through the
        /// material, because a mod cannot bind a water to a material it
        /// declares in its own config (see Data/WaterConfig.xml). Buoyancy is
        /// not in that expression, so a hull breached under lava is told it is
        /// under water: about 2.5 times less pressure than the liquid it is
        /// actually in. Nothing breaks and nothing errors; the breach is simply
        /// gentler than it looks. There is no way to fix it from this side.
        /// </summary>
        public const ulong DangerousDecompressionWorkshopId = 2921132802UL;

        private static readonly HashSet<ulong> Mods = new HashSet<ulong>();
        private static readonly HashSet<string> PlanetSubtypes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static bool _scanned;

        /// <summary>
        /// False when the planet generator scan could not run. Callers must
        /// treat "not found" as "unknown" while this is false.
        /// </summary>
        public static bool PlanetScanAvailable { get; private set; }

        public static bool Scanned { get { return _scanned; } }

        /// <summary>
        /// Populate both tables. Safe to call more than once; the second call
        /// re-scans rather than throwing, which is what /procsys reseed wants.
        /// </summary>
        public static void Scan()
        {
            Mods.Clear();
            PlanetSubtypes.Clear();
            PlanetScanAvailable = false;

            // ---- subscribed mods -------------------------------------------
            try
            {
                var mods = MyAPIGateway.Session != null ? MyAPIGateway.Session.Mods : null;
                if (mods != null)
                {
                    for (int i = 0; i < mods.Count; i++)
                    {
                        MyObjectBuilder_Checkpoint.ModItem item = mods[i];
                        if (item.PublishedFileId != 0) Mods.Add(item.PublishedFileId);
                    }
                    Log.Debug("ModCompat: " + Mods.Count + " workshop mod id(s) in this world");
                }
            }
            catch (Exception ex)
            {
                Log.Error("ModCompat: could not read the world's mod list", ex);
            }

            // ---- planet generator definitions ------------------------------
            //
            // GetPlanetsGeneratorsDefinitions, NOT GetAllDefinitions.
            //
            // This mattered and cost a live test to find. GetAllDefinitions
            // walks MyDefinitionManager's general definition dictionary, and
            // planet generators are not in it -- they live in their own
            // m_planetGeneratorDefinitions map behind this accessor. So the
            // scan ran cleanly, threw nothing, and reported ZERO planet
            // generators on a world that had a dozen of them loaded.
            //
            // That is the worst possible shape for a bug like this: a scan
            // that "succeeds" and returns nothing reads as authoritative, so
            // HasPlanetGenerator answered false for everything and the
            // Singularity archetype would have stayed silently unavailable
            // even with the black hole mod installed.
            //
            // Signature per Keen's own ModAPI documentation:
            //   public IEnumerable<MyPlanetGeneratorDefinition>
            //       GetPlanetsGeneratorsDefinitions()
            //
            // Wrapped whole. If MyDefinitionManager or MyPlanetGeneratorDefinition
            // is ever off the modding whitelist this fails on first entry, and
            // the only acceptable outcome is a log line and a degraded mode --
            // not a dead session component. Note that a whitelist rejection
            // would actually surface at COMPILE time, not here; this catch is
            // for the runtime surprises.
            try
            {
                var generators = MyDefinitionManager.Static.GetPlanetsGeneratorsDefinitions();
                if (generators == null)
                {
                    // Not the same as "none loaded". Treat an absent collection
                    // as an unusable scan so callers stay optimistic, rather
                    // than as proof that no planet exists.
                    PlanetScanAvailable = false;
                    Log.Error("ModCompat: GetPlanetsGeneratorsDefinitions returned null -- " +
                              "subtype checks will fall back to 'assume present'");
                }
                else
                {
                    foreach (var planet in generators)
                    {
                        if (planet == null) continue;
                        string sub = planet.Id.SubtypeName;
                        if (!string.IsNullOrEmpty(sub)) PlanetSubtypes.Add(sub);
                    }

                    // Zero is possible and is NOT a scan failure -- a world can
                    // genuinely have no planet generators. But it is also what
                    // the GetAllDefinitions bug looked like, so say so plainly
                    // rather than logging a bare count that reads as fine.
                    PlanetScanAvailable = true;
                    if (PlanetSubtypes.Count == 0)
                        Log.Info("ModCompat: no planet generator definitions in this world. " +
                                 "If that is wrong, the definition scan is broken, not the " +
                                 "world -- see the note in ModCompat.Scan.");
                    else
                        Log.Info("ModCompat: " + PlanetSubtypes.Count +
                                 " planet generator definition(s) loaded");

                    // The full list at debug level. This is how an operator
                    // finds the real SubtypeId of a planet mod without running
                    // scan_planets.py against its sbc.
                    if (PlanetSubtypes.Count > 0)
                    {
                        var names = new List<string>(PlanetSubtypes);
                        names.Sort(StringComparer.OrdinalIgnoreCase);
                        Log.Debug("ModCompat: planet generators = " +
                                  string.Join(", ", names.ToArray()));
                    }
                }
            }
            catch (Exception ex)
            {
                PlanetScanAvailable = false;
                Log.Error("ModCompat: planet generator scan unavailable -- subtype checks " +
                          "will fall back to 'assume present'", ex);
            }

            _scanned = true;
        }

        /// <summary>True if this workshop item is in the world's mod list.</summary>
        public static bool HasWorkshopMod(ulong publishedFileId)
        {
            if (publishedFileId == 0) return false;
            return Mods.Contains(publishedFileId);
        }

        /// <summary>
        /// True if a planet generator with this subtype is loaded.
        ///
        /// Returns TRUE when the scan is unavailable. That is deliberate: an
        /// optimistic answer costs one logged SpawnPlanet failure, a pessimistic
        /// one silently deletes the feature.
        /// </summary>
        public static bool HasPlanetGenerator(string subtypeId)
        {
            if (string.IsNullOrWhiteSpace(subtypeId)) return false;
            if (!PlanetScanAvailable) return true;
            return PlanetSubtypes.Contains(subtypeId.Trim());
        }

        /// <summary>
        /// First subtype in the list that is actually loaded, or null.
        ///
        /// The list is an ALIAS list, not a pool: a planet mod may be reuploaded
        /// under a different SubtypeId, and the operator should be able to name
        /// every spelling they might encounter without the mod having to guess.
        /// When the scan is unavailable this returns the first non-empty entry,
        /// so a single-entry list behaves exactly as if it had been hardcoded.
        /// </summary>
        /// <summary>
        /// Every planet generator in this world whose name passes a test.
        ///
        /// Exists so a caller can ask "what black holes are actually here"
        /// without a second copy of the definition scan, and without this file
        /// needing to know what a black hole is. The predicate belongs to
        /// whoever is asking; the list of names belongs here.
        ///
        /// Sorted, so a log line reads the same on every load.
        /// </summary>
        public static string[] GeneratorsMatching(Func<string, bool> test)
        {
            if (test == null || !PlanetScanAvailable) return new string[0];

            var hits = new List<string>();
            foreach (string id in PlanetSubtypes)
                if (!string.IsNullOrWhiteSpace(id) && test(id)) hits.Add(id);

            hits.Sort(StringComparer.Ordinal);
            return hits.ToArray();
        }

        public static string FirstPresentGenerator(string[] candidates)
        {
            if (candidates == null) return null;

            for (int i = 0; i < candidates.Length; i++)
            {
                string c = candidates[i];
                if (string.IsNullOrWhiteSpace(c)) continue;
                c = c.Trim();
                if (!PlanetScanAvailable) return c;
                if (PlanetSubtypes.Contains(c)) return c;
            }
            return null;
        }

        /// <summary>
        /// The surface gravity and falloff a planet generator ACTUALLY has, as
        /// its own mod declares them.
        ///
        /// WHY THIS EXISTS
        ///
        /// A player wrote in to say that changing the black hole's gravity in
        /// this mod's config did nothing, and that it stayed at 100000g through
        /// saves, quits and reseeds. He was right, and the reason is that a
        /// planet's gravity is not something a mod can set per body: the game
        /// builds the gravity provider from the PLANET GENERATOR DEFINITION
        /// when the voxel is created, and that definition belongs to whoever
        /// shipped the black hole.
        ///
        /// So SingularityGravityG never controlled anything. It fed the
        /// clearance maths and the survey line, which meant that setting it
        /// wrong did not change the gravity but DID move the system and make
        /// /procsys info lie about it -- the worst of both.
        ///
        /// Reading the real number here removes the question. The config value
        /// becomes a fallback for when the definition cannot be read, and a
        /// mismatch is reported rather than silently obeyed.
        ///
        /// FALSE, NOT A GUESS, when the definition is not there. A caller that
        /// cannot get the truth should say so, not receive a plausible number
        /// it will then treat as measured.
        /// </summary>
        /// <summary>
        /// Planetary radiation per second for a generator, from its definition.
        /// 0 for a world without any, false if the definition is not loaded.
        /// RadiationGain is a 1.207 field; the archetypes set it explicitly
        /// (tools/env_fields.py) because InheritFrom does not carry it.
        /// </summary>
        public static bool TryGetRadiation(string subtypeId, out float radiationPerSecond)
        {
            radiationPerSecond = 0f;
            if (string.IsNullOrWhiteSpace(subtypeId)) return false;
            try
            {
                var generators = MyDefinitionManager.Static.GetPlanetsGeneratorsDefinitions();
                if (generators == null) return false;
                foreach (var planet in generators)
                {
                    if (planet == null) continue;
                    if (!string.Equals(planet.Id.SubtypeName, subtypeId, StringComparison.OrdinalIgnoreCase))
                        continue;
                    radiationPerSecond = planet.RadiationGain;
                    return true;
                }
            }
            catch (Exception ex)
            {
                Log.Error("ModCompat: could not read the radiation of '" + subtypeId + "'", ex);
            }
            return false;
        }

        public static bool TryGetGravity(string subtypeId, out float gravityG, out float falloff)
        {
            gravityG = 0f;
            falloff = 0f;
            if (string.IsNullOrWhiteSpace(subtypeId)) return false;

            try
            {
                var generators = MyDefinitionManager.Static.GetPlanetsGeneratorsDefinitions();
                if (generators == null) return false;

                foreach (var planet in generators)
                {
                    if (planet == null) continue;
                    if (!string.Equals(planet.Id.SubtypeName, subtypeId, StringComparison.OrdinalIgnoreCase))
                        continue;

                    gravityG = planet.SurfaceGravity;
                    falloff = planet.GravityFalloffPower;
                    return gravityG > 0f;
                }
            }
            catch (Exception ex)
            {
                Log.Error("ModCompat: could not read the gravity of '" + subtypeId + "'", ex);
            }

            return false;
        }

        /// <summary>Diagnostic line for /procsys star and the log.</summary>
        public static string Describe()
        {
            return "mods=" + Mods.Count +
                   ", planetDefs=" + (PlanetScanAvailable
                        ? PlanetSubtypes.Count.ToString()
                        : "unavailable");
        }
    }
}
