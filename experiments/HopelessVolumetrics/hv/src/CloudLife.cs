// A convective cell is not a permanent object. It grows, rains, and kills its
// own updraft doing so.
using System;

namespace HopelessVolumetrics
{
    public enum Stage { Growing, Mature, Dissipating, Gone }

    /// <summary>The life of one convective cell.
    ///
    /// Observed air-mass cells run 45-60 minutes end to end; shallow cumulus live
    /// tens of minutes, and bigger, denser cells live longer. The three stages are
    /// not decoration: in the growing stage the updraft carries water up, in the
    /// mature stage precipitation starts and a downdraft forms alongside it, and
    /// in the dissipating stage that downdraft cuts the updraft off at the base
    /// and the cell starves.</summary>
    public struct Cell
    {
        public double BornAt;      // seconds
        public double Lifetime;    // seconds, set from the cell's depth
        public double Depth;       // m, cloud top minus base

        /// <summary>Deeper cells live longer. A shallow fair-weather cumulus is
        /// gone in ten minutes; a full air-mass storm takes an hour.</summary>
        public static double LifetimeForDepth(double depthM)
        {
            double t = 600.0 + 2.2 * Math.Max(depthM, 0.0);   // s
            return Math.Min(Math.Max(t, 300.0), 3600.0);
        }

        public static Cell Born(double now, double depthM)
        {
            return new Cell { BornAt = now, Depth = depthM, Lifetime = LifetimeForDepth(depthM) };
        }

        public double Age(double now) { return now - BornAt; }

        public double Phase(double now)
        {
            if (Lifetime <= 0.0) return 1.0;
            return Math.Min(Math.Max(Age(now) / Lifetime, 0.0), 1.0);
        }

        public Stage StageAt(double now)
        {
            double p = Phase(now);
            if (p >= 1.0) return Stage.Gone;
            if (p < 0.35) return Stage.Growing;
            if (p < 0.65) return Stage.Mature;
            return Stage.Dissipating;
        }

        /// <summary>How much of its potential water the cell is holding, 0..1.
        /// Rises while the updraft builds, peaks through the mature stage, and
        /// falls away as the downdraft chokes it.</summary>
        public double Vigour(double now) { return VigourAt(Phase(now)); }

        /// <summary>Vigour as a function of PHASE alone, so the shader can
        /// compute the same curve and test/Bridge.cs can check the two against
        /// each other. The instance method is this, with the clock read.</summary>
        public static double VigourAt(double p)
        {
            if (p <= 0.0 || p >= 1.0) return 0.0;
            if (p < 0.35) return p / 0.35;                    // building
            if (p < 0.65) return 1.0;                         // mature
            return (1.0 - p) / 0.35;                          // starving
        }

        /// <summary>Cloud top climbs through the growing stage and sinks as the
        /// cell dies, so a sky full of cells is never flat.</summary>
        public double TopFraction(double now) { return TopFractionAt(Phase(now)); }

        /// <summary>Top fraction as a function of PHASE alone.</summary>
        public static double TopFractionAt(double p)
        {
            if (p >= 1.0) return 0.0;
            if (p < 0.35) return 0.25 + 0.75 * (p / 0.35);
            if (p < 0.65) return 1.0;
            return 0.4 + 0.6 * ((1.0 - p) / 0.35);
        }

        /// <summary>Rain reaches the ground only once the cell is mature - that is
        /// the definition of the stage, not a timer.</summary>
        public bool Precipitating(double now)
        {
            Stage st = StageAt(now);
            return st == Stage.Mature || st == Stage.Dissipating;
        }
    }
}
