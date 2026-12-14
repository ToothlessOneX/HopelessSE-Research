using System;

namespace ProceduralSystems
{
    /// <summary>
    /// PCG32 (permuted congruential generator).
    ///
    /// Why not System.Random: its internal algorithm is an implementation
    /// detail. It has changed between .NET runtimes before, and there is no
    /// contract that it will produce the same sequence on every machine or in
    /// every future SE build. If planet placement depends on it, a seed that
    /// produced one system today can produce a different one after a game
    /// update -- which silently moves planets out from under an existing save.
    ///
    /// PCG32 is ~30 lines, fully specified, and produces identical output
    /// everywhere forever. It costs nothing to own this.
    ///
    /// All arithmetic is unchecked and unsigned; overflow is part of the
    /// algorithm, not a bug.
    /// </summary>
    public sealed class DeterministicRandom
    {
        private const ulong Multiplier = 6364136223846793005UL;
        private ulong _state;
        private readonly ulong _increment;

        public DeterministicRandom(int seed, ulong stream = 1UL)
        {
            // Stream must be odd. Different streams from the same seed give
            // independent sequences -- useful for generating orbits and names
            // from the same world seed without them correlating.
            _increment = (stream << 1) | 1UL;
            _state = 0UL;
            NextUInt();
            _state += (ulong)(uint)seed;
            NextUInt();
        }

        public uint NextUInt()
        {
            unchecked
            {
                ulong old = _state;
                _state = old * Multiplier + _increment;
                uint xorshifted = (uint)(((old >> 18) ^ old) >> 27);
                int rot = (int)(old >> 59);
                return (xorshifted >> rot) | (xorshifted << ((-rot) & 31));
            }
        }

        /// <summary>Uniform in [0, max). Rejection-sampled: no modulo bias.</summary>
        public int NextInt(int max)
        {
            if (max <= 0) return 0;
            uint bound = (uint)max;
            uint threshold = (uint)((0x100000000UL - bound) % bound);
            while (true)
            {
                uint r = NextUInt();
                if (r >= threshold) return (int)(r % bound);
            }
        }

        /// <summary>Uniform in [min, max).</summary>
        public int NextInt(int min, int max)
        {
            if (max <= min) return min;
            return min + NextInt(max - min);
        }

        /// <summary>
        /// Uniform in [0, 1). Uses 24 bits into a float rather than a double
        /// division, so the result is exactly representable and identical
        /// regardless of the host FPU mode.
        /// </summary>
        public float NextFloat()
        {
            return (NextUInt() >> 8) * (1.0f / 16777216.0f);
        }

        public float NextFloat(float min, float max)
        {
            return min + NextFloat() * (max - min);
        }

        public bool NextBool()
        {
            return (NextUInt() & 1U) != 0U;
        }
    }
}
