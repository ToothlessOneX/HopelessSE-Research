// The weather, precomputed once instead of derived every time it is asked for.
//
// DAVID'S IDEA, AND IT IS THE RIGHT ONE: "you can simulate everything over the
// course of time and then have it pre cached that way the game doesnt need to
// create it procedurally. Say 50 years and then it repeats."
//
// WHAT IT COSTS TO DERIVE. Measured: one weather sample is 6.6 ms - a plume
// population raised, a rain shaft evaporated, a storm assessed, a charging zone
// weighed - plus a 900 ms one-off for the global scans. A five-day forecast at
// three-hour steps is 343 ms. That is fine on a timer and hopeless per frame,
// and the forecast, the bridge, the shader payload and the LCD all want the
// same numbers.
//
// WHAT IS WORTH CACHING AND WHAT IS NOT. The two halves of this model behave
// completely differently in time:
//
//   SLOW and expensive: the airmass chain. Surface temperature, boundary-layer
//     depth, the cloud profile, the rain rate, the storm, the lightning. It
//     depends on latitude, time of day, season and whether there is water
//     underneath - four coordinates, all slow. This is what gets tabulated.
//
//   FAST and cheap: where the fronts are. One Lift call, microseconds, and it
//     changes every few minutes because the waves lap a small planet in under
//     two game days. Tabulating that would need a fifth coordinate at a fine
//     step and buy nothing.
//
// So the table is four-dimensional and small - latitude by hour by month by
// surface - and the pattern stays closed-form on top of it. 37 x 24 x 12 x 2 is
// 21,312 entries of ten doubles: 1.7 MB, and about two minutes to fill if every
// cell is asked for, which no world ever does.
//
// AND "THEN IT REPEATS" IS MADE EXACT. The seasonal cycle already repeats every
// year, so a twelve-month table IS a loop. What does not repeat is the wave
// pattern: the phase advances forever and never lands back where it started, so
// year 50 would not look like year 1. Synoptic.QuantiseForLoop fixes that by
// nudging each wavenumber's speed to the nearest value that completes a whole
// number of turns in the loop - a change of two parts in a hundred thousand,
// far below anything measurable - after which the whole weather of the planet
// is exactly periodic. Fifty years, and then the same fifty years again.
using System;

namespace HopelessVolumetrics
{
    /// <summary>One tabulated cell: everything the slow half of the model says
    /// about a latitude, an hour, a season and a surface.</summary>
    public struct ClimateCell
    {
        public double SurfaceTempC;
        public double DewPointC;
        public double InversionHeightM;
        public double TriggerEnergy;
        public double CloudBaseM;
        public double CloudTopM;
        public double OpticalDepth;
        public double RainMmPerHourAtFullCover;
        public double FlashesPerMinute;
        public bool Filled;
    }

    public static class Climatology
    {
        /// <summary>Years before the whole planet's weather repeats. David's
        /// number, and it is a free choice: nothing in the physics prefers one
        /// loop length, and fifty game years is far longer than any world is
        /// played. Shorter would be cheaper to verify and no more
        /// correct.</summary>
        public const int LoopYears = 50;

        /// <summary>Table shape. Latitude every five degrees, hour by hour,
        /// month by month, land and sea.
        ///
        /// FIVE DEGREES OF LATITUDE IS 5 KM on a 60 km planet, which is finer
        /// than the weather: the cloud field's own coarsest feature is an
        /// eighth of the way round, about 47 km. Hourly is finer than the
        /// diurnal cycle has structure. Monthly is finer than the declination
        /// moves - it covers 23 degrees in three months, so a month is under
        /// eight degrees of sun. None of the three is the limiting
        /// approximation; the one airmass per planet is.</summary>
        public const int LatBands = 37;      // -90..90 in 5 degree steps
        public const int Hours = 24;
        public const int Months = 12;
        public const int Surfaces = 2;       // 0 land, 1 sea

        static ClimateCell[] s_table;
        static long s_hits, s_fills;
        static double s_radius, s_dayLen, s_meanTemp, s_yearDays, s_obliquity;
        static ForecastContext s_ctx;
        static bool s_ready;

        public static long Hits { get { return s_hits; } }
        public static long Fills { get { return s_fills; } }
        public static bool Ready { get { return s_ready; } }
        public static int Cells
        { get { return LatBands * Hours * Months * Surfaces; } }

        /// <summary>How much of the table has actually been computed. A world
        /// only ever visits a few latitudes, so this stays small - which is the
        /// point of filling on demand rather than up front.</summary>
        public static double FilledFraction
        { get { return s_table == null ? 0.0 : (double)s_fills / Cells; } }

        /// <summary>Prepare the table for a planet. Cheap - it allocates and
        /// does the one-off global scans, and computes no cells.</summary>
        public static void Open(double planetRadiusM, double dayLengthSeconds,
                                 double meanTempC, double yearDays,
                                 double obliquityDeg)
        {
            s_radius = planetRadiusM;
            s_dayLen = dayLengthSeconds;
            s_meanTemp = meanTempC;
            s_yearDays = yearDays;
            s_obliquity = obliquityDeg;
            s_table = new ClimateCell[Cells];
            s_hits = 0; s_fills = 0;
            s_ctx = ForecastContext.Build(planetRadiusM, dayLengthSeconds,
                                           meanTempC);
            s_ready = true;
        }

        public static ForecastContext Context { get { return s_ctx; } }

        /// <summary>The calendar the table was built on. The snow field steps
        /// on the same one, and publishing it is cheaper than letting two
        /// parts of the model each decide how long a year is.</summary>
        public static double YearDays { get { return s_yearDays; } }
        public static double ObliquityDeg { get { return s_obliquity; } }

        /// <summary>Hand the model the ground.
        ///
        /// The terrain arrives LATER than the context is built - the planet's
        /// shape provider has to come up and a few hundred thousand probes
        /// have to be taken - so it is set here rather than passed to Build.
        /// The context is a struct and every caller holds a copy, so setting
        /// it on a copy would be lost; this writes the one the copies come
        /// from.
        ///
        /// The CACHED CELLS ARE NOT THROWN AWAY when it arrives, and that is
        /// deliberate: the table holds the airmass a latitude and an hour
        /// produce, which is what ARRIVES over the terrain. What the terrain
        /// does to it happens afterwards, per point, in Forecast.At.</summary>
        public static void SetTerrain(ITerrain terrain)
        {
            s_ctx.Terrain = terrain;
        }

        // ---- the disk --------------------------------------------------
        //
        // THE TABLE IS WORTH KEEPING. A cell costs 6.6 ms to derive and there
        // are 21,312 of them; a world played at one latitude for a game year
        // only ever needs about three per cent of it, but it pays for those
        // again on every visit. Written to disk, the second visit is free.
        //
        // It is saved PARTIALLY FILLED on purpose. Waiting for a complete
        // table would mean never writing one, because nobody visits every
        // latitude at every hour of every month on both surfaces. A cell that
        // was not filled when the file was written is simply filled on demand
        // the next time, exactly as it would have been.

        public const string Kind = "climatology.v2";   // 0.42.0: stratiform rain added

        /// <summary>What the table was built FOR. A planet with a different
        /// radius, day length, mean temperature, year or tilt has a different
        /// climate, so its table is a different table.</summary>
        public static long CacheKey(double planetRadiusM,
            double dayLengthSeconds, double meanTempC, double yearDays,
            double obliquityDeg)
        {
            return Store.Key(planetRadiusM, dayLengthSeconds, meanTempC,
                             yearDays, obliquityDeg, LatBands, Hours, Months,
                             Surfaces, LoopYears);
        }

        public static byte[] ToBytes()
        {
            if (s_table == null) return new byte[0];
            int n = s_table.Length;
            var b = new byte[8 + n * (8 * 9 + 1)];
            int p = 0;
            Store.PutInt(b, ref p, n);
            Store.PutInt(b, ref p, 1);               // payload revision
            for (int i = 0; i < n; i++)
            {
                var c = s_table[i];
                b[p++] = (byte)(c.Filled ? 1 : 0);
                Store.PutDouble(b, ref p, c.SurfaceTempC);
                Store.PutDouble(b, ref p, c.DewPointC);
                Store.PutDouble(b, ref p, c.InversionHeightM);
                Store.PutDouble(b, ref p, c.TriggerEnergy);
                Store.PutDouble(b, ref p, c.CloudBaseM);
                Store.PutDouble(b, ref p, c.CloudTopM);
                Store.PutDouble(b, ref p, c.OpticalDepth);
                Store.PutDouble(b, ref p, c.RainMmPerHourAtFullCover);
                Store.PutDouble(b, ref p, c.FlashesPerMinute);
            }
            return b;
        }

        /// <summary>Read a table back over the current one. Returns how many
        /// cells arrived filled, or -1 if the payload was not usable - which
        /// is a cache miss and not an error.</summary>
        public static int FromBytes(byte[] b)
        {
            if (s_table == null || b == null || b.Length < 8) return -1;
            int p = 0;
            int n = Store.GetInt(b, ref p);
            int rev = Store.GetInt(b, ref p);
            if (rev != 1 || n != s_table.Length) return -1;
            if (b.Length < 8 + (long)n * (8 * 9 + 1)) return -1;
            int filled = 0;
            for (int i = 0; i < n; i++)
            {
                var c = new ClimateCell();
                c.Filled = b[p++] != 0;
                c.SurfaceTempC = Store.GetDouble(b, ref p);
                c.DewPointC = Store.GetDouble(b, ref p);
                c.InversionHeightM = Store.GetDouble(b, ref p);
                c.TriggerEnergy = Store.GetDouble(b, ref p);
                c.CloudBaseM = Store.GetDouble(b, ref p);
                c.CloudTopM = Store.GetDouble(b, ref p);
                c.OpticalDepth = Store.GetDouble(b, ref p);
                c.RainMmPerHourAtFullCover = Store.GetDouble(b, ref p);
                c.FlashesPerMinute = Store.GetDouble(b, ref p);
                if (c.Filled) filled++;
                s_table[i] = c;
            }
            return filled;
        }

        static int Index(int lat, int hour, int month, int surface)
        {
            return ((lat * Hours + hour) * Months + month) * Surfaces + surface;
        }

        /// <summary>The cell for a set of indices, computing it if this is the
        /// first time anyone asked.</summary>
        static ClimateCell Cell(int lat, int hour, int month, int surface)
        {
            int i = Index(lat, hour, month, surface);
            if (s_table[i].Filled) { s_hits++; return s_table[i]; }

            double latDeg = -90.0 + 180.0 * lat / (LatBands - 1);
            double dayFrac = (double)hour / Hours;
            double dayOfYear = (month + 0.5) * s_yearDays / Months;
            double decl = DayCycle.SolarDeclinationDeg(dayOfYear, s_yearDays,
                                                        s_obliquity);
            double water = surface == 1 ? 1.0 : 0.0;
            bool maritime = surface == 1;

            var syn = Synoptic.Earthlike();
            syn.PlanetRadiusM = s_radius;
            syn.DayLengthSeconds = s_dayLen;
            // The latitude's own annual mean, from the same temperature field
            // the jet and the fronts come from, then swung through the year.
            double tAnnual = syn.Temperature(latDeg, 0.0, s_meanTemp);
            double tLocal = DayCycle.SeasonalMeanTempC(latDeg, dayOfYear,
                                s_yearDays, tAnnual, water, s_obliquity);

            // Cover enters the airmass only through the shading feedback, and
            // the cell is defined AT FULL COVER so the caller can scale the
            // rain by the cover the pattern actually has. Using the local
            // instantaneous cover here would bake the fast half of the model
            // into the slow half's table.
            var air = DayCycle.Airmass(latDeg, 0.0, dayFrac, decl, tLocal,
                                        water, 0.0);
            if (maritime)
            {
                var trial = air;
                var mb = Moisture.Close(ref trial, tLocal + 2.0, 1.0, 7.0,
                                         0.5, true);
                if (mb.Balanced) air = trial;
            }

            var c = new ClimateCell();
            c.SurfaceTempC = air.SurfaceTemp;
            c.DewPointC = air.SurfaceDewPoint;
            c.InversionHeightM = air.InversionHeight;
            c.TriggerEnergy = air.TriggerEnergy;
            var prof = CloudProfile.FromSounding(air, maritime);
            c.CloudBaseM = prof.BaseM;
            c.CloudTopM = prof.TopM;
            c.OpticalDepth = prof.VerticalOpticalDepth();
            // CONVECTIVE PLUS LARGE-SCALE (0.42.0). This was the convective
            // rain alone, and a cool airmass raises no convection, so every
            // cell poleward of the subtropics held zero and the snowpack
            // never got a flake: measured, rain@full 0.000 mm/h at 70 N in
            // every month (test/SnowSim.cs). Most precipitation outside the
            // tropics is stratiform - frontal and slantwise ascent - and
            // Forecast.At already adds it with Stratiform.At. The same call
            // is made here with the same ascents (the overturning cell's mean
            // ascent, plus the synoptic wave's frontal and broad ascent), and
            // averaged round the latitude circle because a cell has no
            // longitude and the fronts do.
            // The fronts carry OCEAN air: a frontal system's moisture is
            // advected from the sea (only about a third of land precipitation
            // is recycled from the land itself - Trenberth et al. 2007, J.
            // Hydrometeor. 8, 758), so the large-scale term lifts the
            // sea-closed column at this latitude on either surface.
            var seaAir = DayCycle.Airmass(latDeg, 0.0, dayFrac, decl, tLocal,
                                           1.0, 0.0);
            {
                var trial = seaAir;
                var mb = Moisture.Close(ref trial, tLocal + 2.0, 1.0, 7.0,
                                         0.5, true);
                if (mb.Balanced) seaAir = trial;
            }
            c.RainMmPerHourAtFullCover = WeatherField.SurfaceRain(air, 1.0,
                                             maritime, Plume.TypicalRadius)
                                       + ZonalStratiform(seaAir, syn, latDeg,
                                             true);
            var st = Storms.Raise(air, Plume.TypicalRadius, maritime);
            bool el; double zone, flash, init;
            Electrification.Assess(air, st, maritime, out el, out zone,
                                    out flash, out init);
            c.FlashesPerMinute = el ? flash : 0.0;
            c.Filled = true;
            s_table[i] = c;
            s_fills++;
            return c;
        }

        /// <summary>The tabulated weather at a latitude, a time of day and a
        /// day of the year, INTERPOLATED.
        ///
        /// Linear in latitude and in hour, because without it a player flying
        /// north would cross a visible step every five degrees and the
        /// temperature would jump at every hour mark. Nearest in month, because
        /// the declination moves slowly enough that nobody can see a step and
        /// interpolating would double the cells that have to be
        /// filled.</summary>
        /// <summary>The zonal mean of Forecast.At's stratiform term at full
        /// cover, with no orographic share (the terrain is applied per point,
        /// not in the table). Eight longitudes: the synoptic wave number is
        /// 5-6, so eight samples see every crest and trough of it.</summary>
        static double ZonalStratiform(Sounding air, Synoptic syn, double latDeg,
                                      bool maritime)
        {
            const int N = 8;
            double mean = s_ctx.Cells != null
                ? Math.Max(Overturning.AscentAt(s_ctx.Cells, latDeg), 0.0) : 0.0;
            double sum = 0.0;
            for (int k = 0; k < N; k++)
            {
                double lon = -Math.PI + (k + 0.5) * (2.0 * Math.PI / N);
                double frontal = syn.Ascent(latDeg, lon, s_radius, s_meanTemp,
                                            s_ctx.PeakFronto);
                double broad = s_ctx.PeakAdvection > 0.0
                    ? 0.1 * Synoptic.ObservedFrontalAscent
                      * syn.TemperatureAdvection(latDeg, lon, s_radius, s_meanTemp)
                      / s_ctx.PeakAdvection
                    : 0.0;
                double wave = Math.Max(frontal + broad, 0.0);
                var st = Stratiform.At(air, mean, wave, 0.0, 1000.0, maritime);
                sum += st.SurfaceMmPerHour * s_ctx.SupplyFactor;
            }
            return sum / N;
        }

        public static ClimateCell At(double latDeg, double dayFraction,
                                      double dayOfYear, double waterFraction)
        {
            if (!s_ready) return new ClimateCell();
            double lf = (Math.Min(Math.Max(latDeg, -90.0), 90.0) + 90.0)
                        / 180.0 * (LatBands - 1);
            int l0 = (int)Math.Floor(lf);
            if (l0 >= LatBands - 1) l0 = LatBands - 2;
            if (l0 < 0) l0 = 0;
            double lt = lf - l0;

            double hf = (dayFraction - Math.Floor(dayFraction)) * Hours;
            int h0 = (int)Math.Floor(hf) % Hours;
            int h1 = (h0 + 1) % Hours;
            double ht = hf - Math.Floor(hf);

            double mf = (dayOfYear / s_yearDays) * Months;
            int m = (int)Math.Floor(mf) % Months;
            if (m < 0) m += Months;

            int surf = waterFraction > 0.5 ? 1 : 0;
            var a = Cell(l0, h0, m, surf);
            var b = Cell(l0 + 1, h0, m, surf);
            var c = Cell(l0, h1, m, surf);
            var d = Cell(l0 + 1, h1, m, surf);
            return Blend(Blend(a, b, lt), Blend(c, d, lt), ht);
        }

        static ClimateCell Blend(ClimateCell a, ClimateCell b, double t)
        {
            var o = new ClimateCell();
            o.SurfaceTempC = a.SurfaceTempC + (b.SurfaceTempC - a.SurfaceTempC) * t;
            o.DewPointC = a.DewPointC + (b.DewPointC - a.DewPointC) * t;
            o.InversionHeightM = a.InversionHeightM
                + (b.InversionHeightM - a.InversionHeightM) * t;
            o.TriggerEnergy = a.TriggerEnergy
                + (b.TriggerEnergy - a.TriggerEnergy) * t;
            o.CloudBaseM = a.CloudBaseM + (b.CloudBaseM - a.CloudBaseM) * t;
            o.CloudTopM = a.CloudTopM + (b.CloudTopM - a.CloudTopM) * t;
            o.OpticalDepth = a.OpticalDepth
                + (b.OpticalDepth - a.OpticalDepth) * t;
            o.RainMmPerHourAtFullCover = a.RainMmPerHourAtFullCover
                + (b.RainMmPerHourAtFullCover - a.RainMmPerHourAtFullCover) * t;
            o.FlashesPerMinute = a.FlashesPerMinute
                + (b.FlashesPerMinute - a.FlashesPerMinute) * t;
            o.Filled = a.Filled && b.Filled;
            return o;
        }

        /// <summary>Fill every cell. Not needed - the table fills itself as a
        /// world is played - but a world that wants no hitches at all can pay
        /// it up front, and a test can check the whole table is physical.
        /// Measured: about two minutes for all 21,312.</summary>
        public static void FillAll()
        {
            if (!s_ready) return;
            for (int l = 0; l < LatBands; l++)
                for (int h = 0; h < Hours; h++)
                    for (int m = 0; m < Months; m++)
                        for (int s = 0; s < Surfaces; s++)
                            Cell(l, h, m, s);
        }

        public static string Status()
        {
            if (!s_ready) return "climatology: not opened";
            return string.Format(
                "climatology: {0} of {1} cells computed ({2:F1}%),"
                + " {3} lookups served; repeats every {4} years",
                s_fills, Cells, 100.0 * FilledFraction, s_hits, LoopYears);
        }
    }
}
