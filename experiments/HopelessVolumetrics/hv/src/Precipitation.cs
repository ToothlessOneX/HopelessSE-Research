// WHAT FALLS, AND WHAT IT IS WHEN IT GETS THERE.
//
// Up to now the model decided snow by looking at the surface temperature, and
// a screen that said "snow" below half a degree and "rain" above it. That is
// the thing every forecaster is taught not to do, for a reason worth setting
// out, because it is the whole of this file:
//
// A SNOWFLAKE CARRIES ITS OWN WEATHER DOWN WITH IT. It falls through air that
// is warmer than freezing, starts to melt, and the melting takes heat out of
// the air around it; it also evaporates into that air, which takes more. The
// skin of air touching the flake is therefore colder than the air a metre
// away, and how much colder depends on how DRY the air is. In dry air a flake
// reaches the ground through several degrees of above-freezing air; in
// saturated air it turns to rain in a couple of hundred metres. The
// temperature that already contains that arithmetic is the WET BULB, and it
// is what this file uses everywhere.
//
// THE FOUR THINGS THAT CAN COME OUT OF A CLOUD IN THE COLD, and the profile
// that makes each:
//
//   SNOW            the wet bulb is below freezing all the way down, or the
//                   warm layer is too thin to finish the flake off
//   SLEET           a warm layer aloft melts the flake, and a DEEP cold layer
//                   below freezes the drop solid again before it lands
//   FREEZING RAIN   the same warm layer aloft, but the cold layer below is
//                   too shallow to refreeze the drop, so it arrives liquid
//                   and freezes on whatever it touches
//   RAIN            no cold layer worth the name
//
// Nothing in that list is a rule written down and applied. Each comes out of
// one calculation - how far a particle of a given size survives in air a given
// amount above or below freezing - run over the real profile.
using System;

namespace HopelessVolumetrics
{
    public enum Phase
    {
        None, Drizzle, Rain, FreezingDrizzle, FreezingRain, Sleet, Snow, Hail
    }

    public struct PhaseResult
    {
        public Phase Phase;

        /// <summary>Height where the WET BULB crosses zero, metres, or -1 if
        /// it never does.</summary>
        public double MeltingLevelM;

        /// <summary>The above-freezing layer the particle has to survive:
        /// how deep it is and the warmest wet bulb in it.</summary>
        public double WarmLayerDepthM, WarmLayerMaxC;

        /// <summary>The sub-freezing layer below that, if any.</summary>
        public double ColdLayerDepthM, ColdLayerMinC;

        public double SurfaceWetBulbC;

        /// <summary>How much of a flake melts on the way down, 0 to 1.
        /// </summary>
        public double MeltedFraction;

        /// <summary>And how much of a melted drop freezes again.</summary>
        public double RefrozenFraction;

        /// <summary>Depth of snow per millimetre of water, for a world that
        /// wants to put some on the ground.</summary>
        public double SnowRatio;

        public string Why;

        public bool Frozen
        {
            get { return Phase == Phase.Snow || Phase == Phase.Sleet
                      || Phase == Phase.Hail; }
        }

        public bool Icing
        {
            get { return Phase == Phase.FreezingRain
                      || Phase == Phase.FreezingDrizzle; }
        }
    }

    public static class Precipitation
    {
        /// <summary>Latent heat of fusion, J/kg.</summary>
        public const double Lf = 3.34e5;

        /// <summary>Bulk density of a snow aggregate, kg/m^3. Measured: a
        /// falling aggregate is mostly air, between 50 and 150, and 100 is the
        /// middle of it. It matters because it sets the mass that has to be
        /// melted.</summary>
        public const double AggregateDensity = 100.0;

        /// <summary>The size of the thing that is falling. A snow aggregate
        /// reaching the ground is a couple of millimetres across, so a
        /// millimetre of radius.</summary>
        public const double FlakeRadiusM = 1.0e-3;

        /// <summary>Ventilation factor for a particle falling at about a metre
        /// a second: a stationary sphere would melt on conduction alone, and
        /// one that is moving sweeps fresh warm air past itself. About 1.6 at
        /// these sizes and speeds (Pruppacher and Klett), and the same
        /// ventilation idea Rain.VentilationFactor already applies to
        /// evaporating drops.</summary>
        public const double MeltVentilation = 1.6;

        /// <summary>HOW FAR A FLAKE SURVIVES, metres, in air whose WET BULB is
        /// this many degrees above freezing.
        ///
        /// The heat to melt it has to arrive by conduction from the air:
        ///
        ///     m L_f = 4 pi r k dT f_v t
        ///
        /// and with m = (4/3) pi r^3 rho that is
        ///
        ///     t = rho r^2 L_f / (3 k dT f_v),  distance = v t
        ///
        /// A two-millimetre aggregate in air one degree above freezing lasts
        /// about 290 metres, which is the two to three hundred metres of
        /// survival that every winter forecast rule of thumb quotes.</summary>
        public static double MeltDistanceM(double wetBulbExcessK,
                                           double radiusM = FlakeRadiusM)
        {
            if (wetBulbExcessK <= 0.0) return double.MaxValue;
            double k = Rain.ThermalConductivity(wetBulbExcessK * 0.5);
            double t = AggregateDensity * radiusM * radiusM * Lf
                     / (3.0 * k * wetBulbExcessK * MeltVentilation);
            return t * Stratiform.SnowFallSpeed(2.0 * radiusM);
        }

        /// <summary>And how far a MELTED drop has to fall through air this far
        /// BELOW freezing before it is ice again.
        ///
        /// The same equation with the sign reversed - the latent heat now has
        /// to be carried away rather than supplied - and a drop rather than an
        /// aggregate, so the density is water's and the radius is a
        /// millimetre's worth of raindrop. A drop in air five degrees below
        /// freezing needs about a kilometre, which is why freezing rain
        /// happens at all: most shallow cold layers cannot finish the
        /// job.</summary>
        public static double RefreezeDistanceM(double wetBulbDeficitK,
                                               double rainRateMmPerHour)
        {
            if (wetBulbDeficitK <= 0.0) return double.MaxValue;
            double r = Math.Max(Rain.MassWeightedRadius(
                           Math.Max(rainRateMmPerHour, 0.05)), 1.0e-4);
            double k = Rain.ThermalConductivity(-wetBulbDeficitK * 0.5);
            double t = Const.RhoWater * r * r * Lf
                     / (3.0 * k * wetBulbDeficitK * MeltVentilation);
            return t * Rain.FallSpeed(r);
        }

        /// <summary>Depth of snow per millimetre of melted water.
        ///
        /// MEASURED, and the classic ten to one is only right at about -5 C.
        /// Crystals grown near -15 C are dendrites - the six-armed stars - and
        /// they pile up with far more air between them, up to twenty to one.
        /// Near freezing they are wet and pack down to seven. The curve here
        /// is a parabola through those three measured points.</summary>
        public static double SnowRatio(double surfaceTempC)
        {
            if (surfaceTempC >= 1.0) return 0.0;
            double t = Math.Max(surfaceTempC, -30.0);
            // Three anchors: (0, 7), (-5, 10), (-15, 18), falling away again
            // in the very cold where there is little vapour to build with.
            double d = t + 15.0;
            double ratio = 18.0 - 0.055 * d * d;
            if (t < -15.0) ratio = 18.0 - 0.030 * d * d;
            return Math.Min(Math.Max(ratio, 5.0), 20.0);
        }

        /// <summary>The wet bulb at a height in the sounding, C.</summary>
        public static double WetBulbAt(Sounding s, double z)
        {
            double tC = s.EnvTempAt(z);
            double p = Thermo.PressureAtHeight(s.SurfacePressure, tC, z);
            double w = s.EnvMixingRatioAt(z, p);
            double ws = Thermo.SaturationMixingRatio(tC, p);
            double rh = ws > 0.0 ? Math.Min(Math.Max(w / ws, 0.0), 1.0) : 0.0;
            double dew = Thermo.DewPoint(tC, Math.Max(rh, 0.01));
            return Thermo.WetBulb(tC, Math.Min(dew, tC), p);
        }

        /// <summary>Walk a particle down from the cloud base and say what
        /// lands.</summary>
        public static PhaseResult Decide(Sounding s, double cloudBaseM,
                                         double rateMmPerHour,
                                         double cloudTopTempC)
        {
            var r = new PhaseResult();
            r.MeltingLevelM = -1.0;
            r.Why = "";
            r.Phase = Phase.None;
            if (rateMmPerHour <= 0.0)
            { r.Why = "nothing is falling"; return r; }

            double dz = 25.0;
            double top = Math.Max(cloudBaseM, dz);
            int n = (int)Math.Ceiling(top / dz);

            r.SurfaceWetBulbC = WetBulbAt(s, 0.0);

            // IT LEAVES THE CLOUD AS WHATEVER THE CLOUD MADE. A deck whose top
            // never got below freezing never made a snowflake, so nothing
            // below it can be snow however cold the ground is - that is
            // freezing drizzle, not snow, and it is the dangerous one.
            bool startsFrozen = cloudTopTempC <= -5.0;

            double melted = 0.0, refrozen = 0.0;
            double warmDepth = 0.0, warmMax = -99.0;
            double coldDepth = 0.0, coldMin = 99.0;
            bool meltedAloft = false;

            for (int i = n - 1; i >= 0; i--)
            {
                double z = (i + 0.5) * dz;
                double tw = WetBulbAt(s, z);
                if (tw > 0.0)
                {
                    if (r.MeltingLevelM < 0.0) r.MeltingLevelM = z;
                    warmDepth += dz;
                    if (tw > warmMax) warmMax = tw;
                    if (melted < 1.0)
                    {
                        melted += dz / MeltDistanceM(tw);
                        if (melted >= 1.0) { melted = 1.0; meltedAloft = true; }
                    }
                }
                else
                {
                    if (melted >= 1.0 || !startsFrozen)
                    {
                        // Liquid falling through sub-freezing air.
                        coldDepth += dz;
                        if (tw < coldMin) coldMin = tw;
                        if (refrozen < 1.0)
                        {
                            refrozen += dz / RefreezeDistanceM(-tw,
                                                rateMmPerHour);
                            if (refrozen > 1.0) refrozen = 1.0;
                        }
                    }
                }
            }

            r.WarmLayerDepthM = warmDepth;
            r.WarmLayerMaxC = warmMax > -90.0 ? warmMax : 0.0;
            r.ColdLayerDepthM = coldDepth;
            r.ColdLayerMinC = coldMin < 90.0 ? coldMin : 0.0;
            r.MeltedFraction = melted;
            r.RefrozenFraction = refrozen;
            r.SnowRatio = SnowRatio(s.SurfaceTemp);

            bool light = rateMmPerHour < Forecast.LightRainMmPerHour;

            if (!startsFrozen)
            {
                // A warm cloud. It can only rain, and it can only freeze on
                // contact.
                if (r.SurfaceWetBulbC < 0.0)
                    r.Phase = light ? Phase.FreezingDrizzle : Phase.FreezingRain;
                else r.Phase = light ? Phase.Drizzle : Phase.Rain;
                r.Why = "the cloud top never reached -5 C, so nothing in it"
                      + " froze";
                return r;
            }

            if (melted < 0.1)
            {
                r.Phase = Phase.Snow;
                r.Why = warmDepth > 0.0
                    ? "the warm layer is " + warmDepth.ToString("F0")
                      + " m deep and a flake survives "
                      + MeltDistanceM(Math.Max(warmMax, 0.1)).ToString("F0")
                      + " m of it"
                    : "the wet bulb is below freezing the whole way down";
                return r;
            }
            if (melted < 0.9)
            {
                // Half melted: wet snow, which is what everyone calls sleet in
                // Britain and wintry mix elsewhere. Reported as sleet.
                r.Phase = Phase.Sleet;
                r.Why = (melted * 100.0).ToString("F0")
                      + " per cent melted on the way down";
                return r;
            }

            if (meltedAloft && coldDepth > 0.0)
            {
                if (refrozen >= 1.0)
                {
                    r.Phase = Phase.Sleet;
                    r.Why = "melted in a " + warmDepth.ToString("F0")
                          + " m warm layer and refroze in the "
                          + coldDepth.ToString("F0") + " m of cold below it";
                    return r;
                }
                r.Phase = light ? Phase.FreezingDrizzle : Phase.FreezingRain;
                r.Why = "melted aloft and the " + coldDepth.ToString("F0")
                      + " m cold layer below needs "
                      + RefreezeDistanceM(Math.Max(-coldMin, 0.1),
                            rateMmPerHour).ToString("F0")
                      + " m to refreeze it";
                return r;
            }

            if (r.SurfaceWetBulbC < 0.0)
            {
                r.Phase = light ? Phase.FreezingDrizzle : Phase.FreezingRain;
                r.Why = "liquid onto a surface below freezing";
                return r;
            }

            r.Phase = light ? Phase.Drizzle : Phase.Rain;
            r.Why = "melted completely";
            return r;
        }

        public static string Name(Phase p)
        {
            switch (p)
            {
                case Phase.Drizzle: return "drizzle";
                case Phase.Rain: return "rain";
                case Phase.FreezingDrizzle: return "freezing drizzle";
                case Phase.FreezingRain: return "freezing rain";
                case Phase.Sleet: return "sleet";
                case Phase.Snow: return "snow";
                case Phase.Hail: return "hail";
            }
            return "dry";
        }
    }
}
