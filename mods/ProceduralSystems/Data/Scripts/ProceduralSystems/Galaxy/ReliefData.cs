using System;
using System.Collections.Generic;
using VRageMath;

namespace ProceduralSystems.Galaxy
{
    /// <summary>
    /// A CONTOUR CHART OF THE GROUND, FOR AN LCD.
    ///
    /// The system map answers "where are the planets". This answers "what does
    /// the ground here look like", which is the question you have once you have
    /// landed and it is the one the mod could not answer at all.
    ///
    /// WHY CONTOURS AND NOT A SHADED RASTER
    ///
    /// The sprite budget decides this, not taste. MANUAL section 22 puts the
    /// system map at roughly sixty sprites, redrawn six times a second. A shaded
    /// raster is one sprite per cell: a 48x48 chart is 2,304 of them, forty
    /// times the whole existing map, and there is no version of that which is
    /// cheap. Contours are one sprite per line SEGMENT, and a segment only
    /// exists where the ground actually crosses a height band -- a few hundred
    /// for the same chart, and flat ground costs nothing at all.
    ///
    /// Contours are also simply the better chart. A hillside reads as spacing,
    /// a cliff as lines crowding together, a basin as closed rings. That is why
    /// every paper map of terrain ever printed uses them.
    ///
    /// SAMPLING IS NOT GENERATION
    ///
    /// Every height here comes from GetClosestSurfacePointGlobal, which is one
    /// cubemap lookup into the map the planet was already built from. Nothing is
    /// invented, nothing is written, and no terrain is produced -- terrain
    /// generation belongs in PlanetLab, offline. This is a camera pointed at
    /// ground that already exists.
    ///
    /// COST. A 48x48 chart is 2,304 probes, built ONCE per planet and cached.
    /// WaterLevel already spends 512 on a chat command and calls it nothing
    /// measurable. The per-frame cost is emitting cached segments.
    /// </summary>
    public static class ReliefData
    {
        /// <summary>Default grid resolution. Even, so the centre falls on a cell corner.</summary>
        public const int DefaultSamples = 48;

        /// <summary>Height bands drawn across the range present in the chart.</summary>
        public const int DefaultLevels = 8;

        /// <summary>
        /// Hard ceiling on emitted segments. The chart degrades to fit rather
        /// than quietly costing a screen forty times what the system map does.
        /// </summary>
        public const int SegmentBudget = 420;

        /// <summary>
        /// A sampled patch of ground. Heights are metres of radius from the
        /// planet centre, so a difference between two cells is a real height
        /// difference and nothing has to know the planet's radius to read it.
        /// </summary>
        public class Grid
        {
            public int N;
            public double HalfWidth;         // metres from centre to edge
            public Vector3D Centre;          // world, on the surface
            public Vector3D East, North;     // the chart's axes, tangent to the surface
            public double[] H;               // N*N radii
            public double Min, Max;

            public double Relief { get { return Max - Min; } }
            public double At(int x, int y) { return H[y * N + x]; }
        }

        /// <summary>One contour line segment, in chart space: 0..1 on both axes.</summary>
        public struct Segment
        {
            public float X0, Y0, X1, Y1;
            /// <summary>Which band this came from, 0 lowest. Lets the view shade them.</summary>
            public int Level;
        }

        /// <summary>
        /// Sample a square patch of ground centred on <paramref name="centre"/>.
        ///
        /// surface(point) must return the surface point nearest a point above the
        /// ground -- GetClosestSurfacePointGlobal. Injected so the whole chart is
        /// testable without a planet.
        /// </summary>
        public static Grid Sample(Vector3D planetCentre, double planetRadius, Vector3D centre,
                                  double halfWidth, int n, Func<Vector3D, Vector3D> surface)
        {
            if (n < 4) n = 4;
            if (halfWidth <= 0.0) halfWidth = 1000.0;
            if (surface == null) return null;

            Vector3D up = centre - planetCentre;
            if (up.LengthSquared() < 1.0) return null;
            up = Vector3D.Normalize(up);

            Vector3D east = Vector3D.Normalize(SpawnSteer.Perpendicular(up));
            Vector3D north = Vector3D.Normalize(Vector3D.Cross(up, east));

            var g = new Grid
            {
                N = n, HalfWidth = halfWidth, Centre = centre,
                East = east, North = north, H = new double[n * n],
                Min = double.MaxValue, Max = double.MinValue
            };

            // Probe from well above the highest possible ground, the way
            // WaterLevel does: the surface point nearest a point straight up is
            // the ground beneath it.
            double lift = planetRadius > 0 ? planetRadius * 0.5 : halfWidth * 4.0;

            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                double u = (x / (double)(n - 1) - 0.5) * 2.0 * halfWidth;
                double v = (y / (double)(n - 1) - 0.5) * 2.0 * halfWidth;
                Vector3D p = centre + east * u + north * v;
                Vector3D above = p + up * lift;

                double h;
                try { h = Vector3D.Distance(surface(above), planetCentre); }
                catch { h = 0.0; }

                g.H[y * n + x] = h;
                if (h < g.Min) g.Min = h;
                if (h > g.Max) g.Max = h;
            }

            if (g.Min > g.Max) { g.Min = 0; g.Max = 0; }
            return g;
        }

        /// <summary>
        /// Marching squares. One pass per band, emitting the segments where the
        /// ground crosses that height.
        ///
        /// The ambiguous saddle case (two opposite corners above the band, two
        /// below) is resolved by the cell's own average, which is the standard
        /// fix and keeps neighbouring cells agreeing with each other.
        /// </summary>
        public static List<Segment> Contour(Grid g, int levels, int budget)
        {
            var outp = new List<Segment>();
            if (g == null || g.N < 2) return outp;
            if (levels < 1) levels = 1;
            if (budget < 1) budget = 1;

            double relief = g.Relief;
            // Flat ground has no contours, and that is the honest chart: bands
            // drawn across a range of nothing would be noise dressed as terrain.
            if (relief <= 0.0001) return outp;

            int n = g.N;
            float step = 1f / (n - 1);

            for (int L = 0; L < levels; L++)
            {
                // Bands sit BETWEEN the extremes, never on them: a contour at
                // exactly Min or Max traces the chart's border, which is an
                // artefact of where the chart was cropped and not a landform.
                double t = (L + 1.0) / (levels + 1.0);
                double level = g.Min + relief * t;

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

                    // Crossing points on each edge, linearly interpolated.
                    float bx = x0 + step * (float)Frac(a, b, level), by = y0;                       // bottom
                    float rx = x0 + step, ry = y0 + step * (float)Frac(b, c, level);                // right
                    float tx = x0 + step * (float)Frac(d, c, level), ty = y0 + step;               // top
                    float lx = x0, ly = y0 + step * (float)Frac(a, d, level);                      // left

                    if (code == 5 || code == 10)
                    {
                        // Saddle: settle it with the cell average so the two
                        // halves of the join agree.
                        bool centreAbove = ((a + b + c + d) * 0.25) > level;
                        if ((code == 5) == centreAbove)
                        {
                            Emit(outp, lx, ly, tx, ty, L);
                            Emit(outp, bx, by, rx, ry, L);
                        }
                        else
                        {
                            Emit(outp, lx, ly, bx, by, L);
                            Emit(outp, tx, ty, rx, ry, L);
                        }
                    }
                    else
                    {
                        switch (code)
                        {
                            case 1: case 14: Emit(outp, lx, ly, bx, by, L); break;
                            case 2: case 13: Emit(outp, bx, by, rx, ry, L); break;
                            case 3: case 12: Emit(outp, lx, ly, rx, ry, L); break;
                            case 4: case 11: Emit(outp, tx, ty, rx, ry, L); break;
                            case 6: case 9:  Emit(outp, bx, by, tx, ty, L); break;
                            case 7: case 8:  Emit(outp, lx, ly, tx, ty, L); break;
                        }
                    }

                    if (outp.Count >= budget) return outp;
                }
            }
            return outp;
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

        /// <summary>
        /// Levels that fit the budget. Tries the asked-for count and steps down
        /// rather than truncating mid-band, so the chart thins evenly instead of
        /// losing its top half.
        /// </summary>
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
            // Even one band overflows: hand back a truncated single band rather
            // than nothing, and let the view say the chart is crowded.
            if (best.Count > budget) best.RemoveRange(budget, best.Count - budget);
            return best;
        }

        /// <summary>Metres between contour bands, for the chart's legend.</summary>
        public static double BandMetres(Grid g, int levels)
        {
            if (g == null || levels < 1) return 0.0;
            return g.Relief / (levels + 1.0);
        }
    }
}
