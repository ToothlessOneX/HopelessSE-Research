using System;
using System.Collections.Generic;
using System.Text;

namespace HopelessBiosphere.Animals
{
    /// <summary>
    /// A pack: who is in it, whose den it is, and what it caught lately.
    ///
    /// The engine supports this directly, which is why it is worth doing
    /// properly rather than faking with proximity. MEASURED:
    /// MyAIComponent.SpawnNewBotGroup takes a List of AgentGroupData, and
    /// AgentGroupData is (MyAgentDefinition, int count) - so a pack spawns
    /// in ONE call as a mixed group, each member from its own cloned
    /// definition, and the call hands back the ids to bind them to. There is
    /// also MyAgentDefinition.JoinSpawnerFaction and a FactionTag, so a pack
    /// can be a faction as far as the game is concerned.
    /// </summary>
    public sealed class Pack
    {
        public int Id;
        public readonly List<Animal> Members = new List<Animal>();

        /// <summary>Where the pups are. Packs defend it and return to it.</summary>
        public double DenX, DenY, DenZ;

        /// <summary>Food brought back and not yet eaten.</summary>
        public double Larder;

        /// <summary>Kills made together, for the record and for trust.</summary>
        public int JointKills;

        /// <summary>Members lost. A pack that keeps dying loses cohesion.</summary>
        public int Losses;

        public int Count { get { return Members.Count; } }

        public Animal Alpha()
        {
            // The alpha is whichever adult has raised the most and is in the
            // best condition - earned, not assigned. A pack whose alpha dies
            // promotes rather than collapsing.
            Animal best = null;
            double bestScore = -1.0;
            for (int i = 0; i < Members.Count; i++)
            {
                var w = Members[i];
                if (w == null || !w.Alive) continue;
                if (w.Stage != Stage.Adult && w.Stage != Stage.Elder) continue;
                double score = w.Offspring + w.Vigour() + w.Mind.PackTrust;
                if (score > bestScore) { bestScore = score; best = w; }
            }
            return best;
        }

        /// <summary>
        /// How well this pack holds together, 0 to 1.
        ///
        /// The average member's trust, pulled down by losses. This is what
        /// decides whether the pack hunts as one animal or as several, and
        /// it is the thing the Sociability gene is actually buying.
        /// </summary>
        public double Cohesion()
        {
            int n = 0; double sum = 0.0;
            for (int i = 0; i < Members.Count; i++)
            {
                var w = Members[i];
                if (w == null || !w.Alive) continue;
                sum += w.Mind.PackTrust * w.Gene.Get("Sociability");
                n++;
            }
            if (n == 0) return 0.0;

            double trust = sum / n;
            double grief = 1.0 / (1.0 + Losses * 0.25);
            return trust * grief;
        }

        /// <summary>
        /// What this pack can bring down together.
        ///
        /// SUPERLINEAR in the number of hunters, scaled by cohesion. That is
        /// the entire argument for packs existing: four wolves that cooperate
        /// must be worth more than four wolves that happen to be nearby, or
        /// Sociability is a gene with no payoff and selection will delete it.
        ///
        /// The exponent is modest - a pack of four hunts like about five and
        /// a half at full cohesion - because the bonus has to be worth having
        /// without making a big pack unstoppable.
        /// </summary>
        public double HuntingPower()
        {
            double solo = 0.0;
            int hunters = 0;
            for (int i = 0; i < Members.Count; i++)
            {
                var w = Members[i];
                if (w == null || !w.Alive) continue;
                if (w.Stage == Stage.Pup) continue;   // pups do not hunt
                solo += w.Gene.Get("Damage") * w.Vigour();
                hunters++;
            }
            if (hunters == 0) return 0.0;

            double teamwork = 1.0 + 0.35 * Cohesion() * Math.Sqrt(Math.Max(0, hunters - 1));
            return solo * teamwork;
        }

        /// <summary>
        /// Share a kill out. Pups and the hungriest first.
        ///
        /// Feeding pups before adults is not sentiment - it is what makes a
        /// pack a reproductive strategy rather than a crowd. A pack that
        /// ate its own food and let the litter starve would have the same
        /// fitness as a loner, and the Sociability gene would again buy
        /// nothing.
        /// </summary>
        public void ShareOut(double meal, bool byHunting)
        {
            if (meal <= 0.0) return;
            Larder += meal;

            // Pups first.
            for (int pass = 0; pass < 2 && Larder > 0.0; pass++)
            {
                for (int i = 0; i < Members.Count && Larder > 0.0; i++)
                {
                    var w = Members[i];
                    if (w == null || !w.Alive) continue;
                    bool isPup = w.Stage == Stage.Pup;
                    if (pass == 0 && !isPup) continue;
                    if (pass == 1 && isPup) continue;

                    // Offer the whole larder, not just what the animal is
                    // hungry for - it can eat ahead into its reserve.
                    double used = Lifecycle.Eat(w, Larder, byHunting && !isPup, true);
                    Larder -= used;
                }
            }

            if (byHunting) JointKills++;
        }

        /// <summary>
        /// Is this animal ALLOWED to breed, as opposed to merely able?
        ///
        /// REAL BEHAVIOUR, and it changes the whole shape of the model:
        /// "almost always, only the male and female alphas of the pack will
        /// mate" (Western Wildlife Outreach). An earlier version of this
        /// simulation let every fed adult breed, which roughly doubled the
        /// birth rate and - worse - made Sociability pointless, because a
        /// subordinate got nothing from the pack it could not get alone.
        ///
        /// With breeding restricted to the alpha pair, most of the pack
        /// never reproduces directly at all. Their entire genetic return is
        /// through their relatives, which is what makes Kin.Reproductive the
        /// real fitness function and gives helping behaviour something to be
        /// selected for. The biology and the mechanism agree.
        /// </summary>
        public bool MayBreed(Animal w)
        {
            if (w == null || !w.CanBreed()) return false;

            var alpha = Alpha();
            if (alpha == null) return false;
            if (w == alpha) return true;

            // The alpha's mate: the next best breeding-age adult. One pair,
            // and only one.
            return w == Consort(alpha);
        }

        /// <summary>
        /// The alpha's partner - the best other breeding-age adult. Picked
        /// the same way the alpha is, so a pack that loses one promotes the
        /// next rather than stopping.
        /// </summary>
        public Animal Consort(Animal alpha)
        {
            Animal best = null; double bestScore = -1.0;
            for (int i = 0; i < Members.Count; i++)
            {
                var w = Members[i];
                if (w == null || !w.Alive || w == alpha) continue;
                if (w.Age < w.Lifespan * w.Gene.Species.BreedingShare) continue;
                double score = w.Offspring + w.Vigour() + w.Mind.PackTrust;
                if (score > bestScore) { bestScore = score; best = w; }
            }
            return best;
        }

        /// <summary>
        /// Meat left on the carcass goes off, at a rate rather than a cap.
        ///
        /// IT USED TO BE A CAP - anything over two units was discarded the
        /// moment a kill was shared out - and that made the whole simulation
        /// depend on the step size. A carcass yields twice what the pack
        /// needs for a feeding cycle, so with small steps the pack had not
        /// yet got hungry enough to absorb it and the surplus was binned;
        /// with large steps it was eaten. Stepping finely therefore STARVED
        /// the pack and stepping coarsely fed it, and the two paths came out
        /// 65% apart, which is exactly the disagreement the offline design
        /// cannot tolerate.
        ///
        /// Spoiling over time instead leaves the food there to be eaten as
        /// hunger arrives, so the outcome stops depending on how often the
        /// simulation happens to be looking.
        /// </summary>
        public void SpoilLarder(double dt)
        {
            if (Larder <= 0.0 || dt <= 0.0 || Members.Count == 0) return;

            var sp = Members[0].Gene.Species;
            double half = 2.0 * sp.FeedingCycleSeconds;   // half gone per two cycles
            Larder *= Math.Pow(0.5, dt / half);
            if (Larder < 0.001) Larder = 0.0;
        }

        public void Forget(Animal dead, bool toPlayer)
        {
            if (dead == null) return;
            Losses++;
            for (int i = 0; i < Members.Count; i++)
            {
                var w = Members[i];
                if (w == null || !w.Alive || w == dead) continue;
                w.Mind.SawPackmateDie(toPlayer);
            }
            Members.Remove(dead);
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append("pack ").Append(Id).Append(": ").Append(Count).Append(" members");
            int pups = 0, adults = 0;
            for (int i = 0; i < Members.Count; i++)
            {
                var w = Members[i];
                if (w == null || !w.Alive) continue;
                if (w.Stage == Stage.Pup) pups++;
                else if (w.Stage == Stage.Adult || w.Stage == Stage.Elder) adults++;
            }
            sb.Append(" (").Append(adults).Append(" grown, ").Append(pups).Append(" pups)");
            sb.Append(", cohesion ").Append(Cohesion().ToString("F2"));
            sb.Append(", power ").Append(HuntingPower().ToString("F0"));
            sb.Append(", joint kills ").Append(JointKills);
            sb.Append(", losses ").Append(Losses);
            return sb.ToString();
        }
    }

    /// <summary>
    /// Fitness as REPRODUCTION, which is what fitness actually is.
    ///
    /// The earlier design scored a life on how well it performed and then a
    /// bookkeeping step turned performance into offspring. With a lifecycle
    /// there is no need for the middle step: an animal's fitness is the
    /// number of its pups that reached juvenile, plus a share of its
    /// relatives' - and that share is what makes helping the pack worth
    /// doing even for a wolf that never breeds itself.
    ///
    /// Hamilton's rule, in the only form a game needs it: help your kin and
    /// some of your genes get through anyway.
    /// </summary>
    public static class Kin
    {
        /// <summary>
        /// How much of a packmate's success counts as yours. Siblings share
        /// about half their genes, so half is the honest ceiling; packs are
        /// not all siblings, so this is lower.
        /// </summary>
        public const double Relatedness = 0.25;

        public static double Reproductive(Animal w, Pack pack)
        {
            if (w == null) return 0.0;

            double own = w.Offspring;
            double kin = 0.0;

            if (pack != null)
            {
                for (int i = 0; i < pack.Members.Count; i++)
                {
                    var other = pack.Members[i];
                    if (other == null || other == w) continue;
                    kin += other.Offspring;
                }
            }

            return own + Relatedness * kin;
        }
    }
}
