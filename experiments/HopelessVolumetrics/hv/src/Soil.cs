// WHERE THE WATER GOES WHEN IT SOAKS IN, AND WHEN IT COMES BACK OUT.
//
// WHY THIS FILE EXISTS. The runoff relation already said what share of the
// rain runs off - infiltration excess, R/(R+I) - and then threw the other
// share away. So the water that soaked in left the model entirely, and a river
// fed by this ran only while it was actually raining or melting. Two days
// after a storm it was dry.
//
// Real rivers run in August. They run because the soil they drain is a
// reservoir that was filled in spring and leaks for months, and that slow leak
// - baseflow - is most of the annual flow of most rivers. The snowpack work
// gave this model the seasonal store for SNOW; this is the one for everything
// else, and the two together are why a river has a hydrograph instead of a
// switch.
//
// AND IT IS WHY THE SAME STORM DOES DIFFERENT THINGS. Antecedent moisture is
// the first thing a flood forecaster looks at: 30 mm on dry ground is a wet
// afternoon, and 30 mm on ground already full is a flood. A model with no soil
// store cannot tell those apart, because it has nowhere to remember the week
// before. This one can, and the behaviour falls out rather than being written:
// see the two identical storms in the checks, one of which floods.
//
// TWO MECHANISMS, NOT ONE. Runoff happens for two different reasons and
// hydrology has separate names for them:
//
//   INFILTRATION EXCESS   the rain arrives faster than the soil can take it
//                         in, however empty the soil is. Already modelled,
//                         in WeatherField.RunoffFractionFrom.
//   SATURATION EXCESS     the soil is simply full, however gently it rains.
//                         This file, and it is the one that needs a store.
//
// Both are needed: the first makes a cloudburst flood a desert, the second
// makes a drizzle flood a bog.

using System;

namespace HopelessVolumetrics
{
    /// <summary>The water in one column of soil, mm. A store, like the
    /// snowpack, with a mass balance rather than a multiplier.</summary>
    public struct SoilState
    {
        /// <summary>Water held in the root zone, mm.</summary>
        public double WaterMm;

        /// <summary>How full it is, 0 to 1, against the drainable capacity.
        /// This is the number that decides whether the next storm floods.
        /// </summary>
        public double Wetness
        {
            get
            {
                double c = Soil.CapacityMm;
                return c > 0.0 ? Math.Min(Math.Max(WaterMm / c, 0.0), 1.0) : 0.0;
            }
        }
    }

    /// <summary>What one step did, all in mm over the step.</summary>
    public struct SoilStep
    {
        /// <summary>Water that reached the channel fast: the share that could
        /// not get in, plus the share that got in and immediately came back
        /// out because the soil was full.</summary>
        public double QuickflowMm;

        /// <summary>Water that reached the channel slowly, out of the store.
        /// THIS is why a river runs between storms.</summary>
        public double BaseflowMm;

        public double InfiltratedMm;
        public double EvapotranspiredMm;
        public double SaturationExcessMm;
        public string Why;

        public double TotalRunoffMm { get { return QuickflowMm + BaseflowMm; } }
    }

    public static class Soil
    {
        /// <summary>Drainable water the root zone can hold, mm.
        ///
        /// Derived, not chosen: a root zone about a metre deep, a loam of
        /// porosity 0.45 holding water between field capacity (0.30 by volume)
        /// and the wilting point (0.12) - so 0.18 of a metre, 180 mm, is what
        /// is actually available to drain or to be transpired. Measured plant-
        /// available water for loams runs 120 to 200 mm a metre, so this is
        /// the middle of the band and the same loam the infiltration capacity
        /// in WeatherField describes.</summary>
        public const double RootZoneM = 1.0;
        public const double FieldCapacity = 0.30;
        public const double WiltingPoint = 0.12;
        public const double CapacityMm =
            (FieldCapacity - WiltingPoint) * RootZoneM * 1000.0;

        /// <summary>Baseflow recession time constant, DAYS.
        ///
        /// A soil column drains under its own weight, and Darcy's law makes
        /// that outflow proportional to how much is in it, so storage decays
        /// exponentially and the constant is a time. It is measurable directly
        /// off a real hydrograph - the straight part of a log-discharge
        /// recession after a storm - and for small catchments it comes out at
        /// 10 to 60 days. Thirty is the middle.
        ///
        /// This single number sets how long a river keeps running after the
        /// rain stops, so it is the one worth knowing is a measurement.</summary>
        public const double RecessionDays = 30.0;

        /// <summary>Potential evapotranspiration falls off as the soil dries,
        /// because a plant cannot pull water it cannot reach. Below this
        /// fraction of capacity the soil gives up water in proportion to what
        /// is left - the standard piecewise form, and the reason a drought
        /// deepens slowly at first and then quickly.</summary>
        public const double StressThreshold = 0.5;

        /// <summary>Baseflow out of a store, mm/h - the INSTANTANEOUS rate.
        /// Linear reservoir: the outflow is the storage over the recession
        /// constant, which is what makes the decay exponential.
        ///
        /// Step does not call this, because over a long step the rate changes
        /// as the store empties and the exact answer is the integral below.
        /// The two are tied together by a check that they agree in the limit
        /// of a short step; without that this accessor could drift away from
        /// the water actually being removed and nothing would notice.</summary>
        public static double BaseflowMmPerHour(double waterMm)
        {
            if (waterMm <= 0.0) return 0.0;
            return waterMm / (RecessionDays * 24.0);
        }

        /// <summary>Water that drains out of a store over a whole step, mm.
        ///
        /// THE EXACT INTEGRAL, not a step forward. An exponential decay has a
        /// closed form, and using it means the answer does not depend on how
        /// finely the step is chopped - one 30-day step and 720 hourly steps
        /// give the same number. Stepped forward as rate x time it would also
        /// drain MORE THAN THE STORE HOLDS for any step longer than the
        /// recession constant, which is not a rounding error, it is a river
        /// that runs backwards.</summary>
        public static double DrainedMm(double waterMm, double hours)
        {
            if (waterMm <= 0.0 || hours <= 0.0) return 0.0;
            return waterMm * (1.0 - Math.Exp(-hours / (RecessionDays * 24.0)));
        }

        /// <summary>How much of the potential evapotranspiration the soil can
        /// actually supply, 0 to 1.</summary>
        public static double StressFactor(double waterMm)
        {
            if (waterMm <= 0.0) return 0.0;
            double w = waterMm / CapacityMm;
            if (w >= StressThreshold) return 1.0;
            return w / StressThreshold;
        }

        /// <summary>One step of the soil column.
        ///
        /// rainMmPerHour and meltMmPerHour are the water ARRIVING at the
        /// surface; potentialEtMmPerDay is what the atmosphere would take if
        /// the soil could supply it, which the weather model already computes
        /// as its evaporation. Everything is conserved: what arrives either
        /// runs off fast, runs off slow, leaves as vapour, or is still here.
        /// </summary>
        public static SoilStep Step(ref SoilState s, double rainMmPerHour,
            double meltMmPerHour, double potentialEtMmPerDay, double hours,
            bool groundFrozen = false)
        {
            var r = new SoilStep();
            r.Why = "";
            if (hours <= 0.0) return r;

            double rain = Math.Max(rainMmPerHour, 0.0) * hours;
            double melt = Math.Max(meltMmPerHour, 0.0) * hours;
            double arriving = rain + melt;

            // ---- infiltration excess: what cannot get in at this rate ------
            // The same relation the bridge publishes, so the fast path here
            // and the fast path a consumer sees are one number, not two.
            double fQuick = WeatherField.RunoffFractionFrom(
                                Math.Max(rainMmPerHour, 0.0),
                                Math.Max(meltMmPerHour, 0.0));
            if (groundFrozen) fQuick = 1.0;   // nothing enters frozen ground
            double quick = arriving * fQuick;
            double entering = arriving - quick;

            // ---- saturation excess: what gets in and finds no room ---------
            double room = CapacityMm - s.WaterMm;
            if (room < 0.0) room = 0.0;
            if (entering > room)
            {
                r.SaturationExcessMm = entering - room;
                quick += r.SaturationExcessMm;
                entering = room;
            }
            s.WaterMm += entering;
            r.InfiltratedMm = entering;
            r.QuickflowMm = quick;

            // ---- baseflow: the slow leak, and the whole point --------------
            // Integrated over the step rather than stepped forward, so a long
            // step cannot drain more than the store holds: an exponential
            // decay has an exact answer and using it means the result does not
            // depend on how finely the step is chopped.
            double drained = DrainedMm(s.WaterMm, hours);
            s.WaterMm -= drained;
            r.BaseflowMm = drained;

            // ---- evapotranspiration ----------------------------------------
            double pet = Math.Max(potentialEtMmPerDay, 0.0) * hours / 24.0;
            double et = pet * StressFactor(s.WaterMm);
            if (et > s.WaterMm) et = s.WaterMm;
            s.WaterMm -= et;
            r.EvapotranspiredMm = et;
            // No clamp here. The line above that caps et at what is actually
            // in the store is the one doing the work, and a second guard would
            // only hide it from the checks - as it did, until a break test
            // removed the first one and nothing failed.

            r.Why = groundFrozen
                      ? "frozen ground: everything ran off"
                  : r.SaturationExcessMm > 0.0
                      ? "the soil is full; the rest ran off"
                  : arriving > 0.0 ? "soaking in" : "draining";
            return r;
        }

        /// <summary>What a consumer should scale its river sources by, given
        /// the fast and the slow water together.
        ///
        /// The shape is the one Hydro already used - one plus the runoff depth
        /// per ten millimetres - but with BOTH paths in it, so a river no
        /// longer stops the moment the rain does. With an empty store this is
        /// exactly what WeatherField.RunoffMultiplierFrom gave before, which
        /// is what lets this be folded in without changing the bridge's
        /// contract: the meaning of the field has not changed, the number
        /// behind it has got better.</summary>
        public static double RunoffMultiplier(double quickMmPerHour,
            double baseMmPerHour)
        {
            return 1.0 + (Math.Max(quickMmPerHour, 0.0)
                        + Math.Max(baseMmPerHour, 0.0)) / 10.0;
        }
    }
}
