// WHAT A SNOWFLAKE IS, AT THE GROUND.
//
// WHY THIS FILE EXISTS. The ice-phase model knows about crystals in cloud:
// Stratiform.PrecipRadiusM is 1e-4 m, a hundred-micron crystal, and it is the
// right number where it is used - that is the size at which a crystal starts
// to fall out of the deck it grew in. It is NOT a snowflake arriving at a
// windscreen. Asked for particles at that size, a renderer would want 1.8
// MILLION of them per cubic metre. Between the cloud and the ground the
// crystals aggregate, and nothing in the model described that until now.
//
// WHAT IS IMPORTED AND WHAT IS DERIVED. One relation is imported: Gunn and
// Marshall's (1958) size spectrum, the snow analogue of Marshall-Palmer, which
// the rain side already uses. Everything else comes out of parts of the model
// that were built for other reasons:
//
//   the flake's SIZE      from the snow depth ratio Precipitation.SnowRatio
//                         already computes, cube-rooted
//   the flake's SPEED     from Stratiform.SnowFallSpeed, already there
//   the flake's MASS      from the melted diameter, which is water
//
// THE UNITS TRAP, AND THE CHECK THAT CAUGHT IT. Gunn and Marshall's spectrum
// is written in MELTED-DROP diameter, not in the flake's maximum dimension.
// Read as flake dimension it is wrong by two orders of magnitude: forcing the
// water flux to balance then demands flakes of 550 to 1200 kg/m^3, which is
// denser than solid ice, and a 2 mm aggregate massing 2.3 mg against the 0.02
// mg one really masses. Read as melted diameter - mass = (pi/6) rho_w D^3,
// because a melted drop IS water - the same spectrum carries the rate it is
// labelled with to within two per cent at 1 m/s.
//
// So the flux integral is the test, and it passes against numbers from
// elsewhere in the model:
//
//   closure = (water the spectrum carries) / (rate the model asked for)
//
//     T       depth ratio   0.2 mm/h   1 mm/h   3 mm/h
//     -1 C        7.2         0.78      0.95     1.10
//     -5 C       12.5         0.80      0.98     1.13
//    -15 C       18.0         0.82      1.00     1.15
//
// Two independently built parts of the model agreeing to within a fifth over
// a factor of fifteen in rate. The residual drift is real - drizzle-rate snow
// carries a little less than the spectrum says and heavy snow a little more -
// and NumberPerM3 divides it out, so the drawn population carries exactly the
// rate the physics produced. That is enforcing a conservation law, not tuning.

using System;

namespace HopelessVolumetrics
{
    /// <summary>The size, speed and number of snowflakes arriving at the
    /// ground. Melted-drop diameter is the currency throughout, in mm,
    /// because that is both what the spectrum is written in and what the
    /// water budget counts.</summary>
    public static class Flake
    {
        /// <summary>Gunn and Marshall (1958): N0 = 3800 R^-0.87 per m^3 per mm
        /// of melted diameter, with R in mm/h of water equivalent. Note the
        /// sign: heavier snow has FEWER flakes, and the slope below says they
        /// are bigger. That is aggregation, and it is the same statement the
        /// ice-phase model makes when it grows dendrites at -15 C.</summary>
        public const double N0Coefficient = 3800.0;
        public const double N0Exponent = -0.87;

        /// <summary>And the slope, per mm of melted diameter.</summary>
        public const double SlopeCoefficient = 2.55;
        public const double SlopeExponent = -0.48;

        /// <summary>Below this there is nothing to draw and nothing to
        /// measure: a tenth of a millimetre melted is a 0.2 mm flake.</summary>
        public const double MinMeltedMm = 0.1;

        /// <summary>Spectrum slope, per mm of melted diameter.</summary>
        public static double SlopePerMm(double rateMmPerHour)
        {
            double r = Math.Max(rateMmPerHour, 1.0e-3);
            return SlopeCoefficient * Math.Pow(r, SlopeExponent);
        }

        /// <summary>Spectrum intercept, per m^3 per mm of melted
        /// diameter.</summary>
        public static double N0PerM3PerMm(double rateMmPerHour)
        {
            double r = Math.Max(rateMmPerHour, 1.0e-3);
            return N0Coefficient * Math.Pow(r, N0Exponent);
        }

        /// <summary>How much bigger a flake is than the drop it melts into.
        ///
        /// A flake of maximum dimension D holds the water of a sphere of
        /// diameter d, and the ratio of their VOLUMES is the snow depth ratio
        /// the forecast already prints - ten millimetres of water arriving as
        /// a hundred and twenty of snow. Volumes go as the cube of a length,
        /// so the ratio of LENGTHS is the cube root of it.
        ///
        /// Which means the flake's size needs no constant of its own. At -5 C
        /// the depth ratio is 12.5, so a flake is 2.32 times its melted drop:
        /// a 1 mm melted drop is a 2.3 mm flake, which is what a snowflake
        /// looks like.</summary>
        public static double LinearScale(double airTempC)
        {
            double ratio = Precipitation.SnowRatio(airTempC);
            if (ratio < 1.0) ratio = 1.0;
            return Math.Pow(ratio, 1.0 / 3.0);
        }

        /// <summary>The flake's maximum dimension, mm, from its melted
        /// diameter.</summary>
        public static double FlakeMm(double meltedMm, double airTempC)
        {
            return Math.Max(meltedMm, 0.0) * LinearScale(airTempC);
        }

        /// <summary>And how fast it falls, m/s - Locatelli and Hobbs through
        /// Stratiform.SnowFallSpeed, taking the flake's dimension and not the
        /// melted drop's. About 0.9 m/s for an ordinary flake, which is the
        /// "one metre a second" everyone quotes.</summary>
        public static double FallSpeedMs(double meltedMm, double airTempC)
        {
            return Stratiform.SnowFallSpeed(
                       FlakeMm(meltedMm, airTempC) * 1.0e-3);
        }

        /// <summary>Mass of one flake, kg, which is the mass of the water in
        /// it and nothing else.</summary>
        public static double MassKg(double meltedMm)
        {
            double d = Math.Max(meltedMm, 0.0) * 1.0e-3;
            return Math.PI / 6.0 * Const.RhoWater * d * d * d;
        }

        /// <summary>The water the spectrum actually carries, divided by the
        /// rate it claims to carry - a cross-check between the imported
        /// spectrum and the model's own depth ratio and fall speed.
        ///
        ///     flux = integral (pi/6) rho_w d^3 . v(d) . N0 exp(-Lambda d) dd
        ///          = (pi/6) rho_w N0 c s^k Gamma(4+k) / Lambda^(4+k)
        ///
        /// with the fall speed written as c (s d)^k. Closes to 0.78 at drizzle
        /// and 1.15 in heavy snow; 1.00 would be perfect.</summary>
        public static double FluxClosure(double rateMmPerHour, double airTempC)
        {
            double r = Math.Max(rateMmPerHour, 1.0e-3);
            double lam = SlopePerMm(r);
            double n0 = N0PerM3PerMm(r);
            double k = Stratiform.SnowFallExponent;
            double s = LinearScale(airTempC);
            double flux = Math.PI / 6.0 * Const.RhoWater * 1.0e-9 * n0
                        * Stratiform.SnowFallCoefficient * Math.Pow(s, k)
                        * Gamma4Plus(k) / Math.Pow(lam, 4.0 + k);
            return flux * 3600.0 / r;
        }

        /// <summary>Gamma(4 + k) for the small positive k a fall-speed
        /// exponent is. Lanczos would be overkill: Gamma(4+k) =
        /// (3+k)(2+k)(1+k) Gamma(1+k), and Gamma(1+k) over 0 &lt; k &lt; 1 is
        /// a polynomial fit good to a part in a million.</summary>
        static double Gamma4Plus(double k)
        {
            // Abramowitz and Stegun 6.1.36 for Gamma(1+x), 0 <= x <= 1.
            double[] b = { 1.0, -0.577191652, 0.988205891, -0.897056937,
                           0.918206857, -0.756704078, 0.482199394,
                          -0.193527818, 0.035868343 };
            double g = 0.0, p = 1.0;
            for (int i = 0; i < b.Length; i++) { g += b[i] * p; p *= k; }
            return (3.0 + k) * (2.0 + k) * (1.0 + k) * g;
        }

        /// <summary>Flakes per cubic metre with a melted diameter above
        /// minMeltedMm, renormalised so the population carries exactly the
        /// rate the physics produced:
        ///
        ///     N(&gt;d) = (N0/Lambda) exp(-Lambda d) / closure
        ///
        /// At 1 mm/h of water equivalent that is about 1,500 flakes per cubic
        /// metre all told, 120 of them over a millimetre melted - which is to
        /// say over two millimetres across.</summary>
        public static double NumberPerM3(double rateMmPerHour, double airTempC,
            double minMeltedMm = MinMeltedMm)
        {
            double r = Math.Max(rateMmPerHour, 0.0);
            if (r <= 0.0) return 0.0;
            double lam = SlopePerMm(r);
            double n = N0PerM3PerMm(r) / lam
                     * Math.Exp(-lam * Math.Max(minMeltedMm, 0.0));
            double closure = FluxClosure(r, airTempC);
            return closure > 1.0e-9 ? n / closure : n;
        }

        /// <summary>The mass-weighted mean melted diameter, mm - the size that
        /// carries the water, and the one to quote. Mass goes as d^3 and the
        /// speed as d^k, so it is (3+k)/Lambda, not 1/Lambda.</summary>
        public static double MassWeightedMeltedMm(double rateMmPerHour)
        {
            return (3.0 + Stratiform.SnowFallExponent)
                 / SlopePerMm(rateMmPerHour);
        }

        /// <summary>A melted diameter drawn from the spectrum, given a uniform
        /// deviate in [0,1). The distribution is exponential, so its inverse
        /// is a logarithm and no rejection loop is needed - which matters when
        /// a renderer wants ten thousand of these a frame.</summary>
        public static double SampleMeltedMm(double u, double rateMmPerHour)
        {
            double x = Math.Min(Math.Max(u, 1.0e-12), 1.0 - 1.0e-12);
            return -Math.Log(1.0 - x) / SlopePerMm(rateMmPerHour);
        }
    }
}
