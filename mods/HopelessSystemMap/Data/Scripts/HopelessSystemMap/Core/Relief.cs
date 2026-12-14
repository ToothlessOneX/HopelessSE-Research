// A CONTOUR CHART OF THE GROUND -- ProceduralSystems v2's ReliefData, for v3.
//
// PORTED, NOT REINVENTED. The algorithm is v2's Galaxy/ReliefData.cs line for
// line: the same grid, the same bands placed BETWEEN the extremes (a contour on
// Min or Max only traces the crop), the same marching squares with the saddle
// settled by the cell average, the same budget that thins bands evenly rather
// than truncating the top half. v2's reasons still hold and are kept here:
//
//   * Contours, not a shaded raster, because a raster is one sprite per cell --
//     a 48x48 chart is 2,304 sprites -- while a contour is one sprite per
//     segment and flat ground costs nothing.
//   * Sampling is not generation: every height is read from ground the planet
//     already has. Nothing is invented and nothing is written.
//
// WHAT CHANGED is only where the engine is. v2's version took a VRageMath
// surface function and built its own axes; here the grid is sampled through an
// injected height(u, v) in metres on a flat chart, so this file names no game
// type and tools/Map.cs can prove it offline. Plugin/MapGround.cs supplies the
// planet, the axes (north up, not v2's arbitrary perpendicular) and the probe.
using System;
using System.Collections.Generic;

namespace HopelessSystemMap.Core
{
    public static class Relief
    {
        /// <summary>Default grid resolution. Even, so the centre falls on a cell corner. (v2: 48)</summary>
        public const int DefaultSamples = 48;

        /// <summary>Height bands drawn across the range present in the chart. (v2: 8)</summary>
        public const int DefaultLevels = 8;

        /// <summary>Hard ceiling on emitted segments. (v2: 420)</summary>
        public const int SegmentBudget = 420;

        /// <summary>
        /// A sampled patch of ground. Heights are metres (of radius, from the
        /// planet centre, in the game), so a difference between two cells is a
        /// real height difference.
        /// </summary>
        public sealed class Grid
        {
            public int N;
            public double HalfWidth;         // metres from centre to edge
            public double[] H;               // N*N, row y = 0 at the south edge
            public double Min, Max;

            public double Span { get { return Max - Min; } }
            public double At(int x, int y) { return H[y * N + x]; }
        }

        /// <summary>One contour line segment, in chart space: 0..1 on both axes, y up.</summary>
        public struct Segment
        {
            public float X0, Y0, X1, Y1;
            /// <summary>Which band this came from, 0 lowest.</summary>
            public int Level;
        }

        /// <summary>
        /// Sample a square patch. height(u, v) gets metres east and north of the
        /// centre and returns the ground's height there; a probe that throws
        /// reads as 0 (v2's rule), which a real chart never produces.
        /// </summary>
        public static Grid Sample(double halfWidth, int n, Func<double, double, double> height)
        {
            if (n < 4) n = 4;
            if (halfWidth <= 0.0) halfWidth = 1000.0;
            if (height == null) return null;

            var g = new Grid { N = n, HalfWidth = halfWidth, H = new double[n * n], Min = double.MaxValue, Max = double.MinValue };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double u = (x / (double)(n - 1) - 0.5) * 2.0 * halfWidth;
                    double v = (y / (double)(n - 1) - 0.5) * 2.0 * halfWidth;
                    double h;
                    try { h = height(u, v); }
                    catch { h = 0.0; }
                    g.H[y * n + x] = h;
                    if (h < g.Min) g.Min = h;
                    if (h > g.Max) g.Max = h;
                }
            if (g.Min > g.Max) { g.Min = 0; g.Max = 0; }
            return g;
        }

        /// <summary>Marching squares, one pass per band. v2's, unchanged.</summary>
        public static List<Segment> Contour(Grid g, int levels, int budget)
        {
            var outp = new List<Segment>();
            if (g == null || g.N < 2) return outp;
            if (levels < 1) levels = 1;
            if (budget < 1) budget = 1;

            double relief = g.Span;
            if (relief <= 0.0001) return outp;       // flat ground has no contours

            for (int L = 0; L < levels; L++)
            {
                // Bands sit BETWEEN the extremes, never on them.
                double t = (L + 1.0) / (levels + 1.0);
                if (!ContourAt(g, g.Min + relief * t, L, outp, budget)) return outp;
            }
            return outp;
        }

        /// <summary>
        /// One band: every segment where the ground crosses <paramref name="level"/>,
        /// tagged <paramref name="tag"/>. v2's inner loop, lifted out whole so a
        /// chosen height -- a coastline -- can be traced as well as the even bands.
        /// False once the budget is reached.
        /// </summary>
        public static bool ContourAt(Grid g, double level, int tag, List<Segment> outp, int budget)
        {
            int n = g.N;
            float step = 1f / (n - 1);
            for (int y = 0; y < n - 1; y++)
                for (int x = 0; x < n - 1; x++)
                {
                    double a = g.At(x, y);          // bottom left
                    double b = g.At(x + 1, y);      // bottom right
                    double c = g.At(x + 1, y + 1);  // top right
                    double d = g.At(x, y + 1);      // top left

                    int code = 0;
                    if (a > level) code |= 1;
                    if (b > level) code |= 2;
                    if (c > level) code |= 4;
                    if (d > level) code |= 8;
                    if (code == 0 || code == 15) continue;

                    float x0 = x * step, y0 = y * step;
                    float bx = x0 + step * (float)Frac(a, b, level), by = y0;
                    float rx = x0 + step, ry = y0 + step * (float)Frac(b, c, level);
                    float tx = x0 + step * (float)Frac(d, c, level), ty = y0 + step;
                    float lx = x0, ly = y0 + step * (float)Frac(a, d, level);

                    if (code == 5 || code == 10)
                    {
                        // Saddle: settle it with the cell average so the two halves agree.
                        bool centreAbove = ((a + b + c + d) * 0.25) > level;
                        if ((code == 5) == centreAbove)
                        {
                            Emit(outp, lx, ly, tx, ty, tag);
                            Emit(outp, bx, by, rx, ry, tag);
                        }
                        else
                        {
                            Emit(outp, lx, ly, bx, by, tag);
                            Emit(outp, tx, ty, rx, ry, tag);
                        }
                    }
                    else
                    {
                        switch (code)
                        {
                            case 1: case 14: Emit(outp, lx, ly, bx, by, tag); break;
                            case 2: case 13: Emit(outp, bx, by, rx, ry, tag); break;
                            case 3: case 12: Emit(outp, lx, ly, rx, ry, tag); break;
                            case 4: case 11: Emit(outp, tx, ty, rx, ry, tag); break;
                            case 6: case 9: Emit(outp, bx, by, tx, ty, tag); break;
                            case 7: case 8: Emit(outp, lx, ly, tx, ty, tag); break;
                        }
                    }
                    if (outp.Count >= budget) return false;
                }
            return true;
        }

        static void Emit(List<Segment> into, float x0, float y0, float x1, float y1, int level)
        {
            into.Add(new Segment { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, Level = level });
        }

        static double Frac(double lo, double hi, double level)
        {
            double d = hi - lo;
            if (Math.Abs(d) < 1e-9) return 0.5;
            double t = (level - lo) / d;
            return t < 0.0 ? 0.0 : (t > 1.0 ? 1.0 : t);
        }

        /// <summary>Levels that fit the budget, stepping down rather than truncating. v2's.</summary>
        public static List<Segment> ContourWithinBudget(Grid g, int wantLevels, int budget, out int usedLevels)
        {
            usedLevels = 0;
            var best = new List<Segment>();
            if (g == null) return best;
            for (int L = wantLevels; L >= 1; L--)
            {
                var segs = Contour(g, L, budget + 1);
                if (segs.Count <= budget) { usedLevels = L; return segs; }
                best = segs;
                usedLevels = L;
            }
            if (best.Count > budget) best.RemoveRange(budget, best.Count - budget);
            return best;
        }

        /// <summary>Metres between contour bands, for the legend.</summary>
        public static double BandMetres(Grid g, int levels)
        {
            if (g == null || levels < 1) return 0.0;
            return g.Span / (levels + 1.0);
        }

        /// <summary>The legend line. v2's wording.</summary>
        public static string Legend(Grid g, int segments, int levels)
        {
            if (g == null) return "no chart";
            string across = (g.HalfWidth * 2.0 / 1000.0).ToString("0.#") + " km across, ";
            if (segments == 0) return across + "ground is flat";
            return across + BandMetres(g, levels).ToString("0") + " m per contour, " + g.Span.ToString("0") + " m total relief";
        }
    }
}
