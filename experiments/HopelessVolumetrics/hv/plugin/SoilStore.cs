// THE SOIL, PLANET-WIDE - the slow half of the water path.
//
// The snow field holds the water a winter put down; this holds the water that
// soaked in, and lets it out over the following weeks. Together they are why a
// river has a hydrograph rather than a switch.
//
// WHY IT IS THE SAME SHAPE AS SnowStore and not something new: the two stores
// have the same problem - a column per place, stepped on the calendar rather
// than the frame, written to disk so a reload does not forget the season - so
// they have the same answer. It rides on SnowStore's cube so the two are
// indexed identically and a texel of one is a texel of the other.
using System;
using HopelessVolumetrics;

namespace HopelessVolumetrics.Plugin
{
    internal static class SoilStore
    {
        /// <summary>One column per snow-field texel, lower band only: soil
        /// does not have an elevation band of its own, it has the ground it
        /// is on.</summary>
        internal static SoilState[][] Columns;

        internal static long Steps;
        internal static string Note = "not started";

        static int s_size;

        internal static bool Ready { get { return Columns != null; } }

        internal static void Open(int size)
        {
            if (Columns != null && s_size == size) return;
            s_size = size;
            Columns = new SoilState[6][];
            for (int f = 0; f < 6; f++) Columns[f] = new SoilState[size * size];
            Note = "opened at " + size + "x" + size + " x 6";
        }

        /// <summary>Step every column an interval, with the water the snow
        /// field just let go of and the rain that fell on it.</summary>
        internal static void Step(double hours,
            Func<double, double, double, SoilForcing> forcing)
        {
            if (Columns == null || hours <= 0.0 || forcing == null) return;
            for (int face = 0; face < 6; face++)
            {
                var col = Columns[face];
                for (int iv = 0; iv < s_size; iv++)
                    for (int iu = 0; iu < s_size; iu++)
                    {
                        double u = (iu + 0.5) / s_size;
                        double v = (iv + 0.5) / s_size;
                        double x, y, z;
                        HeightField.Direction(face, u, v, out x, out y, out z);
                        var f = forcing(x, y, z);
                        int i = iv * s_size + iu;
                        Soil.Step(ref col[i], f.RainMmPerHour, f.MeltMmPerHour,
                                  f.PotentialEtMmPerDay, hours, f.Frozen);
                    }
            }
            Steps++;
        }

        /// <summary>Baseflow here, mm/h - what the bridge hands a consumer so
        /// its rivers keep running. Zero before the store exists, which is the
        /// honest answer: no baseflow is KNOWN here yet.</summary>
        internal static double BaseflowMmPerHourAt(double x, double y, double z)
        {
            if (Columns == null) return 0.0;
            try
            {
                int face; double u, v;
                HeightField.Face(x, y, z, out face, out u, out v);
                int iu = (int)(u * s_size), iv = (int)(v * s_size);
                if (iu < 0) iu = 0; if (iu > s_size - 1) iu = s_size - 1;
                if (iv < 0) iv = 0; if (iv > s_size - 1) iv = s_size - 1;
                return Soil.BaseflowMmPerHour(
                    Columns[face][iv * s_size + iu].WaterMm);
            }
            catch (Exception) { return 0.0; }
        }

        internal static double WetnessAt(double x, double y, double z)
        {
            if (Columns == null) return 0.0;
            try
            {
                int face; double u, v;
                HeightField.Face(x, y, z, out face, out u, out v);
                int iu = (int)(u * s_size), iv = (int)(v * s_size);
                if (iu < 0) iu = 0; if (iu > s_size - 1) iu = s_size - 1;
                if (iv < 0) iv = 0; if (iv > s_size - 1) iv = s_size - 1;
                return Columns[face][iv * s_size + iu].Wetness;
            }
            catch (Exception) { return 0.0; }
        }

        internal static string Status()
        {
            if (Columns == null) return "soil: " + Note;
            double mean = 0.0; int n = 0;
            for (int f = 0; f < 6; f++)
                for (int i = 0; i < Columns[f].Length; i++)
                { mean += Columns[f][i].WaterMm; n++; }
            if (n > 0) mean /= n;
            return string.Format(
                "soil {0}x{0} x 6, {1} steps, mean store {2:F0} of {3:F0} mm"
                + " ({4:F0} per cent), baseflow {5:F3} mm/h",
                s_size, Steps, mean, Soil.CapacityMm,
                100.0 * mean / Soil.CapacityMm,
                Soil.BaseflowMmPerHour(mean));
        }
    }

    /// <summary>What one soil column sees for one step.</summary>
    internal struct SoilForcing
    {
        internal double RainMmPerHour;
        internal double MeltMmPerHour;
        internal double PotentialEtMmPerDay;
        internal bool Frozen;
    }
}
