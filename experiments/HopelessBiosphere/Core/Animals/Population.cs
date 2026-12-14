using System;
using System.Collections.Generic;
using System.Text;

namespace HopelessBiosphere.Animals
{
    /// <summary>One lineage's running state.</summary>
    public sealed class Lineage
    {
        public int Id;
        public string Name = "";

        /// <summary>Which animal this lineage is. Wolves and deer both have them.</summary>
        public Species Species;

        /// <summary>The breeding pool: genomes with the fitness they earned.</summary>
        public readonly List<Genome> Pool = new List<Genome>();
        public readonly List<double> Score = new List<double>();

        /// <summary>Generations completed.</summary>
        public int Generation;

        /// <summary>Lives recorded since the last generation turned over.</summary>
        public int LivesThisGeneration;

        /// <summary>Spawn slots this lineage won last time slots were shared.</summary>
        public int Slots;

        public double BestScore;
        public double MeanScore;

        /// <summary>
        /// True while the pool still holds the synthetic founder entry.
        ///
        /// The founder is seeded with a made-up score so the lineage has
        /// something to breed from on life one. The first simulation run
        /// showed what happens if it is then left alone: its invented 0.5
        /// outranked every real animal, so it stayed at the top of the pool
        /// for 250 generations, kept being picked as a parent, and the
        /// lineage's reported divergence read 0.0% while the two lineages
        /// had in fact separated by 18%. An immortal unmutated ancestor is
        /// not a population.
        /// </summary>
        public bool HasFounder = true;
    }

    /// <summary>
    /// The population, and the third pressure.
    ///
    /// MEASURED: MyAIComponent exposes CanSpawnMoreBots and
    /// GetAvailableUncontrolledBotsCount, so the game already caps how many
    /// bots may exist. That cap is a finite resource, and handing it out by
    /// how well each lineage did IS the competition - no extra mechanism
    /// needed, and no way for a losing lineage to be exterminated outright,
    /// because a lineage with no slots can never earn any again.
    /// </summary>
    public sealed class Population
    {
        /// <summary>Lives a lineage must record before a generation turns.</summary>
        public int GenerationSize = 12;

        /// <summary>How much of the pool survives to breed.</summary>
        public double SurvivorShare = 0.4;

        /// <summary>Chance a given continuous gene mutates in a birth.</summary>
        public double MutationRate = 0.25;

        /// <summary>No lineage is ever starved completely - see Share.</summary>
        public int MinimumSlots = 1;

        public readonly List<Lineage> Lineages = new List<Lineage>();
        public readonly Rng Random;

        public Population(ulong seed)
        {
            Random = new Rng(seed);
        }

        public Lineage Found(Species species, int id, string name)
        {
            var l = new Lineage { Id = id, Name = name ?? "", Species = species };
            l.Pool.Add(Genome.Ancestral(species, id));
            l.Score.Add(0.5);
            l.HasFounder = true;
            Lineages.Add(l);
            return l;
        }

        /// <summary>
        /// The next animal a lineage should send out: a child of two of its
        /// better ancestors, mutated, and given a new shape only if the
        /// genome has earned one.
        /// </summary>
        public Genome NextIndividual(Lineage l)
        {
            if (l == null || l.Pool.Count == 0) return null;

            Genome a = PickWeighted(l);
            Genome b = PickWeighted(l);
            var child = Breeding.Breed(a, b, Random);

            Breeding.Mutate(child, Random, MutationRate);
            Speciation.Advance(child);

            return child;
        }

        /// <summary>
        /// Record what became of one animal. When a lineage has seen enough
        /// lives, its generation turns over.
        /// </summary>
        public void Record(Lineage l, Genome g, LifeRecord r)
        {
            if (l == null || g == null) return;

            double score = Fitness.Score(g, r);
            l.Pool.Add(g);
            l.Score.Add(score);
            l.LivesThisGeneration++;

            if (l.LivesThisGeneration >= GenerationSize) Turn(l);
        }

        /// <summary>
        /// End a generation: keep the better share, drop the rest.
        ///
        /// Truncation rather than killing all but the best. Keeping one
        /// winner collapses the gene pool in a handful of generations and
        /// every wolf afterwards is a copy - no variation left for selection
        /// to act on, which looks exactly like evolution having stopped.
        /// </summary>
        public void Turn(Lineage l)
        {
            if (l == null || l.Pool.Count == 0) return;

            // Drop the synthetic founder as soon as there are real lives to
            // breed from. It did its job getting the lineage started.
            if (l.HasFounder && l.Pool.Count > 2)
            {
                l.Pool.RemoveAt(0);
                l.Score.RemoveAt(0);
                l.HasFounder = false;
            }

            var order = new int[l.Pool.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;

            // Insertion sort by score, descending. The pool is a dozen or so
            // entries; anything cleverer is harder to read for no gain.
            for (int i = 1; i < order.Length; i++)
            {
                int key = order[i];
                int j = i - 1;
                while (j >= 0 && l.Score[order[j]] < l.Score[key])
                {
                    order[j + 1] = order[j];
                    j--;
                }
                order[j + 1] = key;
            }

            int keep = (int)Math.Ceiling(l.Pool.Count * SurvivorShare);
            if (keep < 2) keep = 2;
            if (keep > l.Pool.Count) keep = l.Pool.Count;

            var pool = new List<Genome>(keep);
            var score = new List<double>(keep);
            double sum = 0.0;
            for (int i = 0; i < keep; i++)
            {
                pool.Add(l.Pool[order[i]]);
                score.Add(l.Score[order[i]]);
                sum += l.Score[order[i]];
            }

            l.BestScore = score.Count > 0 ? score[0] : 0.0;
            l.MeanScore = score.Count > 0 ? sum / score.Count : 0.0;

            l.Pool.Clear(); l.Pool.AddRange(pool);
            l.Score.Clear(); l.Score.AddRange(score);

            l.Generation++;
            l.LivesThisGeneration = 0;
        }

        /// <summary>
        /// Hand out a capped number of spawn slots between the lineages, by
        /// how well each is doing. Every lineage keeps at least
        /// MinimumSlots, so losing is a disadvantage and not extinction.
        /// </summary>
        public void Share(int totalSlots)
        {
            if (Lineages.Count == 0) return;
            if (totalSlots < 0) totalSlots = 0;

            int floor = MinimumSlots * Lineages.Count;
            if (totalSlots <= floor)
            {
                // Not enough to go round: split as evenly as possible and
                // give any remainder to the best lineage.
                int each = totalSlots / Lineages.Count;
                int extra = totalSlots - each * Lineages.Count;
                int best = BestLineageIndex();
                for (int i = 0; i < Lineages.Count; i++)
                    Lineages[i].Slots = each + (i == best ? extra : 0);
                return;
            }

            double sum = 0.0;
            for (int i = 0; i < Lineages.Count; i++)
                sum += Math.Max(0.01, Lineages[i].MeanScore);

            int spare = totalSlots - floor;
            int handed = 0;
            for (int i = 0; i < Lineages.Count; i++)
            {
                double share = Math.Max(0.01, Lineages[i].MeanScore) / sum;
                int extra = (int)Math.Floor(spare * share);
                Lineages[i].Slots = MinimumSlots + extra;
                handed += extra;
            }

            // Rounding leftovers to the best lineage, so the total is exact.
            int rem = spare - handed;
            if (rem > 0) Lineages[BestLineageIndex()].Slots += rem;
        }

        private int BestLineageIndex()
        {
            int best = 0;
            for (int i = 1; i < Lineages.Count; i++)
                if (Lineages[i].MeanScore > Lineages[best].MeanScore) best = i;
            return best;
        }

        private Genome PickWeighted(Lineage l)
        {
            double sum = 0.0;
            for (int i = 0; i < l.Score.Count; i++) sum += Math.Max(0.01, l.Score[i]);

            double roll = Random.NextDouble() * sum;
            for (int i = 0; i < l.Pool.Count; i++)
            {
                roll -= Math.Max(0.01, l.Score[i]);
                if (roll <= 0.0) return l.Pool[i];
            }
            return l.Pool[l.Pool.Count - 1];
        }

        /// <summary>
        /// How far two lineages have drifted apart, 0 to 1. This is the
        /// number that says whether anything interesting is happening: two
        /// lineages under different pressure should separate, and if they do
        /// not, the pressures are not actually different.
        /// </summary>
        public static double Separation(Lineage a, Lineage b)
        {
            if (a == null || b == null) return 0.0;
            if (a.Pool.Count == 0 || b.Pool.Count == 0) return 0.0;

            // Two species cannot be compared gene by gene - index 3 is a
            // different trait in each - so separation between them is
            // meaningless rather than large, and says so.
            var sp = a.Pool[0].Species;
            if (b.Pool[0].Species != sp) return 0.0;

            double sum = 0.0; int counted = 0;
            for (int gi = 0; gi < sp.Count; gi++)
            {
                var gene = sp.Table[gi];
                double span = gene.Max - gene.Min;
                if (span <= 0.0) continue;

                sum += Math.Abs(Mean(a, gi) - Mean(b, gi)) / span;
                counted++;
            }
            return counted == 0 ? 0.0 : sum / counted;
        }

        public static double Mean(Lineage l, int gene)
        {
            if (l == null || l.Pool.Count == 0) return 0.0;
            double sum = 0.0;
            for (int i = 0; i < l.Pool.Count; i++) sum += l.Pool[i].V[gene];
            return sum / l.Pool.Count;
        }

        public string Report()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < Lineages.Count; i++)
            {
                var l = Lineages[i];
                sb.Append(l.Name).Append(": gen ").Append(l.Generation);
                sb.Append(", pool ").Append(l.Pool.Count);
                sb.Append(", slots ").Append(l.Slots);
                sb.Append(", mean fitness ").Append(l.MeanScore.ToString("F3"));
                if (l.Pool.Count > 0)
                {
                    sb.Append(", divergence ")
                      .Append((l.Pool[0].Divergence() * 100.0).ToString("F1")).Append("%");
                    sb.Append(", morph #").Append(l.Pool[0].Get("Morph").ToString("F0"));
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}
