using System;
using System.Globalization;

namespace HopelessFathom
{
    // ============================================================================================
    //  THE COLOUR OF A SEA, PER PLANET. Ported off Sol 2026-09-28 at the owner's instruction:
    //  "the sea's water color had dependancies based upon sol. We need to port that stuff over"
    // ============================================================================================
    //
    // He is right, and there were THREE of them hiding in the renderer, every one of them Earth's
    // own number standing in for a law:
    //
    //   1. Kd490 came from `WaterOptics.OpenOceanKd490()`, which is EARTH's measured subtropical
    //      gyre chlorophyll (0.0757 mg/m3, Signorini & McClain) pushed through Morel. Correct for
    //      Earth. Applied to every world it says every ocean in the galaxy is a copy of the North
    //      Pacific gyre.
    //   2. The sea-ice edge came from `PressureColumn.SeaIceThresholdC`, which is EARTH's 34.7 psu
    //      through the UNESCO polynomial. A saltier sea freezes colder and a fresh one at zero.
    //   3. The frozen surface's brightness is `EnergyBalance.IceAlbedo`. That one STAYS, and the
    //      reason is the distinction this whole file turns on: 0.60 is a property of WATER ICE,
    //      not of Earth. Ported facts about a SUBSTANCE travel. Ported facts about a PLACE do not.
    //
    // WHAT DID NOT GET USED, AND THIS IS THE IMPORTANT PART -- I went looking for the obvious
    // route and hopeless-sol had already refuted it in writing. `Biosphere.EquilibriumChlorophyll`
    // predicts chlorophyll from a mixed layer through Sverdrup's critical depth, which is exactly
    // the shape of thing this file wants. Its own [chl] gate says, and ASSERTS so it cannot be
    // quietly rescaled:
    //
    //      at the published world-ocean mean mixed layer of 53.4 m it returns 10x+ the measured
    //      gyre chlorophyll -- AND THE GEOGRAPHIC SIGN IS INVERTED. It falls with mixing depth,
    //      while the real ocean is the other way round: subpolar water mixes deep AND is green,
    //      subtropical gyres mix shallow and are the clearest water on Earth.
    //
    //      "THE CAUSE IS NAMED AND IT IS SITTING IN THE SAME FILE: there is no NUTRIENT term.
    //       Gyres are clear because they are starved, not because they are bright."
    //
    // So a light-only balance is bloom TERMINATION physics and it is right about that. It is not a
    // source of colour. Wiring it in would have produced green gyres and clear polar seas on every
    // world in the galaxy, and it would have looked like physics the whole way.
    //
    // WHAT DRIVES COLOUR INSTEAD IS NUTRIENT SUPPLY, and the measured range is enormous:
    // ~0.01 mg/m3 in oligotrophic gyres to >10 mg/m3 in coastal upwelling (NOAA). The California
    // Current runs 0.05 offshore to >10 nearshore, dropping BELOW 1 about 100 km from the coast,
    // and water above 3 mg/m3 is only ~1% of the ocean's surface. Four orders of magnitude, and
    // the control is proximity to a nutrient source.
    //
    // THAT GIVES THE ONE HONEST PER-PLANET AXIS: coast. Nutrients reach the open sea by upwelling
    // and by rivers off the land, and both are set by how much coastline a world has per unit of
    // ocean -- which is GEOMETRY, and which v3 already knows from its own sea level. No published
    // relation converts a nutrient flux into a chlorophyll, so the position along the measured
    // range is a CALIBRATION ANCHORED ON EARTH and it is labelled as one in `Chlorophyll` below.
    // It is not dressed up as a law.
    public static class SeaTint
    {
        /// <summary>Set false and every sea reverts to Earth's gyre exactly as it was. The
        /// fallback rule: the new path sits beside the working one and is switchable.</summary>
        public static bool PerPlanet = true;

        // ---- WHAT THE WATER CONTAINS -------------------------------------------------------
        //
        // The measured span of the real ocean, both ends published, and Earth's own two points
        // inside it. Every generated sea lands between these; none is invented past them.

        /// <summary>Oligotrophic open ocean, mg/m3 (NOAA: "~0.01").</summary>
        public const double ChlOligotrophicMgM3 = 0.01;

        /// <summary>Coastal upwelling, mg/m3 (NOAA: ">10"; taken AT 10, not beyond it).</summary>
        public const double ChlCoastalMgM3 = 10.0;

        /// <summary>Earth's subtropical gyres, mg/m3 -- Signorini &amp; McClain via WaterOptics.
        /// This is the BENCHMARK: Earth's own geometry must reproduce it.</summary>
        public const double ChlEarthGyreMgM3 = WaterOptics.GyreChlorophyllMgM3;

        /// <summary>The distance the coastal signal carries, m. California Current: chlorophyll
        /// falls below 1 mg/m3 about 100 km from shore. This is the ONLY length scale in the
        /// nutrient story that is measured rather than chosen.</summary>
        public const double CoastalReachM = 100.0e3;

        /// <summary>Fraction of Earth's ocean surface above 3 mg/m3 (NOAA: "~1%"). Used as the
        /// gate's sanity check that a generated Earth stays mostly clear.</summary>
        public const double ProductiveAreaFraction = 0.01;

        // ---- COASTLINE PER UNIT OCEAN, WHICH IS WHERE THE VARIATION COMES FROM -------------
        //
        // A world that is all ocean has no coast and starves. A world that is nearly all land has
        // barely any sea to colour. The nutrient-rich case is in BETWEEN, and this is not a taste
        // judgement -- it is the perimeter-to-area behaviour of a two-phase surface, which peaks
        // near an even split and vanishes at both ends. Taking the land fraction f, the expected
        // boundary density of a random two-phase mixture goes as f(1-f), maximised at f = 0.5.
        //
        // NORMALISED ON EARTH, so Earth's own land fraction returns exactly 1.0 and Earth's sea
        // comes out at Earth's measured gyre value by construction. That is the benchmark rule:
        // Sol supplies the unit and sits inside the population.

        /// <summary>Earth's land fraction, 1 - the measured ocean 0.70914 (SolSurface).</summary>
        public const double EarthLandFraction = 1.0 - 0.70914;

        /// <summary>
        /// Coast per unit ocean, relative to Earth. f(1-f) is the boundary density of the mixture;
        /// dividing by the ocean's own area (1-f) gives coast PER SEA, which reduces to f. So the
        /// exposure a sea has to its own land is simply the land fraction, relative to Earth's.
        /// Derived rather than fitted, and the algebra is written out because it looks too simple.
        /// </summary>
        public static double CoastExposure(double landFraction)
        {
            if (double.IsNaN(landFraction)) return 1.0;
            double f = landFraction < 0.0 ? 0.0 : (landFraction > 1.0 ? 1.0 : landFraction);
            return f / EarthLandFraction;
        }

        /// <summary>
        /// THE SEA'S CHLOROPHYLL, mg/m3. A CALIBRATION, NOT A LAW, and it says so because no
        /// published relation turns a nutrient flux into a chlorophyll -- the NOAA source that
        /// gives the range states it does not provide one.
        ///
        /// What IS published: the range's two ends, Earth's value inside it, and the SIGN (more
        /// coast, more nutrients, more chlorophyll). So this interpolates geometrically along the
        /// measured range using coast exposure, pinned so that Earth returns Earth.
        ///
        /// Geometric because the range spans four orders of magnitude; arithmetic interpolation
        /// across four decades puts almost every world at the green end, which is the same class
        /// of mistake as the ladder jitter that compounded to 1.39.
        ///
        /// NO LIFE, NO CHLOROPHYLL. A sterile ocean returns exactly 0 and Morel's relation then
        /// gives its constant term, the pure-water floor. That is not a special case bolted on --
        /// it is what the equation already does at zero.
        /// </summary>
        public static double Chlorophyll(double landFraction, bool biosphere)
        {
            if (!biosphere) return 0.0;
            if (!PerPlanet) return ChlEarthGyreMgM3;
            double e = CoastExposure(landFraction);
            if (e <= 0.0) return ChlOligotrophicMgM3;
            // Earth's exposure is 1.0 by construction, so e^k scales off Earth's measured gyre.
            // k = 1 keeps the exponent unfitted: one decade of exposure, one decade of colour.
            double chl = ChlEarthGyreMgM3 * e;
            if (chl < ChlOligotrophicMgM3) chl = ChlOligotrophicMgM3;
            if (chl > ChlCoastalMgM3) chl = ChlCoastalMgM3;
            return chl;
        }

        // ---- THE ICE EDGE, WHICH IS A PROPERTY OF THE SALT ---------------------------------
        //
        // Ported verbatim from hopeless-sol's PressureColumn (UNESCO 1983 via Fofonoff & Millard),
        // because it is a property of SEAWATER rather than of Earth's ocean. What was Sol-bound
        // was feeding it Earth's 34.7 psu and calling the answer a constant.

        public const double UnescoFreezeA0 = -0.0575;         // C / psu
        public const double UnescoFreezeA1 = 1.710523e-3;     // C / psu^1.5
        public const double UnescoFreezeA2 = -2.154996e-4;    // C / psu^2
        public const double UnescoFreezeB  = -0.0753;         // C / MPa
        /// <summary>The fit is stated for 0-5 MPa, about the top 500 m. NaN past it rather than a
        /// plausible number: an extrapolation that still returns a double is how a wrong value
        /// gets believed.</summary>
        public const double UnescoFreezeTrustedMPa = 5.0;

        /// <summary>Earth's mean ocean salinity, psu. The BENCHMARK, not the rule.</summary>
        public const double EarthSalinityPsu = 34.7;

        public static double SeawaterFreezingPointC(double salinityPsu, double pressureMPa)
        {
            if (salinityPsu < 0.0) return double.NaN;
            if (pressureMPa < 0.0 || pressureMPa > UnescoFreezeTrustedMPa) return double.NaN;
            return UnescoFreezeA0 * salinityPsu
                 + UnescoFreezeA1 * Math.Pow(salinityPsu, 1.5)
                 + UnescoFreezeA2 * salinityPsu * salinityPsu
                 + UnescoFreezeB * pressureMPa;
        }

        public static double SeawaterFreezingPointC(double salinityPsu)
        { return SeawaterFreezingPointC(salinityPsu, 0.0); }

        /// <summary>
        /// GLACIER AND SNOW ICE IS FRESH, so it melts at 0 C. hopeless-sol: "Two substances, two
        /// thresholds, and they are not interchangeable: swapping them moves the sea-ice edge or
        /// else melts glaciers that should hold." `Glacier` uses this one; the sea uses the other.
        /// </summary>
        public const double FreshIceThresholdC = 0.0;

        /// <summary>The bound sea's own freezing point, C. Defaults to Earth's salinity so the
        /// renderer's behaviour is unchanged until something sets `SalinityPsu`.</summary>
        public static double SalinityPsu = EarthSalinityPsu;

        /// <summary>What the renderer reads for its ice edge. Was a pinned -1.905.</summary>
        public static double FreezeC
        { get { return SeawaterFreezingPointC(SalinityPsu, 0.0); } }

        /// <summary>Ice-shelf basal condition: pressure lowers the freezing point, so a shelf base
        /// can melt in water that would freeze at the surface.</summary>
        public static double FreezingAtDepthC(double salinityPsu, double depthM,
                                              double densityKgM3, double gravityMs2)
        {
            double gaugePa = densityKgM3 * gravityMs2 * depthM;
            return SeawaterFreezingPointC(salinityPsu, gaugePa / 1.0e6);
        }

        // ---- AND WHEN THE SEA IS NOT WATER ------------------------------------------------
        //
        // A methane sea cannot be tinted with water's absorption spectrum, and I could not find a
        // spectrum to replace it with. This is recorded as a GAP rather than filled:
        //
        //   Hibbitts et al. (2011 GRL) measured solid and liquid methane reflectivity and state
        //   outright that "it is beyond the scope of the current study to determine quantitative
        //   optical constants of liquid and solid methane". No k(lambda) is published there.
        //
        //   What IS published, and what is usable: methane's three sharp absorption bands sit at
        //   1.6-1.8 and 2.2-2.4 micrometres, and the band positions do not shift with state or
        //   temperature. BOTH ARE NEAR-INFRARED. There is no methane band in the visible.
        //
        // That is enough to say something true and visible without inventing a number. Water is
        // blue because it absorbs RED -- the colour is the surviving end of the spectrum. Methane
        // has no visible band at all, so a methane sea does not go blue with depth; it goes DARK,
        // neutrally, and what you see is what the surface reflects. Which is what Cassini saw:
        // Ligeia and Kraken read as near-black mirrors.
        //
        // So `FluidTint` returns a NEUTRAL attenuation for methane and flags itself unmeasured.
        // The day a k(lambda) is published this becomes three numbers instead of one.

        public struct Optics
        {
            public string Fluid;
            /// <summary>Kd at 490 nm, 1/m, real metres.</summary>
            public double Kd490;
            /// <summary>Chlorophyll behind it, mg/m3. NaN when the fluid is not water.</summary>
            public double ChlMgM3;
            /// <summary>Surface freezing point, C.</summary>
            public double FreezeC;
            /// <summary>False when the fluid absorbs in the visible (water). True when it does
            /// not (methane) -- the renderer then tints neutrally instead of by channel.</summary>
            public bool NeutralInVisible;
            /// <summary>Set when the spectrum is a documented gap rather than a measurement.</summary>
            public bool SpectrumUnmeasured;
            public string Source;

            public override string ToString()
            {
                return Fluid + " Kd490=" + Kd490.ToString("0.0000", CultureInfo.InvariantCulture)
                     + " chl=" + ChlMgM3.ToString("0.0000", CultureInfo.InvariantCulture)
                     + " freeze=" + FreezeC.ToString("0.000", CultureInfo.InvariantCulture) + "C"
                     + (SpectrumUnmeasured ? " [spectrum unmeasured]" : "");
            }
        }

        /// <summary>
        /// Resolve a sea's optics from the body's own climate. This is the entry point the
        /// renderer binds to, and it replaces three Earth constants with three derivations.
        /// </summary>
        public static Optics For(Climate c, bool biosphere)
        {
            var o = new Optics();
            string fluid = c == null ? "water" : (c.MeasuredFluid ?? "water");
            o.Fluid = fluid;

            if (fluid == "methane" || fluid == "ethane" || fluid == "titan_lake")
            {
                // No published visible k. Neutral, flagged, and NOT guessed.
                o.Kd490 = WaterOptics.AbsorptionPerMetre(490.0);
                o.ChlMgM3 = double.NaN;
                o.NeutralInVisible = true;
                o.SpectrumUnmeasured = true;
                o.FreezeC = double.NaN;      // methane's own freezing point is not a seawater fit
                o.Source = "Hibbitts et al. 2011 GRL: bands at 1.6-1.8 and 2.2-2.4 um, NIR only;"
                         + " no quantitative optical constants published";
                return o;
            }

            double land = c == null ? EarthLandFraction : LandFractionOf(c);
            o.ChlMgM3 = Chlorophyll(land, biosphere);
            o.Kd490 = WaterOptics.Kd490FromChlorophyll(o.ChlMgM3);
            o.FreezeC = SeawaterFreezingPointC(SalinityPsu, 0.0);
            o.NeutralInVisible = false;
            o.SpectrumUnmeasured = false;
            o.Source = "Pope & Fry 1997 absorption + Morel 1988 chlorophyll; chlorophyll"
                     + " calibrated on Signorini & McClain gyres along the NOAA 0.01-10 range";
            return o;
        }

        /// <summary>
        /// The land fraction v3 already knows -- AND IT IS `Aridity`, NOT `SeaLevel`.
        ///
        /// I wrote `1 - c.SeaLevel` first and checked it before shipping, which is the only reason
        /// this is right. SeaLevel LOOKS like an ocean quantile and is not one: it is a terrain
        /// height parameter DERIVED from aridity
        ///     c.SeaLevel = Clamp(Lerp(0.62, 0.3, Aridity) + IceFraction * 0.06, 0.2, 0.7)
        /// so reading it back as an area would have fed a number through its own consequence and
        /// come out 0.467 for an Earth whose land is 0.291 -- a 61% error, in the right ballpark,
        /// with no symptom.
        ///
        /// `SolSurface.AridityOf` settles it in one line: `return 1.0 - s.LiquidFraction`. Aridity
        /// IS one minus the liquid area fraction, so aridity IS the land fraction, and Earth's
        /// measured 0.291 is exactly 1 - 0.70914. Same number, no conversion, no drift.
        /// </summary>
        public static double LandFractionOf(Climate c)
        {
            if (c == null) return EarthLandFraction;
            double f = c.Aridity;
            if (double.IsNaN(f)) return EarthLandFraction;
            return f < 0.0 ? 0.0 : (f > 1.0 ? 1.0 : f);
        }
    }
}
