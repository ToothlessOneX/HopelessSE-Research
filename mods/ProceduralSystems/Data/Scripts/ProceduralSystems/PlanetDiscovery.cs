using System;
using System.Collections.Generic;
using Sandbox.Definitions;
using VRage.Game;

namespace ProceduralSystems
{
    /// <summary>
    /// "I subscribed to a planet mod, so why isn't it in my system?"
    ///
    /// Before this existed the answer was: because you also had to open the
    /// config file and type its SubtypeId into a generator pool. That is a
    /// reasonable thing to ask of someone who reads a 900-line manual, and an
    /// unreasonable thing to ask of everybody else. Ticking a mod in the world
    /// settings IS the act of asking for it; a second, hidden, differently
    /// spelled confirmation step is a trap, not a feature.
    ///
    /// So: every planet generator loaded in the world that this mod does not
    /// already know about is treated as a planet the player wants to see.
    ///
    /// WHAT MAKES THIS MORE THAN A POOL INSERT
    ///
    /// Section 16 of the manual is honest that a bare subtype in a pool
    /// degrades badly -- placement falls back to a default hill-max and the
    /// body lands off its intended orbit, the GPS marker gets no survey line,
    /// and /procsys ores and find return nothing for it. Auto-adding planets
    /// that all behave like that would be a downgrade dressed as a feature.
    ///
    /// It is avoidable. The definition already carries everything the metadata
    /// block contains, and every field name below was read out of the shipped
    /// Sandbox.Game.dll and VRage.Game.dll rather than guessed:
    ///
    ///   HillParams          VRageMath.SerializableRange { Min, Max }
    ///   SurfaceGravity      float, in g
    ///   HasAtmosphere       bool
    ///   Atmosphere          VRage.Game.MyPlanetAtmosphere { Breathable, ... }
    ///   OreMappings         VRage.Game.MyPlanetOreMapping[] { Type, Start, ... }
    ///
    /// So a discovered planet gets the same treatment a hand-written entry
    /// does: correct octree sizing, a real survey line, and working ore
    /// lookups. scan_planets.py still exists and still wins -- anything named
    /// in CustomPlanets overrides what is read here, because a human who went
    /// to the trouble is more likely to be right about intent than a heuristic.
    ///
    /// WHAT IS DELIBERATELY NOT DISCOVERED
    ///
    /// Black holes and anything else with absurd gravity. A body that would
    /// tear the system apart is not a planet that belongs in a rotation, and
    /// the Singularity archetype already has a place for exactly one of them
    /// with clearance calculated around it. Auto-adding a second one on an
    /// ordinary orbit would undo that work silently.
    /// </summary>
    public static class PlanetDiscovery
    {
        /// <summary>
        /// EVERY planet generator the base game ships -- not just the eight
        /// playable ones.
        ///
        /// This list used to hold only the eight, and the other five went
        /// straight into the rotation as though they were planets somebody had
        /// installed on purpose. A live world came back with MarsTutorial,
        /// EarthLikeTutorial, two MoonTutorials and SystemTestMap in it, one of
        /// them forced in by the guarantee.
        ///
        /// The eight come from Content\Data\PlanetGeneratorDefinitions.sbc; the
        /// five below them from PlanetGeneratorDefinitions_ModExamples.sbc,
        /// which the game loads in every world whether or not anyone wants it.
        /// Read out of the shipped files rather than remembered.
        /// </summary>
        private static readonly HashSet<string> Stock =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // PlanetGeneratorDefinitions.sbc -- the real ones, already pooled
            "EarthLike", "Mars", "Alien", "Moon", "Europa", "Titan", "Triton", "Pertam",

            // PlanetGeneratorDefinitions_ModExamples.sbc -- Keen's teaching
            // material. Loaded in every world, wanted in none.
            "EarthLikeModExample", "EarthLikeTutorial", "MarsTutorial",
            "MoonTutorial", "SystemTestMap",
        };

        /// <summary>
        /// Is this subtype one of the base game's own planets?
        ///
        /// Exposed so ModConfig can honour IncludeStockPlanets without keeping a
        /// second copy of the list. One list, read out of the shipped files.
        /// </summary>
        internal static bool IsStock(string subtypeId)
        {
            return !string.IsNullOrWhiteSpace(subtypeId) && Stock.Contains(subtypeId.Trim());
        }

        /// <summary>
        /// Generators that exist to put something in the sky that is not a
        /// world.
        ///
        /// Real Stars' star is the case that matters: a planet generator with
        /// 1.0 surface gravity and no atmosphere, so it passes every plausible
        /// "is this a planet" test there is. Nothing about the definition says
        /// star. The only way to know is to know.
        /// </summary>
        private static readonly HashSet<string> NeverAWorld =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            PlanetGeometry.RealStarGenerator,

            // Real Gas Giants' body, added after a test world came out with
            // nineteen of them in it and a player floating in fog at 1.21g
            // with nothing on screen. See RealGasGiantGenerator.
            PlanetGeometry.RealGasGiantGenerator,
        };

        /// <summary>
        /// An atmosphere taller than this is not an atmosphere, it is a mod
        /// managing its own body.
        ///
        /// LimitAltitude is metres of air above the surface. A real planet
        /// uses single-digit kilometres -- Real Gas Giants' own file carries a
        /// commented-out 8421 next to the value it actually ships, which is
        /// 1000000000000. A body whose air never ends puts every player inside
        /// it at every distance: fog on the whole screen, surface gravity, and
        /// nothing to look at.
        ///
        /// THE NAMED LIST ABOVE IS THE CERTAIN FIX AND THIS IS THE NET. Naming
        /// subtypes only ever catches the mods somebody has already been
        /// bitten by; this catches the next one, whoever ships it, without
        /// knowing its name. A thousand kilometres is a hundred times any real
        /// atmosphere and a billionth of the value that caused the problem, so
        /// there is no plausible world in the gap.
        /// </summary>
        public const float UnboundedAtmosphereMetres = 1000000f;

        /// <summary>
        /// Surface gravity above which a body is refused as scenery rather
        /// than added as a world. Terminus ships 100000g; a heavy survival
        /// planet might reach 2g. Five is comfortably outside anything meant
        /// to be landed on and comfortably inside anything meant to kill you.
        /// </summary>
        public const float ExoticGravityG = 5f;

        /// <summary>
        /// Does this generator's NAME say it is a black hole?
        ///
        /// THE CONFIGURED LIST IS NOT ENOUGH, and a subscriber's mod set proved
        /// it. SingularitySubtypes ships knowing three spellings, all of them
        /// Terminus. That server had five black hole generators loaded --
        /// Colossus (Black Hole), Colossus (Black Hole - with Jet), Colossus V2
        /// in both flavours, and Maelstrom (Black Hole) -- and this mod
        /// recognised not one of them.
        ///
        /// The consequence is not that singularity systems fail to roll, which
        /// is harmless. It is that an unrecognised black hole is an ORDINARY
        /// PLANET as far as discovery is concerned, eligible for a normal orbit
        /// with none of the clearance the Singularity archetype exists to
        /// guarantee, held out only by the 5g gravity gate -- and a black hole
        /// mod is free to declare a mild surface gravity and do its pull with a
        /// component instead. Then a world is placed next to it and ships get
        /// dragged off moons.
        ///
        /// Blunt substring matching, deliberately, exactly like
        /// ModdedPlanetExcludeWords: no naming convention exists to be precise
        /// about, and the cost of being wrong is one exotic body left out of a
        /// planet rotation. The cost of the other error is somebody's ship.
        /// </summary>
        internal static bool LooksLikeABlackHole(string subtype)
        {
            if (string.IsNullOrWhiteSpace(subtype)) return false;

            return subtype.IndexOf("black hole", StringComparison.OrdinalIgnoreCase) >= 0
                || subtype.IndexOf("blackhole", StringComparison.OrdinalIgnoreCase) >= 0
                || subtype.IndexOf("singularity", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// A discovered planet and where it was filed.
        /// </summary>
        public sealed class Entry
        {
            public string SubtypeId;
            public CustomPlanet Meta;
            public bool IsMoonLike;
            public string Note;      // how the metadata came out, for the doctor
        }

        private static readonly List<Entry> _found = new List<Entry>();
        private static readonly List<string> _skipped = new List<string>();
        private static bool _ran;

        // ---- Configured baseline -------------------------------------------
        //
        // Apply() APPENDS to the pools, and /procsys reseed calls it again on
        // the same config. Without restoring first, the second run would
        // append everything twice -- doubling every modded planet's weight --
        // and then, finding all of them already pooled, conclude nothing was
        // discovered and produce an EMPTY guarantee list. A reseed after
        // installing a planet mod is the most likely way anyone uses this, so
        // it has to be the case that works.
        //
        // The snapshot itself lives on ValidatedConfig, not here. A static one
        // has to be keyed to a single config instance, and with two configs in
        // play they take turns clobbering each other's copy -- which is
        // precisely what the offline test started doing the moment it grew a
        // second config. State that describes a config belongs on the config.

        private static void RestoreBaseline(ValidatedConfig cfg)
        {
            cfg.InnerGenerators = Copy(cfg.BaseInnerGenerators);
            cfg.OuterGenerators = Copy(cfg.BaseOuterGenerators);
            cfg.MoonGenerators = Copy(cfg.BaseMoonGenerators);
            cfg.CustomPlanets = cfg.BaseCustomPlanets != null
                ? (CustomPlanet[])cfg.BaseCustomPlanets.Clone()
                : new CustomPlanet[0];
        }

        private static string[] Copy(string[] src)
        {
            return src == null ? new string[0] : (string[])src.Clone();
        }

        /// <summary>
        /// Remove anything from the pools that is not a world, loudly.
        ///
        /// Same shape as the singularity clash check in Session: a body that
        /// is not a planet cannot be treated as one, and failing silently
        /// produces a world that looks generated and is wrong. The difference
        /// is that this one repairs rather than disabling the feature -- the
        /// pools stay usable with the offending entry pulled out.
        /// </summary>
        private static void StripNonWorlds(ValidatedConfig cfg)
        {
            cfg.InnerGenerators = Strip(cfg.InnerGenerators, "InnerGenerators");
            cfg.OuterGenerators = Strip(cfg.OuterGenerators, "OuterGenerators");
            cfg.MoonGenerators = Strip(cfg.MoonGenerators, "MoonGenerators");
        }

        private static string[] Strip(string[] pool, string poolName)
        {
            if (pool == null) return new string[0];
            var kept = new List<string>(pool.Length);
            foreach (string s in pool)
            {
                if (!string.IsNullOrWhiteSpace(s) && NeverAWorld.Contains(s.Trim()))
                {
                    Log.Error("'" + s.Trim() + "' is listed in " + poolName +
                              " but it is not a planet -- it is the body another mod " +
                              "uses for a star. Removed from the pool. Putting it back " +
                              "would spawn stars on planetary orbits.");
                    continue;
                }
                kept.Add(s);
            }
            return kept.ToArray();
        }

        /// <summary>Discovered planets, sorted by SubtypeId. Never null.</summary>
        public static IList<Entry> Found { get { return _found; } }

        /// <summary>"Subtype -- why it was not added", for /procsys doctor.</summary>
        public static IList<string> Skipped { get { return _skipped; } }

        public static bool Ran { get { return _ran; } }

        /// <summary>
        /// Classify every loaded planet generator, then fold the results into
        /// the config: metadata into CustomPlanets, subtypes into the pools,
        /// and the guarantee list onto the fields SystemGenerator reads.
        ///
        /// Call AFTER ModCompat.Scan() and AFTER ResolveOptionalContent(), so
        /// the black hole is already known and can be excluded by identity
        /// rather than by guessing from its gravity alone.
        ///
        /// SystemGenerator stays a pure function of (seed, config): everything
        /// runtime learns here is written into the config before generation,
        /// exactly as SingularityAvailable already is.
        /// </summary>
        public static void Apply(ValidatedConfig cfg)
        {
            _found.Clear();
            _skipped.Clear();
            _ran = false;

            if (cfg == null) return;

            // Always start from what the config file said, never from what the
            // last run left behind. See the note on the baseline fields.
            RestoreBaseline(cfg);
            cfg.GuaranteedGenerators = new string[0];
            cfg.GuaranteedMoonGenerators = new string[0];

            // Runs even with discovery switched off. A star in a pool spawns
            // stars on planetary orbits whether it got there automatically or
            // was typed in by hand, and the second case is the one nobody would
            // ever debug.
            StripNonWorlds(cfg);

            if (!cfg.AutoAddModdedPlanets)
            {
                Log.Info("Planet discovery: disabled (AutoAddModdedPlanets=false). " +
                         "Planets from other mods must be added to the pools by hand.");
                ReRegisterMetadata(cfg, cfg.CustomPlanets);
                return;
            }

            if (!ModCompat.PlanetScanAvailable)
            {
                // Without a scan there is no list to classify. Fail quiet and
                // unchanged rather than inventing pool entries -- a bad pool
                // entry produces a logged SpawnPlanet failure per body.
                Log.Info("Planet discovery: definition scan unavailable, nothing to discover. " +
                         "Pools are unchanged.");
                ReRegisterMetadata(cfg, cfg.CustomPlanets);
                return;
            }

            try
            {
                Classify(cfg);
                _ran = true;
            }
            catch (Exception ex)
            {
                // A failure here must not cost the world its system. Leave the
                // pools exactly as configured and carry on.
                Log.Error("Planet discovery failed -- pools left as configured", ex);
                _found.Clear();
                ReRegisterMetadata(cfg, cfg.CustomPlanets);
                return;
            }

            if (_found.Count == 0)
            {
                Log.Info("Planet discovery: no planets from other mods found" +
                         (_skipped.Count > 0 ? ", " + _skipped.Count + " skipped." : "."));
                ReRegisterMetadata(cfg, cfg.CustomPlanets);
                return;
            }

            MergeMetadata(cfg);
            InjectIntoPools(cfg);
            DropStockNowThatThereIsAnAlternative(cfg);
            BuildGuaranteeList(cfg);

            var names = new List<string>();
            foreach (var e in _found) names.Add(e.SubtypeId + (e.IsMoonLike ? " (moon)" : ""));
            Log.Info("Planet discovery: added " + _found.Count + " planet(s) from other mods -- " +
                     string.Join(", ", names.ToArray()));
            foreach (string s in _skipped) Log.Info("Planet discovery: skipped " + s);
        }

        /// <summary>
        /// IncludeStockPlanets = false, SECOND PASS -- and the only one that can
        /// actually work on a config nobody has hand-edited.
        ///
        /// THE BUG THIS EXISTS FOR (reported 2026-09-07). ModConfig.Validate filters
        /// the base-game planets out of the pools when IncludeStockPlanets is false,
        /// and refuses if that would empty a pool, because a pool with nothing in it
        /// generates nothing. Sound rule, run at the wrong moment: Validate happens
        /// BEFORE discovery, and the shipped pools are entirely base-game planets. So
        /// on a default config the filter always saw stock-only pools, always refused,
        /// and always put them back -- and then discovery appended fourteen modded
        /// worlds a millisecond later. The subscriber unchecked the box, reseeded, and
        /// got EarthLike, Mars, Alien and Europa, exactly as if the box did nothing.
        /// Which, for them, it did.
        ///
        /// Running it again HERE is the fix. The pools now hold what the world can
        /// really offer, so the question "would this leave nothing to generate" finally
        /// has the right answer, and the refusal only fires when it is genuinely true.
        /// </summary>
        /// <summary>Exposed for the regression: the second pass, run on a config the test has enriched itself.</summary>
        public static void DropStockForTest(ValidatedConfig cfg) { DropStockNowThatThereIsAnAlternative(cfg); }

        private static void DropStockNowThatThereIsAnAlternative(ValidatedConfig cfg)
        {
            if (cfg == null || cfg.IncludeStockPlanets) return;
            cfg.InnerGenerators = DropStock("InnerGenerators", cfg.InnerGenerators);
            cfg.OuterGenerators = DropStock("OuterGenerators", cfg.OuterGenerators);
            cfg.MoonGenerators  = DropStock("MoonGenerators",  cfg.MoonGenerators);
        }

        private static string[] DropStock(string name, string[] pool)
        {
            if (pool == null || pool.Length == 0) return pool;
            var kept = new List<string>();
            for (int i = 0; i < pool.Length; i++)
                if (!IsStock(pool[i])) kept.Add(pool[i]);
            if (kept.Count == pool.Length) return pool;

            if (kept.Count == 0)
            {
                Log.Info("IncludeStockPlanets is false, but after discovery " + name + " still " +
                         "holds nothing except base-game planets -- this world has no modded " +
                         "worlds that fit it. Leaving it as it is; an empty pool generates nothing.");
                return pool;
            }

            Log.Info("IncludeStockPlanets=false: " + name + " dropped " + (pool.Length - kept.Count) +
                     " base-game entry/entries after discovery, " + kept.Count + " left (" +
                     string.Join(", ", kept.ToArray()) + ").");
            return kept.ToArray();
        }

        // ===================================================================
        //  Classification
        // ===================================================================

        private static void Classify(ValidatedConfig cfg)
        {
            var generators = MyDefinitionManager.Static.GetPlanetsGeneratorsDefinitions();
            if (generators == null) return;

            var blacklist = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (cfg.ModdedPlanetBlacklist != null)
                foreach (string b in cfg.ModdedPlanetBlacklist)
                    if (!string.IsNullOrWhiteSpace(b)) blacklist.Add(b.Trim());

            // Every spelling the operator listed for the black hole, not just
            // the one that resolved. A world can contain two of them.
            var singularityAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (cfg.SingularitySubtypes != null)
                foreach (string s in cfg.SingularitySubtypes)
                    if (!string.IsNullOrWhiteSpace(s)) singularityAliases.Add(s.Trim());

            foreach (var def in generators)
            {
                if (def == null) continue;

                string id = def.Id.SubtypeName;
                if (string.IsNullOrWhiteSpace(id)) continue;
                id = id.Trim();

                if (Stock.Contains(id)) continue;
                if (id.StartsWith("ProcSys_", StringComparison.OrdinalIgnoreCase)) continue;

                if (NeverAWorld.Contains(id))
                { _skipped.Add(id + " -- not a world, it is scenery"); continue; }

                if (HasUnboundedAtmosphere(def))
                {
                    _skipped.Add(id + " -- its atmosphere has no altitude limit, so it is a " +
                                 "body another mod draws and manages, not a world to land on");
                    continue;
                }

                // Name filter. The exact stock list above already catches
                // Keen's five, but modders copy those definitions to start
                // from, so "SomethingTutorial" and "MyModExample" keep turning
                // up in the wild under names this mod cannot know in advance.
                // Anything advertising itself as a tutorial or an example is
                // not a world somebody wants in their system.
                string word = MatchedExcludeWord(id, cfg);
                if (word != null)
                { _skipped.Add(id + " -- name contains '" + word + "'"); continue; }

                if (blacklist.Contains(id))
                { _skipped.Add(id + " -- listed in ModdedPlanetBlacklist"); continue; }

                if (singularityAliases.Contains(id) || PlanetGeometry.IsExoticGenerator(id))
                { _skipped.Add(id + " -- reserved as a Singularity body"); continue; }

                // Named as a black hole but not in anybody's config. Kept out
                // of the pools regardless: see LooksLikeABlackHole.
                if (LooksLikeABlackHole(id))
                {
                    _skipped.Add(id + " -- its name says black hole, and a black hole is not " +
                                 "an ordinary world. Add it to SingularitySubtypes to use it as " +
                                 "one; it will never be placed on a normal orbit.");
                    continue;
                }

                if (InAnyPool(cfg, id)) continue;   // already configured by hand

                float gravity = SafeGravity(def);
                if (gravity > ExoticGravityG)
                {
                    _skipped.Add(id + " -- " + gravity.ToString("0.#") + "g is beyond the " +
                                 ExoticGravityG.ToString("0.#") + "g limit for an ordinary world");
                    continue;
                }

                var entry = new Entry { SubtypeId = id };
                entry.Meta = ReadMetadata(def, id, gravity, out entry.Note);
                entry.IsMoonLike = LooksLikeAMoon(def, gravity);
                _found.Add(entry);
            }

            // Ordinal sort, so the same mod set always produces the same pools
            // and therefore the same layout for a given seed. Definition
            // enumeration order is not contractual and must not leak into
            // generation.
            _found.Sort(delegate (Entry a, Entry b)
            {
                return string.CompareOrdinal(a.SubtypeId, b.SubtypeId);
            });
            _skipped.Sort(StringComparer.Ordinal);
        }

        /// <summary>
        /// The excluded word this subtype contains, or null.
        ///
        /// Plain case-insensitive substring, on purpose: "tutorial" has to
        /// catch EarthLikeTutorial, TutorialMars and My_Tutorial_Planet alike,
        /// and no amount of token splitting covers every way a modder writes a
        /// name. The cost of the bluntness is that a genuine world with one of
        /// these words in its SubtypeId is refused -- which is why the list is
        /// config, and why every skip is named in /procsys doctor rather than
        /// happening quietly.
        /// </summary>
        private static string MatchedExcludeWord(string subtype, ValidatedConfig cfg)
        {
            if (cfg.ModdedPlanetExcludeWords == null) return null;
            foreach (string w in cfg.ModdedPlanetExcludeWords)
            {
                if (string.IsNullOrWhiteSpace(w)) continue;
                if (subtype.IndexOf(w.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                    return w.Trim();
            }
            return null;
        }

        /// <summary>
        /// Moon or planet. Low gravity and no atmosphere is the pairing that
        /// actually reads as a moon in this game; either alone does not.
        /// Airless high-gravity worlds exist and are planets, and thin-air
        /// low-gravity worlds are the classic small planet.
        /// </summary>
        private static bool LooksLikeAMoon(MyPlanetGeneratorDefinition def, float gravity)
        {
            bool air = false;
            try { air = def.HasAtmosphere; } catch { }
            return !air && gravity > 0f && gravity <= 0.5f;
        }

        /// <summary>
        /// Does this definition claim an atmosphere with no ceiling?
        ///
        /// FALSE ON ANY DOUBT. A definition that will not answer, or that has
        /// no atmosphere at all, is left to the rest of the filters. The cost
        /// of a false positive here is a world silently missing from somebody's
        /// system, which is worse than the fog it would have prevented.
        /// </summary>
        private static bool HasUnboundedAtmosphere(MyPlanetGeneratorDefinition def)
        {
            try
            {
                if (def == null || !def.HasAtmosphere) return false;
                return def.Atmosphere.LimitAltitude > UnboundedAtmosphereMetres;
            }
            catch
            {
                return false;
            }
        }

        private static float SafeGravity(MyPlanetGeneratorDefinition def)
        {
            try { return def.SurfaceGravity; } catch { return 1f; }
        }

        // ===================================================================
        //  Metadata read out of the definition
        // ===================================================================

        /// <summary>
        /// Build the same CustomPlanet a human would have written by running
        /// scan_planets.py against the mod's sbc.
        ///
        /// Every read is individually guarded. A planet mod that ships a
        /// partially-filled definition should cost that ONE field, not the
        /// whole entry -- and definitely not the world's generation.
        /// </summary>
        private static CustomPlanet ReadMetadata(MyPlanetGeneratorDefinition def, string id,
                                                 float gravity, out string note)
        {
            var meta = new CustomPlanet { SubtypeId = id, Gravity = gravity };
            var missing = new List<string>();

            // -- hill max: the one field that changes where the body lands ---
            try
            {
                float max = def.HillParams.Max;
                // A zero or negative max is not a flat planet, it is a field
                // that was never filled in. Leaving HillMax at 0 makes
                // PlanetGeometry fall back to its default, which is the right
                // behaviour for unknown terrain.
                if (max > 0f) meta.HillMax = max;
                else missing.Add("HillParams");
            }
            catch { missing.Add("HillParams"); }

            // -- air ---------------------------------------------------------
            try
            {
                if (!def.HasAtmosphere)
                {
                    meta.Airless = true;
                }
                else
                {
                    try { meta.Breathable = def.Atmosphere.Breathable; }
                    catch { missing.Add("Atmosphere.Breathable"); }
                }
            }
            catch { missing.Add("HasAtmosphere"); }

            // -- ores --------------------------------------------------------
            //
            // OreMappings is the same source scan_planets.py reads. Start is
            // the depth in metres at which the ore first appears, which is
            // exactly what /procsys ores prints.
            try
            {
                var mappings = def.OreMappings;
                if (mappings != null && mappings.Length > 0)
                {
                    // Shallowest occurrence wins: a planet listing iron at 3 m
                    // and again at 40 m carries iron at 3 m.
                    var best = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    var order = new List<string>();

                    for (int i = 0; i < mappings.Length; i++)
                    {
                        string type = mappings[i].Type;
                        if (string.IsNullOrWhiteSpace(type)) continue;
                        string ore = OreInfo.Canonical(type.Trim());
                        if (ore == null) continue;

                        // Start is a FLOAT on MyPlanetOreMapping, even though
                        // every stock definition writes a whole number into it
                        // and scan_planets.py parses the XML with int(). The
                        // offline stub had it as int, so the harness compiled
                        // happily and the game did not -- the one error in the
                        // whole build. Rounded rather than truncated so a mod
                        // that writes 2.9 reports 3 m and not 2 m.
                        int depth = (int)Math.Round((double)mappings[i].Start);
                        if (depth < 0) depth = 0;

                        int existing;
                        if (best.TryGetValue(ore, out existing))
                        {
                            if (depth < existing) best[ore] = depth;
                        }
                        else
                        {
                            best[ore] = depth;
                            order.Add(ore);
                        }
                    }

                    if (order.Count > 0)
                    {
                        order.Sort(delegate (string a, string b)
                        {
                            int c = best[a].CompareTo(best[b]);
                            return c != 0 ? c : string.CompareOrdinal(a, b);
                        });

                        var bits = new List<string>();
                        foreach (string ore in order)
                        {
                            bits.Add(ore + " " + best[ore]);
                            if (string.Equals(ore, "Ice", StringComparison.OrdinalIgnoreCase))
                                meta.HasIce = true;
                        }
                        meta.Ores = string.Join(", ", bits.ToArray());
                    }
                }
                else missing.Add("OreMappings");
            }
            catch { missing.Add("OreMappings"); }

            note = missing.Count == 0
                ? "full metadata"
                : "no " + string.Join("/", missing.ToArray());
            return meta;
        }

        // ===================================================================
        //  Folding into the config
        // ===================================================================

        /// <summary>
        /// Discovered metadata is APPENDED, and a subtype already present in
        /// CustomPlanets is left alone. Someone who ran scan_planets.py and
        /// pasted the block in has expressed an opinion; a heuristic reading
        /// the same definition should not overwrite it.
        /// </summary>
        private static void MergeMetadata(ValidatedConfig cfg)
        {
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var merged = new List<CustomPlanet>();

            if (cfg.CustomPlanets != null)
                foreach (var p in cfg.CustomPlanets)
                {
                    if (p == null || string.IsNullOrWhiteSpace(p.SubtypeId)) continue;
                    existing.Add(p.SubtypeId.Trim());
                    merged.Add(p);
                }

            foreach (var e in _found)
                if (!existing.Contains(e.SubtypeId)) merged.Add(e.Meta);

            cfg.CustomPlanets = merged.ToArray();
            ReRegisterMetadata(cfg, cfg.CustomPlanets);
        }

        /// <summary>
        /// Push the merged table into the two lookups, then put the black hole
        /// back.
        ///
        /// RegisterCustomPlanets CLEARS the tables it fills -- that is
        /// documented on the method and is what makes it safe to call twice.
        /// It also means the singularity entry registered during
        /// ResolveOptionalContent is destroyed by this call, so it has to be
        /// written again afterwards. Getting this order wrong turns the black
        /// hole into an ordinary planet with a default survey line and no
        /// exotic flag, which would quietly re-enable /procsys goto on it.
        /// </summary>
        private static void ReRegisterMetadata(ValidatedConfig cfg, CustomPlanet[] planets)
        {
            PlanetGeometry.RegisterCustomPlanets(planets);
            OreInfo.RegisterCustomPlanets(planets);

            if (cfg != null && cfg.SingularityAvailable &&
                !string.IsNullOrWhiteSpace(cfg.SingularitySubtypeResolved))
            {
                PlanetGeometry.RegisterSingularity(cfg.SingularitySubtypeResolved,
                                                   cfg.SingularityHillMax,
                                                   cfg.SingularityGravityG);
            }
        }

        /// <summary>
        /// Add each discovered subtype to the pools, ModdedPlanetWeight times.
        ///
        /// Planets go into BOTH the inner and outer pool. The frost line
        /// splits this mod's own worlds into "close and warm" and "far and
        /// cold", and there is no field in a planet definition that says which
        /// a modded world was meant to be. Guessing produces a confident wrong
        /// answer -- a desert world filed as an ice giant -- so instead it
        /// stays eligible everywhere and the seed decides.
        /// </summary>
        private static void InjectIntoPools(ValidatedConfig cfg)
        {
            int weight = cfg.ModdedPlanetWeight;
            if (weight < 1) weight = 1;

            var inner = new List<string>(cfg.InnerGenerators ?? new string[0]);
            var outer = new List<string>(cfg.OuterGenerators ?? new string[0]);
            var moons = new List<string>(cfg.MoonGenerators ?? new string[0]);

            foreach (var e in _found)
            {
                for (int i = 0; i < weight; i++)
                {
                    if (e.IsMoonLike) moons.Add(e.SubtypeId);
                    else { inner.Add(e.SubtypeId); outer.Add(e.SubtypeId); }
                }
            }

            cfg.InnerGenerators = inner.ToArray();
            cfg.OuterGenerators = outer.ToArray();
            cfg.MoonGenerators = moons.ToArray();
        }

        /// <summary>
        /// The subtypes SystemGenerator must place at least one of.
        ///
        /// Weighting alone is not a promise. With twelve stock entries and one
        /// modded planet at weight two, roughly one seed in nine still puts
        /// zero of it in the system -- and the player's mental model is "I
        /// ticked it, so it is in there". Rerolling a world until a planet
        /// turns up is exactly the frustration this feature exists to remove,
        /// so the last step is a guarantee rather than better odds.
        ///
        /// Capped, because a player with twenty planet mods and fourteen
        /// orbits cannot have all of them and would rather keep a system that
        /// still looks generated than one that is entirely someone else's
        /// planets.
        ///
        /// THE CAP SCALES WITH THE SYSTEM, and this method is where "scales
        /// retroactively" is actually true. It runs from discovery on EVERY
        /// load, against the config as it stands at that moment -- so raising
        /// SystemCount in an existing world's config raises the guarantee on
        /// the next load with no other edit. It does not disturb a world that
        /// has already generated, because the layout lives in the save and is
        /// not re-rolled; the bigger promise is kept at the next reseed.
        ///
        /// See ValidatedConfig.GuaranteeBudget for the arithmetic and for why
        /// the share is 0.3.
        /// </summary>
        private static void BuildGuaranteeList(ValidatedConfig cfg)
        {
            cfg.GuaranteedGenerators = new string[0];
            cfg.GuaranteedMoonGenerators = new string[0];

            if (!cfg.GuaranteeModdedPlanets) return;

            int budget = cfg.GuaranteeBudget();
            if (budget <= 0) return;

            var planets = new List<string>();
            var moons = new List<string>();

            foreach (var e in _found)
            {
                if (planets.Count + moons.Count >= budget) break;
                if (e.IsMoonLike) moons.Add(e.SubtypeId);
                else planets.Add(e.SubtypeId);
            }

            cfg.GuaranteedGenerators = planets.ToArray();
            cfg.GuaranteedMoonGenerators = moons.ToArray();

            // Say where the budget came from, not just what it was. "the max is
            // 4" sends somebody to edit a setting that is no longer the binding
            // constraint; "4 scaled from 13 primaries" tells them the answer is
            // to build a bigger system or raise the floor.
            string source = cfg.ScaleGuaranteeWithSystemSize
                ? budget + " (scaled from " + cfg.MinPlanets + " primaries x " +
                  cfg.SystemCount + " system(s), floor " +
                  cfg.MaxGuaranteedModdedPlanets + ")"
                : budget + " (MaxGuaranteedModdedPlanets, scaling off)";

            Log.Info("Planet discovery: guarantee budget " + source + ", " +
                     (planets.Count + moons.Count) + " slot(s) used.");

            int dropped = _found.Count - planets.Count - moons.Count;
            if (dropped > 0)
                Log.Info("Planet discovery: " + dropped + " discovered planet(s) are in the " +
                         "pools but NOT guaranteed a slot -- the budget is " + source +
                         ". They can still roll normally.");
        }

        private static bool InAnyPool(ValidatedConfig cfg, string subtype)
        {
            return PoolHas(cfg.InnerGenerators, subtype)
                || PoolHas(cfg.OuterGenerators, subtype)
                || PoolHas(cfg.MoonGenerators, subtype);
        }

        private static bool PoolHas(string[] pool, string subtype)
        {
            if (pool == null) return false;
            for (int i = 0; i < pool.Length; i++)
                if (string.Equals(pool[i], subtype, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>One-line summary for /procsys doctor.</summary>
        public static string Describe()
        {
            if (!_ran) return "not run";
            if (_found.Count == 0)
                return "0 added" + (_skipped.Count > 0 ? ", " + _skipped.Count + " skipped" : "");
            return _found.Count + " added" +
                   (_skipped.Count > 0 ? ", " + _skipped.Count + " skipped" : "");
        }
    }
}
