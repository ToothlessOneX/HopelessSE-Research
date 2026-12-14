using System;
using Sandbox.Game.Entities;
using VRageMath;

namespace ProceduralSystems
{
    /// <summary>
    /// Works out a sensible sea level for a planet that was not authored with
    /// one, by measuring its actual terrain.
    ///
    /// WHY NOT READ IT OUT OF THE PLANET DEFINITION
    ///
    /// The obvious idea is to find where the definition places surface ice and
    /// flood to that height -- on a stock EarthLike the lake beds are ice, so
    /// "water where the ice is" would be exactly right.
    ///
    /// It cannot be done that way. Checked against the stock
    /// PlanetGeneratorDefinitions: all five of EarthLike's ice rules, and all
    /// six of Alien's, specify Height Min="0.0" Max="1.0". Ice is placed by
    /// SLOPE and LATITUDE -- flat ground, 0 to 5 degrees, at any latitude --
    /// not by elevation. It marks lake beds, but it equally marks plains and
    /// polar caps, and it spans the whole height range. There is no altitude
    /// in the definition to flood to.
    ///
    /// WHAT THIS DOES INSTEAD
    ///
    /// Samples the real surface in evenly spread directions and picks the
    /// radius that puts a chosen fraction of the planet under water. That is
    /// the same intent -- fill the low ground -- arrived at by measuring the
    /// terrain that actually generated rather than by reading a rule that does
    /// not contain the answer. It also works on planets from other mods, which
    /// a table of hardcoded values never would.
    ///
    /// Directions come from a Fibonacci sphere, which distributes points
    /// EVENLY BY AREA. That is what makes the result meaningful: with
    /// area-uniform samples, "40% of samples are below this radius" really does
    /// mean "40% of the surface is under water". Latitude/longitude grids
    /// would cluster at the poles and report nonsense.
    /// </summary>
    public static class WaterLevel
    {
        /// <summary>
        /// Surface probes. 512 is a heightmap lookup per sample and costs
        /// nothing measurable on a one-shot chat command; the sampling error on
        /// a percentile at this count is well under the precision anybody could
        /// act on.
        /// </summary>
        public const int DefaultSamples = 512;

        /// <summary>
        /// Fraction of the surface to put under water when nothing else is
        /// specified. Continental and Archipelago -- the worlds in this mod
        /// that WERE authored with a sea -- come out near 53%, so a little
        /// under half reads as a recognisably Earth-like ocean without
        /// drowning the buildable ground.
        /// </summary>
        public const double DefaultCoverage = 0.45;

        public const double MinCoverage = 0.05;
        public const double MaxCoverage = 0.90;

        /// <summary>
        /// Measure a planet and return the sea-level RADIUS in metres that
        /// floods the requested fraction of its surface.
        ///
        /// Returns false if the planet cannot be sampled, rather than guessing.
        /// </summary>
        public static bool TrySuggestRadius(MyPlanet planet, double coverage,
                                            int sampleCount,
                                            out double seaRadius,
                                            out double lowest, out double highest,
                                            out int used)
        {
            seaRadius = 0.0;
            lowest = 0.0;
            highest = 0.0;
            used = 0;

            if (planet == null) return false;
            if (coverage < MinCoverage) coverage = MinCoverage;
            if (coverage > MaxCoverage) coverage = MaxCoverage;
            if (sampleCount < 64) sampleCount = 64;
            if (sampleCount > 4096) sampleCount = 4096;

            try
            {
                Vector3D centre = planet.PositionComp.GetPosition();

                // Probe from outside the highest possible terrain. The closest
                // surface point to a point directly above the ground is the
                // ground beneath it.
                double probe = planet.MaximumRadius * 1.25;
                if (probe <= 0.0) return false;

                var radii = new double[sampleCount];

                for (int i = 0; i < sampleCount; i++)
                {
                    Vector3D dir = FibonacciDirection(i, sampleCount);
                    Vector3D outside = centre + dir * probe;
                    Vector3D surface = planet.GetClosestSurfacePointGlobal(ref outside);
                    radii[used++] = Vector3D.Distance(surface, centre);
                }

                if (used < 32) return false;

                Array.Sort(radii, 0, used);
                lowest = radii[0];
                highest = radii[used - 1];

                // The index below which `coverage` of the surface sits. Clamped
                // off both ends so a request for 90% cannot return the single
                // highest peak and call it sea level.
                int index = (int)(coverage * (used - 1));
                if (index < 0) index = 0;
                if (index > used - 1) index = used - 1;

                seaRadius = radii[index];

                // A planet with no relief -- a perfect sphere, or a heightmap
                // that failed to load -- has no meaningful sea level, and
                // flooding it produces either nothing or a drowned world.
                if (highest - lowest < 1.0) return false;

                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Water level survey failed", ex);
                return false;
            }
        }

        /// <summary>
        /// The i-th of n directions spread evenly over a sphere.
        ///
        /// Fibonacci/golden-angle spiral: z is stepped linearly, which makes
        /// equal-area bands, and the angle advances by the golden angle so
        /// successive points never line up into visible rows.
        /// </summary>
        private static Vector3D FibonacciDirection(int i, int n)
        {
            const double GoldenAngle = 2.399963229728653; // pi * (3 - sqrt(5))

            double z = 1.0 - (2.0 * i + 1.0) / n;   // +1 .. -1, centred in each band
            double r = Math.Sqrt(Math.Max(0.0, 1.0 - z * z));
            double theta = GoldenAngle * i;

            return new Vector3D(r * Math.Cos(theta), z, r * Math.Sin(theta));
        }

        /// <summary>
        /// What fraction of the surface a given sea-level radius would flood.
        ///
        /// The inverse of TrySuggestRadius, and it exists so the DESIGNED
        /// worlds can be described in the same units as the measured ones.
        /// Telling somebody "Continental's authored sea puts 53% of it under
        /// water" is what makes "/procsys water 45" mean something to them;
        /// without it the two halves of the command speak different languages.
        ///
        /// Returns -1 if the planet cannot be sampled. One survey, not two.
        /// </summary>
        public static double CoverageAt(MyPlanet planet, double seaRadius, int sampleCount)
        {
            if (planet == null || seaRadius <= 0.0) return -1.0;
            if (sampleCount < 64) sampleCount = 64;
            if (sampleCount > 4096) sampleCount = 4096;

            try
            {
                Vector3D centre = planet.PositionComp.GetPosition();
                double probe = planet.MaximumRadius * 1.25;
                if (probe <= 0.0) return -1.0;

                int below = 0;
                for (int i = 0; i < sampleCount; i++)
                {
                    Vector3D dir = FibonacciDirection(i, sampleCount);
                    Vector3D outside = centre + dir * probe;
                    Vector3D surface = planet.GetClosestSurfacePointGlobal(ref outside);
                    if (Vector3D.Distance(surface, centre) <= seaRadius) below++;
                }

                return (double)below / sampleCount;
            }
            catch (Exception ex)
            {
                Log.Error("Coverage survey failed", ex);
                return -1.0;
            }
        }
    }
}
