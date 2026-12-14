using System;
using System.Collections.Generic;

namespace HopelessBiosphere.Animals
{
    /// <summary>
    /// Taming, which is not a bar the player fills.
    ///
    /// The owner: "Humanity tamed wolves throughout history. We need to add
    /// a system to be able to tame wolves and make it balanced. A single
    /// wolf and even a pack can gain an affinity to a player based on
    /// interaction. The player could be given the ability to feed them."
    ///
    /// TWO LAYERS, AND CONFLATING THEM IS THE WHOLE MISTAKE.
    ///
    ///   AFFINITY is learned. It lives in Personality, it moves within one
    ///   animal's life, it decays if the player stops coming, and it dies
    ///   with the animal. This is "that wolf knows me".
    ///
    ///   TAMENESS is a gene. It only moves by SELECTION - who survives and
    ///   who breeds - and it is what Affinity starts from in the next
    ///   generation. This is "these wolves are different from the ones on
    ///   the next continent".
    ///
    /// A player who feeds wolves is not filling a meter. They are feeding
    /// the tolerant ones, who are therefore in better condition, and
    /// therefore breed; and they are usually shooting the ones that come at
    /// them, who therefore do not. That is Belyaev's experiment conducted
    /// by accident, and it is already most of what this simulation does -
    /// Fitness.AgainstPlayer and Lifecycle.Eat were there first. Almost
    /// nothing new had to be built.
    ///
    /// MEASURED, from the farm-fox experiment:
    ///   fewer than 20% of foxes bred each generation, on tolerance of
    ///   human contact alone;
    ///   the tameness score rose from generation 2;
    ///   by generation 6 a new top class was needed for the tamest;
    ///   35% were in it by generation 20, 70-80% by generation 30;
    ///   correlated changes followed - piebald coats at generations 8-10,
    ///   then floppy ears and curled tails, shorter skulls, a longer
    ///   breeding season, litters one cub larger, and adrenaline and
    ///   corticosteroids falling by half.
    ///
    /// Those generation numbers are the BALANCE, and they are not mine.
    /// Tens of generations of deliberate, sustained selection, not an
    /// afternoon with a bag of meat. The check suite asserts the model
    /// reproduces them rather than beating them.
    /// </summary>
    public static class Taming
    {
        /// <summary>
        /// Belyaev's selection intensity: the share of a generation allowed
        /// to breed, chosen on tolerance alone.
        /// </summary>
        public const double BelyaevBreedingShare = 0.20;

        /// <summary>
        /// Affinity at which an animal is past anything a wild lineage can
        /// reach - the experiment's top class, which had to be invented at
        /// generation six because the existing scale ran out.
        ///
        /// ANCHORED TO WildCeiling RATHER THAN PICKED. A wild-gened wolf
        /// tops out at 0.38 however long it is fed; elite is well clear of
        /// that, with room above it for the scale to keep going as
        /// Belyaev's did. What it is NOT is a fit to his "35% elite by
        /// generation 20" - that boundary was a handler's behavioural
        /// rating and mapping it onto a number here would be inventing the
        /// mapping and then claiming the agreement. See the note.
        /// </summary>
        public const double EliteAffinity = 0.65;

        /// <summary>
        /// Affinity at which an animal will tolerate a player close by
        /// rather than fleeing or charging.
        /// </summary>
        public const double TolerantAffinity = 0.45;

        /// <summary>
        /// How long affinity takes to halve with no contact at all, in game
        /// seconds. A tenth of a wolf-year: a player who tames a pack and
        /// leaves for a season comes back to animals that know them but no
        /// longer come when called.
        /// </summary>
        public static double ForgettingHalfLife(Species sp)
        {
            return (sp == null ? 360.0 : sp.YearSeconds) * 0.10;
        }

        /// <summary>
        /// How much ONE feed is worth, as a share of the learning step.
        ///
        /// Scaled by how hungry the animal is, because food matters to a
        /// hungry animal and a fed one barely notices. This is the balance
        /// on the player's side: taming a pack means finding them hungry,
        /// repeatedly, which means knowing where they are and what they have
        /// been eating - the simulation the rest of this plugin is.
        ///
        /// A full wolf cannot be bought at all. Feeding one that has just
        /// eaten is worth almost nothing, so a player cannot stand at a den
        /// with a crate of meat and tame a pack in an afternoon.
        /// </summary>
        public static double FeedValue(Animal a)
        {
            if (a == null || !a.Alive) return 0.0;
            double hunger = a.Hunger;
            if (hunger < 0.0) hunger = 0.0;
            if (hunger > 1.0) hunger = 1.0;
            return hunger * hunger;     // squared: only real hunger counts
        }

        /// <summary>
        /// Feed one animal. Returns what the gesture was actually worth.
        ///
        /// It both teaches the animal and feeds it, and the second half is
        /// not decoration: a fed wolf is in better condition, so it is more
        /// likely to survive and breed, which is the selection that moves
        /// the gene. The player is not choosing to apply a selection
        /// pressure. They are just being kind to the friendly ones.
        /// </summary>
        public static double Feed(Animal a, double meal, Ledger ledger, double clock)
        {
            if (a == null || !a.Alive || meal <= 0.0) return 0.0;
            double worth = FeedValue(a);

            // NOT withPack. A person holding out meat is not the pack
            // hunting together, and saying it was inflated PackTrust to
            // full - which fed straight into Pack.Alpha's score and made
            // the hand-fed youngsters the leaders of their own pack. The
            // check that taming the breeding pair beats taming four
            // yearlings is what caught it, by coming out backwards.
            Lifecycle.Eat(a, meal, false, false);
            a.Mind.FedByPlayer(worth);

            if (ledger != null && worth > 0.01)
                ledger.Write(clock, Event.AteWell, a.Gene.Species,
                             a.Gene.Lineage, a.Id, a.PackId, worth);
            return worth;
        }

        /// <summary>
        /// How tame a PACK is toward players.
        ///
        /// A pack is not a crowd and this is not a mean. Wolves follow the
        /// breeding pair, so the pack's disposition is mostly theirs: a
        /// player who wins the alpha has the pack, and a player who wins
        /// three yearlings has three yearlings. That is the lever, and it
        /// is also the difficulty, because the alpha is the one with the
        /// least reason to approach anybody.
        ///
        /// Cohesion scales it: a pack that does not trust itself does not
        /// follow its alpha anywhere, including toward a person.
        /// </summary>
        public static double PackAffinity(Pack pack)
        {
            if (pack == null || pack.Count == 0) return 0.0;

            var alpha = pack.Alpha();
            var consort = alpha != null ? pack.Consort(alpha) : null;

            double rest = 0.0; int others = 0;
            for (int i = 0; i < pack.Members.Count; i++)
            {
                var m = pack.Members[i];
                if (m == null || !m.Alive) continue;
                if (m == alpha || m == consort) continue;
                rest += m.Mind.Affinity; others++;
            }
            if (others > 0) rest /= others;

            double lead = 0.0; int leaders = 0;
            if (alpha != null && alpha.Alive) { lead += alpha.Mind.Affinity; leaders++; }
            if (consort != null && consort.Alive) { lead += consort.Mind.Affinity; leaders++; }
            if (leaders > 0) lead /= leaders; else lead = rest;

            // The breeding pair carry three quarters of it.
            double a = 0.75 * lead + 0.25 * rest;
            double coherent = pack.Cohesion();
            if (coherent < 0.0) coherent = 0.0;
            if (coherent > 1.0) coherent = 1.0;
            return a * (0.5 + 0.5 * coherent);
        }

        /// <summary>
        /// Will this pack let a player walk up to it?
        ///
        /// AND IT IS STILL A PACK OF WOLVES. A tame pack that has not eaten
        /// is a hungry predator that happens to know you, which is worse
        /// than one that does not. Hunger is checked after affinity and it
        /// wins, because that is what the animal is - and because a taming
        /// system where the tamed thing is safe is not a wolf, it is a
        /// vending machine.
        /// </summary>
        public static bool Tolerates(Pack pack)
        {
            if (pack == null || pack.Count == 0) return false;
            if (PackAffinity(pack) < TolerantAffinity) return false;

            double hunger = 0.0; int n = 0;
            for (int i = 0; i < pack.Members.Count; i++)
            {
                var m = pack.Members[i];
                if (m == null || !m.Alive) continue;
                hunger += m.Hunger; n++;
            }
            if (n == 0) return false;
            return (hunger / n) < 0.85;
        }

        /// <summary>
        /// Everything a lifetime of being fed does NOT buy.
        ///
        /// An animal's willingness to go at a player, with its affinity
        /// taken into account. A tame animal will not attack; a merely
        /// fearful one still might, when hungry enough.
        /// </summary>
        public static double NerveToward(Animal a)
        {
            if (a == null || !a.Alive) return 0.0;
            double n = a.Mind.Nerve() * (1.0 - a.Mind.Affinity);
            return n < 0.0 ? 0.0 : n;
        }

        /// <summary>
        /// Time passing, for a whole planet's animals: affinity fades.
        /// </summary>
        public static void Forget(PlanetPopulation planet, double dt)
        {
            if (planet == null || dt <= 0.0) return;
            for (int p = 0; p < planet.Packs.Count; p++)
            {
                var group = planet.Packs[p];
                for (int i = 0; i < group.Members.Count; i++)
                {
                    var a = group.Members[i];
                    if (a == null || !a.Alive) continue;
                    a.Mind.Forget(dt, ForgettingHalfLife(a.Gene.Species));
                }
            }
            for (int i = 0; i < planet.Dispersers.Count; i++)
            {
                var a = planet.Dispersers[i];
                if (a == null || !a.Alive) continue;
                a.Mind.Forget(dt, ForgettingHalfLife(a.Gene.Species));
            }
        }

        /// <summary>
        /// Belyaev's own protocol, as a function: of these animals, which
        /// would he have bred?
        ///
        /// The tamest share, by affinity alone. Exposed because it is what
        /// the check suite runs the experiment with, and because a plugin
        /// that wants to model a breeder rather than a player wants exactly
        /// this.
        /// </summary>
        public static List<Animal> SelectForTameness(List<Animal> generation, double share)
        {
            var kept = new List<Animal>();
            if (generation == null || generation.Count == 0) return kept;
            if (share <= 0.0) return kept;
            if (share > 1.0) share = 1.0;

            var sorted = new List<Animal>(generation);
            sorted.Sort(delegate (Animal x, Animal y)
            {
                double ax = x == null ? -1 : x.Mind.Affinity;
                double ay = y == null ? -1 : y.Mind.Affinity;
                return ay.CompareTo(ax);                 // tamest first
            });

            int take = (int)Math.Round(sorted.Count * share);
            if (take < 1) take = 1;
            for (int i = 0; i < take && i < sorted.Count; i++)
                if (sorted[i] != null) kept.Add(sorted[i]);
            return kept;
        }

        /// <summary>
        /// What tameness drags along with it.
        ///
        /// Belyaev did not select for floppy ears; he got them. Piebald
        /// coats at generations 8 to 10, then ears and curled tails, then
        /// shorter skulls, longer breeding seasons and litters one cub
        /// larger. Domestication syndrome is a measured package, not a
        /// story, and a plugin that gives the player a tame wolf which
        /// still looks exactly like a wild one has left out the part they
        /// would actually be able to see.
        ///
        /// Returns 0 to 1: how far along that package a lineage is. The
        /// renderer and the definition read it; nothing here decides what
        /// it looks like.
        /// </summary>
        public static double DomesticationSyndrome(Genome g)
        {
            if (g == null) return 0.0;
            double t = g.Get("Tameness");
            // Nothing visible until tameness is well established - the
            // coats did not appear until generation eight.
            double x = (t - 0.35) / 0.55;
            if (x <= 0.0) return 0.0;
            if (x >= 1.0) return 1.0;
            return x * x * (3.0 - 2.0 * x);
        }
    }
}
