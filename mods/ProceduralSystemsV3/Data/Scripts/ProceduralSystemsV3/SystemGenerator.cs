using System;
using System.Collections.Generic;
using VRageMath;

namespace ProceduralSystemsV3
{
    /// <summary>Deterministically creates one system layout from a seed and catalog.</summary>
    internal static class SystemGenerator
    {
        private const int PrimaryPlanetCount = 13;
        private const double FirstOrbitMetres = 1400000.0;
        private const double OrbitStepMetres = 850000.0;
        private const float MinimumDiameterMetres = 60000f;
        private const float MaximumDiameterMetres = 120000f;

        public static SystemLayout Generate(int seed, List<PlanetCatalogue.Entry> catalogue)
        {
            if (catalogue == null || catalogue.Count == 0)
                throw new InvalidOperationException("No eligible Workshop planet definitions are loaded. Add a planet mod to the world's mod list.");

            var rng = new StableRandom(seed);
            var layout = new SystemLayout { Seed = seed };
            var moonTypes = new List<PlanetCatalogue.Entry>();
            foreach (var entry in catalogue) if (entry.IsMoonLike) moonTypes.Add(entry);

            for (int i = 0; i < PrimaryPlanetCount; i++)
            {
                PlanetCatalogue.Entry type = catalogue[rng.Next(catalogue.Count)];
                float diameter = rng.NextFloat(MinimumDiameterMetres, MaximumDiameterMetres);
                double radius = FirstOrbitMetres + i * OrbitStepMetres;
                double angle = i * 2.39996322972865332 + rng.NextFloat(-0.12f, 0.12f);
                double inclination = rng.NextFloat(-0.08f, 0.08f);

                var body = new BodySpec
                {
                    Name = "V3 Planet " + (i + 1).ToString("00"),
                    GeneratorSubtype = type.Subtype,
                    X = radius * Math.Cos(angle) * Math.Cos(inclination),
                    Y = radius * Math.Sin(inclination),
                    Z = radius * Math.Sin(angle) * Math.Cos(inclination),
                    DiameterMetres = diameter,
                    HillMax = type.HillMax,
                    VoxelSeed = rng.NextInt(),
                    ParentIndex = -1
                };
                layout.Bodies.Add(body);

                // A first, conservative moon pass. A moon is only drawn from a
                // loaded low-gravity airless generator and uses its own seed.
                if (moonTypes.Count > 0 && diameter >= 75000f && rng.NextFloat() < 0.35f)
                {
                    PlanetCatalogue.Entry moonType = moonTypes[rng.Next(moonTypes.Count)];
                    float moonDiameter = diameter * rng.NextFloat(0.28f, 0.42f);
                    double moonDistance = diameter * 0.5 + moonDiameter * 0.5 + 45000.0;
                    double moonAngle = angle + rng.NextFloat(0.7f, 2.2f);
                    double moonTilt = rng.NextFloat(-0.2f, 0.2f);
                    layout.Bodies.Add(new BodySpec
                    {
                        Name = "V3 Moon " + (i + 1).ToString("00"),
                        GeneratorSubtype = moonType.Subtype,
                        X = body.X + moonDistance * Math.Cos(moonAngle),
                        Y = body.Y + moonDistance * Math.Sin(moonTilt),
                        Z = body.Z + moonDistance * Math.Sin(moonAngle),
                        DiameterMetres = moonDiameter,
                        HillMax = moonType.HillMax,
                        VoxelSeed = rng.NextInt(),
                        ParentIndex = layout.Bodies.Count - 1
                    });
                }
            }

            return layout;
        }
    }

    /// <summary>Small PRNG with an explicit algorithm, independent of runtime version.</summary>
    internal sealed class StableRandom
    {
        private uint _state;

        public StableRandom(int seed)
        {
            _state = unchecked((uint)seed) ^ 0x9E3779B9u;
            if (_state == 0) _state = 0xA341316Cu;
        }

        private uint NextUInt()
        {
            uint x = _state;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _state = x;
            return x;
        }

        public int Next(int maxExclusive)
        {
            if (maxExclusive <= 0) return 0;
            return (int)(NextUInt() % (uint)maxExclusive);
        }

        public int NextInt() { return unchecked((int)NextUInt()); }

        public float NextFloat() { return (float)(NextUInt() / 4294967296.0); }

        public float NextFloat(float min, float max)
        {
            double unit = NextUInt() / 4294967296.0;
            return (float)(min + (max - min) * unit);
        }
    }
}


