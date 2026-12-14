// The clock and the place: what turns one fixed afternoon into weather.
//
// WHAT WAS WRONG. Layers.Airmass was Sounding.Standard(22, 14) - a hardcoded
// initialiser - and Layers.SetAirmass, which does all the right things and
// says in its own comment "one call changes the weather, because there is now
// exactly one thing that decides it", was called from NOWHERE. So the game had
// one weather: a mild continental afternoon, at every latitude, forever. Not
// because the model could not make anything else, but because nothing ever
// handed it a different day.
//
// WHAT THE GAME PROVIDES, read out of the assemblies rather than assumed:
//
//     MySector.DirectionToSunNormalized           static, and it rotates
//     MyVisualScriptLogicProvider
//        .SunRotationGetCurrentTime()             where in the day we are
//        .SunRotationGetDayLength()               how long a day is
//     MyGamePruningStructure.GetClosestPlanet()   which planet, and where
//     MySession.Static.ElapsedGameTime            total elapsed, for a day count
//
// So time of day is real. What a Space Engineers planet has NOT got is a year:
// the sun turns about one fixed axis, so the subsolar latitude never moves and
// there are no seasons at all. DayCycle.SolarDeclinationDeg is what a season
// would be, and it is marked in that file as an addition rather than a
// reading.
//
// AND THIS IS ALSO WHAT UNBLOCKS CLOUD SHADOWS. The deferred light pass is a
// fullscreen pass with no entity behind it, so it is handed no planet
// transform, and the engine's frame constants carry no planet position. The
// shadow therefore needs the centre from here.
using System;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRageMath;

namespace HopelessVolumetrics.Plugin
{
    internal static class Weather
    {
        /// <summary>How far the sun must move before the airmass is rebuilt,
        /// in degrees of its own rotation.
        ///
        /// Rebuilding means CloudProfile.FromSounding, the night profile and
        /// the upper decks - plume rises, not free. A degree of sun is about
        /// four minutes of a day, which is finer than any weather in this model
        /// changes, and it keeps the cost to a few rebuilds a minute at the
        /// default day length.</summary>
        const double SunStepDeg = 1.0;

        /// <summary>And how far the camera must move. The airmass depends on
        /// latitude, so crossing a few degrees of it matters; on a 60 km planet
        /// a degree is about a kilometre.</summary>
        const double MoveMetres = 500.0;

        static Vector3D s_lastSun = Vector3D.Zero;
        static Vector3D s_lastPos = Vector3D.Zero;
        static long s_rebuilds;
        static string s_note = "not run yet";

        internal static long Rebuilds { get { return s_rebuilds; } }
        internal static string Note { get { return s_note; } }

        /// <summary>Day number since the world began. There is no calendar in
        /// Space Engineers, so this is elapsed game time over the configured
        /// day length - which is a count rather than a date, and is all a
        /// season needs.</summary>
        internal static double DayNumber;

        /// <summary>Where in the day we are, 0 at midnight and 0.5 at local
        /// noon.</summary>
        internal static double DayFraction;

        internal static double SunElevationSin;
        internal static double LatDeg, LonRad;
        internal static double OpenWaterFraction;
        internal static double DayLengthSeconds = 7200.0;
        internal static double PlanetRadiusM;
        internal static bool HasPlace;

        /// <summary>Year length and axial tilt. CONVENTIONS, not readings -
        /// nothing in Space Engineers supplies an orbit or a tilt, so a world
        /// has to be told. 365 days and 23.44 degrees make the seasons behave
        /// the way a player's intuition expects.</summary>
        internal static double YearDays = Calendar.DefaultYearDays;
        internal static double ObliquityDeg = DayCycle.EarthObliquityDeg;

        static WeatherReport s_report;
        static WeatherFrame s_frame;
        static DateTime s_lastForecast = DateTime.MinValue;
        static long s_forecasts;
        static volatile WeatherFrame s_built;    // written by the worker
        static int s_busy;                       // 1 while a build runs
        /// <summary>Probe: worker build time (ms), last and worst. Not game-thread time.</summary>
        internal static double LastForecastMs, MaxForecastMs;

        internal static long Forecasts { get { return s_forecasts; } }

        /// <summary>How long a forecast is kept before it is built again.
        ///
        /// The five-day outlook costs about 350 ms from cold and almost
        /// nothing once the climatology table has the cells it needs. Fifteen
        /// seconds is set by how often a reader would want the screen to
        /// change, not by what it costs - and every screen in the world shares
        /// this one answer, which is why a cockpit full of them is as cheap as
        /// one.</summary>
        const double ForecastSeconds = 15.0;

        /// <summary>Everything a screen needs, built once and handed round.
        /// Null until there is a planet under the camera.</summary>
        internal static WeatherFrame Frame()
        {
            try
            {
                if (!HasPlace) return null;
                var now = DateTime.UtcNow;

                // 0.42.0: THE FORECAST IS BUILT ON A WORKER THREAD.
                // Measured off the game (test/PerfSim.cs, the real src code):
                // one build is about 54 Forecast.At calls and took 98-143 ms,
                // with the climatology table warm or cold alike - and it ran
                // on the game thread every 15 s. That is a dropped-frame
                // hitch four times a minute. The build reads only value
                // copies (WindProfile and ForecastContext are structs) and the
                // terrain once it is complete, so it runs beside the game; the
                // game thread hands it a snapshot and reads the last finished
                // frame. Readers get the previous forecast until the new one
                // lands, at most one build (about 0.1 s) late.
                var done = s_built;
                if (done != null && !ReferenceEquals(done, s_frame))
                {
                    s_frame = done;
                    s_report = null;
                }
                if (s_frame != null
                    && (now - s_lastForecast).TotalSeconds < ForecastSeconds)
                    return s_frame;
                if (System.Threading.Interlocked.CompareExchange(ref s_busy, 1, 0) != 0)
                    return s_frame;              // one build at a time
                s_lastForecast = now;

                if (!Climatology.Ready)
                {
                    Climatology.Open(PlanetRadiusM, DayLengthSeconds,
                                      Layers.BaseSurfaceTempC, YearDays,
                                      ObliquityDeg);
                    LoadClimatology();
                }
                double waterT = OpenWaterFraction > 0.5
                    ? Layers.Airmass.SurfaceTemp + 2.0 : double.NaN;

                // ONE CLOCK: the fractional day number carries the time of
                // day, so there is nothing for it to disagree with.
                double dn = Math.Floor(DayNumber) + DayFraction;
                double lat = LatDeg, lon = LonRad, water = OpenWaterFraction;
                double yd = YearDays, obl = ObliquityDeg;
                var wind = Layers.Wind;              // struct copy
                var ctx = Climatology.Context;       // struct copy
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        var f = WeatherFrame.Build(lat, lon, dn, water, waterT,
                                    yd, obl, Climatology.LoopYears, wind, ctx,
                                    12, 2.0, 5, 3.0);
                        s_built = f;
                        System.Threading.Interlocked.Increment(ref s_forecasts);
                    }
                    catch (Exception e) { Log.Ex("Weather.Frame worker", e); }
                    finally
                    {
                        double ms = sw.Elapsed.TotalMilliseconds;
                        LastForecastMs = ms;
                        if (ms > MaxForecastMs) MaxForecastMs = ms;
                        System.Threading.Interlocked.Exchange(ref s_busy, 0);
                    }
                });
                return s_frame;
            }
            catch (Exception e) { Log.Ex("Weather.Frame", e); return null; }
        }

        /// <summary>The same forecast as lines of text, for the chat command.
        /// Derived from the frame, so the words and the screen can never be
        /// two different forecasts.</summary>
        internal static WeatherReport Report()
        {
            try
            {
                var f = Frame();
                if (f == null || !f.Valid) return null;
                if (s_report != null) return s_report;
                s_report = HopelessVolumetrics.Report.Build(f.LatDeg,
                               f.DayNumber, f.YearDays, f.ObliquityDeg,
                               f.LoopYears, f.Now, f.Hourly, f.Daily);
                return s_report;
            }
            catch (Exception e) { Log.Ex("Weather.Report", e); return null; }
        }

        // ---- the climatology on disk -----------------------------------
        //
        // A cell costs 6.6 ms to derive and there are 21,312 of them. The
        // table fills lazily, so it is saved PARTIALLY: waiting for a complete
        // one would mean never writing one, because nobody visits every
        // latitude at every hour of every month on both surfaces.

        static double s_savedFraction = -1.0;
        static DateTime s_lastSave = DateTime.MinValue;

        /// <summary>How much more of the table has to be filled before it is
        /// worth writing again, and how long to leave between writes.</summary>
        const double SaveStep = 0.02;
        const double SaveSeconds = 120.0;

        internal static long ClimatologyKey
        {
            get
            {
                return Climatology.CacheKey(PlanetRadiusM, DayLengthSeconds,
                           Layers.BaseSurfaceTempC, YearDays, ObliquityDeg);
            }
        }

        static void LoadClimatology()
        {
            try
            {
                byte[] payload;
                if (!Cache.TryRead(Climatology.Kind, ClimatologyKey,
                                   out payload)) return;
                int filled = Climatology.FromBytes(payload);
                if (filled < 0)
                { Log.Line("climatology cache rejected: wrong shape"); return; }
                s_savedFraction = Climatology.FilledFraction;
                Log.Line("climatology: " + filled.ToString("N0")
                         + " cells read from the cache ("
                         + (100.0 * Climatology.FilledFraction).ToString("F1")
                         + "% of the table), each one 6.6 ms not spent");
            }
            catch (Exception e) { Log.Ex("Weather.LoadClimatology", e); }
        }

        internal static void SaveClimatology(bool force)
        {
            try
            {
                if (!Climatology.Ready || !HasPlace) return;
                double f = Climatology.FilledFraction;
                if (f <= 0.0) return;
                var now = DateTime.UtcNow;
                if (!force)
                {
                    if (f < s_savedFraction + SaveStep) return;
                    if ((now - s_lastSave).TotalSeconds < SaveSeconds) return;
                }
                if (f <= s_savedFraction) return;
                // 0.42.0: the snow worker fills the table; never copy it
                // half written, and never make the game thread wait for it.
                // A skipped save is tried again next frame.
                if (!System.Threading.Monitor.TryEnter(SnowWork.Gate)) return;
                s_lastSave = now;
                s_savedFraction = f;
                byte[] bytes;
                try { bytes = Climatology.ToBytes(); }
                finally { System.Threading.Monitor.Exit(SnowWork.Gate); }
                Cache.Write(Climatology.Kind, ClimatologyKey, bytes);
            }
            catch (Exception e) { Log.Ex("Weather.SaveClimatology", e); }
        }

        internal static void Tick()
        {
            try
            {
                if (MyAPIGateway.Session == null) return;
                var cam = MyAPIGateway.Session.Camera;
                if (cam == null) return;
                Vector3D pos = cam.Position;

                // WHICH PLANET, AND WHERE ITS CENTRE IS. One static call, and
                // it is the number the cloud shadow has been waiting for.
                var planet = MyGamePruningStructure.GetClosestPlanet(pos);
                if (planet == null)
                { s_note = "not near a planet"; return; }
                Vector3D centre = planet.PositionComp.GetPosition();
                if (Layers.PlanetCentre != centre)
                {
                    Layers.PlanetCentre = centre;
                    // A new planet means the shadow's defines are stale. The
                    // light shader is compiled once, so clearing the cache only
                    // helps a LATER compile - said plainly rather than
                    // pretended otherwise.
                    Shaders.Forget();
                    Log.Line(string.Format(
                        "planet centre {0:F0},{1:F0},{2:F0}; cloud shadows can"
                        + " now be spliced", centre.X, centre.Y, centre.Z));
                }

                Vector3D up = pos - centre;
                double r = up.Length();
                if (r < 1.0) { s_note = "at the planet centre"; return; }
                up /= r;

                PlanetRadiusM = planet.AverageRadius;
                HasPlace = true;

                // THE GROUND. Sampled once per planet into a cube map, cached
                // to disk, and after that four array lookups. Cheap every tick
                // once it is built: one comparison.
                Terrain.Tick(planet);
                if (Climatology.Ready
                    && !ReferenceEquals(Climatology.Context.Terrain,
                                        Terrain.Source))
                    Climatology.SetTerrain(Terrain.Source);

                // THE SNOW ON THE GROUND. Stepped on the calendar, not the
                // frame: a pack's clock is the day. The first visit to a
                // planet spins a year of it up from the cached climatology
                // and writes the result down; every later visit reads the
                // file. DayNumber is set further down this method on the
                // first tick, so this runs one tick behind it, which costs an
                // hour of simulated time out of a year.
                SnowStore.Tick(planet, DayNumber, DayLengthSeconds);
                Vector3D sun = MySector.DirectionToSunNormalized;
                SunElevationSin = up.Dot(sun);

                // Latitude and longitude in the planet's own frame. The y axis
                // is up in the engine's world, the same convention the cloud
                // shader uses.
                LatDeg = Math.Asin(Math.Max(Math.Min(up.Y, 1.0), -1.0))
                         * 180.0 / Math.PI;
                LonRad = Math.Atan2(up.Z, up.X);

                // THE CLOCK. SunRotationGetCurrentTime is the game's own
                // position in the day; if sun rotation is switched off it stays
                // put, which is correct - the weather then stops changing with
                // it, exactly as the sky does.
                double dayLen = 1.0, now = 0.0;
                try
                {
                    dayLen = MyVisualScriptLogicProvider.SunRotationGetDayLength();
                    now = MyVisualScriptLogicProvider.SunRotationGetCurrentTime();
                }
                catch { }
                // The setting is in MINUTES of real time for one rotation.
                DayLengthSeconds = Math.Max(dayLen * 60.0, 60.0);
                DayFraction = dayLen > 1e-6
                    ? (now / dayLen) - Math.Floor(now / dayLen) : 0.5;
                if (MySession.Static != null && dayLen > 1e-6)
                    DayNumber = MySession.Static.ElapsedGameTime.TotalMinutes
                                / dayLen;

                // Rebuild only when something moved enough to matter.
                double sunMoved = Math.Acos(Math.Max(Math.Min(
                    s_lastSun == Vector3D.Zero ? -1.0 : s_lastSun.Dot(sun),
                    1.0), -1.0)) * 180.0 / Math.PI;
                double moved = s_lastPos == Vector3D.Zero
                    ? double.MaxValue : (pos - s_lastPos).Length();
                if (sunMoved < SunStepDeg && moved < MoveMetres) return;
                s_lastSun = sun; s_lastPos = pos;

                Build(planet);
                SaveClimatology(false);
            }
            catch (Exception e) { Log.Ex("Weather.Tick", e); }
        }

        /// <summary>Build the airmass for here and now, and hand it to Layers.
        ///
        /// Every step is a call into the simulation, which is checked by the
        /// test suite with no game assemblies at all. Nothing is decided in
        /// this file; it only reads the clock and the place.</summary>
        static void Build(MyPlanet planet)
        {
            double radius = planet.AverageRadius;
            var syn = Synoptic.Earthlike();

            // Ask Hydro what is under us. Absent, assume land - which is what
            // this model did before the bridge existed, so nothing regresses.
            double waterT = double.NaN;
            OpenWaterFraction = 0.0;
            bool isWater; double wt, depth;
            if (WaterLookup.Water(0.0, 0.0, 0.0, out isWater, out wt, out depth)
                && isWater)
            { OpenWaterFraction = 1.0; waterT = wt; }

            // The daily MEAN temperature at this latitude, from the same
            // temperature field the jet and the fronts come from.
            double meanT = syn.Temperature(LatDeg, LonRad,
                                            Layers.BaseSurfaceTempC);

            // The cloud fraction, from the same field the renderer paints
            // with, so the shading feedback uses the cloud that is drawn.
            double cover = Defines.LowShare * CloudField.IsccpCloudAmount;

            // THE AIRMASS, from src/DayCycle - the same call the test suite
            // checks with no game assemblies at all. Nothing is decided here.
            var s = DayCycle.Airmass(LatDeg, LonRad, DayFraction, 0.0, meanT,
                                      OpenWaterFraction, cover);

            // AND THE DEW POINT STOPS BEING A GUESS if anything knows what is
            // under us: Moisture.Close solves the column water budget for it.
            if (!double.IsNaN(waterT))
            {
                double east, north;
                Layers.Wind.AtPoint(syn, LatDeg, LonRad,
                                     WeatherField.AnemometerHeightM,
                                     out east, out north);
                double u = Math.Sqrt(east * east + north * north);
                Moisture.Close(ref s, waterT, OpenWaterFraction, u, cover,
                                OpenWaterFraction > 0.5);
            }

            Layers.SetAirmass(s, OpenWaterFraction > 0.5);
            s_rebuilds++;
            s_note = string.Format(
                "lat {0:F1} day {1:F2} sunElev {2:F2} | {3:F1} C dew {4:F1}"
                + " | zi {5:F0} m trigger {6:F2} J/kg | water {7:F2}"
                + " | rebuild {8}",
                LatDeg, DayFraction, SunElevationSin, s.SurfaceTemp,
                s.SurfaceDewPoint, s.InversionHeight, s.TriggerEnergy,
                OpenWaterFraction, s_rebuilds);
        }
    }
}
