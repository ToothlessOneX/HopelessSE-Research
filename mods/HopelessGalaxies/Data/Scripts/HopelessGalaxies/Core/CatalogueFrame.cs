// THE NINE WORLD-FRAMING ASSERTIONS, AS VALUES A GENERATOR CARRIES.
//
// WHY THIS FILE EXISTS. Owner, 2026-10-05:
//
//   "the main problem I had with combining v3 with a system like v2 is the assertions it pushes
//    globally. this would need to be 2 seed generators to continue to function as it was intended
//    in v2, but allow users to switch on the seeded exterior galaxy if they wish to do so."
//
// He is describing a real defect, not a preference. `Catalogue` carried its sizing and spacing
// rules as MUTABLE PUBLIC STATICS. One assignment -- v3's `Config.cs` does exactly this:
// `Catalogue.MinRadius = D(p[6]) * 1000.0` -- silently reframes EVERY body the process will ever
// describe, including bodies some other generator already made and bodies another mod placed.
// There is no way to run two generators side by side on top of that, because there is only ever
// one set of numbers and the last writer wins.
//
// WHAT WAS MEASURED BEFORE THIS WAS WRITTEN (2026-10-05). 22 mutable public statics across the
// 34-file tree, against 55 const/readonly. Of the 22, only these NINE decide what EXISTS and how
// BIG -- the rest are render cost (Heightmaps budget, Globe.Exaggeration, MapHost.BodyRange,
// Water.Enabled) or per-body shaping (Terrain, Climate) which never runs on an authored body
// anyway. So the fix is nine fields, not a rewrite.
//
// WHY IMMUTABLE, AND WHY NOT A PUSH/POP GLOBAL. The obvious shape -- keep the statics and have
// each generator swap them in and out around its run -- is wrong here, and specifically wrong in
// THIS code: `MapGlobes.For` charts bodies on `ThreadPool.QueueUserWorkItem` workers while the
// main thread is still running. A frame that can be swapped is a frame a worker can read
// half-written, and the symptom would be one wrongly-sized body per session with no repro. Every
// field is `readonly` and set once in the constructor, so a frame handed to a worker cannot change
// underneath it.
//
// RULE THIS FOLLOWS: a tuning knob that can silently corrupt its input is not a tuning knob. The
// constructor REFUSES nonsense rather than clamping quietly and reporting success, except for the
// engine wall, which is a fact about the engine and is therefore enforced rather than rejected.

using System;

namespace HopelessGalaxies.Core
{
    /// <summary>
    /// One generator's world-framing rules. Immutable; create one per generator.
    ///
    /// `Label` is carried so a log line, a map panel or a bug report can say WHICH generator
    /// produced a body. Two generators that cannot be told apart in a log are one generator with
    /// extra steps.
    /// </summary>
    public sealed class CatalogueFrame
    {
        public readonly string Label;

        /// <summary>Smallest body generated, metres of radius.</summary>
        public readonly double MinRadius;
        /// <summary>Largest planet, metres of radius. Held under the engine wall -- see the ctor.</summary>
        public readonly double MaxPlanetRadius;
        /// <summary>Largest moon, metres of radius. Moons are small by census, not by fiat.</summary>
        public readonly double MaxMoonRadius;

        /// <summary>
        /// SMALLEST MOON, metres of radius -- AND IT IS NOT `MinRadius`.
        ///
        /// This field exists because conflating the two produced an exterior galaxy with 512
        /// planets and ZERO MOONS, in every system, every time. The moon path used `MinRadius`
        /// as its floor, and `MinRadius` on a v2-derived frame comes from v2's
        /// `MinPlanetSizeKm` (60 km across, so 30,000 m of radius). The demotion guard then
        /// asked `parentRadius * 0.34 &lt; MinRadius`, which is `parentRadius &lt; 88,235 m`, while
        /// the largest parent a v2 frame can produce is 60,000 m. The test was true for every
        /// body in the galaxy, so every moon was promoted to a planet and the count was exactly
        /// zero -- not rare, not intermittent, total.
        ///
        /// It read as a tuning problem and it was a UNIT-ROLE problem: the smallest PLANET and
        /// the smallest MOON are two different quantities, and v2 states them separately
        /// (`MinPlanetSizeKm = 60`, `MinMoonSizeKm = 19`). Same family as the diameter/radius
        /// mix-up two days earlier. A floor shared by two populations cannot bound either.
        /// </summary>
        public readonly double MinMoonRadius;

        /// <summary>
        /// A moon's radius as a fraction of its PARENT'S, low end, and the span to the high end.
        ///
        /// MEASURED FROM v2, NOT ASSUMED. `SystemGenerator.cs:1809`:
        ///   `sizeRatio = rng.NextFloat(cfg.MoonMinSizeRatio, cfg.MoonMaxSizeRatio)`
        ///   `moonSize  = Clamp(parent.Size * sizeRatio, cfg.MinMoonSize, parent.Size * 0.5f)`
        /// Both sides are DIAMETERS, and a ratio is scale-free, so the same numbers apply to the
        /// radius. v2's defaults are 0.28 and 0.45.
        ///
        /// v3's own band was a hard-coded 0.04 .. 0.27, which does not merely differ from v2's --
        /// it does not OVERLAP it. The interior's moons would have been 28..45% of their planet
        /// and the exterior's 4..27%, and a player crossing the boundary would see the moons
        /// change character. The exterior is derived from v2's config precisely so that cannot
        /// happen, and the moon band was the one piece of that config still being ignored.
        /// </summary>
        public readonly double MoonMinFraction;
        /// <summary>High end of the parent-fraction band. See <see cref="MoonMinFraction"/>.</summary>
        public readonly double MoonMaxFraction;

        /// <summary>
        /// HOW MANY MOONS A PLANET MAY HOLD, and the smallest parent allowed to hold one.
        ///
        /// Owner, 2026-10-05: "That moon ratio is way too low. If you look at the structure of
        /// how the sol system is in real life. There are many more moons than there are planets."
        /// He is right, and the number I reported was the wrong quantity entirely -- I fixed
        /// moon SIZE and then quoted a moon COUNT without ever asking what the count should be.
        ///
        /// Sol, from NASA (spaceplace.nasa.gov/how-many-moons, read 2026-10-05):
        ///     Mercury 0  Venus 0  Earth 1  Mars 2  |  Jupiter 115  Saturn 293  Uranus 29  Neptune 16
        ///     456 moons to 8 planets = 57:1, and 453 of the 456 orbit one of the four giants.
        ///
        /// So the structure is not "more moons" but a SKEW: a rocky inner world holds nought to
        /// two, and everything beyond the frost line holds many. Venus is large and holds none,
        /// so size alone does not predict it -- position does most of the work.
        ///
        /// The previous generator could not express that shape AT ALL. A moon occupied one of
        /// the system's `bodiesPerSystem` slots, so a moon was a planet that did not happen, and
        /// the count could never exceed the slot count no matter what the sizes said. Moons are
        /// now generated as ADDITIONAL bodies hung off a parent, which is also exactly what v2's
        /// own `AddMoons` does (SystemGenerator.cs:1749) -- matching the shape of the code that
        /// already shipped rather than inventing a second structure beside it.
        /// </summary>
        public readonly int MaxMoonsPerPlanet;
        /// <summary>Smallest parent that may hold a moon, metres of radius. v2's MoonParentMinSizeKm / 2.</summary>
        public readonly double MoonParentMinRadius;
        /// <summary>
        /// Scales the per-slot retain chance. v2 rolls one Bernoulli trial per slot rather than
        /// picking a count, so the distribution tapers instead of being uniform; this keeps that
        /// and only moves where the taper sits.
        /// </summary>
        public readonly double MoonAbundance;
        /// <summary>
        /// What fraction of the outer abundance a body INSIDE the frost line gets. Sol's inner
        /// four hold 3 moons between them against the outer four's 453, so this is small by
        /// measurement, not by taste.
        /// </summary>
        public readonly double MoonInnerFraction;
        /// <summary>How hard the census is stretched onto the playable band.</summary>
        public readonly double SizeExponent;
        /// <summary>Re-weights the uniform draw before it meets the census. 1.0 = untouched.</summary>
        public readonly double SizeBias;
        /// <summary>Clear metres required between two bodies' surfaces.</summary>
        public readonly double MinSurfaceGap;
        /// <summary>Fraction of the system spacing a system's own bodies may occupy.</summary>
        public readonly double SystemFootprint;
        /// <summary>First orbit, in sqrt(L) AU.</summary>
        public readonly double InnerHzFraction;
        /// <summary>Metres between neighbouring systems.</summary>
        public readonly double GalaxySpacing;

        /// <summary>
        /// THE ENGINE WALL IS NOT A PREFERENCE, so it is enforced here rather than trusted to the
        /// caller. `Catalogue.EngineMaxRadius(hillMax)` is `262144 / (2 * (1 + hillMax))` -- past
        /// it the voxel storage needs a 19-bit octree and the clipmap's four-bit LOD field wraps.
        /// A frame that asked for more would produce bodies that cannot be indexed, and the
        /// failure would show up as terrain misbehaving at distance rather than as a refusal.
        ///
        /// Hill max 0.12 is the figure the rest of this code uses when a generator definition does
        /// not state its own.
        /// </summary>
        public const double DefaultHillMax = 0.12;

        public CatalogueFrame(string label,
                              double minRadius, double maxPlanetRadius, double maxMoonRadius,
                              double minMoonRadius, double moonMinFraction, double moonMaxFraction,
                              int maxMoonsPerPlanet, double moonParentMinRadius,
                              double moonAbundance, double moonInnerFraction,
                              double sizeExponent, double sizeBias, double minSurfaceGap,
                              double systemFootprint, double innerHzFraction, double galaxySpacing)
        {
            if (string.IsNullOrEmpty(label))
                throw new ArgumentException("a frame must be able to say which generator it is", "label");

            // Refuse, do not clamp. A frame built from a bad config should fail loudly at
            // construction, where the caller can say which setting was wrong, not produce a
            // plausible world that is quietly not the one anybody asked for.
            Need(minRadius       > 0.0, "minRadius",       minRadius);
            Need(maxPlanetRadius > 0.0, "maxPlanetRadius", maxPlanetRadius);
            Need(maxMoonRadius   > 0.0, "maxMoonRadius",   maxMoonRadius);
            Need(minMoonRadius   > 0.0, "minMoonRadius",   minMoonRadius);
            Need(moonMinFraction > 0.0 && moonMinFraction < 1.0, "moonMinFraction", moonMinFraction);
            Need(moonMaxFraction > 0.0 && moonMaxFraction < 1.0, "moonMaxFraction", moonMaxFraction);
            Need(moonParentMinRadius > 0.0, "moonParentMinRadius", moonParentMinRadius);
            Need(moonAbundance      > 0.0, "moonAbundance",       moonAbundance);
            Need(moonInnerFraction  >= 0.0 && moonInnerFraction <= 1.0, "moonInnerFraction", moonInnerFraction);
            if (maxMoonsPerPlanet < 0)
                throw new ArgumentException("frame '" + label + "': maxMoonsPerPlanet cannot be "
                    + "negative (" + maxMoonsPerPlanet + ")", "maxMoonsPerPlanet");
            Need(sizeExponent    > 0.0, "sizeExponent",    sizeExponent);
            Need(sizeBias        > 0.0, "sizeBias",        sizeBias);
            Need(minSurfaceGap  >= 0.0, "minSurfaceGap",   minSurfaceGap);
            Need(galaxySpacing   > 0.0, "galaxySpacing",   galaxySpacing);
            Need(systemFootprint > 0.0 && systemFootprint <= 1.0, "systemFootprint", systemFootprint);
            Need(innerHzFraction > 0.0, "innerHzFraction", innerHzFraction);

            if (maxPlanetRadius < minRadius)
                throw new ArgumentException("frame '" + label + "': maxPlanetRadius ("
                    + maxPlanetRadius.ToString("0") + ") is below minRadius ("
                    + minRadius.ToString("0") + "), so no planet could be generated at all");

            if (maxMoonRadius > maxPlanetRadius)
                throw new ArgumentException("frame '" + label + "': maxMoonRadius ("
                    + maxMoonRadius.ToString("0") + ") exceeds maxPlanetRadius ("
                    + maxPlanetRadius.ToString("0") + ")");

            if (minMoonRadius > maxMoonRadius)
                throw new ArgumentException("frame '" + label + "': minMoonRadius ("
                    + minMoonRadius.ToString("0") + ") is above maxMoonRadius ("
                    + maxMoonRadius.ToString("0") + "), so no moon could be generated at all");

            if (moonMaxFraction < moonMinFraction)
                throw new ArgumentException("frame '" + label + "': moonMaxFraction ("
                    + moonMaxFraction.ToString("0.###") + ") is below moonMinFraction ("
                    + moonMinFraction.ToString("0.###") + ")");

            // The one value that is enforced instead of refused, because it is the engine's
            // number and not the operator's.
            double wall = Catalogue.EngineMaxRadius(DefaultHillMax);
            if (maxPlanetRadius > wall) maxPlanetRadius = wall;
            if (maxMoonRadius   > wall) maxMoonRadius   = wall;

            // AFTER THE WALL, NOT BEFORE: the clamp above only ever REDUCES maxPlanetRadius, so a
            // frame can be coherent on the way in and incoherent by the time it is stored.
            // A FRAME THAT CANNOT PRODUCE A MOON MUST SAY SO AT CONSTRUCTION. This is the
            // specific refusal that would have caught the zero-moon galaxy on the first run
            // instead of after a 64-system structure dump: if the biggest parent the frame
            // allows, at the most generous fraction, still cannot reach the moon floor, then
            // every moon will be floored or demoted and the setting is incoherent.
            if (maxPlanetRadius * moonMaxFraction < minMoonRadius)
                throw new ArgumentException("frame '" + label + "': no moon is possible -- the "
                    + "largest planet (" + maxPlanetRadius.ToString("0") + " m) at the widest "
                    + "moon fraction (" + moonMaxFraction.ToString("0.###") + ") gives "
                    + (maxPlanetRadius * moonMaxFraction).ToString("0")
                    + " m, which is below minMoonRadius (" + minMoonRadius.ToString("0") + " m)");

            Label           = label;
            MinRadius       = minRadius;
            MaxPlanetRadius = maxPlanetRadius;
            MaxMoonRadius   = maxMoonRadius;
            MinMoonRadius   = minMoonRadius;
            MoonMinFraction = moonMinFraction;
            MoonMaxFraction = moonMaxFraction;
            MaxMoonsPerPlanet   = maxMoonsPerPlanet;
            MoonParentMinRadius = moonParentMinRadius;
            MoonAbundance       = moonAbundance;
            MoonInnerFraction   = moonInnerFraction;
            SizeExponent    = sizeExponent;
            SizeBias        = sizeBias;
            MinSurfaceGap   = minSurfaceGap;
            SystemFootprint = systemFootprint;
            InnerHzFraction = innerHzFraction;
            GalaxySpacing   = galaxySpacing;
        }

        /// <summary>
        /// `ArgumentOutOfRangeException` IS PROHIBITED IN A MOD -- measured in game, 2026-10-05,
        /// and this one was mine. `ArgumentException` is a listed type and carries the same
        /// information, so the message states the value the range exception would have attached.
        /// </summary>
        static void Need(bool ok, string name, double value)
        {
            if (!ok) throw new ArgumentException(
                "CatalogueFrame." + name + " is not a usable value: " + value.ToString("R"), name);
        }

        /// <summary>
        /// A snapshot of the legacy statics on `Catalogue` and `Config`.
        ///
        /// THIS IS THE COMPATIBILITY PATH AND IT MATTERS. Every existing caller that never
        /// mentions a frame keeps the exact numbers it had, so behaviour is unchanged until
        /// somebody deliberately passes a different frame. The statics stay where they are for
        /// that reason -- removing them would be a bigger edit that fixes nothing today.
        /// </summary>
        /// <param name="galaxySpacing">
        /// PASSED IN, not read from `Config`. `Config` lives in ProcSys3.Plugin and this file is
        /// ProcSys3.Core -- and Core having zero references into Plugin is the entire reason these
        /// files ported to a mod cleanly in the first place (measured: the map port produced 42
        /// errors, every one a missing type, and ZERO whitelist errors). Reaching up one layer for
        /// one number would have quietly spent that, so the caller supplies it.
        /// </param>
        public static CatalogueFrame FromStatics(string label, double galaxySpacing)
        {
            return new CatalogueFrame(label,
                Catalogue.MinRadius, Catalogue.MaxPlanetRadius, Catalogue.MaxMoonRadius,
                // THE MOON FLOOR IS `MinRadius` ON THIS PATH, DELIBERATELY. That is what the
                // moon code used before the two were separated, so every existing caller that
                // never mentions a frame keeps byte-identical behaviour. The separation exists
                // for the v2-derived frame, where the planet floor is 8.6x larger and sharing
                // it silently deleted every moon in the galaxy.
                Catalogue.MinRadius,
                Catalogue.MoonMinFraction, Catalogue.MoonMaxFraction,
                // ONE MOON PER PLANET ON THE LEGACY PATH, AND NO SIZE GATE.
                // The old code let a slot be a moon with probability 0.45 and attached it to the
                // nearest planet, so a planet held at most a handful and usually one. Capping at
                // one per parent with an abundance of 0.45 is the nearest faithful statement of
                // that in the new structure. It is NOT bit-identical -- the old rule drew moons
                // from system slots and this one draws them per parent, which no reshuffling can
                // reconcile -- and that is stated here rather than implied, because v3-native
                // output does shift. Nothing ships on this path; the exterior is the live caller.
                Catalogue.MaxMoonsPerPlanetNative, Catalogue.MinRadius,
                0.45, 1.0,
                Catalogue.SizeExponent, Catalogue.SizeBias, Catalogue.MinSurfaceGap,
                Catalogue.SystemFootprint, Catalogue.InnerHzFraction, galaxySpacing);
        }

        // ------------------------------------------------------------------
        //  THE TWO FRAMES
        // ------------------------------------------------------------------
        //
        // *** THE UNITS DO NOT MATCH BETWEEN THE TWO CODEBASES, AND THAT IS THE WHOLE RISK HERE.
        //
        //   ProcSys v2 talks in DIAMETER. `MaxPlanetSizeKm = 120` is 120 km ACROSS. Confirmed in
        //   five places across three shipped files, all doing `Size * 0.5` to get a radius:
        //   PlanetSpawner.cs:139, SystemGenerator.cs:1061, :1305, :1482, :1791. SE's own
        //   `SpawnPlanet` takes the diameter too.
        //
        //   This file talks in RADIUS. `MaxPlanetRadius = 117000` is 117 km of RADIUS, which is
        //   234 km across.
        //
        // A NAIVE MAPPING IS THEREFORE WRONG BY A FACTOR OF TWO, and I had already written the
        // wrong conclusion down: the record said v3's 117 km ceiling and v2's "60-120 km" planets
        // "already overlap". They do not. v2's worlds are 30-60 km of RADIUS; v3's ceiling is
        // 117 km of radius -- about twice v2's largest. An exterior galaxy built on v3's defaults
        // would put planets at double the radius of the interior ones, and a player crossing from
        // the authored system would see it.
        //
        // So every parameter below carries its unit IN ITS NAME, and the conversion happens here,
        // once, in the open. This is the same class of defect as the leg-length mix-up (93% of one
        // length being 108% of another) and the ankle-units bug.
        //
        // AND THE EXTERIOR IS DERIVED FROM v2's OWN CONFIG, not from v3's defaults. A player who
        // tuned their planets gets an exterior that matches. One source of truth.

        /// <summary>v3's census shaping. No v2 equivalent exists, so these are exterior-only.</summary>
        public const double DefaultSizeExponent    = 1.41;
        public const double DefaultSizeBias        = 1.0;
        public const double DefaultSystemFootprint = 0.40;
        public const double DefaultInnerHzFraction = 0.62;

        /// <summary>
        /// THE EXTERIOR'S MOON ABUNDANCE, chosen against Sol's shape and against what the
        /// orbital geometry will actually hold -- not against taste.
        ///
        /// The ceiling is 12 rather than v2's `MaxMoonsPerPlanet = 2`. v2's own validator
        /// already allows up to 8, so 2 is its default rather than its limit, and the exterior
        /// is the half of the galaxy that is meant to be discovered. The packing supports far
        /// more than 12: moons are cleared by ANGULAR separation on a shared orbit, not by
        /// concentric rungs, so at v2's own 2.5-5.0 parent-radii orbit band, a 30 km surface gap
        /// and a 9.5 km moon floor, one ring round a 60 km-radius parent holds 19 bodies at
        /// 2.5R and 38 at 5.0R (measured). 12 leaves that headroom deliberately.
        ///
        /// WHY NOT SOL'S 57:1. Sol's 456 moons are overwhelmingly small irregular captures --
        /// most of Saturn's 293 are a few kilometres across. v2's own floor for a moon is
        /// `MinMoonSizeKm = 19`, and every body here is a real voxel world the engine must be
        /// able to spawn. 293 nineteen-kilometre moons do not fit round a 120 km planet and
        /// could not be loaded if they did. So the exterior reproduces Sol's SKEW and its
        /// moons-outnumber-planets character; it cannot reproduce its absolute count, and
        /// saying otherwise would be a promise the engine breaks.
        /// </summary>
        public const int    DefaultMaxMoonsPerPlanet = 12;
        /// <summary>Beyond the frost line a large parent approaches this per-slot chance.</summary>
        public const double DefaultMoonAbundance     = 1.0;
        /// <summary>
        /// Sol's inner four hold 3 moons to the outer four's 453. A literal 3/453 would give
        /// inner worlds none at all and lose Earth's and Mars's, so this is the smallest value
        /// that still leaves a rocky world an occasional one or two.
        /// </summary>
        public const double DefaultMoonInnerFraction = 0.10;

        /// <summary>
        /// Build a frame from ProcSys v2's own numbers.
        ///
        /// PLAIN DOUBLES, NOT v2's `ValidatedConfig`. This file is ProcSys3.Core and must not
        /// reference the mod's own types -- Core having no references outward is why this code
        /// ported to a mod at all. The caller, which is mod-side, reads its config and passes the
        /// numbers in.
        /// </summary>
        /// <param name="minPlanetDiameterM">v2 MinPlanetSize -- ACROSS, metres</param>
        /// <param name="maxPlanetDiameterM">v2 MaxPlanetSize -- ACROSS, metres</param>
        /// <param name="minMoonDiameterM">
        /// v2 MinMoonSize -- ACROSS, metres. **NOT `minPlanetDiameterM`.** v2 states the two
        /// separately (`MinPlanetSizeKm = 60`, `MinMoonSizeKm = 19`) and reusing the planet
        /// figure as the moon floor is what produced 512 planets and no moons.
        /// </param>
        /// <param name="moonMinSizeRatio">v2 MoonMinSizeRatio -- fraction of the parent</param>
        /// <param name="moonMaxSizeRatio">v2 MoonMaxSizeRatio -- fraction of the parent</param>
        /// <param name="minSurfaceGapM">v2 MinSurfaceGap -- metres, already a clear-space figure</param>
        /// <param name="systemSpacingM">v2 SystemSpacing -- metres between systems</param>
        /// <param name="moonParentMinDiameterM">v2 MoonParentMinSize -- ACROSS, metres</param>
        /// <param name="maxMoonsPerPlanet">
        /// Ceiling on moons per parent. v2's own default is 2 and its validator allows up to 8;
        /// the exterior passes <see cref="DefaultMaxMoonsPerPlanet"/> instead, because a moon
        /// count of 2 cannot produce the structure Sol has.
        /// </param>
        public static CatalogueFrame FromV2Config(string label,
                                                  double minPlanetDiameterM,
                                                  double maxPlanetDiameterM,
                                                  double minMoonDiameterM,
                                                  double moonMinSizeRatio,
                                                  double moonMaxSizeRatio,
                                                  double moonParentMinDiameterM,
                                                  int maxMoonsPerPlanet,
                                                  double minSurfaceGapM,
                                                  double systemSpacingM)
        {
            // THE CONVERSION. Diameter in, radius out, stated rather than implied.
            double minRadius = minPlanetDiameterM * 0.5;
            double maxRadius = maxPlanetDiameterM * 0.5;

            // A moon is a fraction of its parent's size, and the ratio is scale-free, so it
            // applies to the radius exactly as it applies to the diameter.
            double maxMoonRadius = maxRadius * moonMaxSizeRatio;

            // THE MOON FLOOR IS v2's OWN MOON FLOOR, halved like every other diameter here.
            double minMoonRadius = minMoonDiameterM * 0.5;

            // ---- THE PARENT GATE, AND WHY v2's OWN VALUE DOES NOT BIND HERE ----
            //
            // v2's `MoonParentMinSizeKm = 75` (ACROSS, so 37,500 m of radius) is a sensible
            // gate for the system it was written for. Measured against the EXTERIOR's planet
            // distribution it is not: with v2's planet range of 60-120 km across and
            // `SizeExponent 1.41`, 421 of 512 exterior planets land between 30 and 35 km of
            // radius, and the 37,500 m gate excludes 432 of 512 -- 84% of them. A gate that
            // rejects most of the band it is filtering is not a filter, it is an off switch,
            // and it is the second reason the exterior had almost no moons.
            //
            // So the gate is bounded by an invariant rather than trusted: it may not sit above
            // the frame's own planet FLOOR, because above the floor it starts deleting part of
            // the planet band wholesale, and it may not sit below the smallest parent that can
            // physically hold a moon -- `MinMoonRadius / 0.34`, the point at which the demotion
            // guard below drops every moon anyway. Between those two the operator's number is
            // used as given. At v2's defaults the result is the planet floor, 30,000 m, and
            // v2's 37,500 therefore does NOT bind in the exterior. That is a deliberate,
            // measured departure from one-source-of-truth, stated here rather than hidden,
            // and the size guards (`MinMoonRadius`, the 0.34 demotion) still do the real work.
            //
            // v2's own value continues to govern v2's own interior, which is untouched.
            double physicalFloor = minMoonRadius / 0.34;
            double parentGate = moonParentMinDiameterM * 0.5;
            if (parentGate < physicalFloor) parentGate = physicalFloor;
            if (parentGate > minRadius)     parentGate = minRadius;
            if (parentGate > maxRadius * 0.95) parentGate = maxRadius * 0.95;

            return new CatalogueFrame(label,
                minRadius, maxRadius, maxMoonRadius,
                minMoonRadius, moonMinSizeRatio, moonMaxSizeRatio,
                maxMoonsPerPlanet, parentGate,
                DefaultMoonAbundance, DefaultMoonInnerFraction,
                DefaultSizeExponent, DefaultSizeBias, minSurfaceGapM,
                DefaultSystemFootprint, DefaultInnerHzFraction, systemSpacingM);
        }

        /// <summary>
        /// The same numbers, with the exterior's own ceiling. Used when a player wants the seeded
        /// galaxy to reach further than the authored system does -- the one knob that genuinely
        /// belongs to the exterior, since the interior's size is a promise already made to people
        /// playing it.
        /// </summary>
        public static CatalogueFrame ForExterior(string label,
                                                 double minPlanetDiameterM,
                                                 double maxPlanetDiameterM,
                                                 double minMoonDiameterM,
                                                 double moonMinSizeRatio,
                                                 double moonMaxSizeRatio,
                                                 double moonParentMinDiameterM,
                                                 int maxMoonsPerPlanet,
                                                 double minSurfaceGapM,
                                                 double systemSpacingM,
                                                 double sizeExponent,
                                                 double systemFootprint,
                                                 double innerHzFraction)
        {
            double maxRadius = maxPlanetDiameterM * 0.5;
            double minRadiusEx = minPlanetDiameterM * 0.5;
            double minMoonRadiusEx = minMoonDiameterM * 0.5;
            // Same invariant as FromV2Config -- see the note there.
            double physicalFloorEx = minMoonRadiusEx / 0.34;
            double parentGate = moonParentMinDiameterM * 0.5;
            if (parentGate < physicalFloorEx) parentGate = physicalFloorEx;
            if (parentGate > minRadiusEx)     parentGate = minRadiusEx;
            if (parentGate > maxRadius * 0.95) parentGate = maxRadius * 0.95;

            return new CatalogueFrame(label,
                minRadiusEx, maxRadius,
                maxRadius * moonMaxSizeRatio,
                minMoonRadiusEx, moonMinSizeRatio, moonMaxSizeRatio,
                maxMoonsPerPlanet, parentGate,
                DefaultMoonAbundance, DefaultMoonInnerFraction,
                sizeExponent, DefaultSizeBias, minSurfaceGapM,
                systemFootprint, innerHzFraction, systemSpacingM);
        }

        /// <summary>One line, for a log. Says what this generator asserts about its worlds.</summary>
        public override string ToString()
        {
            return "frame '" + Label + "': bodies "
                 + (MinRadius / 1000.0).ToString("0.#") + ".." + (MaxPlanetRadius / 1000.0).ToString("0")
                 + " km radius; moons " + (MinMoonRadius / 1000.0).ToString("0.#") + ".."
                 + (MaxMoonRadius / 1000.0).ToString("0") + " km radius at "
                 + MoonMinFraction.ToString("0.##") + ".." + MoonMaxFraction.ToString("0.##")
                 + " of parent, up to " + MaxMoonsPerPlanet + " per parent above "
                 + (MoonParentMinRadius / 1000.0).ToString("0.#") + " km (inner x"
                 + MoonInnerFraction.ToString("0.##") + "), exponent " + SizeExponent.ToString("0.##")
                 + ", bias " + SizeBias.ToString("0.##")
                 + ", surface gap " + (MinSurfaceGap / 1000.0).ToString("0") + " km"
                 + ", footprint " + SystemFootprint.ToString("0.##")
                 + ", inner orbit " + InnerHzFraction.ToString("0.##") + " sqrt(L) AU"
                 + ", system spacing " + (GalaxySpacing / 1000.0).ToString("0") + " km";
        }
    }
}
