// FINDING THE RING A GATE'S DIAL BELONGS TO.
//
// A gate is a dial block plus ring segments on the same grid. Players build the ring however they like, so
// the dial has to recognise a ring in a pile of cells. A RING here is:
//   * every segment in ONE grid plane (one axis held constant);
//   * at least MinSegments of them;
//   * all within Tolerance blocks of one circle (centre by a least-squares circle fit, radius = mean distance);
//   * CLOSED: walking the segments by angle round the centre, no step jumps more than MaxStepBlocks -- a ring
//     with a missing segment is a horseshoe, and a horseshoe is not a gate;
//   * a CLEAR opening (from the centre to the nearest point of any segment's square) of at least
//     MinApertureBlocks. Measured to the square, not to the cell centre: a diagonal cell reaches further in.
// Several rings on one grid: the one whose centre is nearest the dial wins.
//
// Pure: cells in, ring out, with the reason when there is none. The game turns the result into a world
// position with the grid's own matrix.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public struct Cell { public int X, Y, Z; public Cell(int x, int y, int z) { X = x; Y = y; Z = z; } public int Get(int a) { return a == 0 ? X : a == 1 ? Y : Z; } }

    public sealed class RingFit
    {
        public int Axis;                 // the axis held constant (the ring's normal), 0..2
        public int Plane;                // its value
        public double CU, CV;            // centre in the plane, cell units (U = axis+1, V = axis+2, mod 3)
        public double Radius;            // mean centre-to-segment distance, cells
        public double Aperture;          // the clear opening's radius, cells: centre to the nearest segment square
        public int Segments;
        public double WorstOffCircle;    // largest |distance - Radius|, cells
        public double WorstStep;         // largest gap between neighbours by angle, cells
        public List<Cell> Cells;         // the segments of this ring
        /// <summary>The centre as a 3D cell coordinate (fractional).</summary>
        public void Centre(out double x, out double y, out double z)
        {
            var c = new double[3]; c[Axis] = Plane; c[(Axis + 1) % 3] = CU; c[(Axis + 2) % 3] = CV;
            x = c[0]; y = c[1]; z = c[2];
        }
    }

    public static class GateRing
    {
        public const int MinSegments = 12;
        public const double Tolerance = 1.0;
        public const double MaxStepBlocks = 1.5;      // diagonal neighbour is 1.414
        public const double MinApertureBlocks = 2.0;

        /// <param name="dial">the dial block's cell, to choose between several rings</param>
        public static RingFit Find(IList<Cell> segments, Cell dial, out string why)
        {
            why = null;
            if (segments == null || segments.Count < MinSegments)
            { why = "a ring needs at least " + MinSegments + " ring segments; this grid has " + (segments == null ? 0 : segments.Count); return null; }
            RingFit best = null; double bestD = double.MaxValue; string lastWhy = null; int whySize = 0;
            for (int axis = 0; axis < 3; axis++)
            {
                var planes = new SortedDictionary<int, List<Cell>>();
                foreach (var c in segments)
                {
                    List<Cell> l; int p = c.Get(axis);
                    if (!planes.TryGetValue(p, out l)) planes[p] = l = new List<Cell>();
                    l.Add(c);
                }
                foreach (var kv in planes)
                {
                    if (kv.Value.Count < MinSegments) continue;
                    // a plane may hold more than one ring: split into connected groups (8-neighbours in the plane)
                    foreach (var group in Groups(kv.Value, axis))
                    {
                        string w;
                        var fit = Fit(group, axis, kv.Key, out w);
                        if (fit == null) { if (group.Count > whySize) { whySize = group.Count; lastWhy = w; } continue; }   // the biggest failed group says why
                        double cx, cy, cz; fit.Centre(out cx, out cy, out cz);
                        double d = (cx - dial.X) * (cx - dial.X) + (cy - dial.Y) * (cy - dial.Y) + (cz - dial.Z) * (cz - dial.Z);
                        if (d < bestD) { bestD = d; best = fit; }
                    }
                }
            }
            if (best == null) why = lastWhy ?? "no " + MinSegments + " ring segments lie in one plane";
            return best;
        }

        static List<List<Cell>> Groups(List<Cell> cells, int axis)
        {
            int ua = (axis + 1) % 3, va = (axis + 2) % 3;
            var left = new List<Cell>(cells); var outList = new List<List<Cell>>();
            while (left.Count > 0)
            {
                var g = new List<Cell> { left[left.Count - 1] }; left.RemoveAt(left.Count - 1);
                for (int k = 0; k < g.Count; k++)
                    for (int j = left.Count - 1; j >= 0; j--)
                        if (Math.Abs(left[j].Get(ua) - g[k].Get(ua)) <= 1 && Math.Abs(left[j].Get(va) - g[k].Get(va)) <= 1)
                        { g.Add(left[j]); left.RemoveAt(j); }
                if (g.Count >= MinSegments) outList.Add(g);
            }
            return outList;
        }

        public static RingFit Fit(List<Cell> cells, int axis, int plane, out string why)
        {
            why = null;
            int ua = (axis + 1) % 3, va = (axis + 2) % 3, n = cells.Count;
            // the centre by a least-squares circle fit (Kasa), not the centroid: a horseshoe's centroid slides
            // toward its closed side, and then the gap test would never be the one that speaks
            double cu, cv;
            if (!CircleFit(cells, ua, va, out cu, out cv)) { why = "the segments lie on a straight line"; return null; }
            var ang = new double[n]; var dist = new double[n]; double mean = 0;
            for (int i = 0; i < n; i++)
            {
                double du = cells[i].Get(ua) - cu, dv = cells[i].Get(va) - cv;
                dist[i] = Math.Sqrt(du * du + dv * dv); ang[i] = Math.Atan2(dv, du); mean += dist[i];
            }
            mean /= n;
            double worst = 0; foreach (var d in dist) worst = Math.Max(worst, Math.Abs(d - mean));
            double clear = double.MaxValue;
            foreach (var c in cells)
            {
                double du = Math.Max(0, Math.Abs(c.Get(ua) - cu) - 0.5), dv = Math.Max(0, Math.Abs(c.Get(va) - cv) - 0.5);
                clear = Math.Min(clear, Math.Sqrt(du * du + dv * dv));
            }
            var fit = new RingFit { Axis = axis, Plane = plane, CU = cu, CV = cv, Radius = mean, Aperture = clear, Segments = n, WorstOffCircle = worst, Cells = cells };
            if (worst > Tolerance) { why = "the segments are not on one circle (one is " + worst.ToString("0.0") + " blocks off it; at most " + Tolerance.ToString("0.0") + ")"; return null; }
            if (fit.Aperture < MinApertureBlocks) { why = "the ring is too small: an opening of " + fit.Aperture.ToString("0.0") + " blocks, at least " + MinApertureBlocks.ToString("0.0"); return null; }
            // closed: sort by angle, the largest step between neighbours (and from the last back to the first)
            var idx = new int[n]; for (int i = 0; i < n; i++) idx[i] = i;
            Array.Sort((double[])ang.Clone(), idx);
            double step = 0;
            for (int k = 0; k < n; k++)
            {
                var a = cells[idx[k]]; var b = cells[idx[(k + 1) % n]];
                double du = a.Get(ua) - b.Get(ua), dv = a.Get(va) - b.Get(va);
                step = Math.Max(step, Math.Sqrt(du * du + dv * dv));
            }
            fit.WorstStep = step;
            if (step > MaxStepBlocks) { why = "the ring is not closed: a gap of " + step.ToString("0.0") + " blocks between two segments"; return null; }
            return fit;
        }

        /// <summary>Solve x^2+y^2 + D x + E y + F = 0 in least squares; centre (-D/2, -E/2).</summary>
        static bool CircleFit(List<Cell> cells, int ua, int va, out double cu, out double cv)
        {
            // normal equations for [D E F]: sum of [x y 1]^T [x y 1] * p = -sum of [x y 1]^T (x^2+y^2)
            double sxx = 0, sxy = 0, syy = 0, sx = 0, sy = 0, n = cells.Count, bx = 0, by = 0, b1 = 0;
            double mu = 0, mv = 0; foreach (var c in cells) { mu += c.Get(ua); mv += c.Get(va); } mu /= n; mv /= n;
            foreach (var c in cells)
            {
                double x = c.Get(ua) - mu, y = c.Get(va) - mv, z = x * x + y * y;     // centred for conditioning
                sxx += x * x; sxy += x * y; syy += y * y; sx += x; sy += y;
                bx -= x * z; by -= y * z; b1 -= z;
            }
            double[,] m = { { sxx, sxy, sx }, { sxy, syy, sy }, { sx, sy, n } };
            double[] r = { bx, by, b1 };
            double det = Det(m);
            cu = mu; cv = mv;
            if (Math.Abs(det) < 1e-9) return false;
            double D = Det(Replace(m, 0, r)) / det, E = Det(Replace(m, 1, r)) / det;
            cu = mu - D / 2.0; cv = mv - E / 2.0;
            return true;
        }
        static double Det(double[,] a)
        {
            return a[0, 0] * (a[1, 1] * a[2, 2] - a[1, 2] * a[2, 1]) - a[0, 1] * (a[1, 0] * a[2, 2] - a[1, 2] * a[2, 0]) + a[0, 2] * (a[1, 0] * a[2, 1] - a[1, 1] * a[2, 0]);
        }
        static double[,] Replace(double[,] a, int col, double[] r)
        {
            var b = (double[,])a.Clone();
            for (int i = 0; i < 3; i++) b[i, col] = r[i];
            return b;
        }

        /// <summary>
        /// The ring segments that carry the lamp slots (owner, 2026-10-22: lamps set into the ring): `count` of them,
        /// evenly spaced by angle, the first at the top (+V, the ring plane's second axis), going clockwise seen from
        /// the front. Each is the segment nearest its angle; no segment is used twice.
        /// </summary>
        public static List<Cell> LampCells(RingFit fit, int count)
        {
            var outList = new List<Cell>();
            if (fit == null || fit.Cells == null || fit.Cells.Count < count) return outList;
            int ua = (fit.Axis + 1) % 3, va = (fit.Axis + 2) % 3;
            var used = new HashSet<int>();
            for (int k = 0; k < count; k++)
            {
                double want = Math.PI / 2 - k * 2 * Math.PI / count;
                int best = -1; double bd = double.MaxValue;
                for (int i = 0; i < fit.Cells.Count; i++)
                {
                    if (used.Contains(i)) continue;
                    double a = Math.Atan2(fit.Cells[i].Get(va) - fit.CV, fit.Cells[i].Get(ua) - fit.CU);
                    double d = Math.Abs(Math.IEEERemainder(a - want, 2 * Math.PI));
                    if (d < bd) { bd = d; best = i; }
                }
                used.Add(best); outList.Add(fit.Cells[best]);
            }
            return outList;
        }

        /// <summary>The cells of a ring of radius r (cells) round the origin in plane axis=plane, for found gates and tests.</summary>
        public static List<Cell> Raster(double r, int axis, int plane)
        {
            var outList = new List<Cell>(); int R = (int)Math.Ceiling(r) + 1;
            int ua = (axis + 1) % 3, va = (axis + 2) % 3;
            for (int u = -R; u <= R; u++)
                for (int v = -R; v <= R; v++)
                {
                    // a cell is on the ring if the circle of radius r passes through its square
                    double near = Math.Sqrt(Sq(Math.Max(0, Math.Abs(u) - 0.5)) + Sq(Math.Max(0, Math.Abs(v) - 0.5)));
                    double far = Math.Sqrt(Sq(Math.Abs(u) + 0.5) + Sq(Math.Abs(v) + 0.5));
                    if (near <= r && far >= r)
                    {
                        var c = new int[3]; c[axis] = plane; c[ua] = u; c[va] = v;
                        outList.Add(new Cell(c[0], c[1], c[2]));
                    }
                }
            return outList;
        }
        static double Sq(double x) { return x * x; }
    }
}
