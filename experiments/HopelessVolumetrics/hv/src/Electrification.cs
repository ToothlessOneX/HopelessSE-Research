// How a cloud charges itself up, and when it starts throwing lightning.
//
// WHY A CLOUD IS A BATTERY AT ALL. Not friction, and not the rain falling -
// NON-INDUCTIVE REBOUND CHARGING. Graupel pellets fall through a cloud of much
// smaller ice crystals and collide with them; the collisions transfer charge,
// and the sign depends on whether the graupel is riming - growing by collecting
// supercooled liquid water - at the moment of impact. The heavy graupel then
// falls and the light crystals are carried up by the updraft, and the
// separation of the two IS the separation of the charge. Gravity does the work;
// the microphysics only decides the sign.
//
// So a cloud needs THREE THINGS AT ONCE to electrify, and this is the gate the
// model can test exactly:
//
//   1. graupel,
//   2. ice crystals,
//   3. SUPERCOOLED LIQUID WATER for the graupel to rime with,
//
// all in the same place, which in practice means the -10 to -20 C band. Above
// -10 C there is not enough ice; below about -25 C there is not enough liquid
// left. Observations put the non-inductive charge generation mainly between
// -10 and -20 C, around 450 to 350 hPa. A cloud whose top does not reach the
// freezing level cannot make lightning at all, however hard it rains - which
// is why warm maritime showers are silent.
//
// THE SIGN REVERSES, and that is what makes the TRIPOLE. Laboratory work
// (Takahashi 1978; Saunders and others since) finds the riming target charges
// NEGATIVELY in the cold, high-liquid-water part of the parameter space and
// POSITIVELY in the warm, low-liquid part. The highest temperature at which the
// rimer still charges negatively is around -15 C in the two-cloud experiments,
// and Takahashi reported negative charging at -7 C near 1 g/m^3 of liquid.
// Above about -10 C the rimer charges positive. So:
//
//   upper POSITIVE   above about -20 C, carried by the light ice crystals the
//                    updraft lifted out of the charging zone;
//   middle NEGATIVE  the -10 to -20 C band, on the graupel that stayed;
//   lower positive   weak, beneath it, on graupel that charged positive in the
//                    warmer air lower down.
//
// Observed charge densities run a few to about 12 pC/m^3.
//
// THE FIELD IT TAKES TO BREAK DOWN, and this is the part that surprises people.
// Dry air at sea level breaks down at about 3.2 MV/m. Fields measured inside
// thunderclouds hardly ever exceed 0.2 to 0.5 MV/m - a tenth of it - and yet
// lightning happens. The resolution is RELATIVISTIC RUNAWAY ELECTRON
// AVALANCHE: a fast electron can gain energy from the field faster than it
// loses it to collisions, and the threshold for that is about 286 kV/m at sea
// level, ten times lower. Both thresholds scale with AIR DENSITY, so at 14 km
// the runaway threshold is about 50 kV/m, which is squarely inside the measured
// range. That is why the initiation altitude is high in the cloud and not at
// its base.
using System;
using System.Collections.Generic;

namespace HopelessVolumetrics
{
    public static class Electrification
    {
        /// <summary>Top of the charging zone, C. Colder than this and there is
        /// too little supercooled liquid left for the graupel to rime with.</summary>
        public const double ChargingZoneCold = -20.0;

        /// <summary>Bottom of the charging zone, C. Warmer than this and there
        /// is too little ice.</summary>
        public const double ChargingZoneWarm = -10.0;

        /// <summary>Highest temperature at which a riming target still charges
        /// NEGATIVELY, C. The two-cloud laboratory experiments put it near
        /// -15 C; Takahashi (1978) reported negative charging as warm as -7 C
        /// at about 1 g/m^3 of liquid water, and the experiments generally show
        /// positive riming above about -10 C. -10 is taken as the reversal
        /// because it is the value the charge structure implies.</summary>
        public const double ReversalTempC = -10.0;

        /// <summary>Liquid water content at which the sign reverses at the
        /// reversal temperature, g/m^3. Takahashi's figure.</summary>
        public const double ReversalEwGPerM3 = 1.0;

        /// <summary>Conventional breakdown field of air at sea level, V/m.
        /// 32 kV/cm.</summary>
        public const double ConventionalBreakdown = 3.2e6;

        /// <summary>Relativistic runaway avalanche threshold at sea level, V/m.
        /// 2.86 kV/cm - a tenth of conventional breakdown, and the one that
        /// matters, because cloud fields never reach the other.</summary>
        public const double RunawayBreakdown = 2.86e5;

        /// <summary>Fields actually measured between the main charge regions of
        /// a thundercloud, V/m: 0.2 to 0.5 kV/cm.</summary>
        public const double ObservedFieldLow = 2.0e4;
        public const double ObservedFieldHigh = 5.0e4;

        /// <summary>Observed charge density in a thundercloud, C/m^3. A few to
        /// about 12 pC/m^3.</summary>
        public const double ObservedChargeDensityLow = 2.0e-12;
        public const double ObservedChargeDensityHigh = 1.2e-11;

        /// <summary>Price and Rind (1992), as the operational models implement
        /// it: flashes per minute from the cloud-top height in km.
        ///
        ///     continental   F = 3.44e-5 H^4.9
        ///     maritime      F = 6.57e-6 H^4.9     (Michalon 1999)
        ///
        /// Read out of the WRF source rather than a paper, because that is the
        /// form in use. The fifth power is not a fit anyone chose for
        /// convenience: flash rate goes with the volume of the updraft above
        /// the freezing level, and that volume grows roughly as the cube of the
        /// depth while the charging rate grows with the velocity too.
        ///
        /// The land/sea factor of 5.2 is the largest single contrast in global
        /// lightning, and it is a microphysical one: continental updrafts are
        /// stronger and their cloud bases higher, so they carry more liquid
        /// water above the freezing level and rime harder.
        ///
        /// Quoted PER 1296 km^2, a 36 km reference grid, which is about the
        /// footprint of a mesoscale system rather than of one cell.</summary>
        public const double PriceRindContinental = 3.44e-5;
        public const double PriceRindMaritime = 6.57e-6;
        public const double PriceRindExponent = 4.9;
        public const double PriceRindAreaKm2 = 1296.0;

        public static double FlashesPerMinute(double cloudTopM, bool maritime)
        {
            double km = Math.Max(cloudTopM, 0.0) / 1000.0;
            if (km <= 0.0) return 0.0;
            double c = maritime ? PriceRindMaritime : PriceRindContinental;
            return c * Math.Pow(km, PriceRindExponent);
        }

        /// <summary>Breakdown field at a pressure and temperature, V/m. Both
        /// thresholds scale with air density, which is why lightning starts
        /// high in a cloud: the air up there needs a tenth of the field.</summary>
        public static double BreakdownField(double pressureHpa, double tempC,
                                             bool runaway = true)
        {
            double tK = Math.Max(tempC + 273.15, 1.0);
            double rho = 100.0 * Math.Max(pressureHpa, 1e-3) / (Const.Rd * tK);
            double rho0 = Const.P0 * 100.0 / (Const.Rd * Const.T0);
            double e0 = runaway ? RunawayBreakdown : ConventionalBreakdown;
            return e0 * rho / rho0;
        }

        /// <summary>Which way a riming graupel pellet charges, +1 or -1.
        ///
        /// The reversal line runs from cold-and-wet (negative) to warm-and-dry
        /// (positive). Expressed as the sign of the distance from the reversal
        /// point in the two variables the laboratory work uses: temperature and
        /// effective liquid water content.</summary>
        public static double RimerChargeSign(double tempC, double ewGPerM3)
        {
            if (tempC > ReversalTempC) return 1.0;
            if (ewGPerM3 >= ReversalEwGPerM3) return -1.0;
            // Cold but dry: the reversal line tilts, so a cold pellet with very
            // little liquid to rime with charges positive too.
            double f = ewGPerM3 / ReversalEwGPerM3;
            return f > 0.5 ? -1.0 : 1.0;
        }

        /// <summary>Rime accretion rate, g/m^3 times m/s - the single parameter
        /// the laboratory work found controls the charging, because it is the
        /// rate at which the pellet's surface is being wetted. EW times the
        /// speed the pellet moves through the droplets.</summary>
        public static double RimeAccretionRate(double ewGPerM3,
                                                double fallSpeedMs)
        {
            return Math.Max(ewGPerM3, 0.0) * Math.Max(fallSpeedMs, 0.0);
        }

        /// <summary>The charging zone of a plume: the depth of it between -10
        /// and -20 C that also has supercooled liquid water in it.
        ///
        /// All three conditions at once, which is the gate. A cloud can be 10 km
        /// tall and still have no charging zone if it has glaciated completely
        /// by the time it is cold enough.</summary>
        public static double ChargingZoneDepth(List<PlumeLevel> plume,
                                                double stepM = 20.0)
        {
            double d = 0.0;
            foreach (var l in plume)
                if (l.Temp <= ChargingZoneWarm && l.Temp >= ChargingZoneCold
                    && l.Ql > 1e-6)
                    d += stepM;
            return d;
        }

        /// <summary>Mean rime accretion rate through the charging zone.</summary>
        public static double ZoneRimeRate(List<PlumeLevel> plume)
        {
            double s = 0.0; int n = 0;
            foreach (var l in plume)
            {
                if (l.Temp > ChargingZoneWarm || l.Temp < ChargingZoneCold) continue;
                if (l.Ql <= 1e-6) continue;
                // The pellet's speed through the droplets is the difference
                // between its fall speed and the updraft carrying them; what
                // matters is the relative motion, and a graupel pellet falls at
                // 1 to 3 m/s through air that is rising much faster, so it is
                // the UPDRAFT that sweeps droplets onto it.
                s += RimeAccretionRate(l.Lwc * 1000.0, Math.Max(l.W, 1.0));
                n++;
            }
            return n > 0 ? s / n : 0.0;
        }

        /// <summary>Heights of the three charge regions, m. The tripole.</summary>
        public static void ChargeStructure(List<PlumeLevel> plume,
                                            out double lowerPositiveM,
                                            out double negativeM,
                                            out double upperPositiveM)
        {
            lowerPositiveM = negativeM = upperPositiveM = double.NaN;
            foreach (var l in plume)
            {
                if (double.IsNaN(lowerPositiveM) && l.Temp <= 0.0)
                    lowerPositiveM = l.Height;
                if (double.IsNaN(negativeM) && l.Temp <= ChargingZoneWarm)
                    negativeM = l.Height;
                if (double.IsNaN(upperPositiveM) && l.Temp <= ChargingZoneCold)
                    upperPositiveM = l.Height;
            }
        }

        /// <summary>Observed duration of a lightning flash, s.
        ///
        /// A flash is not a stroke: it is three or four return strokes over a
        /// couple of tenths of a second, which is why lightning flickers
        /// rather than blinks. 0.2 s is the short end of the observed range
        /// and the one that matters here, because the renderer is drawing the
        /// illumination the flash puts into the cloud.</summary>
        public const double FlashSeconds = 0.2;

        /// <summary>What the renderer needs to draw lightning: whether this
        /// storm is electrified at all, how often it flashes, where the flash
        /// starts and how deep the charged region is.</summary>
        public struct Flash
        {
            public bool Electrified;
            public double PerMinute;      // flashes per minute, PER STORM
            public double InitiationM;    // where the flash starts
            public double ZoneDepthM;     // depth of the charging zone
        }

        /// <summary>Assess a storm for the renderer, with the flash rate
        /// converted from Price and Rind's reference area to ONE STORM.
        ///
        /// The published rate is quoted per 1296 km^2, which is a mesoscale
        /// grid box rather than a cell. The renderer stands its storms on a
        /// lattice whose spacing is Storms.InflowLimitedRadius - the reach a
        /// cell gathers inflow over - so one storm owns pi r^2 of ground, and
        /// that is what the rate has to be scaled to. For the storm-day
        /// airmass the two areas differ by two per cent, which is a pleasing
        /// accident and not a reason to skip the conversion: a longer-lived
        /// system has a far wider reach and the ratio moves.</summary>
        public static Flash ForRender(Sounding s, Storm st, bool maritime)
        {
            var f = new Flash();
            bool el; double zone, perMin, init;
            Assess(s, st, maritime, out el, out zone, out perMin, out init);
            f.Electrified = el;
            f.ZoneDepthM = zone;
            f.InitiationM = init;
            if (!el) return f;
            double reach = Storms.InflowLimitedRadius(st);
            double areaKm2 = Math.PI * reach * reach / 1.0e6;
            f.PerMinute = perMin * (areaKm2 / PriceRindAreaKm2);
            return f;
        }

        /// <summary>Does this storm make lightning, and how much.</summary>
        public static void Assess(Sounding s, Storm st, bool maritime,
                                   out bool electrified, out double zoneDepthM,
                                   out double flashesPerMinute,
                                   out double initiationM)
        {
            electrified = false; zoneDepthM = 0.0;
            flashesPerMinute = 0.0; initiationM = double.NaN;
            if (!st.Exists) return;
            double dropletN = maritime ? CloudProfile.MaritimeDroplets
                                       : CloudProfile.ContinentalDroplets;
            var pl = Plume.Rise(s, st.CoreRadiusM, 20000.0, 20.0, dropletN);
            zoneDepthM = ChargingZoneDepth(pl);
            // A charging zone at all, and enough riming going on in it. The
            // threshold is the rime accretion rate at which the laboratory
            // work sees charging rather than a chosen number: 1 g/m^3 at 1 m/s.
            double rar = ZoneRimeRate(pl);
            electrified = zoneDepthM > 0.0
                       && rar >= ReversalEwGPerM3 * 1.0;
            if (!electrified) return;
            flashesPerMinute = FlashesPerMinute(st.TopM, maritime);
            // Initiation happens where the field first reaches the runaway
            // threshold, and because that threshold falls with air density it
            // is high in the cloud - at the top of the charging zone, where
            // the negative charge sits under the positive.
            foreach (var l in pl)
                if (l.Temp <= ChargingZoneCold)
                { initiationM = l.Height; break; }
        }
    }
}
