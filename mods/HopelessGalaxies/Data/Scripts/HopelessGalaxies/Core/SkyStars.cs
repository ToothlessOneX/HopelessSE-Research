// THE GALAXY IN THE SKY: what a viewer standing at `eye` should see of the generated stars.
//
// Owner, 2026-10-22, chose this: the lights overhead are the systems you can dial. So every generated star is
// drawn in its TRUE direction from the viewer (not a painted skybox), and a viewer who flies toward one sees it
// grow brighter. Pure: positions in, sky points out, so it is proven offline.
//
//   * The viewer's own system is not drawn: its star is the game's sun.
//   * A star hidden behind a planet or moon (a sphere test along the line of sight) is not drawn -- so stars set
//     below the horizon of the ground you stand on, and a moon passes in front of them.
//   * Size: a fixed angular radius scaled by (ReferenceM / distance)^0.5, clamped, so near stars read larger
//     without the far ones vanishing. Colour: by class, M red through B blue-white.
//   * The galactic centre: one large soft warm glow in its true direction.
//   * The disc: faint haze dots along the four arms (GalaxyShape's own spiral), so the band of the galaxy
//     crosses the sky where the disc actually lies.
//   * `fade` (0..1) multiplies every alpha: the game side passes how much air is overhead. The game gives mods
//     no sun direction (measured 2026-10-22), so "only at night" is not possible; in an atmosphere they fade.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public struct SkyPoint { public GV Dir, At; public double Radius; public float R, G, B, A; public bool Haze; }
    public struct Sphere { public GV C; public double R; public Sphere(GV c, double r) { C = c; R = r; } }

    public static class SkyStars
    {
        public const double BaseAngle = 0.0016;          // radians, a star at ReferenceM
        public const double ReferenceM = 80000e3;        // 80,000 km, about one hop
        public const double MinScale = 0.45, MaxScale = 3.5;
        public const int HazePerArm = 360;

        static readonly float[,] Colour = {
            { 1.00f, 0.62f, 0.45f },   // M
            { 1.00f, 0.80f, 0.62f },   // K
            { 1.00f, 0.95f, 0.85f },   // G
            { 1.00f, 1.00f, 1.00f },   // F
            { 0.85f, 0.90f, 1.00f },   // A
            { 0.72f, 0.80f, 1.00f },   // B
        };

        static GV Unit(GV v) { return v * (1.0 / v.Length()); }

        /// <summary>Does the segment from `eye` toward `dir`, of length `dist`, pass through any sphere?</summary>
        public static bool Hidden(GV eye, GV dir, double dist, IList<Sphere> spheres)
        {
            if (spheres == null) return false;
            foreach (var s in spheres)
            {
                var oc = s.C - eye;
                double t = GV.Dot(oc, dir);
                if (t < 0 || t - s.R > dist) continue;              // behind the viewer, or beyond the star
                double d2 = GV.Dot(oc, oc) - t * t;
                if (d2 < s.R * s.R) return true;
            }
            return false;
        }

        public static List<SkyPoint> Compute(GV eye, IList<Star> stars, int ownSystem, IList<Sphere> spheres, double fade,
                                             bool haveCentre, GV centre)
        {
            var outList = new List<SkyPoint>();
            if (fade <= 0.001 || stars == null) return outList;
            for (int i = 0; i < stars.Count; i++)
            {
                if (i == ownSystem) continue;
                var p = new GV(stars[i].X, stars[i].Y, stars[i].Z) - eye;
                double d = p.Length(); if (!(d > 1)) continue;
                var dir = p * (1.0 / d);
                if (Hidden(eye, dir, d, spheres)) continue;
                double scale = Math.Max(MinScale, Math.Min(MaxScale, Math.Sqrt(ReferenceM / d) * Math.Sqrt(Math.Max(0.2, stars[i].Luminosity))));
                int c = Math.Max(0, Math.Min(5, stars[i].Class));
                outList.Add(new SkyPoint { Dir = dir, At = new GV(stars[i].X, stars[i].Y, stars[i].Z), Radius = BaseAngle * scale, R = Colour[c, 0], G = Colour[c, 1], B = Colour[c, 2],
                                           A = (float)(fade * Math.Min(1.0, 0.55 + 0.25 * scale)) });
            }
            if (haveCentre)
            {
                var p = centre - eye; double d = p.Length();
                if (d > 1)
                {
                    var dir = p * (1.0 / d);
                    if (!Hidden(eye, dir, d, spheres))
                        outList.Add(new SkyPoint { Dir = dir, At = centre, Radius = 0.03, R = 1f, G = 0.82f, B = 0.6f, A = (float)(fade * 0.35), Haze = true });
                    // the arms: the disc lies in the world's XZ plane through the centre; the home system sits at 0.6 R.
                    // Each haze point is jittered across its arm and through the disc's thickness (a fixed stream, so
                    // the sky does not shimmer), so the arms read as a band, not a string of beads.
                    double discR = centre.Length() / GalaxyShape.HomeRadiusFraction;
                    var jr = new DeterministicRandom(0x5C1E5UL);
                    for (int arm = 0; arm < GalaxyShape.Arms; arm++)
                        for (int k = 0; k < HazePerArm; k++)
                        {
                            double u = (k + jr.NextDouble()) / HazePerArm;
                            double r = discR * (GalaxyShape.BarHalf + (1 - GalaxyShape.BarHalf) * u);
                            double th = GalaxyShape.ArmAngle(arm, r, discR);
                            double off = jr.NextDouble(-1, 1) * GalaxyShape.ArmHalfWidth * discR;
                            double y = jr.NextDouble(-1, 1) * GalaxyShape.HalfThickness * discR;
                            var at = centre + new GV(r * Math.Cos(th) - off * Math.Sin(th), y, r * Math.Sin(th) + off * Math.Cos(th));
                            var q = at - eye;
                            double dq = q.Length(); if (!(dq > 1)) continue;
                            var dirq = q * (1.0 / dq);
                            if (Hidden(eye, dirq, dq, spheres)) continue;
                            double w = 1.0 - u;                                 // brighter toward the bar
                            outList.Add(new SkyPoint { Dir = dirq, At = at, Radius = 0.018 + 0.02 * w, R = 0.85f, G = 0.85f, B = 1f, A = (float)(fade * (0.018 + 0.03 * w)), Haze = true });
                        }
                }
            }
            return outList;
        }
    }
}
