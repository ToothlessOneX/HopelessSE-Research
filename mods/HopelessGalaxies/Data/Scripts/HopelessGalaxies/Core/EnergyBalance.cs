// TRANSPLANTED FROM hopeless-sol/src/Core/EnergyBalance.cs, 2026-09-27.
//
// THE FIRST ECOSPHERE FILE IN v3. Owner: "lets start testing by wiring functions directly
// into the planet generation within procsys v3. I see sol becoming a fight that we will
// return to in the future." and "We will need to completely restructure planet generation
// and I except that."
//
// WHY A COPY AND NOT A REFERENCE. v3 is the product and will be public; hopeless-sol is the
// private support harness it was always meant to be. v3 cannot depend on a private plugin, so
// the physics has to live here. THE COST IS DRIFT -- two copies of one relation is how the
// wrong one gets used, and this project has already been bitten by exactly that (Hydraulics
// carries the scar: "Two width relations in one codebase is how the wrong one gets used, and
// it already happened"). So this file is a FAITHFUL copy: only the namespace and this header
// differ, so a diff against the original stays short and readable. Anything that changes the
// physics must change BOTH or neither.
//
// WHAT IT BUYS v3 IMMEDIATELY. Climate.For derives a planet's state from luminosity, orbit and
// gravity -- well reasoned, but every output is a GLOBAL SCALAR off a blackbody equilibrium
// temperature with no greenhouse, no latitude and no seasons. This gives T(latitude, elevation)
// from a solar constant and an albedo, which is the difference between a planet having an "ice
// fraction" and having an ice LINE at a latitude that terrain, biomes and materials can read.
//
// It has no dependencies -- not on ZonalLand, not on any Earth dataset -- which is why it is
// the right first piece to move.

// THE SURFACE TEMPERATURE FIELD -- Layer 4 of THE-CHAIN.md, the keystone.
//
// Eleven built-and-gated systems wait on this: Penman, Budyko, Soil, Koppen,
// Miami NPP, the treeline contour, ocean density, the ice edge, karst
// dissolution. Without a temperature at a place, none of them can be asked
// anything.
//
// THE MODEL IS NORTH'S, AND EVERY COEFFICIENT IN IT WAS MEASURED BY SATELLITE.
// North (1981), "Energy Balance Climate Models", Rev. Geophys. 19:91, quoting
// North & Coakley (1979):
//
//   "On the basis of data from the northern hemisphere [North and Coakley,
//    1979] we find that A = 203.3 W m-2 and B = 2.09 W m-2 C-1 gives the best
//    fit between the fluxes calculated using (7) and those observed."
//
//   "By taking the observed value for T2 (-28.0 C) we compute D = 0.649
//    W m-2 C-1, or, in dimensionless form, D/B = 0.310."
//
// Outgoing longwave is linearised as I = A + B T -- Budyko's (1969) form, fitted
// to observed fluxes, not assumed. D is the diffusive heat transport, and it is
// calibrated on ONE measured row (the observed pole-to-equator contrast), which
// is this project's stated method everywhere else.
//
// The steady two-mode solution on x = sin(latitude), with P2 = (3x^2 - 1)/2:
//
//     T(x) = T0 + T2 P2(x)
//     T0 = (S0 (1-a) - A) / B
//     T2 = S0 S2 (1-a) / (B + 6D)         6 is the P2 eigenvalue of the
//                                          diffusion operator, not a fit
//
// S2 = -0.482 is the P2 component of the annual-mean insolation distribution --
// geometry of a tilted spinning sphere, not a tuned number.
//
// *** WHAT IT GETS RIGHT, AND IT IS THE NUMBER THAT MATTERS MOST ***
//
//     T0 = +15.72 C  against an observed global mean of +15.0 C
//
// from the solar constant (itself derived to 0.01% in Insolation.cs), Earth's
// measured Bond albedo, and two satellite-fitted constants. Nothing tuned.
//
// *** AND WHAT IT GETS WRONG, WHICH IS MORE USEFUL ***
//
//     latitude   derived   observed
//        0        25.2 C     26 C
//       30        18.1       20
//       45        11.0       12
//       60         3.8        0
//       90        -3.3      -16        <-- THIRTEEN DEGREES TOO WARM
//
// Right through the tropics and mid-latitudes, and far too warm at the pole.
// The derived T2 is -19.0 C against North's observed -28.0 C.
//
// THE CAUSE IS NAMED AND IT IS NOT A MYSTERY: this uses ONE albedo, 0.306,
// everywhere. The real poles are ice, near 0.6, which reflects more, cools
// further, and makes more ice -- the ICE-ALBEDO FEEDBACK, the oldest result in
// energy balance modelling and the reason these models were built. Until albedo
// is a field rather than a number, the gradient will be too weak, and the gate
// ASSERTS that shortfall so it cannot be quietly tuned away.
//
// SolClimate already computes the ice edge. That is where the albedo field
// comes from, and it closes this gap without a new coefficient.

using System;

namespace HopelessGalaxies.Core
{
    public static class EnergyBalance
    {
        /// <summary>Outgoing longwave intercept, W/m2. North &amp; Coakley (1979),
        /// fitted to observed northern-hemisphere fluxes.</summary>
        public const double A = 203.3;

        /// <summary>Outgoing longwave slope, W/m2/C. Same fit.</summary>
        public const double B = 2.09;

        /// <summary>Diffusive heat transport, W/m2/C. North (1981), calibrated on
        /// the OBSERVED T2 of -28.0 C. D/B = 0.310.</summary>
        public const double D = 0.649;

        /// <summary>P2 component of the annual-mean insolation of a sphere with
        /// Earth's obliquity. Geometry, not a fit.</summary>
        public const double S2 = -0.482;

        /// <summary>Legendre P2 on x = sin(latitude).</summary>
        public static double P2(double x) { return 0.5 * (3.0 * x * x - 1.0); }

        /// <summary>Global mean surface temperature, C. Earth: +15.72 against an
        /// observed +15.0.</summary>
        public static double GlobalMeanC(double meanInsolationWm2, double albedo)
        {
            if (!(meanInsolationWm2 > 0.0) || albedo < 0.0 || albedo >= 1.0) return double.NaN;
            return (meanInsolationWm2 * (1.0 - albedo) - A) / B;
        }

        /// <summary>The P2 amplitude -- how much colder the pole is than the mean.
        /// Earth: -19.0 C derived against North's observed -28.0, the gap being
        /// the ice-albedo feedback this does not yet carry.</summary>
        public static double GradientC(double meanInsolationWm2, double albedo)
        {
            if (!(meanInsolationWm2 > 0.0) || albedo < 0.0 || albedo >= 1.0) return double.NaN;
            return meanInsolationWm2 * S2 * (1.0 - albedo) / (B + 6.0 * D);
        }

        /// <summary>Zonal mean surface temperature at a latitude, C.</summary>
        public static double SurfaceTempC(double meanInsolationWm2, double albedo,
                                          double latitudeDeg)
        {
            double t0 = GlobalMeanC(meanInsolationWm2, albedo);
            double t2 = GradientC(meanInsolationWm2, albedo);
            if (double.IsNaN(t0) || double.IsNaN(t2)) return double.NaN;
            double x = Math.Sin(latitudeDeg * Math.PI / 180.0);
            return t0 + t2 * P2(x);
        }

        // ---- THE ALBEDO FIELD, AND WHAT IT ACTUALLY BUYS -------------------
        //
        // The uniform-albedo model above leaves the equator-to-pole contrast
        // 13.5 C too weak, and the first version of the gate asserted that the
        // cause was the ICE-ALBEDO FEEDBACK. IT WAS BUILT AND MEASURED
        // 2026-09-27, AND THAT ASSERTION WAS TOO STRONG.
        //
        // With SolClimate's ice edge for Earth -- 15.7 million km2 of permanent
        // ice with an edge at 75.7 deg, derived from published ice area -- and a
        // standard snow/ice albedo of 0.60, with the ice-free albedo set so the
        // AREA-WEIGHTED mean is still the measured Bond albedo of 0.306:
        //
        //                        T0 (C)    T2 (C)   equator-to-pole
        //   uniform albedo        15.72    -19.02        28.5 C
        //   with the ice cap      16.43    -21.22        31.8 C
        //   observed              15.00    -28.00        42.0 C
        //
        //   *** THE GRADIENT GAP CLOSES BY 2.20 C OF 8.98 C -- 24%. ***
        //
        // A quarter. Permanent ice is real and it is not the main term, and
        // saying otherwise would have been an assumption dressed as a finding.
        // What the rest is, honestly: SEASONAL SNOW covers far more ground than
        // permanent ice -- northern-hemisphere winter snow reaches into the
        // forties -- and CLOUD is the largest albedo term on this planet and is
        // thicker at high latitudes. Neither exists here yet.
        //
        // NOTE THE SIGN ON T0: adding the cap made the global mean slightly
        // WORSE, 15.72 -> 16.43 against an observed 15.0. That is correct
        // physics, not a bug. Concentrating the reflection at the poles puts it
        // where the sunlight is weakest, so the planet as a whole absorbs MORE.
        // A model that had been tuned to the global mean would have hidden this.
        //
        // The projection: with co-albedo a(x) = a0 + a2 P2(x) and insolation
        // S(x) = S0(1 + S2 P2(x)), the product's first two modes are
        //     P0:  S0 (a0 + S2 a2 / 5)
        //     P2:  S0 (a2 + S2 a0 + (2/7) S2 a2)
        // from P2^2 = 1/5 P0 + 2/7 P2 + 18/35 P4. Legendre algebra, not fits.

        /// <summary>Snow and ice albedo. Standard value; the ice-free albedo is
        /// then FORCED by the requirement that the area-weighted mean equal the
        /// measured Bond albedo, so only one number is chosen here.</summary>
        public const double IceAlbedo = 0.60;

        /// <summary>The ice-free albedo implied by a measured planetary albedo
        /// and an ice cap of this extent. Not a free parameter.</summary>
        public static double IceFreeAlbedo(double meanAlbedo, double capAreaFraction)
        {
            if (capAreaFraction >= 1.0) return meanAlbedo;
            return (meanAlbedo - capAreaFraction * IceAlbedo) / (1.0 - capAreaFraction);
        }

        static double IntP2(double x) { return (x * x * x - x) * 0.5; }

        /// <summary>P0 and P2 components of the co-albedo for a polar ice cap
        /// whose edge is at sin(latitude) = xEdge.</summary>
        public static void CoAlbedoModes(double meanAlbedo, double xEdge,
                                         out double a0, out double a2)
        {
            double cap = 1.0 - xEdge;
            double aFree = 1.0 - IceFreeAlbedo(meanAlbedo, cap);
            double aIce  = 1.0 - IceAlbedo;
            a0 = aFree * xEdge + aIce * (1.0 - xEdge);
            a2 = 5.0 * (aFree * (IntP2(xEdge) - IntP2(0.0))
                      + aIce  * (IntP2(1.0)   - IntP2(xEdge)));
        }

        /// <summary>Global mean with a polar ice cap.</summary>
        public static double GlobalMeanCappedC(double meanInsolationWm2, double meanAlbedo,
                                               double xEdge)
        {
            double a0, a2; CoAlbedoModes(meanAlbedo, xEdge, out a0, out a2);
            return (meanInsolationWm2 * (a0 + S2 * a2 / 5.0) - A) / B;
        }

        /// <summary>Gradient with a polar ice cap. Earth: -21.22 C against an
        /// observed -28.0, so 24% of the shortfall and no more.</summary>
        public static double GradientCappedC(double meanInsolationWm2, double meanAlbedo,
                                             double xEdge)
        {
            double a0, a2; CoAlbedoModes(meanAlbedo, xEdge, out a0, out a2);
            return meanInsolationWm2 * (a2 + S2 * a0 + (2.0 / 7.0) * S2 * a2) / (B + 6.0 * D);
        }

        /// <summary>Zonal mean temperature with the ice cap in place, C.</summary>
        public static double SurfaceTempCappedC(double meanInsolationWm2, double meanAlbedo,
                                                double xEdge, double latitudeDeg)
        {
            double t0 = GlobalMeanCappedC(meanInsolationWm2, meanAlbedo, xEdge);
            double t2 = GradientCappedC(meanInsolationWm2, meanAlbedo, xEdge);
            if (double.IsNaN(t0) || double.IsNaN(t2)) return double.NaN;
            double x = Math.Sin(latitudeDeg * Math.PI / 180.0);
            return t0 + t2 * P2(x);
        }

        /// <summary>
        /// Temperature at a place, with elevation. The ENVIRONMENTAL lapse rate
        /// is 6.5 K/km -- Biosphere.cs already establishes that this, not the
        /// adiabatic rate, is what a mountainside feels, because it stands in the
        /// atmosphere rather than rising through it. Using the saturated
        /// adiabatic over-predicted treelines by about 25%.
        /// </summary>
        public const double EnvironmentalLapseKPerM = 0.0065;

        public static double SurfaceTempC(double meanInsolationWm2, double albedo,
                                          double latitudeDeg, double elevationM)
        {
            double t = SurfaceTempC(meanInsolationWm2, albedo, latitudeDeg);
            return double.IsNaN(t) ? t : t - EnvironmentalLapseKPerM * Math.Max(0.0, elevationM);
        }
    }
}
