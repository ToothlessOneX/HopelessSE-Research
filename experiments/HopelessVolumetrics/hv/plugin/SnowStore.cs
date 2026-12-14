// THE PLANET'S SNOW, STEPPED ON THE GAME CLOCK AND KEPT ON DISK.
//
// SnowField is the physics and knows nothing about Space Engineers. This is
// the part that owns one, decides when to step it, and writes it down.
//
// WHY IT IS STEPPED ON THE CALENDAR AND NOT THE FRAME. A snowpack's clock is
// the day, not the tick. Stepping it hourly in simulated time means 24 steps
// of 49,152 columns per simulated day, which at a 20-minute day is one step
// every 50 seconds of real time - utterly free. Stepping it per frame would
// be wrong as well as expensive: Snowpack.Step integrates an energy balance
// over its interval, and handing it sixtieths of a second would lose the
// diurnal cycle that makes a pack ripen.
//
// AND WHY IT IS SPUN UP. A player arriving in a world in simulated midwinter
// should find snow on the ground, not a bare planet that slowly whitens over
// the next hour of play. So the first time a planet is seen, the field is run
// forward through a whole simulated year from the cached climatology - 8,760
// steps, done in slices so nothing stalls - and the result is cached. Every
// later visit reads the file.
//
// THE CLIMATOLOGY IS ALREADY ON DISK, which is what makes this affordable: the
// spin-up asks it for conditions, not the engine, so it runs at memory speed
// and needs no planet probes at all.
using System;
using Sandbox.Game.Entities;
using HopelessVolumetrics;

namespace HopelessVolumetrics.Plugin
{
    internal static class SnowStore
    {
        /// <summary>Texels a face. 32 is 6,144 columns, two bands deep.
        ///
        /// IT WAS 64, AND THAT WAS FINER THAN ITS OWN FORCING. The
        /// climatology driving this is 37 latitude bands - five degrees, which
        /// on a 60 km planet is about 5 km - so a 64-a-side field was
        /// resolving the state three times finer than anything that could
        /// vary across it. Nothing was gained for four times the work. The
        /// vertical variation, which is what a snow line actually needs, is
        /// carried by the two elevation bands and is unaffected.</summary>
        internal const int Size = SnowWork.Size;

        /// <summary>Simulated hours per step once the field is live. The
        /// pack's own clock.</summary>
        internal const double StepHours = 1.0;

        /// <summary>And during the spin-up, where a year has to be got
        /// through. Three hours still gives eight steps a day, so the diurnal
        /// swing that ripens a pack is resolved; Snowpack.Step integrates its
        /// interval rather than sampling it, so a longer step is a coarser
        /// clock and not a different answer.</summary>
        internal const double SpinStepHours = 3.0;

        /// <summary>Milliseconds of game thread the spin-up may take in one
        /// Update.
        ///
        /// A BUDGET IN STEPS WAS THE BUG. It was 200 steps a frame, on the
        /// reasoning that a year is 8,760 hours and 44 frames is nothing. What
        /// that missed is that a step is not a fixed cost: the first time a
        /// climatology cell is asked for it is SOLVED, at about 3.9 ms, so a
        /// frame could do two hundred of those without any ceiling at all.
        ///
        /// Profiled in the running game: Plugin.Update took 196 seconds of
        /// game thread across one session, one frame reached 31 seconds, and
        /// sim speed sat at 0.02. A budget in milliseconds cannot do that
        /// whatever the work behind it turns out to cost, which is the whole
        /// reason to measure the clock instead of counting iterations.</summary>
        internal static double SpinBudgetMs = 2.0;

        /// <summary>Wind during the spin-up, m/s. The pack uses wind for one
        /// thing only - sublimation - and at realistic humidity that is a
        /// fraction of a millimetre a day against accumulation measured in
        /// hundreds. A planetary mean of 3 m/s is therefore a declared
        /// representative value rather than a modelled one, and it is honest
        /// to say so: the live field has the real wind, and this is the number
        /// used only while catching the first year up.</summary>
        internal const double SpinWindMs = SnowWork.SpinWindMs;

        /// <summary>Cloud cover during the spin-up. Same status: the
        /// climatology stores the rain AT FULL COVER and the live path takes
        /// cover from the cloud field, which does not exist until the renderer
        /// is running. 0.6 is the planetary mean the model's own radiation
        /// balance settles at.</summary>
        internal const double SpinCover = SnowWork.SpinCover;

        /// <summary>Bulk sensible heat into the surface per kelvin of air
        /// above freezing, W/(m^2 K). Measured values for snow run 5 to 10 at
        /// ordinary wind speeds.</summary>
        internal const double SensibleCoefficient = SnowWork.SensibleCoefficient;

        internal static SnowField Field { get { return SnowWork.Field; } set { SnowWork.Field = value; } }
        internal static string Note = "no planet yet";
        internal static bool FromCache;
        internal static double SpinHoursDone, SpinHoursWanted;
        internal static long Steps { get { return SnowWork.Steps; } set { SnowWork.Steps = value; } }

        static long s_key;
        static double s_lastDay = double.NaN;
        static bool s_grounded;

        internal static bool Ready
        {
            get { return Field != null && SpinHoursDone >= SpinHoursWanted; }
        }

        internal static void Tick(MyPlanet planet, double dayNumber,
            double dayLengthSeconds)
        {
            try
            {
                if (planet == null) { Note = "not near a planet"; return; }
                if (!Climatology.Ready)
                { Note = "waiting for the climatology"; return; }

                long key = KeyFor(planet);
                if (key != s_key) Begin(planet, key);
                if (Field == null) return;

                // The ground, once the terrain table is actually built. Until
                // then the field runs on a smooth sphere, which is what the
                // rest of the model does too.
                if (!s_grounded && Terrain.Complete && s_busy == 0)
                {
                    Field.SetGround(Terrain.Source);
                    s_grounded = true;
                    Log.Line("snow: ground taken off the terrain table");
                }

                // 0.42.0: ALL STEPPING IS ON ONE WORKER THREAD. Measured off
                // the game (test/SnowSim.cs, this code, his cached terrain
                // and climatology): a step is 31-100 ms, and his simulated
                // hour is 20 s of wall clock, so stepping on the game thread
                // dropped a frame every 20 s, and the year's spin-up would
                // have held frames at up to 100 ms for 15 minutes. The game
                // thread now only starts a job and reads the result.
                if (s_busy != 0) return;
                if (SpinHoursDone < SpinHoursWanted)
                {
                    StartJob(-1.0);
                    return;
                }

                if (double.IsNaN(s_lastDay)) { s_lastDay = dayNumber; return; }
                double hours = (dayNumber - s_lastDay) * 24.0;
                if (hours < StepHours) return;
                // A long pause - a load, an alt-tab - is skipped, not
                // simulated through.
                if (hours > 24.0) { s_lastDay = dayNumber - 1.0 / 24.0; return; }
                StartJob(s_lastDay + StepHours / 24.0);
            }
            catch (Exception e) { Log.Ex("SnowStore.Tick", e); }
        }

        static int s_busy;             // 1 while the worker holds the field
        static volatile bool s_cancel; // a new planet: stop the job

        /// <summary>Probe: worker step time (ms), last and worst, and steps
        /// taken on the worker. Not game-thread time.</summary>
        internal static double LastStepMs, MaxStepMs;

        /// <summary>when &lt; 0: the spin-up, to the end. Else one hourly step
        /// at that day number.</summary>
        static void StartJob(double when)
        {
            if (System.Threading.Interlocked.CompareExchange(ref s_busy, 1, 0) != 0) return;
            s_cancel = false;
            var th = new System.Threading.Thread(() =>
            {
                try
                {
                    if (when < 0.0) SpinAll(); else StepAt(when);
                }
                catch (Exception e) { Log.Ex("SnowStore worker", e); }
                finally { System.Threading.Interlocked.Exchange(ref s_busy, 0); }
            });
            th.IsBackground = true;
            th.Priority = System.Threading.ThreadPriority.BelowNormal;
            th.Name = "HV snow";
            th.Start();
        }

        static void StepTimed(double day, double hours)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            lock (SnowWork.Gate)
            {
                double yd = Math.Max(Climatology.YearDays, 1.0);
                SnowWork.Zonal.Moment(day - Math.Floor(day),
                                      day - Math.Floor(day / yd) * yd);
                SnowWork.StepOnce(day, hours);
            }
            double ms = sw.Elapsed.TotalMilliseconds;
            LastStepMs = ms;
            if (ms > MaxStepMs) MaxStepMs = ms;
        }

        static void StepAt(double when)
        {
            StepTimed(when, StepHours);
            s_lastDay = when;
            Save();
        }

        static void SpinAll()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int sinceSave = 0;
            while (SpinHoursDone < SpinHoursWanted && !s_cancel)
            {
                StepTimed(SpinHoursDone / 24.0, SpinStepHours);
                SpinHoursDone += SpinStepHours;
                Note = string.Format("spinning up on a worker thread, {0:F0}% done",
                    100.0 * SpinHoursDone / Math.Max(SpinHoursWanted, 1.0));
                // Progress is kept, so a session that ends early resumes here
                // next time instead of starting the year again.
                if (++sinceSave >= 240) { sinceSave = 0; Save(true); }
            }
            if (s_cancel) { Save(true); return; }
            s_lastDay = double.NaN;
            Save(true);              // the spin-up is worth keeping
            Note = string.Format(
                "spun up over {0:F0} simulated days in {1:F0} s on a worker thread, holding {2:N0}"
                + " tonnes of water as snow",
                SpinHoursWanted / 24.0, clock.Elapsed.TotalSeconds,
                Field.TotalWaterKg() / 1000.0);
            Log.Line("snow: " + Note);
        }

        static long KeyFor(MyPlanet p)
        {
            string name = "";
            try { name = p.StorageName ?? ""; } catch (Exception) { }
            return Store.Key("snow" + name, p.AverageRadius, Size,
                             Climatology.Context.DayLengthSeconds);
        }

        static void Begin(MyPlanet planet, long key)
        {
            // A job still running on the old planet's field is told to stop,
            // and this waits for the next frame rather than swapping the field
            // out from under it.
            if (s_busy != 0) { s_cancel = true; return; }
            s_key = key;
            s_grounded = false;
            FromCache = false;
            Steps = 0;
            s_lastDay = double.NaN;
            SpinHoursDone = 0.0;
            SpinHoursWanted = 0.0;

            if (Load())
            {
                FromCache = true;
                // 0.42.0: a spin-up saved part way RESUMES; only a full year
                // counts as spun up.
                SpinHoursWanted = Math.Max(Field.HoursStepped, 365.0 * 24.0);
                SpinHoursDone = Field.HoursStepped;
                Note = string.Format(
                    "read from the cache after {0:F0} simulated days,"
                    + " holding {1:N0} tonnes",
                    Field.HoursStepped / 24.0, Field.TotalWaterKg() / 1000.0);
                Log.Line("snow: " + Note);
                return;
            }

            Field = new SnowField(Size, planet.AverageRadius);
            if (Terrain.Complete) { Field.SetGround(Terrain.Source);
                                    s_grounded = true; }
            // A full simulated year, so the pack arrives with a history.
            SpinHoursWanted = 365.0 * 24.0;
            Note = "spinning up a year of snow";
            Log.Line("snow: " + Note + " on " + planet.StorageName
                     + " (" + Size + "x" + Size + " x 6 x 2 columns, "
                     + (SpinHoursWanted / SpinStepHours).ToString("N0")
                     + " steps on a worker thread, none on the game thread;"
                     + " it is NOT ready until that is done and"
                     + " the bridge reports no snow until then)");
        }

        static bool Load()
        {
            byte[] payload;
            if (!Cache.TryRead(SnowField.Kind, s_key, out payload))
                return false;
            var f = SnowField.FromBytes(payload);
            if (f == null || f.Size != Size)
            {
                Log.Line("snow cache rejected: wrong shape");
                return false;
            }
            Field = f;
            return true;
        }

        /// <summary>Wall-clock seconds between writes of the field.
        ///
        /// A pack is state and a world quit mid-winter should come back
        /// mid-winter, so it does get written - but the field is about 492 kB
        /// and serialising and writing it is not free. Doing it on every
        /// simulated hour meant every 20 seconds in an eight-minute day, which
        /// is most of a 1,550 ms hitch. Two minutes of wall clock loses at
        /// most two minutes of simulated snow if the game is killed, and that
        /// is a pack that melts over weeks.</summary>
        internal const double SaveSeconds = 120.0;
        static DateTime s_lastSave = DateTime.MinValue;

        static void Save(bool force = false)
        {
            if (Field == null) return;
            var now = DateTime.UtcNow;
            if (!force && (now - s_lastSave).TotalSeconds < SaveSeconds) return;
            s_lastSave = now;
            Cache.Write(SnowField.Kind, s_key, Field.ToBytes());
        }

        internal static string Status()
        {
            if (Field == null) return "snow: " + Note;
            return string.Format(
                "snow {0}: {1}x{1} x 6 x 2, {2:F0} simulated days stepped,"
                + " {3:N0} tonnes held, {4:F0}% spun up",
                FromCache ? "from cache" : "simulated", Field.Size,
                Field.HoursStepped / 24.0, Field.TotalWaterKg() / 1000.0,
                100.0 * SpinHoursDone / Math.Max(SpinHoursWanted, 1.0));
        }
    }
}
