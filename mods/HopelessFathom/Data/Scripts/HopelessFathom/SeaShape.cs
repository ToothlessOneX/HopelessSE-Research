using System;
using Sandbox.Game.Entities;
using VRage.Game.ModAPI;
using VRageMath;

namespace HopelessFathom
{
    /// <summary>
    /// Turns `Sediment`'s per-column model into a BED RADIUS for a direction out of the planet
    /// centre, which is the one number the voxel writer needs.
    ///
    /// `Sediment` is pure arithmetic over a neighbourhood of ground radii. This is the part that
    /// goes and GETS that neighbourhood from the live planet, so the model never has to know what
    /// a planet is and stays testable on synthetic ground (tools/sedgate).
    ///
    /// *** THE SAMPLING IS THE RESOLUTION, AND THE RESOLUTION IS 50 m. ***
    /// The neighbourhood is 13 samples along each of two tangential axes at `StepM` spacing --
    /// the same +/-6 window `tools/sedgate` tests against, so the gate's results mean something
    /// here. Features narrower than 50 m are invisible to it, and the apron it produces is as
    /// wide as +/-6 steps (see Sediment.RiseWidthLimit). Both limits are the sampling, not a bug
    /// in the model, and widening either costs one cubemap sample per extra column.
    /// </summary>
    public static class SeaShape
    {
        /// <summary>Tangential spacing of the neighbourhood, metres. Matches the gate's profile.</summary>
        public static double StepM = 50.0;

        /// <summary>Half-width of the neighbourhood in steps. 6 => +/-300 m.</summary>
        public const int Half = 6;

        static MyPlanet s_planet;
        static Vector3D s_centre;

        /// <summary>Ground radius samples reused between calls; never allocated per voxel.</summary>
        static readonly double[] s_ax = new double[Half * 2 + 1];   // along tangent A
        static readonly double[] s_az = new double[Half * 2 + 1];   // along tangent B

        public static long Samples;

        public static void Begin(MyPlanet planet, Vector3D centre)
        {
            s_planet = planet; s_centre = centre;
        }

        /// <summary>
        /// Ground radius along `dir` (expected normalised). Local space is relative to the planet
        /// CENTRE, which is WorldMatrix.Translation and NOT PositionLeftBottomCorner -- getting
        /// that wrong puts every sample half a planet away.
        /// </summary>
        static double Ground(Vector3D dir, double guessR)
        {
            Vector3 local = (Vector3)(dir * guessR);
            Vector3D s = s_planet.GetClosestSurfacePointLocal(ref local);
            Samples++;
            return s.Length();
        }

        /// <summary>Two unit tangents to `dir`, picked to avoid the degenerate cross product.</summary>
        static void Tangents(Vector3D dir, out Vector3D a, out Vector3D b)
        {
            Vector3D up = Math.Abs(dir.Y) < 0.9 ? new Vector3D(0, 1, 0) : new Vector3D(1, 0, 0);
            a = Vector3D.Normalize(Vector3D.Cross(dir, up));
            b = Vector3D.Normalize(Vector3D.Cross(dir, a));
        }

        /// <summary>
        /// The whole sediment answer for one direction: the bed radius after deposition, the
        /// thickness added, and the grain that thickness represents.
        ///
        /// `seaR` is the local water level radius for this column (lake or ocean), so a lake
        /// bed gets the lake profile and the ocean bed gets the ocean one -- which is the whole
        /// point of the owner's "lakebeds to look like lakebeds".
        /// </summary>
        public static bool Bed(Vector3D dir, double seaR, double fetchM, bool lake,
                               out double groundR, out double thickM, out Sediment.Grain grain)
        {
            groundR = 0.0; thickM = 0.0; grain = Sediment.Grain.Bare;
            if (s_planet == null) return false;

            double g0 = Ground(dir, seaR);
            if (!(g0 > 1.0)) return false;                 // Provider was null: radii return 0
            groundR = g0;

            double depth = seaR - g0;
            if (!(depth > 0.0)) return false;              // dry land

            Vector3D ta, tb; Tangents(dir, out ta, out tb);
            // The angular step that corresponds to StepM at this radius. Small-angle is exact
            // enough here: at 60 km radius a 50 m step is 8.3e-4 rad, where sin(x)/x = 1 - 1e-7.
            double dAng = StepM / g0;

            for (int k = -Half; k <= Half; k++)
            {
                if (k == 0) { s_ax[k + Half] = g0; s_az[k + Half] = g0; continue; }
                double o = k * dAng;
                s_ax[k + Half] = Ground(Vector3D.Normalize(dir + ta * o), g0);
                s_az[k + Half] = Ground(Vector3D.Normalize(dir + tb * o), g0);
            }

            // ---- the neighbourhood statistics Sediment asks for ----
            double sum = 0.0; int n = 0;
            double maxAp = g0, maxAn = g0, maxBp = g0, maxBn = g0;
            for (int k = 0; k <= Half * 2; k++)
            {
                sum += s_ax[k] + s_az[k]; n += 2;
                if (k > Half) { if (s_ax[k] > maxAp) maxAp = s_ax[k]; if (s_az[k] > maxBp) maxBp = s_az[k]; }
                if (k < Half) { if (s_ax[k] > maxAn) maxAn = s_ax[k]; if (s_az[k] > maxBn) maxBn = s_az[k]; }
            }
            double mean = sum / n;
            double encR = Sediment.Enclosure(g0, maxAp, maxAn, maxBp, maxBn);

            double slope = LocalSlope(s_ax, s_az, Half);
            var p = lake ? Sediment.ForLake(fetchM) : Sediment.ForOcean(fetchM);

            // meanSlope and shed over the SAME window, using the ray samples as their own
            // neighbours. This is a 1-D approximation of a 2-D neighbourhood: it is honest
            // about reach but it does not see diagonals.
            double sSlope = 0.0, sShed = 0.0; int m = 0;
            for (int k = 1; k < Half * 2; k++)
            {
                double slA = Math.Abs(s_ax[k + 1] - s_ax[k - 1]) / (2.0 * StepM);
                double slB = Math.Abs(s_az[k + 1] - s_az[k - 1]) / (2.0 * StepM);
                sSlope += slA + slB;
                // Refused takes the ENCLOSURE, not the mean -- the same argument Deposit gets,
                // or the sediment budget does not balance (Sediment.Refused says so).
                sShed += Sediment.Refused(seaR - s_ax[k], s_ax[k], Sediment.Enclosure(s_ax[k], s_ax[k - 1], s_ax[k + 1]), slA, p)
                       + Sediment.Refused(seaR - s_az[k], s_az[k], Sediment.Enclosure(s_az[k], s_az[k - 1], s_az[k + 1]), slB, p);
                m += 2;
            }
            double meanSlope = m > 0 ? sSlope / m : slope;
            double shed      = m > 0 ? sShed / m : 0.0;

            thickM = Sediment.Deposit(depth, g0, mean, encR, slope, meanSlope, shed, p);
            grain  = Sediment.GrainAt(depth, slope, p);
            return thickM > 0.0 || grain != Sediment.Grain.Bare;
        }

        static double LocalSlope(double[] ax, double[] az, int c)
        {
            double a = Math.Abs(ax[c + 1] - ax[c - 1]) / (2.0 * StepM);
            double b = Math.Abs(az[c + 1] - az[c - 1]) / (2.0 * StepM);
            return Math.Sqrt(a * a + b * b);
        }

        public static void Forget() { s_planet = null; Samples = 0; }
    }
}
