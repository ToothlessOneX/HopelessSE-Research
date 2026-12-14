// ============================================================================================
//  PORTED FROM hopeless-sol's SolWater.cs, 2026-09-28. THE SURFACE, NOT THE WHOLE STACK.
// ============================================================================================
//
// Owner: "v3 uses a dependancy that we need to remove. I wanted sol water transfered and made a part
// of procsys v3", and then: **"I want this to become the defacto water system for all of procsys v3's
// planets that support water."**
//
// WHY IT HAD TO MOVE, measured rather than assumed: v3 never drew water at all. `Water.cs` writes an
// entry into Jakaria's Water Mod dictionary and lets THAT mod furnish the sea -- and that mod
// (workshop 2200451495) is NOT in the world's mod list. Six mods are enabled and it is not among
// them. No mod, no dictionary, no sea, whatever the climate says. Earth's numbers were wrong too and
// that is fixed, but it was never the reason there was no water.
//
// WHAT CAME ACROSS, and every one of these was already Sol-free because the [1b] gate in
// hopeless-sol forbade them mentioning it: WaterPatch, SeaState, WaterOptics, WaterPhysics,
// FluidData, Hydro. Verified faithful after the port -- Kd490 from chlorophyll 0.0757 recomputes to
// 0.0303 in v3, the exact value hopeless-sol's [chl] gate asserts.
//
// THE FOUR COUPLINGS THAT COULD NOT COME, and what replaced each:
//
//   SolScale.Scale/.Vertical   a STATIC global. hopeless-sol's own standalone note flagged this:
//                              "A v3 world has its own radius and its own exaggeration, and two
//                              planets can be loaded at once. Scale has to arrive per planet."
//                              -> BoundScale / BoundVertical, set in Bind. Six call sites.
//   SolWeather.State           wind, wavelength, wave height, slope variance. v3 HAS NO WEATHER.
//                              -> Sea, below: the same quantities computed by the ported SeaState
//                              from ONE wind speed, which is a stated input rather than a model.
//   SolEcosphere               the shared clock and the ice temperature.
//                              -> v3's own Climate.TempCAt and the body frame. Same numbers, one
//                              fewer layer.
//   SolWaterGpu / SolWaterMesh the other two render paths. NOT ported, and their code is left in
//                              place returning early rather than deleted -- hopeless-sol records
//                              that instancing "CANNOT be solid" and the runtime mesh is "CLOSED,
//                              unreachable API" after four crashes. Keeping the shape means this
//                              file still diffs against its origin.
//
// THE BILLBOARD PATH IS THE ONE THAT WORKS, and hopeless-sol says why after a night of measurement:
// "solid, animated, TRANSPARENT, non-colliding. Reflection and both banding fixes live here and only
// here. The wave cache made it affordable." Water needs transparency and needs not to be walked on;
// voxel water is opaque and solid, instancing cannot be solid, the runtime mesh is closed. Four
// paths were built there and this is the only one that does everything water needs.
// OUR OWN WATER, AND THE ONE RULE THAT MAKES IT OURS.
//
// There is a water mod for this game and it is not used here, for a reason
// that is a single line of arithmetic. Its wetness test is
//
//     wet(point) = |point - centre| <= waterRadius
//
// -- everything below the water sphere is water. That is correct for an ocean
// and catastrophic for a world with caves carved into it: a cave is BELOW the
// water sphere by definition, so every chamber we carve fills the moment it
// exists. Ours is
//
//     wet(point) = point >= ground && point <= water        (Hydro.IsWet)
//
// which adds the only clause that matters: a point is wet when it is ABOVE THE
// TERRAIN SURFACE and below the waterline. A cave is under the surface, so it
// is dry, and it stays dry without a single special case, exclusion volume or
// list of protected regions. The caves do not need to know water exists.
//
// SEA LEVEL IS NOT A TASTE SETTING. On Earth it is 0 m, and 0 m is checked,
// not assumed: tools/sea_level.py counts the cos(lat)-weighted fraction of the
// DEM below zero and gets 70.914% against a published ocean of 70.8%. The
// level that would give exactly 70.8% is -2.35 m. So the waterline is right to
// within about two metres of real elevation, and it is the DEM's own zero
// rather than anything fitted. In the heightmap's normalised band that zero
// sits at q = 0.568609, and the engine stretches that same band across
// MinimumRadius..MaximumRadius, so the water sphere's radius is
//
//     seaRadius = MinR + seaQ * (MaxR - MinR)
//
// derived from the planet the engine actually built, not from what we asked
// for. If HillParams were ever clamped, this still lands on the real waterline.
//
// WHAT THIS IS NOT, YET. This draws a surface and pushes things around in it.
// There are no waves, no flow, no shader, and the surface is tessellated on the
// CPU. Flow and pooling are the next piece and they need the lake and river
// data; this is the part that can be proved today.
using System;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;        // IMyCharacter -- the ModAPI route to the player
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.Entity;
using VRage.Utils;
using VRageMath;
using VRageRender;

namespace HopelessFathom
{
    public static class PlanetWater
    {

        // ---- SCALE: THE CONTRACT, SETTLED BY MEASUREMENT 2026-09-28 --------------------
        //
        // THIS WAS AN OPEN BLOCKER SINCE THE EXTERNAL REVIEW, which flagged it as a contradiction
        // *I* introduced: both fields hardcoded 1.0 while the comment here claimed "Earth at
        // 1:135", and the record said "do not guess a factor -- the units contract must be settled
        // and measured first." It is settled now, and **THE CODE WAS RIGHT AND THE COMMENT WAS
        // WRONG.**
        //
        // THE OWNER ALREADY ANSWERED IT, in `SolData.cs`'s header, months of work ago:
        //
        //     "We are not going for the 1/54th scale earth. We are going for the other version and
        //      applying the new data to it as closely as we can at that size... I meant that the
        //      rivers will be different. Not the orbits."
        //
        // **v3's worlds are NOT scale models of real worlds.** A 47.2 km Earth is not a shrunken
        // 6,371 km Earth; it is a small world that borrows Earth's CHARACTER -- ocean fraction,
        // tilt, climate archetype -- and has its own surface at its own size. `SolData` says the
        // same thing in its own words: "the measured CHARACTER of a world travels; its surface
        // texture is regenerated for the body v3 actually builds."
        //
        // So there is NO real-to-game length conversion to find. A game metre is a metre. These two
        // fields are the hook for a world that genuinely IS exaggerated -- hopeless-sol's Sol runs
        // `SolScale.Scale = 773` because ITS Earth really is a scale model -- and v3 has none, so
        // 1.0 is not a placeholder. It is the answer.
        //
        // AND THE OPTICS PROVE IT, which is what turns this from a reading of intent into a
        // measurement. `WaterOptics.KdInGame` divides real attenuation by this scale:
        //
        //     scale 1.0  ->  1% light depth 152 m, against an ocean whose relief is ~518 m. Sane.
        //     scale 135  ->  1% light depth 1.13 m. The sea would be OPAQUE AT KNEE DEPTH.
        //
        // A factor that makes the shipped renderer absurd is not the factor. Gated in [tint].
        //
        // (For completeness, since it is the number that made "1:135" look plausible: the ratio of
        // real Earth's radius to v3's IS 135.0. It is a true ratio of two real quantities and it is
        // not a conversion between them, because v3's Earth is not a picture of Earth. That is
        // exactly the trap this file's own rule warns about -- a measurement bounds what you
        // measured, not what is there.)
        //
        // Gravity confirms the same reading from the other side: `Catalogue.GravityFor` gives v3's
        // Earth 0.84 g at 47.2 km. A real body that size has about 0.008 g. The worlds are small
        // and walkable by CONVENTION, not shrunk by a factor anything converts through.
        public static double BoundScale = 1.0, BoundVertical = 1.0;

        /// <summary>The climate of the bound body -- for the ice edge, and nothing else here.</summary>
        static Climate s_climate;

        /// <summary>
        /// The bound planet's climate, by the one route that is known to work: the generator
        /// subtype carries v3's own prefix, and `Config.TryBodyForKey` turns it back into the Body
        /// the catalogue drew. Same path `HudLine` uses, deliberately -- the instruments and the
        /// sea must not disagree about which world they are on.
        ///
        /// Returns null for anything v3 did not generate, and a null climate simply leaves the ice
        /// edge where it was. It does not stop the sea being drawn.
        /// </summary>
        static Climate ClimateOf(MyPlanet planet)
        {
            try
            {
                // PORT 2026-10-03: v3 read its own synthesized subtype name, looked the key up in
                // its config and solved from the body. A vanilla EarthLike has no seed, no orbit
                // and no star, so `EarthLike.ClimateFor` supplies it -- and returns null for any
                // planet Fathom does not cover, which is how an Alien or a Moon gets no sea and
                // costs nothing.
                var c = EarthLike.ClimateFor(planet);
                if (c != null)
                {
                    // AND THIS IS WHERE THE SEA STOPS BEING EARTH'S. The renderer reads
                    // SeaTint.FreezeC for its ice edge and Kd490 for its colour; both are set from
                    // THIS body's own numbers here, once, at bind.
                    var o = SeaTint.For(c, true);
                    if (!double.IsNaN(o.Kd490)) JerlovKd490 = o.Kd490;
                    s_log("water: tint " + o.ToString() + " (land " 
                          + SeaTint.LandFractionOf(c).ToString("0.000") + ")");
                }
                return c;
            }
            catch { return null; }
        }

        // ---- THE SEA STATE, FROM ONE STATED WIND -------------------------------------
        //
        // SolWeather is a whole weather system and v3 has none. What the water actually needs from it
        // is four numbers, and all four fall out of the ported SeaState given a wind speed -- so the
        // honest reduction is to take the WIND as an input and derive the rest, rather than to invent
        // a weather model or to hardcode a sea.
        //
        // WindMs is a KNOB, not a measurement, and it says so. When v3 grows a wind field this reads
        // it instead; nothing else changes, because everything downstream already derives.
        public static class Sea
        {
            /// <summary>Wind at the surface, m/s. Pierson-Moskowitz's only input.</summary>
            public static double WindMs = 7.0;

            // ---- THE WEATHER DRIVES IT NOW (owner, 2026-09-28) ----
            // "water should behave differently in storms as it realy does. I want waves."
            // Until this, WindMs was written by NOTHING -- a constant 7.0 feeding a full wave
            // spectrum. `IMyWeatherEffects.GetWindMultiplier(pos)` is the engine's own positional
            // wind factor; SeaState.WindFromMultiplier turns it into a speed against a calm
            // baseline. `FromWeather = false` restores the fixed wind exactly.
            public static bool FromWeather = true;
            /// <summary>Wind at multiplier 1, m/s. ~Earth's mean ocean-surface wind; Beaufort 4.</summary>
            public static double CalmWindMs = 7.0;
            /// <summary>Hard ceiling, m/s. Beaufort 12 is where the scale stops.</summary>
            public static double MaxWindMs = SeaState.Beaufort12Ms;
            /// <summary>
            /// How far the wind must move before the sea is rebuilt, m/s.
            ///
            /// NOT COSMETIC. `Changed` throws the cached grid and the wave trains away, and the
            /// multiplier is sampled live, so without a dead band a gusting storm would rebuild
            /// 4,224 terrain queries twice a second for changes too small to see. 0.25 m/s is
            /// about 1/130th of the Beaufort range.
            /// </summary>
            public static double WindStepMs = 0.25;

            /// <summary>The last multiplier the engine gave, for /ps3 water. Diagnostic.</summary>
            public static double LastMultiplier { get; private set; }
            public static bool WeatherRead { get; private set; }

            // ---- THE SEA'S AGE, WHICH IS WHAT A STORM ACTUALLY CHANGES ----
            // Owner: "I want that behavior." Under Pierson-Moskowitz alone the break type cannot
            // move with the weather, because a fully developed sea has ONE steepness whatever the
            // wind. JONSWAP's fetch-limited growth is what puts the weather back into it: a young
            // sea is short and steep and spills, an old one is long and plunges.
            //
            // Fetch is carried in METRES so the wind needs no special rule: F-hat = gF/U^2, so a
            // rising wind makes the same water a younger sea by exactly (U_old/U_new)^2.
            public static bool AgeTheSea = true;
            /// <summary>Fetch under this wind, metres. Grows at the peak group speed.</summary>
            public static double FetchM = 5.0e5;
            /// <summary>
            /// Game seconds per real second of sea growth. A real sea needs many hours to mature
            /// and a Space Engineers day is two, so at 1.0 the sea would be permanently young.
            /// This is a TIME SCALE, not a physics fudge: it changes how fast the fetch grows,
            /// never the relation between fetch and the sea it produces.
            /// </summary>
            public static double GrowthSpeed = 60.0;
            public static double FetchHat { get; private set; }
            public static double Steepness2 { get; private set; }
            static double s_lastGrow;

            public static double PeakWavelengthM { get; private set; }
            public static double SignificantHeightM { get; private set; }
            public static double SlopeVariance { get; private set; }
            /// <summary>Set when the sea state moved, so the wave cache knows to rebuild.</summary>
            public static bool Changed;

            static double s_lastWind = double.NaN, s_lastG = double.NaN;

            /// <summary>
            /// Ask the engine what the weather is doing here, and move the wind to match.
            /// Quiet on any failure: the wind simply stays where it was, which is the behaviour
            /// this had before the weather was ever consulted.
            /// </summary>
            static void ReadWeather(Vector3D at)
            {
                if (!FromWeather) return;
                try
                {
                    var w = MyAPIGateway.Session != null ? MyAPIGateway.Session.WeatherEffects : null;
                    if (w == null) return;
                    double m = w.GetWindMultiplier(at);
                    LastMultiplier = m; WeatherRead = true;
                    double want = SeaState.WindFromMultiplier(CalmWindMs, m, MaxWindMs);
                    // The dead band: only a change worth rebuilding for gets through.
                    if (Math.Abs(want - WindMs) >= WindStepMs) WindMs = want;

                    // THE FETCH GROWS WITH TIME, at the speed its own energy travels. Nothing
                    // resets it when the wind rises: F-hat = gF/U^2 already makes the same water
                    // a younger sea for a stronger wind, which is the definition rather than a rule.
                    double now = Seconds();
                    if (s_lastGrow <= 0.0) s_lastGrow = now;
                    double dt = now - s_lastGrow;
                    if (dt > 0.0)
                    {
                        s_lastGrow = now;
                        if (dt > 5.0) dt = 5.0;              // a pause or a load is not fetch
                        double gNow = 9.81;
                        double cg = SeaState.PeakGroupSpeed(WindMs, gNow,
                                        SeaState.FetchHat(FetchM, WindMs, gNow));
                        FetchM += cg * dt * GrowthSpeed;
                        double capM = SeaState.FullyDevelopedFetchHat * WindMs * WindMs / gNow;
                        if (FetchM > capM) FetchM = capM;
                    }
                }
                catch (Exception) { }
            }

            /// <summary>Recompute from the wind if either the wind or the gravity changed.</summary>
            public static void Sample(double gravityMs2) { Sample(gravityMs2, Vector3D.Zero, false); }

            public static void Sample(double gravityMs2, Vector3D at, bool useWeather)
            {
                if (useWeather) ReadWeather(at);
                if (gravityMs2 <= 0.0) gravityMs2 = 9.81;
                if (WindMs == s_lastWind && gravityMs2 == s_lastG) return;
                s_lastWind = WindMs; s_lastG = gravityMs2;
                // THE SEA IS AS OLD AS ITS FETCH. At full development these return exactly what
                // Pierson-Moskowitz does -- that is the [instr] gate -- so switching AgeTheSea off
                // restores the previous behaviour rather than approximating it.
                FetchHat = SeaState.FetchHat(FetchM, WindMs, gravityMs2);
                Steepness2 = SeaState.FetchLimitedSteepness(WindMs, gravityMs2, FetchHat);
                PeakWavelengthM = AgeTheSea
                    ? SeaState.FetchLimitedPeakWavelength(WindMs, gravityMs2, FetchHat)
                    : SeaState.PeakWavelength(WindMs, gravityMs2);
                // Capped at the significant height Beaufort OBSERVES at force 12, because
                // Pierson-Moskowitz is the fully-developed limit and overshoots above force 4.
                // The cap is on Hs, not on the wind: individual crests still exceed it through
                // the summed trains, which is where a real sea's 70-footers come from.
                double hs = AgeTheSea
                    ? SeaState.FetchLimitedHeight(WindMs, gravityMs2, FetchHat)
                    : SeaState.SignificantWaveHeight(WindMs, gravityMs2);
                double hsCap = SeaState.Beaufort12SignificantM * (gravityMs2 > 0.0 ? 9.81 / gravityMs2 : 1.0);
                SignificantHeightM = hs > hsCap ? hsCap : hs;
                SlopeVariance = SeaState.Steepness(WindMs, gravityMs2);
                Changed = true;
            }
        }

        /// <summary>
        /// Latitude, longitude, elevation and depth at a point -- what SolEcosphere.Resolve gave.
        /// Uses the same body frame the compass and the instrument panel use, so the ice edge and the
        /// readout cannot disagree about where the player is.
        /// </summary>
        static bool ResolveLatLon(Vector3D eye, out double lat, out double lon,
                                  out double elevM, out double depthM)
        {
            lat = lon = elevM = depthM = 0.0;
            if (!s_bound || s_planet == null) return false;
            Vector3D from = eye - s_centre;
            double r = from.Length();
            if (r < 1.0) return false;
            Instruments.LatLon(new V3(from.X, from.Y, from.Z), Instruments.CompassAxis,
                               new V3(1, 0, 0), out lat, out lon);
            // Real metres, through the bound scale -- the game's metres are not the body's.
            double gameElev = r - s_seaR;
            elevM = gameElev * BoundScale / Math.Max(BoundVertical, 1e-6);
            depthM = elevM < 0.0 ? -elevM : 0.0;
            return true;
        }

        static Action<string> s_log = delegate { };
        public static void UseLog(Action<string> log) { if (log != null) s_log = log; }

        public static bool Enabled = true;

        /// <summary>Where 0 m real sits in the heightmap's normalised band.
        /// Measured, not chosen -- see tools/sea_level.py and data/sea-level.tsv.</summary>
        public const double EarthSeaQ = 0.568609;

        /// <summary>
        /// THE WATER'S OWN ATTENUATION, SOURCED, AND TRANSFORMED FOR THE SCALE.
        ///
        /// This used to be `200.0 / Scale * Vertical` -- one number, applied at
        /// every wavelength, sourced to nobody, and used only to tint the sea
        /// seen from above. Measured against Jerlov oceanic IA it was 2.3x too
        /// deep, so the sea was lit far further down than any real ocean.
        ///
        /// Now: Pope &amp; Fry (1997) absorption per wavelength plus a grey
        /// scattering term anchored at 490 nm on the Jerlov water type, and the
        /// whole thing multiplied by Scale/Vertical because 1/Kd IS A PHYSICAL
        /// LENGTH and the world is scaled while the player is not.
        /// </summary>
        /// CHANGED 2026-09-27, and this is a VISIBLE change: from 0.0522 to
        /// 0.0303 per metre, which moves the 1% light depth from 88 m to 153 m.
        /// The sea becomes clearer and bluer, on published evidence.
        ///
        /// It was KdFromZ1Pct(88.3), labelled "oceanic IA" -- and WaterOptics'
        /// own Jerlov table says oceanic IA is Kd 0.030 to 0.050, so the old
        /// value sat OUTSIDE the range of the water type it named. Now it is
        /// derived from measured subtropical gyre chlorophyll through Morel's
        /// relation, and that lands on Jerlov's IA lower edge to within 1% from a
        /// completely independent direction. See the [chl] gate.
        ///
        /// FALLBACK, per the standing rule: set UseLegacyKd true to get the old
        /// number back at runtime. Nothing is deleted.
        public static bool UseLegacyKd = false;

        public static double JerlovKd490 = WaterOptics.OpenOceanKd490();

        /// <summary>Re-reads the switch. Called from the water command so the old
        /// and new paths can be compared in game without a rebuild.</summary>
        public static void ApplyKdChoice()
        {
            JerlovKd490 = UseLegacyKd ? WaterOptics.LegacyJerlovIaKd490()
                                      : WaterOptics.OpenOceanKd490();
            // No cache flush needed: KdEnsure already keys on GreyKd, which is
            // derived from JerlovKd490, so it re-scans on the next Draw by itself.
            // That is what the cache was built to do -- checked rather than assumed.
        }

        /// <summary>The grey (scattering) part: whatever the water type has at
        /// 490 nm beyond what pure water absorbs there.</summary>
        static double GreyKd
        { get { return Math.Max(0.0, JerlovKd490 - WaterOptics.AbsorptionPerMetre(490.0)); } }

        /// <summary>Diffuse attenuation at a wavelength, per GAME metre.</summary>
        public static double KdGame(double nm)
        {
            double real = WaterOptics.AbsorptionPerMetre(nm) + GreyKd;
            return WaterOptics.KdInGame(real, BoundScale, BoundVertical);
        }

        // ---- THE THREE ATTENUATION CONSTANTS, COMPUTED ONCE ------------------
        // MEASURED 2026-09-27, and it is the same shape of mistake as the wave
        // solves: loop-invariant work inside the hottest loop in the plugin.
        //
        // Tint(depth) called KdGame three times, and KdGame does a THIRTY-ONE
        // ENTRY LINEAR SCAN of the Pope & Fry absorption table
        //     while (i < n - 2 && PopeFryNm[i + 1] < nm) i++;
        // plus an interpolation and a unit conversion. Tint runs once per
        // TRIANGLE, and the sea is 32,768 triangles:
        //
        //     98,304 table scans PER FRAME, for three numbers that never change.
        //
        // Kd depends on wavelength, GreyKd and the scale model. Not on depth, not
        // on time, not on position. Benchmarked at 4.176 ms/frame as shipped
        // against 1.116 ms with the three values hoisted:
        //
        //     3.06 ms A FRAME SAVED = 18.4% OF THE WHOLE 60 fps BUDGET
        //
        // and this runs on the MAIN THREAD inside Draw, which is why it shows up
        // as SIM SPEED rather than as frame rate -- the update loop is waiting
        // behind it. That is what the owner was seeing.
        // ---- FRUSTUM CULLING BY SECTOR ---------------------------------
        // The owner, 2026-09-27: "Water out of render distance might be the
        // thing to cut next." The reach is already right -- Span() is the
        // geometric horizon, 828 m when standing, and cutting it shorter would
        // show the sea ending. THE WASTE IS NOT RANGE, IT IS BEARING.
        //
        // The patch is a FULL 360-DEGREE RING: M = 256 sectors, every one of
        // them built, shaded and submitted every frame, whatever way the camera
        // is pointing. A 16:9 screen at the usual vertical FOV sees about 100
        // degrees of that. So roughly SEVEN TENTHS OF THE SEA IS DRAWN BEHIND
        // AND BESIDE THE PLAYER, shaded with two Shade() calls a triangle and
        // handed to the transparency sort, and never seen.
        //
        // Safe to cut here, and this is why: these are BILLBOARDS. They cast no
        // shadow, they are not in a cascade, and there is no SSR in this engine
        // (measured -- zero hits for Ssr/ScreenSpaceReflection in Render11), so
        // nothing off-screen can be reflected INTO the view. Geometry outside
        // the frustum contributes nothing at all.
        //
        // The margin is deliberately generous and the near rings are never cut:
        // a cell a few metres away subtends a huge angle and can be half in
        // view while its centre bearing points away. Popping at the screen edge
        // would be far worse than the cost.
        // ---- THE SEA CAN BE ICE NOW, WHICH IS THE FIRST THING THE ECOSPHERE CHANGES ----
        //
        // Owner, 2026-09-27: "The weather system and all other things we just connected all
        // need to go with the water for the water to function correctly."
        //
        // Until this, the sea was liquid everywhere on every planet forever, because nothing
        // told it otherwise. `SolEcosphere` now does: it holds the shared clock and answers
        // the surface temperature at a latitude in the current month, and the threshold is
        // the SALINITY-DEPRESSED seawater freezing point (-1.905 C, Fofonoff & Millard 1983)
        // rather than 0 C -- fresh ice melts at zero and the sea does not.
        //
        // TWO THINGS ARE DELIBERATELY BORROWED RATHER THAN CHOSEN. The transition width is
        // the SAME 2 K the 2-D solver smooths its ice-albedo feedback over, so the render and
        // the physics agree about where the edge is instead of having two edges. And the
        // frozen surface's brightness is EnergyBalance.IceAlbedo -- the measured 0.60 the
        // climate field already uses -- so the ice looks as bright as it radiatively is,
        // which is a consequence rather than a palette.
        //
        // AND IT IS BESIDE THE WORKING PATH. `Ice = false`, or an unbound ecosphere, and
        // every number below is exactly what it was before: s_ice stays 0 and both Tint and
        // Shade fall through untouched.
        public static bool Ice = true;
        public const double IceTransitionWidthC = 2.0;   // as tools/seasonal2d.py smooths it
        static double s_ice;                             // 0 = open water, 1 = frozen over

        // 2026-09-28, FROM THE OWNER'S CLIP: "the white texture looks horrible". The white was
        // this ice, over the whole sea at 60 S, and it was there for two reasons that are both
        // port errors rather than climate.
        //
        // 1. THE THRESHOLD WAS A MONTHLY ONE APPLIED TO AN ANNUAL MEAN. hopeless-sol's ecosphere
        //    answered the temperature "in the current month", so testing it against the
        //    seawater freezing point (-1.905 C) was right there. v3's `Climate.TempCAt` is the
        //    ANNUAL-MEAN EBM profile -- there is no month in it -- and on an annual mean the
        //    EBM's own criterion is the ice-line temperature: melting point LESS the 10 K
        //    seasonal allowance (North 1981; climlab T_f = -10 C), which is what already puts
        //    v3's Earth ice line at 68.3 deg against an observed 67-70. Measured on this
        //    profile: -1.905 C is crossed at 54 deg, so the sea froze from 54 deg out;
        //    Antarctic sea ice reaches ~60.5 S at its September maximum and ~69 S at its
        //    February minimum (from NOAA's 19 and 3 million km2 plus the 14 million km2
        //    continent, as spherical caps), annual mean ~64 S. One edge, the climate's.
        //
        // 2. THE TEMPERATURE WAS TAKEN AT THE EYE, not at the sea. The lapse rate then froze
        //    the sea as the camera climbed: -6.0 C at the surface, -11.2 C at 800 m up.
        //
        // And the brightness: 0.60 is the BROADBAND radiative albedo the climate needs; what
        // the eye sees is the visible band, where snow-covered sea ice "reflects as much as
        // 90 percent" (NSIDC). The flat mid-grey plate was 0.60 x (0.93, 0.97, 1.00).
        //
        // `IceAtClimateLine = false` restores the old threshold and eye elevation exactly.
        public static bool IceAtClimateLine = true;

        /// <summary>Sea foam: whitecaps from the wind, surf where the bottom shoals.</summary>
        public static bool Foam = true;
        /// <summary>How white foam gets. Sea foam is bubbles over water, never paper.</summary>
        public static float FoamWhite = 0.92f;
        /// <summary>Breaking water is not see-through; this is what closes the shoreline step.</summary>
        public static float FoamAlpha = 0.97f;
        /// <summary>Overall scale, so the effect can be dialled without touching the physics.</summary>
        public static double FoamStrength = 1.0;
        public const double SeaIceVisibleAlbedo = 0.90;  // NSIDC: snow-covered sea ice, visible

        /// <summary>The frozen fraction under the camera, 0-1. Diagnostic, not state.</summary>
        public static double IceFraction { get { return s_ice; } }
        public static string IceWhy = "own climate";

        /// <summary>
        /// Recomputed once per patch build from the eye's latitude -- not per vertex. A patch
        /// spans far less than a latitude band, so one value is the right resolution and the
        /// wrong place to spend a trigonometric call per vertex.
        /// </summary>
        /// <summary>
        /// 2026-11-06 THE WATER'S TYPE WHERE THE CAMERA IS (WaterTypes, ported from Hopeless Waters). Once per patch build, like the
        /// ice: the patch belongs to one body. Lake if the lake map has a level here, else the sea. Its climate at its own level, its
        /// height over the sea, and -- for the catalogued (largest) lakes -- area and outlet. Logged when it changes.
        /// </summary>
        static bool s_wasOdd;
        static void UpdateWaterType(Vector3D eye)
        {
            if (!WaterTypes.Enabled) return;
            try
            {
                WaterType t = WaterTypes.Default; string why;
                double lat, lon, elev, depth;
                bool mSea; int mLake;
                if (Lakes.ManifestBodyAt(eye - s_centre, out mSea, out mLake))
                {
                    // 2026-11-06: the manifest's body and its own climate -- the facts Hopeless Waters classifies from (WaterOptics.LakeFacts)
                    var man = Lakes.Manifest; Vector3D dir = Vector3D.Normalize(eye - s_centre);
                    double seaR = double.IsNaN(man.SeaRadius) ? man.R : man.SeaRadius;
                    double levelR = mSea ? seaR : man.Lakes[mLake].Level;
                    double tempC; if (!man.ClimateAt(mSea ? dir : man.Lakes[mLake].Dir, levelR - man.R, out tempC)) tempC = double.NaN;
                    double area = mSea ? double.NaN : man.Lakes[mLake].Area * 1e-6;
                    bool endo = !mSea && man.Lakes[mLake].Endorheic;
                    t = WaterTypes.Classify(mSea, tempC, levelR - seaR, area, endo);
                    why = "manifest " + (mSea ? "sea" : "lake " + mLake + " (" + area.ToString("0.00") + " km2, " + (endo ? "closed" : "outlet") + ")")
                        + ", " + tempC.ToString("0.0") + " C at its level, " + (levelR - seaR).ToString("0") + " m over the sea";
                }
                else if (s_climate == null || !ResolveLatLon(eye, out lat, out lon, out elev, out depth)) why = "no climate here: default";
                else
                {
                    double lv = Lakes.Ready ? Lakes.LevelForPhysics(eye - s_centre) : double.NaN;
                    bool sea = double.IsNaN(lv);
                    double levelR = sea ? s_seaR : lv;
                    double altM = (levelR - s_seaR) * BoundScale / Math.Max(BoundVertical, 1e-6);
                    double tempC = s_climate.TempCAt(lat, Math.Max(0.0, altM));
                    double area = double.NaN; bool endo = false; int cat = -1;
                    if (!sea)
                    {
                        double best = 1.0;   // metres: the catalogue lake whose level is this one
                        for (int i = 0; i < Lakes.CatalogueCount; i++)
                        {
                            double dl = Math.Abs(Lakes.CatLevelM(i) - lv);
                            if (dl < best) { best = dl; cat = i; }
                        }
                        if (cat >= 0) { area = Lakes.CatAreaKm2(cat); endo = !Lakes.CatOverflowing(cat); }
                    }
                    t = WaterTypes.Classify(sea, tempC, altM, area, endo);
                    why = (sea ? "sea" : "lake" + (cat >= 0 ? " #" + cat + " (" + area.ToString("0.0") + " km2, " + (endo ? "closed" : "outlet") + ")" : " (small, not catalogued)"))
                        + ", " + tempC.ToString("0.0") + " C at its level, " + altM.ToString("0") + " m over the sea, lat " + lat.ToString("0.0");
                }
                byte lk; bool ls;
                WaterTypes.LiquidHere = WaterLiquids.KindAt(eye, out lk, out ls) ? lk : WaterLiquids.WaterKind;
                if (WaterTypes.OddLiquid) why += ", liquid " + (WaterTypes.LiquidHere == WaterLiquids.MethaneKind ? "METHANE" : "BLOOM");
                WaterTypes.Why = why;
                if (t != WaterTypes.Here || WaterTypes.Changes == 0 || WaterTypes.OddLiquid != s_wasOdd)
                {
                    WaterTypes.Here = t; WaterTypes.Changes++; s_wasOdd = WaterTypes.OddLiquid;
                    s_log("water type: " + WaterTypes.Describe(t) + " -- " + why);
                }
            }
            catch (Exception e) { WaterTypes.Why = "threw: " + e.Message; }
        }

        static void UpdateIce(Vector3D eye)
        {
            s_ice = 0.0;
            if (!Ice) return;
            // 2026-11-06: with the plugin's manifest, the ice reads the manifest's climate at the body's level and the body's own
            // liquid's freezing point (Waters: ClimateAt(dir, level - R), IceModel.SeaFreeze -1.92 / FreshFreeze 0, methane -182.48)
            try
            {
                bool mSea; int mLake;
                if (Lakes.ManifestBodyAt(eye - s_centre, out mSea, out mLake))
                {
                    var man = Lakes.Manifest; Vector3D dir = Vector3D.Normalize(eye - s_centre);
                    double level = mSea ? man.SeaRadius : man.Lakes[mLake].Level, tC;
                    if (!man.ClimateAt(dir, level - man.R, out tC)) return;
                    byte kind; bool salt; WaterLiquids.KindAt(eye, out kind, out salt);
                    double edgeC = WaterLiquids.FreezeC(kind, salt);
                    double wm = (edgeC - tC) / IceTransitionWidthC;
                    s_ice = wm <= 0.0 ? 0.0 : (wm >= 1.0 ? 1.0 : wm);
                    IceWhy = "manifest " + (mSea ? "sea" : "lake " + mLake) + ": " + tC.ToString("0.0") + " C against freezing " + edgeC.ToString("0.00") + " C -> ice " + s_ice.ToString("0.00");
                    return;
                }
            }
            catch (Exception e) { IceWhy = "manifest ice threw: " + e.Message; }
            if (s_climate == null) return;
            try
            {
                double lat, lon, elev, depth;
                if (!ResolveLatLon(eye, out lat, out lon, out elev, out depth)) return;
                double t = IceAtClimateLine ? s_climate.TempCAt(lat, 0.0)
                                            : s_climate.TempCAt(lat, Math.Max(0.0, elev));
                if (double.IsNaN(t)) return;
                double edge = IceAtClimateLine ? Climate.IceLineTempC : SeaTint.FreezeC;
                double w = (edge - t) / IceTransitionWidthC;
                s_ice = w <= 0.0 ? 0.0 : (w >= 1.0 ? 1.0 : w);
            }
            catch { s_ice = 0.0; }
        }

        // ---- THE ENGINE'S BILLBOARD CEILING: 32,768 PER FRAME, WHOLE GAME ----
        //
        // MEASURED, not assumed. `VRageRender.MyBillboardRenderer` declares
        //     MAX_BILLBOARDS_SIZE = 0x8000   (32,768)
        //     BILLBOARDS_INIT_SIZE = 0x2000  ( 8,192)
        // and a grep for the NAME finds only the declaration, because both are
        // `literal` and the compiler inlines them. Searching for the VALUE found
        // where they are actually used (VRage.Render11.dll IL):
        //
        //   Init()                       CreateSrv("MyBillboardRenderer", 0x8000,
        //                                  sizeof(MyBillboardData), ...)
        //                                -- the per-billboard data buffer is cut
        //                                   for exactly 32,768 and never grown.
        //   InitBillboardsIndexBuffer()  for (i = 0; i < 0x8000; i++) -- six
        //                                   indices each, so the index buffer
        //                                   covers exactly 32,768 billboards.
        //   PrepareList()                if (count == 0) return 0;
        //                                n = count > 0x8000 ? 0x8000 : count;
        //                                -- A HARD CLAMP. Everything past the
        //                                   32,768th is SILENTLY NOT DRAWN.
        //
        // `PrepareList` counts `MyRenderProxy.BillboardsRead` PLUS the allocated
        // count of `m_billboardsOncePool` -- which is where everything a mod adds
        // through `MyTransparentGeometry` lands -- and `Gather` calls it once per
        // frame. So 32,768 is not our budget: it is the WHOLE FRAME's budget,
        // shared with every particle, thruster flame, HUD marker and GPS icon in
        // the game. Water must stay well under it or it will cut other things.
        //
        // 0x2000 is only the initial length of `m_tempBuffer` and
        // `m_arrayDataBillboards` in the static constructor, and those grow. It
        // is a starting size, not a wall. 0x8000 is the wall.
        //
        // This counter exists so the number is read off the running game instead
        // of inferred from a cull-survival guess.
        public const int EngineBillboardCap = 0x8000;   // 32,768

        // ---- OPTICAL LOD: PAY FOR WATER YOU CAN ACTUALLY SEE ----------------
        //
        // THE GRID COST A FLAT R x M WHATEVER THE VIEW, AND THAT IS THE DEFECT.
        // Both in-game measurements (130,836 then 16,304 billboards a frame) were
        // taken with the eye 650 m UNDER the waterline, where `Span` returns
        // -h * 6 = 3,900 m of ceiling -- and this mod's own optics say blue light
        // is down to 1% at 116.9 m. We were drawing 3.9 km of black ceiling at
        // full resolution. Shrinking the span alone saves NOTHING, because the
        // cell count never depended on it; the cells just get smaller.
        //
        // Read out of Jakaria's water mod (technique only, no code): its
        // DistanceToHorizon collapses to a flat 250 m the moment the camera goes
        // under, and its chunk tree subdivides by distance so chunk COUNT follows
        // what is visible. The published form of the same idea is the projected
        // grid (Johanson 2004), where the grid lives in screen space so every
        // vertex paid for is one that can be seen. A fixed world-space polar grid
        // is precisely what both exist to replace.
        //
        // THE RULE HERE IS THE MOD'S IDEA WITH OUR OWN MEASURED NUMBER INSTEAD OF
        // A HARDCODED 250. Blue carries furthest in water, so `EuphoticDepth` at
        // the blue wavelength IS the distance past which the surface cannot be
        // seen from below. Stride the grid by how many of those the eye is under:
        //
        //     step = 1 << clamp(floor(log2(max(1, 2 * depth / blue1pct))), 0, 3)
        //
        // depth 50 m  -> step 1   full detail; the surface is plainly visible
        // depth 117 m -> step 2   64 x 64, one optical depth down
        // depth 650 m -> step 8   16 x 16, where nothing is visible at all
        //
        // ABOVE WATER THE STEP IS ALWAYS 1. Air has no such limit, the sea really
        // is visible to the horizon, and the grid is already uniform in angle --
        // so there is no free detail to give up and this changes nothing there.
        // That is deliberate: the near-surface look is untouched.
        /// <summary>Stride the grid by optical range when submerged. Off = the
        /// per-cell path exactly as it was, which is the fallback.</summary>
        public static bool OpticalLod = true;

        // ---- THE GLINT GOES IN THE HDR CHANNEL, NOT IN THE COLOUR -----------
        //
        // `MyBillboard.ColorIntensity` is a FLOAT MULTIPLIER on the billboard's
        // colour and it is not clamped to 1. We were setting it to 1f and adding
        // the Blinn-Phong glint into `col` instead -- a Vector4 whose alpha we
        // then Clamp(0,1). A sun glint on this water therefore COULD NOT BE
        // BRIGHTER THAN WHITE, however strong the lobe was. That is not a cost
        // problem, it is why the sea does not read as wet.
        //
        // Jakaria's mod splits the two on purpose: Color carries the TINT
        // (lerped toward white by fresnel) and ColorIntensity carries the
        // BRIGHTNESS, as `max(sunDot, ambient) * ColorIntensity + specularity`,
        // free to exceed 1 and bloom. Verified against VRage.Render.dll's IL:
        // MyBillboard has Material, BlendType, Position0..3, Color,
        // ColorIntensity, SoftParticleDistanceScale, UVOffset, UVSize,
        // LocalType, ParentID, DistanceSquared -- and NO normal field, which is
        // why "hand the billboard a real normal" is not a thing that exists.
        // Billboards are unlit, so their old placeholder normal was never read.
        // All lighting is in Shade() against a real waved normal already.
        // Every surface path now uses pooled MyBillboard submissions, including
        // triangle-shaped quads at the waterline, so each can carry intensity.
        /// <summary>Send the specular to ColorIntensity instead of clamping it
        /// into the colour. Off = the old baked-in glint, which is the fallback.</summary>
        public static bool HdrSpecular = true;
        /// <summary>How hard the glint drives ColorIntensity above 1.</summary>
        public static float SpecHdrGain = 3.0f;
        /// <summary>How far the glint pulls the surface colour toward white before
        /// the intensity multiplies it. Without this a bright glint on deep water
        /// is merely BRIGHT BLUE; sun glitter is white.</summary>
        public static float SpecWhiteLerp = 0.8f;
        /// <summary>The specular of the cell Shade() last ran on, for the quad path
        /// to read -- the same side-channel pattern as s_lastFresnel above it.</summary>
        static float s_lastSpec;
        /// <summary>Whether THIS frame's consumer can carry an HDR intensity.</summary>
        static bool s_hdrFrame;
        /// <summary>The stride actually used on the last drawn frame (1 = none).</summary>
        public static int LastLodStep = 1;
        static int s_kStep = 1, s_mStep = 1;
        static int s_lodLogged;
        static int s_sprayLogged;
        static string s_sprayBand = "";
        /// <summary>Cap on spray lines. See the note at the emit site; six was too few.</summary>
        public static int SprayMaxLines = 60;

        /// <summary>
        /// Octave-ish band of the breaking fraction, so the spray line is edge-triggered on a real
        /// change rather than printed for the first six frames. Same reasoning as QuadBand.
        /// </summary>
        static string SprayBand(double f)
        {
            if (!(f > 0.0))   return "brk=0";
            if (f < 0.005)    return "brk<0.5%";
            if (f < 0.02)     return "brk0.5-2%";
            if (f < 0.05)     return "brk2-5%";
            if (f < 0.15)     return "brk5-15%";
            return "brk15%+";
        }

        /// <summary>How many rings/sectors to skip, from the eye's depth against the
        /// depth at which blue light is down to 1%. Returns 1 above water.</summary>
        static int OpticalStep(double eyeDepth)
        {
            if (!OpticalLod || eyeDepth <= 0.0) return 1;
            double vis = WaterOptics.EuphoticDepth(KdGame(BlueNm));
            if (!(vis > 1.0)) return 1;
            double ratio = (2.0 * eyeDepth) / vis;
            if (ratio < 1.0) ratio = 1.0;
            int lod = (int)Math.Floor(Math.Log(ratio, 2.0));
            if (lod < 0) lod = 0;
            if (lod > 3) lod = 3;
            int step = 1 << lod;
            // The ring and sector loops must land exactly on R and on the seam at M,
            // or the last cell straddles the wrap and the surface tears.
            while (step > 1 && (R % step != 0 || M % step != 0)) step >>= 1;
            return step;
        }
        /// <summary>Billboards this mod submitted on the last drawn frame.</summary>
        public static int LastBillboards;
        /// <summary>Highest single-frame submission seen since load.</summary>
        public static int PeakBillboards;
        static int s_bb;
        static int s_bbLogged;

        public static bool Cull = true;
        public static double CullMarginDeg = 25.0;
        static readonly bool[] s_keep = new bool[M];
        static int s_keptSectors;

        // 2026-09-28, FROM THE OWNER'S CLIP: "the circle with the missing water texture where
        // it doesnt load behind the player, but you can still see it if the camera from the
        // players pov is pointed at his feet."
        //
        // THE OLD CULL WAS A BEARING TEST WITH NO PITCH IN IT. It kept the sectors within the
        // HORIZONTAL half-FOV of the camera's bearing and cut every other sector past ring 3,
        // as if the sea were a distant wall. But the sea is a floor: pitch the camera down and
        // a ring directly under the eye is on screen at EVERY bearing -- the ring's depression
        // angle, not its bearing, is what puts it in view. Only at `flat < 0.15` (steeper than
        // ~81 deg) did it give up and keep everything, so from the third-person camera looking
        // at the player's feet -- 40 to 80 deg down -- the rings behind the camera were cut
        // while plainly visible. That is the hole.
        //
        // NOW IT IS A CONE TEST, PER RING. A ring at depression d and bearing az is inside the
        // view cone of half-angle T around a forward at depression p and bearing c when
        //
        //     cos(gamma) = sin d sin p + cos d cos p cos(az - c)  >=  cos T
        //
        // (the spherical law of cosines, with depression as latitude), so each ring has its own
        // bearing half-width  acos((cos T - sin d sin p) / (cos d cos p)), which is the full
        // circle once the ring is steep enough and zero once it is out of view entirely. T is
        // the DIAGONAL half-FOV plus the margin, since a corner of the screen is the widest
        // direction on it. 64 acos calls a frame; the per-cell test is one compare.
        //
        // `CullByCone = false` restores the bearing-only cull exactly.
        public static bool CullByCone = true;
        static readonly double[] s_ringDep = new double[R + 1];   // depression angle of each ring, built with the grid
        static readonly double[] s_keepW = new double[R + 1];     // bearing half-width kept, per ring, this frame
        static readonly double[] s_absDz = new double[M];         // |bearing - camera bearing| per sector, this frame
        static bool s_coneFrame;                                  // this frame's mask is per ring

        public static int KeptSectors { get { return s_keptSectors; } }

        // Scratch for the waterline contour: at most four corners plus four
        // edge crossings. Allocated once; the draw loop must not allocate.
        static readonly Vector3D[] s_polyP = new Vector3D[8];
        static readonly double[] s_polyA = new double[8];
        static readonly double[] s_polyB = new double[8];
        static readonly double[] s_polyD = new double[8];

        /// <summary>Keep a corner if it is under water.</summary>
        static void AddCorner(ref int n, bool wet, Vector3D p, double ta, double tb, double dep)
        {
            if (!wet || n >= 8) return;
            s_polyP[n] = p; s_polyA[n] = ta; s_polyB[n] = tb; s_polyD[n] = dep; n++;
        }

        /// <summary>Where an edge changes sign, insert the point at which the
        /// DEPTH FIELD crosses zero. That point is the waterline, and its depth
        /// is zero by construction -- so the sea reaches the shore transparent
        /// rather than ending on a hard edge.</summary>
        static void AddCross(ref int n, bool wa, bool wb, Vector3D pa, Vector3D pb,
                             double taA, double tbA, double taB, double tbB,
                             double depA, double depB)
        {
            if (wa == wb || n >= 8) return;
            double den = depA - depB;
            double u = Math.Abs(den) < 1e-12 ? 0.5 : depA / den;
            if (u < 0.0) u = 0.0; else if (u > 1.0) u = 1.0;
            s_polyP[n] = pa + (pb - pa) * u;
            s_polyA[n] = taA + (taB - taA) * u;
            s_polyB[n] = tbA + (tbB - tbA) * u;
            s_polyD[n] = 0.0;
            n++;
        }

        static double s_kdR, s_kdG, s_kdB;
        static double s_kdFor = double.NaN;      // the GreyKd these were built for
        static double s_kdScale, s_kdVert;

        /// <summary>Refresh the cached Kd trio if anything they depend on moved.
        /// Cheap enough to call once per Draw; the scan only happens on a real
        /// change.</summary>
        static void KdEnsure()
        {
            if (s_kdFor == GreyKd && s_kdScale == BoundScale
                && s_kdVert == BoundVertical) return;
            s_kdR = KdGame(RedNm);
            s_kdG = KdGame(GreenNm);
            s_kdB = KdGame(BlueNm);
            s_kdFor = GreyKd; s_kdScale = BoundScale; s_kdVert = BoundVertical;
        }

        // Representative wavelengths for the three channels we can actually draw.
        public const double RedNm = 610.0, GreenNm = 550.0, BlueNm = 450.0;

        /// <summary>Kept for the log line and for anything that wants one number:
        /// the 1% depth of the green channel, in game metres.</summary>
        public static double PhoticGameDepth
        { get { return WaterOptics.EuphoticDepth(KdGame(GreenNm)); } }

        /// <summary>The waterline q last computed for a registered body, kept
        /// because the definition is made before the planet entity exists.</summary>
        public static double SeaQFor = double.NaN;

        static MyPlanet s_planet;
        static Vector3D s_eyeLast;
        static Vector3D s_centre;
        static double s_seaR, s_minR, s_maxR;
        static bool s_bound;

        // Cached surface patch. Rebuilt when the camera moves far enough that the
        // old one no longer covers what it can see; redrawn every frame, because
        // billboards do not persist.
        //
        // WHY THIS IS A POLAR GRID AND NOT A SQUARE ONE. A triangle billboard
        // carries ONE colour -- there is no per-vertex colour on the overload the
        // engine exposes (checked in VRage.Game.dll: the only two AddTriangleBillboard
        // signatures take a single Vector4). So the ONLY thing that controls how
        // smooth the sea looks is how big a triangle is ON SCREEN. That makes the
        // tessellation a measurable quantity, not a taste.
        //
        // The old grid spaced cells as s = u^2 * span across a square patch. Its
        // angular size from an eye at height h is
        //
        //     a(u) = ds * h / (s^2 + h^2),   s = u^2*span,  ds = 2u*span*du
        //
        // which peaks at s = h/sqrt(3). At h = 66 m and span = 4760 m (the Strait
        // of Gibraltar shot) that is a cell 32 m wide at 38 m range subtending
        //
        //     0.372 rad = 21 degrees  ~= 440 px
        //
        // one flat colour. That is the grey wedge in the screenshots, and it is
        // arithmetic, not bad luck: a square grid cannot put constant angular
        // detail on a plane seen at a grazing angle.
        //
        // Constant angular size is what a polar grid gives for free. Space the
        // rings uniformly in DEPRESSION ANGLE phi (straight down is 90 deg, the
        // horizon is atan(h/span)) and the azimuths uniformly around, and every
        // cell subtends the same
        //
        //     (90 - phi_horizon) / R  vertically,   360 / M  horizontally
        //
        // no matter the altitude. At R = 64, M = 128 that is 1.4 x 2.8 degrees,
        // about 29 x 58 px at this FOV, against the old 440.
        // THE GRID WAS UNBALANCED, AND HALF THE RING RESOLUTION WAS WASTED.
        //
        // A cell's angular size is max(radial, arc). Rings are uniform in
        // depression angle, so the radial bound is (pi/2)/R; sectors divide the
        // full circle, so the arc bound is (2 pi)/M. At R=64, M=128 those were
        //
        //     radial  90/64  = 1.41 deg        arc  360/128 = 2.81 deg
        //
        // The arc was exactly TWICE the radial, so the sectors set the worst
        // cell and the extra rings bought nothing. Doubling M to 256 makes the
        // two bounds equal at 1.41 deg -- the patch gets twice as smooth in the
        // dimension that was actually limiting it, which is the only dimension
        // that was ever going to show.
        //
        // Cost: triangles go 16,384 -> 32,768 a frame, and a rebuild's terrain
        // queries 2,112 -> 4,224. Rebuilds are cached on camera movement, so
        // the query cost is occasional; the billboards are every frame.
        // *** RINGS WERE THE THING KEEPING THE SEA FLAT, AND IT IS ARITHMETIC, NOT TASTE. ***
        //
        // The geometric layout's footprint is a constant fraction of range,
        //     max(g - 1, 2*pi/M) * r,   g = (span/s1)^(1/rings)
        // and a wave survives while that footprint is under half its wavelength. At 64 rings the
        // RADIAL term was 12.4% of range against the arc's 2.45%, so rings -- not sectors -- were
        // the binding constraint, five times over. Measured at 7 m/s, eye 50 m: waves reached
        // 176 m. Tripling the rings drops the radial term below the arc and the reach becomes
        // sector-limited at about 20 wavelengths: 836 m. **4.75x, for 3x the vertices on a loop
        // that is now cone-culled first, which it never used to be.**
        //
        // 192 IS THE POINT WHERE RINGS STOP MATTERING. Past it the arc dominates and more rings
        // buy nothing at all, so this is not "more is better" -- it is the knee, and the next
        // lever is M. Tunable because the owner's machine is the budget: "A feature that kills
        // sim time is not a feature."
        // *** THE PATCH RESOLUTION. RAISED 2026-10-03 BECAUSE THE FACETS WERE JARRING,
        //     THEN CUT THE SAME DAY BECAUSE THE RAISE WAS 4x OVER THE ENGINE'S BILLBOARD
        //     CEILING AND MOST OF IT WAS NEVER DRAWN. Both steps are kept below: the first
        //     reasoning was sound about facets and blind to the cap, and that is the lesson. ***
        //
        // Owner, flying: "can we make the billboards for water smaller that way it isnt as
        // jarring". Measured first, because the obvious lever is the wrong one.
        //
        // A far cell's size on screen is max(radial ring width, azimuthal arc), and at 192x256
        // those were 256 m and 310 m at 1 km altitude -- BALANCED. So raising only one does almost
        // nothing: 192x512 halves the arc to 155 m and the cell barely moves, because the radial
        // ring is then the limit. R and M have to rise TOGETHER.
        //
        //   layout     drawn tris    facet at 1 km     at 100 m
        //   128x128       16,384     2.81 deg          2.81        <- NOW (see below)
        //   192x256       29,184     1.40 deg / 22 px  1.49 / 23
        //   256x512       78,336     0.87 deg / 13 px  1.12 / 17   <- was, and 4x over the cap
        //   320x640      122,880     0.70 deg / 11 px  0.90 / 14
        //
        // *** THE THREE ROWS BELOW 128x128 ARE HISTORY, NOT OPTIONS. *** Every one of them is
        // over the engine's 32,768-billboard frame budget, which was not known when they were
        // written and has since been measured (next block). "Drawn tris" was the number this
        // reasoning trusted: it is far below the grid size because the cone cull keeps roughly
        // 30% of sectors at a normal FOV. But the cull collapses when you look straight down,
        // and the BILLBOARD count -- not the triangle count -- is what the engine clamps. The
        // facet figures in those rows were therefore never delivered: the engine threw most of
        // those quads away. Do not read this table as a menu to climb back up.
        // *** R * M IS THE BILLBOARD COST OF A FRAME. ***
        // The grid is a FIXED R x M cells however far the patch reaches, and the
        // quad path submits ONE billboard per fully-wet cell. The bearing cull
        // cuts sectors -- but `WaterPatch.KeepHalfWidth` returns PI whenever
        // cos(pitch) is ~0, so LOOKING STRAIGHT DOWN (a jetpack hover, which is
        // the owner's normal way of moving) keeps every sector and the cull
        // contributes nothing. The worst case is therefore every wet cell in the
        // grid, and the ceiling it runs into is EngineBillboardCap = 32,768 for
        // the whole frame, shared with every other billboard in the game.
        //
        //     R x M =  192 x 256 =  49,152 cells  (1.5x the cap)
        //     R x M =  256 x 512 = 131,072 cells  (4.0x the cap)
        //
        // ---- MEASURED IN GAME, 2026-10-03, AND THE PAPER FIGURE WAS RIGHT ----
        // The counter below was deployed at 256 x 512 rather than guessing a new
        // resolution, and the running game answered:
        //
        //     water: peak 130,836 billboards/frame of 32,768 engine cap (399%)
        //            -- AT THE CAP, geometry IS being dropped
        //
        // 130,836 of 131,072 cells is 99.8% of the grid, read with the eye 634 m
        // BELOW the waterline, so the worst case is not "most of the grid is wet"
        // -- it is ALL of it. The wet fraction does nothing to save us. That
        // settles the open question: there is no margin hiding between the cell
        // count and the clamp, and the engine was discarding roughly three of
        // every four quads we built, silently, after we had already paid to build
        // them. It also means WATER WAS STARVING THE WHOLE GAME: the 32,768 is
        // shared, water filled it first, and every particle, thruster flame, HUD
        // marker and GPS icon queued behind it was competing for nothing.
        //
        // ---- WHAT R AND M ARE NOW, AND WHY THESE NUMBERS ----
        // Water gets HALF the frame's billboards and no more: 16,384. The other
        // half belongs to the rest of the game. Under that budget the best cell
        // shape is the one where the radial step and the azimuthal step are equal
        // (tools/facet.py searches it), and that lands on a square grid:
        //
        //     R x M = 128 x 128 = 16,384 cells  (50% of the cap)
        //
        // Facet angle, worst of radial and azimuthal, at the measured sea radius
        // of 60,682 m: 2.81 deg standing, 2.81 deg at a 100 m hover, 2.81 deg at
        // 2 km. It is azimuth-bound at every height, so the surface degrades
        // UNIFORMLY instead of falling apart at one altitude. That is 2 to 3x
        // coarser than 256 x 512 looked ON THE CELLS THAT ACTUALLY DREW -- but
        // 256 x 512 only ever drew a quarter of itself, in no predictable
        // pattern, so the comparison is against something that was never really
        // on screen.
        //
        // THIS IS THE FLOOR, NOT THE ANSWER. Fewer cells is the cheap way under
        // the cap; the right way is fewer BILLBOARDS PER CELL -- merging runs of
        // adjacent fully-wet cells in a ring into one quad, since MyBillboard's
        // Position0..3 are four arbitrary world points and need not be a cell.
        // A fully submerged frame is almost entirely full rings, so that merge is
        // worth far more than the 8x this cut buys, and it buys back the facet
        // angle instead of spending it. It goes BESIDE this path, behind a flag,
        // and it does not ship until the counter says what it actually saved.
        //
        // Do not move R or M on an estimate. Read the counter first -- that rule
        // is what produced the number above instead of another guess.
        const int R = 128;                      // rings, uniform in depression angle
        const int M = 128;                      // sectors, uniform in azimuth
        // THE DEPTH GRID IS DECOUPLED FROM THE RENDER GRID, and that is the whole reason the
        // render grid can move at all. Depth comes from GetClosestSurfacePointGlobal against the
        // real surface -- the expensive call in this file -- so the render mesh and the terrain
        // sampling are sized independently and always have been. Earlier settings of these two
        // strides (6 and 4 at 256 x 512; 2 and 2 before that) existed to hold the query count
        // near 4,000-5,500 while the render grid grew. The goal has not changed now that the
        // render grid has SHRUNK; only the arithmetic has.
        //
        // STRIDES CUT WITH THE GRID, ON PURPOSE, SO THE EXPENSIVE PART DOES NOT MOVE.
        // Each coarse entry is one GetClosestSurfacePointGlobal -- the costly call in this file.
        // At 256 x 512 with strides 6 and 4 that was RD x MD = 42 x 128 -> 43 * 128 = 5,504
        // queries. Cutting R by 2 and M by 4 without touching the strides would have dropped it
        // to 704 and quietly coarsened the bathymetry by 8x, which is a different change wearing
        // this one's clothes. Strides 3 and 1 hold RD x MD at exactly 42 x 128 -> 5,504 queries:
        // the terrain cost is UNCHANGED and only the billboard count moved.
        const int DStrideR = 3, DStrideM = 1;
        const int RD = R / DStrideR, MD = M / DStrideM;
        static Vector3D[,] s_grid = new Vector3D[R + 1, M];
        static double[,] s_depth = new double[R + 1, M];
        static bool[,] s_wet = new bool[R + 1, M];
        static double[,] s_coarse = new double[RD + 1, MD];

        // Per-cell offsets let lake surfaces follow their own basin levels while zero offsets
        // preserve the bound ocean surface exactly.
        static readonly double[,] s_coffset = new double[RD + 1, MD];
        static readonly double[,] s_level = new double[R + 1, M];

        /// <summary>Scratch for the level lookups, so 5,504 of them allocate nothing.</summary>
        static readonly int[] s_nb8 = new int[8];
        /// <summary>A SECOND scratch for `DepthAt`: the physics path and the draw path are both
        /// on the game thread, but they are not the same call stack, and one shared buffer
        /// between two callers is a bug waiting for a reentrancy that is easy to add later.</summary>
        static readonly int[] s_nb8b = new int[8];

        static int s_wetCells;
        public static int WetCells { get { return s_wetCells; } }
        // Tangent coordinates of each vertex in the patch basis, so the wave
        // phase is computed once per rebuild and not once per frame, and so the
        // DISPLACED geometry and the shaded normal use the same phase.
        static readonly double[,] s_ta = new double[R + 1, M];
        static readonly double[,] s_tb = new double[R + 1, M];
        // The wave height at each vertex, rebuilt every frame -- this is what
        // makes the surface actually rise and fall.
        static readonly double[,] s_wave = new double[R + 1, M];

        // GERSTNER NEEDS THE SURFACE TO MOVE SIDEWAYS. A vertex that only rises
        // and falls draws a sine, and a sine has no cusp and cannot overhang.
        // These are the tangent-plane displacements, in game metres along the
        // same e1/e2 the phases are measured in.
        static readonly double[,] s_gx = new double[R + 1, M];
        static readonly double[,] s_gy = new double[R + 1, M];

        // The sea bed's slope under each vertex, as a REAL rise over run. It is
        // half of the Iribarren number and therefore half of whether a wave
        // barrels or mushes, and it cannot be taken from the game-space depth
        // field directly: vertical is exaggerated, horizontal is not, so a game
        // slope is Vertical times the real one.
        static readonly double[,] s_slope = new double[R + 1, M];

        // ---- THE PER-VERTEX WAVE CACHE -------------------------------------
        // MEASURED 2026-09-27, and it is the reason moving the draw to the GPU
        // changed nothing: the cost was never in the draw.
        //
        // The old per-frame loop ran, FOR EVERY ONE OF THE 16,640 VERTICES:
        //     ShoalingCoefficient(WaveW[0], depth, g)            1 Newton solve
        //     per train x3:  WaveNumberAtDepth(w, depth, g)      1 Newton solve
        //                    ShoalingCoefficient(w, depth, g)    1 Newton solve
        //                    (which calls WaveNumberAtDepth AGAIN internally,
        //                     recomputing the k it had just been handed)
        // = 7 Newton solves per vertex, each up to six iterations of Math.Tanh,
        //   116,480 solves per frame, benchmarked at 2.68 ms -- SIXTEEN PER CENT
        //   OF THE WHOLE 60 fps BUDGET on one thread, before a single triangle
        //   is submitted, and paid identically by the billboard path and the
        //   instanced path because both call Lift().
        //
        // NONE OF THE SPATIAL PART DEPENDS ON TIME. kLoc, amplitude, breaking
        // cap, curl throw and `along*kLoc` are functions of the cached grid and
        // sea state. Cache sin/cos of that spatial phase here too. Each frame
        // computes sin/cos of the three shared time phases and combines them
        // with angle-addition identities. No wave, vertex or resolution is
        // removed; the same phase equation is evaluated with fewer trig calls.
        static readonly double[][,] s_kLoc = { new double[R + 1, M], new double[R + 1, M], new double[R + 1, M] };
        static readonly double[][,] s_ampC = { new double[R + 1, M], new double[R + 1, M], new double[R + 1, M] };
        // Spatial phase is fixed for the lifetime of a wave cache. Store its sine/cosine
        // once, then rotate by the frame's time phase instead of calling trig per vertex.
        static readonly double[][,] s_phaseSin = { new double[R + 1, M], new double[R + 1, M], new double[R + 1, M] };
        static readonly double[][,] s_phaseCos = { new double[R + 1, M], new double[R + 1, M], new double[R + 1, M] };
        static readonly double[,] s_curlQ = new double[R + 1, M];
        static bool s_waveCached;
        static readonly double[] s_ringGap = new double[R + 1];
        /// <summary>
        /// How many of the R rings are spent on the far field rather than on displaced water.
        /// A BUDGET: the wave grid gets `R - SkirtRings` rings to cover the reach where waves can
        /// actually be resolved, and the skirt carries the remainder to the horizon. 0 restores
        /// the layout that drew a flat plane, exactly, and is kept switchable for that reason.
        /// </summary>
        public static int SkirtRings = 8;
        /// <summary>The radius the displaced grid reached on the last build, metres. Reported by
        /// `/ps3 water`, because this is the number that decides whether there is a sea.</summary>
        public static double WaveReachM { get { return s_waveReachM; } }
        static double s_waveReachM;
        // RING RADIUS IN METRES, kept because SeaSheet plans its tiles in metres and the
        // rings are uniform in DEPRESSION ANGLE -- a constant index stride is a wildly
        // varying distance, so the sheet cannot be spaced without the real radii.
        static readonly double[] s_ringR = new double[R + 1];
        static Vector3D s_e1, s_e2;
        // Per-ring wave filtering: how much of each train the cell can carry,
        // and the highlight exponent that the rest of it becomes.
        static readonly double[] s_fade0 = new double[R];
        static readonly double[] s_fade1 = new double[R];
        static readonly double[] s_fade2 = new double[R];
        static readonly double[] s_specN = new double[R];
        static Vector3D s_builtAt;
        static double s_builtSpan;
        static double s_builtSeaR;
        static bool s_haveGrid;
        static double s_sampledAt;
        static bool s_sampled;

        // THE SEA'S MATERIAL. Was a readonly "Square"; it is now a lookup so
        // reflection can be switched and tuned live. PlanetWaterMaterial.Id returns
        // the stock "Square" whenever our reflective clone is off or failed to
        // register, so this cannot leave the sea without a material.
        static MyStringId Mat { get { return PlanetWaterMaterial.Id; } }

        /// <summary>
        /// THE SEA'S OWN MATERIAL AND THE SEA'S OWN COLOUR, EXPOSED.
        ///
        /// Owner, setting the order of work: *"After that is implemented we will be adding the
        /// same look and conventions to the ocean water and inland lakes in a way that makes the
        /// most sense for the types of bodies they are."*
        ///
        /// **The only way for a channel, a lake and an ocean to look like the same substance is
        /// for one function to decide it.** Two tint functions would be two sources of truth for
        /// one quantity, and this record's own rule says the second is always the stale one -- the
        /// depth gauge and the inline gravity fit were both exactly that. So `ChannelDraw` calls
        /// these rather than carrying its own, and whatever lakes are given later calls them too.
        /// Attenuation is per planet (`SeaTint` derives it from that world's chlorophyll and
        /// salinity), so sharing the function shares the PLANET's water, not Earth's.
        /// </summary>
        public static MyStringId WaterMaterial { get { return PlanetWaterMaterial.Id; } }

        /// <summary>The colour of this planet's water seen through `depthM` of it.</summary>
        public static Vector4 WaterTint(double depthM) { return Tint(depthM); }

        /// <summary>The blend the sea is submitted with, so every body of water batches alike.</summary>
        public static MyBillboard.BlendTypeEnum WaterBlend { get { return Blend; } }

        // WHICH TRANSPARENT PASS THE SEA IS DRAWN IN. Measured values from
        // VRage.Render: Standard = 0, AdditiveBottom = 1, AdditiveTop = 2,
        // LDR/SDR = 3, PostPP = 4. The sea has always used PostPP. Billboards.hlsl
        // is ONE shader for every blend type and its REFLECTIVE branch is
        // unconditional, so reflection SHOULD apply in PostPP -- but that has not
        // been seen in game, so it is switchable rather than assumed.
        // `/sol water blend standard` to compare.
        public static MyBillboard.BlendTypeEnum Blend = MyBillboard.BlendTypeEnum.PostPP;

        // ---- SOFT-PARTICLE QUADS ------------------------------------------------------------
        /// <summary>False restores the two-triangle path exactly as shipped. The standing rule:
        /// the flown path stays reachable until the new one has been seen working.</summary>
        public static bool SoftParticles = true;
        /// <summary>Softness in DEEP water, where there is nothing to fade against.</summary>
        public static double SoftScaleMin = 0.4;
        /// <summary>Softness at the shoreline, where the hard edge actually is.</summary>
        public static double SoftScaleMax = 6.0;

        // *** THE EFFECTIVE SOFTNESS, MEASURED AND REPORTED. ***
        // The Data/TransparentMaterials.sbc comment promised "the effective range is printed in
        // the log so it can never be invisible again" -- and that log line did not exist. The
        // promise was the whole point: this value hid a 10x error for a segment because
        // `MyBillboardData.SoftParticleDistanceScale` is the billboard's number MULTIPLIED by the
        // material's, and nothing on either side was ever printed. A comment claiming a
        // diagnostic exists is worse than no comment, because it stops you looking for one.
        //
        // These are what was ACTUALLY ASSIGNED over a frame, not a restatement of the two
        // constants above. A mod cannot read the transparent-material table back -- the API is
        // not whitelisted -- so the material multiplier cannot be logged from here; the band
        // below is the per-billboard half, and the sbc value is stated beside it.
        static float s_softLo = float.MaxValue, s_softHi = float.MinValue;
        static float s_softLoSaid, s_softHiSaid;
        static bool s_softSaid;

        /// <summary>
        /// Absolute move the soft-particle band must make before it says so again, and the cap on
        /// how many such lines one session may spend. See the note at the emit site: the 5%
        /// relative test alone made this line 52% of the log.
        /// </summary>
        public static float SoftSayAbs = 0.75f;
        public static int SoftMaxLines = 12;
        static int s_softLines;

        /// <summary>Lowest per-billboard soft-particle scale assigned last frame.</summary>
        public static float SoftObservedLo { get { return s_softLo == float.MaxValue ? 0f : s_softLo; } }
        /// <summary>Highest per-billboard soft-particle scale assigned last frame.</summary>
        public static float SoftObservedHi { get { return s_softHi == float.MinValue ? 0f : s_softHi; } }
        /// <summary>Depth, game metres, over which the fade narrows back to the deep value.</summary>
        public static double SoftFadeDepth = 60.0;
        /// <summary>Overall strength of the engine-side reflection on the surface.</summary>
        public static double SurfaceReflectivity = 0.55;

        /// <summary>
        /// One billboard per patch cell, allocated ONCE and rewritten every frame.
        ///
        /// Not a list of new objects: the probe measured `Plugin.Update` allocating 408.7 KB per
        /// tick, and 16,384 fresh billboards a frame is precisely that shape of mistake. Jakaria's
        /// mod caches a billboard per cell for the same reason.
        /// </summary>
        static MyBillboard[] s_pool;
        static readonly System.Collections.Generic.List<MyBillboard> s_batch =
            new System.Collections.Generic.List<MyBillboard>(R * M);
        static MyBillboard s_underwaterBillboard;
        static readonly System.Collections.Generic.List<MyBillboard> s_underwaterBatch =
            new System.Collections.Generic.List<MyBillboard>(1);
        /// <summary>The Fresnel of the last shaded cell, handed to the billboard's engine-side
        /// Reflectivity. Set inside Shade so the two cannot disagree.</summary>
        static double s_lastFresnel;

        static void EnsurePool()
        {
            if (s_pool != null) return;
            s_pool = new MyBillboard[(R + 1) * M];
            for (int i = 0; i < s_pool.Length; i++)
                s_pool[i] = new MyBillboard { CustomViewProjection = -1, UVSize = Vector2.One };
        }

        static MyBillboard PooledBillboard(int slot)
        {
            EnsurePool();
            if (slot >= s_pool.Length)
            {
                int old = s_pool.Length;
                int size = old;
                while (size <= slot) size *= 2;
                Array.Resize(ref s_pool, size);
                for (int i = old; i < size; i++)
                    s_pool[i] = new MyBillboard { CustomViewProjection = -1, UVSize = Vector2.One };
            }
            return s_pool[slot];
        }

        static void SetTriangleBillboard(MyBillboard bb, Vector3D a, Vector3D b, Vector3D c,
                                         Vector4 color, MyStringId material,
                                         MyBillboard.BlendTypeEnum blend, bool hdr,
                                         float reflectivity, float softScale)
        {
            // MyBillboard is a quad. Repeating the third vertex makes its second triangle
            // degenerate, leaving the same first triangle and the same standard UVs.
            bb.Position0 = a; bb.Position1 = b;
            bb.Position2 = c; bb.Position3 = c;
            bb.Color = color;
            bb.ColorIntensity = hdr ? 1f + s_lastSpec * SpecHdrGain : 1f;
            bb.Material = material;
            bb.BlendType = blend;
            bb.UVOffset = Vector2.Zero;
            bb.UVSize = Vector2.One;
            bb.CustomViewProjection = -1;
            bb.SoftParticleDistanceScale = softScale;
            bb.Reflectivity = reflectivity;
        }

        /// <summary>
        /// Whether an ocean is bound AND its planet is still alive. The port's version returned
        /// `s_bound` alone, which stays true after the planet closes -- so a selector could see
        /// "bound" and leave a dead ocean in place.
        /// </summary>
        public static bool Bound
        { get { return s_bound && s_planet != null && !s_planet.MarkedForClose; } }
        public static double SeaRadius { get { return s_seaR; } }

        /// <summary>
        /// The bound planet's centre, for anything that needs to turn a direction
        /// from Lakes into a world position. Added for LakeFinder: the catalogue
        /// stores DIRECTIONS (so the +/-180 seam cannot bite it) and a direction is
        /// not a place until it is multiplied by a radius and added to a centre.
        /// </summary>
        public static Vector3D Centre { get { return s_centre; } }

        /// <summary>The eye the last Draw used. The sim half runs at a different rate from the
        /// draw, so anything on the sim side that needs a viewpoint must take the drawn one
        /// rather than fetch its own -- two different eyes in one frame is how a reflection and
        /// a light end up disagreeing about where the player is.</summary>
        public static Vector3D LastEye { get { return s_eyeLast; } }

        /// <summary>The bound planet, or null. Checked through Bound, not raw.</summary>
        public static MyPlanet Planet { get { return Bound ? s_planet : null; } }

        /// <summary>
        /// Attach to a planet. seaQ is where the waterline sits in the band the
        /// heightmap was normalised from; the radius comes from the engine's own
        /// Minimum/MaximumRadius so it is the planet that was built, not the one
        /// that was requested.
        /// </summary>
        public static void Bind(MyPlanet p, double seaQ)
        {
            BindCore(p, seaQ, 0.0, false);
        }

        /// <summary>Bind with the terrain quantile already measured by Water.Track.</summary>
        public static void BindMeasured(MyPlanet p, double seaQ, double seaR)
        {
            BindCore(p, seaQ, seaR, true);
        }

        static void BindCore(MyPlanet p, double seaQ, double seaR, bool haveMeasuredSeaR)
        {
            if (p == null || double.IsNaN(seaQ) || seaQ <= 0.0 || seaQ >= 1.0)
            { s_bound = false; s_planet = null; return; }
            s_planet = p;
            s_centre = p.PositionComp.GetPosition() + p.PositionComp.LocalAABB.Center;
            s_minR = p.MinimumRadius;
            s_maxR = p.MaximumRadius;
            // ---- THE SEA LEVEL IS MEASURED OFF THE REAL SURFACE, NOT ASSUMED FROM HILL PARAMS ----
            //
            // Owner, seeing it in game: "you havent registered anything as a coastline, so the
            // water floods miles above the entire globe."
            //
            // This line was `s_minR + seaQ * (s_maxR - s_minR)` -- the sea placed at a fraction of
            // the planet's DECLARED hill band. That is only correct if the generated terrain
            // actually fills that band, and measured, IT DOES NOT: v3's Earth occupies h = 0.462
            // to 0.609, fifteen per cent of it, about 518 m of relief inside a 4,753 m band. Put
            // the sea at a fraction of the BAND and it lands hundreds of metres above the highest
            // ground there is, which is a drowned globe with no coast anywhere -- exactly what he
            // saw.
            //
            // A quantile of the band is not a quantile of the terrain. So ask the terrain.
            //
            // `seaQ` still means what it always meant -- the fraction of the surface that should
            // be under water, 0.533 for Earth against its measured 0.709 ocean -- but it is now
            // applied to the REAL distribution of ground radii, sampled from the planet the engine
            // actually built. That makes it independent of what MinimumRadius and MaximumRadius
            // turn out to mean, which is the assumption that broke.
            s_seaR = haveMeasuredSeaR && seaR > 0.0 && !double.IsNaN(seaR)
                   ? seaR : MeasuredSeaRadius(p, seaQ);
            s_bound = true;
            s_haveGrid = false;
            s_waveCached = false;
            // REGISTER THE REFLECTIVE MATERIAL HERE AND NOWHERE ELSE. This runs
            // on world load, before the first Draw, which is the one moment it
            // is safe to add a NEW key to the shared material dictionary the
            // render thread also reads. Later tuning only overwrites this key.
            PlanetWaterMaterial.Ensure();
            // AND BIND THE ECOSPHERE TO THE SAME PLANET, HERE, so the two cannot disagree
            // about which world they are describing. If it declines, `Ready` stays false and
            // every ecosphere-driven line below falls back to what it did before.
            try { s_climate = ClimateOf(p); }
            catch (Exception ee) { s_climate = null; s_log("water: climate did not bind -- " + ee.Message); }
            // AND START THE GLOBAL SEA MASK. It probes in the background over a few seconds
            // while the near-field patch carries the view exactly as before; nothing waits on
            // it. It is what will let the sea be seen from orbit, and what will let a
            // generated world measure its own land fraction.
            // The global sea mask is NOT ported: hopeless-sol probes its own heightmaps for it and
            // v3 generates terrain instead, so the near-field patch carries the whole view. Left as
            // a named seam rather than deleted, per the fallback rule.
            try { /* sea mask: not ported, see note */ }
            catch (Exception em) { s_log("water: sea mask did not start -- " + em.Message); }
            s_log("water: sea level q=" + seaQ.ToString("0.000000") + " -> radius "
                  + s_seaR.ToString("0") + " m (terrain " + s_minR.ToString("0")
                  + ".." + s_maxR.ToString("0") + "), photic depth "
                  + PhoticGameDepth.ToString("0.0") + " m (green 1%),"
                  + " red 1% at " + WaterOptics.EuphoticDepth(KdGame(RedNm)).ToString("0.00")
                  + " m, blue at " + WaterOptics.EuphoticDepth(KdGame(BlueNm)).ToString("0.0") + " m");
        }

        public static void Forget()
        {
            // FOG FIRST. Unbinding with the override still set leaves the world permanently
            // foggy, and the planet is about to go away so nothing else would ever clear it.
            FogOff();
            s_bound = false; s_planet = null; s_haveGrid = false; s_waveCached = false;
            // Emitters are WORLD-SPACE (uint.MaxValue), so they do not go away with the
            // planet they were thrown off. Dropping them here is what stops spray hanging in
            // empty space after the water stops tracking.
            SeaSpray.Forget();
            SeaSheet.Forget();
            // PORT 2026-10-03: the river drawing hook is removed with the rivers themselves.
        }

        /// <summary>Throw the cached polar grid away so the per-ring wave filter
        /// is rebuilt. Needed after WaterPatch.FadeOctaves changes, because the
        /// fades are baked into s_fade0/1/2 once per Build.</summary>
        public static void Rebuild() { s_haveGrid = false; s_waveCached = false; }

        /// <summary>
        /// Bind to whatever planet the player is at, once per world. Called every
        /// frame and cheap after the first success; a world with no planet, or a
        /// planet we never registered, simply stays unbound and draws nothing.
        /// </summary>
        /// <summary>
        /// Release a binding whose planet has gone. NOTHING ELSE.
        ///
        /// THIS USED TO INVENT AN OCEAN, and it is the single worst thing found in the port. On a
        /// stale binding it enumerated every entity and bound THE FIRST PLANET OUT OF A HASHSET --
        /// unordered, so not even the same planet twice -- at hopeless-sol's hardcoded
        /// `EarthSeaQ = 0.568609`, with NO eligibility check of any kind. That is an ocean on
        /// Mercury, at Earth's sea level, picked at random.
        ///
        /// Choosing is `Water.Select`'s job now: it knows which oceans exist, which are eligible,
        /// and where the camera is. If nothing is near, there is no sea -- which is correct, and is
        /// what "not every planet supports water" has to mean in the renderer as well as in the
        /// archetype.
        /// </summary>
        public static void Ensure()
        {
            if (!s_bound) return;
            if (s_planet == null || s_planet.MarkedForClose) Forget();
        }

        /// <summary>
        /// How far out the near-field sea is drawn, as a multiple of the planet's maximum radius.
        /// Was a bare 1.35 inside Draw; named because `Water.Select` must use the SAME reach to
        /// decide which oceans are candidates. Two different numbers there would mean a body
        /// selected as active but never drawn -- water that exists and cannot be seen.
        /// </summary>
        public const double DrawRadiusFactor = 1.35;

        /// <summary>The planet whose sea is bound, or null.</summary>
        public static MyPlanet BoundPlanet { get { return s_bound ? s_planet : null; } }

        /// <summary>
        /// *** THROW AWAY THE PICTURE, KEEP THE WATER. ***
        ///
        /// For a renderer that threw, `Forget()` is too big a hammer: it drops the binding and
        /// the planet, and `Buoyancy`, `DepthAt` and the fog all need those. The patch -- the
        /// vertex grid, the wave cache, the reflection -- is the part a draw fault is likely to
        /// have left in a bad state, and it is rebuilt from scratch on the next `Build`.
        ///
        /// So the retry drops the grid and nothing else. The player keeps floating while the
        /// renderer gets another go.
        /// </summary>
        public static void DropGrid()
        {
            s_haveGrid = false;
            s_waveCached = false;
        }

        /// <summary>
        /// The real gravity at a point, from the engine's own field rather than
        /// from our radius -- the definition's SurfaceGravity is Earth's 1.00 g
        /// and is NOT derived from the scaled radius, so asking the engine is
        /// the only way to get the number the physics is actually using.
        /// </summary>
        public static double GravityAt(Vector3D p)
        {
            try
            {
                // PORT 2026-10-03: the plugin called Sandbox.Game's gravity provider directly.
                // `MyAPIGateway.Physics.CalculateNaturalGravityAt` is the ModAPI route to the same
                // answer, so this no longer reaches into an assembly the whitelist may refuse.
                // Gravity is not decoration here: the wave height cap scales as 9.81/g, the spray
                // ballistics go as 1/g, and the Froude number has a sqrt(g) in it -- so a low-
                // gravity world genuinely gets a different sea, and getting this wrong would be
                // silent.
                float unused;
                Vector3 gv = MyAPIGateway.Physics.CalculateNaturalGravityAt(p, out unused);
                double m = gv.Length();
                if (m > 0.01) return m;
            }
            catch { }
            return 9.81;
        }

        /// <summary>Terrain radius under a point, from the engine's own surface.</summary>
        /// <summary>How many directions to sample when measuring a planet's own sea level.
        /// A few thousand is plenty for a quantile and costs one pass at bind.</summary>
        public static int SeaLevelSamples = 4096;

        /// <summary>
        /// The radius below which `fraction` of this planet's surface lies, measured by sampling
        /// the engine's own terrain in evenly spread directions.
        ///
        /// Fibonacci sphere rather than random: it covers the sphere evenly with no clumping, so
        /// a few thousand samples give a stable quantile instead of a noisy one, and the same
        /// planet always measures the same -- a sea level that moved between binds would be worse
        /// than one in the wrong place.
        /// </summary>
        /// <summary>Measure a planet's sea radius without binding it. Used by the registry so
        /// every eligible world is surveyed once at discovery, including ones already live.</summary>
        public static double MeasureSeaRadius(MyPlanet planet, Vector3D centre,
                                              double minR, double maxR, double fraction)
        {
            var kc = s_centre; var kmin = s_minR; var kmax = s_maxR;
            try { s_centre = centre; s_minR = minR; s_maxR = maxR;
                  return MeasuredSeaRadius(planet, fraction); }
            finally { s_centre = kc; s_minR = kmin; s_maxR = kmax; }
        }

        /// <summary>
        /// The catalogue seed behind a loaded planet, or 0. Same route as `ClimateOf`, so the
        /// sea, the instruments and the heightmap cannot disagree about which world this is.
        /// </summary>
        static ulong SeedOf(MyPlanet planet)
        {
            try
            {
                // PORT 2026-10-03: v3's body seed came out of its catalogue. Fathom derives a
                // STABLE one from the planet's storage name -- stable being the point, since an
                // EntityId is reassigned on every load and seeding from it would redraw the sea
                // every time the world opened.
                if (!EarthLike.Covers(planet)) return 0UL;
                return EarthLike.SeedOf(planet);
            }
            catch (Exception) { return 0UL; }
        }

        static double MeasuredSeaRadius(MyPlanet planet, double fraction)
        {
            // ---- A REAL WORLD HAS A DATUM, SO IT IS NOT MEASURED BY QUANTILE ----
            //
            // Owner, 2026-09-28: "fix the water level as that is the main thing I am working on."
            //
            // Everything below this block solves for a waterline by sorting ground radii and
            // taking a quantile, because a GENERATED world has no privileged height -- there is
            // nothing in the terrain that says "this is zero". **A measured DEM does.** Sea level
            // is real elevation 0, and `Heightmaps.TryExternalSeaHeight` turns the band the bake
            // recorded into its place in the normalised height, exactly.
            //
            // The radius then comes from the ENGINE'S OWN numbers -- MinimumRadius and
            // MaximumRadius are the ends of the normalised band as the planet was actually built,
            // so no sampling is needed and none of the quantile's assumptions are inherited.
            //
            // > **A QUANTILE IS WHAT YOU USE WHEN YOU HAVE NO DATUM; GIVEN ONE, USING IT ANYWAY
            // > THROWS THE MEASUREMENT AWAY.** On the real Earth the quantile puts 53.3% of the
            // > world under water against a true 70.9% -- continents in the right places and every
            // > coastline too generous.
            //
            // A generated world is untouched: no external heightmap, no DEM band, no change.
            // PORT 2026-10-03: the surveyed-DEM datum is REMOVED. It read the waterline off a real
            // elevation band -- sea level is elevation ZERO on a measured world, which is a datum
            // and strictly better than a quantile. THIS FRAME HAS NO SURVEYED BODIES, so there is
            // no datum to read and the quantile below is the honest answer: a generated world has
            // no privileged height and genuinely must solve for its own waterline.
            // The block's own note stays worth keeping: a quantile is what you use when you have NO
            // datum, and using it anyway when you have one throws the measurement away.

            try
            {
                int n = SeaLevelSamples < 256 ? 256 : SeaLevelSamples;
                var radii = new double[n];
                double ga = Math.PI * (3.0 - Math.Sqrt(5.0));      // golden angle
                int got = 0;
                for (int i = 0; i < n; i++)
                {
                    double y = 1.0 - (i + 0.5) * 2.0 / n;
                    double r = Math.Sqrt(Math.Max(0.0, 1.0 - y * y));
                    double th = ga * i;
                    var dir = new Vector3D(Math.Cos(th) * r, y, Math.Sin(th) * r);
                    Vector3D probe = s_centre + dir * s_maxR;
                    Vector3D surf = planet.GetClosestSurfacePointGlobal(ref probe);
                    double rad = (surf - s_centre).Length();
                    if (rad > 1.0) radii[got++] = rad;
                }
                if (got < 64) return s_minR + fraction * (s_maxR - s_minR);   // fall back
                Array.Sort(radii, 0, got);
                double f = fraction < 0.0 ? 0.0 : (fraction > 1.0 ? 1.0 : fraction);
                int idx = (int)(f * (got - 1));
                double sea = radii[idx];
                s_log("water: sea level MEASURED from " + got + " surface samples -> "
                      + sea.ToString("0") + " m; ground spans " + radii[0].ToString("0")
                      + ".." + radii[got - 1].ToString("0")
                      + " m (band " + s_minR.ToString("0") + ".." + s_maxR.ToString("0")
                      + "), so " + (f * 100.0).ToString("0") + "% of the surface is under it");
                return sea;
            }
            catch (Exception e)
            {
                s_log("water: could not measure sea level (" + e.Message + "), falling back to the"
                      + " hill band -- expect a drowned or dry world until this is looked at");
                return s_minR + fraction * (s_maxR - s_minR);
            }
        }

        /// <summary>
        /// *** THE LOCAL CALL, 5,504 TIMES A FRAME. ***
        ///
        /// This is the costly call in the file -- the coarse depth grid is RD x MD = 42 x 128 of
        /// them every time the grid is rebuilt -- and it was going the long way round. Read out
        /// of the IL rather than the names:
        ///
        ///   GetClosestSurfacePointGlobal(ref Vector3D)  ->  get_WorldMatrix, get_Translation,
        ///                                                   subtract, cast to Vector3,
        ///                                                   GetClosestSurfacePointLocal,
        ///                                                   add the centre back
        ///   GetClosestSurfacePointLocal(ref Vector3)    ->  Provider.Shape.ProjectToSurface
        ///
        /// So the Global pair fetches a MatrixD and does two Vector3D operations PER CALL, to
        /// hand the Local one a value we already have -- `s_centre` is cached and has been all
        /// along. Then this method subtracted the centre AGAIN to get a radius. Calling Local
        /// directly drops a matrix fetch and four vector operations from each of 5,504 calls,
        /// and the result is ALREADY centre-relative so the length is immediate.
        ///
        /// Local space means relative to the planet CENTRE -- established by reading what the
        /// Global overload subtracts, which is WorldMatrix.Translation and NOT
        /// PositionLeftBottomCorner, also a public member of the same class and the obvious wrong
        /// guess. Getting that backwards would put the whole bathymetry half a planet away with
        /// nothing throwing.
        ///
        /// FLOAT IS FINE HERE AND THAT IS WORTH STATING: the parameter is a Vector3, and at this
        /// planet's 60.7 km radius a float holds about 4 mm. The grid cell this feeds is 1,489 m.
        ///
        /// THE ZERO IS THE TRAP. Local returns Vector3D.Zero -- silently, no throw -- when the
        /// input fails Vector3.IsValid(). A zero radius reads as "ground at the planet's centre",
        /// which makes the depth here s_seaR: an ocean 60 km deep, one cell wide. So a zero is
        /// rejected and the Global path answers instead, which cannot produce one for a valid
        /// point. The counter says how often that happens, because a fallback nobody measures is
        /// a fallback that silently becomes the main path.
        /// </summary>
        public static int LocalSurfaceZeroes;

        public static double GroundRadius(Vector3D p)
        {
            Vector3 local = (Vector3)(p - s_centre);
            Vector3D s = s_planet.GetClosestSurfacePointLocal(ref local);
            double r = s.Length();
            if (r > 1.0) return r;
            LocalSurfaceZeroes++;
            Vector3D g = s_planet.GetClosestSurfacePointGlobal(ref p);
            return (g - s_centre).Length();
        }

        // ---- the surface -----------------------------------------------------

        /// <summary>
        /// How far the patch has to reach: the horizon from this altitude, which
        /// is geometry and not a guess. Above the water the horizon is
        /// sqrt((r+h)^2 - r^2) for the water sphere; underwater there is nothing
        /// to see past a few photic depths, so it collapses.
        /// </summary>
        /// <summary>
        /// WHAT THE PATCH ACTUALLY LOOKS LIKE FROM HERE, as numbers.
        ///
        /// Added because a compressed video frame cannot tell me whether the
        /// facets on the sea at low altitude are a COLOUR problem (neighbouring
        /// cells differing in depth, exposed by flat shading) or a GEOMETRY
        /// problem (cells too coarse in world metres near the horizon when the
        /// eye is nearly on the surface). Those have different fixes and
        /// guessing between them wastes a test.
        ///
        /// Reports the worst cell in world metres and in degrees, and the depth
        /// spread across the patch, so the next screenshot comes with a number.
        /// </summary>
        public static string[] PatchReport(Vector3D at)
        {
            var outp = new System.Collections.Generic.List<string>();
            if (!s_bound || s_planet == null) { outp.Add("water: not bound"); return outp.ToArray(); }
            double eyeR = (at - s_centre).Length();
            double h = eyeR - s_seaR;
            double span = Span(eyeR);
            outp.Add("patch: eye " + h.ToString("0.00") + " m above the sea, reach "
                     + span.ToString("0") + " m, " + R + " rings x " + M + " sectors");

            double worstWorld = 0.0, worstDeg = 0.0; int worstRing = -1;
            double prev = 0.0;
            for (int k = 0; k <= R; k++)
            {
                double sk = WaterPatch.RingDistanceGeometric(h, span, k, R);
                double radial = sk - prev;
                double arc = 2.0 * Math.PI * sk / M;
                double cell = Math.Max(radial, arc);
                // angular size of that cell as seen from the eye
                double deg = WaterPatch.RingAngle(Math.Max(0.01, h), span, k, R) * 180.0 / Math.PI;
                if (cell > worstWorld) { worstWorld = cell; worstRing = k; }
                if (deg > worstDeg) worstDeg = deg;
                if (k == 1 || k == R / 4 || k == R / 2 || k == R)
                    outp.Add("  ring " + k + ": " + sk.ToString("0.0") + " m out, cell "
                             + radial.ToString("0.00") + " m radial x " + arc.ToString("0.00") + " m arc");
                prev = sk;
            }
            outp.Add("  worst cell " + worstWorld.ToString("0.0") + " m across (ring "
                     + worstRing + "), worst angular " + worstDeg.ToString("0.00") + " deg");
            outp.Add("  radial:arc aspect " + WaterPatch.GeometricAspect(h, span, R, M).ToString("0.00")
                     + ":1  (uniform-in-angle gave 37:1 at the waterline)");

            if (s_haveGrid)
            {
                double dmin = double.MaxValue, dmax = 0.0, jump = 0.0;
                for (int k = 0; k <= R; k++)
                    for (int m = 0; m < M; m++)
                    {
                        double d = s_depth[k, m];
                        if (!s_wet[k, m]) continue;
                        if (d < dmin) dmin = d;
                        if (d > dmax) dmax = d;
                        if (k > 0 && s_wet[k - 1, m]) jump = Math.Max(jump, Math.Abs(d - s_depth[k - 1, m]));
                    }
                if (dmin <= dmax)
                {
                    outp.Add("  depth across the patch " + dmin.ToString("0.00") + ".."
                             + dmax.ToString("0.00") + " m, worst step between neighbours "
                             + jump.ToString("0.00") + " m");
                    double kg = KdGame(GreenNm);
                    outp.Add("  that step changes the green channel by "
                             + (1.0 - Math.Exp(-kg * 2.0 * jump)).ToString("0.000")
                             + " -- IF THIS IS LARGE THE FACETS ARE COLOUR, IF SMALL THEY ARE GEOMETRY");
                }
            }
            else outp.Add("  (no patch built yet -- look at the sea first)");

            outp.Add("  level source " + s_lvlSrc + " ("
                     + (s_lvlSrc == 0 ? "none" : s_lvlSrc == 1 ? "bound, lakes unsolved"
                        : s_lvlSrc == 2 ? "the lake under the camera"
                        : s_lvlSrc == 3 ? ("the nearest lake, " + s_lvlRings + " rings out")
                        : s_lvlSrc == 5 ? "the BASIN under the camera (own cell sampled dry)" : "?")
                     + "), bound radius " + s_seaR.ToString("0") + " m");
            outp.Add("  wet cells " + s_wetCells + " of " + ((R + 1) * M)
                     );
            return outp.ToArray();
        }

        // ================= TERRAIN REFLECTION, COMPUTED BY US =================
        //
        // Owner: *"It doesn't render the reflection of terrain that is over the water or the
        // player as they fly overhead"*.
        //
        // WHY THE ENGINE CANNOT DO THIS, established by reading its own shaders rather than
        // guessing. `Transparent/Billboards.hlsl` really does reflect, and the source really is
        // the SCENE -- `farFactor = -1` sends SampleIBL to SkyboxIBLCloseTex, which is
        // MyEnvironmentProbe.CloseCubemapFinal, and that probe runs a true forward pass with cull
        // queries, lights and depth. Terrain IS in it. But `Lighting/EnvAmbient.hlsli` has two
        // variants and the billboard one is the cheap one:
        //
        //     AmbientSpecular          -> sample * (f0 * env_brdf.x + env_brdf.y)   // meshes
        //     AmbientSpecularBillboard -> sample * f0                               // billboards
        //
        // The billboard variant DROPS THE ENVIRONMENT BRDF, and the call site passes
        // `f0 = 0.04f` as a literal. So the engine's reflection is 4% of the probe before our
        // own lerp applies, and `env_brdf.y` -- the term that makes real water go near-mirror at
        // grazing angles -- is not in that path at all. At our reflectivity the terrain reaches
        // about 2% of the pixel. No value we can set changes that: the 0.04 is in the shader.
        //
        // There is also NO PLANAR REFLECTION ANYWHERE IN SPACE ENGINEERS -- searched the whole
        // renderer for a class named Reflect, Mirror or Planar and there is none, for any
        // surface. And the camera-block route does not exist either: IMyCameraBlock's entire mod
        // surface is raycast and scan, with no view, surface or texture. A camera displays by
        // BECOMING the player's camera controller, replacing the main view; it never produces a
        // sampleable image, and capturing is the whole of what a reflection needs.
        //
        // SO WE COMPUTE IT. The one thing already paid for is a cached height field: `s_coarse`
        // holds `s_seaR - groundRadius` over RD x MD = 42 x 128 directions around the camera,
        // from 5,504 real surface queries a frame that are spent whether we use them for this or
        // not. We also already have the wave normal and the view vector per quad, so the
        // reflected ray is free. Marching that ray against that height field answers "does this
        // bit of water see land" with CORRECT PARALLAX, because it uses the real geometry rather
        // than a cubemap sampled at one point.
        //
        // The result replaces the hardcoded constant blue in Shade. That constant was the entire
        // reflection in our vertex colour; now it is the colour of whatever the ray reaches.
        public static bool TerrainReflection = true;

        /// <summary>
        /// How far a reflected ray looks for land. Beyond this it is sky.
        ///
        /// WAS 6,000 m AND THE REACH WAS THE WRONG PARAMETER. With a 6 km reach and geometric
        /// steps, consecutive samples near 1 km are ~800 m apart, and the harness caught the
        /// consequence: a ray cleared a 1 km wide, 200 m ridge by 37 m because it had no sample
        /// anywhere inside the ridge. It ENTERED AND LEFT between samples, which a crossing test
        /// cannot catch either -- both endpoints are legitimately above the ground.
        ///
        /// Raising the step count fixes that case and costs linearly. Shortening the reach fixes
        /// it AND saves the cost, and loses nothing visible: the aerial-perspective term fades a
        /// reflection as `(dist/reach)^2`, so at 6 km the reflected ridge was already ~100% sky.
        /// Two kilometres is where a reflection still reads as terrain.
        /// </summary>
        public static double ReflectReachM = 2000.0;

        /// <summary>Steps along the ray. Geometric, so near detail is fine and far is cheap.</summary>
        public static int ReflectSteps = 10;

        /// <summary>
        /// Rebuild the reflection field every Nth frame. What a reflection of terrain looks like
        /// changes with the camera, but not at 60 Hz: a ridge six kilometres away moves a
        /// fraction of a grid cell in three frames. The field is the same shape as the depth
        /// field, which is itself only rebuilt when the camera has moved, so holding a reflection
        /// for two extra frames is the cheaper half of an approximation this file already makes.
        /// 1 rebuilds every frame.
        /// </summary>
        public static int ReflectEveryFrames = 3;

        /// <summary>Milliseconds the last reflection fill took. Logged, so it can be judged.</summary>
        public static double ReflectFillMs;
        static int s_reflLogged;

        /// <summary>Below this Fresnel the reflection cannot be seen, so it is not computed.</summary>
        public static float ReflectMinFresnel = 0.06f;

        /// <summary>Reflected land colour at close range. Dark: a hillside is not a mirror.</summary>
        public static Vector3 ReflectLand = new Vector3(0.20f, 0.19f, 0.15f);

        /// <summary>Counters, because a feature that cannot be measured cannot be tuned.</summary>
        public static int ReflectTests, ReflectHits, ReflectSkipped;

        // Highest ground radius per SECTOR, rebuilt with the coarse grid. This is the early-out
        // that makes the march affordable: a reflected ray heading into an azimuth with no land
        // above the waterline at all cannot hit anything, and that is most of an open ocean.
        // One array read rejects it before any stepping.
        static readonly double[] s_sectorHigh = new double[MD];
        static double s_patchHighR;

        // THE REFLECTION IS COMPUTED ON THE COARSE GRID, NOT PER QUAD, AND THE GATE IS WHY.
        //
        // The first cut marched per quad from inside Shade. Measured on the harness with half
        // the patch as land: 126 ms for 16,384 quads. That is not a tuning problem, it is the
        // wrong place to do the work -- and the file already knew the answer, because the DEPTH
        // field solved the identical problem years earlier: sample RD x MD = 42 x 128 against
        // the real surface and bilinearly lift the rest. A reflection of distant terrain is
        // LOW FREQUENCY in exactly the same way a bathymetry is; what is high frequency is the
        // per-quad wave normal, and that still varies the STRENGTH through `fr` at full
        // resolution. So the march runs 5,376 times a frame at most instead of 16,384, which is
        // about a third of what the depth grid already costs, and Shade does two array reads.
        static readonly double[,] s_reflLand = new double[RD + 1, MD];   // 0 = sky, 1 = land
        static readonly double[,] s_reflFar  = new double[RD + 1, MD];   // 0..1 haze by distance
        static bool s_reflAny;

        // Shade asks for the same coarse-field interpolation for a given grid cell on each
        // frame. BuildReflection deliberately holds its result between refreshes, so retain the
        // exact double-precision result per cell until that field changes. This removes repeated
        // bilinear arithmetic from the hot draw path without changing a single colour value.
        static readonly double[,] s_reflCellLand = new double[R + 1, M];
        static readonly double[,] s_reflCellFar  = new double[R + 1, M];
        static readonly int[,] s_reflCellStamp   = new int[R + 1, M];
        static int s_reflGeneration = 1;

        static void AdvanceReflectionGeneration()
        {
            if (s_reflGeneration == int.MaxValue)
            {
                Array.Clear(s_reflCellStamp, 0, s_reflCellStamp.Length);
                s_reflGeneration = 1;
            }
            else s_reflGeneration++;
        }

        /// <summary>
        /// Fill the coarse reflection field for this frame's eye. Uses each cell's OWN radial as
        /// the normal rather than the waved one: the wave tilt changes which pixel of a distant
        /// ridge you see, not whether you see a ridge, and resolving that would need the
        /// per-quad march this exists to avoid.
        /// </summary>
        static int s_reflFrame;

        static void BuildReflection(Vector3D eye)
        {
            // Hold the previous field unless it is this field's turn. The very first call must
            // run, or the sea reflects stale zeroes for two frames at world load.
            if (ReflectEveryFrames > 1 && s_reflFrame > 0
                && (s_reflFrame % ReflectEveryFrames) != 0) { s_reflFrame++; return; }
            s_reflFrame++;
            var swr = System.Diagnostics.Stopwatch.StartNew();
            s_reflAny = false;
            if (!TerrainReflection || s_patchHighR <= s_seaR + 1.0)
            {
                for (int kd = 0; kd <= RD; kd++)
                    for (int md = 0; md < MD; md++) { s_reflLand[kd, md] = 0.0; s_reflFar[kd, md] = 1.0; }
                AdvanceReflectionGeneration();
                swr.Stop(); ReflectFillMs = swr.Elapsed.TotalMilliseconds;
                return;
            }
            for (int kd = 0; kd <= RD; kd++)
                for (int md = 0; md < MD; md++)
                {
                    Vector3D p = s_grid[Math.Min(kd * DStrideR, R), (md * DStrideM) % M];
                    Vector3D rel = p - s_centre;
                    double rl = rel.Length();
                    if (rl < 1.0) { s_reflLand[kd, md] = 0.0; s_reflFar[kd, md] = 1.0; continue; }
                    Vector3D nrm = rel / rl;
                    Vector3D v = p - eye;
                    double vl = v.Length();
                    if (vl < 1e-6) { s_reflLand[kd, md] = 0.0; s_reflFar[kd, md] = 1.0; continue; }
                    v /= vl;
                    double hitDist;
                    if (ReflectMarch(p, nrm, v, out hitDist))
                    {
                        s_reflLand[kd, md] = 1.0;
                        double far = MathHelper.Clamp(hitDist / Math.Max(1.0, ReflectReachM), 0.0, 1.0);
                        s_reflFar[kd, md] = far * far;      // haze thickens with distance
                        s_reflAny = true;
                    }
                    else { s_reflLand[kd, md] = 0.0; s_reflFar[kd, md] = 1.0; }
                }
            // Smooth it for the same reason the depth field is smoothed: one colour per quad
            // turns an unsmoothed binary field into visible panels. Azimuth wraps, the radial
            // ends do not. Smoothing a 0/1 mask is what turns it into a soft reflection edge.
            for (int pass = 0; pass < 2; pass++)
                for (int kd = 1; kd < RD; kd++)
                    for (int md = 0; md < MD; md++)
                    {
                        int mp = (md + MD - 1) % MD, mn = (md + 1) % MD;
                        s_reflLand[kd, md] = 0.5 * s_reflLand[kd, md] + 0.125 *
                            (s_reflLand[kd - 1, md] + s_reflLand[kd + 1, md]
                           + s_reflLand[kd, mp] + s_reflLand[kd, mn]);
                        s_reflFar[kd, md] = 0.5 * s_reflFar[kd, md] + 0.125 *
                            (s_reflFar[kd - 1, md] + s_reflFar[kd + 1, md]
                           + s_reflFar[kd, mp] + s_reflFar[kd, mn]);
                    }
            swr.Stop();
            ReflectFillMs = swr.Elapsed.TotalMilliseconds;
            AdvanceReflectionGeneration();
        }

        /// <summary>Bilinear read of the coarse reflection field at a render-grid cell.</summary>
        static void ReflectAt(int k, int m, out double land, out double far)
        {
            int kd = k / DStrideR; double kf = (k % DStrideR) / (double)DStrideR;
            if (kd > RD) { kd = RD; kf = 0.0; }
            int kd1 = Math.Min(kd + 1, RD);
            int md = (m / DStrideM) % MD; double mf = (m % DStrideM) / (double)DStrideM;
            int md1 = (md + 1) % MD;
            double l0 = s_reflLand[kd, md] + (s_reflLand[kd, md1] - s_reflLand[kd, md]) * mf;
            double l1 = s_reflLand[kd1, md] + (s_reflLand[kd1, md1] - s_reflLand[kd1, md]) * mf;
            land = l0 + (l1 - l0) * kf;
            double f0 = s_reflFar[kd, md] + (s_reflFar[kd, md1] - s_reflFar[kd, md]) * mf;
            double f1 = s_reflFar[kd1, md] + (s_reflFar[kd1, md1] - s_reflFar[kd1, md]) * mf;
            far = f0 + (f1 - f0) * kf;
        }

        static void ReflectAtCached(int k, int m, out double land, out double far)
        {
            if (k < 0) k = 0;
            else if (k > R) k = R;
            if (m < 0) m = 0;
            else if (m >= M) m %= M;
            if (s_reflCellStamp[k, m] != s_reflGeneration)
            {
                ReflectAt(k, m, out land, out far);
                s_reflCellLand[k, m] = land;
                s_reflCellFar[k, m] = far;
                s_reflCellStamp[k, m] = s_reflGeneration;
                return;
            }
            land = s_reflCellLand[k, m];
            far = s_reflCellFar[k, m];
        }

        static void BuildSectorHigh()
        {
            s_patchHighR = 0.0;
            for (int md = 0; md < MD; md++)
            {
                double hi = 0.0;
                for (int kd = 0; kd <= RD; kd++)
                {
                    double gr = s_seaR - s_coarse[kd, md];   // coarse is depth, so negative = land
                    if (gr > hi) hi = gr;
                }
                s_sectorHigh[md] = hi;
                if (hi > s_patchHighR) s_patchHighR = hi;
            }
        }

        /// <summary>
        /// The cached ground radius for an arbitrary direction, by inverting the ring layout.
        ///
        /// The grid is built as `dir = normalize(up*s_seaR + e1*sk[k]*cos(a) + e2*sk[k]*sin(a))`,
        /// so going the other way is: depression angle from the sub-point gives the arc distance,
        /// the ring table `s_ringR` (monotone) gives the fractional ring, and the tangent
        /// components give the azimuth. `up` is recovered as `cross(e1, e2)` -- e1 = up x seed and
        /// e2 = up x e1, so e1 x e2 = up, which the cone cull already relies on.
        /// </summary>
        /// <summary>`cross(e1, e2)`, cached. See the note in GroundRadiusCached.</summary>
        static Vector3D s_up;

        static bool GroundRadiusCached(Vector3D rel, out double groundR)
        {
            groundR = 0.0;
            double rl = rel.Length();
            if (rl < 1.0) return false;
            // *** THE CROSS PRODUCT USED TO BE HERE, AND IT WAS 77,000 CROSS PRODUCTS A FRAME. ***
            // `up = cross(e1, e2)` is constant for the whole patch, and recomputing it inside the
            // innermost function of the march was most of why the harness measured 39 ms. It is
            // now set once per Build, beside e1 and e2 so the three cannot disagree.
            Vector3D up = s_up;
            Vector3D dir = rel / rl;
            double cz = Vector3D.Dot(dir, up);
            if (cz <= 1e-9) return false;          // at or past 90 deg from the sub-point
            Vector3D t = dir - up * cz;
            double tl = t.Length();
            // SMALL ANGLE, ON PURPOSE. The patch reaches at most ~6.4 km on a 60.7 km radius, so
            // the depression angle never exceeds about 0.106 rad, where tan(x) ~= x to within
            // 0.4%. That is far inside the 1,489 m grid cell this feeds, and it removes an Atan2
            // from the innermost loop. The guard above is what makes it safe: without cz > 0 the
            // ratio is meaningless, and Atan2 was quietly covering for that.
            double arc = s_seaR * (tl / cz);
            if (arc < 0.0 || arc > s_ringR[R]) return false;      // outside the cached patch
            // invert the monotone ring table
            int lo = 0, hi = R;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (s_ringR[mid] <= arc) lo = mid; else hi = mid;
            }
            double span = s_ringR[hi] - s_ringR[lo];
            double kf = lo + (span > 1e-9 ? (arc - s_ringR[lo]) / span : 0.0);
            double az = tl > 1e-12
                      ? Math.Atan2(Vector3D.Dot(t, s_e2), Vector3D.Dot(t, s_e1)) : 0.0;
            if (az < 0.0) az += 2.0 * Math.PI;
            double mf = az / (2.0 * Math.PI) * M;

            double kdf = kf / DStrideR, mdf = mf / DStrideM;
            int kd0 = (int)kdf; if (kd0 < 0) kd0 = 0; if (kd0 > RD) kd0 = RD;
            int kd1 = kd0 < RD ? kd0 + 1 : RD;
            double kfr = kdf - kd0; if (kfr < 0.0) kfr = 0.0; else if (kfr > 1.0) kfr = 1.0;
            int md0 = (int)mdf; md0 = ((md0 % MD) + MD) % MD;
            int md1 = (md0 + 1) % MD;
            double mfr = mdf - Math.Floor(mdf);

            double d00 = s_coarse[kd0, md0], d01 = s_coarse[kd0, md1];
            double d10 = s_coarse[kd1, md0], d11 = s_coarse[kd1, md1];
            double d0 = d00 + (d01 - d00) * mfr, d1 = d10 + (d11 - d10) * mfr;
            groundR = s_seaR - (d0 + (d1 - d0) * kfr);
            return true;
        }

        /// <summary>
        /// March the reflected ray against the cached height field. Returns true on a land hit,
        /// with `dist` the metres travelled -- used for aerial perspective, because a reflection
        /// six kilometres away is not the same colour as one at fifty metres.
        ///
        /// Geometric stepping: the first step is short because that is where a near bank is, and
        /// the steps grow because far terrain subtends less and is already being read off a
        /// coarser part of the grid.
        /// </summary>
        static bool ReflectMarch(Vector3D p, Vector3D nrm, Vector3D view, out double dist)
        {
            dist = 0.0;
            ReflectTests++;
            // view points FROM the eye TO p (Shade's convention), so the incoming direction is
            // `view` and the reflected ray is view - 2(view.n)n.
            double vn = Vector3D.Dot(view, nrm);
            if (vn >= 0.0) { ReflectSkipped++; return false; }   // looking at the underside
            Vector3D refl = view - nrm * (2.0 * vn);
            Vector3D rel0 = p - s_centre;

            // Early-out on the sector: no land above the waterline in that azimuth, no hit.
            Vector3D end = p + refl * ReflectReachM;
            double eg;
            if (!GroundRadiusCached(end - s_centre, out eg))
            {
                // the ray leaves the cached patch; still worth a short march inside it
            }
            Vector3D upv = Vector3D.Cross(s_e1, s_e2);
            Vector3D ed = end - s_centre;
            double edl = ed.Length();
            if (edl > 1.0)
            {
                Vector3D d = ed / edl;
                double cz = Vector3D.Dot(d, upv);
                Vector3D tt = d - upv * cz;
                double az = tt.LengthSquared() > 1e-24
                          ? Math.Atan2(Vector3D.Dot(tt, s_e2), Vector3D.Dot(tt, s_e1)) : 0.0;
                if (az < 0.0) az += 2.0 * Math.PI;
                int md = (int)(az / (2.0 * Math.PI) * MD) % MD;
                if (s_sectorHigh[md] <= s_seaR + 1.0) { ReflectSkipped++; return false; }
            }

            // *** THE TEST IS ON THE SEGMENT, NOT THE SAMPLE, AND THE GATE IS WHY. ***
            //
            // The first version asked "is this sample inside the ground" at each step. With
            // fourteen geometric steps it found the harness ridge; with ten it did not, and the
            // per-quad hit count fell from 210 to 76. Nothing about the geometry had changed --
            // the ray had simply STEPPED OVER a 200 m ridge, because a reflected ray climbs as
            // it travels and two consecutive samples can straddle an obstacle with neither one
            // inside it. Point sampling a ray against a height field tunnels, and the coarser the
            // steps the more it tunnels.
            //
            // Tracking the SIGN of (ray radius - ground radius) and catching the crossing fixes
            // it for any step count, because a ray that starts above the ground and ends below it
            // has crossed it whatever happened in between. That turns ReflectSteps from a
            // CORRECTNESS parameter into a quality one, which is what it was always meant to be.
            // UNIFORM STEPS, SO THE GUARANTEE IS STATABLE: a step is ReflectReachM/steps
            // metres, and the march cannot skip a terrain feature wider than that. At the
            // defaults that is 2,000/10 = 200 m, against a coarse grid whose own cells are
            // ~150 m near the eye -- so the sampling is at the resolution of the data and no
            // finer, which is the most it can honestly claim. Geometric steps were the earlier
            // design and their whole problem was that the far steps outgrew the terrain.
            int steps = ReflectSteps < 2 ? 2 : ReflectSteps;
            double dt = ReflectReachM / steps;
            double t = dt, tPrev = 0.0;
            double prevGap = double.NaN;
            for (int i = 0; i < steps; i++)
            {
                Vector3D q = p + refl * t;
                Vector3D rel = q - s_centre;
                double gr;
                if (!GroundRadiusCached(rel, out gr)) break;      // left the cached patch
                // Only LAND counts. `gr > s_seaR` means ground standing above the waterline;
                // hitting the bed below the water is not a reflection, it is the bottom, and
                // the depth tint already accounts for it.
                if (gr > s_seaR)
                {
                    double gap = rel.Length() - gr;               // >0 above ground, <0 inside it
                    if (gap <= 0.0)
                    {
                        // Interpolate where the crossing happened, so a reflection of a ridge
                        // 1.7 km away is not reported at the sample that found it 3.3 km away.
                        dist = (!double.IsNaN(prevGap) && prevGap > 0.0 && prevGap - gap > 1e-9)
                             ? tPrev + (t - tPrev) * (prevGap / (prevGap - gap))
                             : t;
                        ReflectHits++;
                        return true;
                    }
                    prevGap = gap;
                }
                else prevGap = double.NaN;                        // over water: no surface to cross
                tPrev = t;
                t += dt;
            }
            return false;
        }

        static double Span(double eyeR)
        {
            double h = eyeR - s_seaR;
            // UNDERWATER THE PATCH IS A CEILING, and a ceiling has to reach the
            // edge of view or it hangs overhead as a visible rectangle -- which
            // is exactly what it did at 150 m under the Gulf of Mexico. The
            // surface subtends the whole sky from below, so the reach is set by
            // how far down we are, not by how far light gets.
            if (h <= 0.0) return MathHelper.Clamp(-h * 6.0, 400.0, s_seaR * 0.95);
            double d = Math.Sqrt(Math.Max(0.0, (eyeR * eyeR) - (s_seaR * s_seaR)));
            // THE CAP WAS 0.55 OF THE SEA RADIUS AND IT CUT THE WATER SHORT FROM ALTITUDE.
            // Measured on this planet (sea radius 60 km): the cap binds above about 6.5 km, where
            // the geometric reach is 33 km and still growing -- so from a jetpack climb the sea
            // ended in a circle well inside its own horizon. Raising it costs NOTHING: the patch
            // is a fixed R x M cells however far it reaches, so a wider span spreads the same
            // triangles rather than adding any. The real bound is the horizon term above, which is
            // self-limiting. (It said "192 x 256" when those were the constants; the cell count is
            // R * M and is stated in one place now -- see EngineBillboardCap.)
            return MathHelper.Clamp(d * 1.15, 400.0, s_seaR * 0.95);
        }

        static void Build(Vector3D eye)
        {
            long started = WaterPerformance.Begin();
            try { BuildInner(eye); }
            finally
            {
                double elapsed = WaterPerformance.ElapsedMs(started);
                WaterPerformance.RecordRebuild(elapsed);
            }
        }

        static void BuildInner(Vector3D eye)
        {
            double eyeR = (eye - s_centre).Length();
            // THE SUBMERGED VOLUME -- AND "SUBMERGED" IS NOT "BELOW THE SEA RADIUS".
            //
            // Owner: "remember we read coastlines and flood. we do not create a sphere. that would
            // flood inland caverns and is unwanteed."
            //
            // I had written `s_seaR - eyeR`, which is precisely the sphere test `Core/Hydro.cs`
            // exists to condemn: "Water Mod asks ONE question of a point: is it inside the water
            // sphere? ... Dig a cave under a continent and it floods too, because the rock above
            // it is irrelevant to a radius test." Deep passages mean that test would have
            // filled every inland cave below sea level with fog and left the player swimming in
            // dry rock.
            //
            // `DepthAt` asks the right question -- Hydro.IsWet: ABOVE the ground AND below the
            // water. A cave is under the ground, so it is dry by construction. A cave that
            // BREACHES the surface below the waterline still floods, which is a cenote and is
            // correct. Taking the mod's underwater LOOK does not mean taking its wetness test;
            // that is the one thing v3 already does better and it is not being given up.
            // *** THE FOG IS NOT SET HERE ANY MORE -- DrawInner owns it, every frame. ***
            // It used to be these three lines, and that made "am I underwater" a fact that only
            // got re-answered when the patch cache was rebuilt (>6% of span, ~55 m at the span
            // the owner was standing in). See the long note at the call site in DrawInner.
            // Leaving a copy here would recreate the two-writers fault this mod has already paid
            // for on GapW/DropH and on the depth gauge.
            if (eyeR < 1.0) return;
            Vector3D up = (eye - s_centre) / eyeR;

            // A tangent basis at the point under the camera. Any pair will do so
            // long as it is orthonormal; picking the world axis least parallel to
            // up keeps the cross product well conditioned near the poles.
            UpdateIce(eye);        // one value per patch, before any shading uses it
            UpdateWaterType(eye);  // 2026-11-06: the body's type (WaterTypes), once per patch, before Tint uses it

            Vector3D seed = Math.Abs(up.Y) < 0.9 ? Vector3D.Up : Vector3D.Right;
            Vector3D e1 = Vector3D.Normalize(Vector3D.Cross(up, seed));
            Vector3D e2 = Vector3D.Cross(up, e1);
            s_e1 = e1; s_e2 = e2; s_up = Vector3D.Cross(e1, e2);

            double span = Span(eyeR);
            double h = eyeR - s_seaR;

            // RING RADII FROM DEPRESSION ANGLE, not from a warped parameter.
            // The layout lives in Core.WaterPatch because its angular size is a
            // measured property -- tools/TessCheck.cs holds the bound and shows
            // what the old square grid did at the altitude of the screenshot
            // that was rejected.
            // *** THE GRID IS SPENT WHERE THE WAVES ARE, NOT WHERE THE HORIZON IS. ***
            //
            // Until 2026-09-30 every ring was spread geometrically from the camera to the
            // horizon, which made the cell footprint a large fraction of range and let `WaveFade`
            // delete the entire sea: measured on the owner's own footage, 0.000 m of amplitude
            // past 26 m standing in a breeze, and 0.000 m at EVERY ring from 884 m up, in a gale.
            // The ocean in that recording is a flat plane because the arithmetic made it one.
            //
            // Now the displaced rings cover `WaterPatch.WaveReachM` -- the radius at which this
            // layout's own footprint reaches half the peak wavelength, which is exactly where
            // `WaveFade` is centred -- and a short SKIRT carries the rest of the way to the
            // horizon. The skirt is undisplaced by construction rather than by a flag: its cells
            // are far larger than any wavelength, so the same filter zeroes it, which is the
            // honest answer for water that cannot be resolved. What the skirt still carries is
            // the SHADING -- the residual slope variance and the glitter path -- because that is
            // what a distant sea actually is.
            //
            // SkirtRings is a budget, not a look: those rings draw water and cost what any ring
            // costs. Setting it to 0 restores the pre-fix layout exactly.
            double waveReach = span;
            int ringsWave = R - SkirtRings;
            if (SkirtRings > 0 && ringsWave > 4)
            {
                double peakLam = WaveK[0] > 0.0 ? (2.0 * Math.PI / WaveK[0]) : 0.0;
                waveReach = WaterPatch.WaveReachM(h, span, ringsWave, M, peakLam);
            }
            else { ringsWave = R; waveReach = span; }
            s_waveReachM = waveReach;

            var sk = new double[R + 1];
            for (int k = 0; k <= ringsWave; k++)
                sk[k] = WaterPatch.RingDistanceGeometric(h, waveReach, k, ringsWave);
            // The skirt continues the SAME geometric law from the wave reach out to the horizon,
            // so there is no step in cell size at the join -- only a step in how much wave the
            // cell can hold, which the filter already handles smoothly.
            if (ringsWave < R)
            {
                double s1s = Math.Max(waveReach, 1.0);
                int ns = R - ringsWave;
                double gs = Math.Pow(Math.Max(span, s1s * 1.0001) / s1s, 1.0 / ns);
                for (int k = ringsWave + 1; k <= R; k++)
                    sk[k] = s1s * Math.Pow(gs, k - ringsWave);
                sk[R] = span;
            }
            // Depression of each ring from the eye: the angle below the horizontal at which its
            // ground distance sits under a height h. Under the surface (h <= 0) there is no floor
            // beneath the eye, and the cone cull keeps everything (see s_ringDep's use).
            for (int k = 0; k <= R; k++) s_ringDep[k] = h > 0.0 ? Math.Atan2(h, Math.Max(sk[k], 1e-3)) : -1.0;
            for (int k = 0; k <= R; k++)
                s_ringGap[k] = Math.Abs(sk[Math.Min(k + 1, R)] - sk[Math.Max(k - 1, 0)]) * 0.5
                               * (k == 0 || k == R ? 2.0 : 1.0);
            for (int k = 0; k <= R; k++) s_ringR[k] = sk[k];
            // The sheet's tiles are chosen HERE, not per frame: they are (ring, sector) pairs, and
            // the grid is already rebuilt around the eye, so grid-space tiles follow the camera
            // for free. All that is left per frame is one SetTranslation each.
            // *** THE SHEET MAY NOT REACH PAST THE WATER. *** Its own default reach was 240 m,
            // which on a calm day is eight times further out than the waves survive -- tiles
            // riding a flat plane, which is the whole complaint. It is clamped to the measured
            // wave reach so it can never decorate water that is not moving.
            if (SeaSheet.ReachM > waveReach) SeaSheet.ReachM = waveReach;
            SeaSheet.Plan(s_ringR, R, M);

            // THE FOOTPRINT OF EACH RING, which is what the wave trains get
            // filtered against. A cell is as wide as the gap to the next ring or
            // as the arc it covers, whichever is larger -- filtering against the
            // smaller one would leave the other direction aliasing.
            for (int k = 0; k < R; k++)
            {
                double radial = Math.Abs(sk[k + 1] - sk[k]);
                double arc = sk[k] * (2.0 * Math.PI / M);
                // *** RING 0 IS A DISC, NOT A RING, AND IT WAS FILTERED AS IF ITS
                // CELL WERE THE WHOLE INNER RADIUS. *** sk[0] is 0 and sk[1] is
                // s1, so ring 0's radial gap came out as the entire disc radius
                // while every other ring's gap is only about 8-12% of its own
                // radius -- the geometric progression cannot start at zero, and
                // nobody made the first step special. Measured 2026-09-27: the
                // innermost footprint was 8 to 12 TIMES the one just outside it,
                // at every altitude (0.561 m vs 0.069 m on foot; 54.2 m vs 4.5 m
                // at 200 m up). So the waves were killed in the disc under the
                // camera and restored at full strength one ring out: a 99.7%
                // amplitude step in a single ring at 50 m altitude, drawn as a
                // hard circle centred exactly on the player. Filtering the disc
                // at the LOCAL scale of the ring outside it removes that step
                // (99.7% -> 13.4% before the rolloff change, 3.3% after) and
                // costs nothing, because the disc is the nearest, smallest and
                // best-sampled cell on the grid -- it was never the one at risk
                // of aliasing.
                if (k == 0 && R > 2)
                {
                    radial = Math.Abs(sk[2] - sk[1]);
                    arc = sk[1] * (2.0 * Math.PI / M);
                }
                double foot = Math.Max(radial, arc);
                s_fade0[k] = WaterPatch.WaveFade(WaveK[0], foot);
                s_fade1[k] = WaterPatch.WaveFade(WaveK[1], foot);
                s_fade2[k] = WaterPatch.WaveFade(WaveK[2], foot);
                s_specN[k] = WaterPatch.PhongExponent(
                    WaterPatch.ResidualSlopeVariance(WaveA, WaveK, foot, SeaSlopeVariance));
            }

            var cosA = new double[M];
            var sinA = new double[M];
            for (int m = 0; m < M; m++)
            {
                double ang = 2.0 * Math.PI * m / M;
                cosA[m] = Math.Cos(ang); sinA[m] = Math.Sin(ang);
            }

            Vector3D subDir = up * s_seaR;
            for (int k = 0; k <= R; k++)
                for (int m = 0; m < M; m++)
                {
                    Vector3D dir = Vector3D.Normalize(subDir + e1 * (sk[k] * cosA[m])
                                                             + e2 * (sk[k] * sinA[m]));
                    Vector3D p = s_centre + dir * s_seaR;
                    s_grid[k, m] = p;
                    // Phase from the PLANET-RELATIVE position. The absolute one
                    // can be millions of metres from the world origin, which
                    // spends float precision on a constant offset that cancels.
                    Vector3D rel = p - s_centre;
                    s_ta[k, m] = Vector3D.Dot(rel, e1);
                    s_tb[k, m] = Vector3D.Dot(rel, e2);
                }

            // DEPTH ON THE HALF GRID. Every second ring and every second sector
            // is queried against the real surface; the rest is interpolated. The
            // sampling follows the rings, so it is dense in metres close to the
            // eye and coarse far away -- which is exactly where the error can be
            // afforded, because a far cell is a few pixels wide.
            for (int kd = 0; kd <= RD; kd++)
                for (int md = 0; md < MD; md++)
                {
                    Vector3D p = s_grid[Math.Min(kd * DStrideR, R), (md * DStrideM) % M];
                    s_coarse[kd, md] = s_seaR - GroundRadius(p);
                }

            // BOX-FILTER THE DEPTH BEFORE IT BECOMES COLOUR. A triangle
            // billboard carries ONE colour, so an unsmoothed depth field turns
            // the sea into visible panels wherever the bed steps. Smoothing the
            // depth (not the geometry) costs nothing and removes the banding.
            // Azimuth wraps; the radial ends do not.
            for (int pass = 0; pass < 2; pass++)
                for (int kd = 1; kd < RD; kd++)
                    for (int md = 0; md < MD; md++)
                    {
                        int mp = (md + MD - 1) % MD, mn = (md + 1) % MD;
                        s_coarse[kd, md] = 0.5 * s_coarse[kd, md] + 0.125 *
                            (s_coarse[kd - 1, md] + s_coarse[kd + 1, md]
                           + s_coarse[kd, mp] + s_coarse[kd, mn]);
                    }

            // *** THE SURFACE LEVEL, PER CELL. ***
            //
            // `Lakes` already measures a level for every basin separately. Until now the draw
            // path collapsed that to ONE number per frame -- whichever body the camera was over
            // -- on the argument that a lake is locally flat, which is true, and that you are in
            // one lake at a time, which is only true of the camera and not of the patch. Two
            // basins at different levels in the same view had to share a level, and
            // `UseLakeAt`'s own comment conceded the point: *"the only place one level is wrong
            // is where two basins at different levels meet"*. There is no reason to be wrong
            // there: the lookup is a grid index and eight neighbours, so 5,504 of them is noise
            // beside the 5,504 `GetClosestSurfacePointGlobal` this rebuild has already spent.
            //
            // Where `Lakes` has nothing -- which is most of the planet -- the frame's bound level
            // stands, so with the solver unfinished every cell reads `s_seaR` and this field is
            // the constant it replaced.
            bool lakesOn = Lakes.Ready;
            for (int kd = 0; kd <= RD; kd++)
                for (int md = 0; md < MD; md++)
                {
                    Vector3D p = s_grid[Math.Min(kd * DStrideR, R), (md * DStrideM) % M];
                    double off = 0.0;
                    if (lakesOn)
                    {
                        // Keep dry rim cells tied to the depression they belong to. The adjacent
                        // cell fallback is only for directions outside any basin assignment.
                        double got = Lakes.LevelForPhysics(p - s_centre);
                        if (double.IsNaN(got)) got = Lakes.LevelHere(p - s_centre, s_nb8);
                        if (!double.IsNaN(got) && got > 0.0) off = got - s_seaR;
                    }
                    s_coffset[kd, md] = off;
                }
            // The per-sector land ceiling, for the reflection march's early-out. Built here
            // because this is the moment s_coarse is final and before anything reads it.
            BuildSectorHigh();
            BuildReflection(eye);

            // Bilinear lift back to the render grid. The coastline comes out of
            // the interpolated field rather than the sampled one, so it is a
            // smooth curve through the terrain's own zero crossing instead of a
            // staircase of sample cells.
            s_wetCells = 0;
            for (int k = 0; k <= R; k++)
            {
                int kd = k / DStrideR; double kf = (k % DStrideR) / (double)DStrideR;
                if (kd > RD) { kd = RD; kf = 0.0; }
                int kd1 = Math.Min(kd + 1, RD);
                for (int m = 0; m < M; m++)
                {
                    int md = m / DStrideM; double mf = (m % DStrideM) / (double)DStrideM;
                    if (md >= MD) { md = MD - 1; mf = 0.0; }
                    int md1 = (md + 1) % MD;
                    double d00 = s_coarse[kd, md], d01 = s_coarse[kd, md1];
                    double d10 = s_coarse[kd1, md], d11 = s_coarse[kd1, md1];
                    double d = (d00 * (1 - mf) + d01 * mf) * (1 - kf)
                             + (d10 * (1 - mf) + d11 * mf) * kf;

                    // THE LEVEL IS LIFTED THE SAME WAY as the depth, so a basin edge comes out
                    // of the interpolated field as a curve rather than a staircase of sample
                    // cells -- the same reason the coastline is lifted rather than thresholded.
                    double o00 = s_coffset[kd, md], o01 = s_coffset[kd, md1];
                    double o10 = s_coffset[kd1, md], o11 = s_coffset[kd1, md1];
                    double off = (o00 * (1 - mf) + o01 * mf) * (1 - kf)
                               + (o10 * (1 - mf) + o11 * mf) * kf;
                    double lv = s_seaR + off;

                    // *** THE DEPTH IS NOT RE-DERIVED FROM THE GROUND RADIUS, AND THAT IS
                    //     MEASURED, NOT FUSSY. ***
                    // `depth = lv - (s_seaR - d)` is the same quantity algebraically and it is
                    // NOT the same number: both operands are around 60,000 m and the answer is
                    // around 100, so the subtraction throws away roughly eight bits of a figure
                    // that then drives the shoaling solver and the colour. The regression probe
                    // caught it immediately -- with no lakes it reported the
                    // depth differing in 16,093 of 16,512 cells, for a change that is supposed to
                    // be identical in that case. As an offset it is exact: `d + 0.0`.
                    double depth = d + off;
                    bool wet;

                    // Unit by construction: every grid point was placed at radius `s_seaR`.
                    Vector3D dir = (s_grid[k, m] - s_centre) / s_seaR;

                    if (depth > 0.0) wet = true;
                    else wet = false;

                    s_level[k, m] = lv;
                    s_depth[k, m] = depth;
                    s_wet[k, m] = wet;
                    if (wet) s_wetCells++;

                    // *** THE VERTEX SITS ON ITS OWN CELL'S LEVEL. THIS IS THE SPHERE COMING OUT. ***
                    // The tangent coordinates go with it, because the wave phase and the
                    // DISPLACED geometry have to be measured on the same point -- that pairing is
                    // why they are cached here in the first place.
                    //
                    // MOVED BY AN OFFSET, AND ONLY WHEN THERE IS ONE. `s_centre + dir * lv`
                    // rebuilds a 60 km vector to shift it by a hundred metres, and it is not the
                    // identity when `lv == s_seaR`: `dir` was obtained by dividing by `s_seaR`,
                    // and multiplying it back does not land on the same double. The probe put a
                    // figure on that too -- 11,770 of 16,512 vertices moved in a case where
                    // nothing should have. An offset is exact at zero, cheaper, and does not
                    // spend the precision of a planet radius on a lake.
                    if (off != 0.0)
                    {
                        Vector3D q = s_grid[k, m] + dir * off;
                        s_grid[k, m] = q;
                        Vector3D rel2 = q - s_centre;
                        s_ta[k, m] = Vector3D.Dot(rel2, e1);
                        s_tb[k, m] = Vector3D.Dot(rel2, e2);
                    }
                }
            }

            // THE BED'S SLOPE, IN REAL UNITS. Radial difference of the depth
            // field over the ring gap, divided by the vertical exaggeration --
            // because an in-game slope is exactly Vertical times the real one,
            // and Iribarren wants the real one.
            for (int k = 0; k <= R; k++)
            {
                double gap = s_ringGap[k] > 1e-6 ? s_ringGap[k] : 1e-6;
                int ka = Math.Max(k - 1, 0), kb = Math.Min(k + 1, R);
                for (int m = 0; m < M; m++)
                {
                    double dd = s_depth[kb, m] - s_depth[ka, m];
                    s_slope[k, m] = Math.Abs(dd / gap) / Math.Max(BoundVertical, 1e-6);
                }
            }

            s_builtAt = eye; s_builtSpan = span; s_builtSeaR = s_seaR; s_haveGrid = true;
            // THE GRID MOVED, SO EVERY CACHED DEPTH-DEPENDENT WAVE TERM IS STALE.
            s_waveCached = false;
        }

        /// <summary>
        /// SCHLICK'S APPROXIMATION TO THE FRESNEL TERM, which is why water looks
        /// like water. Straight down you see through it; at a grazing angle you
        /// see the sky in it, and the crossover is not a matter of taste:
        ///
        ///     R = R0 + (1 - R0)(1 - cos t)^5,   R0 = ((n1-n2)/(n1+n2))^2
        ///
        /// and for air against water (n = 1.000, 1.333) R0 is 0.0204. Without
        /// this the surface is a flat translucent sheet no matter where you
        /// stand, which is what the first version looked like.
        /// </summary>
        const double FresnelR0 = 0.0204;

        /// <summary>
        /// True when the camera is below the surface. Owner: "weird reflections underwater is
        /// another clue" -- and it was the right clue. `Shade` is handed the water-column DEPTH at
        /// a cell and never knew which SIDE of the surface the eye was on, so the sun-and-sky
        /// reflection was computed from the outward normal either way and painted onto the
        /// UNDERSIDE of the sea. From below you were seeing a sky reflection that cannot exist.
        ///
        /// Underneath, the physics is the opposite one: total internal reflection off the
        /// underside, which reflects the DARK water below rather than the bright sky above. Until
        /// that is built, the honest thing is to suppress the sky term rather than keep showing a
        /// reflection of something the eye cannot see.
        /// </summary>
        static bool EyeSubmerged(Vector3D eye)
        {
            // The wet test, not the radius test -- same reason as the fog. An eye in a dry inland
            // cavern below sea level is NOT underwater and must not get the underside shading.
            return s_bound && DepthAt(eye) > 0.0;
        }

        static double Fresnel(Vector3D eye, Vector3D at, Vector3D up)
        {
            Vector3D v = at - eye;
            double len = v.Length();
            if (len < 1e-6) return FresnelR0;
            double cos = Math.Abs(Vector3D.Dot(v / len, up));
            double t = 1.0 - MathHelper.Clamp(cos, 0.0, 1.0);
            double t2 = t * t;
            return FresnelR0 + (1.0 - FresnelR0) * t2 * t2 * t;
        }

        /// <summary>
        /// WHY THE FIRST VERSION DID NOT LOOK LIKE WATER.
        ///
        /// It was a flat translucent sheet, and it was a flat translucent sheet
        /// for three reasons, none of them subtle:
        ///
        ///   NO LIGHT AT ALL. Every vertex was handed Vector3.Forward as its
        ///   normal -- a constant, and a meaningless one -- and a billboard is
        ///   unlit, so nothing on the surface ever responded to the sun. Water
        ///   is not a colour, it is a MIRROR: what the eye reads as water is the
        ///   sun and sky reflecting off it. Without a normal there is no
        ///   reflection to compute.
        ///
        ///   NO WAVES. Even with a normal, one flat plane gives one flat
        ///   highlight. The sparkle on real water is a million small slopes each
        ///   catching the sun at a slightly different angle.
        ///
        ///   THE FRESNEL TERM WENT TO GREY. Blending toward a pale desaturated
        ///   sky meant that at eye level -- where the Fresnel fraction is near 1
        ///   -- the whole surface became uniform grey. That is exactly what the
        ///   screenshots showed.
        ///
        /// So the normal is now real and perturbed by two wave trains, the sun
        /// comes from MySector.DirectionToSunNormalized, and the specular term
        /// is Blinn-Phong against it. The Fresnel term is computed against the
        /// PERTURBED normal, which is what turns a uniform sheet into texture.
        /// </summary>
        /// <summary>
        /// Which way the sun is, for the specular term. ONE LINE, because the sun now has its own
        /// module -- see Sun.cs, which carries the whitelist decode, the measured sign convention
        /// and the fallback chain.
        ///
        /// WITHDRAWN 2026-10-03, and it was wrong twice over. This comment used to read "THERE IS
        /// NO ModAPI SUN DIRECTION AT ALL" and called the provider call UNTESTED. Both claims came
        /// from searching for `IMy*` members naming the sun -- and the sun is not exposed on an
        /// interface at all, so that search could not have found it however wide the pattern went.
        /// THE SAME SHAPE OF MISTAKE AS THE HELMET SEARCH: an absence is only evidence when the
        /// search could have located the thing. The right question was not "which IMy member" but
        /// "what does the whitelist actually allow", and the whitelist is a readable object in the
        /// game's own binary. Decoded: `Sandbox.Game` is an allowed ModApi namespace, which covers
        /// `MyVisualScriptLogicProvider` whole, and the call's body is a two-instruction read of
        /// the live `MySunProperties.SunDirectionNormalized` -- the renderer's own field, the
        /// skybox sun itself. It was never a risk; I had simply looked in the wrong place.
        /// </summary>
        static Vector3D SunDir()
        {
            return Sun.Direction();
        }

        /// <summary>
        /// A CLOCK THAT CANNOT SILENTLY STOP.
        ///
        /// This used to be MySession.Static.ElapsedGameTime.TotalSeconds inside
        /// a try/catch that returned 0.0 on failure -- and 0.0 is a perfectly
        /// plausible-looking time, so the sea simply never moved and nothing
        /// said so. Found by photographing the same view six seconds apart and
        /// getting the same wave crests in the same places: the displacement was
        /// working, the phase was frozen.
        ///
        /// A Stopwatch cannot throw, cannot be paused by a session state, and is
        /// monotonic. The failure that hid here was not the game clock being
        /// unavailable; it was a catch block inventing a number.
        /// </summary>
        static readonly System.Diagnostics.Stopwatch s_clock =
            System.Diagnostics.Stopwatch.StartNew();

        static double Seconds() { return s_clock.Elapsed.TotalSeconds; }

        /// <summary>The same clock the sea's waves run on, so a river's flow and the sea's swell
        /// cannot drift out of step with each other.</summary>
        public static double WaterSeconds() { return s_clock.Elapsed.TotalSeconds; }

        /// <summary>
        /// THE WAVE TRAINS, AND NOW THEY HAVE HEIGHT.
        ///
        /// Until this build the sea was a perfectly smooth sphere and the waves
        /// existed only as slopes handed to the lighting. It shaded like water
        /// and it never rose or fell, which is exactly what it looked like.
        ///
        /// The chain is now one-way and has no free constant in it. The wind
        /// gives Pierson and Moskowitz a significant height, H = 0.21 U^2/g, and
        /// H = 4 sqrt(m0) is the DEFINITION of significant height, so the
        /// surface's elevation variance is m0 = (H/4)^2. The three trains take
        /// shares of that variance from the PM spectrum evaluated at their own
        /// wavelengths -- so alpha cancels and nothing is fitted -- and a
        /// sinusoid of amplitude A has variance A^2/2, which fixes each
        /// amplitude in metres. Its SLOPE is then A*k, not a separate number.
        ///
        /// Two consequences worth noting, both of which fall out rather than
        /// being arranged. The drawn slope variance comes out near 0.006
        /// whatever the wind, because the gravity-wave range is self-similar;
        /// Cox and Munk's total grows with wind because of the capillary
        /// roughness underneath it, and the difference is what widens the
        /// glitter path. And the longest train is the tallest but by far the
        /// gentlest -- a 357 m swell 2.4 m high is a slope of 0.04.
        ///
        /// Speeds are not chosen either: deep-water gravity waves obey
        /// omega = sqrt(g k), so the short trains outrun the long ones.
        /// </summary>
        static readonly double[] WaveK = new double[3];     // rad/m
        static readonly double[] WaveAmp = new double[3];   // metres, the real height
        static readonly double[] WaveA = new double[3];     // slope = amp * k
        static readonly double[] WaveW = new double[3];     // rad/s

        /// <summary>Pierson-Moskowitz ELEVATION spectral density at a
        /// wavelength, up to constants -- only the ratio is used.</summary>
        static double PmWeight(double lambda, double wind, double g)
        {
            if (lambda <= 0.0 || wind <= 0.01) return 0.0;
            double k = 2.0 * Math.PI / lambda;
            double w = Math.Sqrt(g * k);
            double x = g / (wind * w);
            double x2 = x * x;
            double s = Math.Exp(-0.74 * x2 * x2) / (w * w * w * w * w);
            return s * w;                     // density times a band width ~ omega
        }

        /// <summary>Rebuild the trains for the sea as it stands.</summary>
        static void Waves(double g)
        {
            double wind = Sea.WindMs;
            double peak = Sea.PeakWavelengthM;
            double hs = Sea.SignificantHeightM;
            // A dead calm still has capillary roughness and the renderer still
            // needs three finite trains, so fall back to a small short chop
            // rather than to a division by zero.
            if (!(peak > 1.0)) { peak = 20.0; hs = Math.Max(hs, 0.05); }
            double[] lam = { peak, peak * 0.5, peak * 0.25 };

            double[] wgt = new double[3]; double tot = 0.0;
            for (int i = 0; i < 3; i++) { wgt[i] = PmWeight(lam[i], wind, g); tot += wgt[i]; }
            if (!(tot > 0.0)) { wgt[0] = 0.54; wgt[1] = 0.35; wgt[2] = 0.11; tot = 1.0; }

            double m0 = SeaState.ElevationVariance(hs);
            for (int i = 0; i < 3; i++)
            {
                WaveK[i] = 2.0 * Math.PI / lam[i];
                WaveAmp[i] = SeaState.TrainAmplitude(m0, wgt[i] / tot);
                WaveA[i] = WaveAmp[i] * WaveK[i];
                WaveW[i] = WaterPatch.WaveOmega(WaveK[i], g);
            }
        }

        /// <summary>The sea's whole mean square slope, as the weather leaves it:
        /// Cox and Munk for the wind, plus what the rain adds. The drawn trains
        /// carry about a fifth of it and the rest is roughness no cell resolves,
        /// which lives in the highlight and is what makes the glitter path.</summary>
        public static double SeaSlopeVariance
        { get { return Sea.SlopeVariance; } }

        /// <summary>One exposure for every roughness: the lobe of a TYPICAL sea
        /// -- Cox and Munk's Beaufort 3, less the fifth the trains draw -- is the
        /// one made to just saturate. A calmer sea would be brighter than white
        /// and clips, which is what a specular highlight does on a display that
        /// cannot hold it.</summary>
        static readonly double s_specGain = WaterPatch.SpecularGain(
            WaterPatch.PhongExponent(0.8 * WaterPatch.CoxMunkSlopeVariance(5.0)));

        /// <summary>
        /// A wave-perturbed surface normal, box-filtered to the cell that will
        /// carry it. The amplitudes are SLOPES, not heights: the geometry stays
        /// flat and only the shading moves. fade[] is sinc(kL/2) per train, so a
        /// train the cell cannot resolve contributes nothing instead of aliasing
        /// into a chequerboard -- see Core.WaterPatch.
        /// </summary>
        static Vector3D WaveNormal(double a, double b, Vector3D up, Vector3D e1, Vector3D e2,
                                   double t, double f0, double f1, double f2)
        {
            double w0 = Math.Cos(a * WaveK[0] + t * WaveW[0]) * WaveA[0] * f0;
            double w1 = Math.Cos(b * WaveK[1] + t * WaveW[1]) * WaveA[1] * f1;
            double w2 = Math.Cos((a * 0.78 + b * 0.63) * WaveK[2] - t * WaveW[2]) * WaveA[2] * f2;
            return Vector3D.Normalize(up
                + e1 * (w0 + w2 * 0.78)
                + e2 * (w1 + w2 * 0.63));
        }

        /// <summary>
        /// COLOUR FROM HUE, OPACITY FROM ATTENUATION -- and the difference
        /// matters enormously at this scale.
        ///
        /// The first cut multiplied the whole colour by exp(-Kd*2d). That is
        /// right for the light SCATTERED BACK out of deep water and wrong for
        /// shallow water, where most of what you see is the SEA BED THROUGH the
        /// water, which the engine draws underneath us. So shallow cells went
        /// dark instead of going clear, and because the new coefficient is
        /// 2.307 per game metre against the old model's 0.0616 -- measured,
        /// **37.5x more sensitive to depth** -- every small depth difference
        /// between neighbouring patch cells turned into a large colour
        /// difference. Flat-shaded triangles then showed it as facets.
        ///
        /// Split the two jobs:
        ///   HUE     what SURVIVES, normalised, so the water keeps its colour
        ///           instead of collapsing to black as soon as it is deep.
        ///   OPACITY how much of the view is water rather than what is behind
        ///           it. This is what should carry depth, and an alpha step
        ///           between neighbours reads far more gently than a colour one.
        /// </summary>
        static Vector4 Tint(double depth)
        {
            double d = Math.Max(0.0, depth) * 2.0;        // down, and back to the eye
            double r = Math.Exp(-s_kdR * d);
            double g = Math.Exp(-s_kdG * d);
            double b = Math.Exp(-s_kdB * d);
            double m = Math.Max(r, Math.Max(g, b));       // blue, always

            float cr, cg, cb;
            if (m <= 1e-9)
            {   // Past every attenuation length there is no hue left to
                // normalise; deep water is very dark blue, not black.
                cr = 0.004f; cg = 0.030f; cb = 0.075f;
            }
            else
            {
                const float bright = 0.34f;
                cr = (float)(r / m) * bright;
                cg = (float)(g / m) * bright;
                cb = (float)(b / m) * bright;
            }
            // 2026-11-06: green and brown water wear their Forel-Ule hue (WaterTypes); the blue types keep this spectrum's.
            if (WaterTypes.Enabled && (WaterTypes.OddLiquid || WaterTypes.HasOwnHue(WaterTypes.Here)))
            {
                Vector3 h = WaterTypes.OddLiquid ? WaterTypes.LiquidHue(WaterTypes.LiquidHere) : WaterTypes.Hue(WaterTypes.Here);
                float mm = Math.Max(cr, Math.Max(cg, cb));
                cr = h.X * mm; cg = h.Y * mm; cb = h.Z * mm;
            }

            // Opacity carries the depth. Anchored on green, which is the middle
            // of what the eye weights most.
            double opacity = 1.0 - Math.Exp(-s_kdG * d);
            float alpha = (float)MathHelper.Clamp(0.42 + 0.53 * opacity, 0.42, 0.95);

            // ---- FOAM, AND WHY IT LANDS EXACTLY ON THE HARD EDGE ----
            //
            // Owner, 2026-09-28: "we need to find a way to add sea foam to the hard edges. that
            // would help finish waves and hide the hard edges against the shoreline."
            //
            // THE HARD EDGE IS THE ALPHA FLOOR ABOVE. At the waterline `d` is 0, so `opacity` is
            // 0 and alpha lands on its 0.42 floor -- water that is 42% opaque meeting dry ground
            // that is not water at all. That step is the edge, and no amount of softening the
            // GEOMETRY reaches it, because it is in the colour.
            //
            // Foam fixes it at the cause rather than hiding it. `SeaState.SurfFoam` is driven by
            // BreakProgress = H / (gamma·d), which DIVERGES as depth goes to zero -- so the swash
            // is fully white by construction, with no special case for the waterline and no edge
            // left to disguise. The whitest part of the sea is exactly where the seam used to be.
            //
            // Whitecaps ride on top of it from the wind, so a storm froths the open water too.
            // `Foam = false` restores the old flat edge.
            if (Foam)
            {
                // THE SHORE'S OWN FOAM SCALE. Sand and gravel are where surf runs up a slope
                // and the foam piles and holds; a sheer rock face throws the wave back out
                // instead, and an ice front is not making foam at all. SeaBed reads which it is
                // from the voxel material. 1.0 until the first sample lands, so this is never
                // worse than the single global constant it replaces.
                double f = SeaState.Foam(Sea.WindMs, Sea.SignificantHeightM, d) * FoamStrength
                         * (SeaBed.Ready ? SeaBed.FoamScale : 1.0);
                if (f > 0.0)
                {
                    if (f > 1.0) f = 1.0;
                    float ff = (float)f;
                    cr += (FoamWhite - cr) * ff;
                    cg += (FoamWhite - cg) * ff;
                    cb += (FoamWhite - cb) * ff;
                    // Foam is not transparent: it is bubbles, and you cannot see the bottom
                    // through breaking water. This is what closes the step at the shoreline.
                    alpha += (FoamAlpha - alpha) * ff;
                }
            }

            // AND IF IT IS FROZEN, IT STOPS BEING WATER. Brightness is the measured ice
            // albedo, not a chosen white; the faint blue cast is what is left of the
            // attenuation, so thick ice still reads as sea ice rather than as snow. Alpha
            // goes opaque because sea ice is not something you see the bottom through.
            if (s_ice > 0.0)
            {
                float f = (float)s_ice;
                float ia = (float)(IceAtClimateLine ? SeaIceVisibleAlbedo : EnergyBalance.IceAlbedo);
                cr = cr + (ia * 0.93f - cr) * f;
                cg = cg + (ia * 0.97f - cg) * f;
                cb = cb + (ia * 1.00f - cb) * f;
                alpha = alpha + (0.985f - alpha) * f;
            }
            return new Vector4(cr, cg, cb, alpha);
        }

        /// <summary>
        /// THE VIEW FROM UNDER THE SURFACE, which did not exist at all before.
        ///
        /// Standing in the water, everything reaching the eye has travelled
        /// through it, so the whole view is multiplied by the same exponential.
        /// One camera-facing quad carries that: its colour is the surface light
        /// attenuated by the eye's own depth, and its opacity is how much of the
        /// view has been replaced by scattered water. Deep enough and it is
        /// simply black, which is what deep water is.
        /// </summary>
        // ============================================================================================
        //  UNDERWATER IS THE ENGINE'S FOG, NOT A SHEET IN FRONT OF THE CAMERA
        // ============================================================================================
        //
        // Owner: "I want the water mods solutions for underwater but with our moving surface."
        //
        // Read out of Jakaria's Water Mod (technique only -- no code copied; it is third-party with
        // no licence). Its underwater view is not drawn at all. It sets the engine's weather fog:
        // density rising with depth, colour lerped toward black with depth and with night. The
        // whole submerged look is volumetric fog the renderer already has.
        //
        // WHY THAT IS THE FIX AND A QUAD NEVER COULD BE. This port drew a full-screen billboard
        // 0.30 m from the camera at up to 0.96 alpha, and the owner found what that costs:
        // "flashlights dont work at all underwater". They worked; nothing could be SEEN through a
        // 96%-opaque sheet standing in front of every light in the world.
        //
        // Real water darkens with DISTANCE THROUGH IT, so a torch still lights what is close. A
        // constant-alpha sheet has no distance in it: it dims the near and the far by exactly the
        // same amount, so no light source can ever win against it. Engine fog is per-pixel and
        // distance-based, which is the property the sheet was missing.
        //
        // THE SURFACE IS OURS AND STAYS OURS. The wave cache, the patch, the Fresnel and the
        // Blinn-Phong glint above water are untouched -- this replaces the submerged VOLUME only.
        public static bool UseEngineFog = true;

        /// <summary>The old sheet, kept switchable and OFF. Nothing is deleted; the fallback rule
        /// says the path that has been flown stays reachable.</summary>
        public static bool UseUnderwaterSheet = false;

        /// <summary>Ceiling on the sheet, if it is ever switched back on.</summary>
        public static double MaxUnderwaterOpacity = 0.62;

        /// <summary>Fog density at the waterline, before depth deepens it.</summary>
        public static double FogDensityAtSurface = 0.012;
        /// <summary>How much density is added per photic depth travelled down.</summary>
        public static double FogDensityPerPhotic = 0.055;
        /// <summary>Depth, in game metres, over which the fog colour fades to black.</summary>
        public static double FogBlackoutDepthM = 400.0;

        /// <summary>Trace of the sky term left on the underside. Not zero -- the underside is lit
        /// by the scattered column, it is just not a mirror.</summary>
        public static double SubmergedFresnel = 0.12;
        /// <summary>Which depth's tint the underside wears, in photic depths.</summary>
        public static double UnderColourDepth = 0.55;
        /// <summary>Brightness of that underside colour.</summary>
        public static float UnderColourGain = 0.85f;

        static bool s_fogOn;
        static int  s_fogThrew, s_fogNoWeather, s_fogSaid;

        /// <summary>
        /// Did the fog actually get applied, and if not, why. Readable from the instruments so
        /// "the underwater look is missing" becomes a reading rather than a guess.
        /// </summary>
        public static long FogCalls, FogApplied;
        public static double FogLastDensity, FogLastDepth;
        public static string FogWhyNot = "not called yet";
        public static string FogReport
        {
            get
            {
                return "fog calls=" + FogCalls + " applied=" + FogApplied
                     + " lastDepth=" + FogLastDepth.ToString("0.0") + "m"
                     + " lastDensity=" + FogLastDensity.ToString("0.000")
                     + (FogWhyNot == null ? " OK" : "  WHY NOT: " + FogWhyNot)
                     + (WaterTypes.Enabled ? "  water " + WaterTypes.Describe(WaterTypes.Here) + " -- " + WaterTypes.Why : "  water types off");
            }
        }
        static float? s_fogDensityWas, s_fogMultWas;
        static Vector3? s_fogColourWas;

        /// <summary>
        /// Drive the engine fog from the eye's depth. Called every Draw.
        ///
        /// RESTORING IS NOT OPTIONAL. These are global overrides: leave them set and the player's
        /// whole world stays underwater-foggy after he surfaces, after the planet unloads, and
        /// after the session ends. Every exit from this file goes through `FogOff`.
        /// </summary>
        static void FogOn(double eyeDepth)
        {
            if (!UseEngineFog) { FogWhyNot = "UseEngineFog is false"; return; }
            FogCalls++;
            try
            {
                var w = MyAPIGateway.Session != null ? MyAPIGateway.Session.WeatherEffects : null;
                if (w == null)
                {
                    // *** THIS WAS A SILENT RETURN. ***
                    // Owner: "the only part of fathom that worked was the surface." The fog IS
                    // the underwater look -- there is no sheet in front of the camera, by design
                    // -- so if this path quietly does nothing the player gets a water surface and
                    // clear air beneath it, and nothing anywhere says why.
                    FogWhyNot = "Session.WeatherEffects is null";
                    if (s_fogNoWeather++ == 0) FathomLog.Line("fog: NOT APPLIED -- " + FogWhyNot, true);
                    return;
                }

                if (!s_fogOn)
                {
                    // Remember what the world had, once, so it can be given back exactly.
                    s_fogDensityWas = w.FogDensityOverride;
                    s_fogColourWas = w.FogColorOverride;
                    s_fogMultWas = w.FogMultiplierOverride;
                    s_fogOn = true;
                }

                double photic = Math.Max(1.0, PhoticGameDepth);
                double density = FogDensityAtSurface + FogDensityPerPhotic * (eyeDepth / photic);
                if (density > 0.45) density = 0.45;
                Vector3 oddCol = Vector3.Zero;
                if (WaterTypes.Enabled && WaterTypes.OddLiquid)
                {
                    // 2026-11-06: methane and the bloom use Hopeless Waters' own fog (WaterTypes.LiquidFog = Worlds/LiquidFog.Plain)
                    float fd; WaterTypes.LiquidFog(WaterTypes.LiquidHere, eyeDepth, out oddCol, out fd); density = fd;
                }

                // The colour is the water's own tint at one photic depth, going to black as the
                // column above thickens -- the same reason the sea floor is dark, arrived at from
                // the optics this file already computes rather than from a painted constant.
                Vector4 t = Tint(photic);
                Vector3 col;
                if (WaterTypes.Enabled && WaterTypes.OddLiquid) col = oddCol;
                else if (WaterTypes.Enabled)
                {
                    // 2026-11-06: the light falls as THIS water's Kd says, never under the floor -- dark water, never black
                    // (WaterTypes header). Was a straight line to black over FogBlackoutDepthM, kept below for UseWaterTypes off.
                    col = WaterTypes.FogColour(WaterTypes.Here, new Vector3(t.X, t.Y, t.Z), eyeDepth, BoundScale / Math.Max(BoundVertical, 1e-6));
                }
                else
                {
                    double k = MathHelper.Clamp(eyeDepth / Math.Max(1.0, FogBlackoutDepthM), 0.0, 1.0);
                    col = new Vector3((float)(t.X * (1.0 - k)), (float)(t.Y * (1.0 - k)), (float)(t.Z * (1.0 - k)));
                }

                w.FogDensityOverride = (float)density;
                w.FogColorOverride = col;
                w.FogMultiplierOverride = 1.0f;

                FogApplied++;
                FogLastDensity = density;
                FogLastDepth = eyeDepth;
                FogWhyNot = null;
                if (s_fogSaid == 0)
                {
                    s_fogSaid = 1;
                    FathomLog.Line("fog: ENGAGED at eye depth " + eyeDepth.ToString("0.0")
                                 + " m, density " + density.ToString("0.000")
                                 + ", colour " + col.X.ToString("0.00") + "/"
                                 + col.Y.ToString("0.00") + "/" + col.Z.ToString("0.00")
                                 + (WaterTypes.Enabled ? ", " + WaterTypes.Describe(WaterTypes.Here) + ", light left " + WaterTypes.LightAt(WaterTypes.Here, eyeDepth, BoundScale / Math.Max(BoundVertical, 1e-6)).ToString("0.000") : ", types off"), true);
                }
            }
            catch (Exception e)
            {
                // *** `catch (Exception) { }` -- IT SWALLOWED EVERYTHING AND SAID NOTHING. ***
                // The project already has the rule in writing from Buoyancy.cs: log ToString(),
                // never Message alone, and NEVER nothing. An empty catch on the one call that
                // produces the entire underwater look is how "only the surface worked" stayed
                // undiagnosed.
                FogWhyNot = e.ToString();
                if (s_fogThrew++ < 3) FathomLog.Line("fog: THREW -- " + e.ToString(), true);
            }
        }

        /// <summary>
        /// LAYER -1 FOR A RIVER: the same fog the sea uses, at a stated depth.
        ///
        /// A channel has no sea radius to measure depth from, so it supplies its own. Everything
        /// else -- density curve, the tint at one photic depth, the blackout ramp -- is the sea's,
        /// because a river and the ocean on one planet are the same substance and one function
        /// decides what looking through it is like.
        ///
        /// **And the fog is the mechanism rather than a full-screen sheet**, which is what makes a
        /// torch work underwater: fog is per-pixel and distance-based, so it dims the far bank and
        /// leaves what is close to you lit. The quad this file still carries for the sea dims both
        /// equally, and this record already names that the wrong mechanism.
        /// </summary>
        public static void FogForDepth(double depthM)
        {
            if (!(depthM > 0.0)) return;
            FogOn(depthM);
        }

        /// <summary>Give the world its fog back. Idempotent, and called from every exit.</summary>
        public static void FogOff()
        {
            if (!s_fogOn) return;
            s_fogOn = false;
            try
            {
                var w = MyAPIGateway.Session != null ? MyAPIGateway.Session.WeatherEffects : null;
                if (w == null) return;
                w.FogDensityOverride = s_fogDensityWas;
                w.FogColorOverride = s_fogColourWas;
                w.FogMultiplierOverride = s_fogMultWas;
            }
            catch (Exception) { }
            s_fogDensityWas = null; s_fogColourWas = null; s_fogMultWas = null;
        }

        static void DrawUnderwater(Vector3D eye, double eyeDepth)
        {
            if (eyeDepth <= 0.0) return;
            if (!UseUnderwaterSheet) return;      // the fog does this now; see UseEngineFog
            var cam = MyAPIGateway.Session != null ? MyAPIGateway.Session.Camera : null;
            if (cam == null) return;
            MatrixD w = cam.WorldMatrix;
            Vector3D f = w.Forward, up = w.Up, rt = w.Right;

            double d = eyeDepth;
            float r = (float)Math.Exp(-s_kdR * d);
            float g = (float)Math.Exp(-s_kdG * d);
            float b = (float)Math.Exp(-s_kdB * d);

            // HOW MUCH OF THE VIEW IS WATER -- AND IT WAS BLINDING EVERYTHING.
            //
            // Owner, seeing it in game: "flashlights dont work at all underwater unless the
            // player is moving." They work; you cannot SEE them. This quad is drawn 0.30 m in
            // front of the camera and its opacity ran to 0.96, so 96% of every pixel was flat
            // water colour and the 4% left carried the entire lit scene. A torch beam lands on
            // geometry BEHIND this sheet, so no light source of any kind could brighten the view.
            //
            // Physically the old number was not even wrong -- real water at 150 m is dark. But a
            // full-screen constant-alpha sheet is not how water looks dark: real water gets dark
            // with DISTANCE THROUGH IT, so a torch still lights what is close. A flat quad has no
            // distance in it at all, so it darkens the near and the far by the same amount and a
            // light can never win.
            //
            // So the sheet is capped well below opaque and carries the far field only. What it
            // gives up in "deep water is black" it returns as a scene you can light -- which is
            // the thing a player actually does down there.
            double opacity = 1.0 - Math.Exp(-d / Math.Max(0.5, PhoticGameDepth * 0.30));
            if (opacity > MaxUnderwaterOpacity) opacity = MaxUnderwaterOpacity;
            if (opacity < 0.02) return;
            var col = new Vector4(r * 0.30f, g * 0.34f, b * 0.40f,
                                  (float)MathHelper.Clamp(opacity, 0.0, MaxUnderwaterOpacity));

            const double near = 0.30, half = 0.55;
            Vector3D o = eye + f * near;
            Vector3D a = o + up * half - rt * half;
            Vector3D c2 = o + up * half + rt * half;
            Vector3D c3 = o - up * half + rt * half;
            Vector3D c4 = o - up * half - rt * half;
            try
            {
                if (s_underwaterBillboard == null)
                    s_underwaterBillboard = new MyBillboard { CustomViewProjection = -1, UVSize = Vector2.One };
                var bb = s_underwaterBillboard;
                bb.Position0 = a; bb.Position1 = c2;
                bb.Position2 = c3; bb.Position3 = c4;
                bb.Color = col;
                bb.ColorIntensity = 1f;
                bb.Material = Mat;
                bb.BlendType = Blend;
                bb.UVOffset = Vector2.Zero;
                bb.UVSize = Vector2.One;
                bb.SoftParticleDistanceScale = 0f;
                bb.Reflectivity = 0f;
                s_underwaterBatch.Clear();
                s_underwaterBatch.Add(bb);
                MyTransparentGeometry.AddBillboards(s_underwaterBatch, false);
                s_bb++;
            }
            catch { }
        }

        /// <summary>
        /// The colour of one triangle, shaded at its CENTROID. The centroid and
        /// not a corner: a corner is shared with the neighbouring triangle on the
        /// other side of the edge, so shading there makes the two sides of every
        /// edge disagree by the full cell-to-cell step. Shading at the centre
        /// halves the visible discontinuity for nothing.
        ///
        /// ring is the patch ring the triangle came from, and it is what carries
        /// the cell's footprint: the wave trains are box-filtered to it and the
        /// highlight is widened by exactly the slope variance that filtering
        /// removed, so a cell that cannot resolve a wave shows its glitter
        /// instead of its aliasing.
        /// </summary>
        // `sector` joins `ring` so the reflection field can be read at this cell. Both are
        // passed rather than smuggled through a static: there are four call sites and a static
        // that one of them forgets to set is a bug that only shows on one code path.
        static Vector4 Shade(Vector3D p, double ta, double tb, double depth,
                             Vector3D eye, Vector3D sun, double time, int ring, int sector)
        {
            Vector4 col = Tint(depth);

            // THE SAME PHASE THE GEOMETRY WAS DISPLACED WITH. ta/tb are the
            // vertex's coordinates in the PATCH basis, carried from Build, so
            // the lit bumps and the risen ones are the same bumps -- recomputing
            // them here from a per-cell basis made the light disagree with the
            // shape it was lighting.
            Vector3D cellUp = Vector3D.Normalize(p - s_centre);
            Vector3D nrm = WaveNormal(ta, tb, cellUp, s_e1, s_e2, time,
                                      s_fade0[ring], s_fade1[ring], s_fade2[ring]);

            Vector3D view = p - eye;
            double vlen = view.Length();
            if (vlen < 1e-6) return col;
            view /= vlen;

            // Fresnel against the WAVED normal, which is where the texture comes
            // from: a flat plane gives one flat number.
            double cosv = Math.Abs(Vector3D.Dot(view, nrm));
            double ft = 1.0 - MathHelper.Clamp(cosv, 0.0, 1.0);
            double ft2 = ft * ft;
            float fr = (float)(FresnelR0 + (1.0 - FresnelR0) * ft2 * ft2 * ft);
            // HANDED TO THE BILLBOARD, not just baked into the colour. Jakaria's mod sets
            // `MyBillboard.Reflectivity = Material.Reflectivity * max(fresnel, 0.1)` -- an
            // engine-side property the renderer uses for real reflection, which is a different
            // thing from tinting the vertex brighter. Recorded here so the quad path can read the
            // same number this cell was shaded with rather than recomputing it.
            s_lastFresnel = Math.Max(fr, 0.1f) * SurfaceReflectivity;

            // Blinn-Phong against the real sun. This is the glint, and it is the
            // single thing that makes a surface read as water. The exponent is
            // the ring's, not a constant: near the eye it is a pinpoint, far away
            // it is the broad glitter path the sub-cell slopes really make.
            double lit = Vector3D.Dot(cellUp, sun);
            float spec = 0.0f;
            if (lit > -0.15)
            {
                Vector3D half = Vector3D.Normalize(sun - view);
                double sd = Vector3D.Dot(nrm, half);
                if (sd > 0.0)
                    spec = (float)(WaterPatch.SpecularLobe(sd, s_specN[ring], s_specGain)
                                   * MathHelper.Clamp(lit + 0.15, 0.0, 1.0));
            }

            // ICE IS NOT A MIRROR, AND THIS IS WHERE THAT HAS TO BE SAID. Fresnel and the
            // Blinn-Phong glint are what make a surface read as WATER -- a specular lobe off
            // a smooth dielectric. Sea ice scatters instead of reflecting, so leaving the
            // glint on would produce bright white water rather than ice. Both are scaled
            // down by the frozen fraction, and `wet` is 1 when open so the line below is
            // byte-for-byte the old one on liquid sea.
            float wet = (float)(1.0 - s_ice);
            fr *= wet;
            spec *= wet;

            // AND NOTHING ABOVE THE SURFACE REFLECTS ONTO AN EYE BELOW IT.
            //
            // Owner: "weird reflections underwater is another clue." It was the right clue and
            // this is where it lands. Everything computed above -- the Fresnel fraction against
            // the sky, and the Blinn-Phong glint off the sun -- describes light arriving from
            // ABOVE the water and bouncing to an eye also above it. Seen from beneath, both are
            // reflections of things the eye cannot see, painted onto the underside of the sea.
            //
            // From below the real effect is total internal reflection off the underside, which
            // mirrors the DARK water below rather than the bright sky above, and it is strongest
            // at grazing angles rather than at the horizon. That is a different model and it is
            // not built. Suppressing the sky terms is the honest interim: an unlit underside is
            // wrong by omission, a sky glint down there is wrong by invention.
            // ---- SEEN FROM BELOW: THE MOD'S TREATMENT, ON OUR MOVING SURFACE ----
            //
            // Owner's clue: "weird reflections underwater". Both terms above describe light coming
            // from ABOVE the water and bouncing to an eye also above it -- a sky reflection and a
            // sun glint painted onto the UNDERSIDE of the sea, reflections of things the eye
            // cannot see.
            //
            // Jakaria's mod handles exactly this and does it in two moves: when the camera is
            // below the surface it swaps to a dedicated underwater colour and adds NO specularity
            // at all. Same two moves here, on our own waved normals -- the waves, the cache and
            // the above-water shading are untouched.
            if (EyeSubmerged(eye))
            {
                spec = 0.0f;                          // no sun glint from underneath. None.
                fr *= (float)SubmergedFresnel;        // a trace, for the scattered column
                // The underside carries the colour of the water looking UP through it, which is
                // the tint at roughly one photic depth rather than at this cell's depth.
                Vector4 u = Tint(Math.Max(1.0, PhoticGameDepth) * UnderColourDepth);
                col.X = u.X * UnderColourGain;
                col.Y = u.Y * UnderColourGain;
                col.Z = u.Z * UnderColourGain;
            }

            // ---- WHAT THIS BIT OF WATER IS ACTUALLY REFLECTING ----
            // This used to be a hardcoded constant blue, and that constant WAS the whole
            // reflection in our vertex colour -- which is why no amount of terrain behind the
            // sea ever appeared in it. Now the colour is whatever the reflected ray reaches:
            // sky when it escapes, land when it hits a hillside.
            float rsR = 0.34f, rsG = 0.55f, rsB = 0.82f;
            if (s_reflAny && fr >= ReflectMinFresnel)
            {
                double land, far;
                ReflectAtCached(ring, sector, out land, out far);
                if (land > 0.004)
                {
                    // AERIAL PERSPECTIVE. A reflected ridge six kilometres away is not the
                    // colour of a bank fifty metres away; it is most of the way back to the
                    // sky. Without this the far half of the patch reads as a dark stain.
                    // Night darkens the land we reflect, because an unlit hill reflects nothing.
                    float day = (float)MathHelper.Clamp(lit * 1.5 + 0.35, 0.15, 1.0);
                    // THE MEASURED SHORE, WHEN THERE IS ONE. SeaBed reads the actual voxel
                    // material at the waterline, so a sand bar reflects sand and a basalt
                    // cliff reflects basalt instead of both reflecting one constant. Falls
                    // back to ReflectLand -- the old constant -- until the first sample lands,
                    // so this is never worse than it was.
                    Vector3 lc = SeaBed.Ready ? SeaBed.ShoreColour : ReflectLand;
                    float lr = lc.X * day, lg = lc.Y * day, lb = lc.Z * day;
                    lr = (float)(lr + (0.34f - lr) * far);
                    lg = (float)(lg + (0.55f - lg) * far);
                    lb = (float)(lb + (0.82f - lb) * far);
                    // `land` is the smoothed mask, so the reflection fades in at its edge
                    // instead of switching on per cell.
                    float t = (float)MathHelper.Clamp(land, 0.0, 1.0);
                    rsR = rsR + (lr - rsR) * t;
                    rsG = rsG + (lg - rsG) * t;
                    rsB = rsB + (lb - rsB) * t;
                }
            }
            col.X = col.X + (rsR - col.X) * fr;
            col.Y = col.Y + (rsG - col.Y) * fr;
            col.Z = col.Z + (rsB - col.Z) * fr;

            s_lastSpec = spec;
            if (s_hdrFrame)
            {
                // THE GLINT'S COLOUR AND ITS BRIGHTNESS ARE SPLIT. ColorIntensity is a
                // scalar, so it multiplies whatever tint is here -- on deep water that
                // would make a bright BLUE glint. Pull the tint toward white first by
                // the lobe, and let the intensity carry the magnitude, which is free to
                // exceed 1 and bloom.
                float wht = MathHelper.Clamp(spec * SpecWhiteLerp, 0f, 1f);
                col.X = col.X + (1.0f - col.X) * wht;
                col.Y = col.Y + (1.0f - col.Y) * wht;
                col.Z = col.Z + (1.0f - col.Z) * wht;
                // Alpha still takes the glint and is still clamped, and that is right:
                // a highlight should be OPAQUE, and opacity past 1 means nothing.
                col.W = MathHelper.Clamp(col.W + (1.0f - col.W) * fr * 0.75f + spec, 0f, 1f);
                return col;
            }

            // With HDR specular disabled, bake the glint into the water tint as before.
            col.X = col.X + spec * 1.9f;
            col.Y = col.Y + spec * 1.8f;
            col.Z = col.Z + spec * 1.6f;
            col.W = MathHelper.Clamp(col.W + (1.0f - col.W) * fr * 0.75f + spec, 0f, 1f);
            return col;
        }

        /// <summary>
        /// A grid vertex moved onto the wave: up its own radial by the trains'
        /// height, and SIDEWAYS in the tangent plane by the Gerstner term. The
        /// sideways part is what lets a crest sharpen to a cusp and, where the
        /// break plunges, overhang the trough -- a surface that only moves up
        /// and down is single valued and can never do either.
        /// </summary>
        static Vector3D Lift(int k, int m)
        {
            Vector3D p = s_grid[k, m];
            double h = s_wave[k, m], gx = s_gx[k, m], gy = s_gy[k, m];
            if (h == 0.0 && gx == 0.0 && gy == 0.0) return p;
            if (gx != 0.0 || gy != 0.0) p = p + s_e1 * gx + s_e2 * gy;
            if (h == 0.0) return p;
            Vector3D r = p - s_centre;
            double len = r.Length();
            return len < 1.0 ? p : p + r * (h / len);
        }

        /// <summary>
        /// *** WHICH LAKE IS UNDER THIS POINT. ***
        ///
        /// Base-game EarthLike has no ocean basin -- measured off its heightmap, the hypsometric
        /// curve is unimodal and mountainous, half the surface above +1,736 m, and no single level
        /// makes one connected sea. See Lakes.cs. So the sea level is not one number for the
        /// planet any more; it is the level of whichever lake you are standing in.
        ///
        /// This keeps `s_seaR` exactly as it was and simply re-points it each frame. A LAKE IS
        /// LOCALLY FLAT and the camera is in one lake at a time, so every one of the twenty-odd
        /// places that read `s_seaR` -- the patch, the fog, the buoyancy, the depth readout --
        /// stays correct without being touched. The only place one level is wrong is where two
        /// basins at different levels meet, and that is a ridge by definition, which occludes the
        /// water behind it. The one place it is wrong is the one place it cannot be seen.
        ///
        /// Returns false when there is no lake here at all, which is most of the planet.
        /// </summary>
        /// <summary>Where this frame's level came from. 0 none, 1 bound (lakes not solved),
        /// 2 the lake under the camera, 3 the nearest lake within the patch's reach.</summary>
        public static int LevelSource { get { return s_lvlSrc; } }
        public static int LevelRings { get { return s_lvlRings; } }
        static int s_lvlSrc, s_lvlRings;

        static bool UseLakeAt(Vector3D p)
        {
            s_lvlSrc = 0; s_lvlRings = 0;

            if (!Lakes.Ready) { s_lvlSrc = 1; return true; }   // not solved yet: keep the bound level
            Vector3D d = p - s_centre;
            // Keep the selected surface tied to the depression this direction belongs to,
            // including dry rim cells. Use adjacent-cell extension only outside basin membership.
            double lv = Lakes.LevelForPhysics(d);
            if (!double.IsNaN(lv)) s_lvlSrc = 5;
            else
            {
                // `LevelHere`, NOT `LevelAt`: the latter's max-over-nine rule can select a basin
                // hundreds of metres above the lake actually under the camera.
                lv = Lakes.LevelHere(d, s_nb8);
                if (!double.IsNaN(lv)) s_lvlSrc = 2;
            }
            if (double.IsNaN(lv))
            {
                // NOT OVER A LAKE -- which is most of the planet, and is NOT a reason to stop
                // drawing. The patch reaches to the horizon; what matters is whether there is
                // water in VIEW, not whether this one column is wet. Reach out as far as the
                // patch will draw and take the nearest lake's level; terrain occludes the rest.
                double r = d.Length();
                double reach = Span(r);
                int rings = (int)(reach / Math.Max(Lakes.CellMetres(s_seaR), 1.0)) + 2;
                lv = Lakes.NearestLevel(d, rings);
                s_lvlRings = rings;
                if (double.IsNaN(lv)) return false;   // genuinely no water anywhere in reach
                s_lvlSrc = 3;
            }
            s_seaR = lv;
            return true;
        }

        // ---- WHY THE WATER WENT AWAY -------------------------------------------
        //
        // Owner, 2026-10-04: *"I just found one but it disapears before I get to the
        // surface"*.
        //
        // I could not pick the cause by reading. Draw() has SIX ways to end with
        // nothing on screen -- the route check, the bind check, no camera, no lake
        // level in reach, the orbit cutoff, and a patch that builds but emits zero
        // quads -- and the last one has its own several causes underneath it (every
        // vertex dry, every sector cone-culled, the optical LOD striding the grid to
        // 16x16). Several of them are plausible for "it vanishes as I rise" and
        // reading harder was not going to choose between them.
        //
        // So this does not guess. It records which exit the frame took, with the
        // numbers that decide it, and LOGS ONLY WHEN THAT CHANGES. A frame-by-frame
        // dump of a 60 Hz path would be useless and would itself cost the frame;
        // a transition is exactly what the owner is describing, so a transition is
        // what gets a line. One dive gives the answer.
        //
        // The wrapper exists so that none of the early returns inside the draw had
        // to be touched: the working path is unchanged and the trace is beside it.
        public static bool Trace = true;
        public static string LastExit = "";
        static string s_traceState = "";
        static int s_traceLines;
        /// <summary>Cap on trace lines, so a pathological flicker cannot fill the disk.</summary>
        public static int TraceMaxLines = 400;
        public static void Draw()
        {
            long started = WaterPerformance.BeginRender();
            try { DrawWithTrace(); }
            finally { WaterPerformance.RecordRender(started); }
        }

        static void DrawWithTrace()
        {
            if (!Trace) { DrawInner(); return; }
            string before = s_traceState;
            try { DrawInner(); }
            finally
            {
                try
                {
                    string now = TraceState();
                    if (now != before && s_traceLines < TraceMaxLines)
                    {
                        s_traceLines++;
                        s_log("water/why: " + now + TraceNumbers());
                    }
                    s_traceState = now;
                }
                catch { }
            }
        }

        /// <summary>
        /// The coarse state, which is what a transition is measured on.
        ///
        /// WHY THE QUAD COUNT IS PART OF THE STATE, 2026-10-05. The owner: "3rd person is where
        /// the mod breaks most visually", and the symptom is the surface flickering. The log held
        /// FOUR water/why lines for the whole session, which read as "it barely transitions" and
        /// was wrong. This function used to return `"drawing src=" + s_lvlSrc` with no reference
        /// to how much was drawn, so a collapse from 222 quads to 1 quad -- a sea that is visually
        /// GONE -- compared equal to the healthy frame before it and logged nothing. The only
        /// flicker it could ever catch was a drop to exactly zero. Measured in the 04:10Z session:
        /// quads went 222 -> 1 -> 5 -> 4 and the trace called all of it "drawing src=3".
        ///
        /// RULE: a state used for edge detection must include the magnitude of the thing that
        /// changes, not just whether it is non-zero. A detector that only sees zero cannot see a
        /// 99.5% collapse, and a 99.5% collapse is what the eye calls a flicker.
        ///
        /// Octave bands, not raw counts: raw counts differ almost every frame and would turn the
        /// edge trigger into a per-frame print. A band crossing is a real change in how much sea
        /// exists. `TraceMaxLines` still caps a pathological case.
        ///
        /// The view tag is the CONTROL. Stand still, toggle the view, and the trace records 1p and
        /// 3p at one spot with their own numbers. Without it a 3rd-person-only fault cannot be
        /// separated from a fault that was always there.
        /// </summary>
        static string TraceState()
        {
            if (!string.IsNullOrEmpty(LastExit)) return "BLANK:" + LastExit + ViewTag();
            if (s_bb <= 0) return "BLANK:zero-quads" + ViewTag();
            return "drawing src=" + s_lvlSrc + " " + QuadBand(s_bb) + ViewTag();
        }

        /// <summary>Octave band of the quad count. See the note on TraceState.</summary>
        static string QuadBand(int n)
        {
            if (n < 8)    return "quads<8";
            if (n < 64)   return "quads8-63";
            if (n < 512)  return "quads64-511";
            if (n < 4096) return "quads512-4095";
            return "quads4096+";
        }

        /// <summary>
        /// `/1p` or `/3p`. Part of the state so that changing view logs a line, which is what
        /// makes a 3rd-person fault separable from a general one. `?p` when the character cannot
        /// be read -- never guessed, because a wrong control is worse than no control.
        /// </summary>
        static string ViewTag()
        {
            try
            {
                var ch = LocalCharacter();
                if (ch == null) return "/?p";
                return ch.IsInFirstPersonView ? "/1p" : "/3p";
            }
            catch { return "/?p"; }
        }

        static string TraceNumbers()
        {
            try
            {
                Vector3D eye = s_eyeLast;
                double eyeR = (eye - s_centre).Length();
                double h = eyeR - s_seaR;
                string lake = "-";
                if (Lakes.Ready && Lakes.CatalogueCount > 0)
                {
                    int i = Lakes.NearestCatalogued(eye - s_centre, 0.0);
                    if (i >= 0)
                        lake = "#" + (i + 1) + " " + Lakes.CatAreaKm2(i).ToString("0.0") + "km2"
                             + " lvl " + Lakes.CatLevelM(i).ToString("0");
                }
                return "  | quads=" + s_bb
                     + " seaR=" + s_seaR.ToString("0")
                     + " eyeR=" + eyeR.ToString("0")
                     + " h=" + h.ToString("0.0") + "m"
                     + " span=" + Span(eyeR).ToString("0") + "m"
                     + " lodStep=" + LastLodStep
                     + " kept=" + s_keptSectors + "/" + M
                     + " lvlSrc=" + s_lvlSrc + (s_lvlSrc == 3 ? ("(rings " + s_lvlRings + ")") : "")
                     + " own=" + (Lakes.Ready
                                  ? (double.IsNaN(Lakes.LevelAtOwn(eye - s_centre))
                                     ? "dry" : Lakes.LevelAtOwn(eye - s_centre).ToString("0"))
                                  : "-")
                     + " ground=" + GroundRadius(eye).ToString("0")
                      + " wet=" + s_wetCells
                     + " basin=" + (Lakes.Ready
                                    ? (double.IsNaN(Lakes.LevelForPhysics(eye - s_centre))
                                       ? "none" : Lakes.LevelForPhysics(eye - s_centre).ToString("0"))
                                    : "-")
                      + " nearest=" + lake
                     + ThirdPersonNumbers(eye);
            }
            catch (Exception e) { return "  | (numbers unavailable: " + e.Message + ")"; }
        }

        /// <summary>
        /// THE TWO FACTS THAT ONLY EXIST IN THIRD PERSON, 2026-10-05.
        ///
        /// Everything this file draws is built from `cam.Position`, which is correct. But in third
        /// person the camera sits metres BEHIND AND ABOVE the body, and two things follow that
        /// cannot happen in first person:
        ///
        ///   `camoff` -- how far the eye is from the body. In first person this is the head offset,
        ///   under about 2 m. In third person it is typically 3-8 m, and every range-limited test
        ///   in the mod (patch span, sector cull, the spray reach cull) is being asked about a
        ///   point that far from the player. It is logged as a MEASUREMENT, not a 1p/3p guess, so
        ///   a collapsing or clipping camera shows up as a number moving.
        ///
        ///   `wet` -- whether the CAMERA and the BODY agree about being under the surface. At the
        ///   waterline in third person they genuinely disagree: the body is under and the camera
        ///   is in air, or the reverse. `EyeSubmerged` drives the underside shading and the fog,
        ///   and `SeaSpray` culls everything when IT thinks it is submerged. A disagreement is
        ///   printed as `wet=cam!=body`, because that single frame is where the surface shading
        ///   and the real world part company -- and it is invisible in first person, which is
        ///   exactly the owner's report.
        ///
        /// Both are read inside the existing try/catch of the trace. A probe must never be able to
        /// take the draw down with it.
        /// </summary>
        static string ThirdPersonNumbers(Vector3D eye)
        {
            try
            {
                var ch = LocalCharacter();
                if (ch == null) return " camoff=? wet=?";
                Vector3D body = ch.PositionComp.GetPosition();
                double off = (eye - body).Length();
                bool camWet  = DepthAt(eye) > 0.0;
                bool bodyWet = DepthAt(body) > 0.0;
                return " camoff=" + off.ToString("0.00") + "m"
                     + " wet=" + (camWet == bodyWet
                                    ? (camWet ? "both" : "neither")
                                    : ("cam!=body(cam=" + (camWet ? "wet" : "dry") + ")"));
            }
            catch { return " camoff=? wet=?"; }
        }

        static void DrawInner()
        {
            LastExit = "";
            // THE ROUTE IS CHECKED HERE, and it was not. `Plugin.cs` catches a throw from this
            // path and sets `Water.Draw = Source.Off` -- which it logs as "off for this session"
            // and which did nothing at all, because neither Draw nor Physics ever read that
            // field. The next tick called straight back in. Found by an external review.
            if (Water.Draw != Water.Source.Own) { LastExit = "route-not-own"; FogOff(); return; }
            if (!Enabled || !s_bound || s_planet == null)
            { LastExit = !Enabled ? "disabled" : (!s_bound ? "not-bound" : "planet-null"); FogOff(); return; }
            KdEnsure();      // three constants, refreshed only when they move
            var cam = MyAPIGateway.Session != null ? MyAPIGateway.Session.Camera : null;
            if (cam == null) { LastExit = "no-camera"; return; }
            Vector3D eye = cam.Position;
            s_eyeLast = eye;

            // BEFORE anything reads s_seaR -- DrawUnderwater is the very next line.
            if (!UseLakeAt(eye)) { LastExit = "no-lake-in-reach"; FogOff(); return; }

            double eyeR = (eye - s_centre).Length();

            // *** AM I UNDERWATER IS A PER-FRAME FACT. IT WAS BEING ANSWERED ON A CACHE REBUILD. ***
            //
            // Owner, 2026-10-04, standing in a cavern: "the cavern i am currently at has water
            // fog in it but no surface texture. That is annoying."
            //
            // The fog toggle lived in `Build()`, and Build only runs when the patch cache goes
            // stale -- `moved > 6% of span`. His log that minute: span 912 m, so **55 metres of
            // walking with no rebuild**. Walk 55 m into a cavern and the fog keeps whatever it
            // was set to outside, because nothing re-asked the question. The surface meanwhile
            // is drawn every frame at the selected body's level, which is out beyond the rock.
            // Fog from one frame, surface from another: that is the symptom exactly.
            //
            // THE SECOND FAULT, same two lines: the depth handed to DrawUnderwater here was
            // `s_seaR - eyeR` -- a raw radius difference. `DepthAt` is the mod's ONE wet test
            // and the only cavern-aware one (it asks Hydro.IsWetOrFlooded and the voxels); a
            // bare radius calls every point under the terrain wet, which is the exact bug that
            // "killed the owner in survival" per DepthAt's own comment. Two opinions about one
            // number, and the raw one was winning here.
            //
            // So: ONE owner, this one, every frame, using the right test.
            double eyeDepth;
            try { eyeDepth = DepthAt(eye); }
            catch { eyeDepth = s_seaR - eyeR; }   // fallback: the old answer, never a blank screen
            if (eyeDepth > 0.0) FogOn(eyeDepth); else FogOff();
            DrawUnderwater(eye, eyeDepth);          // no-op when the eye is above water
            // Nothing to draw from orbit: the patch would be a speck and the
            // planet already reads as a planet from there.
            if (eyeR > s_maxR * DrawRadiusFactor) { LastExit = "above-orbit-cutoff"; FogOff(); return; }

            // THE WEATHER, TWICE A SECOND. The sea state feeds the per-ring wave
            // filter that Build bakes in, so a change of weather has to throw the
            // cached patch away -- but only when the sea has actually moved, or a
            // passing gust would rebuild 2112 terrain queries every frame.
            double now = Seconds();
            if (now - s_sampledAt > 0.5 || !s_sampled)
            {
                s_sampledAt = now; s_sampled = true;
                Sea.Sample(GravityAt(eye), eye, true);
                Waves(GravityAt(eye));
                // A CHANGE OF WEATHER CHANGES WaveAmp/WaveW, so the cached
                // amplitudes and wave numbers must go with the grid.
                if (Sea.Changed) { Sea.Changed = false; s_haveGrid = false; s_waveCached = false; }
            }

            // RUNNING WATER, BEFORE THE SEA PATCH AND NOT AFTER IT.
            //
            // It used to sit below `if (!s_haveGrid) return;`, and that line is about the SEA:
            // `Build(eye)` makes the ocean patch under the camera, and inland there is no ocean to
            // patch, so `s_haveGrid` is false and the method returned before rivers were ever
            // drawn. **A river is inland by definition** -- that is what distinguishes it from the
            // sea -- so the one place rivers exist was the one place this could never reach.
            //
            // > The comment that used to sit here said this was "the point at which the eye is
            // > known to be near enough to the surface for a patch to exist", and I wrote it. Sea
            // > proximity was standing in for "near water", and for running water those are not
            // > only different, they are very nearly opposites. **THE SAME CLASS AS EVERY OTHER
            // > FAULT IN THIS FILE: A GATE THAT IS CORRECT FOR ONE FEATURE, APPLIED TO ANOTHER.**
            // > The owner found it the only way it could be found -- by going to six coordinates
            // > that all have rivers and seeing nothing at any of them.
            //
            // Rivers do their own gating (discharge, width, above the waterline), so nothing here
            // needs to know whether there is a sea nearby.
            DrawRivers();

            if (!s_haveGrid || Math.Abs(s_seaR - s_builtSeaR) > 0.5 ||
                (eye - s_builtAt).LengthSquared() >
                    (s_builtSpan * 0.06) * (s_builtSpan * 0.06))
                Build(eye);
            if (!s_haveGrid) { LastExit = "no-grid"; return; }

            Vector3D sun = SunDir();
            double time = Seconds();

            // THE SURFACE ACTUALLY MOVES NOW. One height per vertex per frame:
            // the three trains summed, each faded by the same per-ring filter
            // that keeps the shading from aliasing -- a wave a ring cannot
            // resolve must not be DISPLACED by that ring either, or the far
            // water turns into a jagged mess -- and each capped by McCowan's
            // breaking index, which takes the height to zero at the waterline so
            // swell cannot stand up over a beach.
            // DEPTH IS IN GAME METRES AND WAVE HEIGHT IS IN REAL ONES.
            // They were compared directly until 2026-09-26, which capped a
            // 20 m/s sea flat in anything shallower than 191 REAL metres -- the
            // whole continental shelf, every coast glass. Same shape of mistake
            // as comparing a real attenuation length against a scaled depth.
            double toRealM = BoundScale / Math.Max(BoundVertical, 1e-6);
            double gNow = GravityAt(eye);

            // The three trains' wave-vector directions in the tangent plane,
            // matching the phases below. Train 2 runs across the other two.
            const double d2x = 0.778, d2y = 0.628;   // unit to 1e-4

            // ONCE PER GRID, NOT ONCE PER FRAME. See the cache declaration
            // above for the measurement that forced this: 7 Newton solves per
            // vertex per frame, 2.68 ms, 16% of the frame budget, on both draw
            // paths. Every term here is a function of depth and sea state, so
            // it is computed when the grid or the weather changes and not again.
            if (!s_waveCached)
            {
                // SPRAY SITES ARE PICKED HERE AND NOT PER FRAME, and that is deliberate rather
                // than thrifty: surf is a property of the PLACE, so the set of sites only changes
                // when the grid moves or the weather does -- which is exactly when this block
                // runs. Everything the offer needs (shoaled height, real depth) is already
                // computed here for the break type, so the whole feature costs one call per wet
                // vertex on a loop that was happening anyway.
                SeaSpray.Begin(gNow, Sea.WindMs);
                for (int k = 0; k <= R; k++)
                {
                    int ring = k < R ? k : R - 1;
                    double f0c = s_fade0[ring], f1c = s_fade1[ring], f2c = s_fade2[ring];
                    for (int m = 0; m < M; m++)
                    {
                        // *** THERE IS NO WIND IN A CAVE. ***
                        // A cave pool is zeroed here with the dry cells, and that is physics and
                        // not thrift: every wave term in this block is driven by the sea state,
                        // which is driven by surface wind, and there is none a hundred metres
                        // inside a hill. Zeroing it also keeps the breaker and spray machinery
                        // away from the one place `s_slope` is meaningless -- the slope field is
                        // a radial difference of the depth, and an underground cell's depth is
                        // the pool's own, measured against a different datum from its
                        // neighbours'. A still pool is both the right look and the honest one.
                         if (!s_wet[k, m])
                        {
                            s_curlQ[k, m] = 0.0;
                            for (int i = 0; i < 3; i++)
                            {
                                s_kLoc[i][k, m] = 0.0; s_ampC[i][k, m] = 0.0;
                                s_phaseSin[i][k, m] = 0.0; s_phaseCos[i][k, m] = 0.0;
                            }
                            continue;
                        }
                        double depthReal = s_depth[k, m] * toRealM;

                        // The break type is a property of the PLACE, not of one
                        // train, so it is settled once per vertex on the longest
                        // train -- the one carrying most of the energy.
                        double l0 = SeaState.DeepWavelength(2.0 * Math.PI / Math.Max(WaveW[0], 1e-6), gNow);
                        double ks0 = WaterPatch.ShoalingCoefficient(WaveW[0], depthReal, gNow);
                        double hShoal = 2.0 * WaveAmp[0] * ks0;
                        double xi = SeaState.Iribarren(s_slope[k, m], hShoal, l0);
                        int type = SeaState.BreakerType(xi);
                        double throwMax = SeaState.OverhangFor(type);
                        double curl = SeaState.CurlShape(SeaState.BreakProgress(hShoal, depthReal));
                        s_curlQ[k, m] = curl * throwMax;

                        // THE OFFER MOVED BELOW THE TRAIN LOOP, and it had to. The open-sea spray
                        // term is now gated on this vertex's LOCAL STEEPNESS a*k, and a*k is
                        // exactly what the loop under this line computes. Offering first meant
                        // offering on LAST pass's amplitudes -- a stale gate, and silently so.
                        double steepLoc = 0.0;

                        double cap = SeaState.AmplitudeLimit(depthReal);   // McCowan, real depth
                        for (int i = 0; i < 3; i++)
                        {
                            double fade = i == 0 ? f0c : (i == 1 ? f1c : f2c);
                            if (fade <= 0.0)
                            {
                                s_kLoc[i][k, m] = 0.0; s_ampC[i][k, m] = 0.0;
                                s_phaseSin[i][k, m] = 0.0; s_phaseCos[i][k, m] = 0.0;
                                continue;
                            }
                            double w = WaveW[i];
                            double kLoc = WaterPatch.WaveNumberAtDepth(w, depthReal, gNow);
                            if (kLoc <= 0.0)
                            {
                                s_kLoc[i][k, m] = 0.0; s_ampC[i][k, m] = 0.0;
                                s_phaseSin[i][k, m] = 0.0; s_phaseCos[i][k, m] = 0.0;
                                continue;
                            }
                            double ks = WaterPatch.ShoalingCoefficient(w, depthReal, gNow);
                            double amp = WaveAmp[i] * fade * ks;
                            if (amp > cap) amp = cap;
                            s_kLoc[i][k, m] = kLoc;
                            s_ampC[i][k, m] = amp;
                            double dx = i == 0 ? 1.0 : (i == 1 ? 0.0 : d2x);
                            double dy = i == 0 ? 0.0 : (i == 1 ? 1.0 : d2y);
                            double spatialPhase = (s_ta[k, m] * dx + s_tb[k, m] * dy) * kLoc;
                            s_phaseSin[i][k, m] = Math.Sin(spatialPhase);
                            s_phaseCos[i][k, m] = Math.Cos(spatialPhase);
                            steepLoc += amp * kLoc;     // a*k, summed over the trains present
                        }

                        SeaSpray.Offer(s_grid[k, m],
                                       Vector3D.Normalize(s_grid[k, m] - s_centre),
                                       hShoal, depthReal, steepLoc);
                    }
                }
                SeaSpray.End();
                // WHAT FRACTION OF THE SEA ARE WE CALLING BROKEN? That is the number the whitecap
                // fit predicts, so report both and let them be compared rather than trusted.
                // SIX LINES PER SESSION CANNOT CATCH AN INTERMITTENT FAULT. Measured
                // 2026-10-05: the owner reports foam wrong in third person; the log held six
                // spray lines, five of them identical consecutive frames, and then went quiet for
                // the rest of the session. The first-N gate spends its whole budget on the first
                // few seconds -- the one stretch of a session where nothing has happened yet.
                //
                // RULE: a diagnostic for an intermittent fault must be edge-triggered on the
                // quantity, not head-limited on the frame. Logged when the breaking fraction
                // crosses a band, when the cull cause changes, or when the view changes -- the
                // three things that distinguish a third-person foam fault -- and capped well
                // above six so a real change late in a session still gets a line.
                bool sprayEdge = false;
                if (SeaSpray.Offered > 0)
                {
                    string band = SprayBand((double)SeaSpray.Qualified / SeaSpray.Offered)
                                + "|" + SeaSpray.CullBreakdown + "|" + ViewTag();
                    if (band != s_sprayBand) { s_sprayBand = band; sprayEdge = true; }
                }
                if (sprayEdge && s_sprayLogged < SprayMaxLines && SeaSpray.Offered > 0)
                {
                    s_sprayLogged++;
                    double got = (double)SeaSpray.Qualified / SeaSpray.Offered;
                    double want = SeaState.WhitecapFraction(Sea.WindMs);
                    s_log("spray: " + SeaSpray.Qualified.ToString() + "/" + SeaSpray.Offered.ToString()
                        + " wet vertices breaking = " + (got * 100.0).ToString("0.000")
                        + "% ; whitecap fit at " + Sea.WindMs.ToString("0.0") + " m/s wants "
                        + (want * 100.0).ToString("0.000") + "% (onset a*k "
                        + Spray.WhitecapOnsetSteepness.ToString("0.000") + ")"
                        // THE CULL COUNT IS THE SAVING, SO IT GETS PRINTED.
                        // Qualified/Offered says how much sea is breaking; it says nothing about
                        // how much of that was worth an emitter. Culled is the difference between
                        // spending 24 emitters on the hardest breakers anywhere and spending them
                        // on the hardest breakers the player can SEE -- and because GPU particles
                        // share MAX_BILLBOARDS_SIZE with the surface, that difference is billboard
                        // budget handed back to the sea in front of the camera.
                        + (SeaSpray.Submerged
                           ? " ; SUBMERGED so spray is off"
                           : " ; " + SeaSpray.Culled + " culled [" + SeaSpray.CullBreakdown + "]")
                        + " " + ViewTag()
                        + (LocalSurfaceZeroes > 0
                           ? " ; WARN " + LocalSurfaceZeroes + " local surface calls returned zero"
                             + " and fell back to the global path" : ""));
                }
                s_waveCached = true;
            }

            // ---- THE CULL COMES FIRST NOW, AND THAT IS WHAT PAYS FOR THE RINGS ----
            //
            // It used to run AFTER the wave loop, so every one of the grid's vertices paid three
            // cosines whether or not it was behind the camera. Nothing in the cull depends on the
            // waves -- only on the camera, the tangent frame and the ring depressions -- so it
            // was only ever in that order by accident.
            //
            // Moved here, roughly 30% of sectors survive a normal FOV, which is what makes 192
            // rings cost about what 64 uncalled rings cost. A CULLED SECTOR IS ZEROED RATHER THAN
            // LEFT STALE, so nothing downstream can read last frame's wave out of it.
            // ---- WHICH SECTORS CAN BE SEEN AT ALL ----------------------
            // Built once per frame into a 256-entry mask, so the inner loop
            // pays one array read instead of any trigonometry.
            s_keptSectors = M;
            s_coneFrame = false;
            if (Cull && CullByCone)
            {
                var camc = MyAPIGateway.Session != null ? MyAPIGateway.Session.Camera : null;
                Vector3D fwd = camc != null ? camc.WorldMatrix.Forward : Vector3D.Zero;
                Vector3D upv = Vector3D.Cross(s_e1, s_e2);          // e1 = up x seed, e2 = up x e1  =>  e1 x e2 = up
                double fe1 = fwd.Dot(s_e1), fe2 = fwd.Dot(s_e2), fup = fwd.Dot(upv);
                double flat = Math.Sqrt(fe1 * fe1 + fe2 * fe2);
                double pitch = Math.Atan2(-fup, flat);               // + = looking down
                double camAz = Math.Atan2(fe2, fe1);
                double fovV = camc != null ? camc.FovWithZoom : 1.2;
                if (!(fovV > 0.05) || fovV > 3.0) fovV = 1.2;
                double aspect = 16.0 / 9.0;
                double halfDiag = Math.Atan(Math.Tan(fovV * 0.5) * Math.Sqrt(1.0 + aspect * aspect));
                double cone = halfDiag + CullMarginDeg * Math.PI / 180.0;
                double slack = 2.0 * Math.PI / M;                    // a cell spans m..m+1
                for (int m = 0; m < M; m++)
                {
                    double dz = 2.0 * Math.PI * m / M - camAz;
                    while (dz > Math.PI) dz -= 2.0 * Math.PI;
                    while (dz < -Math.PI) dz += 2.0 * Math.PI;
                    s_absDz[m] = Math.Abs(dz);
                }
                for (int k = 0; k <= R; k++)
                {
                    double d = s_ringDep[k];
                    if (d < 0.0) { s_keepW[k] = Math.PI; continue; }   // under the surface: keep all
                    double w = WaterPatch.KeepHalfWidth(d, pitch, cone);
                    s_keepW[k] = w >= Math.PI ? Math.PI : w + slack;
                }
                int kept = 0;
                for (int m = 0; m < M; m++) { s_keep[m] = s_absDz[m] <= s_keepW[R]; if (s_keep[m]) kept++; }
                s_keptSectors = kept;                                // the far ring, for the readout
                s_coneFrame = true;
            }
            else if (Cull)
            {
                var camc = MyAPIGateway.Session != null ? MyAPIGateway.Session.Camera : null;
                Vector3D fwd = camc != null ? camc.WorldMatrix.Forward : Vector3D.Zero;
                double fe1 = fwd.Dot(s_e1), fe2 = fwd.Dot(s_e2);
                double flat = Math.Sqrt(fe1 * fe1 + fe2 * fe2);
                // Looking almost straight up or down leaves the bearing
                // undefined, and then EVERY sector is potentially in view.
                if (flat < 0.15) { for (int m = 0; m < M; m++) s_keep[m] = true; }
                else
                {
                    double camAz = Math.Atan2(fe2, fe1);
                    // Vertical FOV is what the engine gives; widen to a
                    // horizontal one at 16:9 and then add the margin.
                    double fovV = camc != null ? camc.FovWithZoom : 1.2;
                    if (!(fovV > 0.05) || fovV > 3.0) fovV = 1.2;
                    double halfH = Math.Atan(Math.Tan(fovV * 0.5) * (16.0 / 9.0));
                    double keep = halfH + CullMarginDeg * Math.PI / 180.0;
                    // One sector of slack on each side: a cell spans m..m+1.
                    keep += (2.0 * Math.PI / M);
                    int kept = 0;
                    for (int m = 0; m < M; m++)
                    {
                        double az = 2.0 * Math.PI * m / M;
                        double dz = az - camAz;
                        while (dz > Math.PI) dz -= 2.0 * Math.PI;
                        while (dz < -Math.PI) dz += 2.0 * Math.PI;
                        bool k2 = Math.Abs(dz) <= keep;
                        s_keep[m] = k2;
                        if (k2) kept++;
                    }
                    s_keptSectors = kept;
                }
            }
            else for (int m = 0; m < M; m++) s_keep[m] = true;

            // The swimmer's local wave is part of the physics surface even when the camera
            // points elsewhere. Keep that one azimuth in the displacement pass; otherwise the
            // render cull would zero the very wave that buoyancy is meant to follow.
            var swimmer = LocalCharacter();
            if (swimmer != null)
            {
                Vector3D swimmerRel = swimmer.PositionComp.GetPosition() - s_centre;
                double swimmerLen = swimmerRel.Length();
                if (swimmerLen > 1.0)
                {
                    Vector3D swimmerDir = swimmerRel / swimmerLen;
                    double cz = Vector3D.Dot(swimmerDir, s_up);
                    if (cz > 1e-9)
                    {
                        Vector3D tangent = swimmerDir - s_up * cz;
                        double az = tangent.Length() > 1e-12
                            ? Math.Atan2(Vector3D.Dot(tangent, s_e2), Vector3D.Dot(tangent, s_e1))
                            : 0.0;
                        if (az < 0.0) az += 2.0 * Math.PI;
                        int m = (int)(az / (2.0 * Math.PI) * M);
                        m = ((m % M) + M) % M;
                        s_keep[m] = true;
                        s_keep[(m + M - 1) % M] = true;
                        s_keep[(m + 1) % M] = true;
                    }
                }
            }

            // The time phase is common to every vertex. Cache its trig once per train, then
            // use angle-addition identities with the spatial phase cached above. This preserves
            // the original phase equation while removing per-vertex sine/cosine calls.
            double ct0 = Math.Cos(time * WaveW[0]), st0 = Math.Sin(time * WaveW[0]);
            double ct1 = Math.Cos(time * WaveW[1]), st1 = Math.Sin(time * WaveW[1]);
            double ct2 = Math.Cos(time * WaveW[2]), st2 = Math.Sin(time * WaveW[2]);
            for (int k = 0; k <= R; k++)
            {
                int ring = k < R ? k : R - 1;
                double f0 = s_fade0[ring], f1 = s_fade1[ring], f2 = s_fade2[ring];
                for (int m = 0; m < M; m++)
                {
                    if (!s_wet[k, m] || !s_keep[m])
                    { s_wave[k, m] = 0.0; s_gx[k, m] = 0.0; s_gy[k, m] = 0.0; continue; }
                    double a = s_ta[k, m], b = s_tb[k, m];
                    double q = s_curlQ[k, m];

                    double hSum = 0.0, gxSum = 0.0, gySum = 0.0;
                    for (int i = 0; i < 3; i++)
                    {
                        double kLoc = s_kLoc[i][k, m];
                        if (kLoc <= 0.0) continue;
                        double amp = s_ampC[i][k, m];
                        double fade = i == 0 ? f0 : (i == 1 ? f1 : f2);
                        double dx = i == 0 ? 1.0 : (i == 1 ? 0.0 : d2x);
                        double dy = i == 0 ? 0.0 : (i == 1 ? 1.0 : d2y);
                        double spatialSin = s_phaseSin[i][k, m];
                        double spatialCos = s_phaseCos[i][k, m];
                        double timeSin = i == 0 ? st0 : (i == 1 ? st1 : st2);
                        double timeCos = i == 0 ? ct0 : (i == 1 ? ct1 : ct2);
                        double phaseCos = i == 2
                            ? spatialCos * timeCos + spatialSin * timeSin
                            : spatialCos * timeCos - spatialSin * timeSin;
                        double phaseSin = i == 2
                            ? spatialSin * timeCos - spatialCos * timeSin
                            : spatialSin * timeCos + spatialCos * timeSin;

                        hSum += amp * phaseCos;

                        // THE HORIZONTAL TERM IS THE CURL. Its amplitude is set
                        // by the steepness the throw is allowed, not by the
                        // wave's own: Q = A_h k, so A_h = Q / k. A_h is zero
                        // offshore, reaches the cusp at the break, and is thrown
                        // past it only where Iribarren says the break plunges.
                        if (q > 0.0)
                        {
                            double ah = q / kLoc;
                            double shift = -ah * phaseSin * fade;
                            gxSum += dx * shift;
                            gySum += dy * shift;
                        }
                    }
                    s_wave[k, m] = hSum;
                    s_gx[k, m] = gxSum;
                    s_gy[k, m] = gySum;
                }
            }

            // ---- LAYER 2: THE SHEET RIDES THE WAVE IT WAS JUST GIVEN ----
            // Placed here and not earlier because `Lift` needs `s_wave`, `s_gx` and `s_gy`, which
            // the loop above has only now finished writing. The cost is one SetTranslation per
            // tile -- at most `SeaSheet.MaxTiles` of them -- against a loop that just touched
            // every one of the 16,640 grid vertices, so it does not register.
            if (SeaSheet.Enabled && SeaSheet.Tiles > 0)
            {
                SeaSheet.Begin();
                int nT = SeaSheet.Tiles;
                for (int i = 0; i < nT; i++)
                {
                    int tk = SeaSheet.TileRing(i), tm = SeaSheet.TileSector(i);
                    if (tk < 0 || tk > R || tm < 0 || tm >= M) continue;
                    // DRY LAND CARRIES NO SHEET. The plan is geometric and does not know where the
                    // coast is, so the wetness test has to happen here, every frame, as the eye
                    // moves across the shoreline.
                    // A culled sector's wave was zeroed this frame, so a tile there would ride
                    // a flat vertex. It is behind the camera, but a tile parked on a lie is still
                    // a lie, so it is skipped rather than placed.
                    if (!s_wet[tk, tm] || !s_keep[tm]) continue;
                    Vector3D at = Lift(tk, tm);
                    Vector3D r = at - s_centre;
                    double rl = r.Length();
                    if (rl < 1.0) continue;
                    SeaSheet.Place(i, at, r / rl);
                }
                SeaSheet.End();
            }

            // (the sector cull used to be computed HERE, after the waves. It is now done
            // BEFORE them -- see above -- so the wave loop can skip what cannot be seen.)

            const double third = 1.0 / 3.0;

            // ---- GPU PATH -------------------------------------------------
            // Same cells, same wet test, same corners -- handed to the GPU as
            // instanced quads instead of being shaded and sorted here. The
            // billboard path below is left intact and still runs when this is
            // off, because a render change that cannot be turned off is a
            // render change that cannot be diagnosed.
            // ---- SOLID MESH PATH ------------------------------------------
            // Tried FIRST, because it is the only one of the three that makes a
            // continuous surface. Falls through to the others if it is off or
            // cannot build, so the sea is never missing.

            s_bb = 0;
            EnsurePool();
            s_batch.Clear();
            if (SoftParticles) { s_softLo = float.MaxValue; s_softHi = float.MinValue; }

            // OPTICAL LOD. Depth is positive when the eye is under the waterline.
            double eyeDepthLod = s_seaR - (eye - s_centre).Length();
            s_kStep = s_mStep = OpticalStep(eyeDepthLod);
            s_hdrFrame = HdrSpecular && SoftParticles && s_pool != null;
            LastLodStep = s_kStep;
            if (s_kStep > 1 && s_lodLogged < 4)
            {
                s_lodLogged++;
                s_log("water: optical LOD step " + s_kStep.ToString() + " at "
                    + eyeDepthLod.ToString("0") + " m deep (blue 1% at "
                    + WaterOptics.EuphoticDepth(KdGame(BlueNm)).ToString("0.0") + " m) -- grid "
                    + (R / s_kStep).ToString() + "x" + (M / s_kStep).ToString() + " this frame");
            }

            // THE REFLECTION, REPORTED IN MILLISECONDS AND NOT IN COUNTS.
            // The standing rule from the billboard-cap work: the next measurement reports FRAME
            // TIME, not just how many of something there are. The fill is the only part of this
            // feature with a cost worth watching -- Shade's end is two array reads -- so the fill
            // is what gets timed, and the hit rate is printed beside it so a zero can be told
            // apart from "there is no land in reach", which is the common and correct case at sea.
            if (TerrainReflection && s_reflLogged < 6 && ReflectTests > 0)
            {
                s_reflLogged++;
                s_log("water: terrain reflection " + ReflectFillMs.ToString("0.00") + " ms to fill "
                    + ((RD + 1) * MD).ToString() + " cells every " + ReflectEveryFrames
                    + " frame(s); " + ReflectHits + " hits / " + ReflectTests + " rays, "
                    + ReflectSkipped + " rejected by the sector ceiling"
                    + (s_patchHighR > s_seaR + 1.0
                       ? ("; highest land in reach " + (s_patchHighR - s_seaR).ToString("0") + " m above the waterline")
                       : "; NO LAND above the waterline in the patch, so nothing to reflect"));
            }

            for (int k = 0; k < R; k += s_kStep)
                for (int m = 0; m < M; m += s_mStep)
                {
                    int k1 = k + s_kStep;
                    int m1 = (m + s_mStep) % M;
                    // BEARING CULL. The near rings are never cut -- see the Cull
                    // field: a cell a few metres away subtends a huge angle and
                    // can be half on screen while its centre points away.
                    if (s_coneFrame)
                    {
                        if (k > 3 && s_ringGap[k] > 0.0 && s_absDz[m] > s_keepW[k] && s_absDz[m1] > s_keepW[k]) continue;
                    }
                    else if (!s_keep[m] && !s_keep[m1] && s_ringGap[k] > 0.0 && k > 3) continue;
                    // ---- THE WATERLINE, AT SUB-CELL RESOLUTION -------------
                    // WATER-SYSTEM-NOTES.md, 2026-09-25, left this open in
                    // writing: "the coastline is a per-cell mask, so at a few km
                    // the water's edge is a staircase of cells rather than a
                    // curve." It was a per-cell mask because the test was
                    //     all four corners wet, or draw nothing
                    // -- a THRESHOLD on s_depth. But s_depth is a CONTINUOUS
                    // field, sampled on the half grid and interpolated, and the
                    // waterline is simply its ZERO CONTOUR. Thresholding a
                    // continuous field and then complaining about staircases is
                    // the same mistake as writing Content = 0 for a sub-voxel
                    // cut: the information was there and was being thrown away.
                    //
                    // So a partly-wet cell is now CONTOURED instead of dropped.
                    // Walk the cell's four edges in order; keep every wet corner,
                    // and where an edge changes sign insert the point where depth
                    // crosses zero, linearly. That is marching squares, and it
                    // puts the water's edge exactly where the depth field says it
                    // is -- to the precision of the field, not of the grid.
                    //
                    // The depth at an inserted point is 0 by construction, which
                    // is also correct for the shading: the sea is transparent at
                    // the waterline, so the coast fades rather than ending on a
                    // hard blue edge.
                    //
                    // HONEST LIMIT: the two diagonal (saddle) cases are
                    // ambiguous for any contour on four samples, and the walk
                    // resolves them one way rather than splitting the cell. At
                    // this cell size that is a few metres of coast choosing one
                    // of two equally-supported shapes, not an artefact.
                    bool w0 = s_wet[k, m], w1 = s_wet[k1, m],
                         w2 = s_wet[k1, m1], w3 = s_wet[k, m1];
                    int wetN = (w0 ? 1 : 0) + (w1 ? 1 : 0) + (w2 ? 1 : 0) + (w3 ? 1 : 0);
                    if (wetN == 0) continue;

                    Vector3D a = Lift(k, m), b = Lift(k1, m),
                             c = Lift(k1, m1), d = Lift(k, m1);
                    double da = s_depth[k, m], db = s_depth[k1, m],
                           dc = s_depth[k1, m1], dd = s_depth[k, m1];

                    if (wetN < 4)
                    {
                        int np = 0;
                        AddCorner(ref np, w0, a, s_ta[k, m], s_tb[k, m], da);
                        AddCross(ref np, w0, w1, a, b, s_ta[k, m], s_tb[k, m],
                                 s_ta[k1, m], s_tb[k1, m], da, db);
                        AddCorner(ref np, w1, b, s_ta[k1, m], s_tb[k1, m], db);
                        AddCross(ref np, w1, w2, b, c, s_ta[k1, m], s_tb[k1, m],
                                 s_ta[k1, m1], s_tb[k1, m1], db, dc);
                        AddCorner(ref np, w2, c, s_ta[k1, m1], s_tb[k1, m1], dc);
                        AddCross(ref np, w2, w3, c, d, s_ta[k1, m1], s_tb[k1, m1],
                                 s_ta[k, m1], s_tb[k, m1], dc, dd);
                        AddCorner(ref np, w3, d, s_ta[k, m1], s_tb[k, m1], dd);
                        AddCross(ref np, w3, w0, d, a, s_ta[k, m1], s_tb[k, m1],
                                 s_ta[k, m], s_tb[k, m], dd, da);
                        if (np < 3) continue;
                        try
                        {
                            for (int f = 1; f + 1 < np; f++)
                            {
                                Vector3D q0 = s_polyP[0], q1 = s_polyP[f], q2 = s_polyP[f + 1];
                                Vector3D cp = (q0 + q1 + q2) * third;
                                double cta = (s_polyA[0] + s_polyA[f] + s_polyA[f + 1]) * third;
                                double ctb = (s_polyB[0] + s_polyB[f] + s_polyB[f + 1]) * third;
                                double cdp = (s_polyD[0] + s_polyD[f] + s_polyD[f + 1]) * third;
                                Vector4 cc = Shade(cp, cta, ctb, cdp, eye, sun, time, k, m);
                                var bb = PooledBillboard(s_batch.Count);
                                SetTriangleBillboard(bb, q0, q1, q2, cc, Mat, Blend,
                                                     s_hdrFrame, (float)s_lastFresnel, 0f);
                                s_batch.Add(bb);
                                s_bb++;
                            }
                        }
                        catch { LastExit = "draw-threw"; Enabled = false; s_log("water: drawing failed, surface disabled"); return; }
                        continue;
                    }

                    Vector3D p1 = (a + b + c) * third;
                    Vector3D p2 = (a + c + d) * third;
                    double ta = s_ta[k, m], tb = s_tb[k, m];
                    double ta1 = (ta + s_ta[k1, m] + s_ta[k1, m1]) * third;
                    double tb1 = (tb + s_tb[k1, m] + s_tb[k1, m1]) * third;
                    double ta2 = (ta + s_ta[k1, m1] + s_ta[k, m1]) * third;
                    double tb2 = (tb + s_tb[k1, m1] + s_tb[k, m1]) * third;
                    // ---- SOFT PARTICLES: THE RAZOR EDGE WHERE WATER MEETS GROUND ----
                    //
                    // Owner: the sea met the terrain in a hard straight line, which is what made
                    // it read as a slab rather than a coast.
                    //
                    // `MyBillboard.SoftParticleDistanceScale` is the engine's own fix and this
                    // port used none of it. It fades a billboard out where it approaches
                    // geometry, so the waterline dissolves into the shore instead of being
                    // scissored against it. Read out of Jakaria's mod, which sets it per
                    // billboard alongside `Reflectivity` -- both are engine-side properties that
                    // The clipped coast triangles use pooled MyBillboards too, so they can carry
                    // the same engine-side properties as the full-cell quads.
                    //
                    // AND IT IS CHEAPER. One quad replaces two triangles, so `Shade` runs ONCE
                    // per cell instead of twice -- 16,384 calls a frame rather than 32,768. The
                    // probe put `Plugin.Update` at 8.84 ms a tick with this loop inside it, so
                    // halving the shading is not incidental.
                    //
                    // The billboards are POOLED. Allocating 16,384 objects a frame is exactly the
                    // 408 KB/tick the probe measured; these are created once and rewritten.
                    if (SoftParticles && s_pool != null)
                    {
                        int slot = k * M + m;
                        if (slot < s_pool.Length)
                        {
                            var bb = PooledBillboard(s_batch.Count);
                            Vector4 colq = Shade(p1, ta1, tb1, (da + db + dc + dd) * 0.25,
                                                 eye, sun, time, k, m);
                            bb.Position0 = a; bb.Position1 = b;
                            bb.Position2 = c; bb.Position3 = d;
                            bb.Color = colq;
                            bb.ColorIntensity = s_hdrFrame
                                ? 1f + s_lastSpec * SpecHdrGain : 1f;
                            bb.Material = Mat;
                            bb.BlendType = Blend;
                            bb.UVSize = Vector2.One;
                            bb.CustomViewProjection = -1;
                            // The softness is scaled by how SHALLOW the cell is. Deep water has
                            // no nearby geometry to fade against and wants none; the shoreline is
                            // where the whole problem lives, so that is where the fade is widest.
                            double dq = (da + db + dc + dd) * 0.25;
                            double shallow = dq <= 0.0 ? 1.0
                                           : MathHelper.Clamp(1.0 - dq / Math.Max(1.0, SoftFadeDepth), 0.0, 1.0);
                            float soft = (float)(SoftScaleMin
                                + (SoftScaleMax - SoftScaleMin) * shallow);
                            bb.SoftParticleDistanceScale = soft;
                            if (soft < s_softLo) s_softLo = soft;
                            if (soft > s_softHi) s_softHi = soft;
                            bb.Reflectivity = (float)s_lastFresnel;
                            s_batch.Add(bb);
                            s_bb++;
                            continue;
                        }
                    }

                    Vector4 col1 = Shade(p1, ta1, tb1, (da + db + dc) * third, eye, sun, time, k, m);
                    Vector4 col2 = Shade(p2, ta2, tb2, (da + dc + dd) * third, eye, sun, time, k, m);
                    var bb1 = PooledBillboard(s_batch.Count);
                    SetTriangleBillboard(bb1, a, b, c, col1, Mat, Blend,
                                         s_hdrFrame, (float)s_lastFresnel, 0f);
                    s_batch.Add(bb1);
                    var bb2 = PooledBillboard(s_batch.Count);
                    SetTriangleBillboard(bb2, a, c, d, col2, Mat, Blend,
                                         s_hdrFrame, (float)s_lastFresnel, 0f);
                    s_batch.Add(bb2);
                    s_bb += 2;
                }

            // ---- ONE SUBMIT FOR THE WHOLE PATCH ----
            //
            // `AddBillboards(list, false)` hands the renderer the batch in one call. The list is
            // cleared and refilled, and its pooled billboard objects are reused each frame.
            // Report the softness band that was actually assigned. Once when it first has a
            // value, then only when it MOVES by more than 5% -- a line per frame is not a
            // diagnostic either. `SoftFadeDepth` and the sbc multiplier are named so the whole
            // product is on one line and the 10x class of error cannot hide again.
            if (s_softHi > s_softLo && FathomLog.Lines < 400 && s_softLines < SoftMaxLines)
            {
                // A 5% RELATIVE TEST ON A QUANTITY WHOSE FLOOR IS 0.40 IS NOT A THROTTLE.
                // Measured 2026-10-05: this line was 87 of the 167 lines in the session log --
                // 52% of the file -- while `water/why`, the line that describes the surface the
                // owner is complaining about, appeared FOUR times. The cause is right here: at
                // s_softLoSaid = 0.40 the 5% band is 0.02, and the assigned low end genuinely
                // swings 0.40..5.4 frame to frame, so "moved" was true on almost every frame.
                // The comment above claimed "a line per frame is not a diagnostic either" and
                // then shipped a line per frame.
                //
                // RULE: a relative threshold needs an absolute floor, or it becomes a no-op
                // wherever the quantity is small. Require BOTH -- 5% AND SoftSayAbs -- and give
                // the line its own budget so it can never crowd out the trace again.
                bool moved = (Math.Abs(s_softLo - s_softLoSaid) > 0.05f * Math.Max(0.01f, s_softLoSaid)
                              && Math.Abs(s_softLo - s_softLoSaid) > SoftSayAbs)
                          || (Math.Abs(s_softHi - s_softHiSaid) > 0.05f * Math.Max(0.01f, s_softHiSaid)
                              && Math.Abs(s_softHi - s_softHiSaid) > SoftSayAbs);
                if (!s_softSaid || moved)
                {
                    s_softLines++;
                    s_softSaid = true; s_softLoSaid = s_softLo; s_softHiSaid = s_softHi;
                    s_log("water: soft-particle scale assigned "
                          + s_softLo.ToString("0.00") + ".." + s_softHi.ToString("0.00")
                          + " (knobs " + SoftScaleMin.ToString("0.0") + ".." + SoftScaleMax.ToString("0.0")
                          + ", fade depth " + SoftFadeDepth.ToString("0") + " m); the engine MULTIPLIES"
                          + " this by TransparentMaterials.sbc SoftParticleDistanceScale, which is 1.");
                }
            }

            if (s_batch.Count > 0)
            {
                try { MyTransparentGeometry.AddBillboards(s_batch, false); }
                catch
                {
                    LastExit = "draw-threw";
                    Enabled = false;
                    s_log("water: billboard batch failed, surface disabled");
                }
                s_batch.Clear();
            }

            // ---- READ THE CEILING OFF THE RUNNING GAME ----
            // Logged only when the peak MOVES, and at most eight times, so a
            // counter can live in a per-frame path without becoming the thing
            // that costs the frame.
            LastBillboards = s_bb;
            if (s_bb > PeakBillboards)
            {
                PeakBillboards = s_bb;
                if (s_bbLogged < 8 && s_bb > (EngineBillboardCap / 8))
                {
                    s_bbLogged++;
                    s_log("water: peak " + PeakBillboards.ToString() + " billboards/frame of "
                        + EngineBillboardCap.ToString() + " engine cap ("
                        + ((PeakBillboards * 100) / EngineBillboardCap).ToString() + "%)"
                        + (PeakBillboards >= EngineBillboardCap
                           ? " -- AT THE CAP, geometry IS being dropped" : ""));
                }
            }
        }

        /// <summary>Carving needs the same binding the rivers are drawn with:
        /// the planet, the centre and the sea radius. Routed through here so
        /// there is exactly one place that knows the geometry.</summary>
        public static string BeginCarve(Vector3D at, double rangeGameM, bool revert)
        {
            Ensure();
            if (!s_bound || s_planet == null) return "no planet bound -- look at the sea first";
            // Fathom does not modify terrain through this entry point.
            return "terrain carving is not provided by Fathom";
        }

        /// <summary>Flowing water rides on the SAME binding as the carve, and that
        /// is the point: the solver's bed is probed from the planet the carve cut,
        /// so a trench is simply part of the terrain by the time the water sees
        /// it. Nothing has to tell the water where the channel is.</summary>
        public static string BeginFlow(Vector3D at)
        {
            Ensure();
            if (!s_bound || s_planet == null) return "no planet bound -- look at the sea first";
            // This entry point remains inactive until a flow source is configured.
            return "flow simulation is not configured";
        }

        /// <summary>Rivers ride on the same binding: they need the planet for the
        /// surface, the centre for direction and the sea radius as the scale of
        /// everything. Kept here so there is one place that knows the geometry.</summary>
        /// <summary>
        /// THE SAME SEA, AS INSTANCES. One 32-byte MyInstanceData per wet cell,
        /// carrying where the cell is, how it tilts and how big it is. No
        /// Shade() calls and no sort -- the GPU lights it per pixel from the
        /// quad's normal, which the billboard path could never do because a
        /// triangle billboard carries ONE colour.
        ///
        /// Offsets are RELATIVE TO THE ENTITY ORIGIN and in its basis. That is
        /// not tidiness: MyInstanceData is half precision, so an absolute
        /// planet coordinate of 129 km would quantise to about 128 m. Relative
        /// to an origin under the camera, the error is 2^-10 of the offset,
        /// which is a constant ~1.5 px at 1080p however far away it is.
        ///
        /// QUADS ARE OVERSIZED BY 6%. Neighbouring cells sit at different wave
        /// heights, so quads that merely touch would show a crack along every
        /// seam. Overlap is invisible on a specular surface; a crack is not.
        /// </summary>
        // ---- THE SOLID SURFACE --------------------------------------------
        // Scratch buffers, allocated once. (R+1)*M = 16,640 vertices, under the
        // 65,536 cap that AddRuntimeModel's UInt16 indices impose, and R*M*6 =
        // 98,304 indices for 32,768 triangles.
        static Vector3[] s_mPos;
        static Vector3[] s_mNrm;
        static Vector2[] s_mUv;
        static int[] s_mIdx;
        static int[,] s_mMap;          // grid point -> vertex slot, -1 if unused
        static Vector3D s_mBuiltAt;
        static bool s_mHave;

        // Runtime-mesh and instanced ocean experiments were never ported and have no call sites.

        /// <summary>
        /// Running water. This was an EMPTY STUB THAT NOTHING CALLED -- see `Rivers.cs`'s header
        /// for why a stub nobody calls is the cheapest way to look finished, and for why the path
        /// comes from `Core.RiverFlow` while the particles are only dressing on it.
        /// </summary>
        public static void DrawRivers()
        {
            // PORT 2026-10-03: DELIBERATELY A NO-OP. The owner's scope for this port was OCEAN
            // water; the river subsystem is not ported, and this record's own verdict on it is
            // that it never produced a working river. The method is kept because the draw loop
            // calls it, and it is left EMPTY AND SAID SO rather than deleted, because a stub that
            // looks wired is the cheapest possible way to look finished -- which is exactly the
            // mistake this method was originally guilty of.
        }

        // ---- being in it -----------------------------------------------------

        /// <summary>
        /// Current radial displacement of the rendered surface at a world position. This samples
        /// the same wave grid the renderer uses, so buoyancy follows the visible crests and
        /// troughs instead of inventing a second wave model. Returns zero outside the cached
        /// patch or when the surface is still (including flooded caves).
        /// </summary>
        public static double WaveHeightAt(Vector3D p)
        {
            if (!s_bound || !s_haveGrid || !s_waveCached || s_planet == null) return 0.0;
            Vector3D rel = p - s_centre;
            double rl = rel.Length();
            if (rl < 1.0) return 0.0;
            double groundR;
            if (GroundRadiusCached(rel, out groundR) && rl < groundR - Hydro.SurfaceSlackM)
                return 0.0; // the rendered sea has no wind waves inside a flooded cave
            Vector3D dir = rel / rl;
            double cz = Vector3D.Dot(dir, s_up);
            if (cz <= 1e-9) return 0.0;
            Vector3D tangent = dir - s_up * cz;
            double tl = tangent.Length();
            double arc = s_seaR * (tl / cz);
            if (arc < 0.0 || arc > s_ringR[R]) return 0.0;

            int lo = 0, hi = R;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (s_ringR[mid] <= arc) lo = mid; else hi = mid;
            }
            double span = s_ringR[hi] - s_ringR[lo];
            double kf = lo + (span > 1e-9 ? (arc - s_ringR[lo]) / span : 0.0);
            double az = tl > 1e-12
                ? Math.Atan2(Vector3D.Dot(tangent, s_e2), Vector3D.Dot(tangent, s_e1))
                : 0.0;
            if (az < 0.0) az += 2.0 * Math.PI;
            double mf = az / (2.0 * Math.PI) * M;

            int k0 = (int)kf; if (k0 < 0) k0 = 0; if (k0 > R) k0 = R;
            int k1 = Math.Min(k0 + 1, R);
            double kr = kf - k0; if (kr < 0.0) kr = 0.0; else if (kr > 1.0) kr = 1.0;
            int m0 = (int)mf; m0 = ((m0 % M) + M) % M;
            int m1 = (m0 + 1) % M;
            double mr = mf - Math.Floor(mf);

            double h00 = s_wave[k0, m0], h01 = s_wave[k0, m1];
            double h10 = s_wave[k1, m0], h11 = s_wave[k1, m1];
            double h0 = h00 + (h01 - h00) * mr;
            double h1 = h10 + (h11 - h10) * mr;
            return h0 + (h1 - h0) * kr;
        }

        /// <summary>Depth of a point, by OUR rule: 0 unless it is above the
        /// ground and below the waterline. This is the cave guarantee.</summary>
        public static double DepthAt(Vector3D p)
        {
            if (!s_bound || s_planet == null) return 0.0;
            // The character is not always where the camera is, and two lakes a kilometre apart
            // can sit hundreds of metres apart in level. Ask for THIS point's lake.
            double lv = s_seaR;
            if (Lakes.Ready)
            {
                // THE SAME LOOKUP THE GRID USES. Two rules for one level is the bug that put a
                // surface 672 m above the ground; the fog and the buoyancy must ask it the same
                // way the billboards do, or they disagree about the same cubic metre.
                // *** `LevelForPhysics`, NOT `LevelHere`. 2026-10-11. ***
                // `LevelHere` returns NaN when this cell and its eight neighbours all came out
                // dry, and this returned 0.0 on that -- "no lake here". Measured: the owner was
                // 7 m UNDER a drawn surface at r=61,029, his own ground at 61,014, and his cell
                // read dry in 178 of 178 frames, because one terrain sample decides wet or dry
                // for a 1.6 km cell. So the fog and the buoyancy were switched off underneath a
                // lake that was being drawn, by the one function whose own comment says the fog
                // and the buoyancy must ask the same way the billboards do.
                //
                // The basin level is the level standing water reaches in the basin this point is
                // IN. It is not a verdict: `r > lv` and `Hydro.IsWetOrFlooded` below still decide
                // wet or dry, from this point's own ground radius, which is the only thing here
                // that knows the terrain at better than 1.6 km.
                lv = Lakes.LevelForPhysics(p - s_centre);
                // The NaN check runs after the basin lookup.
            }
            double r = (p - s_centre).Length();
            double gr = GroundRadius(p);

            // No basin level means there is no water here.
            if (double.IsNaN(lv)) return 0.0;
            if (r > lv) return 0.0;
            bool open = r < gr - Hydro.SurfaceSlackM && Cavity.OpenAt(s_planet, p);
            if (!Hydro.IsWetOrFlooded(gr, lv, r, open)) return 0.0;
            return lv - r;
        }

        /// <summary>
        /// Buoyancy and drag on the local character, from the fluid's real
        /// density and the body's own mass -- no swim constant. A person is very
        /// slightly less dense than sea water (about 985 against 1025), so the
        /// net force is small and upward and the character bobs rather than
        /// rockets, which is what the numbers say should happen.
        /// </summary>
        public static void Physics()
        {
            // Same guard as Draw, and for a sharper reason: forces that keep being applied by a
            // route that was supposed to be off are worse than a missing sea. If the mod route
            // takes over, it must not be applying buoyancy twice.
            if (Water.Draw != Water.Source.Own) return;
            if (!s_bound || s_planet == null) return;
            var ch = LocalCharacter();
            if (ch == null || ch.Physics == null) return;

            Vector3D p = ch.PositionComp.GetPosition();
            double depth = DepthAt(p);
            if (depth <= 0.0) return;

            double r = (p - s_centre).Length();
            if (r < 1.0) return;
            Vector3D up = (p - s_centre) / r;

            double g = GravityAt(p);
            double mass = ch.Physics.Mass;
            if (mass <= 0.0) mass = 100.0;

            // THE SUIT IS PART OF THE FLOATING BODY. What stood here derived the
            // displaced volume from human body density alone, so the sealed,
            // gas-filled garment -- the most buoyant thing the character wears --
            // counted for nothing. Suit.cs holds the three volumes and their
            // sources; Suit.Enabled = false restores the old single-density line.
            bool sealedSuit = true;
            try { sealedSuit = HelmetSealed(ch); } catch { }

            double vol = Suit.DisplacedVolumeM3(mass, sealedSuit);
            if (!(vol > 0.0)) vol = mass / Suit.BodyDensityKgM3;

            // AND HOW MUCH OF IT IS UNDER THE SURFACE, which is the half that
            // makes the force settle instead of firing the player out of the sea.
            // A fraction of 1.0 was passed here unconditionally, so a body lighter
            // than water got a constant upward force for ever and never found a
            // waterline. Geometry from the character's OWN bounding box, so a
            // modded model with a different height is not handed this one's.
            double heightM = 1.8, bottomOffsetM = 0.0;
            try { CharacterExtent(ch, out heightM, out bottomOffsetM); } catch { }
            double bottomDepth = depth - bottomOffsetM;
            double sub = Suit.Enabled ? Suit.SubmergedFraction(bottomDepth, heightM) : 1.0;

            Liquid liq = WaterLiquids.At(p);   // 2026-11-06: this body's own liquid
            double net = WaterPhysics.NetVertical(liq, mass, vol, sub, g);
            Vector3D force = up * net;

            // THE ANIMATION IS DRIVEN FROM THE SAME GEOMETRY AS THE FORCE, not from a second
            // opinion about where the surface is. Feet-on-ground is measured against the terrain
            // this method already has rather than asked of an engine flag: the body's lowest
            // point within a third of a metre of the ground is standing on it.
            // *** HITTING THE WATER HAS TO LOOK LIKE HITTING WATER. ***
            // Owner, 2026-09-30: "Water also doesn't react to the player like I requested no
            // ripples or spray come up when you hit the water."
            //
            // The sea has thrown spray since 2026-09-28, but only where IT breaks -- surf, on the
            // shoaling coast. Nothing anywhere asked what the PLAYER does to it, so entering the
            // water was silent at any speed. The splash is emitted once, on the tick the body
            // crosses the waterline, at the crossing point rather than at the character's
            // position, and scaled by the speed it crossed at: a drop in is not a belly flop.
            SplashOnEntry(p, up, ch.Physics.LinearVelocity, sub);

            double groundR = GroundRadius(p);
            bool feetDown = (r + bottomOffsetM) - groundR < 0.3;
            // PORT 2026-10-03: the swim ANIMATION drive is not in Fathom. It existed only to call
            // PlayCharacterAnimation, no swim clip has ever been authored, and it was measured in
            // game making the call while the astronaut did not move. The swim STATE is still
            // computed -- Swim.StateFor off the submerged fraction, the suit and the velocity --
            // it just has no clip to play, and `feetDown` below still decides whether a body
            // denser than the water can stand on the bottom.
            bool _unusedFeetDown = feetDown;

            Vector3D v = ch.Physics.LinearVelocity;
            double speed = v.Length();
            if (speed > 0.01)
            {
                // THE DRAG AREA IS MEASURED NOW, not guessed from the volume. A sphere of this
                // body's volume presents 0.271 m2; a towed swimmer's measured active drag
                // coefficient works out at Cd*A = 0.074 m2, and a suited one is worse than that
                // by Swim.SuitDragFactor. Same quantity on both sides, and the measurement says
                // the sphere was nearly four times too draggy.
                double area = Swim.Enabled
                    ? Swim.DragAreaM2 * Swim.SuitDragFactor
                    : Math.PI * Math.Pow(3.0 * vol / (4.0 * Math.PI), 2.0 / 3.0);

                // *** AND IT IS SCALED BY HOW MUCH OF HIM IS ACTUALLY IN THE WATER. ***
                // Owner, 2026-09-30: "a player at velocity currently bounces off the top of the
                // water surface on impact. You can only enter the water once you are going slow."
                // That is this line. Drag went as the FULL frontal area the instant his boots
                // crossed the waterline, so a body 2% submerged was dragged as though it were
                // fully immersed -- and at 83 m/s the old sphere gives 0.5*1027*83^2*0.271 =
                // 960 kN on a 100 kg body. That is not water, it is a floor.
                //
                // The buoyancy has been tapered by `sub` since this morning and the drag was
                // not, which is the same fix left half-applied: A TERM THAT DEPENDS ON BEING IN
                // THE WATER MUST DEPEND ON HOW MUCH OF YOU IS IN THE WATER.
                // Both corrections live in Core as Swim.EntryDragN, because a rule inside the
                // plugin can only be tested by standing up the game -- which is exactly what
                // finding this one cost.
                double drag = Swim.EntryDragN(WaterPhysics.DensityOf(liq), speed, area,
                                              sub, mass,
                                              MyEngineConstants.PHYSICS_STEP_SIZE_IN_SECONDS);
                force -= (v / speed) * drag;
            }

            // *** ONE OWNER OF THE WATER'S EFFECT, EVER. ***
            // The comment at the top of this method already warned that a second route applying
            // buoyancy is worse than a missing sea. `Buoyancy` (BeforeSimulation) now owns it,
            // because a force handed to a CHARACTER after the step has nobody listening -- the
            // character controller recomputes its velocity every step. The splash above still
            // comes from here; it works and is driven by the same crossing.
            //
            // This is a STAND-DOWN, not a deletion: Buoyancy.Mode = Off hands it straight back,
            // unchanged, and that is the fallback if the new path is wrong.
            if (Buoyancy.Owns) return;

            try { ch.Physics.AddForce(MyPhysicsForceType.APPLY_WORLD_FORCE, force, null, null); }
            catch { }
        }


        /// <summary>
        /// Is the visor shut. IN ITS OWN METHOD ON PURPOSE: a member the runtime
        /// does not have fails when the METHOD is jitted, not when the call is
        /// reached, so a risky read inside Physics() would kill all of Physics().
        /// That is exactly how a String.Split overload took out a whole chat hook
        /// on 2026-09-30. Unknown reads as SEALED -- the suit is shut by default.
        /// </summary>
        /// <summary>
        /// The ModAPI route to the local character. Space Engineers' script whitelist
        /// PROHIBITS MySession and MyCharacter outright -- measured 2026-10-03 from the
        /// game's own compiler, six errors on one line -- so a mod reaches the player
        /// through the session's local human player and the IMyCharacter interface.
        /// </summary>
        public static IMyCharacter LocalCharacter()
        {
            var s = MyAPIGateway.Session;
            if (s == null) return null;
            var p = s.LocalHumanPlayer;
            return p == null ? null : p.Character;
        }

        /// <summary>
        /// <summary>
        /// Is the visor shut? Owner's rule: "opening the visor of your space suits helmet should
        /// release, pressurization and cause you to sink."
        ///
        /// `IMyCharacter` inherits `VRage.Game.ModAPI.Interfaces.IMyControllableEntity`, which
        /// declares `bool EnabledHelmet` -- so this is a straight ModAPI read and the plugin's
        /// `ch.OxygenComponent.HelmetEnabled` (Sandbox.Game, prohibited) is not needed.
        ///
        /// *** I REPORTED THE OPPOSITE FIRST, AND THE MISTAKE WAS MY MEASUREMENT, NOT THE API. ***
        /// I searched the assemblies with `IMy[A-Za-z]*::[a-z_]*[Hh]elmet[A-Za-z_]*` -- a pattern
        /// whose `[a-z_]*` cannot cross the capital in `get_EnabledHelmet`. So the one member that
        /// mattered was invisible to the grep, and I wrote "there is no helmet member anywhere in
        /// ModAPI" into the record as a finding. A SEARCH THAT CANNOT MATCH THE THING IT IS LOOKING
        /// FOR RETURNS ZERO HITS AND LOOKS LIKE AN ANSWER -- the same family as the member-diff
        /// that could not read wrapped signatures and the `pgrep -f` that matched its own command
        /// line. Widening the pattern to any member name found it immediately.
        ///
        /// STILL UNTESTED AGAINST THE WHITELIST. The ModAPI namespaces are the whitelisted ones, so
        /// this should pass, but the probe never referenced it and this project does not count a
        /// call as working until the engine has accepted it. It goes in probe v2.
        ///
        /// `ForceSealed` pins it true for deliberate testing -- a switch, not a detection.
        /// </summary>
        public static bool ForceSealed = false;
        public static bool HelmetSealed(IMyCharacter ch)
        {
            if (ch == null) return true;
            if (ForceSealed) return true;
            return ch.EnabledHelmet;
        }

        public static void CharacterExtent(IMyCharacter ch, out double heightM, out double bottomOffsetM)
        {
            heightM = 1.8; bottomOffsetM = 0.0;
            if (ch == null || ch.PositionComp == null) return;
            var box = ch.PositionComp.LocalAABB;
            double h = box.Max.Y - box.Min.Y;
            if (h > 0.1) heightM = h;
            bottomOffsetM = box.Min.Y;
        }


        // ---- the splash ------------------------------------------------------
        //
        // ONE EVENT, NOT A PER-TICK EMITTER. The entry is a transition -- dry to wet -- so it
        // fires on the edge and then latches until he is clear of the water again. A splash
        // re-fired every tick while submerged would be a fountain following him around, which is
        // the obvious way to make a correct effect look broken.

        static bool s_wasWet;
        static int s_splashes;

        /// <summary>Speed below which entry is a ripple rather than a splash, m/s.</summary>
        public static double SplashMinMs = 1.0;

        /// <summary>Entry speed at which the splash is at full size, m/s.</summary>
        public static double SplashFullMs = 20.0;

        public static int Splashes { get { return s_splashes; } }

        public static void SplashOnEntry(Vector3D p, Vector3D up, Vector3D vel, double sub)
        {
            bool wet = sub > 0.0;
            if (!wet) { s_wasWet = false; return; }
            if (s_wasWet) return;                       // already in; this is not an entry
            s_wasWet = true;

            // the component of travel INTO the surface -- sliding along it does not splash
            double into = -Vector3D.Dot(vel, up);
            if (into < SplashMinMs) return;

            double f = (into - SplashMinMs) / (SplashFullMs - SplashMinMs);
            if (f < 0.0) f = 0.0; else if (f > 1.0) f = 1.0;

            // at the WATERLINE, not at the character: he is already through it by the time the
            // tick runs, so emitting at his position would put the splash under the surface.
            Vector3D at = p + up * (s_seaR - (p - s_centre).Length());
            if (SeaSpray.Splash(at, up, f))
            {
                s_splashes++;
                WaterAudio.Splash(at, f);
            }
        }

        // ---- saying what it is doing ----------------------------------------

        /// <summary>
        /// WHERE THE PLAYER IS RELATIVE TO THE WATERLINE, in one line.
        ///
        /// Written 2026-09-30 after an entire in-game session spent INFERRING this number from
        /// goto messages, world coordinates and screenshots, and getting it wrong every time.
        /// `/ps3 water` reported the sea's radius, the wave reach, the spray count and the swim
        /// state -- everything except the one fact that decides whether any of it can fire.
        ///
        /// A readout that cannot answer "am I in the water" is not a water diagnostic.
        /// </summary>
        public static string WhereAmI()
        {
            var ch = LocalCharacter();
            if (ch == null) return "you=no character";
            if (!s_bound || s_planet == null) return "you=no ocean bound";
            Vector3D p = ch.PositionComp.GetPosition();
            double r = (p - s_centre).Length();
            double ground = GroundRadius(p);
            double d = DepthAt(p);
            return "you=" + (r - s_seaR).ToString("+0.0;-0.0") + "m vs waterline"
                 + " (ground " + (ground - s_seaR).ToString("+0;-0") + "m, depth here "
                 + d.ToString("0.0") + "m)";
        }

        public static string[] Report(Vector3D p)
        {
            if (!s_bound || s_planet == null)
                return new[] { "water: not bound to a planet -- spawn Earth first" };
            double r = (p - s_centre).Length();
            double ground = GroundRadius(p);
            double depth = WaterPhysics.DepthAt(ground, s_seaR, r);
            double g = GravityAt(p);
            Liquid liq = WaterLiquids.At(p);
            double pressGame = WaterPhysics.Pressure(liq, depth, g);
            double pressReal = WaterPhysics.PressureAtGameDepth(liq, depth, g,
                                   BoundScale, BoundVertical);
            return new[]
            {
                "sea level radius " + s_seaR.ToString("0") + " m (terrain "
                    + s_minR.ToString("0") + ".." + s_maxR.ToString("0") + ")",
                "  ground here " + (ground - s_seaR).ToString("+0;-0")
                    + " m relative to the waterline, you are "
                    + (r - s_seaR).ToString("+0;-0") + " m",
                depth > 0.0
                    ? "  SUBMERGED: " + depth.ToString("0.0") + " m of water above you, "
                        + (pressGame / 1000.0).ToString("0.0") + " kPa here ("
                        + (pressReal / 1000.0).ToString("0") + " kPa at the real depth)"
                    : "  dry: above the waterline, or under the ground (a cave is"
                        + " under the ground, so it is dry -- that is the rule)",
            };
        }
    }
}
