using System;

namespace HopelessBiosphere.Animals
{
    /// <summary>
    /// A deterministic random source.
    ///
    /// Deterministic on purpose. An evolution run that cannot be replayed
    /// cannot be debugged: "the wolves went strange on my save" is only ever
    /// actionable if the same seed reproduces it. Saved with the world.
    /// </summary>
    public sealed class Rng
    {
        private ulong _s;

        public Rng(ulong seed) { _s = seed == 0UL ? 0x9E3779B97F4A7C15UL : seed; }

        public ulong State { get { return _s; } }

        public ulong NextBits()
        {
            // splitmix64. Small, fast, and good enough that a drift in the
            // population is the selection and not the generator.
            _s += 0x9E3779B97F4A7C15UL;
            ulong z = _s;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>Uniform in [0,1).</summary>
        public double NextDouble()
        {
            return (NextBits() >> 11) * (1.0 / 9007199254740992.0);
        }

        public int NextInt(int maxExclusive)
        {
            if (maxExclusive <= 0) return 0;
            return (int)(NextBits() % (ulong)maxExclusive);
        }

        /// <summary>
        /// Standard normal, Box-Muller. Mutation wants a bell: most children
        /// near their parents, a few far off. Uniform mutation makes every
        /// step equally likely and the population wanders instead of drifting.
        /// </summary>
        public double NextGaussian()
        {
            double u1 = NextDouble();
            double u2 = NextDouble();
            if (u1 < 1e-12) u1 = 1e-12;
            return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
        }
    }

    /// <summary>How one generation becomes the next.</summary>
    public static class Breeding
    {
        /// <summary>
        /// Mutate in place. Each gene moves by its own kind's rule, and
        /// nothing ever leaves its range.
        /// </summary>
        public static void Mutate(Genome g, Rng rng, double rate)
        {
            if (g == null || rng == null) return;
            if (rate < 0.0) rate = 0.0;

            for (int i = 0; i < g.V.Length; i++)
            {
                var gene = g.Species.Table[i];

                // Morph never mutates here. It is not a gene you roll for -
                // see Speciation, which only lets the shape move once the
                // rest of the animal has already changed.
                if (string.Equals(gene.Name, "Morph", StringComparison.Ordinal)) continue;

                switch (gene.Kind)
                {
                    case GeneKind.Continuous:
                        if (rng.NextDouble() < rate)
                            g.V[i] = g.Species.Clamp(i, g.V[i] + rng.NextGaussian() * gene.Step);
                        break;

                    case GeneKind.Cells:
                        // One cell at a time. A jump of two cells is a
                        // different animal, not a mutation, and the 0.2m
                        // grain means one step is already a real change.
                        if (rng.NextDouble() < rate * gene.Step)
                            g.V[i] = g.Species.Clamp(i, g.V[i] + (rng.NextDouble() < 0.5 ? -1.0 : 1.0));
                        break;

                    case GeneKind.Switch:
                        // Step IS the probability here, and it is not scaled
                        // by rate: flipping to hunting grids is a rare event
                        // whatever the dial says, because it changes what the
                        // animal IS.
                        if (rng.NextDouble() < gene.Step)
                            g.V[i] = g.V[i] >= 0.5 ? 0.0 : 1.0;
                        break;

                    case GeneKind.Choice:
                        if (rng.NextDouble() < gene.Step)
                        {
                            int span = (int)(gene.Max - gene.Min) + 1;
                            g.V[i] = g.Species.Clamp(i, gene.Min + rng.NextInt(span));
                        }
                        break;
                }
            }
        }

        /// <summary>
        /// One child from two parents, gene by gene.
        ///
        /// Continuous genes blend, which keeps a population coherent instead
        /// of splitting into two camps on every gene. Discrete genes CANNOT
        /// blend - there is no mesh halfway between two models and no
        /// behaviour tree halfway between two trees - so they are inherited
        /// whole from one parent or the other.
        /// </summary>
        public static Genome Breed(Genome a, Genome b, Rng rng)
        {
            if (a == null) return b == null ? null : b.Clone();
            if (b == null) return a.Clone();

            // A wolf and a deer do not have a child. The design said so from
            // the start; the CODE said so only as long as no planet held two
            // species at once, and then it walked off the end of the shorter
            // gene table instead. A refusal has to be written down to be a
            // refusal.
            if (!ReferenceEquals(a.Species, b.Species)) return a.Clone();

            var child = a.Clone();
            for (int i = 0; i < child.V.Length; i++)
            {
                var gene = child.Species.Table[i];
                if (gene.Kind == GeneKind.Continuous)
                {
                    // MIDPARENT PLUS SEGREGATION, not a blend.
                    //
                    // The old rule drew a point between the two parents.
                    // That is Darwin's blending inheritance, and it has the
                    // defect Mendel fixed: a child can never be outside its
                    // parents' range, so a population can only ever
                    // approach its best founder and never pass it. Every
                    // gain then has to come from mutation, which made the
                    // mutation step carry the whole of evolution and made
                    // selection almost ornamental.
                    //
                    // Real polygenic inheritance is particulate: full sibs
                    // differ, and some of them fall outside both parents -
                    // transgressive segregation, which is how breeders get
                    // lines better than anything they started with. The
                    // child sits at the midparent with a spread set by how
                    // far apart the parents were.
                    //
                    // Measured consequence: with the blend, the farm-fox
                    // protocol produced no tame animal until generation
                    // twenty-one and then the entire population within
                    // four. With segregation it produces exceptional
                    // animals early and approaches slowly, which is what
                    // was actually observed.
                    double mid = 0.5 * (a.V[i] + b.V[i]);
                    double apart = Math.Abs(a.V[i] - b.V[i]);
                    child.V[i] = child.Species.Clamp(i, mid + rng.NextGaussian() * apart * 0.4);
                }
                else
                {
                    child.V[i] = rng.NextDouble() < 0.5 ? a.V[i] : b.V[i];
                }
            }

            child.Lineage = a.Lineage;
            child.Generation = Math.Max(a.Generation, b.Generation) + 1;
            return child;
        }
    }
}
