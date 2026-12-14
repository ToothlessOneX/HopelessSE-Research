// A BARRED SPIRAL, WITH THE PLAYER'S WORLD ON AN ARM AND A CENTRE TO MEASURE FROM.
//
// Replaces the cube lattice. Built from measured Milky Way figures (Wikipedia "Milky Way", read 2026-10-05):
//   4 arms (the young-star trace -- planets form in star-forming regions), pitch angle 12.5 deg (measured
//   range 7-25), bar half-length 0.22 of the disc radius (1-5 kpc of 13.4), exponential radial density with
//   scale length 0.25 R, disc half-thickness 0.025 R (thin disc 220-450 pc of 13.4 kpc).
//
// THE HOME SYSTEM IS A MEMBER OF THE GALAXY, not its centre: it sits on an arm at HomeRadiusFraction = 0.6
// (the Sun is 7.7-8.6 kpc out of a 13.4 kpc disc: 0.57-0.64). The galactic centre is therefore a point
// 0.6 R away from the world origin -- owner, 2026-10-05: the centre "acted like the super massive black hole
// in the center of our galaxy so you have something to calculate distance from". It is a coordinate first;
// nothing has to stand there for every galactic distance to be valid.
//
// SEPARATION IS GUARANTEED, NOT HOPED FOR. A lattice separates systems by construction; a centrally
// concentrated disc does not, and the first version put two stars 4,007 km apart with 32,000 km of planets
// each. So the caller MEASURES every system's reach first (systems are built at the origin), and stars are
// placed no closer than minSep = 2 x the largest reach + the surface gap. A system also keeps out of the
// centre (one system's reach plus its own) and out of the home system (its wall plus its own reach). If the
// disc cannot hold them all, it grows by 5 % and placement starts again.
//
// Deterministic: the same seed and the same reaches give the same galaxy.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public sealed class GalaxyLayout
    {
        public double DiscRadius, MinSeparation, CentreKeepOut;
        public double CentreX, CentreY, CentreZ;            // world coordinates of the galactic centre
        public double[] X, Y, Z;                             // world coordinates of each generated star
        public int[] Arm;                                    // 0..3, or -1 inside the bar
        public int Restarts;
    }

    public static class GalaxyShape
    {
        public const int Arms = 4;
        public const double PitchDeg = 12.5;
        public const double BarHalf = 0.22;
        public const double ScaleLength = 0.25;
        public const double HalfThickness = 0.025;
        public const double ArmHalfWidth = 0.055;
        public const double RadialScatter = 0.0275;
        public const double HomeRadiusFraction = 0.6;


        /// <summary>The angle on arm `arm` at galactic radius r (logarithmic spiral starting at the bar's end).</summary>
        public static double ArmAngle(int arm, double r, double discR)
        {
            double r0 = BarHalf * discR;
            double k = 1.0 / Math.Tan(PitchDeg * Math.PI / 180.0);
            return arm * (2.0 * Math.PI / Arms) + Math.Log(Math.Max(r, r0) / r0) * k;
        }

        /// <param name="reach">each system's reach, star to outermost body surface, metres</param>
        /// <param name="homeWall">how far round the origin no generated body may come (home extent x 1.5)</param>
        public static GalaxyLayout Place(ulong seed, double[] reach, double homeWall, double surfaceGap)
        {
            int n = reach.Length;
            double maxReach = 0; foreach (var r in reach) maxReach = Math.Max(maxReach, r);
            var L = new GalaxyLayout();
            L.MinSeparation = 2.0 * maxReach + surfaceGap;
            L.CentreKeepOut = maxReach;
            double discR = Math.Max(L.MinSeparation * Math.Sqrt(Math.Max(1, n)), (homeWall + maxReach) * 2.5);
            L.X = new double[n]; L.Y = new double[n]; L.Z = new double[n]; L.Arm = new int[n];

            for (int restart = 0; restart < 40; restart++, discR *= 1.05)
            {
                L.Restarts = restart; L.DiscRadius = discR;
                // the home position (galaxy frame) on arm 0 at 0.6 R
                double hr = HomeRadiusFraction * discR, ha = ArmAngle(0, hr, discR);
                double hx = hr * Math.Cos(ha), hz = hr * Math.Sin(ha);
                var gx = new double[n]; var gy = new double[n]; var gz = new double[n];
                bool ok = true;
                for (int i = 0; i < n && ok; i++)
                {
                    var rng = new DeterministicRandom(SeedFactory.Derive(seed, "spiral", i * 1000 + restart));
                    bool placed = false;
                    for (int attempt = 0; attempt < 400 && !placed; attempt++)
                    {
                        // exponential radius, scale 0.25 R, out to R
                        double u = rng.NextDouble();
                        double r = -ScaleLength * discR * Math.Log(1.0 - u * (1.0 - Math.Exp(-1.0 / ScaleLength)));
                        r += rng.NextDouble(-RadialScatter, RadialScatter) * discR;      // scatter BEFORE theta: on a log spiral dr/r = b dθ
                        if (r < 0) r = -r;
                        int arm; double x, z;
                        if (r < BarHalf * discR)
                        {
                            arm = -1;                                                       // along the bar
                            double along = rng.NextDouble(-1, 1) * BarHalf * discR;
                            double across = rng.NextDouble(-1, 1) * ArmHalfWidth * discR;
                            x = along; z = across;
                        }
                        else
                        {
                            arm = rng.NextInt(0, Arms);
                            double th = ArmAngle(arm, r, discR);
                            double off = rng.NextDouble(-1, 1) * ArmHalfWidth * discR;     // across the arm
                            x = r * Math.Cos(th) - off * Math.Sin(th);
                            z = r * Math.Sin(th) + off * Math.Cos(th);
                        }
                        double y = Gauss(rng) * HalfThickness * discR * 0.5;
                        if (Math.Abs(y) > HalfThickness * discR) y = Math.Sign(y) * HalfThickness * discR;

                        // keep out of the centre, the home system and every star already placed
                        if (Math.Sqrt(x * x + y * y + z * z) < L.CentreKeepOut + reach[i]) continue;
                        double dhx = x - hx, dhz = z - hz;
                        if (Math.Sqrt(dhx * dhx + y * y + dhz * dhz) < homeWall + reach[i]) continue;
                        bool clear = true;
                        for (int k = 0; k < i && clear; k++)
                        {
                            double dx = x - gx[k], dy = y - gy[k], dz = z - gz[k];
                            if (Math.Sqrt(dx * dx + dy * dy + dz * dz) < Math.Max(L.MinSeparation, reach[i] + reach[k] + surfaceGap)) clear = false;
                        }
                        if (!clear) continue;
                        gx[i] = x; gy[i] = y; gz[i] = z; L.Arm[i] = arm; placed = true;
                    }
                    if (!placed) ok = false;
                }
                if (!ok) continue;
                // galaxy frame -> world frame: the home position becomes the origin
                for (int i = 0; i < n; i++) { L.X[i] = gx[i] - hx; L.Y[i] = gy[i]; L.Z[i] = gz[i] - hz; }
                L.CentreX = -hx; L.CentreY = 0; L.CentreZ = -hz;
                return L;
            }
            return null;    // could not fit: the caller falls back to the lattice and says so
        }

        static double Gauss(DeterministicRandom r)
        {
            double u1 = Math.Max(1e-12, r.NextDouble()), u2 = r.NextDouble();
            return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
        }
    }
}
