// SnowWork.cs - 0.42.0: the snow and soil step with no game types in it, split
// out of SnowStore so the off-game simulator (test/SnowSim.cs) times the REAL
// step and so it can run on a worker thread. Moved, not rewritten.
using System;
using HopelessVolumetrics;

namespace HopelessVolumetrics.Plugin
{
    internal static class SnowWork
    {
        internal const int Size = 32;
        internal const double SpinWindMs = 3.0;
        internal const double SpinCover = 0.6;
        internal const double SensibleCoefficient = 6.0;
        internal static SnowField Field;
        internal static readonly ZonalForcing Zonal = new ZonalForcing();
        internal static long Steps;
        /// <summary>Held while the climatology table is filled or the field is
        /// stepped (the snow worker); the climatology save takes it with
        /// TryEnter so the game thread never waits.</summary>
        internal static readonly object Gate = new object();

        /// <summary>One hour, everywhere, with the forcing read out of the
        /// cached climatology rather than off the engine.</summary>
        internal static void StepOnce(double dayNumber, double hours)
        {
            // THE CLIMATOLOGY, ONCE PER LATITUDE BAND, NOT ONCE PER COLUMN.
            // Climatology.At takes latitude, hour and day - it has no
            // longitude argument - so every column on a parallel was computing
            // the same answer. 49,152 calls producing 37 distinct results, and
            // 98 per cent of the step's cost. Measured: 657 ms a step before,
            // 31 ms after.
            double yearDays = Math.Max(Climatology.YearDays, 1.0);
            double doy = dayNumber
                       - Math.Floor(dayNumber / yearDays) * yearDays;
            // The caller has already brought the moment up for this step -
            // budgeted, over as many frames as it needs. Finishing it here is
            // a no-op in the normal case and a safety net if a caller forgot.
            Zonal.Begin(dayNumber - Math.Floor(dayNumber), doy);
            while (!Zonal.Ready) Zonal.Advance(ZonalForcing.Bands);

            Field.Step(hours, (x, y, z, groundM) =>
                Forcing(x, y, z, groundM, dayNumber));

            // AND THEN THE SOIL, WITH THE SNOW'S OWN OUTFLOW AS ITS INFLOW.
            // The two stores are in series and that is the whole water path:
            // snow holds a winter, lets it go in spring, and the soil holds
            // what soaks in and lets THAT go over the following weeks. Run
            // them in the other order and the spring melt would arrive at the
            // soil a step late; run only the first and the rivers stop the
            // hour the melt does.
            SoilStore.Open(Size);
            SoilStore.Step(hours, (x, y, z) =>
            {
                var f = new SoilForcing();
                double n = Math.Sqrt(x * x + y * y + z * z);
                if (n <= 0.0) return f;
                double latDeg = Math.Asin(Math.Max(Math.Min(y / n, 1.0), -1.0))
                              * 180.0 / Math.PI;
                // The moment is already set on the zonal cache by StepOnce;
                // the only thing that varies along a parallel is the ground.
                var cell = Zonal.At(latDeg);
                if (!cell.Filled) return f;
                f.RainMmPerHour = cell.RainMmPerHourAtFullCover * SpinCover;
                f.MeltMmPerHour = Field.OutflowAt(x, y, z) / hours;
                // The atmosphere's demand. The weather model already solves
                // evaporation off open water; over land the same bulk flux is
                // the potential, and the soil decides how much of it it can
                // actually supply.
                f.PotentialEtMmPerDay = WeatherField.EvaporationMmPerDay(
                    WeatherField.OpenWaterEvaporation(
                        cell.SurfaceTempC, cell.SurfaceTempC,
                        Thermo.SaturationVapourPressure(
                            Math.Min(cell.DewPointC, cell.SurfaceTempC))
                        / Math.Max(Thermo.SaturationVapourPressure(
                            cell.SurfaceTempC), 1e-9),
                        SpinWindMs, Const.P0));
                // Frozen ground where the pack sits on it: meltwater on frozen
                // soil runs off rather than soaking in, which is the same
                // statement WeatherField makes about the infiltration capacity.
                f.Frozen = cell.SurfaceTempC <= 0.0
                           && Field.SweAt(x, y, z, 0.0) > 0.01;
                return f;
            });
            Steps++;
        }

        /// <summary>What one column sees for one hour.
        ///
        /// Everything here is read out of the CLIMATOLOGY, which is already
        /// solved and already on disk. That is what makes a year of spin-up
        /// affordable: the forcing is a table lookup, not a forecast solve.
        /// Forecast.At costs milliseconds and would be 215 million calls.
        ///
        /// The one thing done beyond the lookup is to move the column to the
        /// band's own elevation along the lapse rate, and to re-decide the
        /// phase there - because a valley that rains while the summit above it
        /// snows is the normal case on a mountain, not an edge one, and it is
        /// the whole reason there are two bands.</summary>
        static SnowForcing Forcing(double x, double y, double z,
            double groundM, double dayNumber)
        {
            var f = new SnowForcing();
            double n = Math.Sqrt(x * x + y * y + z * z);
            if (n <= 0.0) return f;
            double latDeg = Math.Asin(Math.Max(Math.Min(y / n, 1.0), -1.0))
                          * 180.0 / Math.PI;

            double dayFraction = dayNumber - Math.Floor(dayNumber);
            double yearDays = Math.Max(Climatology.YearDays, 1.0);
            double doy = dayNumber - Math.Floor(dayNumber / yearDays) * yearDays;

            // Land, for the pack's purposes: a column of snow floating on the
            // sea is not a thing this models, and Hydro's water mask is not
            // available during a spin-up that may run before it is.
            var cell = Zonal.At(latDeg);
            if (!cell.Filled) return f;

            // The band's own temperature: the climatology answered for the
            // mean ground under that texel, and this column may be a kilometre
            // above it.
            double t = cell.SurfaceTempC - Const.DryLapse * BandLift(groundM);
            f.AirTempC = t;
            f.SurfaceTempC = t;

            // Humidity from the dew point the budget settled at, carried up
            // the lapse rate with the temperature - the vapour does not change,
            // so a colder column is a damper one, which is why high ground
            // sublimates less than its wind would suggest.
            // Relative humidity is the vapour there over what saturation
            // would hold at this column's temperature. The dew point is
            // carried up unchanged, because lifting air does not remove
            // vapour from it - which is why a colder column reads damper.
            double dew = Math.Min(cell.DewPointC, t);
            f.Rh = Thermo.SaturationVapourPressure(dew)
                 / Math.Max(Thermo.SaturationVapourPressure(t), 1e-9);
            if (f.Rh > 1.0) f.Rh = 1.0;
            f.WindMs = SpinWindMs;

            double total = cell.RainMmPerHourAtFullCover * SpinCover;
            if (total > 0.0)
            {
                // Wet-bulb, the same test the live forecast uses, at THIS
                // elevation. A threshold on dry-bulb temperature would put the
                // snow line hundreds of metres wrong.
                // Wet-bulb zero, which is not a chosen threshold: it is
                // where Precipitation's own melt integral says a flake stops
                // losing mass. MeltDistanceM is 261 m per kelvin of wet-bulb
                // excess, so a column whose whole depth is at or below a wet
                // bulb of zero cannot melt what falls through it.
                double wet = Thermo.WetBulb(t, dew, Const.P0);
                if (wet <= 0.0)
                    f.SnowfallMmPerHour = total;
                else
                    f.RainMmPerHour = total;
            }

            // The energy books, from the model's own surface radiation
            // expression - the same one the diurnal cycle uses - with the
            // pack's albedo where there is a pack. Night comes out negative,
            // which is what lets a pack take on cold content after dark.
            double decl = DayCycle.SolarDeclinationDeg(doy, yearDays,
                              Climatology.ObliquityDeg);
            double sinEl = DayCycle.SinElevation(latDeg, decl, dayFraction);
            double insol = DayCycle.Insolation(sinEl, 1.0 - 0.7 * SpinCover);
            double albedo = t <= 0.0 ? Snowpack.FreshAlbedo
                                     : Overturning.LandAlbedo;
            f.NetRadiationWPerM2 = DayCycle.NetRadiation(insol, albedo,
                                       SpinCover);
            // Sensible heat into a melting surface, which is what the air can
            // give a pack it is sitting over: proportional to how far above
            // freezing the air is, with the measured bulk coefficient.
            f.SensibleWPerM2 = SensibleCoefficient * t;
            return f;
        }

        /// <summary>How far this band sits above the climatology's own
        /// reference ground. The climatology was solved for the planet's mean
        /// surface, so the lower band's lift is the texel's own elevation and
        /// the upper band's is that plus the spacing.</summary>
        static double BandLift(double groundM) { return groundM; }
    }
}
