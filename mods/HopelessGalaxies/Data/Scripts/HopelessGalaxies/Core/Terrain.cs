// Seed -> planet. Nothing is stored: the galaxy seed derives the system seed
// derives the planet seed derives every parameter below. Same seed, same planet,
// on any machine, forever.
using System;
using System.Collections.Generic;

namespace HopelessGalaxies.Core
{
    public sealed class Terrain
    {
        // BUMPING THIS RESHAPES EVERY PLANET IN EVERY EXISTING WORLD.
        // No Man's Sky has done exactly that across updates and players lost the
        // ground under their bases. A world records the version it was born with;
        // old worlds must keep running the old path, not the newest one.
        // 3: the cube frame was corrected to Keen's (see Cube.cs). Every planet
        //    reshapes, which is exactly what this constant exists to announce --
        //    but the shape it leaves behind had a 876 m cliff at every face
        //    boundary, so this is a repair rather than a redesign.
        public const int GeneratorVersion = 4;

        public ulong Seed;
        public int Version = GeneratorVersion;
        /// <summary>
        /// HOW MUCH ENERGY THE SMALL OCTAVES CARRY, which decides how STEEP the
        /// ground is rather than how tall it is.
        ///
        /// These are knobs, not a fix. They were added on 2026-09-20 chasing a
        /// hypothesis that turned out to be WRONG -- the theory was that bodies
        /// read as bare rock because their slopes exceeded the 40 degrees at
        /// which EarthLike's rules fall through to Stone. Measured against
        /// Keen's own decoded EarthLike face (tools/Slope.cs), ours is GENTLER
        /// than theirs: 8% steeper than 40 degrees against their 15.6%. The
        /// rock was a height-distribution problem, and Shape() below is the fix.
        ///
        /// They stay at the values the field has always used, and they stay
        /// public, because the measurement that disproved the theory is worth
        /// being able to repeat.
        /// </summary>
        public static double DetailGain = 0.48;
        public static double RidgeGain  = 0.50;

        public double BaseFreq, Continent, Ridge, Warp, SeaLevel, Relief;
        public int Octaves;
        public bool Terraced;

        readonly Noise m_low, m_high, m_warp;

        public Climate Climate;

        /// <summary>
        /// Terrain from a climate package. The parameters are CONSEQUENCES --
        /// the package sets each centre and the body seed only jitters it in a
        /// narrow band, so Continent and Ridge stay anti-correlated and soup is
        /// structurally impossible.
        /// </summary>
        public Terrain(ulong planetSeed, Climate climate)
        {
            Seed = planetSeed;
            Climate = climate;
            var r = new DeterministicRandom(SeedFactory.Derive(planetSeed, "jitter"));

            const double J = 0.05;                 // the only randomness left
            BaseFreq  = climate.BaseFreq  * (1.0 + r.NextDouble(-J, J));
            Continent = climate.Continent * (1.0 + r.NextDouble(-J, J));
            Ridge     = climate.Ridge     * (1.0 + r.NextDouble(-J, J));
            Warp      = climate.Warp      * (1.0 + r.NextDouble(-J, J));
            SeaLevel  = climate.SeaLevel  * (1.0 + r.NextDouble(-J*0.5, J*0.5));
            Relief    = climate.Relief    * (1.0 + r.NextDouble(-J, J));
            Octaves   = climate.Octaves;
            Terraced  = climate.Terraced;

            m_low  = new Noise(SeedFactory.Derive(planetSeed, "low"));
            m_high = new Noise(SeedFactory.Derive(planetSeed, "high"));
            m_warp = new Noise(SeedFactory.Derive(planetSeed, "warp"));
        }

        /// <summary>Earthlike default, for tools that have no star yet.</summary>
        public Terrain(ulong planetSeed)
            : this(planetSeed, Climate.For(planetSeed, 1.0, 1.0, 1.0)) { }

        // 0..1
        public double HeightAt(V3 d)
        {
            if (Warp > 0.001)
            {
                double wx = m_warp.At(d.X * 1.7, d.Y * 1.7, d.Z * 1.7);
                double wy = m_warp.At(d.X * 1.7 + 31.4, d.Y * 1.7, d.Z * 1.7);
                double wz = m_warp.At(d.X * 1.7, d.Y * 1.7 + 17.9, d.Z * 1.7);
                d = new V3(d.X + wx * Warp, d.Y + wy * Warp, d.Z + wz * Warp).Unit();
            }

            double cont = m_low.FBm(d, BaseFreq, 4, 2.0, 0.5) * 0.5 + 0.5;
            double detail = m_high.FBm(d, BaseFreq * 4.0, Octaves, 2.03, DetailGain) * 0.5 + 0.5;
            double ridge = m_high.Ridged(d, BaseFreq * 2.5, Octaves, 2.01, RidgeGain);

            double h = cont * Continent + detail * (1.0 - Continent) * 0.6 + ridge * Ridge * 0.5;
            h /= (Continent + (1.0 - Continent) * 0.6 + Ridge * 0.5);

            // sea level flattens everything under it -- basins, not noise soup
            if (h < SeaLevel) h = SeaLevel - (SeaLevel - h) * 0.15;

            h = SeaLevel + (h - SeaLevel) * Relief;

            if (Terraced)
            {
                const double steps = 14.0;
                double t = h * steps;
                h = (Math.Floor(t) + Math.Pow(t - Math.Floor(t), 3.0)) / steps;
            }

            if (h < 0) h = 0; else if (h > 1) h = 1;
            return h;
        }

        // Raw HeightAt output occupies whatever band the parameters happen to
        // produce -- the first cut used 15% of uint16 and looked flat in game.
        // A coarse pre-pass finds the real band so the quantiser can use all of it.
        double m_lo = 0.0, m_hi = 1.0;
        public double BandLow { get { return m_lo; } }
        public double BandHigh { get { return m_hi; } }

        public void CalibrateRange(int probe)
        {
            double lo = double.MaxValue, hi = double.MinValue;
            double inv = 1.0 / (probe - 1);
            var samples = new List<double>(6 * probe * probe);
            for (int f = 0; f < 6; f++)
                for (int y = 0; y < probe; y++)
                    for (int x = 0; x < probe; x++)
                    {
                        double h = HeightAt(Cube.Direction(f, x * inv, y * inv));
                        samples.Add(h);
                        if (h < lo) lo = h;
                        if (h > hi) hi = h;
                    }
            double pad = (hi - lo) * 0.04;   // the coarse probe misses true extremes
            m_lo = lo - pad;
            m_hi = hi + pad;
            if (m_hi - m_lo < 1e-9) m_hi = m_lo + 1e-9;
            BuildShape(samples);
        }

        // ------------------------------------------------------------- shaping

        /// <summary>
        /// STRETCHING A RANGE IS NOT THE SAME AS SHAPING A DISTRIBUTION, and only
        /// the first was ever being done.
        ///
        /// CalibrateRange normalises the band so the quantiser uses all sixteen
        /// bits. It says nothing about WHERE IN THAT BAND the ground actually
        /// sits, and that is the number every material rule is keyed on. From
        /// EarthLike's own rules, at any slope a person can stand on:
        ///
        ///     Grass, Soil            H 0.00 .. 0.35
        ///     Woods_grass, Soil      H 0.35 .. 0.44
        ///     Rocks_grass            H 0.44 .. 0.51
        ///     DesertRocks            H 0.51 .. 0.70
        ///     Snow                   H 0.70 .. 1.00
        ///
        /// So a world is green in proportion to how much of it lies below 0.44,
        /// and reads as bare rock in proportion to how much lies above 0.51.
        /// Measured with tools/Heights.cs, through the same code, against Keen's
        /// own decoded EarthLike face:
        ///
        ///     KEEN EarthLike     grass 66.8%  woods 14.4%  rocks 7.6%   desert  9.7%
        ///     ours S62-p2        grass  4.4%  woods  4.0%  rocks 65.5%  desert 24.1%
        ///     ours S62-p1        grass 52.1%  woods 21.7%  rocks 11.9%  desert 13.3%
        ///
        /// S62-p2 is ninety per cent rock and it is not because of its slopes --
        /// it is gentler than Keen's -- and not because of its biome map or its
        /// climate zones. Its height histogram simply sits in the wrong part of
        /// the band. And the spread between two bodies from the SAME donor shows
        /// the other half of the problem: the shape was whatever the noise
        /// parameters happened to produce, so it was luck.
        ///
        /// This makes it not luck. Our own sampled distribution is mapped, by
        /// quantile, onto the donor's measured one: the lowest tenth of our
        /// ground lands where the lowest tenth of theirs does, and so on up.
        /// Relief, terracing and every large feature survive it, because a
        /// quantile map is monotone -- it moves heights, never their order.
        /// </summary>
        public static bool ShapeToDonor = true;

        /// <summary>
        /// Keen's EarthLike height distribution, 33 quantile control points,
        /// measured from the shipped front.png (2048^2, 16-bit) by
        /// tools/Heights.cs. Entry k is the normalised height below which k/32
        /// of that world lies. It is bottom-heavy, which is what a world you can
        /// walk across looks like.
        /// </summary>
        public static readonly double[] DonorProfile = {
            0.0000, 0.1022, 0.1204, 0.1403, 0.1603, 0.1809, 0.1921, 0.2001,
            0.2063, 0.2125, 0.2180, 0.2250, 0.2328, 0.2418, 0.2514, 0.2617,
            0.2735, 0.2862, 0.2996, 0.3125, 0.3272, 0.3437, 0.3614, 0.3803,
            0.4004, 0.4203, 0.4407, 0.4643, 0.4949, 0.5352, 0.5856, 0.6480,
            0.9527 };

        // Our own sampled heights, sorted: the CDF the map reads from.
        double[] m_cdf;

        void BuildShape(List<double> samples)
        {
            m_cdf = null;
            if (!ShapeToDonor || samples.Count < 64) return;
            var a = samples.ToArray();
            Array.Sort(a);
            m_cdf = a;
        }

        /// <summary>
        /// Where a raw height lands once the world has been shaped. Monotone, so
        /// nothing is reordered and no feature is lost; only the spacing between
        /// heights changes.
        /// </summary>
        double Shape(double h)
        {
            var cdf = m_cdf;
            if (cdf == null) return (h - m_lo) / (m_hi - m_lo);

            // Our quantile for this height: a binary search in the sorted sample.
            int lo = 0, hi = cdf.Length;
            while (lo < hi) { int m = (lo + hi) >> 1; if (cdf[m] < h) lo = m + 1; else hi = m; }
            double q = (double)lo / (cdf.Length - 1);
            if (q < 0) q = 0; else if (q > 1) q = 1;

            // The donor's height at that quantile, interpolated between points.
            double t = q * (DonorProfile.Length - 1);
            int i = (int)t;
            if (i >= DonorProfile.Length - 1) return DonorProfile[DonorProfile.Length - 1];
            double f = t - i;
            return DonorProfile[i] * (1.0 - f) + DonorProfile[i + 1] * f;
        }

        /// <summary>
        /// The height the game's heightmap holds in direction d, 0..1 -- exactly
        /// what Face() quantises, before the quantising. For readers that want
        /// the ground at a few thousand points rather than a whole face (the
        /// galaxy map's globe). CalibrateRange must have run, as for Face().
        /// </summary>
        public double ShapedHeightAt(V3 d)
        {
            double q = Shape(HeightAt(d));
            return q < 0 ? 0 : q > 1 ? 1 : q;
        }

        public ushort[] Face(int face, int resolution)
        {
            var outp = new ushort[resolution * resolution];
            double inv = 1.0 / (resolution - 1);
            for (int y = 0; y < resolution; y++)
                for (int x = 0; x < resolution; x++)
                {
                    V3 d = Cube.Direction(face, x * inv, y * inv);
                    double q = Shape(HeightAt(d)) * 65535.0;
                    if (q < 0) q = 0; else if (q > 65535.0) q = 65535.0;
                    outp[y * resolution + x] = (ushort)q;
                }
            return outp;
        }
    }
}
