// WHAT HAPPENS TO SOMETHING THAT GOES THROUGH AN OPEN GATE. Pure geometry, so it can be proven offline.
//
// A gate's FRAME: its centre C, and three unit axes -- F out of its front face (the side its dial is on),
// U up in the ring's plane, R = U x F across. You go IN through the front of one gate and come OUT of the front
// of the other, so the mapping is a half turn about Up between the two frames: a thing moving INTO gate A's
// front (along -F_a) leaves gate B moving AWAY from B's front (along +F_b), with its left and right swapped the
// way walking through a doorway swaps them. Directions (forward, up, velocity, spin) all map the same way.
//
// WHERE IT COMES OUT: at the same place across the opening (mirrored like the directions), pushed out in front
// of the far ring by its own depth plus a clearance, so it never appears inside the ring or behind it.
//
// A CROSSING is the step from last frame's position to this frame's passing through the front plane from front
// (+) to back (-) inside the opening. Testing the step, not the point, means a fast ship cannot skip the plane
// between two frames.
//
// SIZE DOES NOT MATTER (owner, 2026-10-22: "ships are way bigger than that gate"). A ship goes through WHOLE
// the moment any part of it TOUCHES the open surface: one of its boxes straddles the gate's plane and the slice
// of that box in the plane overlaps the opening's disc (Touches). The ring sets the look, not a limit.
// Fits is kept only to report sizes.
using System;

namespace HopelessGalaxies.Core
{
    public struct GV
    {
        public double X, Y, Z;
        public GV(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static GV operator +(GV a, GV b) { return new GV(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static GV operator -(GV a, GV b) { return new GV(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        public static GV operator *(GV a, double k) { return new GV(a.X * k, a.Y * k, a.Z * k); }
        public static double Dot(GV a, GV b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
        public static GV Cross(GV a, GV b) { return new GV(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X); }
        public double Length() { return Math.Sqrt(X * X + Y * Y + Z * Z); }
    }

    public struct GateFrame
    {
        public GV C, R, U, F;
        public double Aperture;     // metres
        public static GateFrame Make(GV centre, GV forward, GV up, double aperture)
        {
            var f = forward * (1.0 / forward.Length());
            var u = up - f * GV.Dot(up, f); u = u * (1.0 / u.Length());
            return new GateFrame { C = centre, F = f, U = u, R = GV.Cross(u, f), Aperture = aperture };
        }
        public double Front(GV p) { return GV.Dot(p - C, F); }
        public double Radial(GV p) { var d = p - C; double x = GV.Dot(d, R), y = GV.Dot(d, U); return Math.Sqrt(x * x + y * y); }
    }

    public static class GateTransit
    {
        /// <summary>A direction (or velocity) through the gate: a half turn about Up between the frames.</summary>
        public static GV Direction(GateFrame a, GateFrame b, GV v)
        {
            double x = GV.Dot(v, a.R), y = GV.Dot(v, a.U), z = GV.Dot(v, a.F);
            return b.R * (-x) + b.U * y + b.F * (-z);
        }

        /// <summary>Where a point that crossed `a` comes out of `b`: mirrored across, `out` in front of b.</summary>
        public static GV Point(GateFrame a, GateFrame b, GV p, double outDistance)
        {
            var d = p - a.C;
            double x = GV.Dot(d, a.R), y = GV.Dot(d, a.U);
            return b.C + b.R * (-x) + b.U * y + b.F * outDistance;
        }

        /// <summary>Did the step prev -> now go through the front of `g` inside its opening?</summary>
        public static bool Crossed(GateFrame g, GV prev, GV now)
        {
            double s0 = g.Front(prev), s1 = g.Front(now);
            if (!(s0 > 0 && s1 <= 0)) return false;
            double t = s0 / (s0 - s1);
            var hit = prev + (now - prev) * t;
            return g.Radial(hit) <= g.Aperture;
        }

        /// <summary>
        /// Does this box (its 8 corners, any order) touch the open surface -- the disc of radius Aperture in the
        /// gate's plane? The slice of a convex box through a plane is the convex hull of the points where the
        /// segments between corners on opposite sides cross it; the box touches when that slice overlaps the disc.
        /// </summary>
        public static bool Touches(GateFrame g, GV[] corners)
        {
            var pts = new System.Collections.Generic.List<double[]>();
            for (int i = 0; i < corners.Length; i++)
                for (int j = i + 1; j < corners.Length; j++)
                {
                    double a = g.Front(corners[i]), b = g.Front(corners[j]);
                    if (a == 0 && b == 0) continue;
                    if ((a > 0) == (b > 0) && a != 0 && b != 0) continue;
                    double t = a / (a - b);
                    var p = corners[i] + (corners[j] - corners[i]) * t - g.C;
                    pts.Add(new[] { GV.Dot(p, g.R), GV.Dot(p, g.U) });
                }
            if (pts.Count == 0) return false;                             // wholly on one side
            var hull = Hull(pts);
            if (Inside(hull, 0, 0)) return true;                          // the slice covers the centre: bigger than the ring
            double best = double.MaxValue;
            for (int k = 0; k < hull.Count; k++)
            {
                var a = hull[k]; var b = hull[(k + 1) % hull.Count];
                best = Math.Min(best, SegDist(a[0], a[1], b[0], b[1]));
            }
            return best <= g.Aperture;
        }

        static double SegDist(double ax, double ay, double bx, double by)
        {
            double dx = bx - ax, dy = by - ay, l2 = dx * dx + dy * dy;
            double t = l2 > 0 ? Math.Max(0, Math.Min(1, -(ax * dx + ay * dy) / l2)) : 0;
            double x = ax + dx * t, y = ay + dy * t;
            return Math.Sqrt(x * x + y * y);
        }

        static System.Collections.Generic.List<double[]> Hull(System.Collections.Generic.List<double[]> p)
        {
            p.Sort((a, b) => a[0] != b[0] ? a[0].CompareTo(b[0]) : a[1].CompareTo(b[1]));
            var h = new System.Collections.Generic.List<double[]>();
            for (int pass = 0; pass < 2; pass++)
            {
                int start = h.Count;
                for (int i = 0; i < p.Count; i++)
                {
                    var q = pass == 0 ? p[i] : p[p.Count - 1 - i];
                    while (h.Count >= start + 2 && Cross(h[h.Count - 2], h[h.Count - 1], q) <= 0) h.RemoveAt(h.Count - 1);
                    h.Add(q);
                }
                h.RemoveAt(h.Count - 1);
            }
            return h;
        }

        static double Cross(double[] o, double[] a, double[] b) { return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0]); }

        static bool Inside(System.Collections.Generic.List<double[]> h, double x, double y)
        {
            if (h.Count < 3) return false;
            for (int k = 0; k < h.Count; k++)
                if (Cross(h[k], h[(k + 1) % h.Count], new[] { x, y }) < 0) return false;
            return true;
        }

        /// <summary>
        /// How far to lift something arriving on a planet so it clears the ground: for each point, its height above the
        /// planet's centre and the ground's height under it; the lift that puts the lowest point `clear` metres up.
        /// </summary>
        public static double Lift(double[] pointHeight, double[] groundHeight, double clear)
        {
            double lift = 0;
            for (int i = 0; i < pointHeight.Length; i++) lift = Math.Max(lift, groundHeight[i] + clear - pointHeight[i]);
            return lift;
        }

        /// <summary>Do all these points sit inside the opening seen face on? (Sizes only; nothing is refused for size.)</summary>
        public static bool Fits(GateFrame g, GV[] points, out double widest)
        {
            widest = 0;
            foreach (var p in points) widest = Math.Max(widest, g.Radial(p));
            return widest <= g.Aperture;
        }
    }
}
