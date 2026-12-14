// SURFACE PRESSURE, AND THE REASON MARS IS DRY.
//
// The fluid windows in Fluids.cs were temperature-only, and the gate said so: boiling points
// were 1 atm values on a model with no atmosphere, so a thin world was told it could hold water
// when it cannot. This closes that, and the mechanism is sharper than "boiling point falls".
//
// A FLUID HAS NO LIQUID PHASE AT ALL BELOW ITS TRIPLE POINT. Not a narrowed window -- none.
// Below that pressure the solid sublimes straight to vapour at every temperature. Mars's mean
// surface pressure is about 0.6 kPa and water's triple point is 0.611657 kPa, so Mars sits
// almost exactly ON it. That is the real reason there is no liquid water there, and it is a
// PRESSURE fact, not a temperature one -- parts of Mars are warm enough.
//
// THE TRIPLE POINTS, LOOKED UP (Wikipedia triple point table):
//     water      273.16 K   0.611657 kPa
//     methane     90.68 K   11.7 kPa
//     ethane      89.89 K   0.0011 kPa
//     nitrogen    63.18 K   12.6 kPa
//
// AND THAT ORDERING IS A GAMEPLAY FACT, NOT A FOOTNOTE. Methane and nitrogen need TWENTY TIMES
// the pressure water does, so a cold world with a thin atmosphere gets no methane lakes however
// cold it is -- while ethane needs almost nothing and is the easy outer fluid. Titan's 147 kPa
// clears all of them, which is why it has the lakes it has.
using System;

namespace HopelessGalaxies.Core
{
    public static class Pressure
    {
        public const double EarthSeaLevelKPa = 101.325;

        /// <summary>Universal gas constant, J/mol/K, and a mean molar mass for air-like gas.</summary>
        public const double RGas = 8.314462618;
        public const double MolarMassAir = 0.0289644;      // kg/mol, dry air

        /// <summary>
        /// SCALE HEIGHT FROM THE BODY'S OWN TEMPERATURE AND GRAVITY: H = R T / (M g). Earth at
        /// 288 K and 9.81 gives 8.4 km, which is the textbook figure. Derived rather than
        /// transplanted, because a low-gravity or cold world has a very different one and using
        /// Earth's would make elevation pressure wrong everywhere but here.
        /// </summary>
        public static double ScaleHeightM(double meanTempK, double gravityMs2)
        {
            if (!(meanTempK > 0.0) || !(gravityMs2 > 0.0)) return double.NaN;
            return RGas * meanTempK / (MolarMassAir * gravityMs2);
        }

        /// <summary>Pressure at an elevation above the datum, kPa. Barometric, isothermal.</summary>
        public static double AtElevationKPa(double surfaceKPa, double elevM,
                                           double meanTempK, double gravityMs2)
        {
            double h = ScaleHeightM(meanTempK, gravityMs2);
            if (double.IsNaN(h) || h <= 0.0) return double.NaN;
            return surfaceKPa * Math.Exp(-Math.Max(0.0, elevM) / h);
        }

        // ---- BOILING POINT AT A PRESSURE -------------------------------------------
        //
        // Inverting the Magnus/Tetens saturation curve, which is the same relation and the same
        // honest bound hopeless-sol carries: it is a METEOROLOGICAL fit and is trusted to about
        // 200 kPa. Above that the steam tables are needed and this returns the bound rather than
        // an extrapolation that still looks like a number.
        public const double MagnusTrustedKPa = 200.0;

        /// <summary>Saturation vapour pressure of water, kPa (Magnus/Tetens).</summary>
        public static double SaturationVapourPressureKPa(double tempC)
        { return 0.6108 * Math.Exp(17.27 * tempC / (tempC + 237.3)); }

        /// <summary>
        /// Boiling point of WATER at a pressure, C. NaN above the fit's trusted range.
        /// </summary>
        public static double WaterBoilingPointC(double ambientKPa)
        {
            if (!(ambientKPa > 0.0) || ambientKPa > MagnusTrustedKPa) return double.NaN;
            double lo = -60.0, hi = 200.0;
            for (int i = 0; i < 80; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (SaturationVapourPressureKPa(mid) < ambientKPa) lo = mid; else hi = mid;
            }
            return 0.5 * (lo + hi);
        }

        /// <summary>
        /// Boiling point of an arbitrary fluid at a pressure, C, by Clausius-Clapeyron scaled
        /// through its OWN triple point: ln(P/Pt) = -(L/R)(1/T - 1/Tt). With the triple point
        /// and the 1 atm boiling point both known, L/R follows from those two, so no latent heat
        /// has to be supplied and nothing is fitted.
        /// </summary>
        public static double BoilingPointC(FluidPhase f, double ambientKPa)
        {
            if (!(ambientKPa > 0.0)) return double.NaN;
            if (!(f.TriplePointKPa > 0.0) || !(f.TriplePointK > 0.0)) return double.NaN;
            if (ambientKPa <= f.TriplePointKPa) return double.NaN;   // no liquid phase at all
            double tt = f.TriplePointK, pt = f.TriplePointKPa;
            double tb = f.BoilK, pb = EarthSeaLevelKPa;
            double denom = (1.0 / tt - 1.0 / tb);
            if (Math.Abs(denom) < 1e-12) return double.NaN;
            double lOverR = Math.Log(pb / pt) / denom;               // from the two known points
            double inv = 1.0 / tt - Math.Log(ambientKPa / pt) / lOverR;
            if (!(inv > 0.0)) return double.NaN;
            return 1.0 / inv - 273.15;
        }

        /// <summary>
        /// Can this fluid exist as a liquid AT ALL at this pressure? Below the triple point the
        /// answer is no at every temperature, which is the whole point.
        ///
        /// AND AN UNKNOWN TRIPLE POINT IS NOT A ZERO. Sulfur's was not in the table and a rock's
        /// is meaningless at planetary pressures -- basalt is perfectly liquid at 1 atm. A first
        /// version treated TriplePointKPa = 0 as "no liquid ever" and SILENTLY DELETED molten
        /// sulfur and basaltic lava from every world in the galaxy. Missing data must not decide
        /// anything, so an unknown triple point declines to gate and the caller falls through to
        /// temperature alone.
        /// </summary>
        public static bool LiquidPhaseExists(FluidPhase f, double ambientKPa)
        {
            if (!(f.TriplePointKPa > 0.0)) return true;      // unknown: do not rule it out
            return ambientKPa > f.TriplePointKPa;
        }
    }
}
