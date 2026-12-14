using System;
using System.Text;

namespace HopelessBiosphere.Animals
{
    /// <summary>One animal's inheritance.</summary>
    public sealed class Genome
    {
        public readonly double[] V;

        /// <summary>
        /// Which animal this is. The genome cannot be read without it - the
        /// gene at index 3 means different things to a wolf and a deer, and
        /// a species-less genome is a row of numbers with no units.
        /// </summary>
        public readonly Species Species;

        /// <summary>Which lineage this belongs to. Lineages can diverge.</summary>
        public int Lineage;

        /// <summary>How many ancestors back to the founder.</summary>
        public int Generation;

        private Genome(Species species, double[] v) { Species = species; V = v; }

        /// <summary>A saved genome back (WildPacks.Load): the values as they were written.</summary>
        public static Genome Restore(Species species, double[] v, int lineage, int generation)
        {
            if (v == null || v.Length != species.Count) return null;
            return new Genome(species, (double[])v.Clone()) { Lineage = lineage, Generation = generation };
        }

        public static Genome Ancestral(Species species, int lineage)
        {
            var v = new double[species.Count];
            for (int i = 0; i < v.Length; i++) v[i] = species.Table[i].Ancestral;
            return new Genome(species, v) { Lineage = lineage, Generation = 0 };
        }

        /// <summary>
        /// A founder: the ancestral genome plus the variation a real
        /// population carries.
        ///
        /// Ancestral() gives every animal identical genes, which was
        /// harmless until selection had to act on them. A population of
        /// clones cannot be selected: every individual moves in lockstep,
        /// no tail ever runs ahead of the mean, and a trait that should
        /// show exceptional animals early instead shows none at all and
        /// then everyone at once.
        ///
        /// That is exactly how the farm-fox experiment came out wrong in
        /// this model before founders had any spread - no tame animal
        /// until generation twenty-one, then the whole population inside
        /// four more. Standing variation is not a detail of the founding
        /// population; it is the material selection works on.
        ///
        /// spread is in units of each gene's own range, so one number
        /// covers a gene table whose entries measure metres, kilograms and
        /// probabilities.
        /// </summary>
        public static Genome Founder(Species species, int lineage, Rng rng, double spread)
        {
            var g = Ancestral(species, lineage);
            if (rng == null || spread <= 0.0) return g;
            for (int i = 0; i < g.V.Length; i++)
            {
                var gene = species.Table[i];
                if (gene.Kind != GeneKind.Continuous) continue;
                double range = gene.Max - gene.Min;
                g.V[i] = species.Clamp(i, g.V[i] + rng.NextGaussian() * spread * range);
            }
            return g;
        }

        public Genome Clone()
        {
            var v = new double[V.Length];
            Array.Copy(V, v, V.Length);
            return new Genome(Species, v) { Lineage = Lineage, Generation = Generation };
        }

        /// <summary>
        /// A gene by name, or 0 if this species has no such gene. Returning
        /// 0 rather than throwing is deliberate: a deer has no HuntsGrids
        /// and code that asks should read "no" rather than crash.
        /// </summary>
        public double Get(string name)
        {
            int i = Species.IndexOf(name);
            return i < 0 ? 0.0 : V[i];
        }

        public bool Has(string name) { return Species.Has(name); }

        /// <summary>
        /// Set a gene by name, clamped to its own range. Silently ignores a
        /// gene this species does not have, for the same reason Get returns
        /// zero: the two species share code and not a gene table.
        ///
        /// Clamping here rather than at the reader is what keeps a genome
        /// always valid. A value that has drifted out of range is not a
        /// smaller animal, it is an animal the engine will refuse.
        /// </summary>
        public void Set(string name, double value)
        {
            int i = Species.IndexOf(name);
            if (i < 0) return;
            V[i] = Species.Clamp(i, value);
        }

        /// <summary>
        /// How far this genome has travelled from the vanilla wolf, as a
        /// number between 0 and 1.
        ///
        /// Each gene contributes its own distance scaled by its OWN range, so
        /// a gene with a wide range does not drown out a narrow one. This is
        /// what Speciation reads to decide whether a new shape has been
        /// earned, and what the readout calls "divergence".
        /// </summary>
        public double Divergence()
        {
            double sum = 0.0;
            int counted = 0;

            for (int i = 0; i < V.Length; i++)
            {
                var g = Species.Table[i];

                // The shape itself is excluded. Including it would let a
                // morph step raise divergence and so unlock the next morph -
                // a ratchet that turns one lucky mutation into a cascade.
                if (string.Equals(g.Name, "Morph", StringComparison.Ordinal)) continue;

                double span = g.Max - g.Min;
                if (span <= 0.0) continue;

                sum += Math.Abs(V[i] - g.Ancestral) / span;
                counted++;
            }

            return counted == 0 ? 0.0 : sum / counted;
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append(Species.Name).Append(" lineage ").Append(Lineage);
            sb.Append(" gen ").Append(Generation);
            sb.Append(" divergence ").Append((Divergence() * 100.0).ToString("F1")).Append("%");
            for (int i = 0; i < V.Length; i++)
            {
                var g = Species.Table[i];
                sb.Append("\n  ").Append(g.Name.PadRight(14));
                if (g.Kind == GeneKind.Cells)
                    sb.Append(V[i].ToString("F0")).Append(" cells (")
                      .Append(Engine.CellsToMetres(V[i]).ToString("F2")).Append("m)");
                else if (g.Kind == GeneKind.Switch)
                    sb.Append(V[i] >= 0.5 ? "yes" : "no");
                else if (g.Kind == GeneKind.Choice)
                    sb.Append("#").Append(V[i].ToString("F0"));
                else
                    sb.Append(V[i].ToString("F2"));
            }
            return sb.ToString();
        }
    }
}
