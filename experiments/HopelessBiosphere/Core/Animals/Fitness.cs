using System;

namespace HopelessBiosphere.Animals
{
    /// <summary>What one animal's life came to. Written as it happens.</summary>
    public sealed class LifeRecord
    {
        public double SecondsLived;

        /// <summary>Did a player kill it?</summary>
        public bool KilledByPlayer;

        /// <summary>Did it fall, drown, or walk off something?</summary>
        public bool KilledByWorld;

        /// <summary>Damage it actually landed on a player.</summary>
        public double DamageDealt;

        /// <summary>
        /// The steepest ground it actually walked, in degrees. Compared
        /// against its own slope genes: carrying a tolerance it never uses
        /// is waste, and needing more than it has is why it died.
        /// </summary>
        public double SteepestWalked;

        /// <summary>How far it got from where it spawned.</summary>
        public double MetresTravelled;

        /// <summary>Did it ever reach a player at all?</summary>
        public bool ReachedAPlayer;

        /// <summary>
        /// The closest it ever got to a player, in metres, and the distance
        /// it started from.
        ///
        /// These exist because the first simulation run of this design said
        /// something useful and unwelcome. Against a player who kills from
        /// 300m, no achievable speed lets a wolf arrive, so arrival scored
        /// zero for every animal, speed became pure upkeep, and selection
        /// correctly made the wolves SLOWER and smaller. The population
        /// would have read in game as the wolves becoming pathetic.
        ///
        /// Arrival was a cliff. Selection needs a gradient: a wolf that got
        /// closer than its parent did better, even though both died.
        /// </summary>
        public double ClosestApproach;
        public double StartingDistance;
    }

    /// <summary>
    /// The three pressures, and how they combine.
    ///
    /// All three were asked for, and they are genuinely different forces:
    /// the player selects for whatever beats the player, the world selects
    /// for getting about a planet at all, and the spawn cap selects for
    /// whichever lineage uses its slots best. A design with only the first
    /// produces an arms race; only the second, a population that ignores
    /// you; only the third, drift. Together they pull in different
    /// directions, which is what stops the population collapsing onto one
    /// strategy.
    /// </summary>
    public static class Fitness
    {
        /// <summary>Longer than this and survival stops earning more.</summary>
        public const double LongLifeSeconds = 600.0;

        /// <summary>
        /// What surviving the player is worth.
        ///
        /// Dying to a player is not scored zero. A wolf that reached you,
        /// bit you, and then died did better than one that never found you,
        /// and scoring it zero would select for hiding - which looks like
        /// nothing happening.
        /// </summary>
        public static double AgainstPlayer(LifeRecord r)
        {
            if (r == null) return 0.0;

            double score = 0.0;

            // Getting CLOSER is the gradient, and it is most of the score.
            // A wolf that closed 80% of the distance and died outscores one
            // that closed 20%, which is what makes speed worth having even
            // where arriving is impossible.
            if (r.StartingDistance > 0.0)
            {
                double closed = 1.0 - (r.ClosestApproach / r.StartingDistance);
                score += 0.30 * Clamp01(closed);
            }

            // And arriving is still worth more than nearly arriving.
            if (r.ReachedAPlayer) score += 0.15;

            // Landing hits, with diminishing returns so one lucky long fight
            // does not fix a whole generation's average.
            score += 0.35 * (1.0 - Math.Exp(-r.DamageDealt / 60.0));

            // Walking away from the fight.
            if (!r.KilledByPlayer && r.ReachedAPlayer) score += 0.20;

            return Clamp01(score);
        }

        /// <summary>
        /// What surviving the planet is worth: time on its feet, ground
        /// covered, and not dying to the terrain.
        ///
        /// Both terms SATURATE rather than rising linearly to a clamp, and
        /// that is a correction the simulation forced. With a linear term,
        /// anything that bought survival bought a share of the single
        /// biggest reward right up to its own ceiling - so in a 6000-life
        /// run with almost no threat, mean Health walked all the way to 600
        /// and stayed there. Upkeep could not out-argue it, because the
        /// reward was worth more than the bill at every point.
        ///
        /// Saturating is also simply truer. A wolf that lived twenty minutes
        /// is not twice the animal that lived ten; it has already done
        /// everything a wolf does. Past the knee, more health is pure cost,
        /// which is what stops the gene pegging.
        /// </summary>
        public static double AgainstWorld(LifeRecord r)
        {
            if (r == null) return 0.0;

            // Knees at about 180s and 400m: most of the value is earned
            // early, and the tail is nearly flat.
            double life = Saturate(r.SecondsLived, 180.0);
            double roam = Saturate(r.MetresTravelled, 400.0);

            double score = 0.55 * life + 0.45 * roam;

            // Falling off the mountain is the planet winning.
            if (r.KilledByWorld) score *= 0.35;

            return Clamp01(score);
        }

        /// <summary>
        /// What it cost to be this animal.
        ///
        /// This is the part that stops every gene maximising. Without a
        /// price, selection drives damage, speed, mass and health all to
        /// their ceilings and the "evolution" is just a slider pushed right.
        /// A heavier, faster, tougher wolf must be harder to make - so it
        /// occupies more of the lineage's share of a capped population.
        /// </summary>
        public static double Upkeep(Genome g)
        {
            if (g == null) return 1.0;

            double mass   = Norm("Mass", g);
            double health = Norm("Health", g);
            double dmg    = Norm("Damage", g);
            double sprint = Norm("SprintSpeed", g);
            double scale  = Norm("BodyScale", g);

            // Weighted so no single gene dominates the bill. Norm returns 0
            // for a gene the species does not have, which is correct: a deer
            // is not billed for a weapon it never grew.
            double cost = 0.30 * mass + 0.25 * health + 0.20 * dmg
                        + 0.15 * sprint + 0.10 * scale;

            return Clamp01(cost);
        }

        /// <summary>
        /// How much of what it achieved its body costs it. At the cheapest
        /// possible animal this is 0 and it keeps everything; at the most
        /// expensive it keeps 45%.
        /// </summary>
        public const double UpkeepBite = 0.55;

        /// <summary>
        /// The whole judgement on one life.
        ///
        /// Upkeep SCALES the achievement rather than being subtracted from
        /// it. Both of the other arrangements were tried against the
        /// simulation and both failed:
        ///
        ///   Dividing by upkeep makes a cheap animal that achieves nothing
        ///   score near infinity, so the population shrinks to harmless.
        ///
        ///   Subtracting a flat 0.35 of upkeep was too weak to matter. In a
        ///   6000-life run with almost no threat, mean Health walked all the
        ///   way to its 600 ceiling, because the stand-in world rewarded
        ///   survival up to a clamp and the penalty was worth less than the
        ///   reward. In game that is wolves quietly becoming tanks.
        ///
        /// Scaling fixes both: an animal that achieves nothing scores nothing
        /// whatever it costs, and an expensive animal has to achieve
        /// proportionally more to come out ahead.
        /// </summary>
        public static double Score(Genome g, LifeRecord r)
        {
            double player = AgainstPlayer(r);
            double world  = AgainstWorld(r);
            double bill   = Upkeep(g);

            double gross = 0.5 * player + 0.5 * world;
            double net   = gross * (1.0 - UpkeepBite * bill);

            // Never zero. A zero-fitness generation cannot breed at all, and
            // the population would end rather than recover.
            return net < 0.01 ? 0.01 : net;
        }

        /// <summary>
        /// How well this animal's slope tolerance matched the ground it
        /// actually met. Reported separately because it is the clearest
        /// evidence that the WORLD is doing some of the selecting.
        /// </summary>
        public static double SlopeFit(Genome g, LifeRecord r)
        {
            if (g == null || r == null) return 0.0;
            double have = g.Get("AgentSlope");
            double need = r.SteepestWalked;
            if (need <= 0.0) return 0.5;
            if (have < need) return Clamp01(have / need) * 0.5;
            return Clamp01(1.0 - (have - need) / 90.0);
        }

        private static double Norm(string gene, Genome g)
        {
            int i = g.Species.IndexOf(gene);
            if (i < 0) return 0.0;
            var d = g.Species.Table[i];
            double span = d.Max - d.Min;
            return span <= 0.0 ? 0.0 : Clamp01((g.V[i] - d.Min) / span);
        }

        private static double Clamp01(double v)
        {
            return v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v);
        }

        /// <summary>
        /// Diminishing returns: 0 at nothing, 0.63 at the knee, never 1.
        /// </summary>
        private static double Saturate(double v, double knee)
        {
            if (v <= 0.0) return 0.0;
            if (knee <= 0.0) return 1.0;
            return 1.0 - Math.Exp(-v / knee);
        }
    }

    /// <summary>
    /// When a lineage is allowed to look like a different animal.
    ///
    /// The shape is not a gene you roll for. If it were, a lineage could get
    /// a new body on its second generation while still having a vanilla
    /// wolf's every number, which reads as a reskin and not as evolution.
    ///
    /// So a morph step has to be EARNED: the rest of the genome must already
    /// have travelled a measured distance from the ancestor before the body
    /// is allowed to follow. That is also how it reads in life - the shape
    /// is the last thing to change, long after the behaviour and the size.
    /// </summary>
    public static class Speciation
    {
        /// <summary>
        /// Divergence needed per morph step. Four morphs, so the last one
        /// needs 0.18 - a lineage that has moved nearly a fifth of its whole
        /// genetic range. On the measured mutation rates that is hundreds of
        /// generations, which is the point.
        /// </summary>
        public const double DivergencePerMorph = 0.06;

        /// <summary>How many authored shapes exist, including the original.</summary>
        public static int MorphCountFor(Species species)
        {
            if (species == null) return 1;
            int i = species.IndexOf("Morph");
            return i < 0 ? 1 : (int)(species.Table[i].Max - species.Table[i].Min) + 1;
        }

        /// <summary>The morph this much divergence has earned.</summary>
        public static int EarnedMorph(double divergence, Species species)
        {
            if (divergence <= 0.0) return 0;
            int step = (int)(divergence / DivergencePerMorph);
            int max = MorphCountFor(species) - 1;
            return step > max ? max : step;
        }

        /// <summary>
        /// Move the body no more than one step toward what the genome has
        /// earned, and never backwards.
        ///
        /// One step at a time because a lineage that jumped from wolf to the
        /// fourth morph in one birth would have no middle for anyone to see.
        /// Never backwards because a shape that came and went is a graphical
        /// fault, not an ancestry.
        /// </summary>
        public static bool Advance(Genome g)
        {
            if (g == null) return false;
            int mi = g.Species.IndexOf("Morph");
            if (mi < 0) return false;

            int have = (int)g.V[mi];
            int earned = EarnedMorph(g.Divergence(), g.Species);
            if (earned <= have) return false;

            g.V[mi] = g.Species.Clamp(mi, have + 1);
            return true;
        }
    }
}
