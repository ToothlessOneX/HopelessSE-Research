// SNOW ON THE GROUND, WHICH IS WHERE A PLANET KEEPS ITS WATER.
//
// WHY THIS IS NOT A COSMETIC FILE. Snow is the biggest reservoir in the fast
// water cycle. Rain that falls today is in the river today; snow that falls
// today is in the river in April. A hydrology fed by precipitation alone has
// rivers that rise in midwinter and run dry in spring, which is backwards -
// the spring flood IS the snowpack. So the snow has to be a STORE with a mass
// balance, not a texture.
//
// WHAT IS TRACKED, and why each one earns its place:
//
//   SWE           snow water equivalent, mm. This is the water. Everything
//                 else is about how it is arranged.
//   DENSITY       what turns water into DEPTH, which is what is seen and what
//                 a player walks through. Fresh snow is mostly air at 50 to
//                 150 kg/m^3 and settles to 300 to 500 over days.
//   AGE           because snow gets dirtier and coarser and darker as it sits,
//                 and the albedo is half of why it survives at all.
//   COLD CONTENT  the energy a sub-freezing pack must absorb before any of it
//                 can melt. Without it the first warm morning after a cold
//                 snap melts a metre of snow, which is not what happens.
//
// THE MELT IS AN ENERGY BALANCE AND NOT A DEGREE-DAY FACTOR. Degree-day
// melting is a fitted number per place and per season and this model has no
// business carrying one, because every term it stands in for is already here:
// the insolation is in DayCycle, the longwave is in Overturning, the sensible
// flux is in Moisture, and the albedo is right below. Melting is what is left
// over after the surface has balanced its books, divided by the latent heat of
// fusion.
using System;

namespace HopelessVolumetrics
{
    public struct SnowState
    {
        /// <summary>The water in the pack, mm. This is the quantity the
        /// hydrology cares about and the only one that is conserved.</summary>
        public double SweMm;

        /// <summary>Bulk density, kg/m^3.</summary>
        public double DensityKgM3;

        /// <summary>Days since the last fresh snow fell on it.</summary>
        public double AgeDays;

        /// <summary>How much energy the pack still has to absorb before it is
        /// isothermal at zero and can start melting, MJ/m^2. Always positive
        /// or zero.</summary>
        public double ColdContentMJ;

        public bool Exists { get { return SweMm > 0.01; } }

        /// <summary>What you would measure with a ruler, mm.</summary>
        public double DepthMm
        {
            get
            {
                return DensityKgM3 > 1.0
                    ? SweMm * Const.RhoWater / DensityKgM3 : 0.0;
            }
        }
    }

    /// <summary>What one step of the snowpack did, for the hydrology to
    /// take.</summary>
    public struct SnowStep
    {
        /// <summary>Water leaving the pack for the ground, mm. Melt plus any
        /// rain that fell on the snow and ran through it.</summary>
        public double OutflowMm;

        public double MeltMm, SublimationMm, SnowfallMm, RainOnSnowMm;

        /// <summary>Rain that froze inside the pack instead of running out of
        /// it, mm. This is mass ADDED to the store, and it is why a midwinter
        /// thaw builds an ice lens rather than a flood.</summary>
        public double RefreezeMm;

        /// <summary>The pack's albedo over the step, which is also what the
        /// radiation budget should have used.</summary>
        public double Albedo;

        /// <summary>Energy available for melting after the pack's books are
        /// balanced, W/m^2. Negative means it is getting colder instead.
        /// </summary>
        public double NetEnergyWPerM2;

        public string Why;
    }

    public static class Snowpack
    {
        /// <summary>Specific heat of ice, J/(kg K).</summary>
        public const double CIce = 2100.0;

        /// <summary>Latent heat of fusion and of sublimation, J/kg.</summary>
        public const double Lf = 3.34e5;
        public const double Ls = 2.834e6;

        /// <summary>Albedo of snow that fell an hour ago and of snow that has
        /// been sitting there all spring. MEASURED, and they are the two ends
        /// everyone quotes: 0.85 for fresh, 0.45 for old melting snow that has
        /// coarsened and collected dust.</summary>
        public const double FreshAlbedo = 0.85;
        public const double OldAlbedo = 0.45;

        /// <summary>How fast it gets there, days. Also measured, and the two
        /// values differ by a factor of three for a physical reason: a melting
        /// pack's grains coarsen and its meltwater carries dirt to the
        /// surface, while a cold pack only slowly loses its sharp new
        /// crystals.</summary>
        public const double ColdDecayDays = 7.0;
        public const double MeltDecayDays = 2.0;

        /// <summary>Densities, kg/m^3. The floor is what fresh cold snow falls
        /// at and the ceiling is what a settled spring pack reaches; both are
        /// measured and both are the ends of the ranges every snow survey
        /// reports.</summary>
        public const double MinDensity = 50.0;
        public const double MaxDensity = 500.0;

        /// <summary>Solid ice, kg/m^3. Refrozen rain cannot make a pack denser
        /// than the ice it becomes.</summary>
        public const double IceDensity = 917.0;

        /// <summary>Settling time of fresh snow towards the ceiling, days, at
        /// freezing. It is strongly temperature dependent - a pack at -20 C
        /// barely settles at all - which is handled below rather than being
        /// averaged away.</summary>
        public const double SettleDays = 5.0;

        /// <summary>Density of the snow that is falling now, kg/m^3.
        ///
        /// Taken straight from the depth-to-water ratio the precipitation
        /// scheme already uses, so a screen that says 18 to 1 and a pack that
        /// is 56 kg/m^3 are the same statement twice rather than two
        /// numbers.</summary>
        public static double FreshDensity(double surfaceTempC)
        {
            double ratio = Precipitation.SnowRatio(Math.Min(surfaceTempC, 0.0));
            if (ratio <= 0.0) ratio = 10.0;
            double d = Const.RhoWater / ratio;
            return Math.Min(Math.Max(d, MinDensity), MaxDensity);
        }

        /// <summary>Albedo of a pack of this age, under this surface
        /// temperature.</summary>
        public static double Albedo(double ageDays, double surfaceTempC)
        {
            double tau = surfaceTempC >= 0.0 ? MeltDecayDays : ColdDecayDays;
            double k = Math.Exp(-Math.Max(ageDays, 0.0) / tau);
            return OldAlbedo + (FreshAlbedo - OldAlbedo) * k;
        }

        /// <summary>The energy a pack this cold has to take on before it can
        /// melt, MJ/m^2. A metre of 300 kg/m^3 snow at -10 C needs 6.3 MJ,
        /// which at 100 W/m^2 is seventeen hours of sunshine before a single
        /// millimetre runs off.</summary>
        public static double ColdContentMJ(double sweMm, double packTempC)
        {
            if (sweMm <= 0.0 || packTempC >= 0.0) return 0.0;
            double massKg = sweMm;                       // mm of water = kg/m^2
            return massKg * CIce * (-packTempC) / 1.0e6;
        }

        /// <summary>Melt, mm of water per hour, from the energy left over.
        ///
        /// 100 W/m^2 melts 1.08 mm an hour, which over a spring day is the
        /// twenty to forty millimetres a snow course measures. There is no
        /// degree-day factor anywhere in this file.</summary>
        public static double MeltMmPerHour(double netEnergyWPerM2)
        {
            if (netEnergyWPerM2 <= 0.0) return 0.0;
            return netEnergyWPerM2 * 3600.0 / Lf;
        }

        /// <summary>Sublimation, mm of water per hour - snow going straight to
        /// vapour without melting first.
        ///
        /// It matters, and in cold dry country it is most of what removes the
        /// pack: the same bulk aerodynamic formula the open water uses, with
        /// the latent heat of SUBLIMATION and saturation over ICE, which is
        /// the whole difference.</summary>
        public static double SublimationMmPerHour(double surfaceTempC,
            double airTempC, double airRh, double windMs,
            double pressureHpa = Const.P0)
        {
            double es = Thermo.SaturationVapourPressureIce(
                            Math.Min(surfaceTempC, 0.0));
            double ea = Thermo.SaturationVapourPressure(airTempC)
                      * Math.Min(Math.Max(airRh, 0.0), 1.0);
            double diff = es - ea;
            if (diff <= 0.0) return 0.0;                 // deposition, not loss
            // The same transfer coefficient the open-water evaporation uses,
            // scaled from vaporisation to sublimation.
            double kg = WeatherField.OpenWaterEvaporation(
                Math.Min(surfaceTempC, 0.0), airTempC, airRh, windMs,
                pressureHpa);
            if (kg <= 0.0) return 0.0;
            // Scaled from vaporisation to sublimation. The guard above is the
            // only one: the bulk formula is written against water saturation,
            // and between ice saturation and water saturation there is a band
            // - snow at -5 C under air at -2 C and 78 per cent - where the
            // water form still reads evaporation while the pack is in fact
            // GROWING frost. That band is the Bergeron effect at the ground,
            // and taking the water answer there eats the pack on exactly the
            // days it should be gaining.
            return kg * 3600.0 * (Const.Lv / Ls);
        }

        /// <summary>Heat carried into the pack by rain falling on it, W/m^2.
        /// Warm rain on snow is a flood, and this is why: every millimetre of
        /// 5 C rain brings 21 kJ, and the pack needs 334 kJ to melt a
        /// millimetre, so an hour of 10 mm/h rain at 5 C melts 0.6 mm - small,
        /// but it arrives on a pack that is already at zero and running.
        /// </summary>
        public static double RainHeatWPerM2(double rainMmPerHour,
                                            double rainTempC)
        {
            if (rainMmPerHour <= 0.0 || rainTempC <= 0.0) return 0.0;
            double cw = 4186.0;                          // J/(kg K)
            return rainMmPerHour * cw * rainTempC / 3600.0;
        }

        /// <summary>One step of the pack's books.
        ///
        /// <paramref name="netRadiationWPerM2"/> is the shortwave the surface
        /// absorbs plus its longwave balance, with the pack's OWN albedo
        /// already applied by the caller - which is why Albedo is reported
        /// back: a radiation budget that used bare ground for a snow-covered
        /// field is wrong by half.</summary>
        public static SnowStep Step(ref SnowState s,
            double snowfallMmPerHour, double rainMmPerHour,
            double surfaceTempC, double airTempC, double airRh,
            double windMs, double netRadiationWPerM2, double sensibleWPerM2,
            double hours)
        {
            var r = new SnowStep();
            r.Why = "";
            if (hours <= 0.0) { r.Albedo = Albedo(s.AgeDays, surfaceTempC); return r; }

            // ---- what fell -------------------------------------------------
            r.SnowfallMm = Math.Max(snowfallMmPerHour, 0.0) * hours;
            r.RainOnSnowMm = Math.Max(rainMmPerHour, 0.0) * hours;

            if (r.SnowfallMm > 0.0)
            {
                double fresh = FreshDensity(surfaceTempC);
                double oldSwe = s.SweMm;
                double newSwe = oldSwe + r.SnowfallMm;
                // Densities combine by DEPTH, not by mass: a metre of light
                // snow on a centimetre of ice is still mostly light snow.
                double oldDepth = s.DepthMm;
                double newDepth = r.SnowfallMm * Const.RhoWater / fresh;
                double totalDepth = oldDepth + newDepth;
                s.DensityKgM3 = totalDepth > 0.0
                    ? newSwe * Const.RhoWater / totalDepth : fresh;
                s.SweMm = newSwe;
                // Fresh snow resets the clock in proportion to how much of the
                // surface it covers; ten millimetres of water equivalent
                // buries whatever was there.
                double cover = Math.Min(r.SnowfallMm / 10.0, 1.0);
                s.AgeDays *= (1.0 - cover);
                // And it arrives at the air's temperature, so it brings cold
                // content with it.
                s.ColdContentMJ += ColdContentMJ(r.SnowfallMm,
                                       Math.Min(surfaceTempC, 0.0));
            }

            if (!s.Exists)
            {
                s.SweMm = 0.0; s.ColdContentMJ = 0.0; s.AgeDays = 0.0;
                r.Albedo = 0.0;
                r.OutflowMm = r.RainOnSnowMm;
                r.Why = "no snow on the ground";
                return r;
            }

            r.Albedo = Albedo(s.AgeDays, surfaceTempC);

            // ---- ageing and settling ---------------------------------------
            s.AgeDays += hours / 24.0;
            // Settling is slow in a cold pack and fast in a warm one, because
            // it is the ice crystals themselves creeping.
            double warmth = Math.Exp(Math.Min(surfaceTempC, 0.0) / 10.0);
            double tau = SettleDays / Math.Max(warmth, 0.05);
            double k = 1.0 - Math.Exp(-(hours / 24.0) / tau);
            // Settling only ever compacts. Written as a relaxation towards
            // MaxDensity it would FLUFF a pack that refrozen rain has already
            // driven past 500, so the gain is one-sided.
            double gain = (MaxDensity - s.DensityKgM3) * k;
            if (gain > 0.0) s.DensityKgM3 += gain;
            if (s.DensityKgM3 < MinDensity) s.DensityKgM3 = MinDensity;

            // ---- rain refreezing in a cold pack ----------------------------
            // Rain on a pack that is below freezing does not run off. It
            // percolates, meets ice, and freezes, releasing 334 kJ for every
            // kilogram and paying down exactly that much of the cold content
            // it froze against. So a January rain event ADDS to the store and
            // the river stays low, which is what gauges actually show; only
            // once the cold content is spent does rain run through.
            double through = r.RainOnSnowMm;
            if (through > 0.0 && s.ColdContentMJ > 0.0)
            {
                double capacityMm = s.ColdContentMJ * 1.0e6 / Lf;
                double refroze = Math.Min(through, capacityMm);
                double depthBefore = s.DepthMm;
                s.SweMm += refroze;
                s.ColdContentMJ -= refroze * Lf / 1.0e6;
                if (s.ColdContentMJ < 0.0) s.ColdContentMJ = 0.0;
                // It freezes as solid ice in the pores it ran into, so it adds
                // mass without adding depth - the pack gets denser, not deeper.
                if (depthBefore > 0.0)
                {
                    s.DensityKgM3 = s.SweMm * Const.RhoWater / depthBefore;
                    if (s.DensityKgM3 > IceDensity) s.DensityKgM3 = IceDensity;
                }
                r.RefreezeMm = refroze;
                through -= refroze;
            }

            // ---- the energy books ------------------------------------------
            double rainHeat = RainHeatWPerM2(rainMmPerHour, airTempC);
            double net = netRadiationWPerM2 + sensibleWPerM2 + rainHeat;
            r.NetEnergyWPerM2 = net;

            // Sublimation first: it takes mass and energy whether the pack is
            // melting or not.
            double sub = SublimationMmPerHour(surfaceTempC, airTempC, airRh,
                             windMs) * hours;
            if (sub > s.SweMm) sub = s.SweMm;
            r.SublimationMm = sub;
            s.SweMm -= sub;
            net -= sub * Ls / (hours * 3600.0);

            if (net <= 0.0)
            {
                // Cooling. The pack takes on cold content instead of melting,
                // and that is the energy a later warm spell has to pay back
                // before a drop runs off.
                s.ColdContentMJ += -net * hours * 3600.0 / 1.0e6;
                double cap = ColdContentMJ(s.SweMm, -40.0);
                if (s.ColdContentMJ > cap) s.ColdContentMJ = cap;
                r.OutflowMm = through;
                r.Why = r.RefreezeMm > 0.0
                      ? "losing heat; the rain froze in rather than ran off"
                      : "the pack is losing heat; nothing melts";
                return r;
            }

            double energyMJ = net * hours * 3600.0 / 1.0e6;
            if (s.ColdContentMJ > 0.0)
            {
                double used = Math.Min(s.ColdContentMJ, energyMJ);
                s.ColdContentMJ -= used;
                energyMJ -= used;
                if (energyMJ <= 0.0)
                {
                    r.OutflowMm = through;
                    r.Why = "warming a cold pack towards zero first";
                    return r;
                }
            }

            double melt = energyMJ * 1.0e6 / Lf;          // kg/m^2 = mm
            if (melt > s.SweMm) melt = s.SweMm;
            r.MeltMm = melt;
            s.SweMm -= melt;

            // The pack holds some meltwater before it releases any - about
            // three per cent of its water equivalent, which is what a ripening
            // snowpack measures - but at this model's step length that is a
            // few minutes of delay and it is not tracked. The outflow is the
            // melt plus whatever rain ran through.
            r.OutflowMm = melt + through;

            if (!s.Exists)
            {
                s.SweMm = 0.0; s.DensityKgM3 = 0.0;
                s.AgeDays = 0.0; s.ColdContentMJ = 0.0;
                r.Why = "the last of it went";
            }
            else r.Why = melt > 0.0 ? "melting" : "holding";
            return r;
        }
    }
}
