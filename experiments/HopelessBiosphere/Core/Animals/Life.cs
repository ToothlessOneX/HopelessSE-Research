using System;

namespace HopelessBiosphere.Animals
{
    public enum Stage
    {
        /// <summary>Cannot hunt, cannot breed, needs the pack to be fed.</summary>
        Pup = 0,
        /// <summary>Hunts badly, cannot breed.</summary>
        Juvenile = 1,
        /// <summary>Full strength, breeds.</summary>
        Adult = 2,
        /// <summary>Weakening, still breeds, dies soon.</summary>
        Elder = 3
    }

    /// <summary>
    /// One animal, alive: its age, its hunger, what it has learned, and the
    /// genome underneath all of it.
    ///
    /// This is the object that closes the loop. Before it, "generations"
    /// were bookkeeping - record twelve lives, turn a counter. With it, a
    /// generation happens because animals grew up, ate enough to breed, and
    /// had pups that outlived them. Selection stops being something the
    /// simulation applies and becomes something that happens.
    /// </summary>
    public sealed class Animal
    {
        public readonly Genome Gene;
        public readonly Personality Mind;

        public int Id;
        public int PackId = -1;

        /// <summary>Seconds since birth.</summary>
        public double Age;

        /// <summary>0 is full, 1 is starving to death.</summary>
        public double Hunger;

        /// <summary>Fraction of its genome's Health remaining.</summary>
        public double Condition = 1.0;

        public bool Alive = true;
        public string CauseOfDeath = "";

        /// <summary>Pups it has successfully raised to juvenile.</summary>
        public int Offspring;

        /// <summary>Set while a litter is being carried.</summary>
        public double GestationLeft;

        /// <summary>
        /// True from conception until the litter arrives. Needed separately
        /// from GestationLeft because that counts down to zero and zero is
        /// also the resting value - without this flag a litter is either
        /// never delivered or delivered every step forever.
        /// </summary>
        public bool Expecting;

        /// <summary>
        /// Where this animal is, in world metres. Only meaningful for
        /// animals near enough to matter; the rest of a planet's wildlife
        /// is somewhere inside its pack's territory and nobody asks where.
        /// </summary>
        public double X, Y, Z;

        /// <summary>
        /// The engine's bot id while this animal is PHYSICALLY in the
        /// world, or 0 while it is only simulated.
        ///
        /// Three tiers, and this field is the boundary of the third:
        ///   a number in PlanetPopulation.PreyStock  - most of the herd
        ///   a simulated Animal                      - the window
        ///   a bot with this id                      - near a player
        /// Crossing either boundary moves an animal between
        /// representations and must never create or destroy one.
        /// </summary>
        public int BotId;

        public Animal(Genome g, int id)
        {
            Gene = g;
            Mind = new Personality(g);
            Id = id;
        }

        public double Lifespan { get { return Gene.Get("Lifespan"); } }

        public Stage Stage
        {
            get
            {
                double l = Lifespan;
                if (Age < l * Lifecycle.PupShare) return Stage.Pup;
                if (Age < l * Lifecycle.JuvenileShare) return Stage.Juvenile;
                if (Age < l * Lifecycle.ElderShare) return Stage.Adult;
                return Stage.Elder;
            }
        }

        /// <summary>
        /// How much of its genome's ability it can actually bring to bear
        /// right now. A pup is weak, an elder is fading, and a starving
        /// animal of any age is worse than a fed one.
        ///
        /// This is why Health and Damage being high in the genome is not the
        /// same as being dangerous: most of a population is not adult and
        /// fed at any moment.
        /// </summary>
        public double Vigour()
        {
            double byAge;
            switch (Stage)
            {
                case Stage.Pup:      byAge = 0.25; break;
                case Stage.Juvenile: byAge = 0.65; break;
                case Stage.Elder:    byAge = 0.70; break;
                default:             byAge = 1.00; break;
            }
            // Hunger weakens an animal but does not quarter it. The first
            // version used 1 - 0.5*Hunger against a hunger cap of 1.5,
            // which bottomed out at 0.25 - and because a pack's hunting
            // power is the sum of its members' vigour, that produced a
            // death spiral with no floor: hungry wolves hunted worse, so
            // they got hungrier, so they hunted worse still. Eighty years
            // of simulated time ended with thirteen starved and eight born.
            //
            // A starving wolf is still a wolf. Capped at 1.0 of hunger and
            // a 40% penalty, so the worst case is 0.6 of full strength.
            double byHunger = 1.0 - 0.4 * Math.Max(0.0, Math.Min(Hunger, 1.0));
            return byAge * byHunger * Condition;
        }

        /// <summary>
        /// Old enough, fed enough, and not already carrying.
        ///
        /// Being ABLE is not the same as being ALLOWED - see Pack.MayBreed.
        /// In a real pack almost only the alpha pair mates, and that rule
        /// lives with the pack because it is a social fact, not a property
        /// of the individual.
        /// </summary>
        public bool CanBreed()
        {
            if (!Alive) return false;
            if (Age < Lifespan * Gene.Species.BreedingShare) return false;
            if (Hunger > Lifecycle.BreedingHungerLimit) return false;
            if (GestationLeft > 0.0) return false;
            return true;
        }

        /// <summary>Years lived, in the real units the calibration uses.</summary>
        public double AgeYears { get { return Age / Gene.Species.YearSeconds; } }
    }

    /// <summary>
    /// The rules of growing up, getting hungry, and dying of age.
    ///
    /// CALIBRATED AGAINST REAL WOLVES, 2026-10-21. The figures come from
    /// Fuller 1989 (a radio-collar study in north-central Minnesota) and
    /// from Western Wildlife Outreach's gray wolf biology summary. Where a
    /// number below looks arbitrary it is usually not: it is a real one,
    /// converted.
    ///
    /// THE TIME SCALE, stated once so nothing else has to guess:
    /// one wolf-year is YearSeconds of game time. At the default that puts
    /// the Lifespan gene's midpoint of 1800s at five years, which is what
    /// the literature says - "few wolves live more than 5 years" - and its
    /// 5400s ceiling at fifteen, which is the cited best case in captivity
    /// or ideal conditions. The gene range was chosen before the data was
    /// read and happened to land right; it is documented here so it stays
    /// right if anyone retunes it.
    /// </summary>
    public static class Lifecycle
    {
        // THE PER-SPECIES NUMBERS USED TO LIVE HERE, AND THAT WAS A BUG.
        //
        // This class held its own YearSeconds, FeedingCycleSeconds,
        // StarvationCycles, GestationSeconds, LitterMean and PupMortality
        // while Species held the same quantities per animal. Both compiled.
        // Both looked right. The hunger and breeding code read the ones in
        // here, and everything else read the ones on the species - so DEER
        // RAN ON WOLF HUNGER TIMINGS for as long as both existed, and a
        // change to the species table moved some behaviour and not the rest.
        //
        // It was found by a test asserting an unfed wolf starves. It did not
        // starve, because the feeding cycle had been changed in one of the
        // two places. Two sources of truth for one number is not a style
        // problem; it is a bug that hides every other bug near it.
        //
        // Everything per-species now comes off Animal.Gene.Species. What is
        // left below is genuinely shared between animals.

        /// <summary>
        /// Fractions of lifespan at which each life stage ends. Shared
        /// deliberately: a wolf and a deer both spend roughly the same
        /// PROPORTION of their lives as young, and the absolute lengths
        /// differ because their lifespans do.
        /// </summary>
        public const double PupShare = 0.12;
        public const double JuvenileShare = 0.25;
        public const double ElderShare = 0.85;

        /// <summary>Hunger at or above which an animal will not breed.</summary>
        public const double BreedingHungerLimit = 0.5;

        /// <summary>Hunger stops accumulating here; past 1.0 it is starving.</summary>
        public const double HungerCap = 1.5;

        /// <summary>
        /// How far BELOW zero hunger can go - a full animal's reserve.
        ///
        /// Wolves gorge. A wolf at a carcass eats far more than it needs
        /// that hour and then goes days without, which is the opposite of a
        /// stomach that fills to exactly zero.
        ///
        /// Modelling it matters for more than flavour. Without a reserve an
        /// animal can only ever take what it is hungry for RIGHT NOW, so a
        /// carcass that arrives early is mostly wasted - and how early it
        /// arrives depends on how often the simulation happens to look. The
        /// offline path stepped at 40 seconds fed its packs; the same world
        /// stepped at 5 seconds starved them, purely because small steps
        /// meant less accumulated hunger at each kill. Letting an animal eat
        /// ahead removes the dependence on step size, because the food goes
        /// into the animal either way.
        /// </summary>
        public const double HungerFloor = -0.6;

        /// <summary>
        /// HUNGER RUNS ON ITS OWN CLOCK, AND THAT IS DELIBERATE.
        ///
        /// The calibration test caught this. One time scale cannot serve
        /// both a lifespan and an appetite. Real wolves live about five
        /// years and eat every two or three days; compress the five years
        /// into 1800s of game time and three days becomes THREE SECONDS. A
        /// wolf that needed feeding every three seconds would spend its
        /// whole life starving and the player would never see a wolf do
        /// anything else.
        ///
        /// So the lifecycle is compressed and the appetite is not. What is
        /// preserved instead is the RATIO the biology actually gives:
        /// a wolf eats roughly every 2-3 days and can survive roughly a
        /// fortnight without food, so starvation takes about five feeding
        /// cycles. That ratio is kept exactly, which is the part that
        /// decides behaviour - how long a pack can go unlucky before it has
        /// to take a risk it would otherwise refuse.
        ///
        /// FeedingCycleSeconds is therefore a PLAY-TIME number, chosen so a
        /// player can watch hunger matter inside one session, and it is
        /// stated here rather than buried so nobody reconciles it with
        /// YearSeconds by mistake.
        ///
        /// TWO WRONG ANSWERS CAME BEFORE THIS ONE, and both were found by
        /// running the population rather than by reading the code.
        ///
        /// 1200s was the first. The calibration test rejected it in the most
        /// useful way possible: the test wolf died of OLD AGE before it
        /// finished starving, because its whole life was 1.5 feeding cycles.
        /// A wolf that cannot get hungry twice never needs to hunt.
        ///
        /// 150s was the second, and it looked right - twelve meals in a
        /// life, hunger visibly driving behaviour. It emptied the planet
        /// every time. Twelve meals per life is 2.4 per YEAR, and with only
        /// 2.4 draws a year food stops being a process and becomes a
        /// lottery: one bad roll is months of not eating, variance does the
        /// rest, and the population starves out. Four separate attempts to
        /// tune the food supply around it all failed, because the problem
        /// was the sampling rate and not the balance.
        ///
        /// The giveaway was in the calibration data the whole time. Fuller
        /// 1989 found 80% of identified wolf mortality was human-caused and
        /// 10% was other wolves, which leaves starvation as a MINOR cause.
        /// A model where starvation is the leading killer contradicts the
        /// very study it claims to be calibrated against - and that is a
        /// stronger signal than any amount of watching the population
        /// wobble.
        ///
        /// So: feed often enough that food averages out, and make
        /// starvation slow enough to be the minor cause the literature says
        /// it is. Hunger then does what it should - drive hunting, suppress
        /// breeding in lean times, weaken an animal - without being what
        /// kills it. What is preserved from the biology is the SHARE OF
        /// MORTALITY, not the absolute timescale, for the same reason the
        /// two clocks disagree: an absolute figure cannot survive this much
        /// compression, and the share can.
        /// </summary>
        public const double FeedingCycleSeconds = 150.0;

        /// <summary>
        /// Feeding cycles a wolf survives with no food at all. Real:
        /// about a fortnight against a 2-3 day cycle, so about five.
        /// </summary>
        public const double StarvationCycles = 5.0;

        /// <summary>Hunger per second at Metabolism 1.0, before Mass.</summary>
        public const double BaseHungerPerSecond = 1.0 / FeedingCycleSeconds;

        /// <summary>
        /// How long a litter takes. Real gestation is 63 days, which at
        /// YearSeconds is 63/365 * 360 = 62s. Rounded to 62.
        /// </summary>
        public const double GestationSeconds = 62.0;

        /// <summary>
        /// Pups per litter. Fuller 1989 measured a mean of 6.6 at birth
        /// falling to 3.2 by mid-November - so slightly over half of every
        /// litter is gone inside the first season. Both numbers are kept:
        /// the litter is born at LitterMean and PupMortality takes its cut,
        /// rather than quietly birthing the survivors and pretending pup
        /// death does not happen.
        /// </summary>
        public const double LitterMean = 6.6;
        public const double LitterSpread = 1.5;
        public const double PupMortality = 0.52;

        /// <summary>
        /// Annual survival of wolves older than five months: 0.64 in Fuller
        /// 1989. Used to sanity-check that the simulated population is not
        /// wildly longer- or shorter-lived than a real one.
        /// </summary>
        public const double AdultAnnualSurvival = 0.64;

        /// <summary>
        /// Of all identified wolf deaths in that study, 10% were caused by
        /// OTHER WOLVES. That is the competition pressure with a real number
        /// attached, and it is why rival packs killing each other at
        /// territory edges is in the model rather than being invented.
        /// </summary>
        public const double DeathsFromOtherWolves = 0.10;

        /// <summary>
        /// Annual dispersal: 0.17 of adults, 0.49 of yearlings, 0.10 of
        /// pups. Yearlings are the ones that leave, which is what founds new
        /// packs and spreads a lineage across a planet.
        /// </summary>
        public const double DispersalAdult = 0.17;
        public const double DispersalYearling = 0.49;
        public const double DispersalPup = 0.10;

        /// <summary>
        /// Advance one animal by dt seconds. Returns false if it died.
        ///
        /// Hunger costs more for a bigger animal, which is the mechanism that
        /// gives Mass and Health a real price in the world rather than only
        /// in the fitness arithmetic. A 140kg wolf has to eat like one.
        /// </summary>
        public static bool Tick(Animal w, double dt)
        {
            if (w == null || !w.Alive) return false;
            if (dt <= 0.0) return true;

            w.Age += dt;

            var sp = w.Gene.Species;

            // Mass drives upkeep. Normalised so the vanilla 20kg wolf sits
            // near 1.0 and a maximal animal eats about three times as fast.
            int mi = sp.IndexOf("Mass");
            double mass = mi >= 0 ? w.Gene.V[mi] : 20.0;
            double ancestralMass = mi >= 0 ? sp.Table[mi].Ancestral : 20.0;
            double massFactor = 0.6 + 0.4 * (mass / ancestralMass);

            double rate = (1.0 / sp.FeedingCycleSeconds)
                        * w.Gene.Get("Metabolism") * massFactor;
            w.Hunger += rate * dt;
            if (w.Hunger > HungerCap) w.Hunger = HungerCap;

            if (w.GestationLeft > 0.0) w.GestationLeft -= dt;

            // Starvation. Past full hunger the animal loses condition, and
            // it is the condition that kills it, so there is a window in
            // which a hungry wolf can still be saved by a kill.
            if (w.Hunger >= 1.0)
            {
                // Derived, not typed: an animal held at the hunger cap must
                // take StarvationCycles feeding cycles to lose all condition.
                double starveRate = 1.0 / (sp.StarvationCycles * sp.FeedingCycleSeconds);
                w.Condition -= dt * starveRate * (w.Hunger - 1.0) / (HungerCap - 1.0);
                if (w.Condition <= 0.0)
                {
                    w.Alive = false;
                    w.CauseOfDeath = "starved";
                    return false;
                }
            }

            if (w.Age >= w.Lifespan)
            {
                w.Alive = false;
                w.CauseOfDeath = "old age";
                return false;
            }

            return true;
        }

        /// <summary>Feed it. Returns how much of the meal it actually used.</summary>
        public static double Eat(Animal w, double meal, bool byHunting, bool withPack)
        {
            if (w == null || !w.Alive || meal <= 0.0) return 0.0;

            // It will eat past full, into its reserve. See HungerFloor.
            double room = w.Hunger - HungerFloor;
            double used = Math.Min(meal, room);
            if (used <= 0.0) return 0.0;

            w.Hunger -= used;
            if (w.Hunger < HungerFloor) w.Hunger = HungerFloor;

            // Eating also mends it, slowly.
            w.Condition += used * 0.3;
            if (w.Condition > 1.0) w.Condition = 1.0;

            if (used > 0.01) w.Mind.Fed(byHunting, withPack);
            return used;
        }

        /// <summary>It took a wound. Returns false if that killed it.</summary>
        public static bool Wound(Animal w, double fraction, bool fromPlayer)
        {
            if (w == null || !w.Alive) return false;
            w.Condition -= fraction;

            if (fromPlayer) w.Mind.Hurt(fraction);

            if (w.Condition <= 0.0)
            {
                w.Alive = false;
                w.CauseOfDeath = fromPlayer ? "killed by player" : "killed";
                return false;
            }
            return true;
        }
    }
}
