// WHAT THE WEATHER IS, IN ONE WORD, AND HOW BAD.
//
// Everything above this file produces numbers: a rain rate, a cloud fraction,
// an updraft speed, a wind. A world has to be told something simpler - that it
// is snowing hard, or that there is fog, or that a dust storm is coming - and
// this is where the numbers become that. It is also the only place in the
// simulation that knows such words exist, so the physics never has to care.
//
// EVERY THRESHOLD HERE IS A MEASUREMENT OR A DERIVATION, and which one it is
// is said in each case. The rain rates that divide light from moderate from
// heavy are the WMO's. The visibility is computed from the drop size
// distribution the rain model already uses, not looked up. The largest
// hailstone is the one the updraft can hold up, which is a force balance. The
// wind that lifts dust is the one that exceeds Bagnold's threshold friction
// velocity, carried down to ten metres through the model's own log profile.
//
// WHAT IT DOES NOT DO is choose. There is no dice anywhere in this file: hand
// it the same atmosphere twice and it says the same thing twice.
using System;

namespace HopelessVolumetrics
{
    public enum WeatherKind
    {
        Clear, Cloudy, Overcast, Fog,
        Drizzle, Rain, HeavyRain,
        Thunderstorm, SevereThunderstorm, Hail,
        Snow, HeavySnow, Blizzard, Sleet, FreezingRain,
        DustStorm, HighWind
    }

    public struct WeatherState
    {
        public WeatherKind Kind;

        /// <summary>0 to 1, and it means what the kind is a measure of: the
        /// rain rate against heavy rain, the wind against a gale, the
        /// visibility against nothing at all.</summary>
        public double Intensity;

        public Phase Phase;
        public double RateMmPerHour;        // liquid equivalent
        public double SnowDepthMmPerHour;   // what actually piles up
        public double VisibilityM;
        public double HailDiameterM;
        public double WindMs;
        public double FlashesPerMinute;
        public double CloudCover;
        public string Why;

        public bool Precipitating
        {
            get { return RateMmPerHour >= Forecast.LightRainMmPerHour * 0.5; }
        }
    }

    public static class WeatherTypes
    {
        // ---- the WMO's own rate thresholds, mm/h ---------------------------
        public const double DrizzleMax = 0.5;
        public const double ModerateRain = 2.5;
        public const double HeavyRain = 10.0;
        public const double ViolentRain = 50.0;

        /// <summary>Snow is measured by what it does to the visibility rather
        /// than by its depth, and the WMO's heavy-snow threshold is a
        /// kilometre.</summary>
        public const double HeavySnowVisibilityM = 1000.0;

        /// <summary>A blizzard is not heavy snow. It is snow plus WIND - the
        /// WMO and the US National Weather Service both put it at a sustained
        /// 16 m/s with visibility under 400 m, and the snow may already be on
        /// the ground rather than falling.</summary>
        public const double BlizzardWindMs = 16.0;
        public const double BlizzardVisibilityM = 400.0;

        /// <summary>Fog is the WMO's: visibility below a kilometre. Mist is
        /// the same thing between one and five.</summary>
        public const double FogVisibilityM = 1000.0;

        /// <summary>Severe convection, by the US convective-storm definition:
        /// hail of 25 mm or a gust of 25 m/s.</summary>
        public const double SevereHailM = 0.025;
        public const double SevereGustMs = 25.0;

        // ---- visibility ----------------------------------------------------

        /// <summary>Koschmieder: a 2 per cent contrast threshold gives
        /// V = 3.912 / sigma.</summary>
        public const double Koschmieder = 3.912;

        /// <summary>Visibility in rain, metres, DERIVED from the same
        /// Marshall-Palmer distribution the rain model already uses rather
        /// than from a visibility fit.
        ///
        /// In geometric optics every drop takes twice its own cross-section
        /// out of the beam, so
        ///
        ///     sigma = 2 * integral (pi D^2 / 4) N0 exp(-Lambda D) dD
        ///           = pi N0 / Lambda^3
        ///
        /// with Marshall-Palmer's N0 = 8000 per m^3 per mm and
        /// Lambda = 4.1 R^-0.21 per mm.
        ///
        /// Checks: 6.9 km in 2 mm/h and 1.5 km in 25 mm/h, which is what
        /// moderate and heavy rain actually look like.</summary>
        public const double MpN0 = 8000.0;      // m^-3 mm^-1

        public static double RainVisibilityM(double rateMmPerHour)
        {
            if (rateMmPerHour <= 0.0) return double.MaxValue;
            double lam = Rain.SlopeCoefficient * 1e-3
                       * Math.Pow(rateMmPerHour, Rain.SlopeExponent);
            // Rain.SlopeCoefficient is per metre of RADIUS; Marshall-Palmer's
            // Lambda is per millimetre of DIAMETER. Same number, different
            // clothes: per-metre-radius / 1000 gives per-mm-radius, and a
            // diameter slope is half a radius slope.
            lam = lam * 0.5;
            if (lam <= 0.0) return double.MaxValue;
            double sigma = Math.PI * MpN0 / (lam * lam * lam) * 1e-6;  // 1/m
            return sigma > 0.0 ? Koschmieder / sigma : double.MaxValue;
        }

        /// <summary>Visibility in snow, metres. A MEASURED relation
        /// (Rasmussen et al. 1999): V = 0.35 / R^0.7 km with R the melted
        /// water equivalent in mm/h.
        ///
        /// Not derived, and the reason is honest: a snowflake's extinction
        /// depends on its habit - a dendrite and a graupel pellet of the same
        /// melted mass block wildly different amounts of light - and this
        /// model does not track habit. The measurement averages over what
        /// really falls. One millimetre an hour of water equivalent gives
        /// 350 m, which is why heavy snow closes roads that heavy rain does
        /// not.</summary>
        public static double SnowVisibilityM(double rateMmPerHour)
        {
            if (rateMmPerHour <= 0.0) return double.MaxValue;
            return 350.0 / Math.Pow(rateMmPerHour, 0.7);
        }

        /// <summary>Visibility in fog, metres, from the fog's own water
        /// content and droplet size through the extinction coefficient the
        /// cloud renderer already uses. A tenth of a gram a cubic metre at ten
        /// micrometres gives 260 m, which is thick fog.</summary>
        public static double FogVisibilityFrom(double lwcKgPerM3,
                                               double effRadiusM)
        {
            double sigma = Thermo.ExtinctionCoefficient(lwcKgPerM3, effRadiusM);
            return sigma > 0.0 ? Koschmieder / sigma : double.MaxValue;
        }

        // ---- hail ------------------------------------------------------------

        /// <summary>Drag coefficient of a hailstone: a rough sphere at a
        /// Reynolds number of 100,000, measured at about 0.55.</summary>
        public const double HailDragCoefficient = 0.55;

        /// <summary>The biggest stone an updraft can hold up, metres across.
        ///
        /// A stone falls at its terminal velocity, where drag balances weight:
        ///
        ///     v^2 = 4 rho_ice g D / (3 C_d rho_air)
        ///
        /// so an updraft of v can suspend a stone of
        ///
        ///     D = 3 C_d rho_air v^2 / (4 rho_ice g)
        ///
        /// A 30 m/s updraft holds 38 mm - golf ball hail - and a 50 m/s
        /// updraft holds 105 mm, which is the size that makes the news. The
        /// relation is the reason severe hail and violent updrafts are the
        /// same forecast.</summary>
        public static double MaxHailDiameterM(double updraftMs,
                                              double airDensity)
        {
            if (updraftMs <= 0.0) return 0.0;
            return 3.0 * HailDragCoefficient * airDensity * updraftMs
                 * updraftMs / (4.0 * Thermo.RhoIce * Const.G);
        }

        /// <summary>And how much of it survives the fall to the ground. The
        /// same melting calculation a snowflake gets, with ice's density and
        /// the stone's own radius - which is why big hail reaches the ground
        /// on a summer afternoon and small hail does not.</summary>
        public static double HailSurvivingDiameterM(double diameterM,
                                   double meltingLevelM, double meanExcessK)
        {
            if (diameterM <= 0.0 || meltingLevelM <= 0.0) return diameterM;
            double r = diameterM * 0.5;
            double k = Rain.ThermalConductivity(meanExcessK * 0.5);
            // Solid ice, not an aggregate.
            double t = Thermo.RhoIce * r * r * Precipitation.Lf
                     / (3.0 * k * Math.Max(meanExcessK, 0.01)
                        * Precipitation.MeltVentilation);
            double v = Math.Sqrt(4.0 * Thermo.RhoIce * Const.G * diameterM
                                 / (3.0 * HailDragCoefficient * 1.0));
            double survives = v * t;
            if (survives >= meltingLevelM) return diameterM;
            // Melting takes the radius down as the square root of the time
            // left, because the mass goes as r^3 and the heat flux as r^2 dT.
            double f = Math.Sqrt(Math.Max(1.0 - meltingLevelM / survives, 0.0));
            return diameterM * f;
        }

        // ---- blowing dust -----------------------------------------------------

        /// <summary>Bagnold's threshold friction velocity for loose sand,
        /// m/s. MEASURED, in a wind tunnel, in 1941, and still the number:
        /// about 0.2 m/s for the most easily moved grain size.</summary>
        public const double ThresholdFrictionVelocity = 0.2;

        /// <summary>Roughness length of a smooth desert surface, metres.
        /// </summary>
        public const double DesertRoughnessM = 1.0e-4;
        public const double VonKarman = 0.4;

        /// <summary>The ten-metre wind that first moves sand, m/s. The
        /// threshold friction velocity carried down the log profile:
        /// U = u* ln(z/z0) / k, which gives 5.8 m/s. Below it nothing lifts;
        /// a long way above it the air fills with dust.</summary>
        public static double DustThresholdWindMs(double heightM = 10.0)
        {
            return ThresholdFrictionVelocity
                 * Math.Log(heightM / DesertRoughnessM) / VonKarman;
        }

        /// <summary>How much dust is in the air, as a fraction of a full storm.
        /// The flux of saltating sand goes as the CUBE of the friction
        /// velocity above threshold (Bagnold again), so the concentration
        /// climbs very fast once the wind gets going.</summary>
        public static double DustLoad(double windMs, double dryness)
        {
            double thr = DustThresholdWindMs();
            if (windMs <= thr || dryness <= 0.0) return 0.0;
            double x = windMs / thr;
            double q = (x - 1.0) * x * x;        // Bagnold's cubic
            return Math.Min(q / 8.0, 1.0) * Math.Min(Math.Max(dryness, 0.0), 1.0);
        }

        // ---- putting it together ----------------------------------------------

        /// <summary>Name the weather.
        ///
        /// The order is a precedence, and it is the order a person would use:
        /// a thunderstorm is a thunderstorm even though it is also raining; a
        /// blizzard is a blizzard even though it is also snowing; dust that
        /// takes the visibility down below a kilometre outranks a wind that
        /// merely blows.</summary>
        public static WeatherState Assess(Sounding s, double cloudCover,
            double cloudBaseM, double cloudTopTempC, double rateMmPerHour,
            double windMs, double flashesPerMinute, double updraftMs,
            double dryGroundFraction)
        {
            var w = new WeatherState();
            w.CloudCover = cloudCover;
            w.WindMs = windMs;
            w.FlashesPerMinute = flashesPerMinute;
            w.RateMmPerHour = rateMmPerHour;
            w.VisibilityM = double.MaxValue;
            w.Why = "";

            var ph = Precipitation.Decide(s, Math.Max(cloudBaseM, 25.0),
                         rateMmPerHour, cloudTopTempC);
            w.Phase = ph.Phase;

            // FOG FIRST, because fog is decided at the ground and everything
            // else is decided above it. The cloud is on the ground when its
            // base is: that is the whole definition.
            bool fog = cloudBaseM <= 50.0 && cloudCover > 0.5;
            if (fog)
            {
                // Its water content is the adiabatic one a few tens of metres
                // up, which is what a shallow radiation fog actually holds.
                var prof = CloudProfile.FromSounding(s, false);
                double lwc = prof.LwcAt(Math.Max(cloudBaseM + 30.0, 30.0));
                if (lwc <= 0.0) lwc = 1.0e-4;
                double reff = prof.EffRadiusAt(Math.Max(cloudBaseM + 30.0,
                                                        30.0));
                if (reff <= 0.0) reff = 1.0e-5;
                w.VisibilityM = FogVisibilityFrom(lwc, reff);
            }

            if (ph.Frozen && rateMmPerHour > 0.0)
            {
                w.SnowDepthMmPerHour = rateMmPerHour * ph.SnowRatio;
                double v = SnowVisibilityM(rateMmPerHour);
                if (v < w.VisibilityM) w.VisibilityM = v;
            }
            else if (rateMmPerHour > 0.0)
            {
                double v = RainVisibilityM(rateMmPerHour);
                if (v < w.VisibilityM) w.VisibilityM = v;
            }

            double dust = DustLoad(windMs, dryGroundFraction);
            if (dust > 0.0 && rateMmPerHour < DrizzleMax)
            {
                // A full dust storm takes the visibility to a few hundred
                // metres; the load is how far along that road the wind has
                // got.
                double v = 50.0 + (20000.0 - 50.0) * Math.Pow(1.0 - dust, 3.0);
                if (v < w.VisibilityM) w.VisibilityM = v;
            }

            // Hail, if there is an updraft to make it.
            if (updraftMs > 0.0)
            {
                double rho = Thermo.AirDensity(s.SurfaceTemp,
                                 s.SurfacePressure,
                                 Thermo.SaturationVapourPressure(
                                     s.SurfaceDewPoint));
                double d = MaxHailDiameterM(updraftMs, rho);
                double ml = ph.MeltingLevelM > 0.0 ? ph.MeltingLevelM
                                                   : cloudBaseM;
                w.HailDiameterM = HailSurvivingDiameterM(d, ml,
                    Math.Max(ph.WarmLayerMaxC, 0.5));
            }

            // ---- the precedence ------------------------------------------
            if (flashesPerMinute > 0.5)
            {
                bool severe = w.HailDiameterM >= SevereHailM
                           || windMs >= SevereGustMs
                           || rateMmPerHour >= HeavyRain;
                w.Kind = severe ? WeatherKind.SevereThunderstorm
                                : WeatherKind.Thunderstorm;
                w.Intensity = Clamp(flashesPerMinute / 10.0);
                if (severe && w.HailDiameterM >= SevereHailM)
                    w.Kind = WeatherKind.Hail;
                w.Why = flashesPerMinute.ToString("F1") + " flashes a minute";
                return w;
            }

            // 0.42.0: SNOW NEEDS SNOW FALLING. The phase is decided by the
            // temperature profile alone, so at any rate - zero included - a
            // cold column came out as Snow, and because snow is tested before
            // fog, a foggy cold day reported HEAVY snow (the fog's visibility
            // is under 1 km) at the 5 per cent intensity floor, flipping
            // against Fog each time the forecast moved a hair. That was the
            // fog 85 % / heavy snow 5 % alternation in the 10-26 log. The
            // threshold is the one rain already uses for drizzle.
            if ((ph.Phase == Phase.Snow || ph.Phase == Phase.Sleet)
                && rateMmPerHour >= Forecast.LightRainMmPerHour * 0.5)
            {
                if (windMs >= BlizzardWindMs
                    && w.VisibilityM <= BlizzardVisibilityM)
                {
                    w.Kind = WeatherKind.Blizzard;
                    w.Intensity = Clamp(windMs / (BlizzardWindMs * 2.0));
                    w.Why = "snow, " + windMs.ToString("F0")
                          + " m/s and " + w.VisibilityM.ToString("F0")
                          + " m visibility";
                    return w;
                }
                if (ph.Phase == Phase.Sleet)
                {
                    w.Kind = WeatherKind.Sleet;
                    w.Intensity = Clamp(rateMmPerHour / ModerateRain);
                    w.Why = ph.Why;
                    return w;
                }
                w.Kind = w.VisibilityM <= HeavySnowVisibilityM
                    ? WeatherKind.HeavySnow : WeatherKind.Snow;
                w.Intensity = Clamp(rateMmPerHour / 2.0);
                w.Why = ph.Why;
                return w;
            }

            if (ph.Icing && rateMmPerHour > 0.0)
            {
                w.Kind = WeatherKind.FreezingRain;
                w.Intensity = Clamp(rateMmPerHour / ModerateRain);
                w.Why = ph.Why;
                return w;
            }

            if (dust >= 0.25 && rateMmPerHour < DrizzleMax)
            {
                w.Kind = WeatherKind.DustStorm;
                w.Intensity = Clamp(dust);
                w.Why = windMs.ToString("F0") + " m/s over dry ground,"
                      + " threshold " + DustThresholdWindMs().ToString("F1");
                return w;
            }

            if (rateMmPerHour >= HeavyRain)
            {
                w.Kind = WeatherKind.HeavyRain;
                w.Intensity = Clamp(rateMmPerHour / ViolentRain);
                w.Why = rateMmPerHour.ToString("F1") + " mm/h";
                return w;
            }
            if (rateMmPerHour >= DrizzleMax)
            {
                w.Kind = WeatherKind.Rain;
                w.Intensity = Clamp(rateMmPerHour / HeavyRain);
                w.Why = rateMmPerHour.ToString("F1") + " mm/h";
                return w;
            }
            if (rateMmPerHour >= Forecast.LightRainMmPerHour * 0.5)
            {
                w.Kind = WeatherKind.Drizzle;
                w.Intensity = Clamp(rateMmPerHour / DrizzleMax);
                w.Why = rateMmPerHour.ToString("F2") + " mm/h";
                return w;
            }

            if (fog && w.VisibilityM <= FogVisibilityM)
            {
                w.Kind = WeatherKind.Fog;
                w.Intensity = Clamp(1.0 - w.VisibilityM / FogVisibilityM);
                w.Why = "cloud base at " + cloudBaseM.ToString("F0")
                      + " m, visibility " + w.VisibilityM.ToString("F0") + " m";
                return w;
            }

            if (windMs >= BlizzardWindMs)
            {
                w.Kind = WeatherKind.HighWind;
                w.Intensity = Clamp(windMs / 32.6);   // Beaufort 12
                w.Why = windMs.ToString("F0") + " m/s";
                return w;
            }

            if (cloudCover >= Forecast.Cloudy) w.Kind = WeatherKind.Overcast;
            else if (cloudCover >= Forecast.PartlyCloudy) w.Kind = WeatherKind.Cloudy;
            else w.Kind = WeatherKind.Clear;
            w.Intensity = Clamp(cloudCover);
            w.Why = Report.Oktas(cloudCover) + " cloud";
            return w;
        }

        static double Clamp(double v)
        {
            return v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v);
        }

        public static string Name(WeatherKind k)
        {
            switch (k)
            {
                case WeatherKind.Clear: return "clear";
                case WeatherKind.Cloudy: return "cloudy";
                case WeatherKind.Overcast: return "overcast";
                case WeatherKind.Fog: return "fog";
                case WeatherKind.Drizzle: return "drizzle";
                case WeatherKind.Rain: return "rain";
                case WeatherKind.HeavyRain: return "heavy rain";
                case WeatherKind.Thunderstorm: return "thunderstorm";
                case WeatherKind.SevereThunderstorm: return "severe thunderstorm";
                case WeatherKind.Hail: return "hail";
                case WeatherKind.Snow: return "snow";
                case WeatherKind.HeavySnow: return "heavy snow";
                case WeatherKind.Blizzard: return "blizzard";
                case WeatherKind.Sleet: return "sleet";
                case WeatherKind.FreezingRain: return "freezing rain";
                case WeatherKind.DustStorm: return "dust storm";
                case WeatherKind.HighWind: return "high wind";
            }
            return "";
        }
    }
}
