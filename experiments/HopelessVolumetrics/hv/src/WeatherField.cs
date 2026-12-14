// The weather at a point on the ground, which is what another plugin can use.
//
// WHY THIS FILE EXISTS. HopelessHydro simulates the water - lakes, rivers, the
// sea, waves, swell, wet banks - and it needs three numbers from the sky to do
// it: the wind at 10 m, the rain rate, and how much of that rain the rivers
// get. The game gives it none of them. Keen's IMyWeatherEffects returns a
// weather NAME at a point ("RainLight", "ThunderstormHeavy"), an intensity, and
// a wind multiplier, and Hydro's own source says what it had to do about that:
//
//     "It has no wind direction and no rain rate. So, all CHOSEN and labelled:
//        wind     U10 = BaseWind x the multiplier
//        heading  drifting slowly: two slow sines about a fixed heading
//        rain     mm/h by weather (RainLight 2.5, RainHeavy 10,
//                 ThunderstormLight 5, ThunderstormHeavy 30) x intensity"
//
// Every one of those is now DERIVED here. The wind comes from the three
// circulation belts - the trades, the westerlies and the polar easterlies, each
// where counting the cells puts it - backed and slowed by the Ekman spiral, and
// riding the jet's own meander so that no two longitudes are alike.
//
// THAT CLAIM USED TO BE OVERSTATED AND IT IS WORTH SAYING SO. It read "the
// Ekman spiral under the LOCAL jet, a real vector with a real direction and no
// sines in it", and the direction part was honest while the word local was not:
// WindProfile.AtPoint blended a globally uniform boundary-layer wind into the
// local jet with weight z/tropopause, which at 10 m is 0.0009. Measured, the
// wind this file published ran from 10.3988 to 10.4330 m/s across the whole
// planet - a span of 34 millimetres a second, against a jet above it spanning
// 0 to 38. Hydro's invented wind at least had a drifting heading. The belts
// fixed it at the source. The rain rate comes from what the cloud's own plume condenses,
// sheds as precipitation, and loses to evaporation on the way down. The runoff
// comes from the rain against the soil's infiltration capacity.
//
// AND IT CLOSES THE CYCLE, which is the point. Hydro knows where the open water
// is; open water is where evaporation comes from; evaporation is what the
// clouds are made of. Rain falls into Hydro's lakes and rivers, Hydro's lakes
// and rivers feed the humidity, and the humidity makes the rain. Neither half
// of that is useful alone.
using System;

namespace HopelessVolumetrics
{
    /// <summary>The weather at one place on the ground.</summary>
    public struct SurfaceWeather
    {
        public double WindSpeed10m;      // m/s
        public double WindHeadingRad;    // bearing of the wind vector
        public double RainMmPerHour;     // area-mean at the ground
        public double RunoffFraction;    // 0..1, the share that runs off
        public double RunoffMultiplier;  // what Hydro scales its river sources by
        public double CloudBaseM;
        public double CloudTopM;
        public double FlashesPerMinute;
        public double SurfaceTempC;
        public double DewPointC;          // what the water budget settled at
        public double EvaporationMmPerDay;
        /// <summary>True when the column's water budget closed locally. False
        /// means the dew point is the sounding's own, either because no water
        /// temperature was given or because the column does not balance
        /// against its own surface - see Moisture.</summary>
        public bool BudgetClosed;
        public bool Raining { get { return RainMmPerHour > 0.05; } }
    }

    public static class WeatherField
    {
        /// <summary>Height the wind is quoted at, m. Ten metres, because that
        /// is the height every wind observation and every wave relation in the
        /// literature is referenced to - including the JONSWAP fetch relations
        /// Hydro uses for its swell.</summary>
        public const double AnemometerHeightM = 10.0;

        /// <summary>Infiltration capacity of ordinary soil, mm/h.
        ///
        /// The rate at which rain can soak in rather than run off. Measured
        /// values span a very wide range - sand takes 20 mm/h and more, clay
        /// under 5 - and 12 is a loam, in the middle of the band. It is an
        /// INPUT describing the ground, not a constant of nature, and it is the
        /// one number in this file that a different planet would want
        /// changed.</summary>
        public const double InfiltrationMmPerHour = 12.0;

        /// <summary>Infiltration capacity of FROZEN ground, mm/h.
        ///
        /// WHY THIS IS A SECOND NUMBER AND NOT A REFINEMENT. Water arriving as
        /// snowmelt does not meet the same ground that rain does. A pack only
        /// melts from the top, so the soil underneath it sits at or just below
        /// zero with its pores already full of percolated water and, usually,
        /// ice. Measured capacities for frozen silt and loam collapse by about
        /// an order of magnitude - 10 to 15 mm/h unfrozen against 0.5 to 2
        /// frozen - which is why observed snowmelt runoff RATIOS are 0.6 to
        /// 0.9 against 0.1 to 0.3 for summer rain on the same field.
        ///
        /// Leave it out and the spring flood quietly disappears: a 30 mm/day
        /// thaw read against dry loam raises rivers by one per cent, which is
        /// not a flood, it is a rounding error. Against frozen ground the same
        /// thaw gives seven, and it keeps giving it for weeks.</summary>
        public const double InfiltrationFrozenMmPerHour = 1.0;

        /// <summary>Fraction of the rain that runs off rather than soaking in.
        ///
        /// Infiltration-excess: the ground takes water up to its capacity and
        /// the rest runs off, so the runoff fraction is
        ///
        ///     f = R / (R + I)
        ///
        /// which is near zero for drizzle, a half when the rain matches the
        /// soil's capacity, and approaches one in a downpour. A saturating form
        /// rather than a threshold, because soil does not switch.</summary>
        public static double RunoffFraction(double rainMmPerHour)
        {
            double r = Math.Max(rainMmPerHour, 0.0);
            return r / (r + InfiltrationMmPerHour);
        }

        /// <summary>What Hydro multiplies its river sources by. Its own form is
        /// 1 + 0.1 x mm/h, marked CHOSEN; this is the same shape with the
        /// runoff actually computed, so a downpour on saturated ground raises
        /// the rivers more than the same rain soaking into dry loam.</summary>
        public static double RunoffMultiplier(double rainMmPerHour)
        {
            return 1.0 + RunoffFraction(rainMmPerHour)
                       * Math.Max(rainMmPerHour, 0.0) / 10.0;
        }

        /// <summary>What a consumer should ACTUALLY scale its rivers by, given
        /// both the rain falling now and the meltwater leaving the snowpack.
        ///
        /// WHY THIS IS NOT THE SAME AS THE RAIN'S MULTIPLIER, and why it is the
        /// one that matters. Infiltration excess is a property of the GROUND,
        /// not of the sky: soil takes up to its capacity and passes the rest
        /// on, and it cannot tell whether the water arriving came out of a
        /// cloud an hour ago or out of a snowpack that has been holding it
        /// since November. So the relation takes the TOTAL water reaching the
        /// surface.
        ///
        /// It is also where the spring flood comes from. A snowy winter puts
        /// essentially nothing into the rivers - the pack holds it - and then
        /// the thaw delivers the whole winter at once, at melt rates of 20 to
        /// 40 mm/day. Fed only the rain, a consumer sees a dry spring; fed the
        /// total, it sees the flood that actually happens.
        ///
        /// A model that adds snowFALL here instead would get it backwards
        /// twice: rivers that rise in midwinter, and run dry in spring.</summary>
        public static double RunoffMultiplierFrom(double rainMmPerHour,
            double meltMmPerHour)
        {
            double rain = Math.Max(rainMmPerHour, 0.0);
            double melt = Math.Max(meltMmPerHour, 0.0);
            // No guard on zero here: RunoffFractionFrom is the one place that
            // handles it, and a second copy of the same guard is dead code
            // that no test can reach.
            return 1.0 + RunoffFractionFrom(rain, melt) * (rain + melt) / 10.0;
        }

        /// <summary>The fraction of arriving water that runs off, given how
        /// much of it is meltwater - the quantity the observed runoff ratios
        /// are quoted as, and the one worth checking against them.</summary>
        public static double RunoffFractionFrom(double rainMmPerHour,
            double meltMmPerHour)
        {
            double rain = Math.Max(rainMmPerHour, 0.0);
            double melt = Math.Max(meltMmPerHour, 0.0);
            double total = rain + melt;
            if (total <= 0.0) return 0.0;
            // The capacity is whatever the water is arriving onto. Meltwater
            // means a pack, and a pack means frozen saturated soil beneath it,
            // so the capacity is blended by the melt's share - which also
            // makes rain-on-snow come out as the worst case of all: rain
            // rates onto frozen ground.
            double share = melt / total;
            double capacity = InfiltrationMmPerHour
                            + (InfiltrationFrozenMmPerHour
                               - InfiltrationMmPerHour) * share;
            return total / (total + capacity);
        }

        /// <summary>Area-mean rain rate at the ground, mm/h.
        ///
        /// NOT the rate inside the rain shaft, and this is the THIRD time this
        /// project has had to be careful about it. A plume's condensate flux
        /// through one square metre of its own updraft reaches hundreds of mm/h
        /// because a 26 m/s updraft carrying 15 g/kg really does carry that
        /// much water past a point. The number is right and it is not a rain
        /// rate.
        ///
        /// Two divisions get from one to the other, and the first version of
        /// this method did only the second:
        ///
        ///   1. the rain falls over its FOOTPRINT, not over the updraft. Storm
        ///      already derives that - the cold pool's reach, because rain and
        ///      cold air arrive in the same place - so the core flux is scaled
        ///      by (R_core / R_rain)^2.
        ///   2. and only part of the sky has a storm under it at all.
        ///
        /// Multiplying the core flux by the CLOUD fraction instead of the storm
        /// fraction gave 192 mm/h as an area mean on a storm sounding, which is
        /// the world-record-rainfall regime, from treating 45 per cent of the
        /// sky as a three-kilometre convective core. With both divisions a
        /// storm day comes out a few mm/h, which is what a storm day is.</summary>
        public static double SurfaceRain(Sounding s, double coverFraction,
                                          bool maritime, double radiusM,
                                          int bins = 180, double topM = 18000.0)
        {
            double share = Math.Min(Math.Max(coverFraction, 0.0), 1.0);
            var st = Storms.Raise(s, radiusM, maritime);
            if (!st.Exists || st.RainFootprintM <= 0.0)
            {
                // NO COLD POOL, SO NO SPREADING: an ordinary cloud's rain falls
                // on roughly its own footprint, so the ground flux times the
                // cloud fraction IS the area mean. Only a storm needs the
                // second division, because only a storm has a cold pool whose
                // reach is much wider than its core.
                //
                // This branch is why trade cumulus drizzle at all. Without it
                // every cloud too shallow to be a storm reported exactly zero
                // rain, and a trade cumulus field does drizzle - lightly, and
                // mostly into air too dry for it to reach the ground, which
                // Rain.Evaporate already decides.
                return 3600.0 * PlumeGroundFlux(s, maritime, radiusM, bins,
                                                 topM) * share;
            }
            // Storm gives the depth a gauge under the footprint collects over
            // the cell's life; a rate is that over the life.
            double hours = st.LifetimeSeconds / 3600.0;
            if (hours <= 0.0) return 0.0;
            double underFootprint = st.RainfallMm / hours;    // mm/h
            // And the footprint's own share of the sky, bounded by the cloud
            // fraction: a storm cannot rain where there is no cloud.
            return underFootprint * share;
        }

        /// <summary>What reaches the ground under one plume, kg/(m^2 s) per
        /// unit of the plume's own area.</summary>
        public static double PlumeGroundFlux(Sounding s, bool maritime,
                                              double radiusM, int bins = 180,
                                              double topM = 18000.0)
        {
            double dropletN = maritime ? CloudProfile.MaritimeDroplets
                                       : CloudProfile.ContinentalDroplets;
            var pl = Plume.Rise(s, radiusM, topM, 20.0, dropletN);
            if (pl.Count == 0) return 0.0;
            double dz = topM / bins;
            var shed = new double[bins];
            var rate = new double[bins];
            foreach (var l in pl)
            {
                int i = (int)(l.Height / dz);
                if (i < 0 || i >= bins || l.Rain <= 0.0) continue;
                double pr = Humidity.Density(l) * Math.Max(l.W, 0.0) * l.Rain;
                shed[i] += pr;
                rate[i] += 3600.0 * pr;
            }
            var rh = new double[bins];
            for (int i = 0; i < bins; i++)
                rh[i] = s.RhProfile != null && s.RhProfile.Length == bins
                    ? s.RhProfile[i] : s.FreeTropRhAt((i + 0.5) * dz);
            double ground;
            Rain.Evaporate(s, shed, rate, rh, dz, out ground);
            return ground;
        }

        /// <summary>Everything, for one point on the ground.</summary>
        public static SurfaceWeather At(Sounding s, WindProfile wind,
                                         Synoptic syn, double latDeg,
                                         double lonRad, double coverFraction,
                                         bool maritime,
                                         double stormRadiusM = 1500.0,
                                         double waterTempC = double.NaN,
                                         double openWaterFraction = 0.0,
                                         double importKgPerM2S = 0.0)
        {
            var w = new SurfaceWeather();
            double east, north;
            wind.AtPoint(syn, latDeg, lonRad, AnemometerHeightM,
                         out east, out north);
            w.WindSpeed10m = Math.Sqrt(east * east + north * north);
            w.WindHeadingRad = Math.Atan2(north, east);
            w.SurfaceTempC = s.SurfaceTemp;

            // THE CYCLE CLOSES HERE, if the caller knows what is under the
            // point. Given a surface temperature and how much of the ground is
            // open water, the dew point stops being an INPUT and becomes the
            // value at which the column's own water budget balances. Without it
            // - no Hydro loaded, or no water under this point - the sounding
            // keeps the dew point it was built with, which is what this model
            // did before, so nothing regresses.
            if (!double.IsNaN(waterTempC))
            {
                var mb = Moisture.Close(ref s, waterTempC, openWaterFraction,
                             w.WindSpeed10m, coverFraction, maritime,
                             stormRadiusM, importKgPerM2S);
                w.EvaporationMmPerDay = mb.EvaporationMmPerDay;
                w.BudgetClosed = mb.Balanced;
            }
            w.DewPointC = s.SurfaceDewPoint;

            var cp = CloudProfile.FromSounding(s, maritime, stormRadiusM);
            w.CloudBaseM = cp.BaseM;
            w.CloudTopM = cp.TopM;

            w.RainMmPerHour = SurfaceRain(s, coverFraction, maritime,
                                          stormRadiusM);
            w.RunoffFraction = RunoffFraction(w.RainMmPerHour);
            w.RunoffMultiplier = RunoffMultiplier(w.RainMmPerHour);

            var st = Storms.Raise(s, stormRadiusM, maritime);
            bool el; double zone, flash, init;
            Electrification.Assess(s, st, maritime, out el, out zone,
                                   out flash, out init);
            w.FlashesPerMinute = el ? flash : 0.0;
            return w;
        }

        /// <summary>Evaporation from open water, kg/(m^2 s).
        ///
        /// THE OTHER HALF OF THE CYCLE, and the half this model could not do
        /// before, because nothing told it where the water was. A bulk
        /// aerodynamic flux:
        ///
        ///     E = rho Ce U (q_sat(Tw) - q_air)
        ///
        /// the wind carrying away the difference between what the air could
        /// hold at the water's temperature and what it holds. Ce is the Dalton
        /// number, about 1.3e-3 over the sea - the same order as the exchange
        /// coefficients the cyclone calculation uses, and for the same reason:
        /// they are the same physics.
        ///
        /// MEASURED, over a 29 C sea at 80 per cent humidity:
        ///
        ///     U10 = 2 m/s    1.3 mm/day
        ///     U10 = 5        3.4
        ///     U10 = 7        4.7      <- observed tropical ocean is 4 to 6
        ///     U10 = 10       6.7
        ///     U10 = 20      13.4
        ///
        /// The observed tropical mean wind is 5 to 8 m/s, so the observed 4 to
        /// 6 mm a day falls exactly where this puts it. An earlier version of
        /// this comment said the formula ran high by a factor of two to three;
        /// that was written before the sweep was run and it was simply wrong.
        /// It is right, at the wind speed the tropics actually have.</summary>
        public const double DaltonNumber = 1.3e-3;
        public const double ObservedTropicalEvapMmPerDay = 5.0;

        public static double OpenWaterEvaporation(double waterTempC,
                                                   double airTempC,
                                                   double airRh,
                                                   double windSpeed10m,
                                                   double pressureHpa
                                                       = Const.P0)
        {
            double qSat = Thermo.SaturationMixingRatio(waterTempC, pressureHpa);
            double qAirSat = Thermo.SaturationMixingRatio(airTempC,
                                                           pressureHpa);
            double qAir = Math.Min(Math.Max(airRh, 0.0), 1.0) * qAirSat;
            double tK = Math.Max(airTempC + 273.15, 1.0);
            double rho = 100.0 * pressureHpa / (Const.Rd * tK);
            double u = Math.Max(windSpeed10m, 0.0);
            return Math.Max(rho * DaltonNumber * u * (qSat - qAir), 0.0);
        }

        /// <summary>That evaporation as a depth per day, mm, which is the unit
        /// every observation of it is quoted in.</summary>
        public static double EvaporationMmPerDay(double kgPerM2PerS)
        {
            return kgPerM2PerS * 86400.0;
        }
    }
}
