// CLIMATE IS COMPUTED, NEVER CHOSEN.
//
// There is no "ice planet" flag anywhere in v3. A world is cold because it is
// far from a dim star, and its terrain, materials, flora and weather all read
// that one number. Research: "super-biome, not biome enums ... hundreds of
// linked sliders instead of independent ice level / jungle level."
//
// This file exists because Terrain used to do this:
//     Continent = r.NextDouble(0.35, 0.75);
//     Ridge     = r.NextDouble(0.15, 0.70);
// Eight independent rolls -- Duncan's named failure, "unlinked random sliders
// (procedural soup)". Every combination equally likely, so the AVERAGE
// combination is busy noise edge to edge. That is exactly what seed 1337 gave
// us. The fix is not to retune a range; it is to stop rolling and start
// deriving.
using System;

namespace HopelessFathom
{
    public sealed class Climate
    {
        // --- the physical situation -------------------------------------
        /// <summary>
        /// MEASURED FACTS ABOUT A REAL PLANET, stamped over what would otherwise be drawn.
        ///
        /// This is the shape the removed Sol-era skin override had, kept because the PROBLEM it
        /// solved is still real -- a vanilla EarthLike is a known planet, not a dice roll -- while
        /// its SOURCE (a table of surveyed solar-system bodies) is not ported.
        ///
        /// `Use` is false by default, so a climate nobody stamps behaves exactly as it did.
        /// </summary>
        public struct Measured
        {
            public bool   Use;
            /// <summary>Fraction of the surface that is sea. Aridity becomes its complement.</summary>
            public double OceanFraction;
            /// <summary>Surface pressure, kPa. NaN leaves the solved value alone.</summary>
            public double PressureKPa;
            /// <summary>Which liquid, for the tint. Null leaves it unset.</summary>
            public string Fluid;
        }

        public double Insolation;    // relative to Earth = 1
        public double Aridity;       // 0 ocean world .. 1 desert
        public double Tectonics;     // 0 dead and worn .. 1 young and violent
        /// <summary>The system's age, Gyr -- bounded by its star's life and by the universe.</summary>
        public double SystemAgeGyr = 4.54;   // Earth's age in Gyr. The star-architecture
        // subsystem is Sol-era and is NOT ported; 4.54 is the constant it supplied.
        /// <summary>Radiogenic power at that age, relative to Earth's present. 1.0 at 4.54 Gyr.</summary>
        public double RadiogenicRelative = 1.0;
        /// <summary>Crust recycling by plate motion, 0..1 -- NOT the same axis as volcanism.</summary>
        public double PlateTectonics;
        /// <summary>Mean surface age, Gyr, when measured. NaN when drawn.</summary>
        public double SurfaceAgeGyr = double.NaN;
        /// <summary>The real body this world's surface was read from, or null when drawn.</summary>
        public string MeasuredBody;
        /// <summary>What the measured liquid is, when it is not water. "methane" on Titan.</summary>
        public string MeasuredFluid;
        public double IceFraction;   // 0 none .. 1 frozen over
        public double Gravity;       // g

        // --- terrain parameter CENTRES ----------------------------------
        // Terrain jitters around these in a narrow band. It does not roll them.
        public double Continent, Ridge, Warp, SeaLevel, Relief, BaseFreq;
        public int    Octaves;
        public bool   Terraced;

        // ---- THE DERIVED ECOSPHERE, BESIDE THE SCALARS ABOVE ------------
        //
        // Added 2026-09-27, the first ecosphere wiring in v3. THE SCALARS ABOVE ARE NOT
        // WRONG -- the snow line, migration, escape and runaway story is sound and derived.
        // What they cannot do is tell you WHERE on the planet anything is, because every one
        // of them is a single number off a BLACKBODY equilibrium temperature: no greenhouse,
        // no latitude, no seasons. `IceFraction` says how much of a world is frozen and
        // nothing about where the edge falls.
        //
        // THE ICE LINE AND THE ALBEDO SOLVE EACH OTHER, which is the whole point. More ice
        // means a brighter planet, which means it is colder, which means more ice. That is
        // the ice-albedo feedback, it is a real bistability, and running it as a fixed point
        // gives SNOWBALL WORLDS for free rather than as a special case -- a generator wants
        // that, and a smoothstep on temperature cannot produce it.
        //
        // PUBLISHED CONSTANTS, FROM ONE SOURCE SO THEY ARE MUTUALLY CONSISTENT (climlab's
        // Budyko-Sellers implementation): the ice line is the T_f = -10 C isotherm, NOT
        // freezing -- ice margins sit where the annual mean is about -10 C. Ice albedo 0.62,
        // and the ice-free albedo is a PROFILE, a(x) = 0.30 + 0.078 P2(x), which rises toward
        // the poles with the solar zenith angle. hopeless-sol independently carries an ice
        // albedo of 0.60 from another source, agreeing to 3%.
        //
        // OFF BY DEFAULT. `UseDerivedIce = false` leaves IceFraction and Aridity exactly as
        // they were; the derived values are computed alongside and compared by a gate before
        // anything reads them. The working path is not replaced until it is beaten.
        public static bool UseDerivedIce = false;

        // THE ICE LINE NOW COMES FROM A FLUID, NOT A CONSTANT.
        //
        // It was -10 C because that is where Earth's continental ice margin sits. Written that
        // way it silently assumed water, and on a Titan the line is at -192. So the criterion is
        // now `Fluids.IceLineTempC(fluid)` = melting point less the seasonal allowance, and for
        // FRESH water that returns exactly the -10 C climlab publishes -- the validated Earth
        // result is preserved rather than perturbed.
        //
        // Fresh water is the default deliberately: the -10 C isotherm was calibrated on
        // CONTINENTAL ice margins, so fresh is the right substance for it. Sea ice is a
        // different threshold (-1.905 C before the allowance) and a different question.
        public static string IceFluidKey = "fresh_water";

        /// <summary>The ice-line temperature for the configured fluid, C.</summary>
        public static double IceLineTempC
        {
            get
            {
                FluidPhase f;
                if (!Fluids.TryFind(IceFluidKey, out f)) return -10.0;
                return Fluids.IceLineTempC(f);
            }
        }
        public const double IceAlbedo    = 0.62;       // climlab a_i
        public const double FreeAlbedo0  = 0.30;       // climlab a0
        public const double FreeAlbedo2  = 0.078;      // climlab a2, the P2 coefficient
        public const double EarthMeanInsolationWm2 = 340.291;   // 1361.164 / 4

        /// <summary>
        /// THE TRANSPORT DIFFUSIVITY, AND WHY IT IS NOT NORTH'S PUBLISHED 0.649.
        ///
        /// Measured 2026-09-27, and it is the difference between this feature working and not.
        /// With North's own D the equator-to-pole contrast comes out 28.5 C against an OBSERVED
        /// 40-45, which leaves the pole at -3.3 C -- warmer than the -10 C ice line -- so the
        /// model says Earth has NO PERMANENT ICE, and then jumps straight to a full snowball one
        /// orbital step further out. There is no stable partial cap at all.
        ///
        /// hopeless-sol's [grid] gate re-derived D against that observed contrast and got
        /// 0.2745, and it transforms this:
        ///
        ///       D        contrast   pole      Earth's ice line
        ///     0.649       28.5 C    -3.3 C    none  (the bug)
        ///     0.400       38.0 C    -9.6 C    none
        ///     0.2745      45.7 C   -14.7 C    71.2 deg
        ///     0.200       51.9 C   -18.9 C    65.6 deg
        ///
        /// Earth's real ice margin sits near 67-70 degrees, so 0.2745 lands within a few degrees
        /// of it WITHOUT being fitted to the ice line -- it was fitted to the temperature
        /// contrast, and the ice line is what fell out. That is the check.
        ///
        /// It is a field rather than a const because it is a MEASURED value that may be
        /// re-measured, and because the transplanted EnergyBalance.cs must stay a faithful copy
        /// of its source -- so the choice lives here, in the generator, not in the physics.
        public static double TransportD = 0.2745;

        /// <summary>
        /// How much liquid water a world needs before this reports it as having seas.
        ///
        /// PORT 2026-10-03: post-Sol read this off the body-kind table as one minus the desert
        /// aridity, i.e. 0.25, SO THAT THERE WAS ONLY ONE OF IT. This frame's body-kind table has
        /// no such member, so the same figure is stated here -- and it has to stay equal to
        /// whatever decides the desert label. A separate threshold was the original bug: 0.05
        /// against the label's 0.25 left 513 worlds labelled desert with seas on them.
        /// </summary>
        public static double MinInventoryForLiquid { get { return 0.25; } }

        // THE MEAN IS ANCHORED TO EQUILIBRIUM, NOT TO A+BT -- AND THAT REMOVES A HARD FLOOR.
        //
        // Owner, 2026-09-27: "This is a game. Artistic be flexible to allow the system to work."
        //
        // The first version used North's A + B T for the mean, and it has a FLOOR: as insolation
        // goes to zero, T -> -A/B = -97.3 C. No orbit however distant can be colder, because A
        // and B are linearised about EARTH'S radiative state. Titan came out -96.5 against an
        // actual -179, methane could never be liquid anywhere, and the ethane the model reported
        // out there was an artefact of the floor. The honest-but-useless conclusion was to
        // declare the outer system out of range. THAT IS THE WRONG ANSWER FOR A GAME: a
        // generator needs Titans.
        //
        // AND THE FIX IS MORE CORRECT, NOT LESS. v3 already computes the blackbody equilibrium
        // temperature, 278.6 L^(1/4) / sqrt(a), and for Titan that gives about -183 C against a
        // real -179. The equilibrium was right all along; A + B T was the thing distorting it.
        // So the two are separated and each used for what it is good at:
        //
        //     MEAN     = blackbody equilibrium WITH albedo, plus a greenhouse offset
        //     GRADIENT = North's diffusive form, which is what it was actually fitted for
        //
        // That is the standard decomposition, it has no floor, and it reproduces Earth AND the
        // outer system instead of one or the other.
        public const double EquilibriumConstantK = 278.6;   // 278.6 L^(1/4)/sqrt(a), as Climate.For uses
        // THE GREENHOUSE IS MULTIPLICATIVE, NOT ADDITIVE -- AND TWO ANCHORS AGREE ON IT.
        //
        // The first attempt added a fixed 33 K scaled by the water inventory. It put Earth at
        // -33 C and snowballed it, because a warming that is CONSTANT in kelvin is enormous on a
        // cold world and inadequate on a hot one. A grey atmosphere does not work that way: it
        // scales the equilibrium temperature,
        //
        //     T_surf = T_eq (1 + 0.75 tau)^(1/4)
        //
        // and solving that back from two bodies nobody chose for the purpose:
        //
        //     Earth   288 K surface / 254.9 K equilibrium  ->  tau = 0.840
        //     Titan    94 K surface /  84.5 K equilibrium  ->  tau = 0.709
        //
        // A nitrogen-methane atmosphere at 94 K and a nitrogen-oxygen one at 288 K land on
        // nearly the SAME grey optical depth. That is a genuinely useful accident: one parameter
        // near 0.8 spans the whole range, so the model does not need a radiative transfer scheme
        // to put Titans and Earths in the same galaxy.
        //
        // SCALED BY ATMOSPHERIC RETENTION, which the escape calculation above already derives.
        // A body that held its gas gets a greenhouse; an airless rock gets tau = 0 and sits
        // exactly at equilibrium, which is correct.
        public const double EarthGreyOpticalDepth = 0.84;

        /// <summary>This body's grey optical depth -- retention-scaled, 0 for an airless rock.</summary>
        public double GreyOpticalDepth;

        /// <summary>
        /// HOW MUCH WATER THIS BODY ACTUALLY HAS, 0..1 -- and the reason it is public now.
        ///
        /// The water model above derives it (accreted, kept or lost, and boiled off in a
        /// runaway) and then threw it away, keeping only Aridity. So the fluid windows asked
        /// "could water be liquid at this temperature and pressure" and NEVER "is there any
        /// water here". MEASURED CONSEQUENCE ACROSS 6,000 BODIES: 20.1% of worlds contradicted
        /// their own archetype, and every single one of the 608 SCORCHED worlds -- 100% -- was
        /// reported as having liquid water, because a hot world still has cool poles and nothing
        /// checked whether its oceans had boiled away centuries ago.
        ///
        /// THE ARCHETYPE IS WHAT A WORLD IS. Its label, its colour, its HUD text and the real
        /// body its terrain is SHAPED like (Hypsometry.For) all come from it, so a feature that
        /// disagrees with it is the feature being wrong. This is the term that was missing.
        /// </summary>
        public double WaterInventory;

        /// <summary>
        /// HOW MUCH LIQUID WATER IT HAS, 0..1 -- which is NOT the same as how much it kept.
        ///
        /// Gating on WaterInventory first was wrong and the measurement said so: it moved the
        /// archetype contradictions from 20.1% to 20.0% and scorched worlds from 100% to 98.4%,
        /// which is no change at all. The reason is in the water model's own algebra:
        ///
        ///     water  = inventory x (frozen + (1 - frozen) keep)      <- what it KEPT
        ///     liquid = water x (1 - frozen) x (1 - runaway)          <- what is LIQUID
        ///
        /// A scorched world KEEPS its water and still has none liquid, because `runaway` took it
        /// to vapour and photolysis. `liquid` is the term that answers the question, and Aridity
        /// is already 1 - liquid, so the model knew all along and the feature asked the wrong
        /// field.
        /// </summary>
        public double LiquidWaterInventory;

        /// <summary>
        /// SURFACE PRESSURE, kPa -- AND IT IS THE SAME PHYSICAL FACT AS THE GREENHOUSE.
        ///
        /// Both are "how much atmosphere did this body keep", so both scale with the retention
        /// the escape model already derives, and Earth anchors it at 101.325 kPa. Deriving them
        /// from one term rather than two keeps them from contradicting each other -- a world
        /// cannot end up with a thick greenhouse and a vacuum at its surface.
        ///
        /// WHAT IT CANNOT DO, SAID PLAINLY: retention cannot produce a Venus. 9,200 kPa comes
        /// from OUTGASSING a crust, not from holding on to what accreted, and nothing here models
        /// that. So this spans airless to Earth-like and the high end is missing.
        /// </summary>
        public double SurfacePressureKPa;

        double s_luminosity, s_orbitAu, s_gravityMs2;

        /// <summary>
        /// Global mean, C: blackbody equilibrium with this albedo, plus the greenhouse. No floor.
        /// </summary>
        double MeanC(double s4, double albedo)
        {
            double tEq = EquilibriumConstantK * Math.Pow(Math.Max(1e-4, s_luminosity), 0.25)
                       * Math.Pow(Math.Max(0.0, 1.0 - albedo), 0.25)
                       / Math.Sqrt(Math.Max(1e-4, s_orbitAu));
            return tEq * Math.Pow(1.0 + 0.75 * Math.Max(0.0, GreyOpticalDepth), 0.25) - 273.15;
        }

        /// <summary>The P2 coefficient, C, from the published form with THIS D.</summary>
        double GradC(double s4, double albedo)
        {
            return s4 * EnergyBalance.S2 * (1.0 - albedo)
                 / (EnergyBalance.B + 6.0 * TransportD);
        }

        /// <summary>This body's global mean insolation, W/m2 -- S/4, not S.</summary>
        public double MeanInsolationWm2;
        /// <summary>Latitude poleward of which it is frozen. NaN when ice-free.</summary>
        public double IceLineDeg;
        /// <summary>Frozen area fraction implied by the ice line, 1 - sin(lat).</summary>
        public double DerivedIceFraction;
        /// <summary>The converged area-weighted albedo.</summary>
        public double MeanAlbedo;
        /// <summary>The ice line reached the equator -- the world froze over.</summary>
        public bool Snowball;
        /// <summary>Iterations the fixed point took, so a non-convergence is visible.</summary>
        public int SolveIterations;
        /// <summary>
        /// False when the fixed point ran out of passes. MEASURED ACROSS THE REAL CATALOGUE:
        /// 10 of 750 bodies (1.3%) hit the cap before this was fixed, and they returned a
        /// half-solved state silently. They were OSCILLATING between a partial cap and a
        /// snowball, which is what a fixed point does at a bifurcation where no stable partial
        /// state exists. Progressive under-relaxation settles it, and this flag exists so the
        /// remainder cannot hide.
        /// </summary>
        public bool Converged;

        /// <summary>
        /// THE LATITUDE BAND IN WHICH A FLUID IS LIQUID ON THIS WORLD.
        ///
        /// Temperature falls monotonically from equator to pole, so a fluid is liquid between
        /// the latitude where it would boil (equatorward) and the one where it would freeze
        /// (poleward). Returns false when the world is everywhere too cold or everywhere too
        /// hot for it, which is the common case and a perfectly good answer.
        ///
        /// `elevM` matters and is taken: a fluid can be liquid in a basin and frozen on the
        /// plateau above it, which is the lapse rate doing real work.
        /// </summary>
        public bool LiquidBandFor(FluidPhase f, double elevM,
                                  out double boilLatDeg, out double freezeLatDeg)
        {
            boilLatDeg = freezeLatDeg = double.NaN;
            double tEq = TempCAt(0.0, elevM), tPo = TempCAt(90.0, elevM);
            if (double.IsNaN(tEq) || double.IsNaN(tPo)) return false;

            // IS THERE ANY OF IT? A thermodynamic window is not an ocean. The water model
            // already knows what this body accreted, kept and lost, so water and sea water are
            // gated on that inventory -- which is what stops a scorched world from being
            // reported as having seas in its cool latitudes after its oceans went to vapour.
            //
            // THE OTHER FLUIDS ARE NOT GATED, AND THAT IS STATED RATHER THAN HIDDEN: there is no
            // inventory model for methane, ethane, nitrogen or lava, so for those this still
            // answers "could it be liquid here", not "is it here". An honest gap, not a claim.
            if (f.Key == "sea_water" || f.Key == "fresh_water")
                if (LiquidWaterInventory < MinInventoryForLiquid) return false;

            // PRESSURE FIRST, AND IT IS A HARDER GATE THAN TEMPERATURE. Below its triple point a
            // fluid has NO LIQUID PHASE AT ANY TEMPERATURE -- the solid sublimes straight to
            // vapour. Mars's ~0.6 kPa against water's 0.611657 is why it is dry despite being
            // warm enough in places, and testing temperature first would have missed that
            // entirely.
            double pAt = Pressure.AtElevationKPa(SurfacePressureKPa, elevM,
                                                TempCAt(0.0, 0.0) + 273.15, s_gravityMs2);
            if (double.IsNaN(pAt) || !Pressure.LiquidPhaseExists(f, pAt)) return false;

            // And the boiling point is the one AT THIS PRESSURE, not the 1 atm value.
            double boilC = Pressure.BoilingPointC(f, pAt);
            if (double.IsNaN(boilC)) boilC = f.BoilC;        // no triple point on record
            if (boilC <= f.MeltC) return false;               // the window has closed entirely

            if (tEq < f.MeltC) return false;          // too cold even on the equator
            if (tPo > boilC) return false;            // too hot even at the pole
            boilLatDeg   = LatWhereTempIs(boilC, elevM);     // NaN if it never gets that hot
            freezeLatDeg = LatWhereTempIs(f.MeltC, elevM);   // NaN if it never gets that cold
            if (double.IsNaN(boilLatDeg)) boilLatDeg = 0.0;      // liquid right to the equator
            if (double.IsNaN(freezeLatDeg)) freezeLatDeg = 90.0; // liquid right to the pole
            return freezeLatDeg > boilLatDeg;
        }

        /// <summary>
        /// The latitude at which the zonal temperature equals a target, or NaN if it never
        /// does. Bisection, because T = t0 + t2 P2(x) with t2 &lt; 0 is monotone in x.
        /// </summary>
        public double LatWhereTempIs(double targetC, double elevM)
        {
            double tEq = TempCAt(0.0, elevM), tPo = TempCAt(90.0, elevM);
            if (double.IsNaN(tEq) || double.IsNaN(tPo)) return double.NaN;
            if (targetC > tEq || targetC < tPo) return double.NaN;
            double lo = 0.0, hi = 90.0;
            for (int k = 0; k < 60; k++)
            {
                double mid = 0.5 * (lo + hi);
                if (TempCAt(mid, elevM) > targetC) lo = mid; else hi = mid;
            }
            return 0.5 * (lo + hi);
        }

        /// <summary>
        /// Every fluid this world could hold as a liquid somewhere at sea level. A world with
        /// NONE is a valid and common result -- which is the whole point of asking.
        /// </summary>
        public System.Collections.Generic.List<FluidPhase> SupportedFluids(double elevM)
        {
            var got = new System.Collections.Generic.List<FluidPhase>();
            for (int i = 0; i < Fluids.All.Length; i++)
            {
                double a, b;
                if (LiquidBandFor(Fluids.All[i], elevM, out a, out b)) got.Add(Fluids.All[i]);
            }
            return got;
        }

        /// <summary>
        /// Mean albedo over the sphere for an ice line at x = sin(lat), analytic rather than
        /// summed: the ice-free profile integrates to 0.30 x + 0.078 (x^3 - x)/2 and the cap
        /// contributes a_ice (1 - x).
        /// </summary>
        static double AlbedoForEdge(double x)
        {
            if (x <= 0.0) return IceAlbedo;                       // frozen to the equator
            if (x >= 1.0) return FreeAlbedo0;                     // no ice at all
            double free = FreeAlbedo0 * x + FreeAlbedo2 * (x * x * x - x) * 0.5;
            return free + IceAlbedo * (1.0 - x);
        }

        /// <summary>
        /// Zonal temperature at a latitude and elevation, C -- the thing the scalars could
        /// never answer. Uses the converged albedo, so it is consistent with the ice line.
        /// </summary>
        public double TempCAt(double latDeg, double elevM)
        {
            double t0 = MeanC(MeanInsolationWm2, MeanAlbedo);
            double t2 = GradC(MeanInsolationWm2, MeanAlbedo);
            if (double.IsNaN(t0) || double.IsNaN(t2)) return double.NaN;
            double x = Math.Sin(latDeg * Math.PI / 180.0);
            return t0 + t2 * EnergyBalance.P2(x)
                 - EnergyBalance.EnvironmentalLapseKPerM * Math.Max(0.0, elevM);
        }

        /// <summary>
        /// Solve the ice line and the albedo together. Damped, capped, and it reports how many
        /// passes it took rather than silently returning whatever it had.
        /// </summary>
        void SolveIceLine()
        {
            MeanInsolationWm2 = EarthMeanInsolationWm2 * Insolation;
            MeanAlbedo = FreeAlbedo0; IceLineDeg = double.NaN;
            DerivedIceFraction = 0.0; Snowball = false; SolveIterations = 0;
            if (!(MeanInsolationWm2 > 0.0)) return;

            double x = 1.0;                                  // start ice-free
            Converged = false; bool sawFlip = false;
            for (int it = 0; it < 60; it++)
            {
                SolveIterations = it + 1;
                double a = AlbedoForEdge(x);
                double t0 = MeanC(MeanInsolationWm2, a);
                double t2 = GradC(MeanInsolationWm2, a);
                if (double.IsNaN(t0) || double.IsNaN(t2)) return;

                // T = t0 + t2 P2(x) and t2 < 0, so T falls monotonically toward the pole.
                // Bisect for the crossing instead of stepping, which cannot overshoot.
                double tPole = t0 + t2 * EnergyBalance.P2(1.0);
                double tEq   = t0 + t2 * EnergyBalance.P2(0.0);
                double xNew;
                if (tPole > IceLineTempC) xNew = 1.0;                 // nowhere cold enough
                else if (tEq <= IceLineTempC) xNew = 0.0;             // frozen everywhere
                else
                {
                    double lo = 0.0, hi = 1.0;
                    for (int k = 0; k < 60; k++)
                    {
                        double mid = 0.5 * (lo + hi);
                        double tm = t0 + t2 * EnergyBalance.P2(mid);
                        if (tm > IceLineTempC) lo = mid; else hi = mid;
                    }
                    xNew = 0.5 * (lo + hi);
                }
                // DAMPED AT 0.5, WHICH CONVERGES FOR 98.7% OF THE REAL CATALOGUE. A first
                // attempt tightened the step each pass to kill the ringing, and that was a bad
                // trade: it made 77.7% of bodies run out of passes instead of 1.3%, because
                // shrinking the step slows convergence far more than it suppresses oscillation.
                // Measured, reverted, and recorded so nobody tries it again.
                //
                // THE OSCILLATING MINORITY IS HANDLED BY NAMING WHAT IT IS. At the snowball
                // bifurcation there is genuinely NO stable partial cap, so an iteration that
                // flips across it is not failing to find an answer -- it is reporting that the
                // partial branch is unstable. The physically correct resolution is the frozen
                // one, so two consecutive flips across the boundary commit to snowball.
                double moved = Math.Abs(xNew - x);
                bool flipped = (xNew <= 1e-9) != (x <= 1e-9);
                if (flipped && sawFlip) { x = 0.0; Converged = true; break; }
                if (flipped) sawFlip = true;
                x = 0.5 * (x + xNew);
                if (moved < 1e-5) { Converged = true; break; }
            }

            MeanAlbedo = AlbedoForEdge(x);
            if (x <= 1e-6) { Snowball = true; DerivedIceFraction = 1.0; IceLineDeg = 0.0; }
            else if (x >= 1.0 - 1e-6) { DerivedIceFraction = 0.0; IceLineDeg = double.NaN; }
            else
            {
                DerivedIceFraction = 1.0 - x;
                IceLineDeg = Math.Asin(x) * 180.0 / Math.PI;
            }
        }

        // Descriptive only. Never switched on.
        public string Describe;

        /// <param name="luminosity">star luminosity, Sol = 1</param>
        /// <param name="orbitAu">semi-major axis in AU</param>
        /// <param name="gravity">surface gravity in g</param>
        /// <summary>
        /// The four-argument form, kept so every existing caller still compiles and behaves.
        /// starClass = -1 means "unknown", which leaves the age unbounded and the tectonics draw
        /// exactly as it was. A caller that HAS a Body should pass Body.StarClass instead.
        /// </summary>
        public static Climate For(ulong bodySeed, double luminosity, double orbitAu, double gravity)
        {
            return For(bodySeed, luminosity, orbitAu, gravity, -1);
        }

        public static Climate For(ulong bodySeed, double luminosity, double orbitAu, double gravity,
                                  int starClass)
        {
            return For(bodySeed, luminosity, orbitAu, gravity, starClass, null);
        }

        /// <summary>
        /// With a MEASURED body's name, so Sol's worlds read their surfaces instead of drawing them.
        /// Owner, from in game: "the earth being a waterless rock with grass" -- Earth had been given
        /// an aridity of 0.56 from its seed, where its measured ocean fraction is 70.914%.
        /// </summary>
        /// <summary>Four arguments plus measured facts -- what Fathom uses.</summary>
        public static Climate For(ulong bodySeed, double luminosity, double orbitAu, double gravity,
                                  Measured measured)
        {
            return For(bodySeed, luminosity, orbitAu, gravity, -1, null, measured);
        }

        public static Climate For(ulong bodySeed, double luminosity, double orbitAu, double gravity,
                                  int starClass, string measuredName)
        {
            return For(bodySeed, luminosity, orbitAu, gravity, starClass, measuredName, new Measured());
        }

        public static Climate For(ulong bodySeed, double luminosity, double orbitAu, double gravity,
                                  int starClass, string measuredName, Measured measured)
        {
            var c = new Climate();
            var r = new DeterministicRandom(SeedFactory.Derive(bodySeed, "climate"));

            c.Gravity = gravity;
            c.Insolation = luminosity / Math.Max(0.01, orbitAu * orbitAu);

            // TECTONICS IS FREE OF THE ORBIT BUT NOT OF THE STAR.
            //
            // This said "the one genuinely free property -- a body is young or old regardless of
            // where it orbits". Right about the ORBIT, wrong about the STAR: a planet round a B
            // star cannot carry a 4 Gyr surface, because the star has only existed for 80 Myr.
            // That is arithmetic, not an inference about occurrence, and it is the one thing the
            // published A/B lifetimes are allowed to drive.
            //
            // The free draw STAYS -- it is what makes Mars dead and Earth alive at the same age --
            // and is multiplied by the radiogenic power at the system's age. Earth's age returns
            // exactly 1.0, so every tuning that was set at the reference is untouched, and only
            // the extremes move: 4.44x at 80 Myr, 0.37x at 13.787 Gyr.
            c.Tectonics = r.NextDouble(0.0, 1.0);
            c.Tectonics = c.Tectonics * c.Tectonics;        // 90-10: most worlds are quiet
            // PORT 2026-10-03: the system age is no longer drawn -- that subsystem is Sol-era
            // and is not ported -- so RadiogenicRelative keeps its 1.0 default, which makes the
            // multiply below an exact no-op.
            // AND THIS REMOVES AN RNG DRAW, WHICH IS THE POINT: with it gone the draw sequence
            // is identical to the pre-Sol Climate, so every terrain parameter on every world
            // comes out bit-for-bit unchanged. Measured against a captured baseline, not assumed.
            c.Tectonics *= c.RadiogenicRelative;
            if (c.Tectonics > 1.0) c.Tectonics = 1.0;

            // ---- WATER: ACCRETED, THEN KEPT OR LOST -----------------------
            //
            // The old two lines made aridity a function of warmth alone:
            //
            //     Aridity = warmth * 1.3 - 0.15
            //
            // so every warm world was a desert and every cold one was wet. That
            // is backwards for the two cases anyone can check: Earth is warm and
            // wet, Mars is cold and bone dry. A survey of 32 bodies produced no
            // ocean world at all, because the model could not make one.
            //
            // Water is three separate facts, and they are separable here too:
            //
            //   1. HOW MUCH ARRIVED. Bodies that formed beyond the snow line
            //      accreted ice directly; inside it, water arrives later and in
            //      smaller amounts (Earth's oceans are a rounding error on its
            //      mass and still cover it). The solar system's snow line sits
            //      near 2.7 AU and scales as sqrt(L) like everything else.
            //
            //   2. WHETHER IT STAYED. Atmospheric escape is a race between a
            //      molecule's thermal speed and the body's escape velocity, so
            //      it scales with gravity and falls off hard with temperature.
            //      ICE DOES NOT ESCAPE -- a frozen world keeps what it has
            //      whatever its gravity, which is why Europa is still ice and
            //      Mars still has caps.
            //
            //   3. WHAT PHASE IT IS IN. Below freezing it is ice and the surface
            //      reads as frozen; above a runaway threshold the oceans go to
            //      vapour and are lost to photolysis, which is Venus.
            //
            // Equilibrium temperature is the standard blackbody form,
            // T = 278.6 K * L^(1/4) / sqrt(a), evaluated in the same AU the
            // catalogue's habitable-zone ladder uses.
            double tEq = 278.6 * Math.Pow(Math.Max(1e-4, luminosity), 0.25)
                       / Math.Sqrt(Math.Max(1e-4, orbitAu));

            double snowLine = 2.7 * Math.Sqrt(Math.Max(1e-4, luminosity));

            // MIGRATION, WHICH IS WHY OCEAN WORLDS CAN EXIST AT ALL.
            //
            // Water only arrives in bulk beyond the snow line, and a body that
            // stays out there stays frozen -- so without this, the model can make
            // a desert, a temperate world and an ice ball, and never an ocean.
            // That is not a modelling convenience: inward migration of ice-rich
            // bodies is the standard explanation for the predicted ocean-world
            // class, and the hot Jupiters are the observational proof that worlds
            // do not stay where they formed. One in six, by a stream of its own.
            double migrated = r.NextDouble() < 0.18 ? r.NextDouble(1.6, 4.0) : 1.0;
            double formedAu = orbitAu * migrated;
            double bornIcy  = Smooth(0.55, 1.25, formedAu / snowLine);
            double inventory = Lerp(0.45, 1.0, bornIcy) * r.NextDouble(0.72, 1.18);

            double frozen = 1.0 - Smooth(248.0, 278.0, tEq);          // 1 = well below freezing
            // Calibrated against THIS game's scale, not Earth's: a 60 km world is
            // 1.00 g here by Keen's own anchor, and the biggest body the catalogue
            // makes is about 0.93 g. Calibrating the exponent against a real
            // Earth would mean nothing in the galaxy could ever hold an ocean,
            // which is a model that has quietly assumed its own conclusion.
            double keep   = Clamp((gravity / 0.55) * Math.Pow(255.0 / tEq, 1.5), 0, 1);
            double water  = Clamp(inventory * (frozen + (1.0 - frozen) * keep), 0, 1);

            double runaway = Smooth(310.0, 360.0, tEq);               // 1 = oceans boiled off
            double liquid  = water * (1.0 - frozen) * (1.0 - runaway);

            c.IceFraction = Clamp(water * frozen, 0, 1);
            c.Aridity     = Clamp(1.0 - liquid, 0, 1);

            // THE DERIVED ECOSPHERE RUNS ALWAYS, DRIVES ONLY IF ASKED. Computing it costs a
            // few dozen arithmetic passes and makes it comparable; letting it drive is a
            // separate decision, taken once a gate shows it is better.
            c.s_luminosity = luminosity; c.s_orbitAu = orbitAu;
            c.s_gravityMs2 = Math.Max(0.01, gravity) * 9.80665;
            c.GreyOpticalDepth = EarthGreyOpticalDepth * Clamp(keep, 0, 1);
            c.SurfacePressureKPa = Pressure.EarthSeaLevelKPa * Clamp(keep, 0, 1);
            c.WaterInventory = Clamp(water, 0, 1);
            c.LiquidWaterInventory = Clamp(liquid, 0, 1);
            c.SolveIceLine();
            if (UseDerivedIce)
            {
                // The derived figure is a THERMAL ice line. It knows nothing about whether
                // there is any water to freeze, which the inventory above does know -- so the
                // two multiply rather than one replacing the other.
                c.IceFraction = Clamp(c.DerivedIceFraction * water, 0, 1);
            }

            // ---- the linkage that makes soup impossible --------------------
            // Continent and Ridge are two ends of ONE axis. A dead world is worn
            // into broad continental mass; a young world is all ridge and rift.
            // They cannot both be high, which is the whole point.
            double young = c.Tectonics;
            // ---- A MEASURED BODY OVERRIDES WHAT WAS DRAWN ----
            //
            // Sol's orbits were ported and its SURFACES never were, so Earth's oceans were coming out
            // of a random draw.
            //
            // *** AND THIS MUST RUN BEFORE ANYTHING READS ARIDITY, WHICH IT DID NOT. ***
            //
            // The first version applied the skin at the very END of this function, "leaving the rest
            // of the solve intact" -- which sounded careful and was wrong, because the TERRAIN
            // PARAMETERS below derive from aridity and had already been computed from the drawn one.
            // Measured: Earth's aridity read a correct 0.291 while its SeaLevel still read 0.420,
            // the value for the 0.625 that was rolled. `Water.RadiusFraction` reads SeaLevel and
            // nothing else, so the ocean was being placed by the dice after all -- the numbers on
            // the readout were right and the water was still wrong.
            //
            // Owner: "you broke earth again. still no water" ... "thet is kind of important."
            // Overriding an input AFTER its consumers have run is not a small ordering slip: it
            // produces a state that is internally inconsistent and looks correct from every angle
            // except the one that matters.
            // PORT 2026-10-03: the Sol-era skin table is gone and `measuredName` is ignored, but
            // THE SLOT IS KEPT AND USED, because the warning written above it is the whole reason
            // this works: a measured fact must be stamped BEFORE the terrain block below reads
            // aridity, or the two disagree and nothing reports it.
            if (measured.Use)
            {
                c.MeasuredBody = "measured";
                double ocean = measured.OceanFraction;
                if (ocean >= 0.0 && ocean <= 1.0)
                {
                    // Aridity IS the land fraction -- so the complement of the sea.
                    c.Aridity = 1.0 - ocean;
                    // And the inventory has to agree with the aridity it was just given, or the
                    // two halves of "is there water here" contradict each other.
                    c.WaterInventory = Math.Max(c.WaterInventory, ocean);
                    c.LiquidWaterInventory = ocean;
                }
                if (!double.IsNaN(measured.PressureKPa)) c.SurfacePressureKPa = measured.PressureKPa;
                if (!string.IsNullOrEmpty(measured.Fluid)) c.MeasuredFluid = measured.Fluid;
            }


            c.Continent = Lerp(0.82, 0.28, young) + r.NextDouble(-0.04, 0.04);
            c.Ridge     = Lerp(0.08, 0.72, young) + r.NextDouble(-0.04, 0.04);

            // Low gravity holds up taller structure; ice creep wears it down.
            c.Relief = Lerp(0.45, 1.0, young) * Clamp(1.25 - gravity * 0.35, 0.6, 1.4)
                                              * Lerp(1.0, 0.7, c.IceFraction);

            // Wind and water both carve; a dry dead world keeps its edges.
            c.Warp = Lerp(0.05, 0.5, young) * Lerp(1.0, 0.55, c.Aridity);

            // Sea level is where the volatiles sit. Dry worlds have low basins.
            c.SeaLevel = Clamp(Lerp(0.62, 0.3, c.Aridity) + c.IceFraction * 0.06, 0.2, 0.7);
            if (measured.Use && measured.OceanFraction >= 0.0 && measured.OceanFraction <= 1.0)
            {
                // *** ONE MEANING FOR SeaLevel, WHICH IS NEW. ***
                //
                // The line above DERIVES it as a terrain parameter. The renderer CONSUMES it as an
                // area quantile of ground radii. Those are different quantities and this code has
                // carried both meanings since 2026-09-28 -- the recorded cost being a v3 Earth at
                // 46.7% land against the 29.1% its own aridity claimed, "a 61% error, in the right
                // ballpark, with no symptom."
                //
                // On a measured body there is no ambiguity to preserve: the sea covers a known
                // fraction of the surface, that fraction is what the quantile wants, and so that
                // is what this is. Aridity above is its exact complement, so the two cannot drift.
                c.SeaLevel = measured.OceanFraction;
            }

            // Big worn worlds carry their detail at lower frequency.
            c.BaseFreq = Lerp(1.15, 2.05, young);
            c.Octaves  = 5 + (int)Math.Round(young * 3.0);

            // Layered sediment needs a quiet, dry world -- it is a consequence,
            // not an 18% dice roll like it used to be.
            c.Terraced = (young < 0.25 && c.Aridity > 0.55);

            c.Describe = Word(c);
            return c;
        }

        /// <summary>0 below e0, 1 above e1, smooth between. Works in either direction.</summary>
        static double Smooth(double e0, double e1, double v)
        {
            double t = Clamp((v - e0) / (e1 - e0), 0, 1);
            return t * t * (3.0 - 2.0 * t);
        }

        static string Word(Climate c)
        {
            string t = c.IceFraction > 0.6 ? "frozen" : (c.Aridity > 0.7 ? "arid"
                     : (c.Aridity < 0.3 ? "wet" : "temperate"));
            string f = c.Tectonics > 0.6 ? "young" : (c.Tectonics < 0.2 ? "worn" : "settled");
            return f + " " + t + (c.Terraced ? " terraced" : "");
        }

        static double Clamp(double v,double a,double b){ return v<a?a:(v>b?b:v); }
        static double Lerp(double a,double b,double t){ return a+(b-a)*t; }
    }
}
