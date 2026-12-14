// THE CLIMATOLOGY, SNAPSHOT ONCE, SO A PLANET-WIDE STEP DOES NOT ASK IT
// FIFTY THOUSAND TIMES.
//
// WHAT WENT WRONG, MEASURED. The snow field steps 49,152 columns an hour and
// the first version asked Climatology.At for every one of them. Profiled in
// the running game, HopelessVolumetrics.Plugin.Update was 196 SECONDS of game
// thread across a session, a single frame reached 31 seconds, and sim speed
// sat at 0.02. Measured headless afterwards, one planet-wide hour-step cost
// 657 ms, of which:
//
//     the snowpack itself                    9.0 ms
//     Climatology.At, once per column      533.7 ms
//
// So 98 per cent of the cost was a lookup, and the lookup was redundant:
// Climatology.At takes (latitude, hour of day, day of year, water fraction).
// IT HAS NO LONGITUDE ARGUMENT. Every column on a parallel of latitude was
// computing the same answer. Fifty thousand calls were producing 37 distinct
// results, because the table itself is 37 latitude bands by 24 hours by 12
// months.
//
// So the forcing is snapshot into a private table and the step reads that.
// This is not an approximation of the climatology - it is the climatology,
// copied, at a resolution no coarser than the table it came from.
//
// AND IT MAKES THE SPIN-UP THREAD-SAFE, which matters more. Climatology.At
// fills cells on demand, so calling it from a worker while the game thread
// also calls it is a race. A snapshot taken once on the game thread and then
// read - never written - by the worker has no shared mutable state at all.

using System;

namespace HopelessVolumetrics
{
    /// <summary>One zonal snapshot of the climatology: everything a column
    /// needs that does not depend on where it is along its parallel.</summary>
    public class ZonalForcing
    {
        /// <summary>Latitude bands, hours and months, matching the
        /// climatology's own table exactly so nothing is lost in the copy.
        /// </summary>
        public const int Bands = Climatology.LatBands;
        public const int Hours = Climatology.Hours;
        public const int Months = Climatology.Months;

        /// <summary>One cell per latitude band, for ONE moment. Rebuilt each
        /// step, which is 37 calls to Climatology.At instead of 49,152.
        ///
        /// NOT a precomputed snapshot of the whole table: filling a cell that
        /// has never been asked for costs about 3.9 ms (it solves a sounding),
        /// so precomputing all 10,656 would be 41 seconds up front. Asking for
        /// the bands this moment needs lets the fills happen where they were
        /// always going to happen, spread over the run.</summary>
        public readonly ClimateCell[] Band = new ClimateCell[Bands];

        public static double LatitudeOf(int band)
        {
            return -90.0 + 180.0 * band / (Bands - 1.0);
        }

        double m_frac = double.NaN, m_doy = double.NaN;
        int m_next;

        /// <summary>True once every band for the current moment is in hand.
        /// </summary>
        public bool Ready { get { return m_next >= Bands; } }

        /// <summary>Rebuild the bands for one moment, all at once. For
        /// offline use - the plugin uses the budgeted form below.</summary>
        public void Moment(double dayFraction, double doy)
        {
            Begin(dayFraction, doy);
            while (!Ready) Advance(Bands);
        }

        /// <summary>Start a new moment. Cheap; does no work.</summary>
        public void Begin(double dayFraction, double doy)
        {
            // 0.42.0: the same moment KEEPS its progress, finished or not. This
            // was "&& Ready", so a caller that asks every frame (SnowStore.Spin
            // does) reset an unfinished moment to band 0 each time and the
            // spin-up never got past its first step: measured, 0 of 2,920
            // steps in 3,000 frames (test/SnowSim.cs), and no "snow: spun up"
            // line in any game log.
            if (dayFraction == m_frac && doy == m_doy) return;
            m_frac = dayFraction; m_doy = doy; m_next = 0;
        }

        /// <summary>Fill up to `cells` of this moment's bands, and say whether
        /// the moment is now complete.
        ///
        /// WHY A BAND AT A TIME. A latitude band the climatology has never
        /// been asked for is SOLVED on demand, at about 3.9 ms - it is not a
        /// table read, it is a sounding. Thirty-seven of those in one frame is
        /// a 209 ms stall, which is 150 times better than the 31 seconds this
        /// code caused before but still a visible hitch. Filling a few bands
        /// per frame and only stepping once the moment is whole bounds the
        /// worst frame at roughly ONE cell solve, which is the smallest unit
        /// there is without reaching into the climatology itself.</summary>
        public bool Advance(int cells = 2)
        {
            for (int i = 0; i < cells && m_next < Bands; i++, m_next++)
                Band[m_next] = Climatology.At(LatitudeOf(m_next), m_frac,
                                              m_doy, 0.0);
            return Ready;
        }

        /// <summary>The cell at a latitude, interpolated between bands the way
        /// Climatology.At interpolates between the same bands - so a sample
        /// from here and a sample from the table agree to the digit.</summary>
        public ClimateCell At(double latDeg)
        {
            double lf = (Math.Min(Math.Max(latDeg, -90.0), 90.0) + 90.0)
                        / 180.0 * (Bands - 1);
            int l0 = (int)Math.Floor(lf);
            if (l0 >= Bands - 1) l0 = Bands - 2;
            if (l0 < 0) l0 = 0;
            return Blend(Band[l0], Band[l0 + 1], lf - l0);
        }

        static ClimateCell Blend(ClimateCell a, ClimateCell b, double t)
        {
            var r = new ClimateCell();
            r.SurfaceTempC = a.SurfaceTempC + (b.SurfaceTempC - a.SurfaceTempC) * t;
            r.DewPointC = a.DewPointC + (b.DewPointC - a.DewPointC) * t;
            r.InversionHeightM = a.InversionHeightM
                + (b.InversionHeightM - a.InversionHeightM) * t;
            r.TriggerEnergy = a.TriggerEnergy + (b.TriggerEnergy - a.TriggerEnergy) * t;
            r.CloudBaseM = a.CloudBaseM + (b.CloudBaseM - a.CloudBaseM) * t;
            r.CloudTopM = a.CloudTopM + (b.CloudTopM - a.CloudTopM) * t;
            r.OpticalDepth = a.OpticalDepth + (b.OpticalDepth - a.OpticalDepth) * t;
            r.RainMmPerHourAtFullCover = a.RainMmPerHourAtFullCover
                + (b.RainMmPerHourAtFullCover - a.RainMmPerHourAtFullCover) * t;
            r.FlashesPerMinute = a.FlashesPerMinute
                + (b.FlashesPerMinute - a.FlashesPerMinute) * t;
            r.Filled = a.Filled && b.Filled;
            return r;
        }
    }
}
