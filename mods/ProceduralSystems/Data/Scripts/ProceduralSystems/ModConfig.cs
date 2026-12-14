using System;
using VRageMath;
using System.Collections.Generic;
using System.Xml.Serialization;

namespace ProceduralSystems
{
    /// <summary>
    /// Everything a server operator can tune without recompiling.
    ///
    /// The file lives at:
    ///   %APPDATA%\SpaceEngineers\Saves\{world}\Storage\ProceduralSystems\ProcSys_config.xml
    ///
    /// The mod writes a default file on first run so operators have a
    /// documented starting point. Edit it with the game closed; it is read
    /// once at LoadData and never again until the next server start.
    ///
    /// A field added here IS added to a config file that already exists.
    /// ConfigIO compares the file against a reference serialisation on load
    /// and, if anything is missing, rewrites it from the object it just read --
    /// so every value the operator set is preserved and only the new elements
    /// appear, at their defaults. The previous file is kept as
    /// ProcSys_config.backup.xml. A file that fails to PARSE is never
    /// rewritten.
    ///
    /// All size fields are in KILOMETRES in the file (human-readable) and
    /// converted to metres internally by Validate(). The code everywhere
    /// else uses metres -- this is the only place km appears.
    /// </summary>
    [XmlRoot("ProceduralSystemsConfig")]
    public class ModConfig
    {
        // ---- Seed ----------------------------------------------------------

        /// <summary>
        /// 0 = use the world's ProceduralSeed, or the built-in fallback (1337)
        /// if that is also 0. Set a non-zero value to lock the system to a
        /// specific seed regardless of world settings.
        /// </summary>
        [XmlElement] public int Seed = 0;

        // ---- Admin gate ----------------------------------------------------

        /// <summary>
        /// Commands listed here require the issuing player to be an admin.
        /// Every command name works: status, info, nearest, goto, gps, theme,
        /// seed, map, ores, find, travel, water, star, config, doctor, reseed.
        /// Default: reseed, goto and water.
        ///
        /// EVERY one of those sixteen is honoured. Six of them -- map, ores,
        /// find, travel, star and config -- silently ignored this list until
        /// they were fixed, so an operator locking down a public server listed
        /// them, saw no error, and did not get what they asked for.
        ///
        /// /procsys help is deliberately NOT gateable. It is how a player finds
        /// out what exists; a server that hides it has locked people out of the
        /// mod rather than locked down a command.
        /// </summary>
        /// <remarks>
        /// ARRAY, not List. XmlSerializer APPENDS to an existing List rather
        /// than replacing it, so a List field with an initializer ends up
        /// holding the defaults PLUS everything in the file -- every entry
        /// silently doubled. Arrays are replaced wholesale. Do not change
        /// these back to List.
        /// </remarks>
        [XmlArray("AdminOnlyCommands")]
        [XmlArrayItem("Command")]
        public string[] AdminOnlyCommands = { "reseed", "goto", "water" };

        // ---- Generator knobs -----------------------------------------------

        /// <summary>
        /// PRIMARIES, not total bodies. Moons are added on top, averaging
        /// roughly 0.67 per primary, so the "Created N body/bodies" line in
        /// the log lands near 1.67x these numbers. 13-16 primaries gives about
        /// 24 bodies.
        ///
        /// Each body is a full voxel planet with its own storage. Raising this
        /// costs world-load time and save size in proportion -- 24 bodies take
        /// roughly 35-45 seconds to spawn on first generation.
        /// </summary>
        [XmlElement] public int    MinPlanets          = 13;
        [XmlElement] public int    MaxPlanets          = 16;

        /// <summary>
        /// How many separate solar systems this world contains.
        ///
        /// ONE IS THE DEFAULT AND THE DEFAULT IS THE POINT. At 1 the generator
        /// takes the path it has always taken, on the streams it has always
        /// used, and every seed produces exactly the system it produced before
        /// this setting existed. Nobody who does not ask for this pays for it.
        ///
        /// Above 1, the whole generator runs again per system on a derived
        /// seed, and each result is translated out to its own centre. So a
        /// three-system world is three complete systems -- own archetype, own
        /// planets, own moons, own belts, own names -- not one system cut into
        /// three pieces. System 0 is generated from the world seed itself, so
        /// raising this ADDS systems rather than replacing the one you had.
        ///
        /// WHAT IT COSTS. Everything multiplies: 13-16 primaries comes out
        /// near 24 bodies, so three systems is about 72 voxel planets. First
        /// generation runs roughly 35-45 seconds per system, save size grows
        /// in proportion, and every player gets a GPS marker per body unless
        /// they narrow what the markers show.
        ///
        /// ONLY THE FIRST SYSTEM GETS A STAR, for now. The star is entirely a
        /// Real Stars integration -- without that mod no system has ever had
        /// one -- and whether Real Stars supports more than one star in a
        /// world has not been established by reading their source, so this
        /// does not pretend it does.
        /// </summary>
        [XmlElement] public int    SystemCount         = 1;

        /// <summary>
        /// Minimum distance between the centres of two systems, kilometres.
        ///
        /// The floor, not the spacing: systems are pushed further apart when
        /// their own extents demand it, because a system 40,000 km across
        /// needs more than 20,000 km of separation to be a separate place.
        /// </summary>
        [XmlElement] public double SystemSpacingKm     = 20000.0;

        /// <summary>Distance of innermost orbit from origin, kilometres.</summary>
        [XmlElement] public double InnerOrbitKm        = 1000.0;
        [XmlElement] public double MinOrbitGapKm       = 800.0;
        [XmlElement] public double MaxOrbitGapKm       = 3500.0;

        /// <summary>Max inclination spread, radians.</summary>
        [XmlElement] public float  MaxInclination      = 0.12f;

        [XmlElement] public float  MinPlanetSizeKm     = 60f;
        [XmlElement] public float  MaxPlanetSizeKm     = 120f;

        /// <summary>
        /// Planets at or beyond this orbit index draw from OuterGenerators.
        /// Scales with MaxPlanets: at 3 with 16 primaries only the innermost
        /// three would be temperate and the other thirteen all frozen.
        /// </summary>
        [XmlElement] public int    FrostLineIndex      = 6;

        [XmlElement] public float  MoonParentMinSizeKm = 75f;
        [XmlElement] public int    MaxMoonsPerPlanet   = 2;
        [XmlElement] public float  MoonMinSizeRatio    = 0.28f;
        [XmlElement] public float  MoonMaxSizeRatio    = 0.45f;
        [XmlElement] public float  MinMoonSizeKm       = 19f;
        /// <summary>
        /// Moon orbit radius, in multiples of the PARENT's radius.
        ///
        /// 2.5 to 6 is tuned for Space Engineers' own gravity, where a
        /// planet's pull falls off as the seventh power of distance and a
        /// parent contributes about 0.004g at its moon's surface. Moons look
        /// close and behave normally.
        ///
        /// A MOD THAT CHANGES GRAVITY FALLOFF CHANGES THIS. Real Orbits sets
        /// every planet to true inverse square, at which the same parent pulls
        /// 0.21g against a 0.25g moon and a player standing on the near face
        /// finds "down" tilted forty degrees into the hillside. See
        /// ModCompat.RealOrbitsWorkshopId. Raising the minimum to 5.5 takes the
        /// worst case back under 11 degrees; the mod says so in the log and in
        /// /procsys doctor when it sees that combination.
        ///
        /// The default is deliberately NOT raised for everybody. It would
        /// spread every moon system out for the majority who are already at
        /// 1.7 degrees, and move every moon in every seed.
        /// </summary>
        [XmlElement] public float  MoonMinOrbitFactor  = 2.5f;

        /// <summary>
        /// The minimum this setting needs to be before a moon stays flat under
        /// true inverse-square gravity. Measured, not guessed: over 200,000
        /// random moons at the other defaults, 5.5 puts the worst tilt at 10.6
        /// degrees and 0.1% of moons past 10.
        /// </summary>
        public const float MoonFactorSafeUnderInverseSquare = 5.5f;
        [XmlElement] public float  MoonMaxOrbitFactor  = 6.0f;

        // ====================================================================
        //  Captured asteroids
        // ====================================================================
        //
        // Irregular rocks, spawned as procedural voxel maps rather than as
        // planets, because that is what a captured body is: too light to have
        // pulled itself round, and with no gravity of its own. See AsteroidSpec.
        //
        // ALL OF THIS IS NEW GENERATION ON A NEW RNG STREAM. Adding it cannot
        // move a planet in any existing seed -- the planet list and every draw
        // that builds it are untouched, and these bodies live in their own
        // list. Turning the feature off does not restore an older world; it
        // just stops the rocks appearing in the next one.

        /// <summary>Generate captured asteroid moons and binary asteroids at all.</summary>
        [XmlElement] public bool   AsteroidBodies       = true;

        /// <summary>
        /// Chance per SLOT of an eligible planet gaining a captured rock.
        ///
        /// Eligible means big enough to hold a moon at all -- the same
        /// MoonParentMinSizeKm gate real moons use. A captured body around a
        /// small world is not impossible, it just looks like a mistake.
        ///
        /// This is rolled once per slot up to AsteroidMoonMaxCount, the way
        /// MaxMoonsPerPlanet is rolled, rather than once as a coin. A single
        /// roll can only ever produce nought or one, and a lone rock reads as
        /// a spawn; captured populations come in handfuls. At the default 0.30
        /// over 3 slots a planet averages 0.9 rocks, so the feature is no
        /// rarer per planet than it was, it is just no longer capped at one.
        /// </summary>
        [XmlElement] public float  AsteroidMoonChance   = 0.30f;

        /// <summary>How many captured rocks one planet may hold.</summary>
        [XmlElement] public int    AsteroidMoonMaxCount = 3;

        /// <summary>
        /// Once a planet is known to hold captured rocks, the chance of each
        /// FURTHER slot beyond the first being filled.
        ///
        /// Kept separate from AsteroidMoonChance so the two questions stay
        /// separate: how often a planet has rocks, and how many it has when it
        /// does. Folding them together turns every increase in swarm size into
        /// an increase in how many planets carry rocks at all, which is not the
        /// same knob and not the one anybody wants.
        /// </summary>
        [XmlElement] public float  AsteroidSwarmChance  = 0.55f;

        /// <summary>
        /// Radius in METRES, not diameter. 9,500 is a 19 km rock, which is
        /// Phobos at 22 km and Deimos at 12. The floor is 1,200 -- a 2.4 km
        /// body, well clear of the 90-420 m the belts scatter, so a captured
        /// moon never reads as a stray belt rock that wandered.
        ///
        /// The ceiling is 30,000 and it is a SANITY BOUND, not an engine
        /// limit: there is no clamp anywhere in Space Engineers' creation path
        /// and the octree is lazy, so the cost of a large one is a seed and two
        /// leaves until somebody mines it. What a 60 km rock costs is
        /// believability.
        /// </summary>
        [XmlElement] public float  AsteroidMoonMinRadiusM = 1200f;
        [XmlElement] public float  AsteroidMoonMaxRadiusM = 9500f;

        /// <summary>
        /// How sharply rock sizes skew small. 1.0 is the old uniform draw.
        ///
        /// Uniform was wrong twice over. Real size distributions are power
        /// law -- many small bodies, few large -- and a uniform draw between
        /// 1,200 and 9,500 put the median at 4,783 m, so nearly every rock
        /// came out the same middling size and finding a big one was never an
        /// event. At the default 2.2 the median falls to about 3,000 m and the
        /// 19 km monsters become genuinely rare.
        ///
        /// This is also the only honest lever on "worth flying to". Ore inside
        /// a procedural voxel map is chosen by the game's own generator from
        /// the deposit seed; CreateProceduralVoxelMap takes no ore mapping and
        /// there is no equivalent of a planet's OreMappings. What a rock is
        /// made of cannot be steered from here. How much of it there is can.
        /// </summary>
        [XmlElement] public float  AsteroidSizeExponent = 2.2f;

        /// <summary>
        /// Orbit radius for a captured moon, in multiples of the PARENT's
        /// radius, and deliberately outside the band real moons use.
        ///
        /// MoonMinOrbitFactor to MoonMaxOrbitFactor is where AddMoons puts
        /// spherical moons. Putting rocks in the same band means the two can
        /// be generated into each other, and nothing downstream would catch it
        /// -- the clearance pass walks planets, and a voxel map is not one.
        /// Starting where the moons stop removes the problem instead of
        /// detecting it.
        /// </summary>
        [XmlElement] public float  AsteroidMoonOrbitPad = 1.6f;

        /// <summary>
        /// How far the captured shell extends past its inner edge, as a
        /// multiple of it. The old value was effectively 1.45, which with one
        /// rock per planet was invisible; with a swarm it would stack several
        /// rocks at nearly the same distance. Each rock takes its own slice of
        /// this shell, so widening it is what keeps a swarm looking scattered.
        /// </summary>
        [XmlElement] public float  AsteroidMoonShellWidth = 2.4f;

        /// <summary>
        /// Maximum tilt of a captured rock off the system plane, in DEGREES,
        /// and the whole reason a captured body reads as captured.
        ///
        /// Nothing in this mod orbits -- bodies are placed and stay placed --
        /// so the textbook signature of a captured moon, a retrograde orbit,
        /// cannot be expressed at all. Inclination can, and it was backwards:
        /// rocks sat within 20 degrees of the plane while the steeply tilted
        /// moon plane AddMoons calls "captured" runs 51 to 80. The genuinely
        /// captured bodies were the tidiest things in the system.
        ///
        /// The draw is biased away from zero rather than uniform, so a rock is
        /// never merely a moon that missed.
        /// </summary>
        [XmlElement] public float  AsteroidInclinationDeg = 62f;

        /// <summary>
        /// Chance per system of a binary asteroid: a large rock on its own
        /// orbit about the star, with a smaller one orbiting it. Ida and
        /// Dactyl, Didymos and Dimorphos.
        ///
        /// This is the inverse of a captured moon and the reason AsteroidSpec
        /// can name another asteroid as its parent.
        /// </summary>
        [XmlElement] public float  BinaryAsteroidChance = 0.45f;

        /// <summary>
        /// The companion's radius as a fraction of the primary's. Dimorphos is
        /// about a fifth of Didymos; Dactyl about a twentieth of Ida. A fifth
        /// is the readable end of that range -- much smaller and the pair does
        /// not read as a pair.
        /// </summary>
        [XmlElement] public float  BinaryCompanionRatio = 0.22f;
        [XmlElement] public double MinSurfaceGapKm     = 30.0;

        // ---- Custom planets ------------------------------------------------

        /// <summary>
        /// Metadata for planets from other mods.
        ///
        /// A subtype can be dropped straight into a generator pool and it will
        /// spawn, but everything built on top degrades without this: placement
        /// falls back to a default hill-max, the GPS marker gets no survey
        /// line, and /procsys ores and find return nothing for it.
        ///
        /// Generate these entries with scan_planets.py rather than writing
        /// them by hand -- it reads the planet mod's own sbc.
        /// </summary>
        [XmlArray("CustomPlanets")]
        [XmlArrayItem("Planet")]
        public CustomPlanet[] CustomPlanets = new CustomPlanet[0];

        // ---- Belts and rings -----------------------------------------------

        /// <summary>
        /// Asteroid belts are spawned ONCE and persist. They are not streamed
        /// by distance: streaming would unload anything a player has mined and
        /// lose the work. The cost is a permanent entity count, which is what
        /// the rock limits below are for. Roughly 200 rocks is comfortable;
        /// 1000 on a heavily modded server is not.
        /// </summary>
        [XmlElement] public bool  BeltsEnabled      = true;
        [XmlElement] public int   MaxBelts          = 2;
        [XmlElement] public int   MinBeltRocks      = 40;
        [XmlElement] public int   MaxBeltRocks      = 90;

        [XmlElement] public bool  RingsEnabled      = true;
        [XmlElement] public int   MaxRings          = 2;
        [XmlElement] public float RingChance        = 0.25f;
        [XmlElement] public float RingParentMinSizeKm = 95f;
        [XmlElement] public int   MinRingRocks      = 30;
        [XmlElement] public int   MaxRingRocks      = 70;

        /// <summary>Asteroid radius in metres, as passed to the voxel generator.</summary>
        [XmlElement] public float MinAsteroidRadiusM = 90f;
        [XmlElement] public float MaxAsteroidRadiusM = 420f;

        // ---- Real Stars integration ----------------------------------------
        //
        // Real Stars (workshop 3152436752) replaces the skybox sun with actual
        // star bodies and gives planets per-body day/night cycles. When it is
        // present this mod hands it a star for the system and a rotation period
        // for each world; when it is absent every field below is inert and the
        // world behaves exactly as it did before.
        //
        // NOTHING HERE APPLIES TO AN EXISTING SAVE. A world generated before
        // this feature existed is migrated with Star left null and no cycles
        // pushed, on the same rule that governs every other migration in this
        // mod: never change a system a player has already built in. Start a new
        // world, or /procsys reseed, to get a star.

        /// <summary>Master switch. False disables the integration even if Real
        /// Stars is installed and the channel is set.</summary>
        [XmlElement] public bool RealStarsEnabled = true;

        /// <summary>
        /// LEAVE THIS AT 0 unless something has broken.
        ///
        /// 0 means "use the channel id built into RealStarsApi.cs", which is
        /// the real one, read out of the RealStarsApiClient.cs that ships
        /// inside the Real Stars mod. It is not a placeholder and the
        /// integration works out of the box.
        ///
        /// The override exists for exactly one situation: Echthros changes the
        /// channel in a future update and this mod has not caught up. If the
        /// star is not appearing, run /procsys star FIRST -- the usual cause is
        /// Real Stars not being enabled in the world, and changing this number
        /// will not fix that.
        /// </summary>
        [XmlElement] public long RealStarsApiChannel = 0;

        /// <summary>
        /// Star radius range in kilometres. Radii, not diameters.
        ///
        /// Real Stars ALSO wants kilometres -- its StarInfo.Radius is
        /// multiplied by 1000 wherever it is used as a distance. This mod
        /// stores metres internally like everything else and converts back at
        /// the API boundary. Getting that backwards is not a rounding error:
        /// it made a 563 km star into a 563,000 km one whose incineration
        /// sphere covered the entire system, and killed a player standing 78
        /// metres from the world origin.
        /// </summary>
        [XmlElement] public float StarMinRadiusKm = 250f;
        [XmlElement] public float StarMaxRadiusKm = 900f;

        /// <summary>Visual intensity of the star effect and of the light it
        /// casts. Passed straight through to SpawnStar.</summary>
        [XmlElement] public float StarEffectBrightness = 1.0f;
        [XmlElement] public float StarLightBrightness = 1.0f;

        /// <summary>
        /// Incineration radius as a MULTIPLE OF THE STAR RADIUS, measured from
        /// the star's centre. Real Stars only applies damage at all when this
        /// works out larger than the radius, so values at or below 1 mean no
        /// star damage.
        ///
        /// This also sets how far the star has to sit from the world origin --
        /// see SystemGenerator.PlaceStar. Raising it pushes the star outward
        /// or shrinks it, whichever the system has room for.
        /// </summary>
        [XmlElement] public float StarDamageRadiusFactor = 1.6f;

        /// <summary>Surface gravity of the star in g, and its falloff exponent.
        /// A star with gravity is a hazard AND a navigation aid; set the
        /// strength to 0 for a purely decorative one.</summary>
        [XmlElement] public float StarGravityG = 15f;
        [XmlElement] public float StarGravityFalloff = 5.0f;

        /// <summary>
        /// Solar radiation strength, 1.0 being Real Stars' own default.
        ///
        /// This is the knob behind dying of Radioactivity while standing on an
        /// airless world in daylight. Real Stars protects you in proportion to
        /// AIR DENSITY -- GetAirDensity(position) * SolarRadiationProtectionFactor
        /// -- so protection on an airless body is exactly zero, and this
        /// generator makes a lot of airless bodies: Cratered, Basin, Rift,
        /// Moon, Europa, Titan.
        ///
        /// 0 turns star radiation off without touching SunDamagePlayers, so
        /// the incineration sphere near the star still works. Lower it rather
        /// than disabling it if you want airless worlds hostile but survivable
        /// in a suit.
        ///
        /// Applied when the star is created. To change it on a world that
        /// already has one, use /procsys star radiation &lt;value&gt;.
        /// </summary>
        [XmlElement] public float StarRadiationStrength = 1.0f;

        /// <summary>Per-planet day/night cycles. Off leaves every world in Real
        /// Stars' own default state.</summary>
        [XmlElement] public bool DayCyclesEnabled = true;

        /// <summary>
        /// Name the best body to start on, in the welcome message every player
        /// gets and in /procsys start. Chosen by StartPicker from breathable
        /// air, ice, the starter ores, gravity and hazards; the same answer for
        /// everyone on a seed. Advice only: nobody is moved by this setting.
        /// </summary>
        [XmlElement] public bool RecommendStart = true;

        /// <summary>
        /// Put a player's FIRST EVER spawn in this world on the recommended
        /// body, 2 km above flat, dry ground on its day side (a slope test at
        /// five points, Water Mod's seas skipped), instead of wherever the
        /// game's respawn screen would have dropped them. Once per identity, remembered
        /// in the world, so a rejoin or a server restart never moves anyone
        /// again. Requires RecommendStart. Off means the game decides, as it
        /// always has.
        /// </summary>
        [XmlElement] public bool SteerFirstSpawn = false;   // withdrawn; see Validate

        /// <summary>Day length range in MINUTES. Written in minutes because
        /// that is how anyone thinks about it; converted to the seconds Real
        /// Stars wants by Validate().</summary>
        [XmlElement] public float MinDayMinutes = 16f;
        [XmlElement] public float MaxDayMinutes = 90f;

        /// <summary>
        /// How many of the innermost planets are candidates for being
        /// NEAR-LOCKED -- a day so long the terminator barely moves. Roughly a
        /// third of the candidates take it. Set 0 to disable.
        ///
        /// Not true tidal locking, and it cannot be: Real Stars'
        /// API_SetPlanetInfo hardcodes DayCycleEnabled = true and ignores the
        /// flag you pass it, then clamps the period to at least one second. An
        /// earlier build asked for "locked, 0 seconds" and got a planet
        /// spinning ONCE PER SECOND -- the exact opposite. A very long day is
        /// the honest approximation available through this API.
        /// </summary>
        [XmlElement] public int TidalLockInnerCount = 2;

        /// <summary>Chance a moon is near-locked to its parent rather than
        /// given a day of its own.</summary>
        [XmlElement] public float MoonTidalLockChance = 0.55f;

        /// <summary>Day length in HOURS for a near-locked body.</summary>
        [XmlElement] public float LockedDayHours = 24f;

        // ---- Singularity systems -------------------------------------------
        //
        // A rare system archetype with a black hole at the centre instead of a
        // star at the centre. Requires a mod that supplies a black hole planet
        // generator -- Terminus (workshop 3481843850) is the one this is tuned
        // for. If no matching generator is loaded the archetype never rolls,
        // and the roll happens on its own RNG stream so turning this on or off
        // does not disturb any other seed's layout.

        [XmlElement] public bool SingularityEnabled = true;

        /// <summary>Probability that any given seed produces a Singularity
        /// system, if a black hole generator is available.</summary>
        [XmlElement] public float SingularityChance = 0.08f;

        /// <summary>
        /// Workshop id checked as a fallback when the planet definition scan is
        /// unavailable. 0 skips the check.
        /// </summary>
        [XmlElement] public ulong SingularityWorkshopId = 3481843850;

        /// <summary>
        /// Candidate planet generator SubtypeIds, in preference order. The
        /// first one that is actually loaded wins.
        ///
        /// This is an ALIAS list, not a random pool: a reuploaded copy of the
        /// same mod can carry a different SubtypeId, and listing the spellings
        /// you might meet is cheaper than a broken feature.
        ///
        /// The first entry is Terminus's REAL SubtypeId, read out of its own
        /// Terminus.sbc. Note the space and the parentheses -- that spelling is
        /// why guessing at it does not work, and an earlier build of this list
        /// guessed at all three entries and matched none of them. Run
        /// scan_planets.py against any other black hole mod to read its
        /// SubtypeId the same way.
        /// </summary>
        [XmlArray("SingularitySubtypes")]
        [XmlArrayItem("Subtype")]
        public string[] SingularitySubtypes =
            { "Terminus (Black Hole)", "Terminus", "BlackHole" };

        /// <summary>Display name of the body. Cosmetic.</summary>
        [XmlElement] public string SingularityName = "Terminus";

        /// <summary>Diameter in kilometres.</summary>
        [XmlElement] public float SingularitySizeKm = 120f;

        /// <summary>HillParams Max for the black hole generator, used to
        /// predict its octree storage size. See PlanetGeometry. Terminus
        /// declares Max="0.01" in its own sbc.</summary>
        [XmlElement] public float SingularityHillMax = 0.01f;

        /// <summary>
        /// Surface gravity in g and falloff exponent of the black hole, as
        /// declared by its own planet definition. These are NOT applied to the
        /// body -- the black hole mod owns that -- they are used to work out
        /// how far away the nearest planet has to be. Terminus ships 100000g
        /// with a falloff of 3.6.
        /// </summary>
        [XmlElement] public float SingularityGravityG = 100000f;
        [XmlElement] public float SingularityGravityFalloff = 3.6f;

        /// <summary>
        /// Gravity, in g, that the innermost orbit is allowed to sit in. The
        /// clearance radius is derived from this rather than typed in, because
        /// a hand-picked distance goes silently wrong the moment anyone edits
        /// the size or the gravity above. 0.05g is roughly "a large ship can
        /// hold station on ion thrust".
        /// </summary>
        [XmlElement] public float SingularitySafeGravityG = 0.05f;

        // ---- Planets from other mods ---------------------------------------

        /// <summary>
        /// Put every planet generator from another mod into the generator
        /// pools automatically, on a NEW world or a reseed.
        ///
        /// The reasoning is that subscribing to a planet mod is already the
        /// act of asking for that planet. Requiring a second step -- opening
        /// this file and typing a SubtypeId you have to go and look up -- is
        /// how people end up with a system that contains none of the worlds
        /// they installed and no explanation.
        ///
        /// Discovered planets are not second-class: their hill params,
        /// gravity, atmosphere and ore mappings are read from the definition,
        /// so placement, GPS survey lines and /procsys ores all work for them.
        ///
        /// Turn off if you want the pools to be exactly what is written below
        /// and nothing else.
        /// </summary>
        [XmlElement] public bool AutoAddModdedPlanets = true;

        /// <summary>
        /// How many pool entries each discovered planet gets. The pools are
        /// weighted by repetition, so 2 means a modded world is twice as
        /// likely per orbit as any single stock one.
        ///
        /// This affects HOW MANY turn up, not WHETHER they turn up -- that is
        /// GuaranteeModdedPlanets below.
        /// </summary>
        [XmlElement] public int ModdedPlanetWeight = 2;

        /// <summary>
        /// Place at least one of every discovered planet, regardless of what
        /// the dice said.
        ///
        /// Weighting alone leaves a real chance of a system with none of a
        /// given modded world in it, and "reroll the world until my planet
        /// shows up" is a miserable first hour. With this on, a subscribed
        /// planet is a promise rather than a probability.
        /// </summary>
        [XmlElement] public bool GuaranteeModdedPlanets = true;

        // ---- Ore randomisation ---------------------------------------------

        /// <summary>
        /// Give each planet its own ore table, so "it is a Rift, it will have
        /// uranium" stops being true and surveying a world means something.
        ///
        ///     Off       the shipped ore tables. The default, and the only
        ///               value that commits this world to nothing.
        ///     Shuffle   each planet keeps its ENTIRE ore roster; what moves is
        ///               where and how deep each ore sits. Cannot strand a
        ///               system, because a permutation cannot take an ore away.
        ///     Reassign  the roster itself changes. Some ores are absent from a
        ///               world, some appear twice. This is the one that makes
        ///               exploration matter, and the one that needs the
        ///               system-scope guarantee behind it.
        ///
        /// WHAT THIS DOES NOT MOVE: where the ore bodies are. The deposits are
        /// painted into the shipped maps and keep their exact shapes, sizes and
        /// positions. Only their contents change. So a surveyor still learns
        /// that Rift puts its deposits along the ridges.
        ///
        /// DECIDE IT BEFORE YOU GENERATE. The choice is baked into the layout
        /// at generation and is not re-read afterwards, so changing it later
        /// affects new systems and reseeds, never a world already running.
        /// That is deliberate: re-deciding on every load would move ore under
        /// somebody's base every time they edited a file.
        ///
        /// Turning it back Off is always safe. The variant definitions are
        /// registered in every world whatever this says, so a world generated
        /// with randomisation on still loads with it off.
        ///
        /// Under Reassign the STARTING planet is left on Shuffle whatever this
        /// says. A start with no iron is not a hard start, it is a dead one.
        ///
        /// STANDARD EDITION ONLY. It forks this mod's own archetypes and
        /// nothing else. Keen's planet definitions are left alone deliberately:
        /// other mods reference them by name and expect what the base game
        /// says they contain. In the Vanilla edition this setting is inert and
        /// harmless whatever it is set to.
        /// </summary>
        [XmlElement] public string OreRandomization = "Off";

        /// <summary>
        /// Ceiling on that promise. Twenty planet mods cannot all be
        /// guaranteed a slot in a fourteen-orbit system without the result
        /// being entirely other people's planets, so the guarantee stops here
        /// and the rest compete on weight like everything else.
        ///
        /// SINCE SCALING WAS ADDED THIS IS A FLOOR AS WELL AS A CEILING -- see
        /// ScaleGuaranteeWithSystemSize below. With scaling on, the effective
        /// budget is whichever is larger, this number or the scaled one, so
        /// raising it still raises the guarantee and nobody's existing setting
        /// was quietly turned into something smaller.
        ///
        /// The generator additionally refuses to overwrite more than half the
        /// primaries, whatever this is set to.
        /// </summary>
        [XmlElement] public int MaxGuaranteedModdedPlanets = 4;

        /// <summary>
        /// Scale the guarantee with how big the system actually is.
        ///
        /// A fixed count stopped making sense when SystemCount arrived. Four
        /// guaranteed modded worlds is about a third of a stock thirteen-planet
        /// system and reads as generous; the same four spread across FIVE
        /// systems of sixteen is four worlds in eighty, which is not a promise
        /// anybody would notice being kept. The player did not change their
        /// planet subscriptions, they changed the size of the sky.
        ///
        /// So the budget becomes a share of the primary slots the system is
        /// guaranteed to have:
        ///
        ///     scaled = ceil(MinPlanets * SystemCount * GuaranteeShareOfPrimaries)
        ///     budget = max(MaxGuaranteedModdedPlanets, scaled)
        ///
        /// MinPlanets and not MaxPlanets, because MinPlanets is the count the
        /// system is promised; guaranteeing slots against a maximum a small
        /// roll may not reach would be promising a seat in a row that does not
        /// exist.
        ///
        /// IT APPLIES RETROACTIVELY, in the only sense that is safe. The
        /// guarantee list is rebuilt from discovery on every load, so an
        /// existing world picks the new budget up the moment this setting
        /// appears in its config -- no hand-editing. What it does NOT do is
        /// change a world that already generated: the layout is stored in the
        /// save and is not re-rolled. The larger guarantee takes effect on the
        /// next /procsys reseed or the next new world, which is the only place
        /// it could take effect without deleting somebody's base.
        ///
        /// Turn off for the exact pre-scaling behaviour.
        /// </summary>
        [XmlElement] public bool ScaleGuaranteeWithSystemSize = true;

        /// <summary>
        /// SubtypeIds to leave out of discovery. For a planet mod you keep
        /// installed for something else, or a world you do not want in the
        /// rotation.
        /// </summary>
        [XmlArray("ModdedPlanetBlacklist")]
        [XmlArrayItem("Subtype")]
        public string[] ModdedPlanetBlacklist = new string[0];

        /// <summary>
        /// Refuse any discovered subtype whose name CONTAINS one of these
        /// words, case-insensitively.
        ///
        /// The base game ships five planet generators that are teaching
        /// material rather than worlds -- EarthLikeTutorial, MarsTutorial,
        /// MoonTutorial, EarthLikeModExample and SystemTestMap -- and loads
        /// them in every world. Those five are excluded by name outright, but
        /// modders start from those files, so the same words keep appearing on
        /// planets nobody wants in a system.
        ///
        /// A blunt substring match. "tutorial" catches EarthLikeTutorial,
        /// TutorialMars and My_Tutorial_Planet alike, which is the point. The
        /// cost is that a real world with one of these words in its SubtypeId
        /// is refused -- /procsys doctor names every skip and the reason, so
        /// it is visible rather than mysterious, and you can empty this list.
        /// </summary>
        // ---- Marker visibility, spawn pacing, variety -----------------------

        /// <summary>
        /// Which marker categories new players see. Each player can change
        /// their own with /procsys gps, and that choice is remembered.
        ///
        /// A full system is roughly 24 markers, permanently on the HUD. On a
        /// server where people also run their own GPS lists that is a lot of
        /// sky to give up, and until now there was no way to give any of it
        /// back short of deleting the markers by hand every reload.
        ///
        /// A black hole's marker ignores all of this. It is a hazard warning.
        /// </summary>
        [XmlElement] public bool GpsShowPlanets = true;
        [XmlElement] public bool GpsShowMoons   = true;
        [XmlElement] public bool GpsShowBelts   = true;
        [XmlElement] public bool GpsShowStar    = true;

        /// <summary>
        /// Prefer planet types the system does not already have.
        ///
        /// ON by default. It shipped off, because turning it on changes what a
        /// given seed produces and that had to be the player's decision until
        /// there was evidence it was the better system. There is: six
        /// continentals in one sky is what the pools produce unaided, and
        /// nobody who saw it thought it was a feature.
        ///
        /// The pools are weighted by repetition -- listing EarthLike twice is
        /// how you make it twice as likely -- so duplicates are not a fault.
        /// But 13-16 planets drawn with replacement from a 13-entry pool
        /// repeat constantly, and a system with three of the same world reads
        /// as thin. A draw that lands on a type already in the system is
        /// re-rolled a few times before being accepted, which respects the
        /// weights while thinning out the repeats.
        ///
        /// NOBODY IS MIGRATED. A config file that already exists carries this
        /// setting written out as false, and a value present in the file is
        /// what gets used -- only a MISSING setting is filled in at its
        /// default. So an existing world keeps the behaviour it had, without
        /// any migration code, and a new one starts varied.
        ///
        /// It also changes strictly less than it looks like it does: the
        /// re-roll draws from its own random stream, so every position, size,
        /// name, moon and belt is identical either way. The only thing that
        /// moves is which TYPE sits at each orbit. VarietyDefault.cs proves
        /// that field by field.
        /// </summary>
        [XmlElement] public bool PreferPlanetVariety = true;

        /// <summary>
        /// How many re-rolls a repeated planet type gets before it is accepted
        /// anyway. Higher means more variety and less faithful weighting.
        /// Ignored unless PreferPlanetVariety is on.
        /// </summary>
        [XmlElement] public int VarietyRerolls = 3;

        /// <summary>
        /// Asteroids created per sync interval while belts fill in, and how
        /// often that interval comes round, in ticks (60 = one second).
        ///
        /// Belts are built a few rocks at a time rather than all at once
        /// because a whole belt in a single frame is a visible stall. Lower
        /// the count or raise the interval on a weak machine; raise the count
        /// to have belts finish sooner.
        /// </summary>
        [XmlElement] public int BeltRocksPerBatch = 6;
        [XmlElement] public int SyncIntervalTicks = 60;

        /// <summary>
        /// Spread planet spawning across ticks instead of doing it all in one
        /// blocking call during world load.
        ///
        /// OFF by default. The single burst costs 35-45 seconds of frozen
        /// loading screen once, which is unpleasant but predictable: when the
        /// world appears, every planet is already there. Spreading it makes
        /// the world playable immediately and the planets arrive over the
        /// following minute -- better for a dedicated server, but it means
        /// another mod that looks for planets during its own start-up may find
        /// fewer than it expects.
        ///
        /// Either way the SYSTEM is identical. This changes when bodies
        /// appear, never which bodies or where.
        /// </summary>
        [XmlElement] public bool SpreadPlanetSpawn = false;

        /// <summary>
        /// Turn the game's economy on so its trade stations are actually BUILT.
        ///
        /// WHY THIS EXISTS (2026-11-15, Overlord). The game's EnableEconomy
        /// setting has no default value, so it is false, and the vanilla Empty
        /// World start does not set it. With encounters on (their default) the
        /// game still PLANS every station -- outposts on our planets, orbitals
        /// above them, stations in space -- but its builder
        /// (MyStationCellGenerator) makes nothing while the economy is off.
        /// Measured on three ProcSys worlds: 66 and 71 stations planned, 0 built.
        ///
        /// It has to be switched in LoadData: the economy decides in its Init
        /// whether to make its store-items generator, and Init runs after our
        /// LoadData. Turning it on later gives stations with empty stores.
        /// Set false to leave the world's economy setting exactly as it is.
        /// </summary>
        [XmlElement] public bool EnableGameEconomy = true;

        /// <summary>Planets created per sync interval when SpreadPlanetSpawn is on.</summary>
        [XmlElement] public int PlanetsPerBatch = 2;

        /// <summary>
        /// Show spawning progress on screen. Costs nothing and answers the
        /// question "is it working or has it hung?", which the mod previously
        /// gave the player no way at all to answer.
        /// </summary>
        [XmlElement] public bool ShowSpawnProgress = true;

        /// <summary>
        /// Whether lava burns.
        ///
        /// ON ITS OWN THIS SETTING DOES NOTHING. Lava comes from
        /// Data/WaterConfig.xml and needs the Water Mod to appear at all; this
        /// only decides whether standing in it is fatal once it is there.
        /// Turning it off leaves the lava exactly as it looks and makes it
        /// harmless, which is the right switch for a creative or building
        /// server and the wrong one for anybody who put a Volcanic world in
        /// the rotation on purpose.
        /// </summary>
        [XmlElement] public bool LavaDamage = true;

        /// <summary>
        /// Scales all lava damage. 1.0 is the researched model: contact with
        /// silicate melt kills an unarmoured character in about two thirds of
        /// a second, and radiant heat falls off as the real view factor
        /// R^2/(R^2+h^2) above the surface.
        ///
        /// Clamped 0 to 10. Zero is the same as LavaDamage false and is
        /// allowed because "turn it down until it stops" is how most people
        /// find out they wanted it off.
        /// </summary>
        [XmlElement] public float LavaDamageMultiplier = 1.0f;

        [XmlArray("ModdedPlanetExcludeWords")]
        [XmlArrayItem("Word")]
        public string[] ModdedPlanetExcludeWords =
            { "tutorial", "example", "debug", "testmap", "placeholder", "template" };

        // ---- Water Mod -----------------------------------------------------

        /// <summary>
        /// How much of a planet's surface /procsys water aims to put under
        /// water, as a PERCENTAGE, on worlds that were not authored with a sea
        /// of their own -- EarthLike, Alien, Mars, and anything from another
        /// mod.
        ///
        /// This is only used for the MEASURED suggestion. The three worlds this
        /// mod ships with terrain built around a shoreline -- Continental,
        /// Archipelago and Methane -- report their designed level instead and
        /// ignore this value entirely.
        ///
        /// 45 is a little under half, which reads as a recognisably Earth-like
        /// ocean without drowning the buildable ground. Continental and
        /// Archipelago, measured, come out near 53.
        ///
        /// A player can override it per-run: /procsys water 30.
        /// </summary>
        [XmlElement] public float WaterCoveragePercent = 45f;

        /// <summary>
        /// Surface probes used to measure a planet's terrain. Each one is a
        /// heightmap lookup, and the command runs once, by hand, so this is
        /// cheap at any sane value. More samples means a steadier answer
        /// between runs; below about 256 the number visibly wobbles.
        /// </summary>
        [XmlElement] public int WaterSampleCount = 512;

        // ---- GPS theme -----------------------------------------------------

        /// <summary>
        /// Default GPS color theme. Valid values: Temperature, Monochrome, Biome.
        /// Players can override this per-session with /procsys theme &lt;name&gt;.
        /// </summary>
        [XmlElement] public string DefaultGpsTheme = "Temperature";

        /// <summary>
        /// Color used when DefaultGpsTheme is Monochrome, as R,G,B 0-255.
        /// Players can override per-session with /procsys theme mono #RRGGBB.
        /// </summary>
        [XmlElement] public int MonochromeR = 220;
        [XmlElement] public int MonochromeG = 220;
        [XmlElement] public int MonochromeB = 220;

        // ---- Generator pools -----------------------------------------------

        // The ProcSys_* entries are this mod's own generator definitions,
        // declared in Data/ProcSys_PlanetGenerators.sbc. They inherit a stock
        // generator for materials and atmosphere and override only the
        // heightmap folder, so they behave like stock planets with unfamiliar
        // geography. Remove them here if you ship the scripts without the
        // Data/PlanetDataFiles folders -- SpawnPlanet returns null for a
        // subtype the world's mod set does not contain, and PlanetSpawner
        // logs that as an error per body.

        /// <remarks>
        /// Selection is uniform over the entries, so LISTING A SUBTYPE TWICE
        /// DOUBLES ITS ODDS. That is the intended weighting mechanism and the
        /// reason these are not deduplicated.
        ///
        /// EarthLike appears twice on purpose. Only the orbits inside
        /// FrostLineIndex draw from this pool, so a second copy is the
        /// difference between usually getting an EarthLike and reliably
        /// getting one. Measured over 20,000 seeds at stock defaults: one copy
        /// in thirteen gives 40% of systems at least one EarthLike primary,
        /// two copies gives 63%.
        /// </remarks>
        /// <summary>
        /// Whether the base game's own planets may be generated.
        ///
        /// FALSE by default in this edition: a system is built from the fifteen
        /// archetypes this mod ships, and EarthLike, Mars, Moon, Alien, Europa,
        /// Titan, Triton and Pertam are left out. Set it true to have them back
        /// in the mix alongside the archetypes.
        ///
        /// It filters the POOLS rather than editing them, so it works whatever
        /// your file already says -- including a pool you customised yourself,
        /// and including one this mod wrote for you before the setting existed.
        /// Turning it back on restores them without you having to remember what
        /// was in the list.
        ///
        /// It can never empty a pool. If every entry in one is a base-game
        /// planet -- which is exactly the state the Vanilla Edition ships in --
        /// that pool is left alone and says so in the log, because a pool with
        /// nothing in it is a system with nothing in it.
        ///
        /// Existing worlds are unaffected. A generated layout is persisted and
        /// never recomputed, so this changes what NEW worlds and /procsys reseed
        /// produce, not what you are standing on.
        /// </summary>
        [XmlElement] public bool IncludeStockPlanets = false;

        [XmlArray("InnerGenerators")]
        [XmlArrayItem("Subtype")]
        public string[] InnerGenerators =
            { "EarthLike", "EarthLike", "Mars", "Moon", "Triton",
              "ProcSys_Continental", "ProcSys_Canyon", "ProcSys_Volcanic",
              "ProcSys_Dunes", "ProcSys_Mesa", "ProcSys_Tundra",
              "ProcSys_Quagi", "ProcSys_Methane", "ProcSys_Terminator",
              "ProcSys_Tectonic" };

        [XmlArray("OuterGenerators")]
        [XmlArrayItem("Subtype")]
        public string[] OuterGenerators =
            { "Europa", "Titan", "Alien", "Pertam",
              "ProcSys_Highland", "ProcSys_Shattered", "ProcSys_Archipelago",
              "ProcSys_Glacial", "ProcSys_Rift", "ProcSys_Spire",
              // Cinder and Floe are in BOTH pools, the way Glacial and Rift
              // already are. The outer pool is the one that forces duplicates:
              // it has to fill seven to ten orbits, so every entry short of
              // that count is a repeat nobody can re-roll away. Europa and
              // Titan are moons of the real solar system and have always been
              // outer primaries here; a tidally heated volcanic world and a
              // nitrogen-ice plain are no stranger.
              "ProcSys_Cinder", "ProcSys_Floe" };

        [XmlArray("MoonGenerators")]
        [XmlArrayItem("Subtype")]
        public string[] MoonGenerators =
            { "Moon", "Titan", "Europa", "Triton",
              "ProcSys_Cratered", "ProcSys_Basin", "ProcSys_Glacial",
              "ProcSys_Rift",
              // Four more, which doubles the mod's own share of the pool. A
              // system averages ten moons: with four entries most of them were
              // a repeat by arithmetic rather than by luck.
              "ProcSys_Cinder", "ProcSys_Seam", "ProcSys_Fissure",
              "ProcSys_Floe" };

        // ====================================================================
        //  Validation
        // ====================================================================

        /// <summary>
        /// Validate and clamp all fields in place. Logs a warning for every
        /// correction so the operator can see what was wrong.
        ///
        /// Returns a validated copy of the metre-scale values for use by the
        /// generator. The original km fields are left as-is so the file
        /// round-trips cleanly if re-serialized.
        /// </summary>
        public ValidatedConfig Validate()
        {
            var v = new ValidatedConfig();

            // Drop the ranges recorded on the previous run before recording this
            // one. Several bounds are derived from other settings, so a range
            // must never outlive the config it was computed for.
            SettingsCatalog.BeginValidation();

            // -- Seed --------------------------------------------------------
            v.Seed = Seed; // any int is valid

            // -- Admin gate --------------------------------------------------
            v.AdminOnlyCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var cmd in (AdminOnlyCommands ?? new string[0]))
                if (!string.IsNullOrWhiteSpace(cmd))
                    v.AdminOnlyCommands.Add(cmd.Trim().ToLowerInvariant());

            // -- Planet counts -----------------------------------------------
            v.MinPlanets = ClampInt("MinPlanets", MinPlanets, 1, 32);
            // Capped at 5. Not arbitrary: 5 systems at default counts is about
            // 120 voxel planets and three or four minutes of first-generation
            // spawning. A player who wants more can be told what it costs; a
            // player who typed 50 by accident should not lose their evening.
            v.SystemCount = ClampInt("SystemCount", SystemCount, 1, 5);
            v.SystemSpacing = ClampDouble("SystemSpacingKm", SystemSpacingKm,
                                          5000.0, 5000000.0) * 1000.0;

            v.MaxPlanets = ClampInt("MaxPlanets", MaxPlanets, v.MinPlanets, 32);
            if (MaxPlanets < MinPlanets)
                Log.Info("CONFIG WARNING: MaxPlanets (" + MaxPlanets + ") < MinPlanets (" +
                         MinPlanets + "). MaxPlanets set to MinPlanets (" + v.MinPlanets + ").");

            // -- Orbit -------------------------------------------------------
            v.InnerOrbit   = ClampDouble("InnerOrbitKm",  InnerOrbitKm,  100.0,  100000.0) * 1000.0;
            v.MinOrbitGap  = ClampDouble("MinOrbitGapKm", MinOrbitGapKm, 50.0,   50000.0)  * 1000.0;
            v.MaxOrbitGap  = ClampDouble("MaxOrbitGapKm", MaxOrbitGapKm, v.MinOrbitGap / 1000.0 + 1.0, 100000.0) * 1000.0;
            if (MaxOrbitGapKm <= MinOrbitGapKm)
                Log.Info("CONFIG WARNING: MaxOrbitGapKm must be > MinOrbitGapKm. Corrected.");
            v.MaxInclination = ClampFloat("MaxInclination", MaxInclination, 0f, 1.5707964f);

            // -- Planet sizes ------------------------------------------------
            v.MinPlanetSize = ClampFloat("MinPlanetSizeKm", MinPlanetSizeKm, 5f, 500f) * 1000f;
            v.MaxPlanetSize = ClampFloat("MaxPlanetSizeKm", MaxPlanetSizeKm, MinPlanetSizeKm + 1f, 500f) * 1000f;
            if (MaxPlanetSizeKm <= MinPlanetSizeKm)
                Log.Info("CONFIG WARNING: MaxPlanetSizeKm must be > MinPlanetSizeKm. Corrected.");

            v.FrostLineIndex = ClampInt("FrostLineIndex", FrostLineIndex, 0, v.MaxPlanets - 1);

            // Not clamped, because there are legitimate reasons to want a tight
            // system and no single correct correction. Warned about, because
            // the consequences are not obvious from the numbers: an innermost
            // orbit smaller than a planet's own diameter means bodies generated
            // overlapping each other, and it means the star has nowhere to sit.
            // The generator shrinks the star to fit rather than move a world,
            // so the visible symptom is "my star is tiny", which points nowhere
            // near the setting that caused it.
            if (v.InnerOrbit < v.MaxPlanetSize)
                Log.Info("CONFIG WARNING: InnerOrbitKm (" + (v.InnerOrbit / 1000.0).ToString("0") +
                         "km) is smaller than MaxPlanetSizeKm (" +
                         (v.MaxPlanetSize / 1000f).ToString("0") + "km). Bodies may generate " +
                         "overlapping, and the star will be shrunk to fit the space left.");

            // -- Moon sizes --------------------------------------------------
            v.MoonParentMinSize = ClampFloat("MoonParentMinSizeKm", MoonParentMinSizeKm, 5f, 500f) * 1000f;
            v.MaxMoonsPerPlanet = ClampInt("MaxMoonsPerPlanet", MaxMoonsPerPlanet, 0, 8);
            v.MoonMinSizeRatio  = ClampFloat("MoonMinSizeRatio", MoonMinSizeRatio, 0.05f, 0.9f);
            v.MoonMaxSizeRatio  = ClampFloat("MoonMaxSizeRatio", MoonMaxSizeRatio,
                                             v.MoonMinSizeRatio + 0.01f, 0.95f);
            if (MoonMaxSizeRatio <= MoonMinSizeRatio)
                Log.Info("CONFIG WARNING: MoonMaxSizeRatio must be > MoonMinSizeRatio. Corrected.");
            v.MinMoonSize       = ClampFloat("MinMoonSizeKm", MinMoonSizeKm, 1f, 200f) * 1000f;
            v.MoonMinOrbitFactor = ClampFloat("MoonMinOrbitFactor", MoonMinOrbitFactor, 1.1f, 20f);
            v.MoonMaxOrbitFactor = ClampFloat("MoonMaxOrbitFactor", MoonMaxOrbitFactor,
                                              v.MoonMinOrbitFactor + 0.1f, 40f);
            if (MoonMaxOrbitFactor <= MoonMinOrbitFactor)
                Log.Info("CONFIG WARNING: MoonMaxOrbitFactor must be > MoonMinOrbitFactor. Corrected.");
            v.MinSurfaceGap = ClampDouble("MinSurfaceGapKm", MinSurfaceGapKm, 5.0, 500.0) * 1000.0;

            // -- GPS theme ---------------------------------------------------
            GpsTheme parsedTheme;
            if (!GpsThemeEngine.TryParse(DefaultGpsTheme, out parsedTheme))
            {
                Log.Info("CONFIG WARNING: Unknown DefaultGpsTheme '" + DefaultGpsTheme +
                         "'. Using Temperature.");
                parsedTheme = GpsTheme.Temperature;
            }
            v.DefaultGpsTheme = parsedTheme;

            v.MonochromeColor = new VRageMath.Color(
                (byte)ClampInt("MonochromeR", MonochromeR, 0, 255),
                (byte)ClampInt("MonochromeG", MonochromeG, 0, 255),
                (byte)ClampInt("MonochromeB", MonochromeB, 0, 255));

            // -- Custom planets -----------------------------------------------
            v.CustomPlanets = CustomPlanets ?? new CustomPlanet[0];
            foreach (var cp in v.CustomPlanets)
            {
                if (cp == null || string.IsNullOrWhiteSpace(cp.SubtypeId)) continue;
                if (cp.HillMax <= 0f)
                {
                    Log.Info("CONFIG WARNING: custom planet '" + cp.SubtypeId +
                             "' has no HillMax. Placement will use the default.");
                }
            }
            if (v.CustomPlanets.Length > 0)
                Log.Info("Custom planet metadata for " + v.CustomPlanets.Length +
                         " subtype(s) loaded.");

            // -- Belts and rings ----------------------------------------------
            v.BeltsEnabled = BeltsEnabled;
            v.MaxBelts     = ClampInt("MaxBelts", MaxBelts, 0, 6);
            v.MinBeltRocks = ClampInt("MinBeltRocks", MinBeltRocks, 0, 400);
            v.MaxBeltRocks = ClampInt("MaxBeltRocks", MaxBeltRocks, v.MinBeltRocks, 400);
            v.RingsEnabled = RingsEnabled;
            v.MaxRings     = ClampInt("MaxRings", MaxRings, 0, 6);
            v.RingChance   = ClampFloat("RingChance", RingChance, 0f, 1f);
            v.RingParentMinSize = ClampFloat("RingParentMinSizeKm", RingParentMinSizeKm,
                                             5f, 500f) * 1000f;
            v.MinRingRocks = ClampInt("MinRingRocks", MinRingRocks, 0, 400);
            v.MaxRingRocks = ClampInt("MaxRingRocks", MaxRingRocks, v.MinRingRocks, 400);
            v.MinAsteroidRadius = ClampFloat("MinAsteroidRadiusM", MinAsteroidRadiusM, 20f, 3000f);
            v.MaxAsteroidRadius = ClampFloat("MaxAsteroidRadiusM", MaxAsteroidRadiusM,
                                             v.MinAsteroidRadius + 1f, 5000f);

            // A rough ceiling so a config edit cannot quietly ask for thousands
            // of persistent voxel entities.
            int worstRocks = v.MaxBelts * v.MaxBeltRocks + v.MaxRings * v.MaxRingRocks;
            if (worstRocks > 600)
                Log.Info("CONFIG WARNING: belts and rings could spawn up to " + worstRocks +
                         " asteroids. That is a lot of permanent entities; consider " +
                         "lowering MaxBeltRocks or MaxRings.");

            // -- Real Stars ---------------------------------------------------
            v.RealStarsEnabled  = RealStarsEnabled;
            v.RealStarsApiChannel = RealStarsApiChannel;
            v.StarMinRadius = ClampFloat("StarMinRadiusKm", StarMinRadiusKm, 10f, 20000f) * 1000f;
            v.StarMaxRadius = ClampFloat("StarMaxRadiusKm", StarMaxRadiusKm,
                                         StarMinRadiusKm + 1f, 20000f) * 1000f;
            if (StarMaxRadiusKm <= StarMinRadiusKm)
                Log.Info("CONFIG WARNING: StarMaxRadiusKm must be > StarMinRadiusKm. Corrected.");
            v.StarEffectBrightness = ClampFloat("StarEffectBrightness", StarEffectBrightness, 0f, 10f);
            v.StarLightBrightness  = ClampFloat("StarLightBrightness", StarLightBrightness, 0f, 10f);
            v.StarDamageRadiusFactor = ClampFloat("StarDamageRadiusFactor",
                                                  StarDamageRadiusFactor, 0f, 20f);
            v.StarGravityG = ClampFloat("StarGravityG", StarGravityG, 0f, 100000f);
            v.StarGravityFalloff = ClampFloat("StarGravityFalloff", StarGravityFalloff, 1f, 12f);
            v.StarRadiationStrength = ClampFloat("StarRadiationStrength",
                                                 StarRadiationStrength, 0f, 10f);

            v.DayCyclesEnabled = DayCyclesEnabled;
            v.RecommendStart   = RecommendStart;
            // SPAWN STEERING IS WITHDRAWN. Reported 2026-09-09: it was breaking worlds.
            //
            // FORCED OFF HERE RATHER THAN BY CHANGING THE DEFAULT, and the difference
            // matters. The default is only consulted when a config file is first written;
            // every existing player already has <SteerFirstSpawn>true</SteerFirstSpawn>
            // saved from the old default, so flipping it would have fixed nobody and the
            // people already affected are exactly the ones who would have stayed broken.
            //
            // The setting is still read and still written, so nobody's config file breaks
            // or loses the value, and turning the feature back on later is a one-line
            // change here rather than a migration. StartPicker itself is untouched:
            // /procsys start still ranks the planets and the join message still names one.
            // What is gone is the mod MOVING anybody.
            if (SteerFirstSpawn && RecommendStart)
                Log.Info("SteerFirstSpawn is set in your config, but spawn steering is " +
                         "withdrawn in this version and will not run. The game decides where " +
                         "you spawn, as it did before. /procsys start still recommends a planet.");
            v.SteerFirstSpawn  = false;
            v.MinDaySeconds = ClampFloat("MinDayMinutes", MinDayMinutes, 1f, 1440f) * 60f;
            v.MaxDaySeconds = ClampFloat("MaxDayMinutes", MaxDayMinutes,
                                         MinDayMinutes + 0.5f, 1440f) * 60f;
            if (MaxDayMinutes <= MinDayMinutes)
                Log.Info("CONFIG WARNING: MaxDayMinutes must be > MinDayMinutes. Corrected.");
            v.TidalLockInnerCount = ClampInt("TidalLockInnerCount", TidalLockInnerCount, 0, 32);
            v.MoonTidalLockChance = ClampFloat("MoonTidalLockChance", MoonTidalLockChance, 0f, 1f);
            v.LockedDaySeconds = ClampFloat("LockedDayHours", LockedDayHours, 0.5f, 720f) * 3600f;

            if (v.RealStarsEnabled && v.RealStarsApiChannel != 0 &&
                v.RealStarsApiChannel != RealStarsApi.DefaultChannel)
                Log.Info("CONFIG WARNING: RealStarsApiChannel is overridden to " +
                         v.RealStarsApiChannel + ", not the built-in " +
                         RealStarsApi.DefaultChannel + ". Set it back to 0 unless you know " +
                         "Real Stars has changed its channel.");

            // -- Singularity ---------------------------------------------------
            v.SingularityEnabled = SingularityEnabled;
            v.SingularityChance  = ClampFloat("SingularityChance", SingularityChance, 0f, 1f);
            v.SingularityWorkshopId = SingularityWorkshopId;
            v.SingularitySubtypes = ValidatePool("SingularitySubtypes", SingularitySubtypes,
                                                 new[] { "Terminus" });
            v.SingularityName = string.IsNullOrWhiteSpace(SingularityName)
                ? "Terminus" : SingularityName.Trim();
            v.SingularitySize = ClampFloat("SingularitySizeKm", SingularitySizeKm, 5f, 500f) * 1000f;
            v.SingularityHillMax = ClampFloat("SingularityHillMax", SingularityHillMax, 0f, 1f);
            v.SingularityGravityG = ClampFloat("SingularityGravityG", SingularityGravityG,
                                               0f, 1000000f);
            v.SingularityGravityFalloff = ClampFloat("SingularityGravityFalloff",
                                                     SingularityGravityFalloff, 1f, 12f);
            v.SingularitySafeGravityG = ClampFloat("SingularitySafeGravityG",
                                                   SingularitySafeGravityG, 0.001f, 1f);
            v.SingularityClearance = DeriveSingularityClearance(v);

            // -- Planets from other mods -------------------------------------
            v.AutoAddModdedPlanets = AutoAddModdedPlanets;
            v.ModdedPlanetWeight = ClampInt("ModdedPlanetWeight", ModdedPlanetWeight, 1, 20);
            v.GuaranteeModdedPlanets = GuaranteeModdedPlanets;
            v.MaxGuaranteedModdedPlanets = ClampInt("MaxGuaranteedModdedPlanets",
                                                    MaxGuaranteedModdedPlanets, 0, 32);
            v.ScaleGuaranteeWithSystemSize = ScaleGuaranteeWithSystemSize;
            v.OreRandomization = ValidateOreMode(OreRandomization);

            v.AsteroidBodies = AsteroidBodies;
            v.AsteroidMoonChance = ClampFloat("AsteroidMoonChance", AsteroidMoonChance, 0f, 1f);
            v.AsteroidMoonMaxCount = ClampInt("AsteroidMoonMaxCount", AsteroidMoonMaxCount, 1, 8);
            v.AsteroidSwarmChance = ClampFloat("AsteroidSwarmChance", AsteroidSwarmChance, 0f, 1f);
            v.AsteroidSizeExponent = ClampFloat("AsteroidSizeExponent", AsteroidSizeExponent, 1f, 6f);
            v.AsteroidMoonShellWidth = ClampFloat("AsteroidMoonShellWidth",
                                                  AsteroidMoonShellWidth, 1.2f, 6f);
            v.AsteroidInclinationDeg = ClampFloat("AsteroidInclinationDeg",
                                                  AsteroidInclinationDeg, 0f, 89f);
            v.AsteroidMoonMinRadius = ClampFloat("AsteroidMoonMinRadiusM",
                                                 AsteroidMoonMinRadiusM, 200f, 30000f);
            v.AsteroidMoonMaxRadius = ClampFloat("AsteroidMoonMaxRadiusM",
                                                 AsteroidMoonMaxRadiusM,
                                                 v.AsteroidMoonMinRadius, 30000f);
            v.AsteroidMoonOrbitPad = ClampFloat("AsteroidMoonOrbitPad",
                                                AsteroidMoonOrbitPad, 1.05f, 20f);
            v.BinaryAsteroidChance = ClampFloat("BinaryAsteroidChance",
                                                BinaryAsteroidChance, 0f, 1f);
            v.BinaryCompanionRatio = ClampFloat("BinaryCompanionRatio",
                                                BinaryCompanionRatio, 0.05f, 0.6f);
            v.ModdedPlanetBlacklist = ModdedPlanetBlacklist ?? new string[0];
            v.ModdedPlanetExcludeWords = ModdedPlanetExcludeWords ?? new string[0];

            // -- markers, pacing, variety -------------------------------------
            v.GpsVisibility = MarkerKinds.None;
            if (GpsShowPlanets) v.GpsVisibility |= MarkerKinds.Planets;
            if (GpsShowMoons)   v.GpsVisibility |= MarkerKinds.Moons;
            if (GpsShowBelts)   v.GpsVisibility |= MarkerKinds.Belts;
            if (GpsShowStar)    v.GpsVisibility |= MarkerKinds.Star;

            v.PreferPlanetVariety = PreferPlanetVariety;
            v.VarietyRerolls = ClampInt("VarietyRerolls", VarietyRerolls, 1, 12);
            v.BeltRocksPerBatch = ClampInt("BeltRocksPerBatch", BeltRocksPerBatch, 1, 200);
            v.SyncIntervalTicks = ClampInt("SyncIntervalTicks", SyncIntervalTicks, 10, 600);
            v.SpreadPlanetSpawn = SpreadPlanetSpawn;
            v.EnableGameEconomy = EnableGameEconomy;
            v.PlanetsPerBatch = ClampInt("PlanetsPerBatch", PlanetsPerBatch, 1, 32);
            v.ShowSpawnProgress = ShowSpawnProgress;
            v.LavaDamage = LavaDamage;
            v.LavaDamageMultiplier = ClampFloat("LavaDamageMultiplier",
                                                LavaDamageMultiplier, 0f, 10f);

            // Filled by PlanetDiscovery AFTER the definition scan, never here.
            // Same rule as SingularityAvailable: generation stays a pure
            // function of (seed, config), so runtime facts have to be written
            // into the config before it runs rather than read during it.
            v.GuaranteedGenerators = new string[0];
            v.GuaranteedMoonGenerators = new string[0];

            // -- Water Mod ---------------------------------------------------
            // Clamped to WaterLevel's own limits so the command and the config
            // cannot disagree about what is allowed.
            v.WaterCoverage = ClampFloat("WaterCoveragePercent", WaterCoveragePercent,
                                         (float)(WaterLevel.MinCoverage * 100.0),
                                         (float)(WaterLevel.MaxCoverage * 100.0)) / 100.0;
            v.WaterSampleCount = ClampInt("WaterSampleCount", WaterSampleCount, 64, 4096);

            // Availability is a RUNTIME fact and cannot be known here -- config
            // is read in LoadData, before definitions exist. Session sets this
            // after ModCompat.Scan(). Defaulting to false means a generator run
            // that somehow skipped the scan produces an ordinary system rather
            // than one containing a body that cannot spawn.
            v.SingularityAvailable = false;
            v.SingularitySubtypeResolved = null;

            // -- Generator pools ---------------------------------------------
            v.InnerGenerators = ValidatePool("InnerGenerators", InnerGenerators, new[] { "EarthLike" });
            v.OuterGenerators = ValidatePool("OuterGenerators", OuterGenerators, new[] { "Alien" });
            v.MoonGenerators  = ValidatePool("MoonGenerators",  MoonGenerators,  new[] { "Moon" });

            // Base-game planets, in or out.
            //
            // THIS MUST HAPPEN BEFORE THE BASELINE SNAPSHOT BELOW, and that is
            // not a style preference. PlanetDiscovery.RestoreBaseline copies the
            // Base* arrays back over the live pools at the start of every Apply,
            // which runs at load AND on every /procsys reseed. Filter only the
            // live arrays and the very first reseed would put the base-game
            // planets straight back, with nothing in the log to explain it.
            v.IncludeStockPlanets = IncludeStockPlanets;
            v.InnerGenerators = FilterStock("InnerGenerators", v.InnerGenerators, IncludeStockPlanets);
            v.OuterGenerators = FilterStock("OuterGenerators", v.OuterGenerators, IncludeStockPlanets);
            v.MoonGenerators  = FilterStock("MoonGenerators",  v.MoonGenerators,  IncludeStockPlanets);

            // Snapshot what the file said. See the note on these fields.
            v.BaseInnerGenerators = (string[])v.InnerGenerators.Clone();
            v.BaseOuterGenerators = (string[])v.OuterGenerators.Clone();
            v.BaseMoonGenerators  = (string[])v.MoonGenerators.Clone();
            v.BaseCustomPlanets   = v.CustomPlanets != null
                ? (CustomPlanet[])v.CustomPlanets.Clone()
                : new CustomPlanet[0];

            return v;
        }

        // ====================================================================
        //  Derived values
        // ====================================================================

        /// <summary>
        /// How far the innermost planet has to sit from a black hole.
        ///
        /// SE models planet gravity as
        ///
        ///     g(r) = g_surface * (R_surface / r) ^ falloff        for r > R
        ///
        /// so the radius at which the field drops to a chosen threshold is
        ///
        ///     r = R_surface * (g_surface / g_threshold) ^ (1 / falloff)
        ///
        /// For Terminus at its shipped 100000g, falloff 3.6, 120 km across,
        /// and a 0.05g threshold that comes out at about 3,400 km. Which is why
        /// this is DERIVED rather than typed in as a constant: change the size
        /// or the gravity in config and the clearance follows, instead of
        /// quietly becoming wrong. Nothing about a hand-picked 3,400 would
        /// survive someone setting SingularitySizeKm to 300.
        ///
        /// Note what this is NOT: it is not SE's own gravity cutoff, which
        /// terminates the field somewhat further out. It is the distance at
        /// which the pull stops mattering to a ship, which is the number that
        /// determines whether a planet there is playable.
        /// </summary>
        /// <summary>
        /// INTERNAL, not private, because the real gravity is only known
        /// once the black hole's own definition has been read -- which
        /// happens after Validate, in Session. The clearance has to be
        /// recomputed from the true number at that point, and doing it by
        /// calling this is what stops a second, drifting copy of the maths
        /// being written there instead.
        /// </summary>
        internal static double DeriveSingularityClearance(ValidatedConfig v)
        {
            return DeriveSingularityClearance(v, v.SingularityGravityFalloff);
        }

        /// <summary>
        /// The falloff a gravity mod imposes on every planet in the world,
        /// replacing whatever each definition asked for.
        ///
        /// Real Orbits does this, and the number is not a guess: this mod
        /// already tells players about it in the moon-spacing advice, for the
        /// same reason and from the same fact.
        /// </summary>
        internal const double InverseSquareFalloff = 2.0;

        /// <summary>
        /// The same maths against a falloff that is not the definition's.
        ///
        /// It exists so the singularity check can ask "and what would this
        /// have to be if a gravity mod overrode the falloff", WITHOUT a second
        /// copy of the formula being written somewhere else and drifting. One
        /// formula, two questions.
        /// </summary>
        internal static double DeriveSingularityClearance(ValidatedConfig v, double falloff)
        {
            double surfaceRadius = v.SingularitySize * 0.5;
            if (surfaceRadius <= 0.0) return 0.0;

            // A black hole with no gravity is a decorative sphere; clear it by
            // a couple of radii and move on.
            if (v.SingularityGravityG <= v.SingularitySafeGravityG)
                return surfaceRadius * 3.0;

            double ratio = v.SingularityGravityG / v.SingularitySafeGravityG;
            double exponent = 1.0 / Math.Max(0.1, falloff);
            double clearance = surfaceRadius * Math.Pow(ratio, exponent);

            // Bound it. A falloff near 1 with a six-figure gravity asks for a
            // clearance in the millions of kilometres, and a system whose first
            // planet is a light-second out is not a system anyone can play.
            const double HardCapMetres = 200000.0 * 1000.0; // 200,000 km
            if (clearance > HardCapMetres)
            {
                Log.Info("CONFIG WARNING: SingularityGravityG=" + v.SingularityGravityG +
                         " with falloff " + falloff.ToString("0.#") +
                         " needs " + (clearance / 1000.0).ToString("0,0") +
                         "km of clearance. Capped at 200,000km -- the innermost world " +
                         "will sit in more than " + v.SingularitySafeGravityG + "g.");
                clearance = HardCapMetres;
            }
            else
            {
                Log.Debug("Singularity clearance derived: " +
                          (clearance / 1000.0).ToString("0,0") + "km for " +
                          v.SingularityGravityG + "g falloff " + falloff.ToString("0.#"));
            }

            return clearance;
        }

        // ====================================================================
        //  Clamp helpers
        // ====================================================================

        // Each of these reports the bound it is about to enforce, so that a
        // settings UI can offer exactly the range that is actually applied
        // rather than a hand-copied guess that drifts the first time a bound is
        // widened here. See SettingsCatalog. Recording is pure bookkeeping: it
        // does not change what any of these return.

        /// <summary>
        /// An unrecognised mode is a typo, and a typo that silently means Off
        /// is how a server owner spends an evening wondering why nothing
        /// changed. Say so, then fall back to Off, which is the safe value.
        /// </summary>
        private static string ValidateOreMode(string v)
        {
            if (string.IsNullOrWhiteSpace(v)) return OreVariants.ModeOff;
            string t = v.Trim();
            if (t.Equals(OreVariants.ModeOff, StringComparison.OrdinalIgnoreCase)) return OreVariants.ModeOff;
            if (t.Equals(OreVariants.ModeShuffle, StringComparison.OrdinalIgnoreCase)) return OreVariants.ModeShuffle;
            if (t.Equals(OreVariants.ModeReassign, StringComparison.OrdinalIgnoreCase)) return OreVariants.ModeReassign;
            Log.Info("OreRandomization: '" + v + "' is not one of Off, Shuffle or Reassign. Using Off.");
            return OreVariants.ModeOff;
        }

        private static int ClampInt(string name, int v, int lo, int hi)
        {
            SettingsCatalog.RecordRange(name, lo, hi);
            if (v < lo) { Log.Info("CONFIG WARNING: " + name + "=" + v + " < min " + lo + ". Set to " + lo + "."); return lo; }
            if (v > hi) { Log.Info("CONFIG WARNING: " + name + "=" + v + " > max " + hi + ". Set to " + hi + "."); return hi; }
            return v;
        }

        private static float ClampFloat(string name, float v, float lo, float hi)
        {
            SettingsCatalog.RecordRange(name, lo, hi);
            if (v < lo) { Log.Info("CONFIG WARNING: " + name + "=" + v + " < min " + lo + ". Set to " + lo + "."); return lo; }
            if (v > hi) { Log.Info("CONFIG WARNING: " + name + "=" + v + " > max " + hi + ". Set to " + hi + "."); return hi; }
            return v;
        }

        private static double ClampDouble(string name, double v, double lo, double hi)
        {
            SettingsCatalog.RecordRange(name, lo, hi);
            if (v < lo) { Log.Info("CONFIG WARNING: " + name + "=" + v + " < min " + lo + ". Set to " + lo + "."); return lo; }
            if (v > hi) { Log.Info("CONFIG WARNING: " + name + "=" + v + " > max " + hi + ". Set to " + hi + "."); return hi; }
            return v;
        }

        /// <summary>
        /// Drop the base game's own planets from a pool, unless they are wanted.
        ///
        /// Filters rather than rewrites, so it works on a pool the operator
        /// customised and on one written before this setting existed, and
        /// turning it back on restores them with nothing to remember.
        ///
        /// NEVER EMPTIES A POOL. If every entry is a base-game planet there is
        /// nothing of ours to put in its place, and an empty pool is not a
        /// stricter setting -- it is a system with no planets in it. The Vanilla
        /// Edition ships in exactly that state on purpose, which is why the
        /// guard exists here rather than in a comment telling people not to.
        ///
        /// The stock list lives in PlanetDiscovery, read out of the shipped
        /// files. Keeping one copy is the point: a second list here would be
        /// wrong the first time Keen adds a planet.
        /// </summary>
        private static string[] FilterStock(string name, string[] pool, bool include)
        {
            if (include || pool == null || pool.Length == 0) return pool;

            var kept = new System.Collections.Generic.List<string>();
            for (int i = 0; i < pool.Length; i++)
                if (!PlanetDiscovery.IsStock(pool[i])) kept.Add(pool[i]);

            if (kept.Count == 0)
            {
                Log.Info("IncludeStockPlanets is false, but " + name + " contains nothing " +
                         "except base-game planets. Leaving it as it is -- emptying it would " +
                         "leave nothing to generate.");
                return pool;
            }

            if (kept.Count != pool.Length)
                Log.Info("IncludeStockPlanets=false: " + name + " dropped " +
                         (pool.Length - kept.Count) + " base-game entry/entries, " +
                         kept.Count + " left.");

            return kept.ToArray();
        }

        private static string[] ValidatePool(string name, string[] pool, string[] fallback)
        {
            if (pool == null || pool.Length == 0)
            {
                Log.Info("CONFIG WARNING: " + name + " is empty. Using fallback: " +
                         string.Join(", ", fallback) + ".");
                return fallback;
            }

            var clean = new System.Collections.Generic.List<string>();
            foreach (var s in pool)
                if (!string.IsNullOrWhiteSpace(s)) clean.Add(s.Trim());

            if (clean.Count == 0)
            {
                Log.Info("CONFIG WARNING: " + name + " has no valid entries. Using fallback.");
                return fallback;
            }

            return clean.ToArray();
        }
    }

    /// <summary>
    /// Metadata for one planet from another mod. Everything is optional except
    /// SubtypeId; omitted fields simply fall back to defaults.
    /// </summary>
    public class CustomPlanet
    {
        [XmlAttribute] public string SubtypeId = "";

        /// <summary>HillParams Max from the planet's definition. Used to predict
        /// the octree storage size so the body lands on its intended orbit.</summary>
        [XmlAttribute] public float HillMax = 0f;

        [XmlAttribute] public float Gravity = 0f;
        [XmlAttribute] public bool  Breathable = false;
        [XmlAttribute] public bool  Airless = false;
        [XmlAttribute] public bool  HasIce = false;

        /// <summary>"Iron 3, Nickel 3, Gold 40" -- ore family and the depth in
        /// metres where it first appears.</summary>
        [XmlAttribute] public string Ores = "";
    }

    /// <summary>
    /// Post-validation config with all values in metres and ready to use.
    /// Passed to SystemGenerator; nothing else touches ModConfig after init.
    /// </summary>
    public class ValidatedConfig
    {
        public int    Seed;
        public HashSet<string> AdminOnlyCommands;

        public int    MinPlanets;
        public int    MaxPlanets;

        /// <summary>How many separate systems. 1 is the historical behaviour.</summary>
        public int    SystemCount;

        /// <summary>Minimum centre-to-centre distance between systems, METRES.</summary>
        public double SystemSpacing;

        public double InnerOrbit;
        public double MinOrbitGap;
        public double MaxOrbitGap;
        public float  MaxInclination;
        public float  MinPlanetSize;
        public float  MaxPlanetSize;
        public int    FrostLineIndex;
        public float  MoonParentMinSize;
        public int    MaxMoonsPerPlanet;
        public float  MoonMinSizeRatio;
        public float  MoonMaxSizeRatio;
        public float  MinMoonSize;
        public float  MoonMinOrbitFactor;
        public float  MoonMaxOrbitFactor;
        public double MinSurfaceGap;

        public GpsTheme DefaultGpsTheme;
        public VRageMath.Color MonochromeColor;

        public bool  BeltsEnabled;
        public int   MaxBelts;
        public int   MinBeltRocks;
        public int   MaxBeltRocks;
        public bool  RingsEnabled;
        public int   MaxRings;
        public float RingChance;
        public float RingParentMinSize;
        public int   MinRingRocks;
        public int   MaxRingRocks;
        public float MinAsteroidRadius;
        public float MaxAsteroidRadius;

        public CustomPlanet[] CustomPlanets;

        public string[] InnerGenerators;
        public string[] OuterGenerators;
        public string[] MoonGenerators;

        /// <summary>
        /// The pools and metadata EXACTLY as the config file declared them,
        /// before discovery appended anything.
        ///
        /// PlanetDiscovery.Apply is called again on every /procsys reseed and
        /// must rebuild from what the operator wrote, not from what the last
        /// run left behind -- otherwise the pools grow each time and, worse,
        /// the second run finds everything already pooled, concludes nothing
        /// was discovered, and produces an empty guarantee list.
        ///
        /// This lives on the config rather than in a static inside
        /// PlanetDiscovery. A static has to be keyed to one config instance,
        /// and the moment a second one exists the two take turns overwriting
        /// each other's snapshot -- which the offline test caught by doing
        /// exactly that. The baseline belongs to the config it describes.
        /// </summary>
        public bool     IncludeStockPlanets;
        public string[] BaseInnerGenerators;
        public string[] BaseOuterGenerators;
        public string[] BaseMoonGenerators;
        public CustomPlanet[] BaseCustomPlanets;

        // ---- Real Stars ----------------------------------------------------
        public bool  RealStarsEnabled;
        public long  RealStarsApiChannel;
        public float StarMinRadius;          // metres
        public float StarMaxRadius;          // metres
        public float StarEffectBrightness;
        public float StarLightBrightness;
        public float StarDamageRadiusFactor;
        public float StarGravityG;
        public float StarGravityFalloff;
        public float StarRadiationStrength;

        public bool  DayCyclesEnabled;
        public bool  RecommendStart;
        public bool  SteerFirstSpawn;
        public float MinDaySeconds;
        public float MaxDaySeconds;
        public int   TidalLockInnerCount;
        public float MoonTidalLockChance;
        public float LockedDaySeconds;

        // ---- Singularity ---------------------------------------------------
        public bool     SingularityEnabled;
        public float    SingularityChance;
        public ulong    SingularityWorkshopId;
        public string[] SingularitySubtypes;
        public string   SingularityName;
        public float    SingularitySize;             // metres, diameter
        public float    SingularityHillMax;
        public float    SingularityGravityG;
        public float    SingularityGravityFalloff;
        public float    SingularitySafeGravityG;

        /// <summary>Derived, not configured. See ModConfig.DeriveSingularityClearance.</summary>
        public double SingularityClearance;

        // ---- Planets from other mods ---------------------------------------
        public bool     AutoAddModdedPlanets;
        public int      ModdedPlanetWeight;
        public bool     GuaranteeModdedPlanets;
        public int      MaxGuaranteedModdedPlanets;
        public bool     ScaleGuaranteeWithSystemSize;

        /// <summary>Off | Shuffle | Reassign. See ModConfig.OreRandomization.</summary>
        public string   OreRandomization;

        public bool  AsteroidBodies;
        public float AsteroidMoonChance;
        public int   AsteroidMoonMaxCount;
        public float AsteroidSwarmChance;
        public float AsteroidSizeExponent;
        public float AsteroidMoonMinRadius;
        public float AsteroidMoonMaxRadius;
        public float AsteroidMoonOrbitPad;
        public float AsteroidMoonShellWidth;
        public float AsteroidInclinationDeg;
        public float BinaryAsteroidChance;
        public float BinaryCompanionRatio;

        /// <summary>
        /// Share of the guaranteed primary slots the modded guarantee may take
        /// when ScaleGuaranteeWithSystemSize is on.
        ///
        /// 0.3 IS NOT ARBITRARY AND IT IS NOT A ROUND NUMBER CHOSEN FOR
        /// TIDINESS. ceil(13 * 1 * 0.3) is 4, which is exactly what
        /// MaxGuaranteedModdedPlanets has always defaulted to at the stock
        /// system size. So a player who changes nothing sees no change at all,
        /// and the scaling only ever does something once the sky gets bigger.
        /// Any other value would silently re-roll the default world's mix of
        /// modded and stock planets for nine hundred people.
        ///
        /// It also sits comfortably under the generator's own refusal to
        /// overwrite more than half the primaries, so the two limits never
        /// argue: at five systems of sixteen this asks for 24 of 80, and the
        /// generator's ceiling is 40.
        /// </summary>
        public const float GuaranteeShareOfPrimaries = 0.3f;

        /// <summary>
        /// The number of modded worlds the guarantee may promise, given how big
        /// this system is going to be.
        ///
        /// max() and not a replacement: MaxGuaranteedModdedPlanets keeps
        /// working as the knob it always was, and a player who set it to 20 has
        /// 20 whatever this computes. Scaling can only ever raise the answer,
        /// which is what makes it safe to switch on for everybody's existing
        /// config file.
        ///
        /// THE RESULT IS DELIBERATELY NOT CLAMPED TO 32 the way
        /// MaxGuaranteedModdedPlanets is. That clamp was a sanity bound on a
        /// FIXED count in a SINGLE system, where 32 was already more planets
        /// than the system had orbits. Five systems of thirty-two have a
        /// hundred and sixty primaries, and refusing to guarantee more than 32
        /// of them would reintroduce exactly the problem this method exists to
        /// solve. The real ceiling is the generator's own refusal to overwrite
        /// more than half the primaries, which is enforced where it belongs --
        /// at the point of substitution, against the layout that actually
        /// generated, rather than here against a prediction.
        ///
        /// It is also bounded in practice by how many planet mods are
        /// installed: the budget is a ceiling on _found, not a quota to fill.
        /// </summary>
        public int GuaranteeBudget()
        {
            if (!GuaranteeModdedPlanets) return 0;
            if (!ScaleGuaranteeWithSystemSize) return MaxGuaranteedModdedPlanets;

            int systems = SystemCount < 1 ? 1 : SystemCount;
            int primaries = MinPlanets < 1 ? 1 : MinPlanets;

            int scaled = (int)Math.Ceiling(primaries * (double)systems *
                                           GuaranteeShareOfPrimaries);

            return scaled > MaxGuaranteedModdedPlanets ? scaled : MaxGuaranteedModdedPlanets;
        }
        public string[] ModdedPlanetBlacklist;
        public string[] ModdedPlanetExcludeWords;

        // ---- markers, pacing, variety ---------------------------------------
        public MarkerKinds GpsVisibility;
        public bool PreferPlanetVariety;
        public int  VarietyRerolls;
        public int  BeltRocksPerBatch;
        public int  SyncIntervalTicks;
        public bool SpreadPlanetSpawn;
        /// <summary>Overlord: turn the world economy on so the game builds its trade stations.</summary>
        public bool EnableGameEconomy;
        public int  PlanetsPerBatch;
        public bool ShowSpawnProgress;
        public bool LavaDamage;
        public float LavaDamageMultiplier;

        /// <summary>
        /// Subtypes the generator must place at least one of. Written by
        /// PlanetDiscovery after the definition scan, never by Validate().
        /// Empty means "no guarantee", and in that case the generator does not
        /// touch its RNG stream at all -- which is what keeps a world with no
        /// planet mods byte-identical to one generated before this existed.
        /// </summary>
        public string[] GuaranteedGenerators;
        public string[] GuaranteedMoonGenerators;

        // ---- Water Mod -----------------------------------------------------
        /// <summary>Target ocean coverage as a FRACTION 0-1. The XML holds a
        /// percentage; this is the converted form, so nothing downstream has to
        /// remember which unit it is holding.</summary>
        public double WaterCoverage;
        public int    WaterSampleCount;

        /// <summary>
        /// Set by Session AFTER ModCompat.Scan(), never by Validate().
        ///
        /// SystemGenerator is a pure function of (seed, config) and must stay
        /// that way. Runtime facts reach it by being written into the config
        /// first, so that "generate the layout" remains reproducible from a
        /// pair of values you can print.
        /// </summary>
        public bool   SingularityAvailable;
        public string SingularitySubtypeResolved;
    }
}
